using AwAUI;
using AwAUI.Controls;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Recording;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

public enum SettingsPage { Home, General, Shortcuts, Capture, Recording, Text, Translation, Selection, Shelf, About }

/// <summary>The window of the program: its functions as buttons, then all preferences. Changes apply at once and are saved shortly afterwards.</summary>
public sealed partial class SettingsView : Component
{
    static Window? s_window;
    static SettingsView? s_view;
    static AppConfig C => App.Config;
    SettingsPage _page;
    string? _status;

    public static void Show(SettingsPage page = SettingsPage.General)
    {
        Updater.LookQuietly();
        if (s_window is { IsClosed: false } open) { s_view!._page = page; s_view.Invalidate(); if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal; open.ForceForeground(); return; }
        s_view = new SettingsView { _page = page };
        s_window = ToolWindow.Show("OpenMSnip", s_view, new Size(880, 716), min: new Size(720, 460), remember: "settings");
    }

    public static void CloseWindow() { if (s_window is { IsClosed: false } open) open.Close(); }

    protected override void OnMount()
    {
        Updater.Changed += Invalidate;
        // Which formats can be written is found out in the background, and the list then grows.
        Ui.Run("settings", async () => { await PictureCodecs.WritableAsync(); Invalidate(); });
    }

    protected override void OnUnmount()
    {
        StopRecordingKey();
        Updater.Changed -= Invalidate;
        foreach (var (id, value) in _pendingSecrets) SecretStore.Set(id, value);
        _pendingSecrets.Clear();
        App.SaveConfig();
    }

    /// <summary>Runs a change, saves it and lets background features follow.</summary>
    void Set(Action change)
    {
        change();
        App.SaveConfig();
        App.Controller.ApplySettings();
        Invalidate();
    }

    protected override string GlobalStyleSheet => HomeCss + ShellCss + """
        .st { width: 100%; height: 100%; display: flex; flex-direction: row; }
        .st-nav { width: 172px; flex-shrink: 0; height: 100%; padding: 12px 8px; display: flex; flex-direction: column; gap: 2px; background-color: #80808014; border-right: 1px solid var(--aw-border); }
        .st-tab { height: 34px; padding: 0 10px; border-radius: 7px; display: flex; flex-direction: row; align-items: center; gap: 10px; cursor: pointer; }
        .st-tab:hover { background-color: #8080802a; }
        .st-tab.on { background-color: #3b82f62e; color: #3b82f6; font-weight: 600; }
        .st-body { flex: 1; min-width: 0; height: 100%; overflow-y: auto; padding: 18px 24px 24px 24px; }
        .st-title { font-size: 20px; font-weight: 600; margin-bottom: 14px; }
        .st-group { font-size: 12px; font-weight: 600; color: var(--aw-text-muted); margin: 14px 0 6px 2px; }
        .st-card { width: 100%; border: 1px solid var(--aw-border); border-radius: 9px; background-color: #8080800f; display: flex; flex-direction: column; }
        .st-row { width: 100%; min-height: 46px; padding: 7px 14px; display: flex; flex-direction: row; align-items: center; gap: 12px; border-bottom: 1px solid var(--aw-border); }
        .st-last { border-bottom-width: 0; }
        .st-name { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .st-note { font-size: 12px; color: var(--aw-text-muted); line-height: 1.35; }
        .st-field { width: 230px; flex-shrink: 0; overflow: hidden; }
        .st-key { min-width: 120px; height: 30px; padding: 0 12px; border-radius: 7px; border: 1px solid var(--aw-border); background-color: var(--aw-control); display: flex; align-items: center; justify-content: center; cursor: pointer; }
        .st-key.on { border-color: #3b82f6; color: #3b82f6; }
        .st-key.bad { border-color: var(--aw-danger); color: var(--aw-danger); }
        .st-warn { color: var(--aw-danger); }
        .st-tall { flex-direction: column; align-items: stretch; gap: 7px; }
        .st-tall .st-name { flex: none; }
        .st-gap { height: 8px; }
        .st-buttons { margin-top: 10px; display: flex; flex-direction: row; flex-wrap: wrap; align-items: center; gap: 8px; }
        .st-pick { height: 30px; padding: 0 10px; border: 1px solid var(--aw-border); border-radius: 7px; background-color: var(--aw-control); display: flex; flex-direction: row; align-items: center; gap: 6px; cursor: pointer; }
        .st-pick:hover { border-color: var(--aw-accent); }
        .st-pick-text { flex: 1; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .st-search { width: 100%; height: 300px; flex-shrink: 0; border-bottom: 1px solid var(--aw-border); }
        """;

