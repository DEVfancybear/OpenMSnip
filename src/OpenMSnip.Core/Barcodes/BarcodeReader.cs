using System.Buffers;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Reads the codes in a picture: QR, EAN and UPC, Code 128, Code 39, Data Matrix, Aztec and PDF417.</summary>
public static class BarcodeReader
{
    sealed class Found(string text, Rect bounds, bool weak) { public string Text => text; public Rect Bounds = bounds; public bool Weak => weak; public int Lines = 1; }

    public static List<QrCode> Decode(Bitmap image)
    {
        using var picture = new GrayPicture(image);
        var codes = QrDecoder.Decode(image, picture);
        // The parts of a code can look like a code of another kind, so every place is read once.
        void Add(IEnumerable<QrCode> more) { foreach (var m in more) if (!codes.Any(c => !c.Bounds.Intersect(m.Bounds).IsEmpty)) codes.Add(m); }
        List<QrCode> aztec = [], dark = [], light = [], lines = [], stacks = [];
        Action scan = () => { (lines, var beginnings) = Scan(picture); stacks = [.. Pdf417.Read(picture, beginnings)]; };
        if (Math.Min(picture.Width, picture.Height) < 14) scan();
        else Parallel.Invoke(scan, () => aztec = [.. AztecCode.Read(picture)], () => dark = [.. DataMatrix.Read(picture, InkShape.Find(picture, false, 14))], () => light = [.. DataMatrix.Read(picture, InkShape.Find(picture, true, 14))]);
        foreach (var found in (ReadOnlySpan<List<QrCode>>)[aztec, dark, light, stacks, lines]) Add(found);
        return codes;
    }

    internal static (List<QrCode> Codes, List<Pdf417.Beginning> Beginnings) Scan(GrayPicture picture)
    {
        var whole = new Rect(0, 0, picture.Width, picture.Height);
        List<(float Degrees, Rect Area)> directions = [(0, whole), (90, whole), .. Turned(picture)];
        var all = new (List<(LineCodes.Hit Hit, Point From, Point To)> Hits, List<Pdf417.Beginning> Beginnings)[directions.Count];
        Parallel.For(0, all.Length, i => all[i] = Scan(picture, directions[i].Degrees, directions[i].Area));
        var found = new List<Found>();
        foreach (var (hit, from, to) in all.SelectMany(a => a.Hits))
        {
            var line = new Rect(MathF.Min(from.X, to.X), MathF.Min(from.Y, to.Y), MathF.Abs(to.X - from.X), MathF.Abs(to.Y - from.Y));
            // The same text far away is a second code.
            float near = Geometry.Distance(from, to) * 0.6f;
            if (found.Find(f => f.Text == hit.Text && f.Bounds.Inflate(near).Contains(line.Center)) is { } known) { known.Bounds = OcrText.Union(known.Bounds, line); known.Lines++; }
            else found.Add(new Found(hit.Text, line, hit.Weak));
        }
        return ([.. found.Where(f => f.Lines >= (f.Weak ? 3 : 2)).OrderByDescending(f => f.Lines).Select(f => new QrCode(f.Text, f.Bounds))], [.. all.SelectMany(a => a.Beginnings)]);
    }

    // ---- turned bars ----

    const int Block = 16;

    /// <summary>The directions across bars that are neither upright nor lying, and where those bars are.</summary>
    static List<(float Degrees, Rect Area)> Turned(GrayPicture picture)
    {
        List<(float, Rect)> found = [];
        int columns = (picture.Width - 2) / Block, rows = (picture.Height - 2) / Block, count = columns * rows;
        if (count == 0) return found;
        var blocks = ArrayPool<short>.Shared.Rent(count);
        Parallel.For(0, rows, y => { for (int x = 0; x < columns; x++) blocks[y * columns + x] = Slope(picture, 1 + x * Block, 1 + y * Block); });
        Span<int> votes = stackalloc int[180];
        votes.Clear();
        foreach (short d in blocks.AsSpan(0, count)) if (d >= 0) votes[d]++;
        while (found.Count < 6)
        {
            int best = 0, most = 4;
            for (int d = 4; d < 177; d++) if (d is < 87 or > 93 && votes[d - 2] + votes[d - 1] + votes[d] + votes[d + 1] + votes[d + 2] is var sum && sum > most) (best, most) = (d, sum);
            if (best == 0) break;
            float offset = 0;
            int near = 0;
            Rect? area = null;
            for (int i = 0; i < count; i++)
            {
                if (blocks[i] < 0 || Math.Abs(blocks[i] - best) > 4) continue;
                var block = new Rect(i % columns * Block, i / columns * Block, Block, Block);
                (offset, near, area) = (offset + blocks[i] - best, near + 1, area is { } known ? OcrText.Union(known, block) : block);
            }
            found.Add((best + offset / near, area!.Value.Inflate(4 * Block).Intersect(new Rect(0, 0, picture.Width, picture.Height))));
            votes[Math.Max(0, best - 5)..Math.Min(180, best + 6)].Clear();
        }
        ArrayPool<short>.Shared.Return(blocks);
        return found;
    }

