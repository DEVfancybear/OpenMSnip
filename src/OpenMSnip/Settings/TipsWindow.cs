using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

/// <summary>A few things that nobody finds alone. Opens once with the settings, later by its button.</summary>
public sealed class TipsView : Component
{
    static Window? s_window;
    readonly Ref<Element> _root = new();

    public static void Show()
    {
        App.Config.TipsSeen = true;
        App.SaveConfig();
        if (s_window is { IsClosed: false } open) { open.ForceForeground(); return; }
        s_window = ToolWindow.Show(L.T("Quick tips"), new TipsView(), new Size(520, 560), min: new Size(400, 320), remember: "tips");
        // A closed window would keep everything that it has shown.
        s_window.Closed += w => { if (s_window == w) s_window = null; };
    }

    static string Combo(GlobalAction action) => App.Config.HotKeysEnabled && App.Config.HotKey(action) is { } key ? key.Display : $"\"{action.Title()}\"";

    protected override void OnMount() => Ui.FocusWhenReady(_root);

    protected override string GlobalStyleSheet => """
        .tips { width: 100%; height: 100%; display: flex; flex-direction: column; outline: none; }
        .tips-list { flex: 1; min-height: 0; overflow-y: auto; padding: 18px 20px 6px 20px; display: flex; flex-direction: column; gap: 14px; }
        .tip { display: flex; flex-direction: row; gap: 12px; }
        .tip-icon { width: 32px; height: 32px; flex-shrink: 0; border-radius: 8px; display: flex; align-items: center; justify-content: center; color: #3b82f6; background-color: #3b82f626; }
        .tip-text { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 2px; }
        .tip-name { font-weight: 600; }
        .tip-note { color: var(--aw-text-muted); line-height: 1.4; }
        .tips-foot { padding: 12px 20px; display: flex; flex-direction: row; justify-content: flex-end; border-top: 1px solid var(--aw-border); }
        """;

    protected override Node Build() => new Div
    {
        Class = "tips", Ref = _root, TabIndex = 0, OnKeyDown = e => { if (e.PhysicalKey == PhysicalKey.Escape && !e.IsRepeat) { e.PreventDefault(); HostWindow?.Close(); } }, Children =
        [
            new Div { Class = "tips-list", Children =
            [
                One("camera", L.T("Click a window instead of dragging"), L.T("{0} freezes the screen. A click takes the window under the pointer, dragging takes any region. Then draw, copy with Enter or save.", Combo(GlobalAction.Capture))),
                One("undo", L.T("Esc goes back one step"), L.T("It first drops the tool, then the region, and only then ends the screenshot.")),
                One("pin", L.T("Keep something in view"), L.T("{0} pins what you copied, pictures and text alike, above all windows. The wheel zooms, a double click closes it.", Combo(GlobalAction.Pin))),
                One("timer", L.T("Capture an open menu"), L.T("{0} counts down first, so that you can open the menu. The small bar at the top can be moved, and Esc cancels.", Combo(GlobalAction.DelayedCapture))),
                One("ocr", L.T("Copy text from anywhere"), L.T("{0} reads text and QR codes from the screen. Short text is on the clipboard at once.", Combo(GlobalAction.Ocr))),
                One("shelf", L.T("Put things aside"), L.T("Hold the pointer at the middle of the top edge of the screen, also while you drag files, or use {0}. The shelf keeps them until you need them.", Combo(GlobalAction.ToggleShelf))),
                One("history", L.T("Find the last screenshots again"), L.T("They are in the menu next to the clock: a click copies one, with Ctrl it is pinned, with Shift its text is read.")),
                One("info", L.T("Fewer messages"), L.T("Set the message duration to 0 under Settings > General. Errors are still shown.")),
            ] },
            new Div { Class = "tips-foot", Children = [Ui.IconButton("check", L.T("Got it"), _ => s_window?.Close(), css: "primary", label: L.T("Got it"))] },
        ],
    };

    static Div One(string icon, string name, string note) => new()
    {
        Class = "tip", Children = [new Div { Class = "tip-icon", Children = [Icons.Get(icon, 18)] }, new Div { Class = "tip-text", Children = [new Text(name) { Class = "tip-name" }, new Text(note) { Class = "tip-note" }] }],
    };
}
