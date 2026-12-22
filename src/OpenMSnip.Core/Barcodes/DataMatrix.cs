using System.Buffers;
using System.Numerics;
using System.Text;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>Finds and reads Data Matrix codes (ISO/IEC 16022, ECC 200), upright, turned and inverted.</summary>
static class DataMatrix
{
    /// <summary>A symbol: its modules, how often its area is divided by finder lines, and its data and check bytes with the number of blocks.</summary>
    internal readonly record struct Shape(int Rows, int Columns, int Down, int Across, int Data, int Check, int Blocks)
    {
        /// <summary>The data modules without the finder lines around every region.</summary>
        public int MapRows => Rows - 2 * Down;
        public int MapColumns => Columns - 2 * Across;
    }

    internal static readonly Shape[] Shapes =
    [
        new(10, 10, 1, 1, 3, 5, 1), new(12, 12, 1, 1, 5, 7, 1), new(14, 14, 1, 1, 8, 10, 1), new(16, 16, 1, 1, 12, 12, 1), new(18, 18, 1, 1, 18, 14, 1), new(20, 20, 1, 1, 22, 18, 1),
        new(22, 22, 1, 1, 30, 20, 1), new(24, 24, 1, 1, 36, 24, 1), new(26, 26, 1, 1, 44, 28, 1), new(32, 32, 2, 2, 62, 36, 1), new(36, 36, 2, 2, 86, 42, 1), new(40, 40, 2, 2, 114, 48, 1),
        new(44, 44, 2, 2, 144, 56, 1), new(48, 48, 2, 2, 174, 68, 1), new(52, 52, 2, 2, 204, 84, 2), new(64, 64, 4, 4, 280, 112, 2), new(72, 72, 4, 4, 368, 144, 4), new(80, 80, 4, 4, 456, 192, 4),
        new(88, 88, 4, 4, 576, 224, 4), new(96, 96, 4, 4, 696, 272, 4), new(104, 104, 4, 4, 816, 336, 6), new(120, 120, 6, 6, 1050, 408, 6), new(132, 132, 6, 6, 1304, 496, 8), new(144, 144, 6, 6, 1558, 620, 10),
        new(8, 18, 1, 1, 5, 7, 1), new(8, 32, 1, 2, 10, 11, 1), new(12, 26, 1, 1, 16, 14, 1), new(12, 36, 1, 2, 22, 18, 1), new(16, 36, 1, 2, 32, 24, 1), new(16, 48, 1, 2, 49, 28, 1),
    ];

    /// <summary>The finder of a symbol: a solid line at the left and the bottom, a dashed one at the top and the right, and the quiet zone beside the solid lines.</summary>
    static KnownModule[] Border(Shape s)
    {
        List<KnownModule> known = [with(capacity: 3 * (s.Rows + s.Columns))];
        for (int y = 0; y < s.Rows; y++) { known.Add(new(0, y, true)); known.Add(new(s.Columns - 1, y, y % 2 == 1)); known.Add(new(-1, y, false)); }
        for (int x = 1; x < s.Columns - 1; x++) { known.Add(new(x, s.Rows - 1, true)); known.Add(new(x, 0, x % 2 == 0)); known.Add(new(x, s.Rows, false)); }
        return [.. known];
    }

    public static IEnumerable<QrCode> Read(GrayPicture picture, List<InkShape> shapes)
    {
        foreach (var shape in shapes)
            if (Read(picture, shape) is { } code) yield return code;
    }

    /// <summary>The solid lines are one piece of ink with a right angle, and data modules may hang on it.</summary>
    static QrCode? Read(GrayPicture picture, InkShape ink)
    {
        var corners = ink.Outline;
        for (int i = 0; i < corners.Count; i++)
        {
            Point top = corners[i], down = corners[(i + 1) % corners.Count];
            float height = Geometry.Distance(top, down);
            if (height < 10) continue;
            // Pixels cut off the corner, so a short edge may lie between the two long ones.
            for (int next = i + 1; next < i + 4; next++)
            {
                Point from = corners[next % corners.Count], right = corners[(next + 1) % corners.Count];
                if (Geometry.Distance(down, from) > height * 0.15f) break;
                if (Geometry.Distance(from, right) < 10) continue;
                if (Meet(top, down, from, right) is not { } corner) break;
                float ux = top.X - corner.X, uy = top.Y - corner.Y, vx = right.X - corner.X, vy = right.Y - corner.Y, u = MathF.Sqrt(ux * ux + uy * uy), v = MathF.Sqrt(vx * vx + vy * vy);
                // Going on from the upper left corner, the outline turns to the left at the lower left one, at a right angle.
                if (MathF.Abs(ux * vx + uy * vy) <= 0.2f * u * v && ux * vy - uy * vx > 0 && Read(picture, ink.Inverted, top, corner, right, u / v) is { } code) return code;
                break;
            }
        }
        return null;
    }

