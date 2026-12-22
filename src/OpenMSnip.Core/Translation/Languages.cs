using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace OpenMSnip.Core;

public sealed record Language(string Code, string Name, string NativeName);

/// <summary>Languages offered for translation, codes of each service and a simple language guess.</summary>
public static class Languages
{
    public const string Auto = "auto";

    /// <summary>The first <see cref="CommonCount"/> are the usual ones. The others follow in alphabetical order.</summary>
    public static readonly IReadOnlyList<Language> All =
    [
        new("en", "English", "English"), new("vi", "Vietnamese", "Tiếng Việt"), new("zh-Hans", "Simplified Chinese", "简体中文"), new("zh-Hant", "Traditional Chinese", "繁體中文"),
        new("ja", "Japanese", "日本語"), new("ko", "Korean", "한국어"), new("fr", "French", "Français"), new("de", "German", "Deutsch"),
        new("es", "Spanish", "Español"), new("ru", "Russian", "Русский"), new("pt", "Portuguese", "Português"), new("it", "Italian", "Italiano"),
        new("th", "Thai", "ไทย"), new("ar", "Arabic", "العربية"), new("yue", "Cantonese", "粵語"), new("wyw", "Classical Chinese", "文言文"),

        new("af", "Afrikaans", "Afrikaans"), new("sq", "Albanian", "Shqip"), new("am", "Amharic", "አማርኛ"), new("hy", "Armenian", "Հայերեն"), new("as", "Assamese", "অসমীয়া"), new("ay", "Aymara", "Aymar aru"),
        new("az", "Azerbaijani", "Azərbaycanca"), new("bm", "Bambara", "Bamanankan"), new("eu", "Basque", "Euskara"), new("be", "Belarusian", "Беларуская"), new("bn", "Bengali", "বাংলা"), new("bho", "Bhojpuri", "भोजपुरी"),
        new("bs", "Bosnian", "Bosanski"), new("bg", "Bulgarian", "Български"), new("my", "Burmese", "မြန်မာ"), new("ca", "Catalan", "Català"), new("ceb", "Cebuano", "Cebuano"), new("ny", "Chichewa", "Chichewa"),
        new("co", "Corsican", "Corsu"), new("hr", "Croatian", "Hrvatski"), new("cs", "Czech", "Čeština"), new("da", "Danish", "Dansk"), new("dv", "Dhivehi", "ދިވެހި"), new("doi", "Dogri", "डोगरी"),
        new("nl", "Dutch", "Nederlands"), new("eo", "Esperanto", "Esperanto"), new("et", "Estonian", "Eesti"), new("ee", "Ewe", "Eʋegbe"), new("tl", "Filipino", "Filipino"), new("fi", "Finnish", "Suomi"),
        new("fy", "Frisian", "Frysk"), new("gl", "Galician", "Galego"), new("ka", "Georgian", "ქართული"), new("el", "Greek", "Ελληνικά"), new("gn", "Guarani", "Avañeʼẽ"), new("gu", "Gujarati", "ગુજરાતી"),
        new("ht", "Haitian Creole", "Kreyòl ayisyen"), new("ha", "Hausa", "Hausa"), new("haw", "Hawaiian", "ʻŌlelo Hawaiʻi"), new("he", "Hebrew", "עברית"), new("hi", "Hindi", "हिन्दी"), new("hmn", "Hmong", "Hmoob"),
        new("hu", "Hungarian", "Magyar"), new("is", "Icelandic", "Íslenska"), new("ig", "Igbo", "Igbo"), new("ilo", "Ilocano", "Ilokano"), new("id", "Indonesian", "Bahasa Indonesia"), new("ga", "Irish", "Gaeilge"),
        new("jw", "Javanese", "Basa Jawa"), new("kn", "Kannada", "ಕನ್ನಡ"), new("kk", "Kazakh", "Қазақша"), new("km", "Khmer", "ខ្មែរ"), new("rw", "Kinyarwanda", "Ikinyarwanda"), new("gom", "Konkani", "कोंकणी"),
        new("kri", "Krio", "Krio"), new("ku", "Kurdish (Kurmanji)", "Kurdî"), new("ckb", "Kurdish (Sorani)", "کوردی"), new("ky", "Kyrgyz", "Кыргызча"), new("lo", "Lao", "ລາວ"), new("la", "Latin", "Latina"),
        new("lv", "Latvian", "Latviešu"), new("ln", "Lingala", "Lingála"), new("lt", "Lithuanian", "Lietuvių"), new("lg", "Luganda", "Luganda"), new("lb", "Luxembourgish", "Lëtzebuergesch"), new("mk", "Macedonian", "Македонски"),
        new("mai", "Maithili", "मैथिली"), new("mg", "Malagasy", "Malagasy"), new("ms", "Malay", "Bahasa Melayu"), new("ml", "Malayalam", "മലയാളം"), new("mt", "Maltese", "Malti"), new("mi", "Maori", "Māori"),
        new("mr", "Marathi", "मराठी"), new("lus", "Mizo", "Mizo ṭawng"), new("mn", "Mongolian", "Монгол"), new("ne", "Nepali", "नेपाली"), new("no", "Norwegian", "Norsk"), new("or", "Odia", "ଓଡ଼ିଆ"),
        new("om", "Oromo", "Afaan Oromoo"), new("ps", "Pashto", "پښتو"), new("fa", "Persian", "فارسی"), new("pl", "Polish", "Polski"), new("pa", "Punjabi", "ਪੰਜਾਬੀ"), new("qu", "Quechua", "Runasimi"),
        new("ro", "Romanian", "Română"), new("sm", "Samoan", "Gagana Samoa"), new("sa", "Sanskrit", "संस्कृतम्"), new("gd", "Scottish Gaelic", "Gàidhlig"), new("sr", "Serbian", "Српски"), new("st", "Sesotho", "Sesotho"),
        new("sn", "Shona", "ChiShona"), new("sd", "Sindhi", "سنڌي"), new("si", "Sinhala", "සිංහල"), new("sk", "Slovak", "Slovenčina"), new("sl", "Slovenian", "Slovenščina"), new("so", "Somali", "Soomaali"),
        new("su", "Sundanese", "Basa Sunda"), new("sw", "Swahili", "Kiswahili"), new("sv", "Swedish", "Svenska"), new("tg", "Tajik", "Тоҷикӣ"), new("ta", "Tamil", "தமிழ்"), new("tt", "Tatar", "Татарча"),
        new("te", "Telugu", "తెలుగు"), new("ti", "Tigrinya", "ትግርኛ"), new("ts", "Tsonga", "Xitsonga"), new("tr", "Turkish", "Türkçe"), new("tk", "Turkmen", "Türkmençe"), new("ak", "Twi", "Twi"),
        new("uk", "Ukrainian", "Українська"), new("ur", "Urdu", "اردو"), new("ug", "Uyghur", "ئۇيغۇرچە"), new("uz", "Uzbek", "Oʻzbekcha"), new("cy", "Welsh", "Cymraeg"), new("xh", "Xhosa", "IsiXhosa"),
        new("yi", "Yiddish", "ייִדיש"), new("yo", "Yoruba", "Yorùbá"), new("zu", "Zulu", "IsiZulu"),
    ];
    public const int CommonCount = 16;

