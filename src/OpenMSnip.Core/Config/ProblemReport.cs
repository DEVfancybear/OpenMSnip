using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenMSnip.Core;

/// <summary>A text for a problem report: version, computer, settings and the end of the log. It leaves out names, folders, addresses, keys and everything the user wrote.</summary>
public static partial class ProblemReport
{
    public static string Create(string version, IEnumerable<string> displays, AppConfig config, IEnumerable<string> log)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"OpenMSnip {version}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, .NET {Environment.Version}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Processors: {Environment.ProcessorCount}, memory of the program: {Environment.WorkingSet / (1 << 20)} MB");
        foreach (var display in displays) text.AppendLine("Display: " + display);
        text.AppendLine().AppendLine("Settings");
        foreach (var line in Settings(config)) text.AppendLine(line);
        text.AppendLine().AppendLine("Log");
        foreach (var line in log) text.AppendLine(Clean(line));
        return text.ToString();
    }

    /// <summary>Numbers, switches and choices. Any other value could be something that the user typed.</summary>
    static IEnumerable<string> Settings(AppConfig config)
    {
        var root = (JsonObject)JsonSerializer.SerializeToNode(config, CoreJson.Default.AppConfig)!;
        foreach (var property in CoreJson.Default.AppConfig.Properties)
        {
            if (root[property.Name] is not { } node) continue;
            if (node is JsonValue value && (property.PropertyType.IsEnum || value.GetValueKind() is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)) yield return $"{property.Name}: {value}";
            else if (node is JsonObject { Count: > 0 } group && property.Name is "recording" or "hotKeys" or "canvasKeyOverrides") yield return $"{property.Name}: {string.Join(", ", group.Select(p => $"{p.Key}={p.Value?.ToString() ?? "off"}"))}";
        }
        yield return "translators: " + string.Join(", ", config.Translators.Select(t => t.Kind + (t.Enabled ? "" : " (off)")));
    }

    public static string Clean(string line)
    {
        // Names of files and folders may have spaces, so a path ends only at a quotation mark or the end of the line.
        line = Path().Replace(line, "<path>");
        line = Mail().Replace(line, "<e-mail>");
        line = Web().Replace(line, "<address>");
        line = Key().Replace(line, "<key>");
        foreach (var (name, shown) in new[] { (Environment.UserName, "<user>"), (Environment.MachineName, "<computer>") })
            if (name.Length > 1) line = ReplaceWord(line, name, shown);
        return line;
    }

    /// <summary>By hand, because an expression that is known only at run time would bring the whole interpreter for them into the program.</summary>
    static string ReplaceWord(string line, string word, string shown)
    {
        for (int at = 0; (at = line.IndexOf(word, at, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            int end = at + word.Length;
            if (at > 0 && char.IsLetterOrDigit(line[at - 1]) || end < line.Length && char.IsLetterOrDigit(line[end])) { at++; continue; }
            line = string.Concat(line.AsSpan(0, at), shown, line.AsSpan(end));
            at += shown.Length;
        }
        return line;
    }

    [GeneratedRegex(@"(?:(?<![A-Za-z])[A-Za-z]:[\\/]|\\\\)[^""'<>|\r\n]*")] private static partial Regex Path();
    // An address with a scheme, "(host:port)" as the network messages have it, a name with a usual ending, a name with a port, and an IP address.
    [GeneratedRegex(@"[A-Za-z][A-Za-z0-9+.\-]*://[^\s""'<>]+|\([^()\s]+:\d+\)|(?<![\w.])(?:[\w\-]+\.)+(?:com|net|org|io|dev|cn|ai|app|vn|local|lan)\b(?::\d+)?(?:/[^\s""'<>]*)?|\b[\w\-]+(?:\.[\w\-]+)+:\d{2,5}\b|\b\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?\b")] private static partial Regex Web();
    [GeneratedRegex(@"[\w.%+\-]+@[\w.\-]+\.\w{2,}")] private static partial Regex Mail();
    [GeneratedRegex(@"\b(?=[A-Za-z0-9_\-]*\d)(?=[A-Za-z0-9_\-]*[A-Za-z])[A-Za-z0-9_\-]{20,}\b|\*\*\*@\*\*\*")] private static partial Regex Key();
}
