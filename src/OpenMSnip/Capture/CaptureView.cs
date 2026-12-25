using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Capture;

/// <summary>Overlay for one display: choose a region, draw on it and pick what to do with it.</summary>
public sealed partial class CaptureView : Component, IDisposable
{
    /// <summary>What the pressed pointer is doing with the region, and what that needs. Null while nothing is pressed.</summary>
    closed record Drag(Point Anchor)
    {
        /// <summary>Still a click, as long as the pointer rests.</summary>
        public sealed record Press(Point Anchor) : Drag(Anchor);
        public sealed record Create(Point Anchor) : Drag(Anchor);
        public sealed record Move(Point Anchor, Rect Initial) : Drag(Anchor);
        public sealed record Resize(Point Anchor, Rect Initial, ResizeHandle Handle) : Drag(Anchor);
    }

    enum Panel { None, Radius, Backdrop, Watermark, Window }

    readonly CaptureSession _session;
    readonly Display _display;
    readonly Bitmap _shot;
    readonly AnnotationRenderer _renderer;
    readonly AnnotationInteractor _ink;
    readonly Ref<Element> _surface = new(), _root = new();
    readonly CancellationTokenSource _closing = new();

    Rect? _selection;
    Drag? _drag;
    Point _mouse;
    bool _hasMouse, _space;
    Panel _panel;
    string? _hint;
    string _cursor = "crosshair";
    ColorCopyFormat _format = App.Config.ColorFormat;
    bool _alt, _tips = App.Config.ShowShortcutTips, _magnifier = App.Config.ShowMagnifier, _magnifierForced, _caliper, _eyedropper, _relative;
    bool _drawn;
    bool _autoSnap = App.Config.AutoSnap != AutoSnapMode.Off;
    float _radiusRatio = App.Config.CornerRadiusRatio;
    BackdropStyle _backdrop;
    WatermarkStyle _watermark;

    Rect Bounds => new(0, 0, _display.LogicalSize.Width, _display.LogicalSize.Height);
    static AppConfig Config => App.Config;

    public CaptureView(CaptureSession session, Display display, Bitmap shot)
    {
        (_session, _display, _shot) = (session, display, shot);
        _renderer = new AnnotationRenderer(shot, display.Scale);
        _ink = new AnnotationInteractor(Config.DefaultStyle(), Invalidate, Repaint);
        _ink.EditingEnded += FocusCanvas;
        _ink.StyleChanged += style =>
        {
            int preset = Array.IndexOf(AnnotationStyle.Presets, style.Color);
            if (preset >= 0) Config.ColorIndex = preset;
            (Config.LineWidth, Config.FontSize, Config.BlockSize, Config.TextCapsule) = (style.LineWidth, style.FontSize, style.BlockSize, style.TextCapsule);
            (Config.ArrowStyle, Config.ShapeStyle, Config.DashedLines) = (style.Arrow, style.Shape, style.Dashed);
            App.SaveConfig();
        };
        var cursor = Win32.CursorPosition;
        if (display.Contains(cursor.X, cursor.Y)) { _mouse = display.ToLocal(cursor.X, cursor.Y); _hasMouse = true; }
        UpdateSnap();
    }

    public void Dispose()
    {
        _closing.Cancel();
        _renderer.Dispose();
    }

    public void FocusCanvas() => Ui.Post(() => _root.Current?.Focus());
    /// <summary>Shows a selection with its toolbar, as after dragging.</summary>
    internal void Preview(Rect selection) { SetSelection(selection); Refresh(); }
    internal bool HasSelection => _selection is not null;
    internal bool HasPointer => _hasMouse;
    internal void ModeChanged() => Refresh();
    /// <summary>Finishes with the region, the element under the pointer or, on request, the whole display.</summary>
    internal void Use(CaptureAction action, bool all = false) { if (all) SetSelection(Bounds); Finish(action); }
    void Repaint() => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    void Refresh() { Invalidate(); Repaint(); }

    protected override void OnMount() => _root.Current?.Focus();

    public void ClearSelection()
    {
        if (_selection is null && !_hasMouse) return;
        SetSelection(null);
        (_drag, _panel, _hasMouse, _moreMenu) = (null, Panel.None, false, false);
        _ink.Reset();
        Refresh();
    }

