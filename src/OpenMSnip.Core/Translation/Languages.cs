using System.Globalization;

namespace OpenMSnip.Core;

public sealed record Language(string Code, string Name, string NativeName);

/// <summary>Languages offered for translation, codes of each service and a simple language guess.</summary>
public static class Languages
{
    public const string Auto = "auto";

    public static readonly IReadOnlyList<Language> All =
    [
        new("zh-Hans", "Simplified Chinese", "简体中文"), new("zh-Hant", "Traditional Chinese", "繁體中文"), new("en", "English", "English"),
        new("ja", "Japanese", "日本語"), new("ko", "Korean", "한국어"), new("vi", "Vietnamese", "Tiếng Việt"), new("fr", "French", "Français"),
        new("de", "German", "Deutsch"), new("es", "Spanish", "Español"), new("pt", "Portuguese", "Português"), new("it", "Italian", "Italiano"),
        new("ru", "Russian", "Русский"), new("uk", "Ukrainian", "Українська"), new("pl", "Polish", "Polski"), new("nl", "Dutch", "Nederlands"),
        new("tr", "Turkish", "Türkçe"), new("ar", "Arabic", "العربية"), new("fa", "Persian", "فارسی"), new("hi", "Hindi", "हिन्दी"),
        new("th", "Thai", "ไทย"), new("id", "Indonesian", "Bahasa Indonesia"), new("ms", "Malay", "Bahasa Melayu"), new("sv", "Swedish", "Svenska"),
        new("da", "Danish", "Dansk"), new("fi", "Finnish", "Suomi"), new("cs", "Czech", "Čeština"), new("hu", "Hungarian", "Magyar"),
        new("ro", "Romanian", "Română"), new("el", "Greek", "Ελληνικά"), new("he", "Hebrew", "עברית"),
    ];

    public static Language? Find(string code) => All.FirstOrDefault(l => l.Code == code);
    public static string EnglishName(string code) => Find(code)?.Name ?? code;
    public static string DisplayName(string code) => code == Auto ? L.T("Detect language") : Find(code)?.NativeName ?? code;

    /// <summary>The language of Windows when it is on the list, otherwise English.</summary>
    public static string SystemLanguage
    {
        get
        {
            var culture = CultureInfo.InstalledUICulture;
            if (culture.TwoLetterISOLanguageName == "zh") return culture.Name.Contains("Hant") || culture.Name is "zh-TW" or "zh-HK" or "zh-MO" ? "zh-Hant" : "zh-Hans";
            return Find(culture.TwoLetterISOLanguageName)?.Code ?? "en";
        }
    }

    const string TraditionalOnly = "這為說時會來經國學體點發動關實機開門問間長對進過還樣從當無與總頭處業現義產電畫給讓選讀寫詞語";
    static readonly HashSet<string> s_english = ["the", "is", "are", "was", "were", "this", "that", "with", "from", "have", "has", "for", "not", "you", "your", "can", "will", "and", "to", "of", "in", "on", "it", "a"];
    static readonly (string Code, HashSet<string> Words, string Letters)[] s_latin =
    [
        ("vi", ["và", "của", "là", "không", "có", "cho", "được", "một", "những", "người"], "ăđơưạảấầẩẫậắằẳẵặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵỷỹ"),
        ("fr", ["le", "les", "des", "une", "est", "dans", "pour", "vous", "nous", "avec", "je", "pas"], "çœêèûîëï"),
        ("de", ["der", "die", "das", "und", "ist", "nicht", "ich", "mit", "ein", "eine", "auch", "wir"], "ßäöü"),
        ("es", ["el", "los", "las", "una", "por", "para", "con", "que", "está", "muy", "hola"], "ñ¿¡"),
        ("pt", ["não", "uma", "você", "para", "com", "são", "está", "mais", "isso"], "ãõ"),
        ("it", ["il", "gli", "che", "della", "sono", "per", "non", "una", "ciao", "questo"], ""),
        ("pl", ["nie", "jest", "się", "że", "dla"], "łąęśżźćń"), ("tr", ["ve", "bir", "için", "bu", "değil"], "ığş"),
        ("id", ["yang", "dan", "untuk", "dengan", "tidak", "ini"], ""), ("nl", ["het", "een", "niet", "van", "voor", "zijn"], ""),
        ("sv", ["och", "att", "det", "som", "inte", "för"], "å"),
    ];

