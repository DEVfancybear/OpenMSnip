using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Controls;

/// <summary>
/// A frame over a picture that marks the part to keep. It fills the nearest positioned parent and asks the host where the
/// picture is inside of that, so it works with zoomed and scrolled pictures. The region is in pixels of the picture.
/// The host keeps one instance while cropping, places <see cref="Bar"/> where it likes and frees both together.
/// </summary>
public sealed class CropFrame : Component
{
    enum Drag { None, Draw, Move, Handle }

    readonly PixelSize _picture;
    readonly Func<Rect> _place;
    readonly Action<PixelRect> _confirmed;
    readonly Action _cancelled;
    readonly Ref<Element> _root = new(), _surface = new();
    readonly ClickCounter _clicks = new();
    Rect _frame, _original;
    Drag _drag;
    ResizeHandle _handle;
    Point _grab;
    bool _confirm;
    string _cursor = "crosshair";
    BackdropAspect _ratio;

    /// <param name="picture">Size of the picture in pixels.</param>
    /// <param name="place">Where the picture is shown, relative to this component.</param>
    /// <param name="confirmed">Receives the chosen region. The host removes the frame.</param>
    /// <param name="cancelled">Called for Esc and the close button. The host removes the frame.</param>
    /// <param name="start">The first region; without it a tenth is left out on every side.</param>
    public CropFrame(PixelSize picture, Func<Rect> place, Action<PixelRect> confirmed, Action cancelled, PixelRect? start = null)
    {
        (_picture, _place, _confirmed, _cancelled) = (picture, place, confirmed, cancelled);
        _frame = start is { } s ? new Rect(s.X, s.Y, s.Width, s.Height).Intersect(Limit) : CropGeometry.Start(Limit);
        Bar = new CropBar(this);
    }

    /// <summary>The buttons that belong to the frame: shapes, whole picture, cancel and crop.</summary>
    public Component Bar { get; }

    /// <summary>The region or the shape has changed.</summary>
    public event Action? Changed;

    public PixelRect Region
    {
        get => CropGeometry.ToPixels(_frame, _picture);
        set => Set(new Rect(value.X, value.Y, value.Width, value.Height).Intersect(Limit));
    }

    /// <summary>The shape that is kept while resizing. "Auto" is any shape.</summary>
    public BackdropAspect Ratio
    {
        get => _ratio;
        set { _ratio = value; Set(value.Ratio() is { } r ? CropGeometry.WithRatio(_frame, r, Limit) : _frame); }
    }

    /// <summary>Call this after the place of the picture has changed.</summary>
    public void Refresh() => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();

    /// <summary>The largest frame of the current shape.</summary>
    public void SelectAll() => Set(_ratio.Ratio() is { } r ? CropGeometry.WithRatio(Limit, r, Limit) : Limit);

    public void Confirm() => _confirmed(Region);
    public void Cancel() => _cancelled();

    Rect Limit => new(0, 0, _picture.Width, _picture.Height);
    float Scale => MathF.Max(1e-4f, _place().Width / _picture.Width);
    /// <summary>A frame of eight points can still be taken with the mouse; small pictures allow less.</summary>
    float Smallest => Math.Clamp(8 / Scale, 1, MathF.Max(1, MathF.Min(_picture.Width, _picture.Height)));

    void Set(Rect frame) { _frame = frame; Refresh(); Changed?.Invoke(); }

    /// <summary>What is drawn is the region in whole pixels, so the edge of the frame is the edge of the result.</summary>
    Rect Shown
    {
        get
        {
            var (r, place, s) = (Region, _place(), Scale);
            return new Rect(place.X + r.X * s, place.Y + r.Y * s, r.Width * s, r.Height * s);
        }
    }

    protected override void OnMount() => Ui.FocusWhenReady(_root);

    protected override string GlobalStyleSheet => """
        .cf, .cf-paint { position: absolute; left: 0; top: 0; width: 100%; height: 100%; outline: none; }
        """;

    protected override Node Build() => new Div
    {
        Ref = _root, TabIndex = 0, AriaLabel = L.T("Crop frame"), Class = "cf", Style = "cursor:" + _cursor,
        Children = [new DrawingSurface(Paint) { Ref = _surface, Class = "cf-paint" }],
        OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up, OnPointerCancel = _ => _drag = Drag.None,
        OnKeyDown = e => { if (KeyDown(e)) { e.PreventDefault(); e.StopPropagation(); } },
    };

    // ---- mouse ----

    Point Local(Point window) { var at = _surface.Current!.GetBoundingRect(); return new Point(window.X - at.X, window.Y - at.Y); }
    Point ToPicture(Point local) { var place = _place(); float s = Scale; return new Point((local.X - place.X) / s, (local.Y - place.Y) / s); }

