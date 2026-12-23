using System.Numerics;
using System.Text;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>Reads PDF417 codes (ISO/IEC 15438): rows of bars, each with an error-corrected part of the text.</summary>
static class Pdf417
{
    /// <summary>The patterns of the standard: four bars and four spaces of one to six modules, 17 together. This is one bit for every pattern that is possible, sorted by the distances between its edges; a set bit means that the pattern is used.</summary>
    const string Used = "/00/0D/Dxf99f/H89/9X/X1//f9X/1RVQf/Q/1P13//PXVXiD16qDvT//3y210vXau9//9er073X/+u3UoqlKAA++r/r7//vLbmo9ts7v/726vL11Wm0ju2r7/+23+tXNrt6/97923qqlUlAABN/f//33t1eXe3//V2/Wq5tdvf/3fu2/u1uz//37f9d9VVVUATVV8/2c39+u3eut7+7f1/13vv//gAAAAAAAAAAAAAAAAAAAAAAAAAP////////3+////////7//////////////+/P///////v//322/12/12/127v//vfvfvfvf//fv9+/////z////////73737373///f939v9v9v///////////////39/f3/////////////v////////////Pz/////3/wP/n/3///+/+//////////7//9///////12/9/////+9////7//////////vf////+u39v///vf//9/////f//v//+7////12/t///+9///3///z////v///e///9dv7f//vf/+//j////+//9v//v7f////////f/////8AA==";
    const int Values = 929;

    static readonly Lazy<(Dictionary<int, (int Cluster, int Value)> Meanings, int[][] Patterns)> s_table = new(Load);

    /// <summary>Eight widths as one number, for each of the three sets of patterns that take turns from row to row.</summary>
    internal static int[][] Patterns => s_table.Value.Patterns;

    static (Dictionary<int, (int, int)>, int[][]) Load()
    {
        var used = Convert.FromBase64String(Used);
        Dictionary<int, (int, int)> meanings = [with(capacity: 3 * Values)];
        var patterns = new int[3][];
        var possible = new List<(int Order, int Pattern)>[3];
        for (int c = 0; c < 3; c++) possible[c] = [with(capacity: 1500)];
        Span<int> w = stackalloc int[8];
        for (int n = 0; n < 6 * 6 * 6 * 6 * 6 * 6 * 6; n++)
        {
            int sum = 0;
            for (int i = 6, rest = n; i >= 0; i--, rest /= 6) sum += w[i] = rest % 6 + 1;
            w[7] = 17 - sum;
            int cluster = (w[0] - w[2] + w[4] - w[6] + 9) % 9, order = 0, pattern = 0;
            if (w[7] is < 1 or > 6 || cluster % 3 != 0) continue;
            for (int i = 1; i < 6; i++) order = order * 13 + w[i] + w[i + 1];
            foreach (int v in w) pattern = pattern * 10 + v;
            // Patterns with the same distances are sorted by the widths of their inner parts.
            possible[cluster / 3].Add((order * 7 + w[1], pattern));
        }
        int bit = 0;
        for (int c = 0; c < 3; c++)
        {
            possible[c].Sort();
            List<int> list = [with(capacity: Values)];
            foreach (var (_, pattern) in possible[c])
            {
                if ((used[bit >> 3] >> (7 - (bit & 7)) & 1) != 0) { meanings[pattern] = (c, list.Count); list.Add(pattern); }
                bit++;
            }
            patterns[c] = [.. list];
        }
        return (meanings, patterns);
    }

    // ---- finding ----

    /// <summary>A place where a scan line crosses the bars at the beginning of the rows.</summary>
    public readonly record struct Beginning(Point At, Point Step, float Module);

    /// <summary>Is parts[1] the first bar of a row?</summary>
    public static float? Starts(ReadOnlySpan<float> parts)
    {
        if (parts.Length < 40 || parts[1] < parts[2] * 5) return null;
        float module = Sum(parts[1..9]) / 17;
        return parts[0] > module * 1.5f && Fits(parts[1..], module, [8, 1, 1, 1, 1, 1, 1, 3]) ? module : null;
    }