    protected override Node Build()
    {
        (SettingsPage Page, string Icon, string Name)[] pages =
        [
            (SettingsPage.Home, "home", L.T("Home")), (SettingsPage.General, "settings", L.T("General")), (SettingsPage.Shortcuts, "keyboard", L.T("Shortcuts")), (SettingsPage.Capture, "camera", L.T("Capture")), (SettingsPage.Recording, "video", L.T("Recording")),
            (SettingsPage.Text, "ocr", L.T("Text and formulas")), (SettingsPage.Translation, "translate", L.T("Translation")),
            (SettingsPage.Selection, "cursor", L.T("Selected text")), (SettingsPage.Shelf, "shelf", L.T("Shelf and history")), (SettingsPage.About, "info", L.T("About")),
        ];
        return new Div
        {
            Class = "st", Children =
            [
                new Div { Class = "st-nav", Children = [.. pages.Select(p => new Div
                {
                    Key = p.Page.ToString(), Class = ClassValue.Cx("st-tab", ("on", p.Page == _page)), Role = Role.Tab, AriaLabel = p.Name, Children = p.Page == SettingsPage.About && Updater.Offer is not null ? [Icons.Get(p.Icon), new Text(p.Name) { Class = "grow" }, new Div { Class = "st-dot" }] : [Icons.Get(p.Icon), new Text(p.Name)],
                    OnClick = _ => { StopRecordingKey(); _page = p.Page; _status = null; Invalidate(); },
                })] },
                new Div { Key = _page.ToString(), Class = "st-body", Children =
                [
                    new Text(pages.First(p => p.Page == _page).Name) { Class = "st-title" },
                    .. _page switch
                    {
                        SettingsPage.Home => Home(), SettingsPage.General => General(), SettingsPage.Shortcuts => Shortcuts(), SettingsPage.Capture => Capture(), SettingsPage.Recording => Recording(),
                        SettingsPage.Text => Text(), SettingsPage.Translation => Translation(), SettingsPage.Selection => Selection(), SettingsPage.Shelf => Shelf(), _ => About(),
                    },
                ] },
            ],
        };
    }

    // ---- building blocks ----

    static Node Group(string name) => new Text(name) { Class = "st-group" };

    static Node Card(params ReadOnlySpan<Node?> rows)
    {
        List<Node> list = [with(capacity: rows.Length)];
        foreach (var row in rows) if (row is not null) list.Add(row);
        if (list.Count > 0 && list[^1] is Div last) last.Class += " st-last";
        return new Div { Class = "st-card", Children = [.. list] };
    }

    static Div Row(string name, string? note, params ReadOnlySpan<Node?> content)
    {
        var title = new Div { Class = "st-name", Children = [new Text(name)] };
        if (note is not null) title.Children!.Add(new Text(note) { Class = "st-note" });
        var row = new Div { Class = "st-row", Children = [title] };
        foreach (var c in content) if (c is not null) row.Children!.Add(c);
        return row;
    }

    Div Switch(string name, string? note, bool on, Action<bool> set, bool enabled = true) =>
        Row(name, note, new ToggleSwitch { IsChecked = on, IsEnabled = enabled, IsCheckedChanged = v => Set(() => set(v)) });

    Div Choice<T>(string name, string? note, IReadOnlyList<(T Value, string Name)> items, T current, Action<T> set)
    {
        var names = new string[items.Count];
        int selected = 0;
        for (int i = names.Length - 1; i >= 0; i--)
        {
            names[i] = items[i].Name;
            if (EqualityComparer<T>.Default.Equals(items[i].Value, current)) selected = i;
        }
        return Row(name, note, new ComboBox
        {
            Class = "st-field", ItemsSource = names, SelectedIndex = selected,
            SelectedIndexChanged = i => { if (i >= 0 && i < items.Count && !EqualityComparer<T>.Default.Equals(items[i].Value, current)) Set(() => set(items[i].Value)); },
        });
    }