    /// <summary>Best guess of the language. Returns "en" for unknown Latin text and "auto" without letters.</summary>
    public static string Detect(string text)
    {
        int kana = 0, han = 0, hangul = 0, cyrillic = 0, arabic = 0, thai = 0, hindi = 0, greek = 0, hebrew = 0, latin = 0, traditional = 0;
        foreach (char c in text)
        {
            if (c is >= '\u3040' and <= '\u30ff') kana++;
            else if (c is >= '\u3400' and <= '\u9fff') { han++; if (TraditionalOnly.Contains(c)) traditional++; }
            else if (c is >= '\uac00' and <= '\ud7af') hangul++;
            else if (c is >= '\u0400' and <= '\u04ff') cyrillic++;
            else if (c is >= '\u0600' and <= '\u06ff') arabic++;
            else if (c is >= '\u0e00' and <= '\u0e7f') thai++;
            else if (c is >= '\u0900' and <= '\u097f') hindi++;
            else if (c is >= '\u0370' and <= '\u03ff') greek++;
            else if (c is >= '\u0590' and <= '\u05ff') hebrew++;
            else if (char.IsLetter(c)) latin++;
        }
        if (kana > 0 && kana * 8 >= han) return "ja";
        // One CJK character carries about as much as a short Latin word.
        var best = new (string Code, float Weight)[] { ("zh", han * 3), ("ko", hangul * 2.5f), ("ru", cyrillic), ("ar", arabic), ("th", thai), ("hi", hindi), ("el", greek), ("he", hebrew), ("latin", latin) }.MaxBy(x => x.Weight);
        if (best.Weight == 0) return Auto;
        if (best.Code == "zh") return traditional > 0 ? "zh-Hant" : "zh-Hans";
        if (best.Code == "ru") return text.IndexOfAny(['і', 'ї', 'є', 'ґ']) >= 0 ? "uk" : "ru";
        if (best.Code != "latin") return best.Code;
        var words = text.ToLowerInvariant().Split((char[])[' ', '\n', '\r', '\t', ',', '.', '!', '?', ':', ';', '"', '(', ')', '\''], StringSplitOptions.RemoveEmptyEntries);
        float english = words.Count(s_english.Contains);
        var other = s_latin.Select(l => (l.Code, Score: words.Count(l.Words.Contains) + 1.5f * words.Count(w => w.IndexOfAny(l.Letters.ToCharArray()) >= 0))).MaxBy(x => x.Score);
        return other.Score > english ? other.Code : "en";
    }

    /// <summary>Text already in the main target language is translated into the second one.</summary>
    public static string ResolveTarget(string text, string source, string target, string second)
    {
        var detected = source == Auto ? Detect(text) : source;
        return Same(detected, target) && !Same(second, target) ? second : target;
    }

    static bool Same(string a, string b) => a == b || a.StartsWith("zh") && b.StartsWith("zh") && a == b;

    // ---- codes of the services ----

    public static string Google(string c) => c switch { "zh-Hans" => "zh-CN", "zh-Hant" => "zh-TW", "he" => "iw", _ => c };
    public static string DeepL(string c, bool target) => c switch
    {
        "zh-Hans" => target ? "ZH-HANS" : "ZH", "zh-Hant" => target ? "ZH-HANT" : "ZH", "en" => target ? "EN-US" : "EN", "pt" => target ? "PT-BR" : "PT", _ => c.ToUpperInvariant(),
    };
    public static string Tencent(string c) => c switch { "zh-Hans" => "zh", "zh-Hant" => "zh-TW", _ => c };
    public static string Baidu(string c) => c switch
    {
        "zh-Hans" => "zh", "zh-Hant" => "cht", "ja" => "jp", "ko" => "kor", "fr" => "fra", "es" => "spa", "vi" => "vie", "ar" => "ara", "sv" => "swe", "da" => "dan", "fi" => "fin", "ro" => "rom", "ms" => "may", "uk" => "ukr", "fa" => "per", "he" => "heb", _ => c,
    };
    public static string Youdao(string c) => c switch { "zh-Hans" => "zh-CHS", "zh-Hant" => "zh-CHT", _ => c };
    public static string Caiyun(string c) => c switch { "zh-Hans" or "zh-Hant" => "zh", _ => c };
    public static string Niutrans(string c) => c switch { "zh-Hans" => "zh", "zh-Hant" => "cht", _ => c };
}