    static readonly FrozenDictionary<string, Language> s_byCode = All.ToFrozenDictionary(l => l.Code);

    public static Language? Find(string code) => s_byCode.GetValueOrDefault(code);
    public static string EnglishName(string code) => IsCustom(code) ? code[CustomPrefix.Length..] : Find(code)?.Name ?? code;
    public static string DisplayName(string code) => code == Auto ? L.T("Detect language") : IsCustom(code) ? code[CustomPrefix.Length..] : Find(code)?.NativeName ?? code;

    /// <summary>Languages whose name in English, in the language itself or in the interface language, or whose code, matches. The best matches come first.</summary>
    public static IReadOnlyList<Language> Search(string query)
    {
        query = query.Trim();
        if (query.Length == 0) return All;
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        int Rank(Language l) => l.Code.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0 : ((string[])[l.Name, l.NativeName, L.T(l.Name)]).Min(n => compare.IndexOf(n, query, loose) switch { 0 => 1, > 0 => 2, _ => 3 });
        return [.. All.Select(l => (l, Rank: Rank(l))).Where(x => x.Rank < 3).OrderBy(x => x.Rank).Select(x => x.l)];
    }

    // ---- a target in the user's own words ----

    const string CustomPrefix = "custom:";

    /// <summary>A target such as "Vietnamese, friendly tone". Language models follow all of it, other services only the language named in it.</summary>
    public static string Custom(string words) => CustomPrefix + words.Trim();
    public static bool IsCustom(string code) => code.StartsWith(CustomPrefix, StringComparison.Ordinal);