    ResizeHandle? HandleAt(Point local)
    {
        var r = Shown;
        // The middle of a small frame still moves it.
        return Geometry.HitHandleOrEdge(local, r, Math.Clamp(MathF.Min(r.Width, r.Height) * 0.3f, 5, 11));
    }

    void Down(PointerEvent e)
    {
        e.StopPropagation();
        if (e.Button != PointerButtons.Left) return;
        _root.Current?.Focus();
        _root.Current?.SetPointerCapture(e.PointerId);
        var local = Local(e.Position);
        (_grab, _original) = (ToPicture(local), _frame);
        _confirm = _clicks.Press(e) >= 2 && Shown.Contains(local);
        (_drag, _handle) = HandleAt(local) is { } h ? (Drag.Handle, h) : (Shown.Contains(local) ? Drag.Move : Drag.Draw, default);
    }

    void Move(PointerEvent e)
    {
        e.StopPropagation();
        var local = Local(e.Position);
        if (_drag == Drag.None) { SetCursor(local); return; }
        var p = ToPicture(local);
        if (Geometry.Distance(p, _grab) * Scale >= 3) _confirm = false;
        // A chosen shape stays; otherwise Shift makes a square.
        float? ratio = _ratio.Ratio() ?? (e.Modifiers.Has(KeyModifiers.Shift) ? 1 : null);
        switch (_drag)
        {
            case Drag.Move: Set(Geometry.Clamp(_original.Offset(p.X - _grab.X, p.Y - _grab.Y), Limit)); break;
            case Drag.Draw when Geometry.Distance(p, _grab) * Scale >= 4: Set(CropGeometry.FromCorner(Geometry.Clamp(_grab, Limit), p, Limit, ratio, 1)); break;
            case Drag.Handle:
                // The place where the handle was taken keeps its distance to the edge.
                var at = Geometry.HandlePoint(_handle, _original);
                Set(CropGeometry.Resize(_original, _handle, new Point(at.X + p.X - _grab.X, at.Y + p.Y - _grab.Y), Limit, ratio, Smallest));
                break;
        }
    }

    void Up(PointerEvent e)
    {
        e.StopPropagation();
        _root.Current?.ReleasePointerCapture(e.PointerId);
        var drag = _drag;
        _drag = Drag.None;
        // A tiny frame was not meant.
        if (drag == Drag.Draw && (_frame.Width < Smallest || _frame.Height < Smallest)) Set(_original);
        else Refresh();
        SetCursor(Local(e.Position));
        if (_confirm) { _confirm = false; Confirm(); }
    }

    void SetCursor(Point local)
    {
        var cursor = HandleAt(local) switch
        {
            ResizeHandle.TopLeft or ResizeHandle.BottomRight => "nwse-resize", ResizeHandle.TopRight or ResizeHandle.BottomLeft => "nesw-resize",
            ResizeHandle.Left or ResizeHandle.Right => "ew-resize", ResizeHandle.Top or ResizeHandle.Bottom => "ns-resize", _ => Shown.Contains(local) ? "move" : "crosshair",
        };
        if (cursor != _cursor) { _cursor = cursor; Invalidate(); }
    }

    // ---- keyboard ----