    Div Field(string name, string? note, string value, Action<string> set, string watermark = "", bool secret = false) =>
        Row(name, note, new TextBox { Class = "st-field", Text = value, Watermark = watermark, IsPassword = secret, TextChanged = t => { if (t != value) Set(() => set(t)); } });

    Div Number(string name, string? note, double value, double min, double max, double step, Action<double> set) =>
        Row(name, note, new NumericUpDown { Class = "st-field", Value = value, Minimum = min, Maximum = max, Increment = step, ValueChanged = v => { if (v is { } n && n != value) Set(() => set(Math.Clamp(n, min, max))); } });

    static Node Action(string icon, string label, Action click, bool primary = false, bool enabled = true) => Ui.IconButton(icon, label, _ => click(), css: primary ? "primary" : "", label: label, enabled: enabled);

    // ---- pages ----

    IEnumerable<Node> General() =>
    [
        Card(
            Choice(L.T("Language"), null, [(AppLanguage.System, L.T("Same as Windows")), (AppLanguage.Vietnamese, "Tiếng Việt"), (AppLanguage.English, "English")], C.Language, v =>
            {
                C.Language = v; L.SetLanguage(v); App.Controller.RebuildMenu();
            }),
            Choice(L.T("Appearance"), L.T("Applies to windows. The capture tools have a setting of their own."), [(AppearanceMode.System, L.T("Same as Windows")), (AppearanceMode.Light, L.T("Light")), (AppearanceMode.Dark, L.T("Dark"))], C.Appearance, v => { C.Appearance = v; ToolWindow.Retheme(); }),
            Switch(L.T("Start with Windows"), null, Autostart.IsEnabled, Autostart.Set),
            Number(L.T("Message duration (seconds)"), L.T("0 hides everyday messages. Errors are always shown."), C.ToastSeconds, 0, 30, 0.5, v => C.ToastSeconds = v),
            Choice(L.T("Click on the icon next to the clock"), L.T("With Alt it always opens the shelf."), [(TrayClick.Capture, L.T("Capture a region")), (TrayClick.Menu, L.T("Open the menu")), (TrayClick.Window, L.T("Open this window")), (TrayClick.Shelf, L.T("Open the shelf"))], C.TrayClick, v => { C.TrayClick = v; App.Controller.RebuildMenu(); })),
        Group(L.T("Saving")),
        Card(
            Row(L.T("Folder"), ImageActions.SaveFolder, Action("external", L.T("Open"), () => ImageActions.OpenFolder(ImageActions.SaveFolder)), Action("folder", L.T("Change…"), PickFolder), string.IsNullOrWhiteSpace(C.SaveDirectory) ? null : Action("retry", L.T("Default"), () => Set(() => C.SaveDirectory = null))),
            Field(L.T("File name"), L.T("Example: {0}", FilenameTemplate.Render(C.FilenameTemplate, DateTime.Now, 1280, 720, (PictureCodecs.IsWritable(C.ExportFormat) ? C.ExportFormat : ExportFormat.Png).Extension())), C.FilenameTemplate, v => C.FilenameTemplate = v, FilenameTemplate.Default),
            PictureFormat(),
            Switch(L.T("Save at 100 % scale"), L.T("Makes pictures from high-resolution displays smaller."), C.ExportAt1x, v => C.ExportAt1x = v)),
        .. TransferRows(),
    ];

    void PickFolder() => Ui.Run("settings", async () =>
    {
        var picked = await Application.Current!.Platform.Files.PickFolderAsync(new FilePickerOptions { Title = L.T("Choose the folder for screenshots") });
        if (picked.Status == PickerStatus.Ok && picked.Value?.Path is { } path) Set(() => C.SaveDirectory = path);
    });

