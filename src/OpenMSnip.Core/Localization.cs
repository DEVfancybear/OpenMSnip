using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace OpenMSnip.Core;

public enum AppLanguage { System, English, Vietnamese }

/// <summary>UI strings. The English text is the key; Vietnamese comes from an embedded table. Missing entries stay English.</summary>
public static class L
{
    static readonly Lazy<FrozenDictionary<string, string>> s_vietnamese = new(LoadAll);

    internal static IReadOnlyDictionary<string, string> Vietnamese => s_vietnamese.Value;
    public static AppLanguage Current { get; private set; } = Resolve(AppLanguage.System);

    public static void SetLanguage(AppLanguage language) => Current = Resolve(language);

    public static string T(string english) => Current == AppLanguage.Vietnamese && s_vietnamese.Value.TryGetValue(english, out var text) ? text : english;

    /// <summary>Replaces each "{0}", "{1}"… placeholder. Never throws on a malformed translation.</summary>
    public static string T(string english, params ReadOnlySpan<object?> args)
    {
        var text = T(english);
        for (int i = 0; i < args.Length; i++)
            text = text.Replace("{" + i + "}", Convert.ToString(args[i], CultureInfo.CurrentCulture));
        return text;
    }

    static AppLanguage Resolve(AppLanguage language) =>
        language != AppLanguage.System ? language : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? AppLanguage.Vietnamese : AppLanguage.English;

    /// <summary>The table is split by area: vi.json, vi.recording.json and so on. A text belongs into one of them only.</summary>
    static FrozenDictionary<string, string> LoadAll()
    {
        Dictionary<string, string> all = [with(capacity: 1024)];
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("OpenMSnip.Core.Resources.vi.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            foreach (var (english, vietnamese) in JsonSerializer.Deserialize(stream, CoreJson.Default.DictionaryStringString)!) all[english] = vietnamese;
        }
        return all.ToFrozenDictionary();
    }
}