    /// <summary>For hosts that have the keyboard themselves. Arrows move the frame, with Ctrl they enlarge it and with Shift they shrink it, as in a capture.</summary>
    public bool KeyDown(KeyEvent e)
    {
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter: if (!e.IsRepeat) Confirm(); return true;
            case PhysicalKey.Escape: if (!e.IsRepeat) Cancel(); return true;
            case PhysicalKey.KeyA when e.Modifiers.Has(KeyModifiers.Control): SelectAll(); return true;
            case PhysicalKey.ArrowLeft: Nudge(-1, 0, e.Modifiers); return true;
            case PhysicalKey.ArrowRight: Nudge(1, 0, e.Modifiers); return true;
            case PhysicalKey.ArrowUp: Nudge(0, -1, e.Modifiers); return true;
            case PhysicalKey.ArrowDown: Nudge(0, 1, e.Modifiers); return true;
            default: return false;
        }
    }

    void Nudge(int dx, int dy, KeyModifiers modifiers)
    {
        bool grow = modifiers.Has(KeyModifiers.Control), shrink = !grow && modifiers.Has(KeyModifiers.Shift);
        if (!grow && !shrink) { Set(Geometry.Clamp(_frame.Offset(dx, dy), Limit)); return; }
        // Growing pushes the side that the arrow points to, shrinking pulls the other side along.
        bool far = dx + dy > 0 == grow;
        var handle = dx != 0 ? far ? ResizeHandle.Right : ResizeHandle.Left : far ? ResizeHandle.Bottom : ResizeHandle.Top;
        var at = Geometry.HandlePoint(handle, _frame);
        Set(CropGeometry.Resize(_frame, handle, new Point(at.X + dx, at.Y + dy), Limit, _ratio.Ratio(), Smallest));
    }

    // ---- paint ----

    void Paint(DrawingSurfacePaintContext c)
    {
        var dc = c.DrawingContext;
        Rect picture = _place(), r = Shown;
        var shade = Color.Black.WithAlpha(0.54f);
        dc.FillRect(new Rect(picture.X, picture.Y, picture.Width, r.Y - picture.Y), shade);
        dc.FillRect(new Rect(picture.X, r.Bottom, picture.Width, picture.Bottom - r.Bottom), shade);
        dc.FillRect(new Rect(picture.X, r.Y, r.X - picture.X, r.Height), shade);
        dc.FillRect(new Rect(r.Right, r.Y, picture.Right - r.Right, r.Height), shade);
        if (_drag is Drag.Draw or Drag.Handle && r is { Width: > 48, Height: > 48 })
            for (int i = 1; i < 3; i++)
            {
                dc.DrawLine(new Point(r.X + r.Width * i / 3, r.Y), new Point(r.X + r.Width * i / 3, r.Bottom), Color.White.WithAlpha(0.4f), new Stroke(1));
                dc.DrawLine(new Point(r.X, r.Y + r.Height * i / 3), new Point(r.Right, r.Y + r.Height * i / 3), Color.White.WithAlpha(0.4f), new Stroke(1));
            }
        dc.StrokeRect(r.Inflate(1.5f), Color.Black.WithAlpha(0.35f), new Stroke(1));
        dc.StrokeRect(r.Inflate(0.5f), Color.White, new Stroke(1.5f));
        bool wide = r.Width >= 40, tall = r.Height >= 40;
        foreach (var handle in Geometry.AllHandles)
        {
            if (handle is ResizeHandle.Top or ResizeHandle.Bottom && !wide || handle is ResizeHandle.Left or ResizeHandle.Right && !tall) continue;
            var p = Geometry.HandlePoint(handle, r);
            dc.FillCircle(p, 5.5f, Theme.Accent);
            dc.FillCircle(p, 4, Color.White);
        }
        PaintSize(dc, r, c.ContentBox);
    }

    /// <summary>The size stands above the frame, or inside of it when there is no room.</summary>
    void PaintSize(DrawingContext dc, Rect r, Rect box)
    {
        var text = TextRendering.Layout($"{Region.Width} × {Region.Height}", 12, Color.White, bold: true);
        float w = text.Width + 14, h = text.Height + 6;
        var at = Geometry.Clamp(new Rect(r.X, r.Y - h - 8 >= box.Y ? r.Y - h - 8 : r.Y + 8, w, h), box);
        dc.FillRoundRect(new RoundRect(at, 5), Color.Black.WithAlpha(0.76f));
        text.Paint(dc, new Point(at.X + 7, at.Y + 3));
    }

    /// <summary>A bar of its own, because only it has to be built again when the shape changes.</summary>
    sealed class CropBar(CropFrame frame) : Component
    {
        BackdropAspect _shown = frame.Ratio;

        protected override void OnMount() => frame.Changed += Update;
        protected override void OnUnmount() => frame.Changed -= Update;
        void Update() { if (_shown != frame.Ratio) { _shown = frame.Ratio; Invalidate(); } }

        Div Shape(BackdropAspect ratio, string label, string name) => new()
        {
            Class = frame.Ratio == ratio ? "ib wide on" : "ib wide", Role = Role.Button, AriaLabel = name, Children = [new Text(label) { Class = "ib-label" }],
            OnPointerDown = e => e.StopPropagation(), OnClick = e => { e.StopPropagation(); frame.Ratio = ratio; },
        };

        protected override Node Build() => new Div
        {
            Class = "tb", Children =
            [
                Shape(BackdropAspect.Auto, L.T("Free"), L.T("Any shape")), Shape(BackdropAspect.Ratio16x9, "16:9", L.T("Shape {0}", "16:9")),
                Shape(BackdropAspect.Ratio4x3, "4:3", L.T("Shape {0}", "4:3")), Shape(BackdropAspect.Ratio1x1, "1:1", L.T("Shape {0}", "1:1")),
                AnnotationToolbar.Separator(),
                Ui.IconButton("fullscreen", L.T("Whole picture") + " (Ctrl+A)", _ => frame.SelectAll()),
                Ui.IconButton("close", L.T("Do not crop") + " (Esc)", _ => frame.Cancel(), css: "danger"),
                Ui.IconButton("check", L.T("Crop") + " (Enter)", _ => frame.Confirm(), css: "primary", label: L.T("Crop")),
            ],
        };
    }
}
