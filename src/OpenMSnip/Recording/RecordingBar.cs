using System.Globalization;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>The bar beside the region: countdown, recording with the drawing tools, and the progress of the file.</summary>
sealed class RecordingBar(RecordingSession session) : Component
{
    /// <summary>Width of the bar while recording, in logical points.</summary>
    public const float Width = 720;
    const float RowHeight = 42, Margin = 6;

    readonly Ref<Element> _root = new();
    readonly State<string> _time = new("");
    string? _tip;

    public Size Size => session.State is RecordingState.Countdown or RecordingState.Saving ? new Size(440, RowHeight + Margin * 2)
        : new Size(Width, session.IsDrawing ? RowHeight * 2 + Margin * 3 : RowHeight + Margin * 2);

    public void Refresh() { Tick(); Invalidate(); }

    /// <summary>Only the time goes on, which does not build the bar again.</summary>
    public void Tick() => _time.Value = Time(session.Milliseconds) + (App.Config.RecordingFormat == RecordingFormat.Mp4 ? "" : " / " + Time(RecordingSession.LongestGif));

    public const string StyleSheet = """
        .rec { width: 100%; height: 100%; padding: 6px; display: flex; flex-direction: column; gap: 6px; outline: none; }
        .tb.rec-panel { width: 100%; height: 42px; flex-shrink: 0; padding: 0 9px; display: flex; flex-direction: row; align-items: center; gap: 4px; }
        .rec-time { font-size: 15px; font-weight: 600; min-width: 48px; white-space: nowrap; }
        .rec-dot { width: 9px; height: 9px; border-radius: 5px; background-color: #ef4444; margin: 0 4px; flex-shrink: 0; }
        .rec-hold { background-color: #fbbf24; }
        .rec-tip { flex: 1; min-width: 0; font-size: 12px; color: var(--tb-soft); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .rec-track { flex: 1; height: 6px; border-radius: 3px; background-color: var(--tb-line); overflow: hidden; }
        .rec-done { height: 6px; background-color: var(--tb-accent); }
        """;

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + StyleSheet;

    void Hover(string? tip) { _tip = tip; Invalidate(); }

