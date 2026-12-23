using System.Text;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>Finds and reads Aztec codes (ISO/IEC 24778) at any angle.</summary>
static class AztecCode
{
    /// <summary>The rings around the middle, whose colors alternate: four in a compact symbol and six in a full one.</summary>
    static readonly KnownModule[] s_compact = Rings(4), s_full = Rings(6);

    static KnownModule[] Rings(int radius)
    {
        var known = new List<KnownModule>();
        for (int y = -radius; y <= radius; y++) for (int x = -radius; x <= radius; x++) known.Add(new(x, y, Math.Max(Math.Abs(x), Math.Abs(y)) % 2 == 0));
        return [.. known];
    }

    public static IEnumerable<QrCode> Read(GrayPicture picture)
    {
        // Several lines go through a real middle. The limit keeps pictures quick that are nothing but small spots.
        foreach (var m in Middles(picture).OrderByDescending(m => m.Lines).Take(MostPlaces))
            if (Read(picture, m.At, m.Width, m.Inverted) is { } code) yield return code;
    }

    // ---- finding ----

    internal record struct Place(Point At, float Width, bool Inverted, int Lines);
    const int MostPlaces = 1000;

    /// <summary>Places where seven runs of the same length follow each other across and down. The next ring may touch dark modules of the text.</summary>
    internal static List<Place> Middles(GrayPicture picture)
    {
        List<Place> found = [];
        // The newest place in every column, so that a picture full of small spots is not compared with all places before.
        var newest = new int[picture.Width];
        Array.Fill(newest, -1);
        Span<int> starts = stackalloc int[7];
        for (int y = 0; y < picture.Height; y++)
        {
            var row = picture.Tones.Slice(y * picture.Width, picture.Width);
            int x = row.IndexOfAnyExcept(GrayPicture.Middle);
            for (int count = 1; x >= 0; count++)
            {
                // A pixel between dark and light belongs to the run before it.
                byte tone = row[x], other = tone == GrayPicture.Light ? GrayPicture.Dark : GrayPicture.Light;
                int length = row[x..].IndexOf(other), end = length < 0 ? row.Length : x + length;
                starts[1..].CopyTo(starts);
                starts[^1] = x;
                if (count >= 7 && Even(starts, end))
                {
                    float width = (end - starts[0]) / 7f;
                    var at = new Point((starts[0] + end) / 2f, y + 0.5f);
                    // The colors alternate, so the middle has the other one than the last run.
                    if (Down(picture, at, width, other) is { } middle && !IsKnown(middle, width))
                    {
                        newest[Math.Clamp((int)middle.X, 0, newest.Length - 1)] = found.Count;
                        found.Add(new(middle, width, other == GrayPicture.Light, 1));
                    }
                }
                x = length < 0 ? -1 : end;
            }
        }
        return found;

        bool IsKnown(Point middle, float width)
        {
            float near = width * 0.7f;
            foreach (int i in newest.AsSpan(Math.Max(0, (int)(middle.X - near))..Math.Min(newest.Length, (int)(middle.X + near) + 1)))
            {
                if (i < 0 || Geometry.Distance(found[i].At, middle) >= near) continue;
                found[i] = found[i] with { Lines = found[i].Lines + 1 };
                return true;
            }
            return false;
        }
    }

    /// <summary>Have the seven runs with these beginnings the same length?</summary>
    static bool Even(ReadOnlySpan<int> starts, int end)
    {
        float width = (end - starts[0]) / 7f, limit = width * 0.4f + 0.7f;
        if (width < 1.4f) return false;
        for (int i = 0; i < 7; i++) if (MathF.Abs((i < 6 ? starts[i + 1] : end) - starts[i] - width) > limit) return false;
        return true;
    }

