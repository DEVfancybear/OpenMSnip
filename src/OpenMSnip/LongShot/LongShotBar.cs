using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.LongShot;

/// <summary>All commands of a scrolling screenshot, below the region.</summary>
sealed class LongShotBar(LongShotSession session) : Component
{
    public static readonly Size Size = new(664, 50);
    string? _tip;

    public void Refresh() => Invalidate();

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .lsb { width: 100%; height: 100%; padding: 6px 7px 8px; }
        .tb.lsb-bar { width: 100%; }
        .lsb-tip { flex: 1; min-width: 0; padding: 0 6px; font-size: 12px; color: var(--tb-soft); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        """;

    Node Button(string icon, string tip, Action click, bool active = false, bool enabled = true, string css = "", string? label = null) =>
        Ui.IconButton(icon, tip, _ => click(), active, enabled, t => { if (_tip != t) { _tip = t; Invalidate(); } }, css, label);

    Node Outcome(string icon, string tip, LongShotOutcome outcome, string css = "", string? label = null) =>
        Button(icon, tip, () => session.Finish(outcome), enabled: session.State.Length > 0, css: css, label: label);

    protected override Node Build()
    {
        var state = session.State;
        var (onward, back) = state.Horizontal ? ("scroll-right", "scroll-left") : ("scroll-down", "scroll-up");
        string Way(bool forward) => (state.Horizontal, forward) switch
        {
            (false, true) => L.T("Scroll down automatically"), (false, false) => L.T("Scroll up automatically"),
            (true, true) => L.T("Scroll right automatically"), (true, false) => L.T("Scroll left automatically"),
        };
        Node Auto(bool forward, string icon, string? label) => state.Auto == forward
            ? Button("pause", L.T("Stop the automatic scrolling"), () => session.ToggleAutoScroll(forward), active: true, label: label)
            : Button(icon, Way(forward), () => session.ToggleAutoScroll(forward), label: label);
        return new Div
        {
            Class = "root lsb " + AnnotationToolbar.Tone, Children = [new Div { Class = "tb lsb-bar", Children =
            [
                Auto(true, onward, L.T("Auto scroll")), Auto(false, back, null),
                Button("swap", state.Horizontal ? L.T("Scroll up and down instead") : L.T("Scroll sideways instead"), session.SwitchAxis, state.Horizontal),
                AnnotationToolbar.Separator(),
                Button("undo", L.T("Remove the last part") + " (Ctrl+Z)", session.Undo, enabled: state.CanUndo),
                Button("retry", L.T("Start again"), session.Restart),
                new Text(_tip ?? (state.Gaps > 0 ? L.T("A line marks a part that was skipped") : state.Size)) { Class = "lsb-tip" },
                Outcome("pen", L.T("Draw on the picture"), LongShotOutcome.Annotate),
                Outcome("ocr", L.T("Recognize text"), LongShotOutcome.Ocr),
                Outcome("translate", L.T("Translate"), LongShotOutcome.Translate),
                Outcome("pin", L.T("Pin to desktop"), LongShotOutcome.Pin),
                Ui.IconButton("save", L.T("Save"), e => session.Finish(e.Modifiers.Has(KeyModifiers.Alt) ? LongShotOutcome.SaveAs : LongShotOutcome.Save), enabled: state.Length > 0, hover: t => { _tip = t; Invalidate(); }),
                Outcome("folder", L.T("Save as…"), LongShotOutcome.SaveAs),
                AnnotationToolbar.Separator(),
                Button("close", L.T("Cancel") + " (Esc)", session.Cancel, css: "danger"),
                Outcome("check", L.T("Copy to clipboard") + " (Ctrl+Enter)", LongShotOutcome.Copy, "primary", L.T("Copy")),
            ] }],
        };
    }
}