    static float Sum(ReadOnlySpan<float> parts)
    {
        float sum = 0;
        foreach (float p in parts) sum += p;
        return sum;
    }

    static bool Fits(ReadOnlySpan<float> parts, float module, ReadOnlySpan<byte> pattern)
    {
        for (int i = 0; i < pattern.Length; i++) if (MathF.Abs(parts[i] / module - pattern[i]) > 0.75f) return false;
        return true;
    }

    public static IEnumerable<QrCode> Read(GrayPicture picture, List<Beginning> beginnings)
    {
        while (beginnings.Count > 0)
        {
            var first = beginnings[0];
            // All lines in the same direction that begin near each other belong to one code.
            var group = new List<Beginning> { first };
            beginnings.RemoveAt(0);
            for (bool grown = true; grown;)
            {
                grown = false;
                for (int i = beginnings.Count - 1; i >= 0; i--)
                {
                    var b = beginnings[i];
                    if (b.Step.X * first.Step.X + b.Step.Y * first.Step.Y < 0.99f || !group.Any(g => Geometry.Distance(g.At, b.At) < 14 * first.Module)) continue;
                    group.Add(b);
                    beginnings.RemoveAt(i);
                    grown = true;
                }
            }
            if (group.Count >= 3 && ReadGroup(picture, group) is { } code) yield return code;
        }
    }

    // ---- reading ----

    static QrCode? ReadGroup(GrayPicture picture, List<Beginning> group)
    {
        // The beginnings lie on the left edge, and the rows run at a right angle to it. Lines through a corner begin
        // beside the edge, so the middle one of several slopes counts and not their mean.
        Point scan = group[0].Step, across = new(-scan.Y, scan.X);
        group.Sort((a, b) => Along(a.At, across).CompareTo(Along(b.At, across)));
        int half = group.Count / 2;
        List<float> slopes = [with(capacity: group.Count - half)];
        for (int i = 0; i + half < group.Count; i++)
        {
            Point from = group[i].At, to = group[i + half].At, way = new(to.X - from.X, to.Y - from.Y);
            slopes.Add(MathF.Atan2(Along(way, scan), Along(way, across)));
        }
        slopes.Sort();
        var (sin, cos) = MathF.SinCos(slopes[slopes.Count / 2]);
        Point edge = new(across.X * cos + scan.X * sin, across.Y * cos + scan.Y * sin), step = new(edge.Y, -edge.X);
        float toward = Along(step, scan);
        group.Sort((a, b) => Along(a.At, step).CompareTo(Along(b.At, step)));
        var (mx, my) = (group[half].At.X, group[half].At.Y);
        if (toward < 0.8f) return null;
        float module = group.Average(b => b.Module) * toward, reach = 0;
        foreach (var b in group) reach = MathF.Max(reach, MathF.Abs((b.At.X - mx) * edge.X + (b.At.Y - my) * edge.Y));

        var votes = new Dictionary<(int Row, int Column, int Value), int>();
        var sizes = new Dictionary<(int Kind, int Value), int>();
        Rect? bounds = null;
        using var line = new ScanLine();
        for (float along = -reach - 14 * module; along <= reach + 14 * module; along += MathF.Max(1, module * 0.8f))
        {
            var start = new Point(mx + edge.X * along - step.X * 5 * module, my + edge.Y * along - step.Y * 5 * module);
            line.Trace(picture, start, step, (int)Math.Min(module * 600, Room(picture, start, step)));
            if (Row(line, module, votes, sizes) is not var (from, to)) continue;
            foreach (var p in (ReadOnlySpan<Point>)[line.At(from), line.At(to)]) bounds = bounds is { } b ? OcrText.Union(b, new Rect(p.X, p.Y, 0, 0)) : new Rect(p.X, p.Y, 0, 0);
        }
        int Most(int kind) => sizes.Where(s => s.Key.Kind == kind).OrderByDescending(s => s.Value).Select(s => s.Key.Value).FirstOrDefault(-1);
        int third = Most(0), rest = Most(1), columns = Most(2) + 1;
        if (bounds is not { } box || third < 0 || rest < 0 || columns < 1) return null;
        int rows = third * 3 + rest % 3 + 1, check = 2 << (rest / 3), total = rows * columns;
        if (rest / 3 > 8 || total > 928 || check >= total) return null;
        var words = new int[total];
        foreach (var cell in votes.Where(v => v.Key.Row < rows && v.Key.Column < columns).GroupBy(v => v.Key.Row * columns + v.Key.Column)) words[cell.Key] = cell.MaxBy(v => v.Value).Key.Value;
        if (!GaloisField.Below929.Correct(words, check) || words[0] < 1 || words[0] > total - check) return null;
        return Text(words.AsSpan(1, words[0] - 1)) is { Length: > 0 } text ? new QrCode(text, box) : null;
    }

