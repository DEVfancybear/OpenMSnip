using AwAUI;
using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;
using OpenMSnip.Translation;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    /// <summary>A list with a search box that is open below the row with this name.</summary>
    (string Row, SearchList List)? _search;
    bool _adding;

    /// <summary>A row whose button opens a long list below it.</summary>
    /// <param name="create">Gets what to do with a chosen value, and how to close the list.</param>
    IEnumerable<Node> SearchRow(string name, string? note, string shown, Func<Action<string>, Action, SearchList> create, Action<string> set)
    {
        bool open = _search?.Row == name;
        yield return Row(name, note, new Div
        {
            Class = "st-field st-pick", Role = Role.Button, AriaLabel = name, Children = [new Text(shown) { Class = "st-pick-text" }, Icons.Get("chevron-down", 12)],
            OnClick = _ => { _search = open ? null : (name, create(v => { _search = null; Set(() => set(v)); }, CloseSearch)); Invalidate(); },
        });
        if (open) yield return new Div { Class = "st-search", Key = "list of " + name, Children = [_search!.Value.List] };
    }

    void CloseSearch() { _search = null; Invalidate(); }

    IEnumerable<Node> LanguageRow(string name, string? note, string code, bool detect, Action<string> set) =>
        SearchRow(name, note, Languages.DisplayName(code), (choose, close) => LanguagePicker.Create(code, detect, ownWords: !detect, choose, close), set);

    IEnumerable<Node> Translation()
    {
        IReadOnlyList<(string, string)> enabled = [.. C.Translators.Where(t => t.Enabled).Select(t => (t.Id, t.DisplayName))];
        bool fixedTarget = C.ReplaceTarget is not ("" or ReplaceTargets.Reverse);
        yield return Card(
        [
            .. LanguageRow(L.T("Translate from"), null, C.TranslateFrom, detect: true, v => C.TranslateFrom = v),
            .. LanguageRow(L.T("Translate into"), null, C.TranslateTo, detect: false, v => C.TranslateTo = v),
            .. LanguageRow(L.T("Second language"), L.T("Used when the text is already in the first one."), C.TranslateSecond, detect: false, v => C.TranslateSecond = v),
        ]);
        yield return Group(L.T("Translation window"));
        yield return Card(
            Choice(L.T("Window position"), null, [(TranslateWindowPlacement.FollowCursor, L.T("Near the pointer")), (TranslateWindowPlacement.ScreenCenter, L.T("Center of the screen")), (TranslateWindowPlacement.RememberLast, L.T("Last position"))], C.TranslatePlacement, v => C.TranslatePlacement = v),
            Switch(L.T("Start while typing"), L.T("Otherwise the translation starts with Enter. Every pause sends the text to the services."), C.TranslateWhileTyping, v => C.TranslateWhileTyping = v),
            Switch(L.T("Join broken lines of a selected text"), L.T("For text from PDF files. The window can bring the line breaks back."), C.MergeLinesOfSelection, v => C.MergeLinesOfSelection = v),
            Switch(L.T("Dictionary entry for single words"), L.T("Comes from your first language model. Without one there is no entry."), C.ShowDictionary, v => C.ShowDictionary = v));
        yield return Group(L.T("Pictures and replacing text"));
        yield return Card(
        [
            Choice(L.T("Translation of a screenshot"), L.T("Hold Alt to get the other view."), [(PictureTranslationView.InPlace, L.T("In place, over the original")), (PictureTranslationView.SideBySide, L.T("Next to the picture, in a window"))], C.PictureTranslation, v => C.PictureTranslation = v),
            Choice(L.T("Replace a selected text with"), null, [("", L.T("The languages above")), (ReplaceTargets.Reverse, L.T("The language I read last in that program")), ("fixed", L.T("Always the same language"))], fixedTarget ? "fixed" : C.ReplaceTarget, v => C.ReplaceTarget = v == "fixed" ? C.TranslateSecond : v),
            .. fixedTarget ? LanguageRow(L.T("Language for replacing"), null, C.ReplaceTarget, detect: false, v => C.ReplaceTarget = v) : [],
        ]);
        yield return Group(L.T("Services"));
        yield return Card(
            Choice(L.T("Main service"), L.T("For pictures, for replacing and in a new translation window."), [("", L.T("First enabled service")), .. enabled], C.MainTranslator, v => C.MainTranslator = v),
            Choice(L.T("Backup service"), L.T("Gets the text only when the main service fails."), [("", L.T("None")), .. enabled], C.BackupTranslator, v => C.BackupTranslator = v));
        yield return new Div { Class = "st-gap" };
        if (C.Translators.Count > 0) yield return Card([.. C.Translators.SelectMany(ServiceRows)]);
        yield return Ui.Box("st-buttons", Action("plus", L.T("Add a service"), () => { _adding = !_adding; Invalidate(); }, primary: true));
        if (!_adding) yield break;
        yield return Group(L.T("Translation services"));
        yield return Ui.Box("st-buttons", [.. s_plainKinds.Select(k => Action("plus", TranslatorProfile.DefaultName(k), () => Add(new TranslatorProfile { Kind = k })))]);
        foreach (var group in LlmPresets.All.GroupBy(p => p.Group))
        {
            yield return Group(group.Key switch { PresetGroup.International => L.T("Language models"), PresetGroup.China => L.T("Language models in China"), _ => L.T("Language models on this computer") });
            yield return Ui.Box("st-buttons", [.. group.Select(p => Action("plus", p.Name, () => Add(new TranslatorProfile { Kind = p.Kind, Name = p.Name, Endpoint = p.Endpoint, Model = p.Model })))]);
        }
        yield return Group(L.T("Another language model"));
        yield return Ui.Box("st-buttons", Action("plus", L.T("Own address and protocol"), () => Add(new TranslatorProfile { Kind = TranslatorKind.OpenAiChat, Name = L.T("My language model") })));
    }

    static readonly TranslatorKind[] s_plainKinds = [.. Enum.GetValues<TranslatorKind>().Where(k => !new TranslatorProfile { Kind = k }.IsLlm)];
}
