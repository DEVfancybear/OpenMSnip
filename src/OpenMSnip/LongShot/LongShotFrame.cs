using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.LongShot;

/// <summary>
/// The border around the region with a line of text. Until the first scrolling it can be moved and resized; after that the
/// mouse goes through it to the page. It never appears in captures.
/// </summary>
sealed class LongShotFrame : Component
{
    public const float LabelHeight = 30;
    /// <summary>Room around the region for the border and the handles, and for the text above a narrow region.</summary>
    const float Pad = 10, LabelWidth = 420;

    readonly LongShotSession _session;
    readonly Window _window;
    readonly Ref<Element> _root = new(), _surface = new();
    Rect _box, _label;
    bool _dragging, _moved;
    ResizeHandle? _handle;
    POINT _grab;
    PixelRect _initial;
    string _cursor = "move";

    public LongShotFrame(LongShotSession session)
    {
        _session = session;
        var display = session.Display;
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Region", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false, Resizable = false,
            CornerPreference = WindowCornerPreference.None, Size = new Size(200, 200), Position = new Point(display.Bounds.X / display.Scale, display.Bounds.Y / display.Scale),
        }) { Content = this };
        _window.Show();
        _window.ExcludeFromCapture();
        Place();
    }

    /// <summary>Lays the window around the region. The text is above it, or below or inside where there is no room.</summary>
    public void Place()
    {
        var (display, region) = (_session.Display, _session.Region);
        float s = display.Scale;
        int pad = (int)MathF.Ceiling(Pad * s), label = (int)MathF.Ceiling(LabelHeight * s);
        bool above = region.Y - pad - label >= display.WorkArea.Y;
        int wide = Math.Max(region.Width, Math.Min(display.Bounds.Width, (int)(LabelWidth * s)));
        int labelX = Math.Clamp(region.X - (wide - region.Width) / 2, display.Bounds.X, Math.Max(display.Bounds.X, display.Bounds.X + display.Bounds.Width - wide));
        int left = Math.Min(region.X - pad, labelX), right = Math.Max(region.X + region.Width + pad, labelX + wide);
        var bounds = new PixelRect(left, region.Y - pad - (above ? label : 0), right - left, region.Height + pad * 2 + (above ? label : 0));
        _box = new Rect((region.X - left) / s, (region.Y - bounds.Y) / s, region.Width / s, region.Height / s);
        _label = new Rect((labelX - left) / s, above ? 2 : _box.Y + 8, wide / s, LabelHeight);
        var size = new Size(bounds.Width / s, bounds.Height / s);
        if (_window.ClientSize != size) _window.Resize(size);
        _window.SetPhysicalBounds(bounds);
        _window.SetClickThrough(!_session.Adjustable);
        Refresh();
    }

    public void Refresh() { Invalidate(); (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint(); }
    public void Close() => _window.Close();
    public nint Handle => _window.Hwnd();

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .lsf { position: relative; width: 100%; height: 100%; overflow: hidden; }
        .lsf-surface { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .lsf-line { position: absolute; display: flex; flex-direction: row; justify-content: center; }
        .lsf-label { padding: 4px 10px; font-size: 12px; border-radius: 7px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        """;

    protected override Node Build()
    {
        var state = _session.State;
        bool adjustable = _session.Adjustable;
        return new Div
        {
            Class = "root lsf", Ref = _root, AriaLabel = adjustable ? L.T("Frame of the scrolling screenshot") : null, Style = adjustable ? "cursor:" + _cursor : null,
            OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up, OnWheel = Wheel,
            Children =
            [
                new DrawingSurface(Paint) { Class = "lsf-surface", Ref = _surface },
                new Div
                {
                    Class = "lsf-line", Style = string.Create(CultureInfo.InvariantCulture, $"left:{_label.X}px;top:{_label.Y}px;width:{_label.Width}px"),
                    Children = [new Div { Class = "panel lsf-label", Children = [new Text(state.Note ?? (adjustable ? L.T("Scroll inside the frame, or drag it to move and resize it") : state.Gaps > 0 ? L.T("A line marks a part that was skipped") : state.Size))] }],
                },
            ],
        };
    }

    void Paint(DrawingSurfacePaintContext c)
    {
        var dc = c.DrawingContext;
        // The border lies outside of the region, whose pixels stay as they are.
        dc.StrokeRect(_box.Inflate(1), Theme.Accent, new Stroke(2));
        if (!_session.Adjustable) return;
        foreach (var handle in Geometry.AllHandles)
        {
            var at = Geometry.HandlePoint(handle, _box.Inflate(1));
            var dot = new Rect(at.X - 4, at.Y - 4, 8, 8);
            dc.FillRect(dot, Color.White);
            dc.StrokeRect(dot, Theme.Accent, new Stroke(1.5f));
        }
    }

    // ---- moving and resizing ----

    void Down(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left || !_session.Adjustable) return;
        _root.Current?.SetPointerCapture(e.PointerId);
        (_dragging, _moved, _handle, _grab, _initial) = (true, false, Geometry.HitHandleOrEdge(e.Position, _box, 10), _session.Stage.Cursor, _session.Region);
    }

    void Move(PointerEvent e)
    {
        if (!_dragging)
        {
            var cursor = Geometry.HitHandleOrEdge(e.Position, _box, 10) switch
            {
                ResizeHandle.TopLeft or ResizeHandle.BottomRight => "nwse-resize", ResizeHandle.TopRight or ResizeHandle.BottomLeft => "nesw-resize",
                ResizeHandle.Top or ResizeHandle.Bottom => "ns-resize", ResizeHandle.Left or ResizeHandle.Right => "ew-resize", _ => "move",
            };
            if (cursor != _cursor) { _cursor = cursor; Invalidate(); }
            return;
        }
        // The window moves with the pointer, so only the place on the screen counts.
        var now = _session.Stage.Cursor;
        _session.Adjust(Dragged(_initial, _handle, now.X - _grab.X, now.Y - _grab.Y, _session.Display));
        _moved |= _session.Region != _initial;
    }

    void Up(PointerEvent e)
    {
        if (!_dragging) return;
        Move(e);
        _root.Current?.ReleasePointerCapture(e.PointerId);
        _dragging = false;
        if (_moved) _session.Adjusted();
    }

    void Wheel(WheelEvent e)
    {
        bool sideways = e.DeltaX != 0;
        float turn = sideways ? e.DeltaX : e.DeltaY;
        if (turn != 0) _session.StartWith(turn > 0 ? -ScrollPilot.Notch : ScrollPilot.Notch, sideways);
    }

    /// <summary>The region after dragging. It stays on its display and large enough to follow a page.</summary>
    internal static PixelRect Dragged(PixelRect r, ResizeHandle? handle, int dx, int dy, Display display)
    {
        var b = display.Bounds;
        if (handle is not { } h) return new PixelRect(Math.Clamp(r.X + dx, b.X, Math.Max(b.X, b.X + b.Width - r.Width)), Math.Clamp(r.Y + dy, b.Y, Math.Max(b.Y, b.Y + b.Height - r.Height)), r.Width, r.Height);
        int least = (int)MathF.Ceiling(LongShotSession.MinWidth * display.Scale), lowest = (int)MathF.Ceiling(LongShotSession.MinHeight * display.Scale);
        int x0 = r.X, y0 = r.Y, x1 = r.X + r.Width, y1 = r.Y + r.Height;
        if (h is ResizeHandle.TopLeft or ResizeHandle.Left or ResizeHandle.BottomLeft) x0 = Math.Clamp(x0 + dx, b.X, Math.Max(b.X, x1 - least));
        if (h is ResizeHandle.TopRight or ResizeHandle.Right or ResizeHandle.BottomRight) x1 = Math.Clamp(x1 + dx, Math.Min(x0 + least, b.X + b.Width), b.X + b.Width);
        if (h is ResizeHandle.TopLeft or ResizeHandle.Top or ResizeHandle.TopRight) y0 = Math.Clamp(y0 + dy, b.Y, Math.Max(b.Y, y1 - lowest));
        if (h is ResizeHandle.BottomLeft or ResizeHandle.Bottom or ResizeHandle.BottomRight) y1 = Math.Clamp(y1 + dy, Math.Min(y0 + lowest, b.Y + b.Height), b.Y + b.Height);
        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }
}