    static float Along(Point a, Point direction) => a.X * direction.X + a.Y * direction.Y;

    static float Room(GrayPicture picture, Point at, Point step)
    {
        // Lines may begin a little outside of the picture.
        float x = step.X > 0.001f ? (picture.Width - at.X) / step.X : step.X < -0.001f ? at.X / -step.X : float.MaxValue, y = step.Y > 0.001f ? (picture.Height - at.Y) / step.Y : step.Y < -0.001f ? at.Y / -step.Y : float.MaxValue;
        return MathF.Max(1, MathF.Min(x, y));
    }

    /// <summary>Reads one line and notes every word that it finds. Returns the first and the last part of the row.</summary>
    static (int From, int To)? Row(ScanLine line, float module, Dictionary<(int, int, int), int> votes, Dictionary<(int, int), int> sizes)
    {
        var parts = line.Runs;
        int at = 1;
        while (at < 9 && at + 9 < parts.Length && !(MathF.Abs(Sum(parts.Slice(at, 8)) / 17 / module - 1) < 0.25f && Fits(parts[at..], Sum(parts.Slice(at, 8)) / 17, [8, 1, 1, 1, 1, 1, 1, 3]))) at += 2;
        if (at >= 9 || at + 9 >= parts.Length) return null;
        int from = at;
        module = Sum(parts.Slice(at, 8)) / 17;
        var words = new List<(int Cluster, int Value)?>();
        for (at += 8; at + 8 < parts.Length && words.Count < 33; at += 8)
        {
            if (Fits(parts[at..], module, [7, 1, 1, 3, 1, 1, 1, 2, 1])) break;
            float width = Sum(parts.Slice(at, 8));
            if (MathF.Abs(width / 17 / module - 1) > 0.2f) return null;
            words.Add(Word(parts.Slice(at, 8), width));
        }
        // Between the indicators on both sides is at least one word.
        if (at + 8 >= parts.Length || words.Count < 3 || !Fits(parts[at..], module, [7, 1, 1, 3, 1, 1, 1, 2, 1])) return null;
        (int Cluster, int Value)? left = words[0], right = words[^1];
        if ((left ?? right) is not { } side) return null;
        int row = side.Value / 30 * 3 + side.Cluster;
        // The indicators take turns in telling the rows, the error correction and the columns.
        if (left is { } l) Vote(sizes, (l.Cluster, l.Value % 30));
        if (right is { } r) Vote(sizes, ((r.Cluster + 2) % 3, r.Value % 30));
        for (int i = 1; i < words.Count - 1; i++)
            if (words[i] is var (cluster, value))
            {
                // A line that is not quite straight reaches the row above or below.
                int near = row + (cluster - side.Cluster + 4) % 3 - 1;
                if (near >= 0) Vote(votes, (near, i - 1, value));
            }
        return (from, at + 9);
        static void Vote<T>(Dictionary<T, int> all, T what) where T : notnull => all[what] = all.GetValueOrDefault(what) + 1;
    }

    static (int Cluster, int Value)? Word(ReadOnlySpan<float> parts, float width)
    {
        // Every one of the 17 modules takes the color at its middle.
        Span<int> widths = stackalloc int[8];
        float end = parts[0];
        for (int m = 0, part = 0; m < 17; m++)
        {
            float middle = (m + 0.5f) * width / 17;
            while (part < 7 && middle > end) end += parts[++part];
            widths[part]++;
        }
        int pattern = 0;
        foreach (int w in widths) pattern = w > 6 ? 0 : pattern * 10 + w;
        return s_table.Value.Meanings.TryGetValue(pattern, out var meaning) ? meaning : null;
    }

