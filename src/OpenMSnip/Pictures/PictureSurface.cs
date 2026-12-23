using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Pictures;

/// <summary>What a window does with the mouse on its picture, before the picture itself is moved. Points are pixels of the picture.</summary>
public interface IPictureHost
{
    /// <summary>True takes the pointer until it is released.</summary>
    bool Press(PointerEvent e, Point pixel);
    /// <summary>The pointer moved, with or without a button.</summary>
    void Move(PointerEvent e, Point pixel);
    void Release(PointerEvent e);
    /// <summary>The cursor over a place, or an empty text for the one of the picture.</summary>
    string Cursor(Point pixel);
    /// <summary>Draws above the picture, in points of the surface.</summary>
    void Paint(DrawingContext dc);
    /// <summary>An element above the picture. It is built again when the picture moves.</summary>
    Node? Above { get; }
    void Menu();
}

/// <summary>
/// A picture that is zoomed with Ctrl and the wheel and moved with the wheel, the mouse or the scroll bars.
/// The window that shows it keeps one instance and puts it into its tree.
/// </summary>
public sealed class PictureSurface(IPictureHost host) : Component
{
    enum Grip { None, Host, Picture, Vertical, Horizontal }

    const float BarWidth = 14;
    readonly Ref<Element> _root = new(), _surface = new();
    readonly ClickCounter _clicks = new();
    PicturePainter? _painter;
    Grip _grip;
    Point _last;
    float _grab;
    string _cursor = "default";
    string? _flash;
    int _flashes;

    public ZoomStage Stage { get; } = new();
    public Bitmap? Picture => _painter?.Image;
    /// <summary>Gray and white squares behind transparent places.</summary>
    public bool Checkers { get; set { field = value; Repaint(); } } = true;

    /// <summary>The zoom or the place of the picture has changed.</summary>
    public event Action? Moved;

    /// <summary>Shows a picture from its beginning, or in the same place when it only got other pixels.</summary>
    public void Show(Bitmap? picture, bool keepPlace = false)
    {
        var old = _painter;
        _painter = picture is null ? null : new PicturePainter(picture);
        if (picture is not null && (!keepPlace || old is null || Stage.Picture != picture.Size)) Stage.Open(picture.Size);
        _flash = null;
        PlaceChanged();
    }

    /// <summary>What lies above the picture has changed.</summary>
    public void Refresh() { Invalidate(); Repaint(); }
    public void Repaint() => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();

    void PlaceChanged()
    {
        Repaint();
        if (host.Above is not null) Invalidate();
        Moved?.Invoke();
    }

    // ---- commands of the host ----

    public void ZoomBy(float factor, Point? anchor = null) { Stage.ZoomBy(factor, anchor); Flash(); PlaceChanged(); }
    public void ZoomTo(float zoom) { Stage.ZoomTo(zoom); Flash(); PlaceChanged(); }
    public void FitToWindow() { Stage.UseFit(Stage.DefaultFit); Flash(); PlaceChanged(); }
    public void ToggleFit(Point? anchor = null) { Stage.Toggle(anchor); Flash(); PlaceChanged(); }

    public bool ScrollBy(float dx, float dy)
    {
        if (!Stage.ScrollBy(dx, dy)) return false;
        PlaceChanged();
        return true;
    }

