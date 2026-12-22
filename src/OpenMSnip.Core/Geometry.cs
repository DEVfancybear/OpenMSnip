using System.Collections.Immutable;
using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Core;

public enum ResizeHandle { TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left }

public static class Geometry
{
    public static readonly ResizeHandle[] AllHandles = Enum.GetValues<ResizeHandle>();

    public static float Hypot(float x, float y) => MathF.Sqrt(x * x + y * y);
    public static float Distance(Point a, Point b) => Hypot(b.X - a.X, b.Y - a.Y);

    public static Rect Normalized(Point a, Point b) =>
        new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y));

    /// <summary>Shift while dragging a box: equal sides, keeping the drag direction.</summary>
    public static Point SquareEnd(Point start, Point current)
    {
        float dx = current.X - start.X, dy = current.Y - start.Y;
        float side = MathF.Max(MathF.Abs(dx), MathF.Abs(dy));
        return new Point(start.X + (dx >= 0 ? side : -side), start.Y + (dy >= 0 ? side : -side));
    }

    /// <summary>Shift while dragging a line: snap to multiples of 45 degrees.</summary>
    public static Point AngleSnappedEnd(Point start, Point current)
    {
        float dx = current.X - start.X, dy = current.Y - start.Y, len = Hypot(dx, dy);
        if (len <= 0.001f) return current;
        const float step = MathF.PI / 4;
        float angle = MathF.Round(MathF.Atan2(dy, dx) / step) * step;
        return new Point(start.X + MathF.Cos(angle) * len, start.Y + MathF.Sin(angle) * len);
    }

    public static Rect Clamp(Rect r, Rect bounds)
    {
        float w = MathF.Min(r.Width, bounds.Width), h = MathF.Min(r.Height, bounds.Height);
        return new Rect(
            MathF.Min(MathF.Max(r.X, bounds.X), bounds.Right - w),
            MathF.Min(MathF.Max(r.Y, bounds.Y), bounds.Bottom - h), w, h);
    }

    public static Point Clamp(Point p, Rect bounds) =>
        new(Math.Clamp(p.X, bounds.X, bounds.Right), Math.Clamp(p.Y, bounds.Y, bounds.Bottom));

    /// <summary>Largest rect with the content's aspect ratio centered in the container.</summary>
    public static Rect AspectFit(Size content, Rect container, bool allowUpscale = true)
    {
        if (content.Width <= 0 || content.Height <= 0 || container.IsEmpty) return container;
        float scale = MathF.Min(container.Width / content.Width, container.Height / content.Height);
        if (!allowUpscale) scale = MathF.Min(scale, 1);
        float w = content.Width * scale, h = content.Height * scale;
        return new Rect(container.X + (container.Width - w) / 2, container.Y + (container.Height - h) / 2, w, h);
    }

    public static Point HandlePoint(ResizeHandle handle, Rect r) => handle switch
    {
        ResizeHandle.TopLeft => r.TopLeft,
        ResizeHandle.Top => new(r.X + r.Width / 2, r.Y),
        ResizeHandle.TopRight => r.TopRight,
        ResizeHandle.Right => new(r.Right, r.Y + r.Height / 2),
        ResizeHandle.BottomRight => r.BottomRight,
        ResizeHandle.Bottom => new(r.X + r.Width / 2, r.Bottom),
        ResizeHandle.BottomLeft => r.BottomLeft,
        _ => new(r.X, r.Y + r.Height / 2),
    };

    public static ResizeHandle? HitHandle(Point p, Rect r, float tolerance = 7)
    {
        foreach (var handle in AllHandles)
            if (Distance(p, HandlePoint(handle, r)) <= tolerance) return handle;
        return null;
    }

    /// <summary>Handle under the pointer, where the whole edge between two corners also resizes.</summary>
    public static ResizeHandle? HitHandleOrEdge(Point p, Rect r, float tolerance = 7)
    {
        if (HitHandle(p, r, tolerance) is { } handle) return handle;
        const float edge = 5;
        bool inX = p.X >= r.X && p.X <= r.Right, inY = p.Y >= r.Y && p.Y <= r.Bottom;
        if (inX && MathF.Abs(p.Y - r.Y) <= edge) return ResizeHandle.Top;
        if (inX && MathF.Abs(p.Y - r.Bottom) <= edge) return ResizeHandle.Bottom;
        if (inY && MathF.Abs(p.X - r.X) <= edge) return ResizeHandle.Left;
        if (inY && MathF.Abs(p.X - r.Right) <= edge) return ResizeHandle.Right;
        return null;
    }

    public static Rect Resize(ResizeHandle handle, Rect initial, Point delta, float minSize = 4, bool keepAspect = false)
    {
        bool left = handle is ResizeHandle.TopLeft or ResizeHandle.BottomLeft or ResizeHandle.Left;
        bool right = handle is ResizeHandle.TopRight or ResizeHandle.BottomRight or ResizeHandle.Right;
        bool top = handle is ResizeHandle.TopLeft or ResizeHandle.TopRight or ResizeHandle.Top;
        bool bottom = handle is ResizeHandle.BottomLeft or ResizeHandle.BottomRight or ResizeHandle.Bottom;

        if (keepAspect && (left || right) && (top || bottom) && initial.Width >= 1 && initial.Height >= 1)
        {
            float rawW = MathF.Max(minSize, initial.Width + (left ? -delta.X : delta.X));
            float rawH = MathF.Max(minSize, initial.Height + (top ? -delta.Y : delta.Y));
            float scale = MathF.Max(rawW / initial.Width, rawH / initial.Height);
            float w = MathF.Max(minSize, initial.Width * scale), h = MathF.Max(minSize, w * initial.Height / initial.Width);
            return new Rect(left ? initial.Right - w : initial.X, top ? initial.Bottom - h : initial.Y, w, h);
        }

        float x0 = initial.X + (left ? delta.X : 0), x1 = initial.Right + (right ? delta.X : 0);
        float y0 = initial.Y + (top ? delta.Y : 0), y1 = initial.Bottom + (bottom ? delta.Y : 0);
        return new Rect(MathF.Min(x0, x1), MathF.Min(y0, y1),
            MathF.Max(minSize, MathF.Abs(x1 - x0)), MathF.Max(minSize, MathF.Abs(y1 - y0)));
    }

    public static float DistanceToSegment(Point p, Point a, Point b)
    {
        float vx = b.X - a.X, vy = b.Y - a.Y, lenSq = vx * vx + vy * vy;
        if (lenSq <= 1e-6f) return Distance(p, a);
        float t = Math.Clamp(((p.X - a.X) * vx + (p.Y - a.Y) * vy) / lenSq, 0, 1);
        return Hypot(p.X - (a.X + t * vx), p.Y - (a.Y + t * vy));
    }

    public static float DistanceToPolyline(Point p, ReadOnlySpan<Point> points)
    {
        if (points.Length == 1) return Distance(p, points[0]);
        float best = float.PositiveInfinity;
        for (int i = 0; i + 1 < points.Length; i++) best = MathF.Min(best, DistanceToSegment(p, points[i], points[i + 1]));
        return best;
    }

    public static ImmutableArray<Point> Map(ImmutableArray<Point> points, Func<Point, Point> change)
    {
        var moved = new Point[points.Length];
        for (int i = 0; i < moved.Length; i++) moved[i] = change(points[i]);
        return ImmutableCollectionsMarshal.AsImmutableArray(moved);
    }

    /// <summary>True when the point is on the ellipse's outline, within the tolerance.</summary>
    public static bool HitEllipseOutline(Point p, Rect r, float tolerance)
    {
        float rx = r.Width / 2, ry = r.Height / 2;
        if (rx <= 1 || ry <= 1) return false;
        float dx = p.X - (r.X + rx), dy = p.Y - (r.Y + ry);
        float ox = rx + tolerance, oy = ry + tolerance;
        float ix = MathF.Max(0.1f, rx - tolerance), iy = MathF.Max(0.1f, ry - tolerance);
        return dx * dx / (ox * ox) + dy * dy / (oy * oy) <= 1 && dx * dx / (ix * ix) + dy * dy / (iy * iy) >= 1;
    }

    /// <summary>Arrow head size follows the line width; the shaft ends slightly inside the head.</summary>
    public static bool TryArrow(Point from, Point to, float lineWidth, out Point shaftEnd, out Point left, out Point right)
    {
        shaftEnd = left = right = to;
        float dx = to.X - from.X, dy = to.Y - from.Y, total = Hypot(dx, dy);
        if (total < 1) return false;
        float ux = dx / total, uy = dy / total;
        float head = MathF.Min(total, MathF.Max(12, lineWidth * 4.2f)), wing = head * 0.46f;
        var bas = new Point(to.X - ux * head, to.Y - uy * head);
        left = new Point(bas.X - uy * wing, bas.Y + ux * wing);
        right = new Point(bas.X + uy * wing, bas.Y - ux * wing);
        float depth = MathF.Min(head * 0.5f, MathF.Max(1, lineWidth * 0.4f));
        shaftEnd = new Point(bas.X + ux * depth, bas.Y + uy * depth);
        return true;
    }

    public static Rect Bounds(ReadOnlySpan<Point> points, float pad = 0)
    {
        if (points.IsEmpty) return default;
        float x0 = points[0].X, x1 = x0, y0 = points[0].Y, y1 = y0;
        foreach (var p in points)
        {
            x0 = MathF.Min(x0, p.X); x1 = MathF.Max(x1, p.X);
            y0 = MathF.Min(y0, p.Y); y1 = MathF.Max(y1, p.Y);
        }
        return new Rect(x0, y0, x1 - x0, y1 - y0).Inflate(pad);
    }
}