    void SetSelection(Rect? r)
    {
        _selection = r is { } v ? Snap(Geometry.Clamp(v, Bounds)) : null;
        _ink.Limit = _selection ?? default;
        ScanCodes();
    }

    /// <summary>Puts the region somewhere else in the same size and takes its marks along.</summary>
    void MoveSelection(Rect r)
    {
        if (_selection is not { } old) return;
        SetSelection(r);
        _ink.MoveAll(_selection!.Value.X - old.X, _selection.Value.Y - old.Y);
    }

    /// <summary>Aligns a rectangle to whole physical pixels.</summary>
    Rect Snap(Rect r)
    {
        float s = _display.Scale, x0 = MathF.Round(r.X * s), y0 = MathF.Round(r.Y * s);
        return new Rect(x0 / s, y0 / s, MathF.Max(1, MathF.Round(r.Right * s) - x0) / s, MathF.Max(1, MathF.Round(r.Bottom * s) - y0) / s);
    }

    float CornerRadius => _selection is { } s ? _radiusRatio * MathF.Min(s.Width, s.Height) / 2 : 0;

    ExportOptions Options => new()
    {
        CornerRadius = CornerRadius, Backdrop = _backdrop, Aspect = Config.BackdropAspect,
        Watermark = Config.Watermark with { Style = _watermark },
    };

    /// <summary>Recognition and translation have a second view, which Alt asks for.</summary>
    static CaptureCommand Command(CaptureAction action, bool otherView) => otherView ? new CaptureCommand.OtherView(action) : action;

    void Finish(CaptureCommand command)
    {
        _ink.CommitText();
        if (_selection is null && HoverRect is { } hover) SetSelection(hover);
        if (_selection is not { } selection) { SetSelection(Bounds); selection = _selection!.Value; }
        if (command.Action == CaptureAction.Translate ? TranslateInPlace(command is CaptureCommand.OtherView) : FinishTranslated(command)) return;
        if (LeastSize(command.Action) is { } least && (selection.Width < least.Width - 0.5f || selection.Height < least.Height - 0.5f))
        {
            Toast.Show(L.T("The region must be at least {0} × {1} for this", least.Width, least.Height), ToastKind.Info);
            if (_session.Immediate is not null) SetSelection(null);
            Refresh();
            return;
        }
        _session.Complete(new CaptureResult(command, _display, _shot, selection, [.. _ink.Items], Options));
    }

    /// <summary>Scrolling needs a part of the page to recognize it again, and videos have a smallest size.</summary>
    static Size? LeastSize(CaptureAction action) => action switch { CaptureAction.LongShot => new Size(LongShot.LongShotSession.MinWidth, LongShot.LongShotSession.MinHeight), CaptureAction.Record => new Size(48, 48), _ => null };

    // ---- layout ----

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + TranslationCss + """
        .cap { position: relative; width: 100%; height: 100%; overflow: hidden; outline: none; }
        .cap-surface { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .at-crosshair { cursor: crosshair; } .at-move { cursor: move; } .at-pointer { cursor: pointer; } .at-text { cursor: text; } .at-none { cursor: none; }
        .at-ew-resize { cursor: ew-resize; } .at-ns-resize { cursor: ns-resize; } .at-nwse-resize { cursor: nwse-resize; } .at-nesw-resize { cursor: nesw-resize; }
        .bars { position: absolute; display: flex; flex-direction: column; gap: 5px; align-items: flex-end; }
        .bars.start { align-items: flex-start; }
        .hint { padding: 5px 9px; font-size: 12px; white-space: nowrap; border-radius: 7px; }
        .slider-row { display: flex; flex-direction: row; align-items: center; gap: 8px; }
        .grad { width: 30px; height: 20px; border-radius: 6px; border: 2px solid var(--tb-line); cursor: pointer; }
        .grad.on { border-color: var(--tb-accent); }
        .chip { padding: 3px 8px; border-radius: 6px; font-size: 12px; cursor: pointer; color: var(--tb-ink); white-space: nowrap; }
        .chip:hover { background-color: var(--tb-hover); }
        .chip.on { background-color: var(--tb-on); color: var(--tb-accent); font-weight: 600; }
        .window-name { max-width: 220px; overflow: hidden; text-overflow: ellipsis; }
        .field.percent { width: 44px; min-width: 0; }
        .field { width: 130px; height: 24px; font-size: 12px; padding: 0 6px; border-radius: 6px; border: 1px solid var(--tb-edge); color: var(--tb-ink); background-color: var(--tb-hover); }
        .modes { position: absolute; left: 0; right: 0; top: 16px; display: flex; flex-direction: column; align-items: center; gap: 6px; }
        .tb.mode-bar { height: 46px; gap: 4px; padding: 0 6px; border-radius: 11px; }
        .tb .ib.mode { height: 34px; padding: 0 11px; gap: 7px; }
        .tb .ib.mode.on { background-color: #0c6ef3; color: #ffffff; }
        .mode-hint { padding: 4px 11px; font-size: 12px; }
        .tips { position: absolute; padding: 0 14px; display: flex; flex-direction: column; font-size: 12px; border-radius: 12px; pointer-events: none; }
        .tips-head { height: 34px; display: flex; flex-direction: row; align-items: center; justify-content: space-between; gap: 14px; }
        .tips-title { font-weight: 700; color: #8fbcff; }
        .tips-soft { font-size: 11px; color: #a9b1c2; }
        .tip-row { height: 26px; display: flex; flex-direction: row; align-items: center; gap: 10px; }
        .tip-keys { display: flex; flex-direction: row; justify-content: flex-end; }
        .tip-key { padding: 2px 7px; min-width: 10px; text-align: center; border-radius: 5.5px; font-size: 11.5px; font-weight: 600; color: #ffffff; background-color: #ffffff26; white-space: nowrap; }
        .tip-text { white-space: nowrap; color: #e5e9f2; }
        """;

