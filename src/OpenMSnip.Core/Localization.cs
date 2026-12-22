using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace OpenMSnip.Core;

public enum AppLanguage { System, English, SimplifiedChinese, TraditionalChinese }

/// <summary>
/// UI strings. The English text is the key; zh-Hans comes from the embedded table and zh-Hant is
/// converted from it at run time, as in MSnip. Missing entries fall back to English.
/// </summary>
public static class L
{
    static readonly ConcurrentDictionary<string, string> s_traditional = new();
    static readonly Lazy<Dictionary<string, string>> s_zhHans = new(() => Load("zh-Hans.json"));

    public static AppLanguage Current { get; private set; } = Resolve(AppLanguage.System);

    public static void SetLanguage(AppLanguage language) => Current = Resolve(language);

    public static string T(string english)
    {
        if (Current == AppLanguage.English) return english;
        if (!s_zhHans.Value.TryGetValue(english, out var hans)) return english;
        return Current == AppLanguage.TraditionalChinese ? s_traditional.GetOrAdd(hans, ToTraditional) : hans;
    }

    /// <summary>Replaces each "{0}", "{1}"… placeholder. Never throws on a malformed translation.</summary>
    public static string T(string english, params ReadOnlySpan<object?> args)
    {
        var text = T(english);
        for (int i = 0; i < args.Length; i++)
            text = text.Replace("{" + i + "}", Convert.ToString(args[i], CultureInfo.CurrentCulture));
        return text;
    }

    static AppLanguage Resolve(AppLanguage language)
    {
        if (language != AppLanguage.System) return language;
        var name = CultureInfo.CurrentUICulture.Name;
        if (!name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return AppLanguage.English;
        return name.Contains("Hant", StringComparison.OrdinalIgnoreCase) || name.EndsWith("TW", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("HK", StringComparison.OrdinalIgnoreCase) || name.EndsWith("MO", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.TraditionalChinese : AppLanguage.SimplifiedChinese;
    }

    static Dictionary<string, string> Load(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("OpenMSnip.Core.Resources." + file);
        return stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }

    static string ToTraditional(string text)
    {
        const uint LCMAP_TRADITIONAL_CHINESE = 0x04000000;
        var buffer = new char[text.Length * 2 + 1];
        int n = LCMapStringEx("zh-CN", LCMAP_TRADITIONAL_CHINESE, text, text.Length, buffer, buffer.Length, 0, 0, 0);
        return n > 0 ? new string(buffer, 0, n) : text;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int LCMapStringEx(string locale, uint flags, string src, int srcLength, [Out] char[] dest, int destLength, nint version, nint reserved, nint handle);
}
