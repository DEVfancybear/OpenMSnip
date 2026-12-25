using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pictures;
using OpenMSnip.Services;
using OpenMSnip.Settings;

namespace OpenMSnip.Translation;

/// <summary>A button of the bar. A color replaces the icon.</summary>
public sealed record BarButton(string Icon, string Name, Action<KeyModifiers> Run, Rgb? Color = null, bool Choices = false);

/// <summary>What can be done with a selected text.</summary>
public sealed class SelectionActions(ActiveProgram program, SelectionReading.Selected selection)
{
    const int LongestQuestion = 300;

    /// <summary>The actions of the settings, in the order they have at first.</summary>
    public static readonly IReadOnlyList<string> All = ["OpenLink", "OpenPath", "Translate", "Speak", "Search", "Copy", "Pin", "Shelf", "Polish", "Explain"];

    /// <summary>These two appear only next to a text that names something to open.</summary>
    public static bool IsContext(string id) => id is "OpenLink" or "OpenPath";

    public static (string Icon, string Name) Describe(string id) => id switch
    {
        "OpenLink" => ("external", L.T("Open links")), "OpenPath" => ("folder", L.T("Open files and folders")), "Translate" => ("translate", L.T("Translate")), "Speak" => ("speaker", L.T("Read aloud")),
        "Search" => ("search", L.T("Search the web")), "Copy" => ("copy", L.T("Copy")), "Pin" => ("pin", L.T("Pin to desktop")), "Shelf" => ("shelf", L.T("Add to shelf")),
        "Polish" => ("sparkle", L.T("Improve the text")), "Explain" => ("bulb", L.T("Explain the text")), _ => ("info", id),
    };

    readonly string _text = selection.Text.Trim();

    // ---- things that the text names ----

    /// <summary>The buttons for a link, a file, a folder or a color in the text.</summary>
    public IEnumerable<BarButton> For(SelectedThing thing)
    {
        var on = App.Config.SelectionBarActions;
        return thing switch
        {
            SelectedThing.Link l => on.Contains("OpenLink") ? [new("external", L.T("Open {0}", Shorten(l.Url)), _ => Opener.Link(l.Url))] : [],
            SelectedThing.Color c => [new("pin", L.T("Pin as a color card"), _ => App.Controller.Pins.PinText(_text), c.Value)],
            SelectedThing.Folder f => on.Contains("OpenPath") ? [new("folder", L.T("Open folder"), m => { if (m.Has(KeyModifiers.Alt)) Opener.Reveal(f.Path); else Opener.Folder(f.Path); })] : [],
            SelectedThing.Picture p => [.. on.Contains("OpenPath") ? File(p.Path) : [], new("image", L.T("Pin the picture"), _ => PinPicture(p.Path))],
            SelectedThing.Document d => on.Contains("OpenPath") ? [.. AtLine(d.Path, d.Place) ?? File(d.Path)[..^1], Show(d.Path)] : [],
            SelectedThing.Program p => on.Contains("OpenPath") ? [.. AtLine(p.Path, p.Place) ?? [], Show(p.Path)] : [],
        };
    }

    static BarButton Show(string path) => new("folder", L.T("Show in folder"), _ => Opener.Reveal(path));

    static BarButton[] File(string path) => Opener.MayOpen(path)
        ? [new("external", L.T("Open file"), m => { if (m.Has(KeyModifiers.Alt)) Opener.Reveal(path); else Opener.File(path); }), Show(path)] : [Show(path)];

    /// <summary>Only an editor that opens this kind of file anyway is asked to jump to the line.</summary>
    static BarButton[]? AtLine(string path, SourcePlace? place) =>
        place is { } p && Opener.EditorAddress(path, p) is { } address ? [new("code", L.T("Open at line {0}", p.Line), m => { if (m.Has(KeyModifiers.Alt)) Opener.Reveal(path); else Opener.Editor(address); })] : null;

    static void PinPicture(string path) => Ui.Run("pin", async () =>
    {
        if (await ImageActions.LoadAsync(path) is { } picture) App.Controller.Pins.Pin(picture, Displays.UnderCursor().Scale);
        else Toast.Show(L.T("This picture cannot be read"), ToastKind.Error);
    });

    /// <summary>The address is shown before it is opened, because text on a page can look like another one.</summary>
    static string Shorten(string url) => url.Length <= 60 ? url : url[..57] + "…";

    // ---- actions for every text ----

    public BarButton? Named(string id)
    {
        if (IsContext(id) || !All.Contains(id)) return null;
        var (icon, name) = Describe(id);
        return id == "Copy" ? new(icon, name, CopyWith, Choices: true) : new(icon, name, _ => Run(id));
    }

