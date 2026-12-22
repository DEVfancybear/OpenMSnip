using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>
/// The transparent sheet over the recorded region on which the user draws. It is recorded on purpose. The recorded program
/// gets the mouse and the keys back as soon as drawing is turned off; the marks stay.
/// </summary>
sealed class InkLayer : IDisposable
{
    readonly Window _window;
    readonly InkView _view;
    nint _previous;

    /// <summary>What the keys of this window mean for the recording.</summary>
    public sealed record Commands(Action Leave, Action Pause, Action Finish, Action Changed, Action Touched);

    public InkView View => _view;
    public bool IsActive { get; private set; }

    public InkLayer(Display display, PixelRect region, Commands commands)
    {
        var size = new Size(region.Width / display.Scale, region.Height / display.Scale);
        _view = new InkView(size, commands);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Drawing", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, Resizable = false,
            CornerPreference = WindowCornerPreference.None, Size = size, Position = new Point(region.X / display.Scale, region.Y / display.Scale),
        }) { Content = _view };
        _window.Show();
        _window.SetPhysicalBounds(region);
        _window.SetClickThrough();
    }

    public void SetActive(bool on)
    {
        if (IsActive == on) return;
        IsActive = on;
        _window.SetClickThrough(!on);
        if (on)
        {
            _previous = Win32.GetForegroundWindow();
            _window.ForceForeground();
            _view.Focus();
            return;
        }
        _view.CommitText();
        if (_window.Hwnd() != 0 && _previous != 0) Win32.SetForegroundWindow(_previous);
    }

    public void Dispose() => _window.Close();
}

/// <summary>Drawing with the mouse. Coordinates are logical points of the region.</summary>
sealed class InkView(Size size, InkLayer.Commands commands) : Component
{
    // The choices stay for the next recording.
    static ToolKind s_tool = ToolKind.Pen;
    static Color s_color = AnnotationStyle.Presets[0];
    static float s_width = 4;
    static bool s_fades;

    readonly RecordingInk _ink = new();
    readonly Ref<Element> _root = new(), _surface = new(), _editor = new();
    readonly List<Point> _points = [];
    Annotation? _draft;
    Point? _from;
    (Point At, string Text)? _typing;
    bool _animating, _closed;

    public ToolKind Tool { get => s_tool; set { CommitText(); s_tool = value; Changed(); } }
    public Color Color { get => s_color; set { s_color = value; Changed(); } }
    public float Width { get => s_width; set { s_width = Math.Clamp(value, RecordingInk.LeastWidth, RecordingInk.MostWidth); Changed(); } }
    /// <summary>New marks disappear by themselves.</summary>
    public bool Fades { get => s_fades; set { s_fades = value; Changed(); } }
    public bool CanUndo => _ink.CanUndo;
    public bool CanRedo => _ink.CanRedo;
    public IReadOnlyList<InkMark> Marks => _ink.Marks;
    static long Now => Environment.TickCount64;

    protected override void OnUnmount() => _closed = true;

    public void Focus() => _root.Current?.Focus();

    void Changed() { if (_typing is not null) Invalidate(); commands.Changed(); }
    void Repaint() => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();

    public void Undo() { _draft = null; _ink.Undo(Now); Repaint(); commands.Changed(); }
    public void Redo() { _ink.Redo(Now); Repaint(); commands.Changed(); Animate(); }
    public void Clear() { _typing = null; _ink.Clear(Now); Invalidate(); Repaint(); commands.Changed(); }

    void Add(Annotation shape)
    {
        if (_ink.Add(shape, s_fades, Now)) commands.Changed();
        Repaint();
        Animate();
    }

    async void Animate()
    {
        if (_animating) return;
        _animating = true;
        while (!_closed && _ink.IsFading)
        {
            int before = _ink.Marks.Count;
            _ink.Prune(Now);
            Repaint();
            if (_ink.Marks.Count != before) commands.Changed();
            await Task.Delay(30);
        }
        _animating = false;
    }

    AnnotationStyle Style => new() { Color = s_color, LineWidth = s_width, FontSize = InkRenderer.FontSize(s_width), TextCapsule = true };

    // ---- mouse ----

    void Down(PointerEvent e)
    {
        commands.Touched();
        if (e.Button == PointerButtons.Right)
        {
            if (_typing is not null) CancelText(); else Undo();
            return;
        }
        if (e.Button != PointerButtons.Left) return;
        if (_typing is not null) { CommitText(); return; }
        if (s_tool == ToolKind.Text)
        {
            _typing = (e.Position, "");
            Invalidate();
            Ui.FocusWhenReady(_editor);
            return;
        }
        _root.Current!.SetPointerCapture(e.PointerId);
        _from = e.Position;
        _points.Clear();
        _points.Add(e.Position);
        Follow(e.Position, e.Modifiers.Has(KeyModifiers.Shift));
    }

