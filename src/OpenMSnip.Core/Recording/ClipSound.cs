namespace OpenMSnip.Core;

/// <summary>
/// The sound of a plan in steps of 20 ms, for the file and for the preview: the kept parts one after the other. Another
/// speed keeps the pitch: overlapping pieces are taken from the places where the wave continues best (WSOLA).
/// </summary>
public sealed class ClipSound(IReadOnlyList<AudioTrack> tracks, ClipPlan plan, double from = 0)
{
    /// <summary>Stereo samples of one step for each channel.</summary>
    public const int Chunk = AudioTrack.Rate / 50;
    const int Search = Chunk / 2, Coarse = 4, JoinFade = AudioTrack.Rate / 250;

    // Positions count samples of the kept time.
    readonly long _first = (long)(from * plan.Speed * AudioTrack.Rate / 1000);
    readonly int[] _natural = new int[Chunk * 2], _area = new int[(Chunk + Search * 2) * 2];
    int _step;
    long _next;

    /// <summary>Fills the next step, and silence after the end.</summary>
    public void Read(Span<short> stereo)
    {
        long ideal = _first + (long)(_step * (double)Chunk * plan.Speed);
        if (_step == 0) _next = ideal;
        Kept(_natural, _next);
        long at = ideal;
        if (plan.Speed != 1 && _step > 0)
        {
            Kept(_area, ideal - Search);
            at = ideal - Search + Best();
            for (int i = 0; i < Chunk; i++)
                for (int c = 0; c < 2; c++) _natural[i * 2 + c] = (int)((_natural[i * 2 + c] * (long)(Chunk - i) + _area[(at - ideal + Search + i) * 2 + c] * (long)i) / Chunk);
        }
        for (int i = 0; i < stereo.Length; i++) stereo[i] = (short)Math.Clamp(_natural[i], short.MinValue, short.MaxValue);
        _next = at + Chunk;
        _step++;
    }

    /// <summary>Offset in the searched area whose wave is most like the natural continuation.</summary>
    int Best()
    {
        int best = Search;
        double most = double.MinValue;
        for (int offset = 0; offset <= Search * 2; offset += Coarse)
        {
            double product = 0, energy = 1;
            for (int i = 0; i < Chunk; i += Coarse)
            {
                double a = _natural[i * 2] + _natural[i * 2 + 1], b = _area[(offset + i) * 2] + _area[(offset + i) * 2 + 1];
                product += a * b;
                energy += b * b;
            }
            double score = product / Math.Sqrt(energy);
            if (score > most) (most, best) = (score, offset);
        }
        return best;
    }

    /// <summary>Reads across the cuts. A short fade on both sides of a cut avoids a click.</summary>
    void Kept(Span<int> stereo, long position)
    {
        stereo.Clear();
        long offset = 0;
        for (int p = 0; p < plan.Parts.Length; p++)
        {
            long start = plan.Parts[p].Start * AudioTrack.Rate / 1000, length = plan.Parts[p].Length * AudioTrack.Rate / 1000;
            long a = Math.Max(position, offset), b = Math.Min(position + stereo.Length / 2, offset + length);
            if (a < b)
            {
                var piece = stereo.Slice((int)(a - position) * 2, (int)(b - a) * 2);
                foreach (var track in tracks) track.MixInto(piece, start + a - offset);
                for (int i = 0; i < piece.Length / 2; i++)
                {
                    long into = a - offset + i, before = p > 0 ? into : JoinFade, after = p < plan.Parts.Length - 1 ? length - into : JoinFade, near = Math.Min(before, after);
                    if (near >= JoinFade) continue;
                    piece[i * 2] = (int)(piece[i * 2] * near / JoinFade);
                    piece[i * 2 + 1] = (int)(piece[i * 2 + 1] * near / JoinFade);
                }
            }
            offset += length;
        }
    }
}