    protected override Node Build()
    {
        var children = new NodeList
        {
            new DrawingSurface(Paint) { Class = "cap-surface at-" + _cursor, Ref = _surface },
        };
        if (_ink.BuildEditor(Point.Zero) is { } editor) children.Add(editor);
        (_barsBox, _pillsBox, _codePlaces) = (default, default, []);
        if (_translation is not null && _selection is { } translated) foreach (var part in BuildTranslation(_translation, translated)) children.Add(part);
        else if (_selection is { } selection && _drag is null && !_ink.IsDragging && _session.Immediate is null)
        {
            var (pills, bars) = (BuildPills(selection), BuildBars(selection));
            foreach (var code in BuildCodes(selection)) children.Add(code);
            children.Add(pills);
            children.Add(bars);
        }
        bool modes = Config.ShowModeBar && _selection is null && _drag is null && _hasMouse;
        _modesBox = modes ? new Rect(Bounds.Width / 2 - 350, 16, 700, _moreMenu ? 330 : 80) : default;
        if (modes) children.Add(BuildModes());
        _tipsBox = default;
        if (_tips && _translation is null && _drag is null && !_ink.IsDragging && _ink.Editing is null && _hasMouse && BuildTips() is { } tips) children.Add(tips);
        return new Div
        {
            Class = "root cap " + AnnotationToolbar.Tone, Ref = _root, TabIndex = 0, Children = children,
            OnPointerDownCapture = e => _stray.PointerDown(e.Position), OnPointerMoveCapture = _stray.PointerMove, OnPointerUpCapture = _ => _stray.PointerUp(),
            OnPointerDown = PointerDown, OnPointerMove = PointerMove, OnPointerUp = PointerUp, OnPointerLeave = _ => { if (_drag is null && _selection is null) { _hasMouse = false; Refresh(); } },
            OnWheel = Wheel, OnKeyDown = KeyDown, OnKeyUp = KeyUp,
        };
    }

    /// <summary>Widest row, used to decide which edge the bars are aligned to.</summary>
    float BarWidth => _panel == Panel.Watermark ? 790 : 740;
    readonly Ref<Element> _bars = new();
    /// <summary>Where the user dragged the bars to, and where the grip is held.</summary>
    Point? _barsAt, _barsGrip;
    /// <summary>How far they were dragged since then, and how wide they are.</summary>
    Point _barsShift;
    float _barsWidth;
    /// <summary>Where the bars and the buttons beside the region are, so that labels and tips keep away from them. Empty while they are hidden.</summary>
    Rect _barsBox, _pillsBox, _modesBox;
    IReadOnlyList<Rect> _codePlaces = [];
    bool _saveMenu, _stackedUp;