    void Run(string id)
    {
        switch (id)
        {
            case "Translate": SelectionReader.Show(program.Window, selection); break;
            case "Speak": Speech.Toggle(_text, announce: true); break;
            case "Search": Ocr.WebSearch.Open(_text.Length <= LongestQuestion ? _text : _text[..(char.IsHighSurrogate(_text[LongestQuestion - 1]) ? LongestQuestion - 1 : LongestQuestion)]); break;
            case "Pin": App.Controller.Pins.PinText(_text); break;
            case "Shelf": App.Controller.AddTextToShelf(_text); break;
            case "Polish": AskModel(TextTask.Polish); break;
            case "Explain": AskModel(TextTask.Explain); break;
        }
    }

    void AskModel(TextTask task)
    {
        if (TranslationServices.Dispatcher.FirstReady(task) is not null) SelectionReader.Show(program.Window, selection, task);
        else Toast.Show(L.T("Improving and explaining a text needs a language model. Add one in the settings"), ToastKind.Info, actions: new ToastAction(L.T("Settings"), TranslationServices.OpenSettings));
    }

    // ---- copying ----

    /// <summary>The spaces at the start stay: they are the indentation of code.</summary>
    void CopyPlain() => ImageActions.CopyText(selection.Text, L.T("Copied the selected text"));
    void CopyAsLine() => ImageActions.CopyText(OcrText.SingleLine(_text), L.T("Copied as one line"));

    void CopyWith(KeyModifiers m) { if (m.Has(KeyModifiers.Alt)) Append(); else if (m.Has(KeyModifiers.Shift)) CopyAsLine(); else CopyPlain(); }

    void Append() => Ui.Run("clipboard", async () =>
    {
        if (await Application.Current!.Platform.Clipboard.GetTextAsync() is { Length: > 0 } before) ImageActions.CopyText(before.TrimEnd('\r', '\n') + "\n" + selection.Text, L.T("Added to the text on the clipboard"));
        else Toast.Show(L.T("There is no text on the clipboard to add to. Copy some first"), ToastKind.Info);
    });

    public IReadOnlyList<MenuEntry> Copies() =>
    [
        new MenuEntry.Command("copy", L.T("Copy"), CopyPlain), new MenuEntry.Command("plus", L.T("Add to the clipboard"), Append, L.T("Alt+click")), new MenuEntry.Command("line", L.T("Copy as one line"), CopyAsLine, L.T("Shift+click")),
    ];

    /// <summary>Everything that has no button on the bar, and the bar itself.</summary>
    public IReadOnlyList<MenuEntry> More()
    {
        var hidden = All.Where(id => !IsContext(id) && !App.Config.SelectionBarActions.Contains(id)).Select(id => { var (icon, name) = Describe(id); return (MenuEntry)new MenuEntry.Command(icon, name, () => { if (id == "Copy") CopyPlain(); else Run(id); }); }).ToList();
        if (hidden.Count > 0) hidden.Add(new MenuEntry.Line());
        bool below = App.Config.SelectionBarPosition == BarPosition.Below, compact = App.Config.SelectionBarCompact;
        return [.. hidden,
            new MenuEntry.Command("", L.T("Below the text"), () => { App.Config.SelectionBarPosition = below ? BarPosition.Above : BarPosition.Below; App.SaveConfig(); Toast.Show(L.T(below ? "The bar appears above the text now" : "The bar appears below the text now"), ToastKind.Success); }, Checked: below),
            new MenuEntry.Command("", L.T("Only an icon at first"), () => { App.Config.SelectionBarCompact = !compact; App.SaveConfig(); Toast.Show(L.T(compact ? "The bar shows all its buttons at once now" : "The bar is a small icon now. Point at it to open it"), ToastKind.Success); }, Checked: compact),
            new MenuEntry.Line(),
            new MenuEntry.Command("settings", L.T("Customize this bar…"), () => SettingsView.Show(SettingsPage.Selection)), new MenuEntry.Command("close", L.T("Turn off this bar"), TurnOff)];
    }

    static void TurnOff()
    {
        App.Config.SelectionBarEnabled = false;
        App.SaveConfig();
        App.Controller.ApplySettings();
        var shortcut = App.Config.HotKeysEnabled ? App.Config.HotKey(GlobalAction.TextTranslate) : null;
        Toast.Show(shortcut is { } s ? L.T("The bar is off. {0} still translates selected text", s.Display) : L.T("The bar for selected text is off"), ToastKind.Success,
            actions: new ToastAction(L.T("Settings"), () => SettingsView.Show(SettingsPage.Selection)));
    }
}