    static Point? Down(GrayPicture picture, Point at, float width, byte tone)
    {
        var tones = picture.Tones;
        int x = Math.Clamp((int)at.X, 0, picture.Width - 1), y = (int)at.Y;
        Span<int> above = stackalloc int[4], below = stackalloc int[4];
        int up = Reach(tones, -1, above), down = Reach(tones, 1, below);
        if (up < 0 || down < 0) return null;
        float height = (up + down + 1) / 7f;
        if (height < width * 0.7f || height > width * 1.4f) return null;
        // The rings are as even down as they are across. Noise hardly ever is.
        float limit = height * 0.4f + 0.7f;
        for (int i = 1; i < 4; i++) if (MathF.Abs(above[i] - above[i - 1] - height) > limit || MathF.Abs(below[i] - below[i - 1] - height) > limit) return null;
        return new Point(at.X, y + 0.5f + (down - up) / 2f);

        // The way through the middle and three rings.
        int Reach(ReadOnlySpan<byte> tones, int step, Span<int> ends)
        {
            byte current = tone;
            for (int distance = 0, changes = 0; ; distance++)
            {
                int row = y + step * (distance + 1);
                byte next = row >= 0 && row < picture.Height ? tones[row * picture.Width + x] : GrayPicture.Middle;
                bool outside = row < 0 || row >= picture.Height;
                if (!outside && (next == current || next == GrayPicture.Middle)) { if (distance > width * 6) return -1; continue; }
                ends[changes] = distance;
                if (++changes == 4) return distance;
                if (outside) return -1;
                current = next;
            }
        }
    }

    // ---- reading ----

