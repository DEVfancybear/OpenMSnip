using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    /// <summary>What the program can do, as buttons. This is the first thing a new user sees.</summary>
    IEnumerable<Node> Home() =>
    [
        new Div { Class = "home-intro", Children = [new Text(L.T("Choose what to do, then drag over the part of the screen you want. Esc goes back.")) { Class = "grow" }, Action("info", L.T("Quick tips"), TipsView.Show, primary: !C.TipsSeen)] },
        Tiles(
            Tile("camera", L.T("Capture a region"), L.T("Drag over a region or click a window, then draw on it, copy or save it"), GlobalAction.Capture, main: true),
            Tile("video", L.T("Record the screen"), L.T("A region or the whole screen as GIF or MP4, with sound if you like"), GlobalAction.Record, main: true)),
        Tiles(
            Tile("fullscreen", L.T("Capture the whole screen"), C.FullScreenOutput switch { FullScreenOutput.Copy => L.T("Copied at once"), FullScreenOutput.Save => L.T("Saved at once"), _ => L.T("Copied and saved at once") }, GlobalAction.FullScreen, alternate: () => App.Controller.CaptureFullScreen(FullScreenOutput.Save)),
            Tile("longshot", L.T("Scrolling screenshot"), L.T("Joins a long page into one picture"), GlobalAction.LongShot)),
        Tiles(
            Tile("timer", L.T("Capture in {0} seconds", C.DelaySeconds), L.T("Time to open a menu first"), GlobalAction.DelayedCapture, extra: DelayChips()),
            Tile("retry", L.T("Last region again"), L.T("The same place as before, copied at once"), GlobalAction.RepeatCapture)),
        Group(L.T("Text and translation")),
        Tiles(
            Tile("ocr", L.T("Recognize text"), L.T("Copies text and QR codes from the screen"), GlobalAction.Ocr),
            Tile("translate", L.T("Translate a region"), L.T("Puts the translation over the original"), GlobalAction.Translate)),
        Tiles(
            Tile("keyboard", L.T("Translate text"), L.T("Type or paste it into a window"), GlobalAction.TextTranslate, () => global::OpenMSnip.Translation.TranslateView.Show("")),
            Tile("formula", L.T("Formula to LaTeX"), L.T("Needs a language model, see Translation"), GlobalAction.Latex)),
        Group(L.T("Pictures")),
        Tiles(
            Tile("pin", L.T("Pin the clipboard"), L.T("Keeps a picture or text above all windows"), GlobalAction.Pin, () => App.Controller.Run(GlobalAction.Pin)),
            Tile("shelf", L.T("Shelf"), L.T("Pictures, files and text at the top edge of the screen"), GlobalAction.ToggleShelf, () => App.Controller.Run(GlobalAction.ToggleShelf))),
        Tiles(
            Tile("history", L.T("Screenshot history"), L.T("Find, copy or save a recent picture"), GlobalAction.History, global::OpenMSnip.Shelf.HistoryView.Show),
            Tile("collage", L.T("Join pictures"), L.T("Several pictures become one"), GlobalAction.Collage, () => global::OpenMSnip.Shelf.CollageView.Show([]))),
        new Text(L.T("When this window is closed, OpenMSnip stays next to the clock and the shortcuts keep working. Quit it there with a right click.")) { Class = "home-foot" },
    ];

    static Node Tiles(params ReadOnlySpan<Node> tiles) => new Div { Class = "home-row", Children = [.. tiles.ToArray()] };

    /// <summary>Without an own click the command reads the screen, so the window gets out of the way first.</summary>
    static Node Tile(string icon, string name, string note, GlobalAction? action, Action? click = null, bool main = false, Action? alternate = null, IEnumerable<Node>? extra = null)
    {
        var row = new NodeList
        {
            new Div { Class = "home-icon", Children = [Icons.Get(icon)] },
            new Div { Class = "st-name", Children = [new Text(name) { Class = "home-name" }, new Text(note) { Class = "st-note" }] },
        };
        foreach (var node in extra ?? []) row.Add(node);
        if (action is { } a && C.HotKeysEnabled && C.HotKey(a) is { } key) row.Add(new Text(key.Display) { Class = "home-key" });
        return new Div { Class = ClassValue.Cx("home-tile", ("main", main)), Role = Role.Button, AriaLabel = name, Children = row, OnClick = e => { if (alternate is not null && e.Modifiers.Has(KeyModifiers.Alt)) Leave(alternate); else if (click is not null) click(); else Leave(() => App.Controller.Run(action!.Value)); } };
    }

    /// <summary>The window goes to the taskbar, where it is found again, and is gone from the screen before that is captured.</summary>
    static void Leave(Action then)
    {
        if (s_window is { IsClosed: false } open) open.Minimize();
        Ui.After(400, then);
    }

    const string HomeCss = """
        .home-intro { display: flex; flex-direction: row; align-items: center; gap: 12px; color: var(--aw-text-muted); line-height: 1.4; margin-bottom: 14px; }
        .home-foot { font-size: 12px; color: var(--aw-text-muted); line-height: 1.4; margin-top: 14px; }
        .home-row { width: 100%; display: flex; flex-direction: row; gap: 10px; margin-bottom: 10px; }
        .home-tile { flex: 1; min-width: 0; min-height: 58px; padding: 9px 12px; display: flex; flex-direction: row; align-items: center; gap: 12px; border: 1px solid var(--aw-border); border-radius: 9px; background-color: #8080800f; cursor: pointer; }
        .home-tile:hover { background-color: #8080802a; border-color: #3b82f6; }
        .home-tile:active { background-color: #3b82f633; }
        .home-tile.main { min-height: 78px; background-color: #3b82f61f; border-color: #3b82f680; }
        .home-tile.main:hover { background-color: #3b82f63d; }
        .home-icon { width: 36px; height: 36px; flex-shrink: 0; border-radius: 8px; display: flex; align-items: center; justify-content: center; color: #3b82f6; background-color: #3b82f626; }
        .main .home-icon { width: 44px; height: 44px; color: #ffffff; background-color: #3b82f6; }
        .home-name { font-weight: 600; }
        .home-key { flex-shrink: 0; padding: 2px 7px; font-size: 11px; border-radius: 5px; border: 1px solid var(--aw-border); color: var(--aw-text-muted); }

        """;
}