    // ---- text ----

    const string Mixed = "0123456789&\r\t,:#-.$/+%*=^", Punctuation = ";<>@[\\]_`~!\r\t,:\n-.$/\"|*()?{}'";

    internal static string? Text(ReadOnlySpan<int> words)
    {
        List<byte> bytes = [with(capacity: words.Length * 2)];
        var text = new StringBuilder();
        Encoding? encoding = null;
        void Flush() { if (bytes.Count == 0) return; text.Append(CodeText.Decode(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bytes), encoding)); bytes.Clear(); }
        // A code begins in the text mode, whose values stand in pairs.
        var pairs = new List<int>();
        int set = 0;
        for (int i = 0, mode = 900; i < words.Length;)
        {
            int word = words[i];
            if (word >= 900)
            {
                i++;
                switch (word)
                {
                    case 900 or 901 or 902 or 924: Letters(); mode = word; set = 0; break;
                    case 913: Letters(); if (i < words.Length) bytes.Add((byte)words[i++]); break;
                    case 927: Letters(); Flush(); if (i < words.Length) encoding = CodeText.ForEci(words[i++]); break;
                    case 926: i += 2; break;
                    case 925: i++; break;
                    // Parts of a larger document name their place at the end.
                    case 928 or 923 or 922: i = words.Length; break;
                    default: return null;
                }
                continue;
            }
            int end = i;
            while (end < words.Length && words[end] < 900) end++;
            var run = words[i..end];
            i = end;
            switch (mode)
            {
                case 900: foreach (int w in run) { pairs.Add(w / 30); pairs.Add(w % 30); } break;
                case 902:
                    for (; run.Length > 0; run = run[Math.Min(15, run.Length)..])
                    {
                        var number = BigInteger.Zero;
                        foreach (int w in run[..Math.Min(15, run.Length)]) number = number * 900 + w;
                        // A leading one keeps the zeros at the front.
                        var digits = number.ToString();
                        if (digits[0] != '1') return null;
                        bytes.AddRange(Encoding.ASCII.GetBytes(digits[1..]));
                    }
                    break;
                default:
                    // Five words are six bytes. In mode 901 the last ones, up to five, are single bytes.
                    int groups = mode == 924 ? run.Length / 5 : (run.Length - 1) / 5;
                    for (int g = 0; g < groups; g++)
                    {
                        long number = 0;
                        foreach (int w in run.Slice(g * 5, 5)) number = number * 900 + w;
                        for (int shift = 40; shift >= 0; shift -= 8) bytes.Add((byte)(number >> shift));
                    }
                    foreach (int w in run[(groups * 5)..]) bytes.Add((byte)w);
                    break;
            }
        }
        Letters();
        Flush();
        return text.ToString();

        // 0 capitals, 1 small letters, 2 digits and signs, 3 punctuation. A shift holds for one value.
        void Letters()
        {
            int shift = -1;
            foreach (int v in pairs)
            {
                int now = shift >= 0 ? shift : set;
                shift = -1;
                switch (now, v)
                {
                    case (0 or 1 or 2, 26): bytes.Add((byte)' '); break;
                    case (0 or 1, < 26): bytes.Add((byte)((now == 0 ? 'A' : 'a') + v)); break;
                    case (0 or 1 or 2, 29): shift = 3; break;
                    case (0, 27) or (2, 27): set = 1; break;
                    case (1, 27): shift = 0; break;
                    case (0 or 1, 28): set = 2; break;
                    case (2, 28) or (3, 29): set = 0; break;
                    case (2, 25): set = 3; break;
                    case (2, _): bytes.Add((byte)Mixed[v]); break;
                    case (_, _): if (v < Punctuation.Length) bytes.Add((byte)Punctuation[v]); break;
                }
            }
            pairs.Clear();
        }
    }
}
