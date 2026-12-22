using System.Text;
using System.Text.RegularExpressions;
using AwAUI;

namespace OpenMSnip.Core;

public enum SensitiveKind { ApiKey, Email, Phone, IdCard, IpAddress, BankCard }

/// <summary>Finds private data in recognized text so that it can be covered before sharing.</summary>
public static partial class SensitiveText
{
    [GeneratedRegex(@"\b(?:sk|pk|rk|gh[pousr]|github_pat|glpat|xox[abeoprs]|hf|npm|key)[-_][A-Za-z0-9_\-]{12,}|\bAKIA[0-9A-Z]{16}\b|\bAIza[0-9A-Za-z_\-]{30,}|\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]*|(?<=\bBearer\s+)[A-Za-z0-9._~+/=\-]{16,}|(?<=(?:password|passwd|token|secret|api[_ ]?key)\s*[:=]\s*[""']?)[^\s""']{6,}", RegexOptions.IgnoreCase)]
    private static partial Regex ApiKey();
    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+\s?[@＠]\s?[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")] private static partial Regex Email();
    /// <summary>Text recognition likes to read the @ as a letter, a zero or a round sign. That is safe to guess only in front of well-known providers.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9._%+\-])[A-Za-z0-9._%+\-]{2,}?\s?[0OQ©®]\s?(?:gmail|googlemail|outlook|hotmail|yahoo|icloud|qq|foxmail|163|126|yeah|sina|sohu|aliyun|protonmail|proton)\s?\.\s?(?:com|cn|net|me)\b(?:\.[a-z]{2})?")] private static partial Regex MisreadEmail();
    [GeneratedRegex(@"(?<![\d.])(?:(?:\+|00)\d{1,3}[\s\-]?)?(?:1[3-9]\d[\s\-]?\d{4}[\s\-]?\d{4}|\(?0\d{1,3}\)?[\s\-.]?\d{3,4}[\s\-.]?\d{3,4}|\(?[2-9]\d{2}\)?[\s\-.]\d{3}[\s\-.]\d{4})(?![\d.])")] private static partial Regex Phone();
    [GeneratedRegex(@"(?<!\d)[1-9]\d{5}(?:19|20)\d{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])\d{3}[\dXx](?!\d)")] private static partial Regex IdCard();
    [GeneratedRegex(@"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])")] private static partial Regex Ip();
    [GeneratedRegex(@"(?<!\d)\d(?:[ \-]?\d){12,18}(?!\d)")] private static partial Regex Card();

    static bool IsCard(string s)
    {
        int sum = 0, n = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            if (!char.IsAsciiDigit(s[i])) continue;
            int d = s[i] - '0';
            if (n++ % 2 == 1 && (d *= 2) > 9) d -= 9;
            sum += d;
        }
        // One misread digit breaks the checksum, so numbers as long as a card are covered without it.
        return n is >= 16 and <= 19 || n >= 13 && sum % 10 == 0;
    }

    public static List<(SensitiveKind Kind, Range Range)> Find(string text)
    {
        var found = new List<(SensitiveKind Kind, Range Range)>();
        void Add(SensitiveKind kind, Regex regex, Func<string, bool>? accept = null)
        {
            foreach (Match m in regex.Matches(text))
            {
                if (accept is not null && !accept(m.Value)) continue;
                if (found.Any(f => f.Range.Start.Value < m.Index + m.Length && f.Range.End.Value > m.Index)) continue;
                found.Add((kind, m.Index..(m.Index + m.Length)));
            }
        }
        Add(SensitiveKind.ApiKey, ApiKey());
        Add(SensitiveKind.Email, Email());
        Add(SensitiveKind.Email, MisreadEmail());
        Add(SensitiveKind.IdCard, IdCard());
        Add(SensitiveKind.BankCard, Card(), IsCard);
        Add(SensitiveKind.IpAddress, Ip(), s => s is not "127.0.0.1" and not "0.0.0.0");
        Add(SensitiveKind.Phone, Phone());
        return found;
    }

    /// <summary>The part before the @, when it is unusual enough to be searched for on its own.</summary>
    static string? UserName(string mail)
    {
        int at = mail.AsSpan().IndexOfAny('@', '＠');
        var name = at > 0 ? mail[..at].TrimEnd() : "";
        return name.Length >= 8 || name.Length >= 5 && name.Any(char.IsAsciiDigit) ? name : null;
    }

    static bool IsWordPart(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-';

    /// <summary>Areas of the words that hold private data, one per line and match. The user name of a mail address is covered wherever it stands alone, too.</summary>
    public static List<Rect> Boxes(OcrPage page)
    {
        // Lines are rebuilt with known word positions; matching must not depend on how words are joined.
        var lines = page.Lines.Select(line =>
        {
            var text = new StringBuilder();
            var spans = new List<(int Start, int End, Rect Bounds)>();
            foreach (var w in line.Words) { if (text.Length > 0) text.Append(' '); spans.Add((text.Length, text.Length + w.Text.Length, w.Bounds)); text.Append(w.Text); }
            var joined = text.ToString();
            return (Text: joined, Spans: spans, Found: Find(joined));
        }).ToList();
        var names = lines.SelectMany(l => l.Found.Where(f => f.Kind == SensitiveKind.Email).Select(f => UserName(l.Text[f.Range]))).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var boxes = new List<Rect>();
        foreach (var (text, spans, found) in lines)
        {
            foreach (var (_, range) in found) Cover(range.Start.Value, range.End.Value);
            foreach (var name in names)
                for (int at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(name, at + name.Length, StringComparison.OrdinalIgnoreCase))
                    if ((at == 0 || !IsWordPart(text[at - 1])) && (at + name.Length == text.Length || !IsWordPart(text[at + name.Length]))) Cover(at, at + name.Length);

            void Cover(int start, int end)
            {
                Rect? all = null;
                foreach (var s in spans)
                {
                    if (s.Start >= end || s.End <= start) continue;
                    // Cover only the matching part of a long word such as "mail:me@example.com".
                    float unit = s.Bounds.Width / Math.Max(1, s.End - s.Start);
                    float from = s.Bounds.X + unit * Math.Max(0, start - s.Start), to = s.Bounds.X + unit * (Math.Min(s.End, end) - s.Start);
                    var part = new Rect(from, s.Bounds.Y, to - from, s.Bounds.Height);
                    all = all is { } a ? OcrText.Union(a, part) : part;
                }
                if (all is { } box) Merge(boxes, box.Inflate(3));
            }
        }
        return boxes;
    }

    /// <summary>Two boxes for nearly the same place become one.</summary>
    static void Merge(List<Rect> boxes, Rect box)
    {
        for (int i = boxes.Count - 1; i >= 0; i--)
        {
            var (other, both) = (boxes[i], boxes[i].Intersect(box));
            if (both.IsEmpty || both.Width * both.Height < 0.4f * MathF.Min(other.Width * other.Height, box.Width * box.Height)) continue;
            box = OcrText.Union(box, other);
            boxes.RemoveAt(i);
        }
        boxes.Add(box);
    }
}
