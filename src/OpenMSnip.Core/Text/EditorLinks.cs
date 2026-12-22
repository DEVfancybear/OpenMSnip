using System.Buffers;
using System.Collections.Frozen;
using System.Text;

namespace OpenMSnip.Core;

/// <summary>Addresses with which editors open a file at a line.</summary>
public static class EditorLinks
{
    static readonly FrozenDictionary<string, string> s_schemes = FrozenDictionary.Create(StringComparer.OrdinalIgnoreCase,
        new KeyValuePair<string, string>("Code", "vscode"), new("Code - Insiders", "vscode-insiders"), new("Cursor", "cursor"), new("Windsurf", "windsurf"), new("VSCodium", "vscodium"),
        new("idea64", "idea"), new("pycharm64", "pycharm"), new("webstorm64", "webstorm"), new("phpstorm64", "phpstorm"), new("rubymine64", "rubymine"), new("clion64", "clion"),
        new("goland64", "goland"), new("datagrip64", "datagrip"), new("rider64", "rider"), new("rustrover64", "rustrover"));

    static readonly SearchValues<byte> s_plain = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~/"u8);

    /// <summary>Null when the program is not known to have such an address. The program is named like its process.</summary>
    public static string? For(string program, string path, SourcePlace place)
    {
        if (!s_schemes.TryGetValue(program, out var scheme)) return null;
        // The colon of the drive stays readable, as in the examples of the editors.
        var file = path[..2] + Escape(path[2..].Replace('\\', '/'));
        return program.EndsWith("64", StringComparison.Ordinal) ? $"{scheme}://open?file={file}&line={place.Line}&column={place.Column}" : $"{scheme}://file/{file}:{place.Line}:{place.Column}";
    }

    public static bool IsEditorAddress(string address) => address.IndexOf("://", StringComparison.Ordinal) is > 0 and var end && s_schemes.Values.Contains(address[..end]);

    static string Escape(string path)
    {
        var result = new StringBuilder(path.Length + 16);
        foreach (byte b in Encoding.UTF8.GetBytes(path)) if (s_plain.Contains(b)) result.Append((char)b); else result.Append('%').Append(b.ToString("X2"));
        return result.ToString();
    }
}