    /// <summary>Where the lines a-b and c-d cross.</summary>
    static Point? Meet(Point a, Point b, Point c, Point d)
    {
        float ux = b.X - a.X, uy = b.Y - a.Y, vx = d.X - c.X, vy = d.Y - c.Y, cross = ux * vy - uy * vx;
        if (MathF.Abs(cross) < 0.01f) return null;
        float t = ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / cross;
        return new Point(a.X + ux * t, a.Y + uy * t);
    }

    static QrCode? Read(GrayPicture picture, bool inverted, Point top, Point corner, Point right, float ratio)
    {
        (ModuleGrid Grid, Shape Shape, KnownModule[] Border, float Agreement) best = default;
        foreach (var s in Shapes)
        {
            float shape = s.Rows / (float)s.Columns;
            if (ratio > shape * 1.15f || ratio < shape / 1.15f) continue;
            ModuleGrid grid = new(top, new((right.X - corner.X) / s.Columns, (right.Y - corner.Y) / s.Columns), new((corner.X - top.X) / s.Rows, (corner.Y - top.Y) / s.Rows));
            if (grid.Module < 1.4f) continue;
            var border = Border(s);
            var (contrast, threshold) = grid.Compare(picture, border);
            if (contrast * (inverted ? -1 : 1) < 20) continue;
            float agreement = grid.Agreement(picture, border, threshold, inverted);
            if (agreement > best.Agreement) best = (grid, s, border, agreement);
        }
        if (best.Agreement < 0.86f) return null;
        var fitted = best.Grid.Fit(picture, best.Border, best.Shape.Columns, best.Shape.Rows, inverted);
        float level = fitted.Compare(picture, best.Border).Threshold;
        if (fitted.Agreement(picture, best.Border, level, inverted) < 0.94f) return null;
        return Decode(best.Shape, (x, y) => fitted.Level(picture, x, y) < level != inverted) is { } text ? new QrCode(text, fitted.Bounds(best.Shape.Columns, best.Shape.Rows)) : null;
    }

    /// <summary>Reads a symbol whose modules are known. <paramref name="dark"/> takes the column and the row.</summary>
    internal static string? Decode(Shape s, Func<int, int, bool> dark)
    {
        int regionRows = s.MapRows / s.Down, regionColumns = s.MapColumns / s.Across;
        Span<byte> bytes = new byte[s.Data + s.Check];
        foreach (var (at, bit, row, column) in Places(s.MapRows, s.MapColumns))
            if (at < bytes.Length && dark(column + 2 * (column / regionColumns) + 1, row + 2 * (row / regionRows) + 1)) bytes[at] |= (byte)(0x80 >> bit);
        // The bytes are dealt to the blocks in turn, the check bytes after the data.
        var data = new byte[s.Data];
        for (int b = 0; b < s.Blocks; b++)
        {
            var block = new int[(bytes.Length - b + s.Blocks - 1) / s.Blocks];
            for (int i = 0; i < block.Length; i++) block[i] = bytes[b + i * s.Blocks];
            if (!GaloisField.Bits8.Correct(block, s.Check / s.Blocks)) return null;
            for (int i = b, j = 0; i < data.Length; i += s.Blocks, j++) data[i] = (byte)block[j];
        }
        return Text(data);
    }

    /// <summary>Where the bits of every byte lie, by the rule of the standard: bytes in the shape of a chair along diagonals, and special corners.</summary>
    internal static List<(int Byte, int Bit, int Row, int Column)> Places(int rows, int columns)
    {
        List<(int, int, int, int)> places = [with(capacity: rows * columns)];
        var used = new bool[rows * columns];
        int at = 0;
        void Set(int row, int column, int bit)
        {
            if (row < 0) { row += rows; column += 4 - (rows + 4) % 8; }
            if (column < 0) { column += columns; row += 4 - (columns + 4) % 8; }
            used[row * columns + column] = true;
            places.Add((at, bit, row, column));
        }
        void Chair(int r, int c)
        {
            Set(r - 2, c - 2, 0); Set(r - 2, c - 1, 1); Set(r - 1, c - 2, 2); Set(r - 1, c - 1, 3); Set(r - 1, c, 4); Set(r, c - 2, 5); Set(r, c - 1, 6); Set(r, c, 7);
            at++;
        }
        void Corner(ReadOnlySpan<(int Row, int Column)> modules)
        {
            // Negative numbers count from the end.
            for (int i = 0; i < modules.Length; i++) Set(modules[i].Row < 0 ? rows + modules[i].Row : modules[i].Row, modules[i].Column < 0 ? columns + modules[i].Column : modules[i].Column, i);
            at++;
        }
        int row = 4, column = 0;
        do
        {
            if (row == rows && column == 0) Corner([(-1, 0), (-1, 1), (-1, 2), (0, -2), (0, -1), (1, -1), (2, -1), (3, -1)]);
            if (row == rows - 2 && column == 0 && columns % 4 != 0) Corner([(-3, 0), (-2, 0), (-1, 0), (0, -4), (0, -3), (0, -2), (0, -1), (1, -1)]);
            if (row == rows - 2 && column == 0 && columns % 8 == 4) Corner([(-3, 0), (-2, 0), (-1, 0), (0, -2), (0, -1), (1, -1), (2, -1), (3, -1)]);
            if (row == rows + 4 && column == 2 && columns % 8 == 0) Corner([(-1, 0), (-1, -1), (0, -3), (0, -2), (0, -1), (1, -3), (1, -2), (1, -1)]);
            for (; row >= 0 && column < columns; row -= 2, column += 2) if (row < rows && column >= 0 && !used[row * columns + column]) Chair(row, column);
            (row, column) = (row + 1, column + 3);
            for (; row < rows && column >= 0; row += 2, column -= 2) if (row >= 0 && column < columns && !used[row * columns + column]) Chair(row, column);
            (row, column) = (row + 3, column + 1);
        } while (row < rows || column < columns);
        return places;
    }

