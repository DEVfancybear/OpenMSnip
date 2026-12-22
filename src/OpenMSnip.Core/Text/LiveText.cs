using System.Text;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>A place between two characters of a recognized line.</summary>
public readonly record struct LivePosition(int Line, int Char) : IComparable<LivePosition>
{
    public int CompareTo(LivePosition other) => Line != other.Line ? Line.CompareTo(other.Line) : Char.CompareTo(other.Char);
}

public enum LiveLinkKind { Web, Mail, Code }

/// <summary>Something in a picture that can be opened or copied with one click. <paramref name="Target"/> is the address, or null for a code without a link.</summary>
public sealed record LiveLink(LiveLinkKind Kind, string Text, string? Target, Rect Bounds);

/// <summary>The recognized text of a picture, addressed by characters: where they are, which belong to a word, and where the links are.</summary>
public sealed class LiveText
{
    /// <summary><paramref name="Edges"/> holds the left side of every character and the right side of the last one.</summary>
    sealed record Line(string Text, Rect Bounds, float[] Edges, int Row)
    {
        public int CaretAt(float x)
        {
            for (int i = 0; i < Text.Length; i++) if (x < (Edges[i] + Edges[i + 1]) / 2) return Snap(i);
            return Text.Length;
        }

        /// <summary>A character of two code units is never cut.</summary>
        public int Snap(int i) => i > 0 && i < Text.Length && char.IsLowSurrogate(Text[i]) ? i + 1 : i;
        public Rect Span(int from, int to) => new(Edges[from], Bounds.Y, MathF.Max(0, Edges[to] - Edges[from]), Bounds.Height);
    }

    readonly List<Line> _lines = [];

    public LiveText(OcrPage page, IReadOnlyList<QrCode> codes)
    {
        foreach (var (row, lines) in OcrText.Rows(page.Lines).Index())
            foreach (var line in lines) if (Create(line, row) is { } created) _lines.Add(created);
        List<LiveLink> links = [.. codes.Where(c => c.Text.Trim().Length > 0).Select(c => new LiveLink(LiveLinkKind.Code, c.Text, Address(c.Text.Trim())?.Target, c.Bounds))];
        foreach (var line in _lines) links.AddRange(LinksIn(line));
        Links = links;
    }

    /// <summary>Web and mail addresses in the text, and every code.</summary>
    public IReadOnlyList<LiveLink> Links { get; }
    public bool HasText => _lines.Count > 0;
    public LivePosition Start => default;
    public LivePosition End => _lines.Count == 0 ? default : new(_lines.Count - 1, _lines[^1].Text.Length);

    static Line? Create(OcrLine line, int row)
    {
        var text = new StringBuilder();
        var edges = new List<float>();
        foreach (var word in line.Words)
        {
            if (word.Text.Length == 0) continue;
            // The recognizer tells the box of a word only. Its characters share the width by their usual proportions.
            float total = word.Text.Sum(Width), x = word.Bounds.X;
            if (edges.Count == 0) edges.Add(x);
            else if (OcrText.NeedsSpace(text[^1], word.Text[0])) { text.Append(' '); edges.Add(MathF.Max(edges[^1], x)); }
            else edges[^1] = MathF.Max(edges[^1], x);
            foreach (char c in word.Text) edges.Add(x += word.Bounds.Width * Width(c) / total);
            text.Append(word.Text);
        }
        return text.Length == 0 ? null : new Line(text.ToString(), line.Bounds, [.. edges], row);
    }

    static float Width(char c) => c switch
    {
        'i' or 'l' or 'j' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' => 0.5f,
        't' or 'f' or 'r' or '(' or ')' or '[' or ']' or '-' or '/' or '"' => 0.65f,
        'm' or 'w' or 'M' or 'W' or '@' or '%' => 1.5f,
        _ when OcrText.IsCjk(c) => 1.8f,
        _ => char.IsUpper(c) ? 1.25f : 1,
    };

    // ---- places ----

    /// <summary>The character under a point, or null when there is no text.</summary>
    public LivePosition? At(Point p, float margin = 0)
    {
        int best = -1;
        for (int i = 0; i < _lines.Count; i++)
            if (_lines[i].Bounds.Inflate(margin).Contains(p) && (best < 0 || Off(i) < Off(best))) best = i;
        return best < 0 ? null : new(best, _lines[best].CaretAt(p.X));
        float Off(int i) => MathF.Abs(_lines[i].Bounds.Center.Y - p.Y);
    }

    /// <summary>The place in the text that is next to a point anywhere in the picture.</summary>
    public LivePosition Nearest(Point p)
    {
        if (_lines.Count == 0) return default;
        // Above and below everything the selection reaches to the very start and end.
        if (p.Y < _lines.Min(l => l.Bounds.Y) - _lines[0].Bounds.Height / 2) return Start;
        if (p.Y > _lines.Max(l => l.Bounds.Bottom) + _lines[^1].Bounds.Height / 2) return End;
        int line = Enumerable.Range(0, _lines.Count).MinBy(i => (Distance(p.Y, _lines[i].Bounds.Y, _lines[i].Bounds.Bottom), Distance(p.X, _lines[i].Bounds.X, _lines[i].Bounds.Right)));
        return new(line, _lines[line].CaretAt(p.X));
        static float Distance(float v, float low, float high) => MathF.Max(0, MathF.Max(low - v, v - high));
    }

