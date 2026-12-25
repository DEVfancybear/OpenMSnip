using System.Buffers;
using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace OpenMSnip.Core;

/// <summary>A line and a column in a file, counted from 1.</summary>
public readonly record struct SourcePlace(int Line, int Column = 1);

/// <summary>Something in a selected text that can be opened or shown.</summary>
public closed record SelectedThing
{
    public sealed record Link(string Url) : SelectedThing;
    public sealed record Folder(string Path) : SelectedThing;
    public sealed record Picture(string Path) : SelectedThing;
    public sealed record Document(string Path, SourcePlace? Place) : SelectedThing;
    /// <summary>A program, a script or a file that starts one. It is only ever shown in its folder.</summary>
    public sealed record Program(string Path, SourcePlace? Place) : SelectedThing;
    public sealed record Color(Rgb Value) : SelectedThing;
}

/// <summary>What a text means that was selected in some program.</summary>
public static partial class SelectedText
{
    const int LongestPath = 1024, LongestSentence = 320, LongestLink = 2048;
    /// <summary>More than this is a document and no selection.</summary>
    public const int Longest = 16_000;

    /// <summary>Opening one of these runs something, installs something or changes settings.</summary>
    public static IReadOnlySet<string> RunnableExtensions { get; } = (FrozenSet<string>)[with(StringComparer.OrdinalIgnoreCase),
        ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller", ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".ps1xml", ".com", ".scr", ".pif", ".cpl", ".msc", ".msp", ".mst", ".hta", ".chm", ".reg", ".inf",
        ".vbs", ".vbe", ".js", ".jse", ".mjs", ".cjs", ".wsf", ".wsh", ".sct", ".lnk", ".url", ".website", ".scf", ".library-ms", ".search-ms", ".settingcontent-ms", ".application", ".gadget", ".diagcab", ".theme", ".themepack",
        ".sh", ".bash", ".zsh", ".fish", ".command", ".py", ".pyw", ".pyz", ".rb", ".pl", ".php", ".lua", ".tcl", ".ahk", ".au3", ".jar", ".jnlp", ".xll", ".dll", ".sys", ".ocx", ".iso", ".img", ".vhd", ".vhdx"];

    static readonly FrozenSet<string> s_pictures = [with(StringComparer.OrdinalIgnoreCase), ".png", ".jpg", ".jpeg", ".webp", ".gif", ".heic", ".heif", ".bmp", ".tif", ".tiff"];

    static readonly SearchValues<char> s_wrappers = SearchValues.Create("<>()[]{}\"'`「」『』“”‘’（）【】«»");
    static readonly SearchValues<char> s_punctuation = SearchValues.Create(",;:!?.，；：！？。、");
    static readonly (char Open, char Close)[] s_pairs = [('<', '>'), ('(', ')'), ('[', ']'), ('{', '}'), ('"', '"'), ('\'', '\''), ('`', '`'), ('「', '」'), ('『', '』'), ('“', '”'), ('‘', '’'), ('（', '）'), ('【', '】'), ('«', '»')];

    /// <summary>A translation without the spaces and line breaks around the text would glue it to its neighbours.</summary>
    public static string WithSpacesOf(string original, string text)
    {
        var body = original.AsSpan().Trim();
        if (body.Length == 0) return text;
        int start = original.AsSpan().IndexOf(body);
        return string.Concat(original.AsSpan(0, start), text.AsSpan().Trim(), original.AsSpan(start + body.Length));
    }

    /// <summary>Terminals fill each line with spaces up to the edge of the window.</summary>
    public static string WithoutLineEnds(string text) => LineEnds().Replace(text, "");

    [GeneratedRegex(@"(?>[ \t\u00A0]+)(?=\r?\n|\z)")]
    private static partial Regex LineEnds();

    /// <summary>A selection worth an offer: some words, but not a whole document and not only signs.</summary>
    public static bool IsUseful(string text) => text.AsSpan().Trim().Length is > 0 and <= Longest && text.Any(char.IsLetterOrDigit);

    /// <summary>Everything that the text names. Looks at the disk, so call it on a background thread.</summary>
    public static IReadOnlyList<SelectedThing> Find(string text)
    {
        if (LinkIn(text) is { } link) return [new SelectedThing.Link(link)];
        if (ColorFormats.TryParse(text, out var color)) return [new SelectedThing.Color(color)];
        return PathIn(text) is { } path ? [path] : [];
    }

    // ---- links ----

    [GeneratedRegex(@"\A(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+(?:com|cn|org|net|io|dev|app|ai|online|me|co|edu|gov|top|xyz|site|tech|vn|uk|jp|de|fr|hk|tw|kr|sg)(?::[0-9]{1,5})?(?:[/?#].*)?\z", RegexOptions.IgnoreCase)]
    private static partial Regex BareDomain();

    /// <summary>The web address that the text consists of, apart from brackets and punctuation around it.</summary>
    public static string? LinkIn(string text)
    {
        var t = Unwrap(text);
        if (t.Length is 0 or > LongestLink || t.Any(char.IsWhiteSpace)) return null;
        // "www." alone in front of a word is no address.
        bool bare = t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? t.AsSpan(0, t.AsSpan().IndexOfAny('/', '?', '#') is >= 0 and var end ? end : t.Length).Count('.') >= 2 : BareDomain().IsMatch(t);
        if (bare) t = "https://" + t;
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u!.Host.Length > 0 ? t : null;
    }

