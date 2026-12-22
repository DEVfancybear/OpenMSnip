using System.Text;

namespace OpenMSnip.Core;

public enum TextSpanKind { Plain, Bold, Code }
public readonly record struct TextSpan(TextSpanKind Kind, string Text);

/// <summary>One line of an answer.</summary>
public closed record MarkdownLine
{
    public sealed record Paragraph(IReadOnlyList<TextSpan> Spans) : MarkdownLine;
    public sealed record Heading(IReadOnlyList<TextSpan> Spans) : MarkdownLine;
    public sealed record Bullet(int Indent, IReadOnlyList<TextSpan> Spans) : MarkdownLine;
    public sealed record Code(string Text) : MarkdownLine;
    public sealed record Blank : MarkdownLine;
}

/// <summary>Reads the few Markdown marks that language models use. Marks that are not closed yet, while an answer arrives, stay visible as text.</summary>
public static class LightMarkdown
{
    public static List<MarkdownLine> Parse(string text)
    {
        var result = new List<MarkdownLine>();
        bool code = false;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var body = line.TrimStart(' ', '\t');
            if (body.StartsWith("```", StringComparison.Ordinal)) { code = !code; continue; }
            if (code) { result.Add(new MarkdownLine.Code(line)); continue; }
            if (body.Length == 0) { result.Add(new MarkdownLine.Blank()); continue; }
            int marks = body.TakeWhile(c => c == '#').Count();
            if (marks is >= 1 and <= 4 && body.Length > marks + 1 && body[marks] == ' ') { result.Add(new MarkdownLine.Heading(Spans(body[(marks + 1)..].Trim()))); continue; }
            int indent = line[..^body.Length].Sum(c => c == '\t' ? 2 : 1) / 2;
            result.Add(body.Length > 1 && body[0] is '-' or '*' or '•' && body[1] == ' ' ? new MarkdownLine.Bullet(Math.Min(indent, 2), Spans(body[2..])) : new MarkdownLine.Paragraph(Spans(line)));
        }
        return result;
    }

    static List<TextSpan> Spans(string line)
    {
        var spans = new List<TextSpan>();
        var plain = new StringBuilder();
        void Add(TextSpanKind kind, string text)
        {
            if (plain.Length > 0) { spans.Add(new TextSpan(TextSpanKind.Plain, plain.ToString())); plain.Clear(); }
            spans.Add(new TextSpan(kind, text));
        }
        for (int i = 0; i < line.Length; i++)
        {
            var mark = line[i] == '`' ? "`" : line[i] == '*' && i + 1 < line.Length && line[i + 1] == '*' ? "**" : "";
            int from = i + mark.Length, to = mark.Length > 0 && from < line.Length ? line.IndexOf(mark, from, StringComparison.Ordinal) : -1;
            if (to > from) { Add(mark == "`" ? TextSpanKind.Code : TextSpanKind.Bold, line[from..to]); i = to + mark.Length - 1; }
            else plain.Append(line[i]);
        }
        if (plain.Length > 0) spans.Add(new TextSpan(TextSpanKind.Plain, plain.ToString()));
        return spans;
    }

    /// <summary>The text without marks, for the clipboard of programs that do not know Markdown.</summary>
    public static string Plain(string text)
    {
        static string Join(IReadOnlyList<TextSpan> spans) => string.Concat(spans.Select(s => s.Text));
        return string.Join("\n", Parse(text).Select(l => l switch
        {
            MarkdownLine.Paragraph p => Join(p.Spans), MarkdownLine.Heading h => Join(h.Spans), MarkdownLine.Bullet b => new string(' ', b.Indent * 2) + "- " + Join(b.Spans),
            MarkdownLine.Code c => c.Text, MarkdownLine.Blank => "",
        }));
    }
}
