namespace OpenMSnip.Core;

/// <summary>Stereo 48 kHz samples placed on the clock of a recording. Gaps are silence.</summary>
public sealed class AudioTrack
{
    public const int Rate = 48_000;
    readonly List<short[]> _blocks = [];
    readonly Lock _lock = new();
    const int BlockFrames = Rate;
    long _written;

    public bool IsEmpty => _written == 0;

    /// <summary>Converts and stores a packet. The time says where its first sample belongs.</summary>
    public void Add(ReadOnlySpan<float> interleaved, int channels, int rate, double milliseconds)
    {
        int frames = interleaved.Length / Math.Max(1, channels);
        if (frames == 0) return;
        lock (_lock)
        {
            long start = (long)(milliseconds * Rate / 1000);
            // Small differences are clock noise. Joining the packets avoids clicks.
            if (Math.Abs(start - _written) < Rate / 20) start = _written;
            if (start < 0) return;
            int count = (int)((long)frames * Rate / rate);
            for (int i = 0; i < count; i++)
            {
                double at = i * (double)rate / Rate;
                int a = Math.Min((int)at, frames - 1), b = Math.Min(a + 1, frames - 1);
                float t = (float)(at - a);
                float left = interleaved[a * channels] * (1 - t) + interleaved[b * channels] * t;
                float right = channels > 1 ? interleaved[a * channels + 1] * (1 - t) + interleaved[b * channels + 1] * t : left;
                Set(start + i, left, right);
            }
            _written = Math.Max(_written, start + count);
        }
    }

    void Set(long frame, float left, float right)
    {
        int block = (int)(frame / BlockFrames), at = (int)(frame % BlockFrames) * 2;
        while (_blocks.Count <= block) _blocks.Add(new short[BlockFrames * 2]);
        _blocks[block][at] = (short)(Math.Clamp(left, -1, 1) * 32767);
        _blocks[block][at + 1] = (short)(Math.Clamp(right, -1, 1) * 32767);
    }

    /// <summary>Adds this track to a mix. The speed changes the pitch, as in the original.</summary>
    public void MixInto(Span<int> stereo, double startFrame, double speed)
    {
        lock (_lock)
            for (int i = 0; i * 2 < stereo.Length; i++)
            {
                long frame = (long)(startFrame + i * speed);
                int block = (int)(frame / BlockFrames), at = (int)(frame % BlockFrames) * 2;
                if (frame < 0 || block >= _blocks.Count) continue;
                stereo[i * 2] += _blocks[block][at];
                stereo[i * 2 + 1] += _blocks[block][at + 1];
            }
    }
}
