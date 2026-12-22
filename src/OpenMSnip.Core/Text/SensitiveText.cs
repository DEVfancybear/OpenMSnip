using System.Text.RegularExpressions;

namespace OpenMSnip.Core;

public enum SensitiveKind { ApiKey, Email, Phone, IdCard, IpAddress, BankCard }

/// <summary>Finds private data in recognized text so that it can be covered before sharing.</summary>
public static partial class SensitiveText
{
    [GeneratedRegex(@"\b(?:sk|pk|rk|ghp|gho|ghs|glpat|xox[abpr]|hf|npm|key)[-_][A-Za-z0-9_\-]{12,}|\bAKIA[0-9A-Z]{16}\b|\bAIza[0-9A-Za-z_\-]{30,}|\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]*|(?<=(?:password|passwd|token|secret|api[_ ]?key)\s*[:=]\s*[""']?)[^\s""']{6,}", RegexOptions.IgnoreCase)]
    private static partial Regex ApiKey();
    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+\s?@\s?[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")] private static partial Regex Email();
    [GeneratedRegex(@"(?<![\d.])(?:(?:\+|00)\d{1,3}[\s\-]?)?(?:1[3-9]\d[\s\-]?\d{4}[\s\-]?\d{4}|\(?0\d{1,3}\)?[\s\-.]?\d{3,4}[\s\-.]?\d{3,4}|\(?[2-9]\d{2}\)?[\s\-.]\d{3}[\s\-.]\d{4})(?![\d.])")] private static partial Regex Phone();
    [GeneratedRegex(@"(?<!\d)[1-9]\d{5}(?:19|20)\d{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])\d{3}[\dXx](?!\d)")] private static partial Regex IdCard();
    [GeneratedRegex(@"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])")] private static partial Regex Ip();
    [GeneratedRegex(@"(?<!\d)\d(?:[ \-]?\d){12,18}(?!\d)")] private static partial Regex Card();

    static bool Luhn(string s)
    {
        int sum = 0, n = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            if (!char.IsAsciiDigit(s[i])) continue;
            int d = s[i] - '0';
            if (n++ % 2 == 1 && (d *= 2) > 9) d -= 9;
            sum += d;
        }
        return n is >= 13 and <= 19 && sum % 10 == 0;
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
        Add(SensitiveKind.IdCard, IdCard());
        Add(SensitiveKind.BankCard, Card(), Luhn);
        Add(SensitiveKind.IpAddress, Ip(), s => s is not "127.0.0.1" and not "0.0.0.0");
        Add(SensitiveKind.Phone, Phone());
        return found;
    }

    /// <summary>Areas of the words that hold private data, one per line and match.</summary>
    public static List<AwAUI.Rect> Boxes(OcrPage page)
    {
        var boxes = new List<AwAUI.Rect>();
        foreach (var line in page.Lines)
        {
            // Rebuild the line with known word positions; matching must not depend on how words are joined.
            var text = new System.Text.StringBuilder();
            var spans = new List<(int Start, int End, AwAUI.Rect Bounds)>();
            foreach (var w in line.Words) { if (text.Length > 0) text.Append(' '); spans.Add((text.Length, text.Length + w.Text.Length, w.Bounds)); text.Append(w.Text); }
            foreach (var (_, range) in Find(text.ToString()))
            {
                var hit = spans.Where(s => s.Start < range.End.Value && s.End > range.Start.Value).ToList();
                if (hit.Count == 0) continue;
                AwAUI.Rect Part((int Start, int End, AwAUI.Rect Bounds) s)
                {
                    // Cover only the matching part of a long word such as "mail:me@example.com".
                    float unit = s.Bounds.Width / Math.Max(1, s.End - s.Start);
                    float from = s.Bounds.X + unit * Math.Max(0, range.Start.Value - s.Start), to = s.Bounds.X + unit * (Math.Min(s.End, range.End.Value) - s.Start);
                    return new AwAUI.Rect(from, s.Bounds.Y, to - from, s.Bounds.Height);
                }
                boxes.Add(hit.Select(Part).Aggregate(OcrText.Union).Inflate(3));
            }
        }
        return boxes;
    }
}