    Node BuildBars(Rect selection)
    {
        var bars = new NodeList { BuildToolbar() };
        if (_saveMenu) bars.Add(BuildSaveMenu());
        else if (_panel != Panel.None) bars.Add(BuildPanel());
        else if (AnnotationToolbar.StyleRow(_ink, SetHint, new(() => { Run(CanvasAction.Eyedropper, false, false); }, _eyedropper, HidePrivateData, _redacting)) is { } row) bars.Add(row);
        if (_hint is not null) bars.Add(new Div { Class = "panel hint", Children = [new Text(_hint)] });

        const float height = 122, margin = 8;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float tall = bars.Count * 41 - 5;
        if (_barsAt is { } at)
        {
            bool up = _stackedUp = at.Y > Bounds.Height - height;
            _barsBox = new Rect(at.X, up ? at.Y + 36 - tall : at.Y, BarWidth, tall);
            string place = up ? string.Create(inv, $"bottom:{Bounds.Height - at.Y - 36}px;flex-direction:column-reverse") : string.Create(inv, $"top:{at.Y}px");
            return new Div { Class = "bars start", Ref = _bars, Style = string.Create(inv, $"left:{at.X}px;{place}"), Children = bars, OnPointerDown = e => e.StopPropagation() };
        }
        bool below = selection.Bottom + margin + height <= Bounds.Height, above = selection.Y >= 36 + margin * 2;
        // Enough room under the region first, then above it, then inside its lower edge.
        float top = below ? selection.Bottom + margin : above ? selection.Y - margin - 36 : MathF.Max(margin, MathF.Min(selection.Bottom, Bounds.Height) - height - margin);
        bool start = selection.Right < BarWidth + margin;
        string x = start ? string.Create(inv, $"left:{Math.Clamp(selection.X, margin, MathF.Max(margin, Bounds.Width - BarWidth))}px") : string.Create(inv, $"right:{MathF.Max(margin, Bounds.Width - selection.Right)}px");
        _stackedUp = !below && above;
        _barsBox = new Rect(start ? Math.Clamp(selection.X, margin, MathF.Max(margin, Bounds.Width - BarWidth)) : selection.Right - BarWidth, _stackedUp ? selection.Y - margin - tall : top, BarWidth, tall);
        string y = _stackedUp ? string.Create(inv, $"bottom:{Bounds.Height - selection.Y + margin}px;flex-direction:column-reverse") : string.Create(inv, $"top:{top}px");
        return new Div { Class = "bars" + (start ? " start" : ""), Ref = _bars, Style = $"{x};{y}", Children = bars, OnPointerDown = e => e.StopPropagation() };
    }

    void SetHint(string? hint) { if (_hint != hint) { _hint = hint; Invalidate(); } }
    string Tip(string text, CanvasAction action, string extra = "") => $"{L.T(text)} ({char.ToUpperInvariant(CanvasKeys.Key(Config.CanvasKeyOverrides, action))}{extra})";

