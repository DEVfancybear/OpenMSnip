using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Capture;

/// <summary>Overlay for one display: choose a region, draw on it and pick what to do with it.</summary>
public sealed partial class CaptureView : Component, IDisposable
{
    enum Drag { None, Pending, Create, Move, Resize }
    enum Panel { None, Radius, Backdrop, Watermark }

    readonly CaptureSession _session;
    readonly Display _display;
    readonly Bitmap _shot;
    readonly AnnotationRenderer _renderer;
    readonly AnnotationInteractor _ink;
    readonly Ref<Element> _surface = new(), _root = new();
    readonly CancellationTokenSource _closing = new();

    Rect? _selection;
    Drag _drag;
    ResizeHandle _handle;
    Point _anchor, _mouse;
    Rect _initial;
    bool _hasMouse, _space;
    Panel _panel;
    string? _hint;
    string _cursor = "crosshair";
    ColorCopyFormat _format = App.Config.ColorFormat;
    bool _tips = App.Config.ShowShortcutTips, _magnifier = App.Config.ShowMagnifier, _magnifierForced, _caliper, _eyedropper, _relative;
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
            (Config.LineWidth, Config.TextCapsule) = (style.LineWidth, style.TextCapsule);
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
        (_selection, _drag, _panel, _hasMouse) = (null, Drag.None, Panel.None, false);
        _ink.Reset();
        Refresh();
    }

    void SetSelection(Rect? r)
    {
        _selection = r is { } v ? Snap(Geometry.Clamp(v, Bounds)) : null;
        _ink.Limit = _selection ?? default;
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

    void Finish(CaptureAction action, bool alternate = false, string? folder = null)
    {
        _ink.CommitText();
        if (_selection is null && HoverRect is { } hover) SetSelection(hover);
        if (_selection is not { } selection) { SetSelection(Bounds); selection = _selection!.Value; }
        if (action == CaptureAction.Translate ? TranslateInPlace(alternate) : FinishTranslated(action, folder)) return;
        if (action == CaptureAction.LongShot && !LongShot.LongShotSession.IsLargeEnough(selection.Width, selection.Height))
        {
            Toast.Show(LongShot.LongShotSession.TooSmall, ToastKind.Info);
            if (_session.Immediate is not null) SetSelection(null);
            return;
        }
        _session.Complete(new CaptureResult(action, _display, _shot, selection, [.. _ink.Items], Options, alternate, folder));
    }

    // ---- layout ----

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + TranslationCss + """
        .cap { position: relative; width: 100%; height: 100%; overflow: hidden; outline: none; }
        .cap-surface { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .bars { position: absolute; display: flex; flex-direction: column; gap: 5px; align-items: flex-end; }
        .bars.start { align-items: flex-start; }
        .hint { padding: 5px 9px; font-size: 12px; white-space: nowrap; border-radius: 7px; }
        .slider-row { display: flex; flex-direction: row; align-items: center; gap: 8px; }
        .grad { width: 30px; height: 20px; border-radius: 6px; border: 2px solid var(--tb-line); cursor: pointer; }
        .grad.on { border-color: var(--tb-accent); }
        .chip { padding: 3px 8px; border-radius: 6px; font-size: 12px; cursor: pointer; color: var(--tb-ink); white-space: nowrap; }
        .chip:hover { background-color: var(--tb-hover); }
        .chip.on { background-color: var(--tb-on); color: var(--tb-accent); font-weight: 600; }
        .field { width: 130px; height: 24px; font-size: 12px; padding: 0 6px; border-radius: 6px; border: 1px solid var(--tb-edge); color: var(--tb-ink); background-color: var(--tb-hover); }
        .modes { position: absolute; left: 0; right: 0; top: 16px; display: flex; flex-direction: column; align-items: center; gap: 6px; }
        .tb.mode-bar { height: 46px; gap: 4px; padding: 0 6px; border-radius: 11px; }
        .tb .ib.mode { height: 34px; padding: 0 11px; gap: 7px; }
        .tb .ib.mode.on { background-color: #0c6ef3; color: #ffffff; }
        .mode-hint { padding: 4px 11px; font-size: 12px; }
        .tips { position: absolute; left: 18px; bottom: 18px; padding: 10px 14px; display: flex; flex-direction: column; gap: 5px; font-size: 12px; }
        .tip-key { min-width: 74px; color: #8fbcff; font-weight: 600; }
        """;

    protected override Node Build()
    {
        var children = new NodeList
        {
            new DrawingSurface(Paint) { Class = "cap-surface", Ref = _surface, Style = $"cursor:{_cursor}" },
        };
        if (_ink.BuildEditor(Point.Zero) is { } editor) children.Add(editor);
        if (_translation is not null && _selection is { } translated) foreach (var part in BuildTranslation(_translation, translated)) children.Add(part);
        else if (_selection is { } selection && _drag is Drag.None && !_ink.IsDragging && _session.Immediate is null) { children.Add(BuildPills(selection)); children.Add(BuildBars(selection)); }
        if (Config.ShowModeBar && _selection is null && _drag == Drag.None && _hasMouse) children.Add(BuildModes());
        if (_tips && _selection is null && _session.Immediate is null && _drag == Drag.None && _hasMouse) children.Add(BuildTips());
        return new Div
        {
            Class = "root cap " + AnnotationToolbar.Tone, Ref = _root, TabIndex = 0, Children = children,
            OnPointerDown = PointerDown, OnPointerMove = PointerMove, OnPointerUp = PointerUp, OnPointerLeave = _ => { if (_drag == Drag.None && _selection is null) { _hasMouse = false; Refresh(); } },
            OnWheel = Wheel, OnKeyDown = KeyDown, OnKeyUp = KeyUp,
        };
    }

    /// <summary>Widest row, used to decide which edge the bars are aligned to.</summary>
    float BarWidth => _panel == Panel.Watermark ? 790 : 740;
    readonly Ref<Element> _bars = new();
    /// <summary>Where the user dragged the bars to, and where the grip is held.</summary>
    Point? _barsAt, _barsGrip;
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
        if (_barsAt is { } at)
        {
            bool up = _stackedUp = at.Y > Bounds.Height - height;
            string place = up ? string.Create(inv, $"bottom:{Bounds.Height - at.Y - 36}px;flex-direction:column-reverse") : string.Create(inv, $"top:{at.Y}px");
            return new Div { Class = "bars start", Ref = _bars, Style = string.Create(inv, $"left:{at.X}px;{place}"), Children = bars, OnPointerDown = e => e.StopPropagation() };
        }
        bool below = selection.Bottom + margin + height <= Bounds.Height, above = selection.Y >= 36 + margin * 2;
        // Enough room under the region first, then above it, then inside its lower edge.
        float top = below ? selection.Bottom + margin : above ? selection.Y - margin - 36 : MathF.Max(margin, MathF.Min(selection.Bottom, Bounds.Height) - height - margin);
        bool start = selection.Right < BarWidth + margin;
        string x = start ? string.Create(inv, $"left:{Math.Clamp(selection.X, margin, MathF.Max(margin, Bounds.Width - BarWidth))}px") : string.Create(inv, $"right:{MathF.Max(margin, Bounds.Width - selection.Right)}px");
        _stackedUp = !below && above;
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
        Node Pill(string icon, string tip, Action click, bool on) => Ui.IconButton(icon, tip, _ => click(), on, hover: SetHint);
        return new Div
        {
            Class = "pills", Style = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"left:{x}px;top:{y}px"), OnPointerDown = e => e.StopPropagation(),
            Children =
            [
                Pill("radius", Tip("Rounded corners", CanvasAction.CornerRadius), () => TogglePanel(Panel.Radius), _panel == Panel.Radius || _radiusRatio > 0),
                Pill("backdrop", L.T("Gradient background"), () => TogglePanel(Panel.Backdrop), _panel == Panel.Backdrop || _backdrop != BackdropStyle.None),
                Pill("sign", Tip("Watermark", CanvasAction.Watermark), () => TogglePanel(Panel.Watermark), _panel == Panel.Watermark || _watermark != WatermarkStyle.None),
                Pill("window", Tip("Fit to the window below", CanvasAction.SnapWindow), () => Run(CanvasAction.SnapWindow, false, false), false),
            ],
        };
    }

    void GripDown(PointerEvent e)
    {
        e.StopPropagation();
        if (_bars.Current?.GetBoundingClientRect() is not { } r) return;
        // The bar itself is the first row, or the last one when the rows are stacked upwards.
        float top = _stackedUp ? r.Bottom - 36 : r.Y;
        (_barsGrip, _barsAt) = (new Point(e.Position.X - r.X, e.Position.Y - top), new Point(r.X, top));
        _root.Current?.SetPointerCapture(e.PointerId);
        Refresh();
    }

    bool DragBars(Point p)
    {
        if (_barsGrip is not { } grip) return false;
        float width = _bars.Current?.GetBoundingClientRect().Width ?? BarWidth;
        _barsAt = new Point(Math.Clamp(p.X - grip.X, 6, MathF.Max(6, Bounds.Width - width - 6)), Math.Clamp(p.Y - grip.Y, 6, MathF.Max(6, Bounds.Height - 42)));
        Refresh();
        return true;
    }

    Node BuildSaveMenu()
    {
        Node Item(string icon, string text, string? key, Action click) => new Div
        {
            Class = "menu-item", Role = Role.Button, AriaLabel = text, OnClick = _ => click(),
            Children = [Icons.Get(icon, 15), new Text(text) { Class = "menu-text" }, key is null ? new Div() : new Text(key) { Class = "menu-key" }],
        };
        var items = new NodeList { Item("folder", ImageActions.SaveFolder, "Ctrl+S", () => Finish(CaptureAction.QuickSave)) };
        foreach (var folder in Config.RecentFolders) items.Add(Item("history", folder, null, () => Finish(CaptureAction.QuickSave, folder: folder)));
        items.Add(new Div { Class = "menu-line" });
        items.Add(Item("save", L.T("Save as…"), "Ctrl+Shift+S", () => Finish(CaptureAction.SaveAs)));
        return new Div { Class = "menu", Children = items };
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
        bar.Add(Ui.IconButton("ocr", Tip("Recognize text", CanvasAction.Ocr, ", " + L.T("Alt+click: other view")), e => Finish(CaptureAction.Ocr, e.Modifiers.Has(AwAUI.Platform.KeyModifiers.Alt)), hover: SetHint));
        Add("formula", $"{L.T("Formula to LaTeX")} (Shift+{char.ToUpperInvariant(CanvasKeys.Key(Config.CanvasKeyOverrides, CanvasAction.Ocr))})", () => Finish(CaptureAction.Latex));
        bar.Add(Ui.IconButton("translate", Tip("Translate", CanvasAction.Translate), e => Finish(CaptureAction.Translate, e.Modifiers.Has(AwAUI.Platform.KeyModifiers.Alt)), hover: SetHint));
        Sep();
        Add("pin", Tip("Pin to desktop", CanvasAction.Pin), () => Finish(CaptureAction.Pin));
        // Every capture is on the shelf anyway unless that is turned off.
        if (!Config.AutoAddToShelf) Add("shelf", L.T("Add to shelf"), () => Finish(CaptureAction.Shelf));
        bar.Add(Ui.IconButton("save", Tip("Save", CanvasAction.QuickSave, ", Shift: " + L.T("save as")), e => Finish(e.Modifiers.Has(AwAUI.Platform.KeyModifiers.Shift) ? CaptureAction.SaveAs : CaptureAction.QuickSave), hover: SetHint));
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
            var output = await Ocr.OcrService.RecognizeAsync(_shot.Crop(region), codes: false);
            if (_closing.IsCancellationRequested) return;
            float scale = _display.Scale;
            var marks = SensitiveText.Boxes(output.Page).Select(b => new Annotation
            {
                Tool = ToolKind.Mosaic, Style = _ink.Style with { BlockSize = MathF.Max(14, _ink.Style.BlockSize) }, Box = new Rect((region.X + b.X) / scale, (region.Y + b.Y) / scale, b.Width / scale, b.Height / scale),
            }).ToList();
            _ink.Doc.AddRange(marks);
            Toast.Show(marks.Count == 0 ? L.T("No private data was found. Please check the picture yourself") : L.T("Covered {0} places. Please check the picture yourself", marks.Count), marks.Count == 0 ? ToastKind.Info : ToastKind.Success, seconds: 3);
        }
        finally { _redacting = false; Refresh(); }
    });

    void TogglePanel(Panel panel)
    {
        _saveMenu = false;
        _panel = _panel == panel ? Panel.None : panel;
        if (_panel == Panel.Backdrop && _backdrop == BackdropStyle.None) _backdrop = BackdropStyle.OceanAurora;
        if (_panel == Panel.Watermark && _watermark == WatermarkStyle.None) _watermark = WatermarkStyle.Corner;
        Refresh();
    }

    static Node Chip(string label, bool on, Action click) => new Div { Class = on ? "chip on" : "chip", Children = [new Text(label)], OnPointerDown = e => e.StopPropagation(), OnClick = _ => click() };

    static Node Range(string label, double min, double max, double value, Func<double, string> format, Action<double> changed) => new Div
    {
        Class = "slider-row", Children =
        [
            new Text(label) { Class = "size-label" },
            new Div { Style = "width:120px", Children = [new AwAUI.Controls.Slider { Minimum = min, Maximum = max, SmallChange = (max - min) / 50, Value = value, ValueChanged = changed }] },
            new Text(format(value)) { Class = "size-value", Style = "min-width:38px" },
        ],
    };

    Node BuildPanel()
    {
        var row = new NodeList();
        switch (_panel)
        {
            case Panel.Radius:
                row.Add(Range(L.T("Corner radius"), 0, 1, _radiusRatio, _ => $"{CornerRadius:0} pt", v => { _radiusRatio = Config.CornerRadiusRatio = (float)v; App.SaveConfig(); Refresh(); }));
                row.Add(Chip(L.T("Reset"), false, () => { _radiusRatio = Config.CornerRadiusRatio = 0; App.SaveConfig(); Refresh(); }));
                break;
            case Panel.Backdrop:
                row.Add(Chip(L.T("None"), _backdrop == BackdropStyle.None, () => { _backdrop = BackdropStyle.None; Refresh(); }));
                foreach (var style in Enum.GetValues<BackdropStyle>().Skip(1))
                    row.Add(new Div
                    {
                        Class = "grad" + (_backdrop == style ? " on" : ""), Style = $"background-image:linear-gradient(135deg,{string.Join(",", style.Stops().Select(AnnotationInteractor.Hex))})",
                        OnClick = _ => { _backdrop = style; Refresh(); },
                    });
                row.Add(new Div { Class = "sep" });
                foreach (var (aspect, name) in new[] { (BackdropAspect.Auto, L.T("Auto")), (BackdropAspect.Ratio16x9, "16:9"), (BackdropAspect.Ratio4x3, "4:3"), (BackdropAspect.Ratio1x1, "1:1") })
                    row.Add(Chip(name, Config.BackdropAspect == aspect, () => { Config.BackdropAspect = aspect; App.SaveConfig(); Refresh(); }));
                break;
            case Panel.Watermark:
                foreach (var (style, name) in new[] { (WatermarkStyle.None, L.T("None")), (WatermarkStyle.Corner, L.T("Corner")), (WatermarkStyle.Tiled, L.T("Tiled")) })
                    row.Add(Chip(name, _watermark == style, () => { _watermark = style; Refresh(); }));
                row.Add(new Input
                {
                    Value = Config.Watermark.Text, Placeholder = L.T("Watermark text"), Class = "field",
                    OnInput = e => SetWatermark(w => w with { Text = e.Value }), OnKeyDown = e => e.StopPropagation(),
                });
                row.Add(Chip(L.T("Date"), Config.Watermark.IncludeDate, () => SetWatermark(w => w with { IncludeDate = !w.IncludeDate })));
                row.Add(Range(L.T("Opacity"), 0.15, 1, Config.Watermark.Opacity, v => $"{v * 100:0}%", v => SetWatermark(w => w with { Opacity = (float)v })));
                row.Add(Range(L.T("Size"), 0.32, 5.8, Config.Watermark.SizeScale, v => $"{v:0.0}×", v => SetWatermark(w => w with { SizeScale = (float)v })));
                break;
        }
        return new Div { Class = "tb row2", Children = row };
    }

    void SetWatermark(Func<WatermarkConfig, WatermarkConfig> change) { Config.Watermark = change(Config.Watermark); App.SaveConfig(); Refresh(); }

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
        bar.Add(Ui.IconButton("close", L.T("Quit capture") + " (Esc)", _ => _session.Cancel(), css: "mode danger"));
        string hint = _session.Immediate switch
        {
            null => L.T("Drag over a region or click a window, then choose what to do with it"), CaptureAction.Record => L.T("Drag over the part you want to record"), CaptureAction.LongShot => L.T("Drag over the part that scrolls"),
            CaptureAction.Latex => L.T("Drag over the formula"), _ => L.T("Drag over the text"),
        };
        return new Div
        {
            Class = "modes", Children =
            [
                new Div { Class = "tb mode-bar", Children = bar, OnPointerDown = e => e.StopPropagation() },
                new Div { Class = "panel mode-hint", Children = [new Text(hint)] },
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

    Node BuildTips()
    {
        char K(CanvasAction a) => char.ToUpperInvariant(CanvasKeys.Key(Config.CanvasKeyOverrides, a));
        (string, string)[] rows =
        [
            (L.T("Drag / click"), L.T("Select a region or the highlighted window")), (L.T("Wheel"), L.T("Larger or smaller element")),
            ($"{K(CanvasAction.Copy)}", L.T("Copy the color under the cursor")), ("Shift", L.T("Switch color format")),
            ($"{K(CanvasAction.Caliper)}", L.T("Pixel ruler")), ($"{K(CanvasAction.Eraser)}", L.T("Use the last region")),
            ($"{K(CanvasAction.ToggleMagnifier)}", L.T("Magnifier")), ("Enter", L.T("Copy the whole screen or element")), ("Esc", L.T("Quit capture")), ($"{K(CanvasAction.ToggleTips)}", L.T("Hide these tips")),
        ];
        return new Div { Class = "panel tips", Children = [.. rows.Select(r => new Div { Class = "row", Children = [new Text(r.Item1) { Class = "tip-key" }, new Text(r.Item2)] })], OnPointerDown = e => e.StopPropagation() };
    }
}
