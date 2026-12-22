using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Translation;

/// <summary>The list of all languages with a search box.</summary>
public static class LanguagePicker
{
    /// <param name="detect">Offers to detect the language.</param>
    /// <param name="ownWords">Lets the user describe the language, for example "Vietnamese, friendly tone". Only language models understand that.</param>
    public static SearchList Create(string current, bool detect, bool ownWords, Action<string> choose, Action close) =>
        new(query => Find(query, current, detect, ownWords), current, ownWords ? L.T("Search, or describe the language in your own words") : L.T("Search for a language"), L.T("No language has this name"), choose, close);

    static List<SearchList.Item> Find(string query, string current, bool detect, bool ownWords)
    {
        bool all = query.Trim().Length == 0;
        List<SearchList.Item> items = [with(capacity: Languages.All.Count + 2)];
        if (all && detect) items.Add(new(Languages.Auto, Languages.DisplayName(Languages.Auto)));
        if (all && Languages.IsCustom(current)) items.Add(Described(current));
        foreach (var l in Languages.Search(query)) items.Add(new(l.Code, l.NativeName, L.T(l.Name) is var name && name != l.NativeName ? name : ""));
        if (!all && ownWords) items.Add(Described(Languages.Custom(query)));
        return items;
    }

    static SearchList.Item Described(string code) => new(code, Languages.DisplayName(code), L.T("in my own words"));
}
