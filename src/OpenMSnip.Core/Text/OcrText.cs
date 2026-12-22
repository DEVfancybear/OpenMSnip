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
    public static bool IsCjk(char c) => c is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff' or >= '\u3000' and <= '\u303f' or >= '\uff00' and <= '\uffef';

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
        var rows = new List<List<OcrLine>>();
        foreach (var line in lines.OrderBy(l => l.Bounds.Center.Y))
        {
            var row = rows.LastOrDefault();
            if (row is not null)
            {
                float top = row.Average(l => l.Bounds.Y), bottom = row.Average(l => l.Bounds.Bottom);
                float overlap = MathF.Min(bottom, line.Bounds.Bottom) - MathF.Max(top, line.Bounds.Y);
                if (overlap > 0.5f * MathF.Min(bottom - top, line.Bounds.Height)) { row.Add(line); continue; }
            }
            rows.Add([line]);
        }
        foreach (var row in rows) row.Sort((a, b) => a.Bounds.X.CompareTo(b.Bounds.X));
        return rows;
    }

    /// <summary>Finds a vertical gap that no line crosses. Rows that belong together (a table) are not split.</summary>
    static (List<OcrLine> Left, List<OcrLine> Right)? SplitColumns(IReadOnlyList<OcrLine> lines)
    {
        if (lines.Count < 8) return null;
        float left = lines.Min(l => l.Bounds.X), right = lines.Max(l => l.Bounds.Right), height = lines.Average(l => l.Bounds.Height);
        float best = 0, at = 0;
        var edges = lines.Select(l => l.Bounds.Right).Where(x => x > left + (right - left) * 0.25f && x < left + (right - left) * 0.75f).Distinct();
        foreach (float x in edges)
        {
            float next = lines.Where(l => l.Bounds.X >= x).Select(l => l.Bounds.X).DefaultIfEmpty(x).Min();
            if (next - x > best && !lines.Any(l => l.Bounds.X < next - 1 && l.Bounds.Right > x + 1)) (best, at) = (next - x, (x + next) / 2);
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
        float unit = MathF.Max(1, page.Lines.Sum(l => l.Bounds.Width) / Math.Max(1, page.Lines.Sum(l => l.Text.Sum(c => IsCjk(c) ? 2 : 1))));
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

    static bool EndsSentence(string s) => s.TrimEnd() is { Length: > 0 } t && t[^1] is '.' or '!' or '?' or ':' or ';' or '。' or '！' or '？' or '：' or '；';

    static bool StartsList(string s)
    {
        s = s.TrimStart();
        if (s.Length < 2) return false;
        if ("-*•·●○▪■◆→".Contains(s[0])) return true;
        int i = 0;
        while (i < s.Length && i < 3 && char.IsDigit(s[i])) i++;
        return i > 0 && i < s.Length && s[i] is '.' or ')' or '、' or '）' && (i + 1 >= s.Length || !char.IsDigit(s[i + 1]));
    }

    /// <summary>Rows and columns when the lines line up as a table of at least 2 × 2 cells.</summary>
    public static List<string[]>? Table(OcrPage page)
    {
        // Word gaps matter here: a recognizer often returns a whole table row as one line.
        var rows = Rows(page.Lines).Select(Cells).ToList();
        if (rows.Count < 2) return null;
        float height = page.Lines.Average(l => l.Bounds.Height);
        var spans = new List<(float Start, float End)>();
        foreach (var cell in rows.Where(r => r.Count > 1).SelectMany(r => r).OrderBy(c => c.Bounds.X))
        {
            if (spans.Count > 0 && cell.Bounds.X < spans[^1].End + height * 0.3f) spans[^1] = (spans[^1].Start, MathF.Max(spans[^1].End, cell.Bounds.Right));
            else spans.Add((cell.Bounds.X, cell.Bounds.Right));
        }
        if (spans.Count < 2 || rows.Count(r => r.Count >= 2) < MathF.Max(2, rows.Count * 0.6f)) return null;
        var table = new List<string[]>();
        foreach (var row in rows)
        {
            var cells = Enumerable.Repeat("", spans.Count).ToArray();
            foreach (var cell in row)
            {
                int column = Enumerable.Range(0, spans.Count).MinBy(i => cell.Bounds.Center.X < spans[i].Start ? spans[i].Start - cell.Bounds.Center.X : MathF.Max(0, cell.Bounds.Center.X - spans[i].End));
                cells[column] = cells[column].Length == 0 ? cell.Text : cells[column] + " " + cell.Text;
            }
            table.Add(cells);
        }
        return table;
    }

    static List<(string Text, Rect Bounds)> Cells(List<OcrLine> row)
    {
        var cells = new List<(List<string> Words, Rect Bounds)>();
        foreach (var word in row.SelectMany(l => l.Words))
        {
            if (cells.Count > 0 && word.Bounds.X - cells[^1].Bounds.Right < word.Bounds.Height * 1.1f)
            {
                cells[^1].Words.Add(word.Text);
                cells[^1] = (cells[^1].Words, Union(cells[^1].Bounds, word.Bounds));
            }
            else cells.Add(([word.Text], word.Bounds));
        }
        return [.. cells.Select(c => (Join(c.Words), c.Bounds))];
    }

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

    public static string SingleLine(string text) => Join(text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