    public LiveLink? LinkAt(Point p, float margin = 0) => Links.FirstOrDefault(l => l.Bounds.Inflate(margin).Contains(p));

    /// <summary>The word around a place. A run of punctuation counts as single characters.</summary>
    public (LivePosition From, LivePosition To) Word(LivePosition at)
    {
        if (_lines.Count == 0) return default;
        var text = _lines[at.Line].Text;
        int from = Math.Min(at.Char, text.Length - 1);
        if (char.IsLowSurrogate(text[from]) && from > 0) from--;
        int to = from + (char.IsHighSurrogate(text[from]) && from + 1 < text.Length ? 2 : 1);
        if (Class(text[from]) is { } kind && kind != ' ')
        {
            while (from > 0 && Class(text[from - 1]) == kind) from--;
            while (to < text.Length && Class(text[to]) == kind) to++;
        }
        return (new(at.Line, from), new(at.Line, to));
    }

    /// <summary>The whole visual row around a place, also when the recognizer returned it in pieces.</summary>
    public (LivePosition From, LivePosition To) Row(LivePosition at)
    {
        if (_lines.Count == 0) return default;
        int row = _lines[at.Line].Row, last = _lines.FindLastIndex(l => l.Row == row);
        return (new(_lines.FindIndex(l => l.Row == row), 0), new(last, _lines[last].Text.Length));
    }

    /// <summary>Letters of alphabets, CJK characters, or null for everything that stands alone.</summary>
    static char? Class(char c) => char.IsWhiteSpace(c) ? ' ' : OcrText.IsCjk(c) && char.IsLetter(c) ? 'c' : char.IsLetterOrDigit(c) || c == '_' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark ? 'a' : null;

    // ---- a selected range ----

    IEnumerable<(Line Line, int From, int To)> Parts(LivePosition a, LivePosition b)
    {
        var (from, to) = a.CompareTo(b) <= 0 ? (a, b) : (b, a);
        for (int i = from.Line; i <= to.Line && i < _lines.Count; i++)
        {
            int start = i == from.Line ? from.Char : 0, end = i == to.Line ? to.Char : _lines[i].Text.Length;
            if (end > start) yield return (_lines[i], start, end);
        }
    }

    public IEnumerable<Rect> Boxes(LivePosition a, LivePosition b) => Parts(a, b).Select(p => p.Line.Span(p.From, p.To));

    public string Text(LivePosition a, LivePosition b)
    {
        var sb = new StringBuilder();
        int row = -1;
        foreach (var (line, from, to) in Parts(a, b))
        {
            if (sb.Length > 0) sb.Append(line.Row == row ? OcrText.NeedsSpace(sb[^1], line.Text[from]) ? " " : "" : "\n");
            sb.Append(line.Text, from, to - from);
            row = line.Row;
        }
        return sb.ToString();
    }

    // ---- links ----

    static IEnumerable<LiveLink> LinksIn(Line line)
    {
        for (int i = 0; i < line.Text.Length;)
        {
            if (char.IsWhiteSpace(line.Text[i])) { i++; continue; }
            int from = i;
            while (i < line.Text.Length && !char.IsWhiteSpace(line.Text[i])) i++;
            int to = i;
            // Brackets and the full stop around an address are not a part of it.
            while (from < to && "([{\"<'「『（【《".Contains(line.Text[from])) from++;
            while (to > from && ")]}\">'.,;:!?，。；：！？、」』）】》".Contains(line.Text[to - 1])) to--;
            if (Address(line.Text[from..to]) is { } address) yield return new LiveLink(address.Kind, line.Text[from..to], address.Target, line.Span(from, to));
        }
    }

    /// <summary>The address in a code that holds nothing else, or null.</summary>
    public static string? WebAddress(string text) => Address(text.Trim()) is (LiveLinkKind.Web, var target) ? target : null;

    /// <summary>Reads a web or mail address. Anything else must not look like something to open.</summary>
    static (LiveLinkKind Kind, string Target)? Address(string text)
    {
        if (text.Length is < 5 or > 2000 || text.Any(char.IsWhiteSpace)) return null;
        var web = text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + text : text;
        if (web.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || web.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(web, UriKind.Absolute, out var uri) && uri.Host.Contains('.') ? (LiveLinkKind.Web, web) : null;
        int at = text.IndexOf('@');
        return at > 0 && at == text.LastIndexOf('@') && text.IndexOf('.', at) is int dot && dot > at + 1 && dot < text.Length - 1 && !text.Contains(':') && !text.Contains('/') ? (LiveLinkKind.Mail, "mailto:" + text) : null;
    }
}
