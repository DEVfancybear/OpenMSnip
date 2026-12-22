using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace OpenMSnip.Core;

public enum AppLanguage { System, English, Vietnamese }

/// <summary>UI strings. The English text is the key; Vietnamese comes from an embedded table. Missing entries stay English.</summary>
public static class L
{
    static readonly Lazy<Dictionary<string, string>> s_vietnamese = new(() => Load("vi.json"));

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

    static Dictionary<string, string> Load(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("OpenMSnip.Core.Resources." + file);
        return stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }
}