    void KeyDown(KeyEvent e)
    {
        if (e.IsRepeat) return;
        bool live = session.State is RecordingState.Recording or RecordingState.Paused;
        if (e.PhysicalKey == PhysicalKey.Space && live) session.TogglePause();
        else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter && live) session.Finish(RecordingTarget.Copy);
        else if (e.PhysicalKey == PhysicalKey.Escape && live) { if (session.IsDrawing) session.ToggleDrawing(); else session.Cancel(); }
        else return;
        e.PreventDefault();
    }

    protected override Node Build() => new Div
    {
        Class = "root rec " + AnnotationToolbar.Tone, TabIndex = 0, Ref = _root, OnKeyDown = KeyDown,
        // The buttons leave the keyboard with the recorded program; the free area takes it for Space, Enter and Esc.
        OnPointerDown = _ => { session.FocusBar(); _root.Current?.Focus(); },
        Children = session.State switch
        {
            RecordingState.Countdown => [Row(Countdown())],
            RecordingState.Saving => [Row(Saving())],
            _ when session.Ink is { } ink => [Row(Live()), Row(Tools(ink))],
            _ => [Row(Live())],
        },
    };

    static Node Row(params Node[] items) => new Div { Class = "tb rec-panel", Children = [.. items] };

    Node[] Countdown() =>
    [
        new Div { Class = "rec-dot" },
        new Text(L.T("Recording in {0}…", Math.Max(1, session.Remaining))) { Class = "rec-tip" },
        Ui.IconButton("chevron-left", L.T("Back to the region") + " (Esc)", _ => session.BackToRegion(), label: L.T("Back")),
        Ui.IconButton("record", L.T("Start now") + " (Enter)", _ => session.SkipCountdown(), css: "primary", label: L.T("Start now")),
    ];

    Node[] Saving() =>
    [
        new Text(L.T("Writing the file… {0} %", (int)(session.Progress * 100))) { Class = "rec-time" },
        new Div { Class = "rec-track", Children = [new Div { Class = "rec-done", Style = string.Create(CultureInfo.InvariantCulture, $"width:{session.Progress * 100:0}%") }] },
        Ui.IconButton("scissors", L.T("Stop writing and open the editor"), _ => session.EditInstead(), label: L.T("Edit")),
    ];

    Node[] Live()
    {
        bool video = App.Config.RecordingFormat == RecordingFormat.Mp4, paused = session.State == RecordingState.Paused;
        var time = Text.Bind(() => _time.Value);
        time.Class = "rec-time";
        return
        [
            new Div { Class = paused ? "rec-dot rec-hold" : "rec-dot" },
            time,
            new Text(_tip ?? (paused ? L.T("Paused") : $"{(video ? "MP4" : "GIF")} · {session.Size}")) { Class = "rec-tip" },
            Ui.IconButton("keyboard", L.T("Show clicks and shortcuts"), _ => session.ToggleInputDisplay(), App.Config.RecordInteractionHud, hover: Hover),
            Ui.IconButton("pen", L.T("Draw on the screen (Alt+click removes all)"), e => { if (e.Modifiers.Has(KeyModifiers.Alt)) session.ClearDrawing(); else session.ToggleDrawing(); }, session.IsDrawing, hover: Hover, label: L.T("Draw")),
            Ui.IconButton(paused ? "play" : "pause", (paused ? L.T("Continue") : L.T("Pause")) + " " + L.T("(Space after a click on the time)"), _ => session.TogglePause(), hover: Hover),
            AnnotationToolbar.Separator(),
            Ui.IconButton("trash", L.T("Discard"), _ => session.Cancel(), css: "danger", hover: Hover),
            Ui.IconButton("scissors", L.T("Finish and edit"), _ => session.Finish(RecordingTarget.Edit), hover: Hover, label: L.T("Edit")),
            Ui.IconButton("save", L.T("Finish and save (Alt+click: Save as)"), e => session.Finish(e.Modifiers.Has(KeyModifiers.Alt) ? RecordingTarget.SaveAs : RecordingTarget.Save), hover: Hover, label: L.T("Save")),
            Ui.IconButton("copy", L.T("Finish and copy the file"), _ => session.Finish(RecordingTarget.Copy), css: "primary", hover: Hover, label: L.T("Copy")),
        ];
    }

    Node[] Tools(InkView ink) =>
    [
        .. RecordingInk.Tools.Select((t, i) => Ui.IconButton(AnnotationToolbar.Icon(t), $"{AnnotationToolbar.Name(t)} ({i + 1})", _ => ink.Tool = t, ink.Tool == t, hover: Hover)),
        AnnotationToolbar.Separator(),
        Ui.IconButton("timer", L.T("Marks fade away after 2.6 seconds") + " (F)", _ => ink.Fades = !ink.Fades, ink.Fades, hover: Hover, label: L.T("Fade")),
        AnnotationToolbar.Separator(),
        .. RecordingInk.Widths.Select((w, i) => Dot(ink, w, 5 + i * 3)),
        AnnotationToolbar.Separator(),
        .. AnnotationStyle.Presets.Select(c => Swatch(ink, c)),
        AnnotationToolbar.Separator(),
        Ui.IconButton("undo", L.T("Undo") + " (Ctrl+Z)", _ => ink.Undo(), enabled: ink.CanUndo, hover: Hover),
        Ui.IconButton("redo", L.T("Redo") + " (Ctrl+Shift+Z)", _ => ink.Redo(), enabled: ink.CanRedo, hover: Hover),
        Ui.IconButton("trash", L.T("Remove all marks") + " (C)", _ => ink.Clear(), enabled: ink.Marks.Count > 0, css: "danger", hover: Hover),
    ];

    Node Dot(InkView ink, float width, int dot)
    {
        var name = L.T("Line width") + ": " + width.ToString("0.#", CultureInfo.CurrentCulture) + " " + L.T("(or turn the wheel)");
        return new Div
        {
            Class = MathF.Abs(ink.Width - width) < 0.3f ? "dot on" : "dot", Role = Role.Button, AriaLabel = name,
            Children = [new Div { Class = "dot-fill", Style = $"width:{dot}px;height:{dot}px;border-radius:{dot / 2}px" }],
            OnPointerDown = e => e.StopPropagation(), OnClick = _ => ink.Width = width, OnPointerEnter = _ => Hover(name), OnPointerLeave = _ => Hover(null),
        };
    }

    static Div Swatch(InkView ink, Color color) => new()
    {
        Class = ink.Color == color ? "swatch on" : "swatch", Role = Role.Button, AriaLabel = AnnotationInteractor.Hex(color),
        Children = [new Div { Class = "swatch-fill", Style = $"background-color:{AnnotationInteractor.Hex(color)}" }],
        OnPointerDown = e => e.StopPropagation(), OnClick = _ => ink.Color = color,
    };

    public static string Time(long ms) => ms >= 3_600_000 ? $"{ms / 3_600_000}:{ms / 60_000 % 60:00}:{ms / 1000 % 60:00}" : $"{ms / 60_000:00}:{ms / 1000 % 60:00}";
}