    /// <summary>The language of a target, also of one in the user's own words. Null when no language is named.</summary>
    public static string? Concrete(string code)
    {
        if (!IsCustom(code)) return code;
        var words = code[CustomPrefix.Length..];
        // The longest name wins, so "Traditional Chinese" is not taken for another one.
        return All.SelectMany(l => ((string[])[l.Name, l.NativeName, L.T(l.Name)]).Where(n => words.Contains(n, StringComparison.OrdinalIgnoreCase)).Select(n => (l.Code, n.Length))).DefaultIfEmpty().MaxBy(x => x.Length).Code;
    }

    /// <summary>The language of Windows when it is on the list, otherwise English.</summary>
    public static string SystemLanguage
    {
        get
        {
            var culture = CultureInfo.InstalledUICulture;
            return culture.TwoLetterISOLanguageName switch
            {
                "zh" => culture.Name.Contains("Hant") || culture.Name is "zh-TW" or "zh-HK" or "zh-MO" ? "zh-Hant" : "zh-Hans",
                "nb" or "nn" => "no", "fil" => "tl", "jv" => "jw", var code => Find(code)?.Code ?? "en",
            };
        }
    }

    static readonly SearchValues<char> s_traditional = SearchValues.Create("這為說時會來經國學體點發動關實機開門問間長對進過還樣從當無與總頭處業現義產電畫給讓選讀寫詞語"), s_ukrainian = SearchValues.Create("іїєґ"), s_betweenWords = SearchValues.Create(" \n\r\t,.!?:;\"()'");
    /// <summary>Frequent words of a language, and letters that English does not have.</summary>
    sealed record Hints(string Code, string[] Words, string Letters)
    {
        public readonly SearchValues<char> Special = SearchValues.Create(Letters + Letters.ToUpperInvariant());
    }

    /// <summary>English comes first, so it wins when nothing speaks for another language.</summary>
    static readonly Hints[] s_latin =
    [
        new("en", ["the", "is", "are", "was", "were", "this", "that", "with", "from", "have", "has", "for", "not", "you", "your", "can", "will", "and", "to", "of", "in", "on", "it", "a"], ""),
        new("vi", ["và", "của", "là", "không", "có", "cho", "được", "một", "những", "người"], "ăđơưạảấầẩẫậắằẳẵặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵỷỹ"),
        new("fr", ["le", "les", "des", "une", "est", "dans", "pour", "vous", "nous", "avec", "je", "pas"], "çœêèûîëï"),
        new("de", ["der", "die", "das", "und", "ist", "nicht", "ich", "mit", "ein", "eine", "auch", "wir"], "ßäöü"),
        new("es", ["el", "los", "las", "una", "por", "para", "con", "que", "está", "muy", "hola"], "ñ¿¡"),
        new("pt", ["não", "uma", "você", "para", "com", "são", "está", "mais", "isso"], "ãõ"),
        new("it", ["il", "gli", "che", "della", "sono", "per", "non", "una", "ciao", "questo"], ""),
        new("pl", ["nie", "jest", "się", "że", "dla"], "łąęśżźćń"), new("tr", ["ve", "bir", "için", "bu", "değil"], "ığş"),
        new("id", ["yang", "dan", "untuk", "dengan", "tidak", "ini"], ""), new("nl", ["het", "een", "niet", "van", "voor", "zijn"], ""),
        new("sv", ["och", "att", "det", "som", "inte", "för"], "å"),
    ];

    /// <summary>The languages that a frequent word belongs to, one bit for each of <see cref="s_latin"/>.</summary>
    static readonly FrozenDictionary<string, int> s_words = s_latin.Index().SelectMany(l => l.Item.Words.Select(w => (Word: w, Bit: 1 << l.Index))).GroupBy(x => x.Word, StringComparer.OrdinalIgnoreCase)
        .ToFrozenDictionary(g => g.Key, g => g.Aggregate(0, (bits, x) => bits | x.Bit), StringComparer.OrdinalIgnoreCase);

