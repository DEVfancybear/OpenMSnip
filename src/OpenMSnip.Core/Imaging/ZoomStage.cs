using AwAUI;

namespace OpenMSnip.Core;

/// <summary>What a picture is fitted to while its window changes. "None" keeps the zoom that the user chose.</summary>
public enum ZoomFit { None, Window, Width, Height }

/// <summary>
/// Where a zoomed and scrolled picture is inside of a view. Lengths are logical points of the view. A zoom of 1 shows each
/// pixel of the picture on one pixel of the display, whatever the scale of the display is.
/// </summary>
public sealed class ZoomStage
{
    public const float Smallest = 0.08f, Largest = 6, Step = 1.25f, Inset = 16;

    Point _scroll;

    public PixelSize Picture { get; private set; }
    public Size View { get; private set; }
    public float DisplayScale { get; private set; } = 1;
    public float Zoom { get; private set; } = 1;
    public ZoomFit Fit { get; private set; } = ZoomFit.Window;

    /// <summary>Points of the view per pixel of the picture.</summary>
    public float PointsPerPixel => Zoom / DisplayScale;
    Size Shown => new(Picture.Width * PointsPerPixel, Picture.Height * PointsPerPixel);
    /// <summary>How far the picture can be scrolled.</summary>
    public Size Reach => new(MathF.Max(0, Shown.Width + Inset * 2 - View.Width), MathF.Max(0, Shown.Height + Inset * 2 - View.Height));
    public bool CanScroll => Reach is not { Width: < 1, Height: < 1 };
    public Point Scroll => _scroll;

    /// <summary>The place before it is rounded to pixels of the display. Zooming starts from here, or the rounding would add up with every step.</summary>
    Point Exact
    {
        get
        {
            var (shown, reach) = (Shown, Reach);
            return new Point(reach.Width > 0 ? Inset - _scroll.X : (View.Width - shown.Width) / 2, reach.Height > 0 ? Inset - _scroll.Y : (View.Height - shown.Height) / 2);
        }
    }

    /// <summary>The place of the picture. It starts on a whole pixel of the display, so that a zoom of 100 % is sharp.</summary>
    public Rect Place
    {
        get
        {
            var (at, shown) = (Exact, Shown);
            return new Rect(MathF.Round(at.X * DisplayScale) / DisplayScale, MathF.Round(at.Y * DisplayScale) / DisplayScale, shown.Width, shown.Height);
        }
    }

    public Point ToPicture(Point view) { var place = Place; return new Point((view.X - place.X) / PointsPerPixel, (view.Y - place.Y) / PointsPerPixel); }
    Point UnderExactly(Point view) { var at = Exact; return new Point((view.X - at.X) / PointsPerPixel, (view.Y - at.Y) / PointsPerPixel); }
    public Point ToView(Point picture) { var place = Place; return new Point(place.X + picture.X * PointsPerPixel, place.Y + picture.Y * PointsPerPixel); }

    // ---- fitting ----

    /// <summary>Long pages open at a width that can be read, and wide strips at a readable height.</summary>
    public ZoomFit DefaultFit
    {
        get
        {
            float aspect = Picture.Height / MathF.Max(1, Picture.Width);
            if (aspect > 2.1f && Picture.Height / DisplayScale > (View.Height - Inset * 2) * 1.15f) return ZoomFit.Width;
            return aspect < 1 / 2.8f && Picture.Width / DisplayScale > (View.Width - Inset * 2) * 1.15f ? ZoomFit.Height : ZoomFit.Window;
        }
    }

    /// <summary>Small pictures are not enlarged.</summary>
    float ZoomOf(ZoomFit fit)
    {
        float w = MathF.Max(8, View.Width - Inset * 2) * DisplayScale / MathF.Max(1, Picture.Width), h = MathF.Max(8, View.Height - Inset * 2) * DisplayScale / MathF.Max(1, Picture.Height);
        return MathF.Min(1, fit switch { ZoomFit.Width => w, ZoomFit.Height => h, ZoomFit.Window => MathF.Min(w, h), _ => Zoom });
    }

    /// <summary>Shows another picture from its beginning.</summary>
    public void Open(PixelSize picture) { Picture = picture; UseFit(DefaultFit); }

    public void UseFit(ZoomFit fit) => (Fit, Zoom, _scroll) = (fit, ZoomOf(fit), default);

    /// <summary>The view got another size. A fitted picture stays fitted, otherwise its middle stays in the middle.</summary>
    public bool Resize(Size view, float displayScale)
    {
        if (view == View && displayScale == DisplayScale) return false;
        bool first = View.Width <= 0;
        var middle = UnderExactly(new Point(View.Width / 2, View.Height / 2));
        float top = _scroll.Y / MathF.Max(1e-4f, PointsPerPixel);
        (View, DisplayScale) = (view, displayScale);
        if (first) { UseFit(DefaultFit); return true; }
        if (Fit == ZoomFit.None) { MoveTo(middle, new Point(view.Width / 2, view.Height / 2)); return true; }
        Zoom = ZoomOf(Fit);
        _scroll = new Point(_scroll.X, top * PointsPerPixel);
        ScrollBy(0, 0);
        return true;
    }

    // ---- zooming ----

    /// <summary>A large picture may be fitted at less than the smallest zoom.</summary>
    float Lowest => MathF.Min(Smallest, ZoomOf(ZoomFit.Window));

    /// <summary>The point of the picture under the anchor stays where it is. Without an anchor that is the middle of the view.</summary>
    public void ZoomTo(float zoom, Point? anchor = null)
    {
        var at = anchor ?? new Point(View.Width / 2, View.Height / 2);
        var kept = UnderExactly(at);
        (Zoom, Fit) = (Math.Clamp(zoom, Lowest, Largest), ZoomFit.None);
        MoveTo(kept, at);
    }

    /// <summary>Steps stop at 100 %, where the picture is sharp.</summary>
    public void ZoomBy(float factor, Point? anchor = null)
    {
        float next = Zoom * factor;
        if (Zoom < 0.999f && next > 1 || Zoom > 1.001f && next < 1) next = 1;
        ZoomTo(next, anchor);
    }

    /// <summary>Between the fitted picture and its real size. A picture that already has its real size gets twice as large.</summary>
    public void Toggle(Point? anchor = null)
    {
        if (Fit == ZoomFit.None) UseFit(DefaultFit);
        else ZoomTo(Zoom >= 0.96f ? 2 : 1, anchor);
    }

    // ---- scrolling ----

    void MoveTo(Point picture, Point view)
    {
        _scroll = new Point(Inset + picture.X * PointsPerPixel - view.X, Inset + picture.Y * PointsPerPixel - view.Y);
        ScrollBy(0, 0);
    }

    /// <summary>Returns false at the end of the picture.</summary>
    public bool ScrollBy(float dx, float dy)
    {
        var (reach, before) = (Reach, _scroll);
        _scroll = new Point(Math.Clamp(_scroll.X + dx, 0, reach.Width), Math.Clamp(_scroll.Y + dy, 0, reach.Height));
        return _scroll != before;
    }
}