    void Follow(Point p, bool shift)
    {
        if (_from is not { } a) return;
        p = Geometry.Clamp(p, new Rect(0, 0, size.Width, size.Height));
        var shape = new Annotation { Tool = s_tool, Style = Style, Start = a, End = p };
        switch (s_tool)
        {
            case ToolKind.Pen or ToolKind.Highlighter:
                bool straight = shift && s_tool == ToolKind.Highlighter;
                if (straight) _points.RemoveRange(1, _points.Count - 1);
                if (straight || Geometry.Distance(_points[^1], p) >= 2) _points.Add(straight ? new Point(p.X, a.Y) : p);
                _draft = shape with { Points = [.. _points] };
                break;
            case ToolKind.Arrow: _draft = shape with { End = shift ? Geometry.AngleSnappedEnd(a, p) : p }; break;
            case ToolKind.Step: _draft = shape with { Number = _ink.NextStep, HasTail = Geometry.Distance(a, p) > 18 }; break;
            default: _draft = shape with { Box = Geometry.Normalized(a, shift ? Geometry.SquareEnd(a, p) : p) }; break;
        }
        Repaint();
    }

    void Up(PointerEvent e)
    {
        if (_from is null) return;
        _root.Current!.ReleasePointerCapture(e.PointerId);
        Follow(e.Position, e.Modifiers.Has(KeyModifiers.Shift));
        _from = null;
        if (_draft is { } shape) { _draft = null; Add(shape); }
    }

    // ---- text ----

    public void CommitText()
    {
        if (_typing is not { } t) return;
        _typing = null;
        var text = t.Text.Trim();
        if (text.Length > 0) Add(new Annotation { Tool = ToolKind.Text, Style = Style, Text = text, Box = new Rect(t.At, TextRendering.MeasureAnnotation(text, Style)) });
        Invalidate();
        Focus();
    }

    void CancelText() { _typing = null; Invalidate(); Focus(); }

    // ---- keys ----

    void KeyDown(KeyEvent e)
    {
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift);
        if (Handle()) { e.PreventDefault(); e.StopPropagation(); }

        bool Handle()
        {
            if (e.PhysicalKey is >= PhysicalKey.Digit1 and <= PhysicalKey.Digit8 && !ctrl) { Tool = RecordingInk.Tools[e.PhysicalKey - PhysicalKey.Digit1]; return true; }
            switch (e.PhysicalKey)
            {
                case PhysicalKey.KeyZ when ctrl: if (shift) Redo(); else Undo(); return true;
                case PhysicalKey.KeyY when ctrl: Redo(); return true;
                case PhysicalKey.KeyF when !ctrl: Fades = !Fades; return true;
                case PhysicalKey.KeyC when !ctrl: Clear(); return true;
                case PhysicalKey.Escape when !e.IsRepeat: commands.Leave(); return true;
                case PhysicalKey.Space when !e.IsRepeat: commands.Pause(); return true;
                case PhysicalKey.Enter or PhysicalKey.NumpadEnter when !e.IsRepeat: commands.Finish(); return true;
                default: return false;
            }
        }
    }

    protected override string GlobalStyleSheet => Theme.Css + ".ink { position: relative; outline: none; cursor: crosshair; }";

    protected override Node Build() => new Div
    {
        Class = "root ink", TabIndex = 0, Ref = _root, OnKeyDown = KeyDown,
        OnPointerDown = Down, OnPointerMove = e => Follow(e.Position, e.Modifiers.Has(KeyModifiers.Shift)), OnPointerUp = Up,
        OnWheel = e => { e.PreventDefault(); Width = MathF.Round((s_width + (e.DeltaY < 0 ? 0.5f : -0.5f)) * 2) / 2; },
        Children = [new DrawingSurface(c => Paint(c.DrawingContext, c.ContentBox)) { Ref = _surface, Style = "position:absolute;left:0;top:0;right:0;bottom:0" }, .. _typing is { } t ? [Editor(t.At, t.Text)] : Array.Empty<Node>()],
    };

    TextArea Editor(Point at, string text)
    {
        var box = TextRendering.MeasureAnnotation(text + "M", Style);
        bool light = Style.Color is { R: > .8f, G: > .8f };
        return new TextArea
        {
            Key = "text", Id = "ink-text", Ref = _editor, Value = text,
            Style = string.Create(CultureInfo.InvariantCulture, $"position:absolute;left:{at.X}px;top:{at.Y}px;width:{box.Width + 8}px;height:{box.Height}px;font-size:{Style.FontSize}px;font-weight:600;line-height:1.33;padding:{(box.Height - Style.FontSize * 1.33f) / 2}px 9px;border-width:0;border-radius:10px;min-width:0;min-height:0;resize:none;overflow:hidden;color:{(light ? "#1a1c24" : "#ffffff")};background-color:{AnnotationInteractor.Hex(s_color)};"),
            OnInput = e => { if (_typing is { } now) { _typing = now with { Text = e.Value }; Invalidate(); } },
            OnPointerDown = e => e.StopPropagation(),
            OnKeyDownCapture = e =>
            {
                if (e.IsComposing) return;
                if (e.PhysicalKey == PhysicalKey.Escape) { e.PreventDefault(); e.StopPropagation(); CancelText(); }
                else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter) { e.PreventDefault(); e.StopPropagation(); CommitText(); }
            },
            OnKeyDown = e => e.StopPropagation(),
        };
    }

    void Paint(DrawingContext dc, Rect box)
    {
        long now = Now;
        var marks = _draft is { } draft ? _ink.Marks.Add(new InkMark(draft, s_fades, now)) : _ink.Marks;
        if (marks.IsEmpty) return;
        dc.Save();
        dc.Translate(box.X, box.Y);
        InkRenderer.Draw(dc, new Rect(0, 0, size.Width, size.Height), marks, now);
        dc.Restore();
    }
}
