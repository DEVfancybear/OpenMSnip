using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

/// <summary>Content of a pin. Text pins keep their text so that it can be copied again.</summary>
/// <remarks>A translated picture also keeps the original, so that both can be compared.</remarks>
public sealed record PinContent(Bitmap Image, float Scale, string? Text = null, Bitmap? Original = null)
{
    public Size LogicalSize => new(Image.Width / Scale, Image.Height / Scale);
}

/// <summary>An always-on-top image. Drag moves it, the wheel zooms, Ctrl+wheel fades and a double click closes it.</summary>
public sealed class PinWindow
{
    public const float Margin = 14;
    readonly PinView _view;
    readonly PinManager _manager;
    PixelRect _imageBounds;
    bool _clickThrough;

    public PinContent Content { get; private set; }
    public Window Window { get; }
    public float Zoom { get; private set; } = 1;
    public double Opacity { get; private set; } = 1;
    public bool ClickThrough => _clickThrough;
    /// <summary>Position of the picture itself, without the shadow margin.</summary>
    public PixelRect ImageBounds => _imageBounds;

    public PinWindow(PinManager manager, PinContent content, PixelRect bounds)
    {
        (_manager, Content, _imageBounds) = (manager, content, bounds);
        var display = Displays.At(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        Zoom = bounds.Width / display.Scale / content.LogicalSize.Width;
        _view = new PinView(this);
        Window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Pin", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, Resizable = false, ShowActivated = false,
            CornerPreference = WindowCornerPreference.None, Position = new Point(bounds.X / display.Scale, bounds.Y / display.Scale),
            Size = new Size(bounds.Width / display.Scale + Margin * 2, bounds.Height / display.Scale + Margin * 2),
        }) { Content = _view };
        Window.Closed += _ => _manager.OnClosed(this);
        Window.Show();
        ApplyBounds();
    }

    float DisplayScale => Displays.At(_imageBounds.X + _imageBounds.Width / 2, _imageBounds.Y + _imageBounds.Height / 2).Scale;

    void ApplyBounds()
    {
        int m = (int)MathF.Round(Margin * DisplayScale);
        // While drawing, the window grows downwards to make room for the toolbar.
        var extra = _view.Editing ? _view.EditorSpace : default;
        int w = Math.Max(_imageBounds.Width + m * 2, (int)(extra.Width * DisplayScale)), h = _imageBounds.Height + m * 2 + (int)(extra.Height * DisplayScale);
        Window.SetPhysicalBounds(new PixelRect(_imageBounds.X - m, _imageBounds.Y - m, w, h));
        UpdateInput();
    }

    void UpdateInput()
    {
        Window.SetClickThrough(_clickThrough);
        if (_clickThrough) { Window.InputRegion = WindowInputRegion.Empty; return; }
        if (_view.Editing) { Window.InputRegion = null; return; }
        float s = DisplayScale;
        Window.InputRegion = new WindowInputRegion(new Rect(Margin, Margin, _imageBounds.Width / s, _imageBounds.Height / s));
    }

    public void EditingChanged() => ApplyBounds();

    public void MoveTo(int x, int y) { _imageBounds = new PixelRect(x, y, _imageBounds.Width, _imageBounds.Height); ApplyBounds(); }

    /// <summary>Zooms around a screen point, so the pixel under the cursor stays in place.</summary>
    public void SetZoom(float zoom, POINT? around = null)
    {
        var size = Content.LogicalSize;
        float s = DisplayScale, min = MathF.Max(0.05f, 24 / MathF.Max(size.Width, size.Height)), max = MathF.Min(10, 12000 / (MathF.Max(size.Width, size.Height) * s));
        zoom = Math.Clamp(zoom, min, max);
        if (MathF.Abs(zoom - 1) < 0.03f) zoom = 1;
        var c = around ?? new POINT { X = _imageBounds.X + _imageBounds.Width / 2, Y = _imageBounds.Y + _imageBounds.Height / 2 };
        double fx = (c.X - _imageBounds.X) / (double)_imageBounds.Width, fy = (c.Y - _imageBounds.Y) / (double)_imageBounds.Height;
        int w = Math.Max(1, (int)MathF.Round(size.Width * zoom * s)), h = Math.Max(1, (int)MathF.Round(size.Height * zoom * s));
        (Zoom, _imageBounds) = (zoom, new PixelRect((int)Math.Round(c.X - fx * w), (int)Math.Round(c.Y - fy * h), w, h));
        ApplyBounds();
        _view.Refresh();
    }

    public void SetOpacity(double value) { Opacity = Math.Clamp(value, 0.15, 1); _view.Refresh(); }

    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        UpdateInput();
        _view.Refresh();
        _manager.Notify();
        if (on) Toast.Show(L.T("Clicks pass through this pin. Use the tray menu to turn it off."), ToastKind.Info, seconds: 3);
    }

    public void Replace(PinContent content)
    {
        Content = content;
        SetZoom(Zoom);
        _view.ContentChanged();
    }

    public void Rotate() => Replace(Content with { Image = Content.Image.RotateClockwise(), Original = Content.Original?.RotateClockwise() });
    public void Flip() => Replace(Content with { Image = Content.Image.FlipHorizontal(), Original = Content.Original?.FlipHorizontal() });

    /// <summary>Exchanges the translated and the original picture.</summary>
    public void ToggleOriginal() { if (Content.Original is { } original) Replace(Content with { Image = original, Original = Content.Image }); }

    public void Close() { if (!Window.IsClosed) Window.Close(); }

    public void ShowMenu()
    {
        var image = Content.Image;
        var menu = new PopupMenu()
            .Add(L.T("Copy") + "\tCtrl+C", () => Copy())
            .Add(L.T("Save") + "\tCtrl+S", () => Ui.Run("pin", async () => await ImageActions.QuickSaveAsync(image)))
            .Add(L.T("Save as…") + "\tCtrl+Shift+S", () => Ui.Run("pin", async () => await ImageActions.SaveAsAsync(image)));
        if (Content.Text is { } text) menu.Add(L.T("Copy text"), () => ImageActions.CopyText(text));
        if (Content.Original is not null) menu.Add(L.T("Switch between original and translation") + "\tTab", ToggleOriginal);
        menu.Separator()
            .Add(L.T("Draw on this pin") + "\tSpace", _view.BeginEdit)
            .Add(L.T("Recognize text"), () => App.Controller.RecognizeText(image, false))
            .Add(L.T("Translate"), () => App.Controller.TranslateImage(image, null))
            .Add(L.T("Add to shelf"), () => App.Controller.AddToShelf(image))
            .Separator()
            .Submenu(L.T("Zoom"), Presets([25, 50, 75, 100, 150, 200, 300], v => $"{v}%", v => (int)MathF.Round(Zoom * 100) == v, v => SetZoom(v / 100f)))
            .Submenu(L.T("Opacity"), Presets([25, 50, 75, 90, 100], v => $"{v}%", v => (int)Math.Round(Opacity * 100) == v, v => SetOpacity(v / 100.0)))
            .Add(L.T("Rotate right") + "\tR", Rotate)
            .Add(L.T("Flip horizontally") + "\tF", Flip)
            .Add(L.T("Click through"), () => SetClickThrough(true))
            .Separator()
            .Add(L.T("Close other pins"), () => _manager.CloseAll(except: this), enabled: _manager.Count > 1)
            .Add(L.T("Close") + "\tEsc", Close);
        menu.Show(Window);
    }

    static PopupMenu Presets(int[] values, Func<int, string> name, Func<int, bool> on, Action<int> set)
    {
        var menu = new PopupMenu();
        foreach (int v in values) menu.Add(name(v), () => set(v), on(v));
        return menu;
    }

    public void Copy()
    {
        if (Content.Text is { } text && Content.Original is null) { ImageActions.CopyText(text); return; }
        Ui.Run("pin", async () => await ImageActions.CopyImageAsync(Content.Image, L.T("Copied")));
    }

    public PinManager Manager => _manager;
}