    /// <summary>The direction in which the brightness of a block changes, in degrees, or -1 when it changes little or in all directions.</summary>
    static short Slope(GrayPicture picture, int left, int top)
    {
        int xx = 0, xy = 0, yy = 0;
        for (int y = top; y < top + Block; y++)
        {
            // One pixel more on both sides, for the differences.
            ReadOnlySpan<byte> above = picture.Row(y - 1).Slice(left, Block), row = picture.Row(y).Slice(left - 1, Block + 2), below = picture.Row(y + 1).Slice(left, Block);
            for (int x = 0; x < above.Length; x++)
            {
                int dx = row[x + 2] - row[x], dy = below[x] - above[x];
                xx += dx * dx;
                xy += dx * dy;
                yy += dy * dy;
            }
        }
        float all = xx + yy, difference = xx - yy;
        if (all < 300 * Block * Block || difference * difference + 4f * xy * xy < 0.36f * all * all) return -1;
        float degrees = MathF.Atan2(2f * xy, difference) * 90 / MathF.PI;
        return (short)((int)MathF.Round(degrees + 180) % 180);
    }

    // ---- lines ----

    /// <summary>Reads parallel lines through an area, three pixels apart.</summary>
    static (List<(LineCodes.Hit, Point, Point)>, List<Pdf417.Beginning>) Scan(GrayPicture picture, float degrees, Rect area)
    {
        var hits = new List<(LineCodes.Hit, Point, Point)>();
        var beginnings = new List<Pdf417.Beginning>();
        using var line = new ScanLine();
        var (sin, cos) = degrees switch { 0 => (0, 1), 90 => (1, 0), _ => MathF.SinCos(degrees * MathF.PI / 180) };
        // The lines lie at even distances from the middle, and each is as long as it is inside of the area.
        float reach = (area.Width * MathF.Abs(sin) + area.Height * MathF.Abs(cos)) / 2;
        for (float at = -reach + 1.5f; at < reach; at += 3)
        {
            float x = area.Center.X - sin * at, y = area.Center.Y + cos * at;
            var (from, to) = Inside(x - area.X, cos, area.Width);
            var (top, bottom) = Inside(y - area.Y, sin, area.Height);
            (from, to) = (MathF.Max(from, top), MathF.Min(to, bottom));
            if (to - from >= 20) Read(new Point(x + cos * from, y + sin * from), new Point(cos, sin), (int)(to - from));
        }
        return (hits, beginnings);

        static (float From, float To) Inside(float at, float step, float size) =>
            MathF.Abs(step) < 0.001f ? (float.MinValue, float.MaxValue) : step > 0 ? (-at / step, (size - at) / step) : ((size - at) / step, -at / step);

        void Read(Point start, Point step, int length)
        {
            line.Trace(picture, start, step, length);
            for (int pass = 0; pass < 2; pass++)
            {
                var parts = line.Runs;
                for (int i = 0; i + 27 <= parts.Length; i += 2)
                {
                    if (Pdf417.Starts(parts[i..]) is { } module) beginnings.Add(new(line.At(i + 1), pass == 0 ? step : new Point(-step.X, -step.Y), module));
                    if (LineCodes.Read(parts[i..]) is not { } hit) continue;
                    hits.Add((hit, line.At(i + 1), line.At(i + 1 + hit.Parts)));
                    i += hit.Parts / 2 * 2;
                }
                line.Reverse();
            }
        }
    }
}