    // ---- text ----

    const string Basic = "\0\0\0 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ", Signs = "!\"#$%&'()*+,-./:;<=>?@[\\]^_", Letters = "`ABCDEFGHIJKLMNOPQRSTUVWXYZ{|}~\u007f";

    static string? Text(byte[] data)
    {
        List<byte> text = [with(capacity: data.Length * 2)];
        Encoding? encoding = null;
        int i = 0, upper = 0;
        string end = "";
        void Add(int c) { text.Add((byte)(c + upper)); upper = 0; }
        while (i < data.Length)
        {
            int c = data[i++];
            switch (c)
            {
                case 0: return null;
                case <= 128: Add(c - 1); break;
                // Padding: the text is over.
                case 129: i = data.Length; break;
                case <= 229: Add('0' + (c - 130) / 10); Add('0' + (c - 130) % 10); break;
                case 230 or 238 or 239: Triples(c); break;
                case 231: if (!Bytes()) return null; break;
                // GS1 codes start with this sign; later on it separates fields.
                case 232: if (text.Count > 0) Add(29); break;
                case 233: i += 3; break;
                case 234: break;
                case 235: upper = 128; break;
                case 236 or 237: text.AddRange(Encoding.ASCII.GetBytes($"[)>\u001e0{c - 231}\u001d")); end = "\u001e\u0004"; break;
                case 240: Edifact(); break;
                case 241:
                    if (i >= data.Length) return null;
                    int eci = data[i++] - 1;
                    if (eci > 126) { i += eci > 190 ? 2 : 1; eci = -1; }
                    encoding = CodeText.ForEci(eci);
                    break;
                default: return null;
            }
        }
        return text.Count == 0 ? null : CodeText.Decode(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(text), encoding) + end;

        // C40, Text and X12 pack three values into two bytes.
        void Triples(int mode)
        {
            int shift = 0;
            while (i + 1 < data.Length && data[i] != 254)
            {
                int packed = data[i] * 256 + data[i + 1] - 1;
                i += 2;
                foreach (int v in (ReadOnlySpan<int>)[packed / 1600, packed / 40 % 40, packed % 40])
                {
                    if (mode == 238) { Add(v switch { 0 => 13, 1 => '*', 2 => '>', 3 => ' ', < 14 => '0' + v - 4, _ => 'A' + v - 14 }); continue; }
                    switch (shift)
                    {
                        case 0: if (v < 3) { shift = v + 1; continue; } Add(mode == 239 ? char.ToLowerInvariant(Basic[v]) : Basic[v]); break;
                        case 1: Add(v); break;
                        case 2: if (v < Signs.Length) Add(Signs[v]); else if (v == 27) { if (text.Count > 0) Add(29); } else if (v == 30) { shift = 0; upper = 128; continue; } break;
                        // The third set of C40 holds the small letters, that of Text the capitals.
                        case 3: if (v < Letters.Length) Add(mode == 230 && v is > 0 and < 27 ? char.ToLowerInvariant(Letters[v]) : Letters[v]); break;
                    }
                    shift = 0;
                }
            }
            if (i < data.Length && data[i] == 254) i++;
        }

        void Edifact()
        {
            // Four values of six bits in three bytes. 31 ends the mode, and the rest of its byte is skipped.
            while (i + 2 < data.Length)
            {
                int packed = data[i] << 16 | data[i + 1] << 8 | data[i + 2];
                for (int k = 0; k < 4; k++)
                {
                    int v = packed >> (18 - 6 * k) & 63;
                    if (v == 31) { i += Math.Min(3, k + 1); return; }
                    Add(v < 32 ? v + 64 : v);
                }
                i += 3;
            }
        }

        bool Bytes()
        {
            int Next() { int position = i + 1, v = data[i++] - (149 * position % 255 + 1); return v < 0 ? v + 256 : v; }
            if (i >= data.Length) return false;
            int length = Next();
            if (length > 249) { if (i >= data.Length) return false; length = (length - 249) * 250 + Next(); }
            if (length == 0) length = data.Length - i;
            if (i + length > data.Length) return false;
            while (length-- > 0) Add(Next());
            return true;
        }
    }
}