    IEnumerable<Node> Capture() =>
    [
        Card(
            Choice(L.T("Recognize under the pointer"), null, [(AutoSnapMode.WindowAndControls, L.T("Windows and their parts")), (AutoSnapMode.WindowOnly, L.T("Windows only")), (AutoSnapMode.Off, L.T("Nothing"))], C.AutoSnap, v => C.AutoSnap = v),
            Switch(L.T("Dark tool bars"), null, C.DarkTools, v => C.DarkTools = v),
            Switch(L.T("Buttons for choosing what to do"), L.T("Shown at the top until a region is chosen."), C.ShowModeBar, v => C.ShowModeBar = v),
            Switch(L.T("Magnifier"), null, C.ShowMagnifier, v => C.ShowMagnifier = v),
            Switch(L.T("Shortcut tips"), null, C.ShowShortcutTips, v => C.ShowShortcutTips = v),
            Number(L.T("Delayed screenshot (seconds)"), L.T("Time to open a menu before the screen is frozen."), C.DelaySeconds, 1, 60, 1, v => { C.DelaySeconds = (int)v; App.Controller.RebuildMenu(); }),
            Choice(L.T("Capture of the whole screen"), L.T("With Alt it is always saved without copying."), [(FullScreenOutput.Copy, L.T("Copy")), (FullScreenOutput.Save, L.T("Save")), (FullScreenOutput.CopyAndSave, L.T("Copy and save"))], C.FullScreenOutput, v => { C.FullScreenOutput = v; App.Controller.RebuildMenu(); }),
            Choice(L.T("Color format"), L.T("Used when a color is copied."), [.. Enum.GetValues<ColorCopyFormat>().Select(f => (f, f.ToString().ToUpperInvariant()))], C.ColorFormat, v => C.ColorFormat = v)),
        Group(L.T("Keys inside the capture screen")),
        Card([.. CanvasKeys.All.Select(CanvasRow)]),
        new Div { Class = "row st-tools", Children = [Action("retry", L.T("Restore the default keys"), () => Set(() => { _keyNote = null; C.CanvasKeyOverrides.Clear(); })), Status()] },
    ];

    IEnumerable<Node> Recording()
    {
        var r = C.Recording;
        return
        [
            Card(
                Choice(L.T("Format"), null, [(RecordingFormat.Gif, "GIF"), (RecordingFormat.Mp4, "MP4")], C.RecordingFormat, v => C.RecordingFormat = v),
                Choice(L.T("MP4 frame rate"), null, [(15, "15 fps"), (24, "24 fps"), (30, "30 fps"), (60, "60 fps"), (120, "120 fps")], r.Fps, v => C.Recording = C.Recording with { Fps = v }),
                Choice(L.T("GIF frame rate"), null, [(8, "8 fps"), (10, "10 fps"), (12, "12 fps"), (15, "15 fps"), (20, "20 fps"), (25, "25 fps")], r.GifFps, v => C.Recording = C.Recording with { GifFps = v }),
                Choice(L.T("MP4 size"), L.T("The longest side of the file"), Sizes(), r.VideoSize, v => C.Recording = C.Recording with { VideoSize = v }),
                Choice(L.T("GIF size"), null, Sizes(), r.GifSize, v => C.Recording = C.Recording with { GifSize = v }),
                Choice(L.T("After recording"), L.T("When the shortcut ends the recording or a GIF is full"), [(RecordingTarget.Edit, L.T("Open the editor")), (RecordingTarget.Copy, L.T("Copy the file")), (RecordingTarget.Save, L.T("Save")), (RecordingTarget.SaveAs, L.T("Save as…"))], r.Finish, v => C.Recording = C.Recording with { Finish = v })),
            Group(L.T("Picture")),
            Card(
                Switch(L.T("Countdown"), null, r.Countdown, v => C.Recording = C.Recording with { Countdown = v }),
                Switch(L.T("Show the mouse pointer"), null, r.ShowCursor, v => C.Recording = C.Recording with { ShowCursor = v }),
                Switch(L.T("Show clicks and shortcuts"), L.T("Plain typing is never shown."), C.RecordInteractionHud, v => C.RecordInteractionHud = v)),
            Group(L.T("Sound in MP4")),
            Card(
                Switch(L.T("Record system sound"), null, r.SystemAudio, v => C.Recording = C.Recording with { SystemAudio = v }),
                Switch(L.T("Record the microphone"), null, r.Microphone, v => C.Recording = C.Recording with { Microphone = v })),
        ];
        static (int, string)[] Sizes() => [.. ClipDelivery.Sizes.Select(s => (s, ClipDelivery.SizeName(s)))];
    }

