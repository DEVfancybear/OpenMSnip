using System.Runtime.InteropServices;

namespace OpenMSnip.Core;

/// <summary>
/// Stereo 48 kHz samples placed on the clock of a recording. Gaps are silence. An hour needs 700 MB, so a recording
/// keeps them in a file, which also survives when the program ends unexpectedly.
/// </summary>
public sealed class AudioTrack(Stream? store = null) : IDisposable
{
    public const int Rate = 48_000;
    const int FrameBytes = 4;
    readonly Stream _store = store ?? new MemoryStream();
    readonly Lock _lock = new();
    short[] _samples = [];
    long _written = (store?.Length ?? 0) / FrameBytes;

    public bool IsEmpty => _written == 0;
    /// <summary>Length of the sound in milliseconds.</summary>
    public long Duration => _written * 1000 / Rate;

    /// <summary>A track in a file that is deleted when the track is not needed any more.</summary>
    public static AudioTrack ToFile(string path) => new(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 0));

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
            var samples = Samples(count * 2);
            for (int i = 0; i < count; i++)
            {
                double at = i * (double)rate / Rate;
                int a = Math.Min((int)at, frames - 1), b = Math.Min(a + 1, frames - 1);
                float t = (float)(at - a);
                float left = interleaved[a * channels] * (1 - t) + interleaved[b * channels] * t;
                float right = channels > 1 ? interleaved[a * channels + 1] * (1 - t) + interleaved[b * channels + 1] * t : left;
                samples[i * 2] = (short)(Math.Clamp(left, -1, 1) * 32767);
                samples[i * 2 + 1] = (short)(Math.Clamp(right, -1, 1) * 32767);
            }
            // Writing behind the end fills the gap with silence.
            _store.Position = start * FrameBytes;
            _store.Write(MemoryMarshal.AsBytes(samples));
            _written = Math.Max(_written, start + count);
        }
    }

    /// <summary>Adds the samples from a position on to a mix. Outside of the track is silence.</summary>
    public void MixInto(Span<int> stereo, long start)
    {
        int skip = (int)Math.Clamp(-start, 0, stereo.Length / 2);
        long from = start + skip;
        int count = (int)Math.Clamp(_written - from, 0, stereo.Length / 2 - skip);
        if (count == 0) return;
        lock (_lock)
        {
            var samples = Samples(count * 2);
            _store.Position = from * FrameBytes;
            int read = _store.ReadAtLeast(MemoryMarshal.AsBytes(samples), count * FrameBytes, throwOnEndOfStream: false) / sizeof(short);
            for (int i = 0; i < read; i++) stereo[skip * 2 + i] += samples[i];
        }
    }

    /// <summary>Memory for one packet, used again for the next one.</summary>
    Span<short> Samples(int count)
    {
        if (_samples.Length < count) _samples = new short[count];
        return _samples.AsSpan(0, count);
    }

    /// <summary>Closes the file and leaves it for the next start.</summary>
    public void Leave() => _store.Dispose();

    public void Dispose()
    {
        string? path = (_store as FileStream)?.Name;
        _store.Dispose();
        if (path is not null) FrameSpool.Delete(path);
    }
}