    /// <summary>The keys that every window with a picture shares: plus, minus, 0, 1, Page up and down, Home and End.</summary>
    public bool KeyDown(KeyEvent e)
    {
        if (e.Modifiers.Has(KeyModifiers.Alt)) return false;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Equal or PhysicalKey.NumpadAdd: ZoomBy(ZoomStage.Step); return true;
            case PhysicalKey.Minus or PhysicalKey.NumpadSubtract: ZoomBy(1 / ZoomStage.Step); return true;
            case PhysicalKey.Digit0 or PhysicalKey.Numpad0: ToggleFit(); return true;
            case PhysicalKey.Digit1 or PhysicalKey.Numpad1: ZoomTo(1); return true;
            case PhysicalKey.PageUp: ScrollBy(0, -420); return true;
            case PhysicalKey.PageDown: ScrollBy(0, 420); return true;
            case PhysicalKey.Home: ScrollBy(-Stage.Reach.Width, -Stage.Reach.Height); return true;
            case PhysicalKey.End: ScrollBy(0, Stage.Reach.Height); return true;
            default: return false;
        }
    }

    /// <summary>The zoom stands in the picture for a moment.</summary>
    void Flash()
    {
        int flash = ++_flashes;
        _flash = $"{Stage.Zoom * 100:0} %";
        Ui.After(900, () => { if (flash != _flashes) return; _flash = null; Repaint(); });
    }

    protected override void OnUnmount() { _flashes++; PicturePainter.Release(Picture); }

    protected override string GlobalStyleSheet => """
        .ps { position: relative; width: 100%; height: 100%; overflow: hidden; }
        .ps-paint { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        """;

    protected override Node Build()
    {
        var children = new NodeList { new DrawingSurface(Paint) { Ref = _surface, Class = "ps-paint", OnContentBoxChanged = (box, scale) => { Stage.Resize(box.Size, scale); PlaceChanged(); } } };
        if (host.Above is { } above) children.Add(above);
        return new Div
        {
            Ref = _root, AriaLabel = L.T("Picture"), Class = "ps", Style = "cursor:" + _cursor, Children = children,
            OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up, OnPointerCancel = _ => _grip = Grip.None, OnWheel = Wheel,
        };
    }

    // ---- mouse ----

    Point Local(Point window) { var at = _surface.Current!.GetBoundingRect(); return new Point(window.X - at.X, window.Y - at.Y); }

    void Down(PointerEvent e)
    {
        if (_painter is null) return;
        var p = Local(e.Position);
        if (e.Button == PointerButtons.Right) { host.Menu(); return; }
        if (e.Button is not (PointerButtons.Left or PointerButtons.Middle)) return;
        _root.Current?.SetPointerCapture(e.PointerId);
        _last = p;
        _grip = e.Button == PointerButtons.Middle ? Grip.Picture : GripAt(p) is var bar and not Grip.None ? bar : host.Press(e, Stage.ToPicture(p)) ? Grip.Host : Grip.Picture;
        if (_grip is Grip.Vertical or Grip.Horizontal)
        {
            var (thumb, at) = (Thumb(_grip), Along(p));
            // A press beside the thumb brings its middle there.
            _grab = at >= Along(thumb.TopLeft) && at <= Along(new Point(thumb.Right, thumb.Bottom)) ? at - Along(thumb.TopLeft) : Length(thumb) / 2;
            DragBar(p);
        }
        else if (_grip == Grip.Picture && e.Button == PointerButtons.Left && _clicks.Press(e) == 2) { _grip = Grip.None; ToggleFit(p); }
        SetCursor(p);
    }

    void Move(PointerEvent e)
    {
        if (_painter is null) return;
        var p = Local(e.Position);
        switch (_grip)
        {
            case Grip.Host: host.Move(e, Stage.ToPicture(p)); break;
            case Grip.Picture: ScrollBy(_last.X - p.X, _last.Y - p.Y); break;
            case Grip.Vertical or Grip.Horizontal: DragBar(p); break;
            case Grip.None: host.Move(e, Stage.ToPicture(p)); SetCursor(p); break;
        }
        _last = p;
    }

    void Up(PointerEvent e)
    {
        _root.Current?.ReleasePointerCapture(e.PointerId);
        var grip = _grip;
        _grip = Grip.None;
        if (grip == Grip.Host) host.Release(e);
        if (_painter is not null) SetCursor(Local(e.Position));
        Repaint();
    }

    void Wheel(WheelEvent e)
    {
        e.PreventDefault();
        e.StopPropagation();
        if (_painter is null) return;
        if (e.Modifiers.Has(KeyModifiers.Control)) { ZoomBy(MathF.Pow(1.0014f, -e.DeltaY), Local(e.Position)); return; }
        // A wide strip moves sideways, because there is nothing above and below.
        if (Stage.Reach is { Height: < 1, Width: >= 1 } && e.DeltaX == 0) ScrollBy(e.DeltaY, 0); else ScrollBy(e.DeltaX, e.DeltaY);
    }

    void SetCursor(Point p)
    {
        string cursor = _grip == Grip.Picture ? Stage.CanScroll ? "grabbing" : "default" : GripAt(p) != Grip.None ? "default" : host.Cursor(Stage.ToPicture(p)) is { Length: > 0 } own ? own : Stage.CanScroll ? "grab" : "default";
        if (cursor != _cursor) { _cursor = cursor; Invalidate(); }
    }

    // ---- scroll bars ----

    float Along(Point p) => _grip == Grip.Horizontal ? p.X : p.Y;
    float Length(Rect r) => _grip == Grip.Horizontal ? r.Width : r.Height;

    Grip GripAt(Point p) => Stage.Reach.Height >= 1 && p.X >= Stage.View.Width - BarWidth ? Grip.Vertical : Stage.Reach.Width >= 1 && p.Y >= Stage.View.Height - BarWidth ? Grip.Horizontal : Grip.None;

    /// <summary>The bars end before the corner where both would meet.</summary>
    static (float Thumb, float Way) Track(float view, float reach) { float track = view - BarWidth, thumb = Math.Clamp(track * view / (view + reach), 36, track); return (thumb, track - thumb); }

    Rect Thumb(Grip bar)
    {
        var (view, reach, scroll) = (Stage.View, Stage.Reach, Stage.Scroll);
        if (bar == Grip.Vertical) { var (thumb, way) = Track(view.Height, reach.Height); return new Rect(view.Width - BarWidth + 4, 2 + way * scroll.Y / MathF.Max(1, reach.Height), BarWidth - 8, thumb); }
        else { var (thumb, way) = Track(view.Width, reach.Width); return new Rect(2 + way * scroll.X / MathF.Max(1, reach.Width), view.Height - BarWidth + 4, thumb, BarWidth - 8); }
    }

    void DragBar(Point p)
    {
        bool vertical = _grip == Grip.Vertical;
        var (reach, view) = vertical ? (Stage.Reach.Height, Stage.View.Height) : (Stage.Reach.Width, Stage.View.Width);
        float to = (Along(p) - _grab - 2) / MathF.Max(1, Track(view, reach).Way) * reach;
        ScrollBy(vertical ? 0 : to - Stage.Scroll.X, vertical ? to - Stage.Scroll.Y : 0);
    }

    // ---- paint ----

    void Paint(DrawingSurfacePaintContext c)
    {
        Stage.Resize(c.ContentBox.Size, c.Scale);
        if (_painter is null) return;
        var dc = c.DrawingContext;
        var place = Stage.Place;
        dc.DrawBoxShadow(new RoundRect(place, 0), new BoxShadow(0, 1, 7, 0, Color.Black.WithAlpha(0.28f)));
        if (Checkers) PicturePainter.PaintCheckers(dc, place.Intersect(c.ContentBox), c.Scale);
        _painter.Paint(dc, place, c.ContentBox, c.Scale);
        host.Paint(dc);
        if (Stage.Reach.Height >= 1) PaintBar(dc, Grip.Vertical);
        if (Stage.Reach.Width >= 1) PaintBar(dc, Grip.Horizontal);
        if (_flash is null) return;
        var text = TextRendering.Layout(_flash, 13, Color.White, bold: true);
        var box = new Rect((c.ContentBox.Width - text.Width) / 2 - 12, 14, text.Width + 24, text.Height + 10);
        dc.FillRoundRect(new RoundRect(box, 8), Color.Black.WithAlpha(0.72f));
        text.Paint(dc, new Point(box.X + 12, box.Y + 5));
    }

    void PaintBar(DrawingContext dc, Grip bar)
    {
        var thumb = Thumb(bar);
        dc.FillRoundRect(new RoundRect(thumb, 3), Color.Black.WithAlpha(_grip == bar ? 0.62f : 0.42f));
        dc.StrokeRoundRect(new RoundRect(thumb.Inflate(0.5f), 3.5f), Color.White.WithAlpha(0.5f), new Stroke(1));
    }
}

