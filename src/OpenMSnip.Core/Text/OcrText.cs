using System.Buffers;
using System.Text;
using AwAUI;

namespace OpenMSnip.Core;

public sealed record OcrWord(string Text, Rect Bounds);

public sealed record OcrLine(IReadOnlyList<OcrWord> Words, Rect Bounds)
{
    public string Text { get; } = OcrText.Join(Words.Select(w => w.Text));
}

public sealed record OcrPage(IReadOnlyList<OcrLine> Lines, float Width, float Height)
{
    public bool IsEmpty => Lines.Count == 0;
}

/// <summary>Turns recognized lines into text: reading order, columns, paragraphs, indentation and tables.</summary>
public static class OcrText
{
    static readonly SearchValues<char> s_bullets = SearchValues.Create("-*•·●○▪■◆→"), s_ends = SearchValues.Create(".!?:;。！？：；"), s_afterNumber = SearchValues.Create(".)、）");

    public static bool IsCjk(char c) => c is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff' or >= '\u3000' and <= '\u303f' or >= '\uff00' and <= '\uffef';

    /// <summary>The width of a text in half-width characters.</summary>
    static int Columns(string text)
    {
        int columns = text.Length;
        foreach (char c in text) if (IsCjk(c)) columns++;
        return columns;
    }

    /// <summary>Joins words with a space, except between CJK characters, where the recognizer splits every character.</summary>
    public static string Join(IEnumerable<string> words)
    {
        var sb = new StringBuilder();
        foreach (var w in words.Where(w => w.Length > 0))
        {
            if (sb.Length > 0 && NeedsSpace(sb[^1], w[0])) sb.Append(' ');
            sb.Append(w);
        }
        return sb.ToString();
    }

    internal static bool NeedsSpace(char left, char right) => !IsCjk(left) && !IsCjk(right) || char.IsAsciiLetterOrDigit(left) != char.IsAsciiLetterOrDigit(right) && (char.IsAsciiLetterOrDigit(left) || char.IsAsciiLetterOrDigit(right)) && !IsPunctuation(left) && !IsPunctuation(right);
    static bool IsPunctuation(char c) => char.IsPunctuation(c) || c is >= '\u3000' and <= '\u303f' or >= '\uff00' and <= '\uff0f';

    /// <summary>Lines sorted top to bottom; pieces at the same height form one row from left to right.</summary>
    public static List<List<OcrLine>> Rows(IEnumerable<OcrLine> lines)
    {
        List<List<OcrLine>> rows = [];
        // The sums of the edges in the last row.
        double tops = 0, bottoms = 0;
        foreach (var line in lines.OrderBy(l => l.Bounds.Center.Y))
        {
            if (rows is [.., var row])
            {
                float top = (float)(tops / row.Count), bottom = (float)(bottoms / row.Count);
                float overlap = MathF.Min(bottom, line.Bounds.Bottom) - MathF.Max(top, line.Bounds.Y);
                if (overlap > 0.5f * MathF.Min(bottom - top, line.Bounds.Height))
                {
                    row.Add(line);
                    (tops, bottoms) = (tops + line.Bounds.Y, bottoms + line.Bounds.Bottom);
                    continue;
                }
            }
            rows.Add([line]);
            (tops, bottoms) = (line.Bounds.Y, line.Bounds.Bottom);
        }
        foreach (var row in rows) row.Sort((a, b) => a.Bounds.X.CompareTo(b.Bounds.X));
        return rows;
    }

    /// <summary>Finds a vertical gap that no line crosses. Rows that belong together (a table) are not split.</summary>
    internal static (List<OcrLine> Left, List<OcrLine> Right)? SplitColumns(IReadOnlyList<OcrLine> lines)
    {
        if (lines.Count < 8) return null;
        float left = lines.Min(l => l.Bounds.X), right = lines.Max(l => l.Bounds.Right), height = lines.Average(l => l.Bounds.Height);
        float best = 0, at = 0;
        edges: foreach (var edge in lines)
        {
            float x = edge.Bounds.Right, next = float.MaxValue;
            if (x <= left + (right - left) * 0.25f || x >= left + (right - left) * 0.75f) continue;
            foreach (var l in lines) if (l.Bounds.X >= x) next = MathF.Min(next, l.Bounds.X);
            if (next == float.MaxValue || next - x <= best) continue;
            foreach (var l in lines) if (l.Bounds.X < next - 1 && l.Bounds.Right > x + 1) continue edges;
            (best, at) = (next - x, (x + next) / 2);
        }
        if (best < height * 1.2f) return null;
        var a = lines.Where(l => l.Bounds.Center.X < at).ToList();
        var b = lines.Where(l => l.Bounds.Center.X >= at).ToList();
        if (a.Count < 4 || b.Count < 4) return null;
        // Short cells are a table or a form, long lines are text columns.
        float width = (right - left) / 2;
        return a.Average(l => l.Bounds.Width) > width * 0.5f && b.Average(l => l.Bounds.Width) > width * 0.5f ? (a, b) : null;
    }