    /// <summary>Settings of the region itself, beside it.</summary>
    Node BuildPills(Rect selection)
    {
        const float width = 32, height = 112, margin = 8;
        float x = selection.Right + margin + width <= Bounds.Width ? selection.Right + margin : selection.X - margin - width >= 0 ? selection.X - margin - width : selection.Right - margin - width;
        // Beside a low region the lower end is aligned, because the bars may continue below.
        float y = Math.Clamp(selection.Height < height && selection.Bottom - height >= 0 ? selection.Bottom - height : selection.Y, 4, MathF.Max(4, Bounds.Height - height - 4));
        _pillsBox = new Rect(x, y, width, height);
        // Alt turns a setting off again, the wheel changes it without its panel.
        Node Pill(string icon, string tip, Action click, Action off, bool on, Action<int, bool>? wheel = null)
        {
            var button = Ui.IconButton(icon, tip, e => { if (e.Modifiers.Has(KeyModifiers.Alt)) off(); else click(); Refresh(); }, on, hover: SetHint);
            if (wheel is not null) button.OnWheel = e => { e.StopPropagation(); wheel(e.DeltaY < 0 ? 1 : -1, e.Modifiers.Has(KeyModifiers.Alt)); };
            return button;
        }
        return new Div
        {
            Class = "pills", Style = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"left:{x}px;top:{y}px"), OnPointerDown = e => e.StopPropagation(),
            Children =
            [
                Pill("radius", Tip("Rounded corners", CanvasAction.CornerRadius, ", " + L.T("Alt+click: off, wheel: size")), () => TogglePanel(Panel.Radius), () => SetCorners(0), _panel == Panel.Radius || _radiusRatio > 0, (d, _) => StepCorners(d * 5)),
                Pill("backdrop", $"{L.T("Gradient background")} ({L.T("Alt+click: off")})", () => TogglePanel(Panel.Backdrop), () => _backdrop = BackdropStyle.None, _panel == Panel.Backdrop || _backdrop != BackdropStyle.None),
                Pill("sign", Tip("Watermark", CanvasAction.Watermark, ", " + L.T("Alt+click: off, wheel: size, Alt+wheel: opacity")), () => TogglePanel(Panel.Watermark), () => _watermark = WatermarkStyle.None, _panel == Panel.Watermark || _watermark != WatermarkStyle.None,
                    (d, alt) => { if (alt) FadeWatermark(d * 0.05f); else ScaleWatermark(d * 4); }),
                Pill("window", Tip("Fit to the window below", CanvasAction.SnapWindow, ", " + L.T("Alt+click: copy the window alone")), () => { if (_panel != Panel.Window) FitToWindow(); TogglePanel(Panel.Window); }, () => TakeWindow(CaptureAction.Copy), _panel == Panel.Window),
            ],
        };
    }

    void GripDown(PointerEvent e)
    {
        e.StopPropagation();
        if (_bars.Current?.GetBoundingClientRect() is not { } r) return;
        // The bar itself is the first row, or the last one when the rows are stacked upwards.
        float top = _stackedUp ? r.Bottom - 36 : r.Y;
        (_barsGrip, _barsAt, _barsShift, _barsWidth) = (new Point(e.Position.X - r.X, e.Position.Y - top), new Point(r.X, top), default, r.Width);
        _root.Current?.SetPointerCapture(e.PointerId);
        Refresh();
    }

    /// <summary>The bars follow the pointer as they are; they are laid out again when they are released.</summary>
    bool DragBars(Point p)
    {
        if (_barsGrip is not { } grip || _barsAt is not { } start || _bars.Current is not { } bars) return false;
        _barsShift = new Point(Math.Clamp(p.X - grip.X, 6, MathF.Max(6, Bounds.Width - _barsWidth - 6)) - start.X, Math.Clamp(p.Y - grip.Y, 6, MathF.Max(6, Bounds.Height - 42)) - start.Y);
        bars.SetVisualOverride(new VisualProps { TranslateX = _barsShift.X, TranslateY = _barsShift.Y });
        return true;
    }

    bool ReleaseBars()
    {
        if (_barsGrip is null || _barsAt is not { } start) return false;
        (_barsGrip, _barsAt, _barsShift) = (null, new Point(start.X + _barsShift.X, start.Y + _barsShift.Y), default);
        _bars.Current?.ClearVisualOverride();
        Refresh();
        return true;
    }

    Node BuildToolbar()
    {
        var bar = new NodeList { new Div { Class = "grip", Children = [Icons.Get("grip", 14)], OnPointerDown = GripDown, OnPointerEnter = _ => SetHint(L.T("Drag to move the tools")), OnPointerLeave = _ => SetHint(null) } };
        foreach (var n in AnnotationToolbar.Tools(_ink, SetHint)) bar.Add(n);
        void Sep() => bar.Add(AnnotationToolbar.Separator());
        void Add(string icon, string tip, Action click, bool active = false, string css = "", string? label = null) => bar.Add(Ui.IconButton(icon, tip, _ => click(), active, hover: SetHint, css: css, label: label));
        Sep();
        Add("longshot", Tip("Scrolling screenshot", CanvasAction.LongShot), () => Finish(CaptureAction.LongShot));
        Add("video", Tip("Record GIF or MP4", CanvasAction.Record), () => Finish(CaptureAction.Record));
        bar.Add(Ui.IconButton("ocr", Tip("Recognize text", CanvasAction.Ocr, ", " + L.T("Alt+click: other view")), e => Finish(Command(CaptureAction.Ocr, e.Modifiers.Has(KeyModifiers.Alt))), hover: SetHint));
        Add("formula", $"{L.T("Formula to LaTeX")} (Shift+{char.ToUpperInvariant(CanvasKeys.Key(Config.CanvasKeyOverrides, CanvasAction.Ocr))})", () => Finish(CaptureAction.Latex));
        bar.Add(Ui.IconButton("translate", Tip("Translate", CanvasAction.Translate), e => Finish(Command(CaptureAction.Translate, e.Modifiers.Has(KeyModifiers.Alt))), hover: SetHint));
        Sep();
        Add("pin", Tip("Pin to desktop", CanvasAction.Pin), () => Finish(CaptureAction.Pin));
        // Every capture is on the shelf anyway unless that is turned off.
        if (!Config.AutoAddToShelf) Add("shelf", L.T("Add to shelf"), () => Finish(CaptureAction.Shelf));
        bar.Add(Ui.IconButton("save", Tip("Save", CanvasAction.QuickSave, ", Shift: " + L.T("save as")), e => Finish(e.Modifiers.Has(KeyModifiers.Shift) ? CaptureAction.SaveAs : CaptureAction.QuickSave), hover: SetHint));
        bar.Add(Ui.IconButton("chevron-down", L.T("Save in another folder"), _ => { _saveMenu = !_saveMenu; Refresh(); }, _saveMenu, hover: SetHint, css: "slim"));
        Add("close", Tip("Quit capture", CanvasAction.Cancel), _session.Cancel, css: "danger");
        Add("check", Tip("Copy to clipboard", CanvasAction.Copy, " / Enter"), () => Finish(CaptureAction.Copy), css: "primary", label: L.T("Copy"));
        return new Div { Class = "tb", Children = bar };
    }

    bool _redacting;

    /// <summary>Covers e-mail addresses, phone and card numbers, keys and similar text. One undo removes all covers.</summary>
    void HidePrivateData() => Ui.Run("redact", async () =>
    {
        if (_redacting || _selection is not { } selection) return;
        _redacting = true;
        Refresh();
        try
        {
            var region = AnnotationRenderer.ToPixels(selection, _display.Scale);
            using var picture = _shot.Crop(region);
            float scale = _display.Scale;
            // The region may have been moved while the text was read; the covers belong to the place on the screen.
            await AnnotationRedaction.CoverAsync(picture, new Point(region.X / scale, region.Y / scale), scale, _ink, () => !_closing.IsCancellationRequested);
        }
        finally { _redacting = false; Refresh(); }
    });

    /// <summary>The purposes of a capture as buttons, for people who do not know the shortcuts.</summary>
    Node BuildModes()
    {
        var bar = new NodeList();
        void Mode(string icon, string name, CaptureAction? mode) => bar.Add(Ui.IconButton(icon, name, _ => _session.SetMode(mode), _session.Immediate == mode, css: "mode", label: name));
        Mode("camera", L.T("Capture"), null);
        Mode("video", L.T("Record"), CaptureAction.Record);
        Mode("longshot", L.T("Scrolling"), CaptureAction.LongShot);
        Mode("ocr", L.T("Text"), CaptureAction.Ocr);
        Mode("translate", L.T("Translate"), CaptureAction.Translate);
        bar.Add(new Div { Class = "sep" });
        bar.Add(Ui.IconButton("fullscreen", L.T("Whole screen"), _ => WholeScreen(), css: "mode", label: L.T("Whole screen")));
        bar.Add(Ui.IconButton("more", L.T("More functions"), _ => { _moreMenu = !_moreMenu; Refresh(); }, _moreMenu, css: "mode"));
        bar.Add(Ui.IconButton("close", L.T("Quit capture") + " (Esc)", _ => _session.Cancel(), css: "mode danger"));
        string hint = _nextClick is { Hint: var next } ? next : _caliper ? L.T("Click an area to capture it, Esc ends measuring") : _session.Immediate switch
        {
            null => L.T("Drag over a region or click a window, then choose what to do with it"), CaptureAction.Record => L.T("Drag over the part you want to record"), CaptureAction.LongShot => L.T("Drag over the part that scrolls"),
            CaptureAction.Latex => L.T("Drag over the formula"), _ => L.T("Drag over the text"),
        };
        return new Div
        {
            Class = "modes", Children =
            [
                new Div { Class = "tb mode-bar", Children = bar, OnPointerDown = e => e.StopPropagation() },
                _moreMenu ? BuildMoreMenu() : new Div { Class = "panel mode-hint", Children = [new Text(hint)] },
            ],
        };
    }

    void WholeScreen()
    {
        if (_session.Immediate is { } action) { Use(action, all: true); return; }
        _session.Claim(this);
        SetSelection(Bounds);
        Refresh();
    }
}
