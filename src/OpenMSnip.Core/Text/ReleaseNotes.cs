using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenMSnip.Core;

/// <summary>What a release says about itself, as plain text. The marks of Markdown are removed and nothing in it becomes a link.</summary>
public static partial class ReleaseNotes
{
    const int MaxLength = 4000;

    [GeneratedRegex(@"<!--.*?-->|<[^<>\n]{1,200}>|!\[[^\]\n]*\]\([^)\n]*\)", RegexOptions.Singleline)] private static partial Regex Unseen();
    [GeneratedRegex(@"\[([^\]\n]+)\]\([^)\n]*\)")] private static partial Regex Link();
    [GeneratedRegex(@"\*\*|__|`+")] private static partial Regex Emphasis();
    [GeneratedRegex(@"^\s*[-*+]\s+")] private static partial Regex Bullet();
    [GeneratedRegex(@"^\s*#{1,6}\s+")] private static partial Regex Heading();

    /// <summary>Takes the text out of GitHub's answer about a release.</summary>
    public static string Read(string json)
    {
        try { return JsonNode.Parse(json) is JsonObject root && root["body"] is JsonValue v && v.TryGetValue(out string? text) ? Plain(text) : ""; }
        catch (JsonException) { return ""; }
    }

    public static string Plain(string markdown)
    {
        if (markdown.Length > MaxLength * 4) markdown = markdown[..(MaxLength * 4)];
        var lines = new List<string>();
        foreach (var raw in Unseen().Replace(markdown.ReplaceLineEndings("\n"), "").Split('\n'))
        {
            var line = Emphasis().Replace(Link().Replace(Heading().Replace(Bullet().Replace(raw, "• "), ""), "$1"), "").TrimEnd();
            if (line.Length > 0 || lines is [.., { Length: > 0 }]) lines.Add(line);
        }
        var text = string.Join("\n", lines).Trim();
        return text.Length > MaxLength ? text[..MaxLength].TrimEnd() + "…" : text;
    }
}