    /// <summary>Best guess of the language. Returns "en" for unknown Latin text and "auto" without letters.</summary>
    public static string Detect(string text)
    {
        int kana = 0, han = 0, hangul = 0, cyrillic = 0, arabic = 0, thai = 0, hindi = 0, greek = 0, hebrew = 0, latin = 0, traditional = 0;
        foreach (char c in text)
        {
            if (c is >= '\u3040' and <= '\u30ff') kana++;
            else if (c is >= '\u3400' and <= '\u9fff') { han++; if (s_traditional.Contains(c)) traditional++; }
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
        var script = new (string Code, float Weight)[] { ("zh", han * 3), ("ko", hangul * 2.5f), ("ru", cyrillic), ("ar", arabic), ("th", thai), ("hi", hindi), ("el", greek), ("he", hebrew), ("latin", latin) }.MaxBy(x => x.Weight);
        if (script.Weight == 0) return Auto;
        if (script.Code == "zh") return traditional > 0 ? "zh-Hant" : "zh-Hans";
        if (script.Code == "ru") return text.AsSpan().ContainsAny(s_ukrainian) ? "uk" : "ru";
        if (script.Code != "latin") return script.Code;
        Span<float> scores = stackalloc float[s_latin.Length];
        scores.Clear();
        var words = s_words.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var range in text.AsSpan().SplitAny(s_betweenWords))
        {
            var word = text.AsSpan(range);
            if (words.TryGetValue(word, out int languages))
                for (int i = 0; i < scores.Length; i++) scores[i] += languages >> i & 1;
            if (!Ascii.IsValid(word))
                for (int i = 0; i < scores.Length; i++) if (word.ContainsAny(s_latin[i].Special)) scores[i] += 1.5f;
        }
        int best = 0;
        for (int i = 1; i < scores.Length; i++) if (scores[i] > scores[best]) best = i;
        return s_latin[best].Code;
    }

    /// <summary>Text already in the main target language is translated into the second one.</summary>
    public static string ResolveTarget(string text, string source, string target, string second) => (source == Auto ? Detect(text) : source) == target ? second : target;

    // ---- codes of the services ----

    public static string Google(string c) => c switch { "zh-Hans" or "yue" or "wyw" => "zh-CN", "zh-Hant" => "zh-TW", "he" => "iw", _ => c };
    public static string Microsoft(string c) => c switch { "wyw" => "lzh", "no" => "nb", "tl" => "fil", "jw" => "jv", "hmn" => "mww", _ => c };
    public static string DeepL(string c, bool target) => c switch
    {
        "zh-Hans" or "yue" or "wyw" => target ? "ZH-HANS" : "ZH", "zh-Hant" => target ? "ZH-HANT" : "ZH", "en" => target ? "EN-US" : "EN", "pt" => target ? "PT-BR" : "PT", "no" => "NB", _ => c.ToUpperInvariant(),
    };
    public static string Tencent(string c) => c switch { "zh-Hans" or "yue" or "wyw" => "zh", "zh-Hant" => "zh-TW", "he" => "iw", "jw" => "jv", _ => c };
    public static string Baidu(string c) => c switch
    {
        "zh-Hans" => "zh", "zh-Hant" => "cht", "ja" => "jp", "ko" => "kor", "fr" => "fra", "es" => "spa", "vi" => "vie", "ar" => "ara", "sv" => "swe", "da" => "dan", "fi" => "fin", "ro" => "rom", "bg" => "bul", "et" => "est", "sl" => "slo",
        "ms" => "may", "uk" => "ukr", "fa" => "per", "he" => "heb", _ => c,
    };
    public static string Youdao(string c) => c switch { "zh-Hans" or "wyw" => "zh-CHS", "zh-Hant" => "zh-CHT", _ => c };
    public static string Caiyun(string c) => c switch { "zh-Hans" or "zh-Hant" or "yue" or "wyw" => "zh", _ => c };
    public static string Niutrans(string c) => c switch { "zh-Hans" or "wyw" => "zh", "zh-Hant" => "cht", "jw" => "jv", _ => c };
}