    static QrCode? Read(GrayPicture picture, Point middle, float width, bool inverted)
    {
        float sign = inverted ? -1 : 1;
        (float Contrast, ModuleGrid Grid) best = (20, default);
        for (int degrees = -45; degrees < 45; degrees += 3)
        {
            // A line across turned rings is longer than the modules are wide.
            float angle = degrees * MathF.PI / 180, m = width * MathF.Cos(angle), c = MathF.Cos(angle) * m, s = MathF.Sin(angle) * m;
            // The middle of module (0, 0) is the middle of the code.
            ModuleGrid grid = new(new(middle.X - (c - s) / 2, middle.Y - (s + c) / 2), new(c, s), new(-s, c));
            float contrast = sign * grid.Compare(picture, s_compact).Contrast;
            if (contrast > best.Contrast) best = (contrast, grid);
        }
        if (best.Grid.Module < 1) return null;
        var fitted = best.Grid.Fit(picture, s_compact, 4, 4, inverted);
        float level = fitted.Compare(picture, s_compact).Threshold;
        if (fitted.Agreement(picture, s_compact, level, inverted) < 0.95f) return null;
        bool full = fitted.Agreement(picture, s_full, level, inverted) > 0.95f;
        if (full) fitted = fitted.Fit(picture, s_full, 6, 6, inverted);

        // The corners of the next ring tell which side is up.
        int ring = full ? 7 : 5;
        bool Dark(ModuleGrid g, int x, int y) => g.Level(picture, x, y) < level != inverted;
        for (int turn = 0; turn < 4; turn++)
        {
            if (Dark(fitted, -ring, -ring) && Dark(fitted, 1 - ring, -ring) && Dark(fitted, -ring, 1 - ring) && Dark(fitted, ring, -ring) && Dark(fitted, ring, 1 - ring) && !Dark(fitted, ring - 1, -ring)
                && Dark(fitted, ring, ring - 1) && !Dark(fitted, ring, ring) && !Dark(fitted, ring - 1, ring) && !Dark(fitted, -ring, ring) && !Dark(fitted, 1 - ring, ring) && !Dark(fitted, -ring, ring - 1)
                && Mode(full, (x, y) => Dark(fitted, x, y)) is var (layers, words))
            {
                int half = Size(full, layers) / 2;
                if (full)
                {
                    // In a large symbol a small error at the middle grows towards the border. Its reference lines correct that.
                    List<KnownModule> lines = [.. s_full];
                    for (int reach = 16; ; reach += 16)
                    {
                        for (int line = 0; line <= half; line += 16)
                            for (int k = -Math.Min(half, reach); k <= Math.Min(half, reach); k++)
                                if (line <= reach && Math.Max(line, Math.Abs(k)) > Math.Max(6, reach - 16)) foreach (int l in line == 0 ? (ReadOnlySpan<int>)[0] : [line, -line]) { lines.Add(new(l, k, (k & 1) == 0)); lines.Add(new(k, l, (k & 1) == 0)); }
                        // The ring with the size of the symbol crosses the lines.
                        lines.RemoveAll(k => Math.Max(Math.Abs(k.X), Math.Abs(k.Y)) == 7);
                        float corner = Math.Min(half, reach);
                        fitted = fitted.Fit(picture, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lines), corner, corner, inverted);
                        if (reach >= half) break;
                    }
                }
                if (Decode(full, layers, words, (x, y) => Dark(fitted, x, y)) is not { } text) return null;
                var whole = new ModuleGrid(fitted.At(-half, -half), fitted.X, fitted.Y);
                return new QrCode(text, whole.Bounds(2 * half + 1, 2 * half + 1));
            }
            // A quarter turn around the middle of module (0, 0).
            var center = fitted.At(0.5f, 0.5f);
            Point nx = fitted.Y, ny = new(-fitted.X.X, -fitted.X.Y);
            fitted = new ModuleGrid(new(center.X - (nx.X + ny.X) / 2, center.Y - (nx.Y + ny.Y) / 2), nx, ny);
        }
        return null;
    }

    internal static int Size(bool full, int layers)
    {
        int modules = (full ? 14 : 11) + layers * 4;
        return full ? modules + 1 + 2 * ((modules / 2 - 1) / 15) : modules;
    }

    /// <summary>The number of layers and of data words, which stand around the rings.</summary>
    static (int Layers, int Words)? Mode(bool full, Func<int, int, bool> dark)
    {
        int ring = full ? 7 : 5, side = full ? 10 : 7;
        Span<int> words = stackalloc int[side];
        for (int i = 0; i < 4 * side; i++)
        {
            // Clockwise from the upper left corner. In a full symbol the middle of a side belongs to a reference line.
            int k = i % side, along = full ? k - 5 + k / 5 : k - 3;
            var (x, y) = (i / side) switch { 0 => (along, -ring), 1 => (ring, along), 2 => (-along, ring), _ => (-ring, -along) };
            if (dark(x, y)) words[i / 4] |= 8 >> (i % 4);
        }
        if (!GaloisField.Bits4.Correct(words, full ? 6 : 5)) return null;
        int value = 0;
        foreach (int w in words[..(full ? 4 : 2)]) value = value << 4 | w;
        return full ? ((value >> 11) + 1, (value & 0x7FF) + 1) : ((value >> 6) + 1, (value & 0x3F) + 1);
    }

    /// <summary>Reads a symbol whose modules are known, counted from its middle.</summary>
    internal static string? Decode(bool full, int layers, int words, Func<int, int, bool> dark)
    {
        int length = layers <= 2 ? 6 : layers <= 8 ? 8 : layers <= 22 ? 10 : 12;
        var field = length switch { 6 => GaloisField.Bits6, 8 => GaloisField.Bits8, 10 => GaloisField.Bits10, _ => GaloisField.Bits12 };
        int total = ((full ? 112 : 88) + 16 * layers) * layers, count = total / length, skipped = total % length, at = 0;
        if (words >= count) return null;
        var block = new int[count];
        int plain = (full ? 14 : 11) + layers * 4;
        // From outside to inside, every layer goes around the symbol in pairs of modules.
        for (int layer = 0; layer < layers; layer++)
        {
            int side = (layers - layer) * 4 + (full ? 12 : 9);
            for (int turn = 0; turn < 4; turn++)
                for (int j = 0; j < side; j++)
                    for (int k = 0; k < 2; k++, at++)
                    {
                        if (at < skipped) continue;
                        int x = layer * 2 + k, y = layer * 2 + j;
                        for (int t = 0; t < turn; t++) (x, y) = (y, plain - 1 - x);
                        if (dark(Place(x), Place(y))) block[(at - skipped) / length] |= 1 << (length - 1 - (at - skipped) % length);
                    }
        }
        if (!field.Correct(block, count - words)) return null;
        List<bool> bits = [with(capacity: words * length)];
        int most = (1 << length) - 1;
        foreach (int w in block.AsSpan(0, words))
        {
            if (w == 0 || w == most) return null;
            // A word of equal bits would look like a border, so its last bit is a filler.
            int real = w == 1 || w == most - 1 ? length - 1 : length;
            for (int i = 0; i < real; i++) bits.Add((w >> (length - 1 - i) & 1) != 0);
        }
        return Text(bits);

        // Every sixteenth line of a full symbol belongs to the reference grid.
        int Place(int i)
        {
            int middle = plain / 2;
            if (!full) return i - middle;
            return i < middle ? -(middle - 1 - i + (middle - 1 - i) / 15 + 1) : i - middle + (i - middle) / 15 + 1;
        }
    }

    // ---- text ----

    enum Set { Upper, Lower, Mixed, Punctuation, Digit }

    const string Mixed = "\0 \u0001\u0002\u0003\u0004\u0005\u0006\a\b\t\n\v\f\r\u001b\u001c\u001d\u001e\u001f@\\^_`|~\u007f", Punctuation = "\0\r\0\0\0\0!\"#$%&'()*+,-./:;<=>?[]{}", Digits = "\0 0123456789,.";

    static string? Text(List<bool> bits)
    {
        var text = new StringBuilder();
        var bytes = new List<byte>();
        Encoding? encoding = null;
        int at = 0;
        Set set = Set.Upper, back = Set.Upper;
        bool shifted = false;
        int Take(int count) { int v = 0; for (int i = 0; i < count; i++, at++) v = v << 1 | (at < bits.Count && bits[at] ? 1 : 0); return v; }
        void Flush() { if (bytes.Count == 0) return; text.Append(CodeText.Decode(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bytes), encoding)); bytes.Clear(); }
        void Add(string s) { foreach (char c in s) bytes.Add((byte)c); }
        while (at + (set == Set.Digit ? 4 : 5) <= bits.Count)
        {
            int v = Take(set == Set.Digit ? 4 : 5);
            var from = set;
            // A shift holds for one sign only.
            if (shifted) (set, shifted) = (back, false);
            switch (from, v)
            {
                case (Set.Upper or Set.Lower or Set.Mixed, 31):
                    int length = Take(5);
                    if (length == 0) length = Take(11) + 31;
                    if (at + length * 8 > bits.Count) return End();
                    for (; length > 0; length--) bytes.Add((byte)Take(8));
                    break;
                case (not Set.Punctuation, 0): (back, set, shifted) = (set, Set.Punctuation, true); break;
                case (Set.Lower, 28): (back, set, shifted) = (set, Set.Upper, true); break;
                case (Set.Digit, 15): (back, set, shifted) = (set, Set.Upper, true); break;
                case (Set.Upper or Set.Mixed, 28): set = Set.Lower; break;
                case (Set.Upper or Set.Lower, 29): set = Set.Mixed; break;
                case (Set.Upper or Set.Lower, 30): set = Set.Digit; break;
                case (Set.Mixed, 29) or (Set.Punctuation, 31) or (Set.Digit, 14): set = Set.Upper; break;
                case (Set.Mixed, 30): set = Set.Punctuation; break;
                case (Set.Upper or Set.Lower, 1): Add(" "); break;
                case (Set.Upper, _): bytes.Add((byte)('A' + v - 2)); break;
                case (Set.Lower, _): bytes.Add((byte)('a' + v - 2)); break;
                case (Set.Mixed, _): bytes.Add((byte)Mixed[v]); break;
                case (Set.Digit, _): bytes.Add((byte)Digits[v]); break;
                case (Set.Punctuation, 0):
                    int flag = Take(3);
                    if (flag == 7) return null;
                    if (flag == 0) { if (text.Length + bytes.Count > 0) bytes.Add(29); break; }
                    int eci = 0;
                    for (; flag > 0; flag--) if (Take(4) is var digit and >= 2 and <= 11) eci = eci * 10 + digit - 2; else return null;
                    Flush();
                    encoding = CodeText.ForEci(eci);
                    break;
                case (Set.Punctuation, >= 2 and <= 5): Add(v switch { 2 => "\r\n", 3 => ". ", 4 => ", ", _ => ": " }); break;
                default: bytes.Add((byte)Punctuation[v]); break;
            }
        }
        return End();
        string? End() { Flush(); return text.Length == 0 ? null : text.ToString(); }
    }
}