/// <summary>Zoom buttons with the current zoom. A component of its own, because only it changes while the wheel turns.</summary>
public sealed class ZoomBar(PictureSurface surface) : Component
{
    int _shown;

    static int Percent(PictureSurface surface) => (int)MathF.Round(surface.Stage.Zoom * 100);
    protected override void OnMount() => surface.Moved += Update;
    protected override void OnUnmount() => surface.Moved -= Update;
    void Update() { if (Percent(surface) != _shown) Invalidate(); }

    protected override string GlobalStyleSheet => """
        .zb { display: flex; flex-direction: row; align-items: center; flex-shrink: 0; }
        .zb-value { min-width: 50px; }
        """;

    protected override Node Build()
    {
        _shown = Percent(surface);
        return new Div
        {
            Class = "zb", Children =
            [
                Ui.IconButton("minus", L.T("Zoom out") + " (-)", _ => surface.ZoomBy(1 / ZoomStage.Step)),
                new Div
                {
                    Class = "ib zb-value", Role = Role.Button, AriaLabel = L.T("Real size or whole picture") + " (0)", Children = [new Text($"{_shown} %") { Class = "ib-label" }],
                    OnPointerDown = e => e.StopPropagation(), OnClick = _ => surface.ToggleFit(),
                },
                Ui.IconButton("plus", L.T("Zoom in") + " (+)", _ => surface.ZoomBy(ZoomStage.Step)),
            ],
        };
    }
}