public sealed class PinView : Component
{
    readonly PinWindow _pin;
    readonly Ref<Element> _surface = new(), _root = new();
    AnnotationInteractor? _ink;
    AnnotationRenderer? _renderer;
    readonly ClickCounter _clicks = new();
    bool _moving, _hover;
    POINT _grab;
    PixelRect _start;
    string? _hint;

    public PinView(PinWindow pin) => _pin = pin;
    public bool Editing => _ink is not null;
    /// <summary>Minimum window width and extra height needed by the drawing toolbar.</summary>
    public Size EditorSpace => new(470, 96);

    public void Refresh() { Invalidate(); (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint(); }
    public void ContentChanged() { _renderer?.Dispose(); _renderer = null; Refresh(); }
    AnnotationRenderer Renderer => _renderer ??= new AnnotationRenderer(_pin.Content.Image, _pin.Content.Scale);

    Rect ImageRect
    {
        get
        {
            var s = _pin.Content.LogicalSize;
            return new Rect(PinWindow.Margin, PinWindow.Margin, s.Width * _pin.Zoom, s.Height * _pin.Zoom);
        }
    }

    Point ToImage(Point p) => new((p.X - PinWindow.Margin) / _pin.Zoom, (p.Y - PinWindow.Margin) / _pin.Zoom);

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .pin { position: relative; width: 100%; height: 100%; outline: none; overflow: hidden; }
        .pin-surface { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .pin-bars { position: absolute; left: 14px; display: flex; flex-direction: column; gap: 4px; align-items: flex-start; }
        .hint { padding: 4px 8px; font-size: 12px; white-space: nowrap; border-radius: 7px; }
        """;

    protected override Node Build()
    {
        var children = new NodeList { new DrawingSurface(Paint) { Class = "pin-surface", Ref = _surface } };
        if (_ink is { } ink)
        {
            if (ink.BuildEditor(new Point(PinWindow.Margin, PinWindow.Margin), _pin.Zoom) is { } editor) children.Add(editor);
            var tools = new NodeList();
            foreach (var n in AnnotationToolbar.Tools(ink, h => { if (_hint != h) { _hint = h; Invalidate(); } })) tools.Add(n);
            tools.Add(AnnotationToolbar.Separator());
            tools.Add(Ui.IconButton("close", L.T("Discard changes") + " (Esc)", _ => EndEdit(false), css: "danger"));
            tools.Add(Ui.IconButton("check", L.T("Done") + " (Enter)", _ => EndEdit(true), css: "primary", label: L.T("Done")));
            var bars = new NodeList { new Div { Class = "tb", Children = tools } };
            if (AnnotationToolbar.StyleRow(ink, _ => { }) is { } row) bars.Add(row);
            else if (_hint is not null) bars.Add(new Div { Class = "panel hint", Children = [new Text(_hint)] });
            children.Add(new Div { Class = "pin-bars", Style = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"top:{ImageRect.Bottom + 8}px"), Children = bars, OnPointerDown = e => e.StopPropagation() });
        }
        return new Div
        {
            Class = "root pin " + AnnotationToolbar.Tone, Ref = _root, TabIndex = 0, Children = children,
            OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up, OnWheel = Wheel, OnKeyDown = KeyDown,
            OnPointerEnter = _ => { _hover = true; Refresh(); }, OnPointerLeave = _ => { _hover = false; Refresh(); },
        };
    }

    void Paint(DrawingSurfacePaintContext context)
    {
        var dc = context.DrawingContext;
        var r = ImageRect;
        float alpha = (float)_pin.Opacity;
        dc.DrawBoxShadow(new RoundRect(r, 2), new BoxShadow(0, 2, 10, 0, Color.Black.WithAlpha(0.45f * alpha)));
        var pixels = _pin.Content.Image;
        bool exact = MathF.Abs(r.Width * context.Scale - pixels.Width) < 1 || _pin.Zoom >= 3;
        dc.DrawImage(pixels, r, exact ? ImageSampling.Nearest : ImageSampling.Linear, alpha);
        if (_ink is { } ink)
        {
            dc.Save();
            dc.Translate(r.X, r.Y);
            dc.Transform(System.Numerics.Matrix3x2.CreateScale(_pin.Zoom));
            ink.Paint(dc, Renderer, ink.Limit);
            dc.Restore();
        }
        // The border lies outside of the picture, whose pixels stay as they are.
        dc.StrokeRect(r.Inflate(_hover ? 0.75f : 0.5f), _hover || Editing ? Theme.Accent : Color.White.WithAlpha(0.35f * alpha), new Stroke(_hover ? 1.5f : 1));
    }

    void Down(PointerEvent e)
    {
        _root.Current?.Focus();
        if (e.Button == PointerButtons.Right && _ink is null) { _pin.ShowMenu(); return; }
        if (e.Button != PointerButtons.Left) return;
        _root.Current?.SetPointerCapture(e.PointerId);
        int clicks = _clicks.Press(e);
        if (_ink is { } ink && ink.PointerDown(ToImage(e.Position), e.Modifiers, clicks)) { Refresh(); return; }
        if (_ink is null && clicks >= 2) { _pin.Close(); return; }
        (_moving, _grab, _start) = (true, Win32.CursorPosition, _pin.ImageBounds);
    }

    void Move(PointerEvent e)
    {
        if (_moving)
        {
            var now = Win32.CursorPosition;
            _pin.MoveTo(_start.X + now.X - _grab.X, _start.Y + now.Y - _grab.Y);
            return;
        }
        _ink?.PointerMove(ToImage(e.Position), e.Modifiers);
    }

    void Up(PointerEvent e)
    {
        _root.Current?.ReleasePointerCapture(e.PointerId);
        _moving = false;
        _ink?.PointerUp();
    }

    void Wheel(WheelEvent e)
    {
        int direction = e.DeltaY < 0 ? 1 : -1;
        if (_ink is { } ink) { ink.AdjustSize(direction); return; }
        if (e.Modifiers.Has(KeyModifiers.Control)) _pin.SetOpacity(_pin.Opacity + direction * 0.08);
        else _pin.SetZoom(_pin.Zoom * (direction > 0 ? 1.1f : 1 / 1.1f), Win32.CursorPosition);
    }

    void KeyDown(KeyEvent e)
    {
        if (_ink is { } ink)
        {
            if (ink.Editing is not null || ink.KeyDown(e)) return;
            if (e.PhysicalKey == PhysicalKey.Escape) { if (!ink.StepBack()) EndEdit(false); }
            else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter) EndEdit(true);
            else if (e.PhysicalKey is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9) ink.ToggleTool((ToolKind)(e.PhysicalKey - PhysicalKey.Digit0));
            return;
        }
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control);
        int step = e.Modifiers.Has(KeyModifiers.Shift) ? 10 : 1;
        var at = _pin.ImageBounds;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape: _pin.Close(); break;
            case PhysicalKey.Space: BeginEdit(); break;
            case PhysicalKey.Tab: _pin.ToggleOriginal(); break;
            case PhysicalKey.KeyC when ctrl: _pin.Copy(); break;
            case PhysicalKey.KeyS when ctrl && !e.IsRepeat:
                bool choose = e.Modifiers.Has(KeyModifiers.Shift);
                Ui.Run("pin", async () => _ = choose ? await ImageActions.SaveAsAsync(_pin.Content.Image) : await ImageActions.QuickSaveAsync(_pin.Content.Image));
                break;
            case PhysicalKey.KeyR when !ctrl: _pin.Rotate(); break;
            case PhysicalKey.KeyF when !ctrl: _pin.Flip(); break;
            case PhysicalKey.Digit0 or PhysicalKey.Digit1 when !ctrl: _pin.SetZoom(1); break;
            case PhysicalKey.Equal: _pin.SetZoom(_pin.Zoom * 1.1f); break;
            case PhysicalKey.Minus: _pin.SetZoom(_pin.Zoom / 1.1f); break;
            case PhysicalKey.ArrowLeft: _pin.MoveTo(at.X - step, at.Y); break;
            case PhysicalKey.ArrowRight: _pin.MoveTo(at.X + step, at.Y); break;
            case PhysicalKey.ArrowUp: _pin.MoveTo(at.X, at.Y - step); break;
            case PhysicalKey.ArrowDown: _pin.MoveTo(at.X, at.Y + step); break;
        }
    }

    public void BeginEdit()
    {
        if (_ink is not null) return;
        _ink = new AnnotationInteractor(App.Config.DefaultStyle(), Invalidate, () => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint());
        var size = _pin.Content.LogicalSize;
        _ink.Limit = new Rect(0, 0, size.Width, size.Height);
        _ink.EditingEnded += () => Ui.Post(() => _root.Current?.Focus());
        _ink.ToggleTool(ToolKind.Rect);
        _pin.EditingChanged();
        _pin.Window.ForceForeground();
        _root.Current?.Focus();
        Refresh();
    }

    void EndEdit(bool keep)
    {
        if (_ink is not { } ink) return;
        ink.CommitText();
        _ink = null;
        if (keep && !ink.Doc.IsEmpty)
            _pin.Replace(_pin.Content with { Image = AnnotationRenderer.Export(_pin.Content.Image, _pin.Content.Scale, ink.Limit, ink.Items, new ExportOptions()), Text = null, Original = null });
        _pin.EditingChanged();
        Refresh();
    }
}