    /// <summary>Takes off one or two layers of brackets and quotes, and the punctuation of the sentence around it.</summary>
    static string Unwrap(string text)
    {
        var t = text.AsSpan().Trim();
        for (int round = 0; round < 2; round++)
        {
            int end = t.LastIndexOfAnyExcept(s_punctuation) + 1;
            t = t[..end].TrimEnd();
            foreach (var (open, close) in s_pairs) if (t.Length > 2 && t[0] == open && t[^1] == close) { t = t[1..^1].Trim(); break; }
        }
        return t.ToString();
    }

    // ---- paths ----

    [GeneratedRegex(@"(?:#L(?<line>[0-9]{1,7})(?:-L?[0-9]+)?|:(?<line>[0-9]{1,7})(?:-[0-9]+|:(?<column>[0-9]{1,5}))?|\((?<line>[0-9]{1,7})(?:,(?<column>[0-9]{1,5}))?\))\z", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex PlaceAtEnd();

    [GeneratedRegex(@"(?<![\w/\\])(?:[a-z]:[\\/]|~[\\/]|%[a-z_()0-9]+%[\\/]|file:///|/[a-z]/)", RegexOptions.IgnoreCase)]
    private static partial Regex PathStart();

    /// <summary>
    /// The file or folder that a text names, also inside a sentence and with a line number as compilers and editors write it.
    /// Network paths are left alone: asking for them would sign in to another computer.
    /// </summary>
    public static SelectedThing? PathIn(string text)
    {
        var t = text.Trim();
        if (t.Length is < 3 or > LongestPath || t.Contains('\n') || t.Contains('\r')) return null;
        if (Existing(t) is { } whole) return whole;
        if (t.Length > LongestSentence) return null;
        int found = 0;
        foreach (Match start in PathStart().Matches(t))
        {
            if (++found > 8) break;
            // Names may contain spaces, so the longest one that exists wins.
            for (var rest = t[start.Index..]; rest.Length > 3; rest = rest[..Math.Max(0, rest.AsSpan().LastIndexOfAny(" \t"))])
            {
                if (Existing(rest) is { } inside) return inside;
                int bracket = rest.AsSpan(1).IndexOfAny(s_wrappers);
                if (bracket > 0 && Existing(rest[..(bracket + 1)]) is { } quoted) return quoted;
            }
        }
        return null;
    }

    /// <summary>The file or folder of a text that is nothing but its address, with or without quotation marks.</summary>
    public static string? AddressIn(string text)
    {
        return text.Trim() is { Length: >= 3 and <= LongestPath } t ? Found(t) ?? Found(Unwrap(t)) : null;

        static string? Found(string t) => Local(t) is { } path && (File.Exists(path) || Directory.Exists(path)) ? path : null;
    }

    static SelectedThing? Existing(string text)
    {
        foreach (var candidate in (string[])[text, Unwrap(text)])
        {
            // A name that looks like it ends with a line number may really be called so.
            if (Local(candidate) is { } path && Kind(path, null) is { } exact) return exact;
            if (PlaceAtEnd().Match(candidate) is { Success: true } m && Local(candidate[..m.Index]) is { } file && int.TryParse(m.Groups["line"].ValueSpan, out int line) && line > 0
                && Kind(file, new SourcePlace(line, int.TryParse(m.Groups["column"].ValueSpan, out int column) && column > 0 ? column : 1)) is { } placed and not SelectedThing.Folder) return placed;
        }
        return null;
    }

    static SelectedThing? Kind(string path, SourcePlace? place)
    {
        if (Directory.Exists(path)) return new SelectedThing.Folder(path);
        if (!File.Exists(path)) return null;
        var extension = Path.GetExtension(path);
        // Nothing tells what Windows does with a file without an extension.
        if (extension.Length < 2 || RunnableExtensions.Contains(extension)) return new SelectedThing.Program(path, place);
        return s_pictures.Contains(extension) ? new SelectedThing.Picture(path) : new SelectedThing.Document(path, place);
    }

    /// <summary>A full path on this computer in the way of Windows, whatever way it was written in.</summary>
    static string? Local(string text)
    {
        if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsFile || uri.Host is not ("" or "localhost")) return null;
            text = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
        }
        else if (text is ['~', '/' or '\\', ..]) text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + text[1..];
        else if (text is ['%', ..]) text = Environment.ExpandEnvironmentVariables(text);
        // The way of Git Bash and MSYS.
        else if (text is ['/', var drive, '/', ..] && char.IsAsciiLetter(drive)) text = $"{char.ToUpperInvariant(drive)}:{text[2..]}";
        if (text is not [var letter, ':', '\\' or '/', ..] || !char.IsAsciiLetter(letter) || text.AsSpan(2).ContainsAny('<', '>', '"') || text.AsSpan().ContainsAny('|', '*', '?')) return null;
        try { return Path.GetFullPath(text); } catch (Exception e) when (e is ArgumentException or PathTooLongException or NotSupportedException) { return null; }
    }
}