    IEnumerable<Node> Text()
    {
        var installed = OcrService.Languages;
        var x = C.Latex;
        var models = C.Translators.Where(t => t.IsLlm).Select(t => (t.Id, t.DisplayName)).ToList();
        return
        [
            Card(
                Choice(L.T("Recognition language"), L.T("Windows provides the languages. Add more under Windows Settings > Time & language > Language."), [("", L.T("Same as Windows")), .. installed], C.OcrLanguage, v => C.OcrLanguage = v),
                Choice(L.T("Show the result"), L.T("Automatic copies short text and opens a window for long text."), [(OcrPresentation.Auto, L.T("Automatic")), (OcrPresentation.SilentCopy, L.T("Always copy")), (OcrPresentation.DualPane, L.T("Always open a window"))], C.OcrPresentation, v => C.OcrPresentation = v),
                Switch(L.T("Join lines into paragraphs"), null, C.OcrMergeParagraphs, v => C.OcrMergeParagraphs = v),
                Choice(L.T("Search engine"), null, [.. Enum.GetValues<SearchEngine>().Select(e => (e, e.ToString()))], C.SearchEngine, v => C.SearchEngine = v)),
            Group(L.T("Formulas to LaTeX")),
            Card(
                Choice(L.T("Service"), L.T("The picture of the formula is sent to this service."), [(LatexEngine.LanguageModel, L.T("Language model")), (LatexEngine.SimpleTex, "SimpleTex"), (LatexEngine.Mathpix, "Mathpix")], x.Engine, v => C.Latex = C.Latex with { Engine = v }),
                x.Engine == LatexEngine.LanguageModel ? Choice(L.T("Model"), models.Count == 0 ? L.T("Add a language model on the Translation page first.") : null, [("", L.T("First available")), .. models], x.ProfileId, v => C.Latex = C.Latex with { ProfileId = v }) : null,
                x.Engine == LatexEngine.SimpleTex ? Secret(L.T("Access token"), LatexRecognizer.SimpleTexSecret) : null,
                x.Engine == LatexEngine.Mathpix ? Field("App ID", null, x.MathpixAppId, v => C.Latex = C.Latex with { MathpixAppId = v }) : null,
                x.Engine == LatexEngine.Mathpix ? Secret("App key", LatexRecognizer.MathpixSecret) : null),
        ];
    }

    IEnumerable<Node> Shelf() =>
    [
        Card(
            Choice(L.T("Open the shelf"), L.T("The shelf holds pictures, files and text for later, at the top of the screen."), [(ShelfTrigger.TopEdgeHover, L.T("Pointer at the top edge")), (ShelfTrigger.ManualOnly, L.T("Shortcut only")), (ShelfTrigger.AlwaysShown, L.T("Always shown"))], C.ShelfTrigger, v => C.ShelfTrigger = v),
            Switch(L.T("Add new screenshots to the shelf"), L.T("Finished recordings too."), C.AutoAddToShelf, v => C.AutoAddToShelf = v),
            Choice(L.T("Preview after a screenshot"), L.T("A small card in the corner with quick actions."), [(QuickAccessMode.SaveOnly, L.T("Saved files and whole screens")), (QuickAccessMode.SaveAndCapture, L.T("Every screenshot")), (QuickAccessMode.Off, L.T("Off"))], C.QuickAccess, v => C.QuickAccess = v)),
        Group(L.T("Pins")),
        PinGlow(),
        Group(L.T("History")),
        Card(Number(L.T("Pictures to keep"), L.T("Stored on this computer only. 0 turns the history off."), C.HistoryLimit, 0, 200, 5, v => C.HistoryLimit = (int)v)),
    ];

    Node Status() => new Text(_status ?? "") { Class = "st-note grow" };
}