    /// <summary>Every recognized row on its own line, with the indentation of the picture.</summary>
    public static string PreserveLines(OcrPage page)
    {
        if (page.IsEmpty) return "";
        if (SplitColumns(page.Lines) is { } columns)
            return PreserveLines(page with { Lines = columns.Left }) + "\n\n" + PreserveLines(page with { Lines = columns.Right });
        var rows = Rows(page.Lines);
        float left = page.Lines.Min(l => l.Bounds.X);
        float unit = MathF.Max(1, page.Lines.Sum(l => l.Bounds.Width) / Math.Max(1, page.Lines.Sum(l => Columns(l.Text))));
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            if (sb.Length > 0) sb.Append('\n');
            int indent = (int)MathF.Round((row[0].Bounds.X - left) / unit);
            sb.Append(' ', indent < 2 ? 0 : Math.Min(indent, 60));
            sb.AppendJoin("  ", row.Select(l => l.Text));
        }
        return sb.ToString();
    }

    /// <summary>Joins wrapped lines into paragraphs.</summary>
    public static string MergeParagraphs(OcrPage page)
    {
        if (page.IsEmpty) return "";
        if (SplitColumns(page.Lines) is { } columns)
            return MergeParagraphs(page with { Lines = columns.Left }) + "\n\n" + MergeParagraphs(page with { Lines = columns.Right });
        return string.Join("\n", Paragraphs(page).Select(p => Join(p.Select(l => l.Text))));
    }

    /// <summary>Joins the wrapped lines of a plain text, such as the answer of a recognition service that tells no places.</summary>
    public static string MergeLines(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).ToList();
        int longest = Math.Max(12, lines.Max(Columns)), previous = 0;
        var paragraphs = new List<StringBuilder>();
        bool open = false;
        foreach (var line in lines)
        {
            // The rows of a Markdown table are kept.
            bool row = line.StartsWith('|');
            if (line.Length > 0 && open && !row && !StartsList(line) && !line.StartsWith('#') && !(EndsSentence(paragraphs[^1].ToString()) && previous * 10 < longest * 8))
            {
                var last = paragraphs[^1];
                if (last.Length > 1 && last[^1] == '-' && char.IsLetter(last[^2]) && char.IsLower(line[0])) last.Length--;
                else if (NeedsSpace(last[^1], line[0])) last.Append(' ');
                last.Append(line);
            }
            else if (line.Length > 0) paragraphs.Add(new StringBuilder(line));
            open = line.Length > 0 && !row;
            previous = Columns(line);
        }
        return string.Join("\n", paragraphs);
    }

    /// <summary>Groups lines that belong to one paragraph. Used for reading and for translation in place.</summary>
    public static List<List<OcrLine>> Paragraphs(OcrPage page)
    {
        var result = new List<List<OcrLine>>();
        float right = page.IsEmpty ? 0 : page.Lines.Max(l => l.Bounds.Right);
        foreach (var row in Rows(page.Lines))
        {
            // Separate cells in one row never merge with the text above.
            if (row.Count > 1) { foreach (var cell in row) result.Add([cell]); continue; }
            var line = row[0];
            var last = result.LastOrDefault();
            if (last is not null && Continues(last, line, right)) last.Add(line); else result.Add([line]);
        }
        return result;
    }

    static bool Continues(List<OcrLine> paragraph, OcrLine line, float right)
    {
        var previous = paragraph[^1];
        float h = previous.Bounds.Height, gap = line.Bounds.Y - previous.Bounds.Bottom;
        if (gap > h * 0.95f || gap < -h * 0.5f || MathF.Abs(line.Bounds.Height - h) > h * 0.35f) return false;
        if (line.Bounds.X > previous.Bounds.X + h * 1.5f && paragraph.Count > 1) return false;
        if (previous.Bounds.X > line.Bounds.X + h * 3 || line.Bounds.X > previous.Bounds.X + h * 3) return false;
        if (StartsList(line.Text)) return false;
        // A line that ends early was not wrapped.
        float reach = MathF.Max(paragraph.Max(l => l.Bounds.Right), line.Bounds.Right);
        bool full = previous.Bounds.Right > reach - h * 4 && previous.Bounds.Width > h * 6;
        if (!full) return false;
        return !(EndsSentence(previous.Text) && previous.Bounds.Right < right - h * 2);
    }

    static bool EndsSentence(string s) => s.AsSpan().TrimEnd() is [.., var last] && s_ends.Contains(last);

    static bool StartsList(string text)
    {
        var s = text.AsSpan().TrimStart();
        if (s.Length < 2) return false;
        if (s_bullets.Contains(s[0])) return true;
        int i = 0;
        while (i < s.Length && i < 3 && char.IsDigit(s[i])) i++;
        return i > 0 && i < s.Length && s_afterNumber.Contains(s[i]) && (i + 1 >= s.Length || !char.IsDigit(s[i + 1]));
    }

    /// <summary>The table of a page, see <see cref="OcrTable.Find"/>.</summary>
    public static List<string[]>? Table(OcrPage page) => OcrTable.Find(page)?.Rows;

    public static Rect Union(Rect a, Rect b)
    {
        float x = MathF.Min(a.X, b.X), y = MathF.Min(a.Y, b.Y);
        return new Rect(x, y, MathF.Max(a.Right, b.Right) - x, MathF.Max(a.Bottom, b.Bottom) - y);
    }

    public static string ToTsv(List<string[]> table) => string.Join("\r\n", table.Select(r => string.Join('\t', r)));

    public static string ToMarkdown(List<string[]> table)
    {
        static string Row(string[] r) => "| " + string.Join(" | ", r.Select(c => c.Replace("|", "\\|"))) + " |";
        return string.Join("\n", (string[])[Row(table[0]), "|" + string.Concat(Enumerable.Repeat(" --- |", table[0].Length)), .. table.Skip(1).Select(Row)]);
    }

    /// <summary>What a reader counts: letters and signs without spaces, and lines that are not empty.</summary>
    public static int Characters(string text) => text.Count(c => !char.IsWhiteSpace(c));
    public static int LineCount(string text) => text.Split('\n').Count(l => !string.IsNullOrWhiteSpace(l));

    public static string SingleLine(string text) => Join(text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
