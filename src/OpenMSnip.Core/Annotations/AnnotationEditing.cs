using AwAUI;

namespace OpenMSnip.Core;

public enum AnnotationHandle { TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, Start, End, StepTail, StepRadius, TextTail, Anchor, Insert }

/// <summary>A handle of a mark. A curve has several anchors, and places between them where a new one can be pulled out.</summary>
public readonly record struct Grip(AnnotationHandle Handle, int Index = 0)
{
    public static implicit operator Grip(AnnotationHandle handle) => new(handle);
}

/// <summary>Handles, hit testing and resizing for marks that are already placed.</summary>
public static class AnnotationEditing
{
    public static bool CanGrab(this Annotation a, ToolKind? activeTool, bool selected, bool ctrl)
    {
        if (activeTool == ToolKind.Eraser) return false;
        if (selected || activeTool is null || ctrl) return true;
        if (activeTool is ToolKind.Pen or ToolKind.Highlighter) return false;
        return a.Tool is not (ToolKind.Mosaic or ToolKind.Blur or ToolKind.Spotlight) || activeTool == a.Tool;
    }

    public static bool HitMoveTarget(this Annotation a, Point p, bool selected, float tolerance = 7) =>
        (selected && a.HandleBox is { } box && box.Inflate(tolerance).Contains(p)) || a.HitTest(p, tolerance);

    static Point RadiusHandle(Annotation.Step s)
    {
        float r = s.Style.StepRadius;
        if (s.Tail is { } tail && Geometry.Distance(s.Center, tail) is var d and > 1)
            return new Point(s.Center.X - (tail.X - s.Center.X) / d * r, s.Center.Y - (tail.Y - s.Center.Y) / d * r);
        return new Point(s.Center.X + r * 0.70710678f, s.Center.Y + r * 0.70710678f);
    }

    public static IReadOnlyList<(Grip Grip, Point Point)> Handles(this Annotation a) => a switch
    {
        Annotation.Line l => LineHandles(l),
        Annotation.Step { Tail: { } tail } s => [(AnnotationHandle.StepTail, tail), (AnnotationHandle.StepRadius, RadiusHandle(s))],
        Annotation.Step s => [(AnnotationHandle.StepRadius, RadiusHandle(s))],
        Annotation.Shape s => BoxHandles(s.Box, edges: true),
        Annotation.Label { Tail: { } tail } => [(AnnotationHandle.TextTail, tail), .. BoxHandles(a.HandleBox!.Value, edges: false)],
        Annotation.Freehand or Annotation.Label => a.HandleBox is { } box ? BoxHandles(box, edges: false) : [],
    };

    static List<(Grip, Point)> LineHandles(Annotation.Line l)
    {
        List<(Grip, Point)> list = [(AnnotationHandle.Start, l.Start), (AnnotationHandle.End, l.End), .. l.Anchors.Select((p, i) => (new Grip(AnnotationHandle.Anchor, i), p))];
        if (l.Anchors.Length < Curve.MaxAnchors) list.AddRange(Curve.Middles(l).Select((m, i) => (Piece: m, Index: i)).Where(m => m.Piece.Length >= Curve.MinInsert).Select(m => (new Grip(AnnotationHandle.Insert, m.Index), m.Piece.Middle)));
        return list;
    }

    static List<(Grip, Point)> BoxHandles(Rect r, bool edges)
    {
        List<(Grip, Point)> list =
            [with(capacity: 8), (AnnotationHandle.TopLeft, r.TopLeft), (AnnotationHandle.TopRight, r.TopRight), (AnnotationHandle.BottomLeft, r.BottomLeft), (AnnotationHandle.BottomRight, r.BottomRight)];
        if (edges && r.Width >= 24) list.AddRange([(AnnotationHandle.Top, new Point(r.Center.X, r.Y)), (AnnotationHandle.Bottom, new Point(r.Center.X, r.Bottom))]);
        if (edges && r.Height >= 24) list.AddRange([(AnnotationHandle.Left, new Point(r.X, r.Center.Y)), (AnnotationHandle.Right, new Point(r.Right, r.Center.Y))]);
        return list;
    }

    public static Grip? HitHandle(this Annotation a, Point p, float radius = 9)
    {
        if (a is Annotation.Label { Tail: { } tail } && Geometry.Distance(p, tail) <= radius) return AnnotationHandle.TextTail;
        // Small marks keep their center for moving.
        if (a.HandleBox is { } box)
        {
            var reserve = box.Inflate(-MathF.Min(radius, box.Width * 0.28f), -MathF.Min(radius, box.Height * 0.28f));
            if (!reserve.IsEmpty && reserve.Contains(p)) return null;
        }
        else if (a is Annotation.Step step && Geometry.Distance(p, step.Center) < a.Style.StepRadius * 0.6f) return null;

        // A place for a new anchor only counts where no other handle is, and leaves room to grab a short line itself.
        Grip? best = null, place = null;
        float bestDistance = radius + 0.001f, placeDistance = MathF.Min(radius, a is Annotation.Line l ? Geometry.Distance(l.Start, l.End) * 0.12f + 2 : radius);
        foreach (var (grip, point) in a.Handles())
            if (Geometry.Distance(p, point) is var d && grip.Handle == AnnotationHandle.Insert) { if (d < placeDistance) (place, placeDistance) = (grip, d); }
            else if (d < bestDistance) (best, bestDistance) = (grip, d);
        best ??= place;
        if (best is not null || a is not Annotation.Shape { Box: var r }) return best;

        float edge = Math.Clamp(radius * 0.6f, 3.5f, 5.5f), guard = MathF.Max(radius, 9);
        if (r.Width >= 24 && p.X >= r.X + guard && p.X <= r.Right - guard)
        {
            if (MathF.Abs(p.Y - r.Y) <= edge) return AnnotationHandle.Top;
            if (MathF.Abs(p.Y - r.Bottom) <= edge) return AnnotationHandle.Bottom;
        }
        if (r.Height >= 24 && p.Y >= r.Y + guard && p.Y <= r.Bottom - guard)
        {
            if (MathF.Abs(p.X - r.X) <= edge) return AnnotationHandle.Left;
            if (MathF.Abs(p.X - r.Right) <= edge) return AnnotationHandle.Right;
        }
        return null;
    }

    /// <summary>What is being changed while a handle is dragged: size in pixels, text size, or length and angle.</summary>
    public static string Readout(this Annotation a, Grip grip, float scale)
    {
        int Px(float v) => (int)MathF.Round(v * scale);
        static int Degrees(Annotation.Line l) => ((int)MathF.Round(MathF.Atan2(l.Start.Y - l.End.Y, l.End.X - l.Start.X) * 180 / MathF.PI) + 360) % 360;
        var box = a.HandleBox ?? a.Bounds;
        return a switch
        {
            Annotation.Label { Tail: { } tail } when grip.Handle == AnnotationHandle.TextTail => $"{Px(Geometry.Distance(box.Center, tail))} px",
            Annotation.Label => $"{(int)MathF.Round(a.Style.FontSize)} pt",
            Annotation.Step { Tail: { } tail } s when grip.Handle == AnnotationHandle.StepTail => $"{Px(Geometry.Distance(s.Center, tail))} px",
            Annotation.Step => $"{Px(a.Style.StepRadius * 2)} px",
            Annotation.Line { Anchors.IsEmpty: false } l => $"{Px(Curve.Length(Curve.Path(l)))} px",
            Annotation.Line l => $"{Px(Geometry.Distance(l.Start, l.End))} px · {Degrees(l)}°",
            Annotation.Shape or Annotation.Freehand => $"{Px(box.Width)} × {Px(box.Height)}",
        };
    }

    /// <summary>Limits a move so that part of the mark always stays inside the selection.</summary>
    public static Point ClampMove(this Annotation a, float dx, float dy, Rect limit)
    {
        if (limit.Width < 8 || limit.Height < 8) return new Point(dx, dy);
        var b = a.Bounds;
        // A light that leaves the picture would only show its dark part.
        if (a is Annotation.Shape { Kind: ToolKind.Spotlight } && b.Width <= limit.Width && b.Height <= limit.Height)
            return new Point(Math.Clamp(dx, limit.X - b.X, limit.Right - b.Right), Math.Clamp(dy, limit.Y - b.Y, limit.Bottom - b.Bottom));
        float keepX = Math.Clamp(b.Width * 0.5f, 8, 24), keepY = Math.Clamp(b.Height * 0.5f, 8, 24);
        float minX = limit.X + keepX - b.Right, maxX = limit.Right - keepX - b.X;
        float minY = limit.Y + keepY - b.Bottom, maxY = limit.Bottom - keepY - b.Y;
        return new Point(minX <= maxX ? Math.Clamp(dx, minX, maxX) : dx, minY <= maxY ? Math.Clamp(dy, minY, maxY) : dy);
    }

    /// <summary>A curve without one of its anchors.</summary>
    public static Annotation.Line WithoutAnchor(this Annotation.Line l, int index) => l with { Anchors = l.Anchors.RemoveAt(index) };

    public static Annotation Resize(this Annotation a, Grip grip, Point target, bool shift = false,
        Func<string, AnnotationStyle, Size>? measureText = null, float minSize = 6)
    {
        var handle = grip.Handle;
        Point Snapped(Point from) => shift ? Geometry.AngleSnappedEnd(from, target) : target;
        return a switch
        {
            Annotation.Label l when handle == AnnotationHandle.TextTail => l with { Tail = Snapped(l.HandleBox!.Value.Center) },
            Annotation.Label l => ResizeText(l, handle, target, measureText),
            Annotation.Step s when handle == AnnotationHandle.StepRadius => s with { Style = s.Style with { LineWidth = Math.Clamp(MathF.Round((Geometry.Distance(target, s.Center) - 9) / 1.4f), 1, 18) } },
            Annotation.Step s => s.Tail is null ? s : s with { Tail = Snapped(s.Center) },
            Annotation.Line l => handle switch
            {
                AnnotationHandle.Anchor => l with { Anchors = l.Anchors.SetItem(grip.Index, target) },
                AnnotationHandle.Insert => l with { Anchors = l.Anchors.Insert(grip.Index, target) },
                AnnotationHandle.Start => l with { Start = Snapped(l.Anchors is [var next, ..] ? next : l.End) },
                _ => l with { End = Snapped(l.Anchors is [.., var last] ? last : l.Start) },
            },
            Annotation.Freehand f => ResizeStroke(f, handle, target, shift, MathF.Max(8, minSize)),
            Annotation.Shape s => s with { Box = ResizeBox(s.Box, handle, target, shift, minSize) },
        };
    }

    static Annotation.Label ResizeText(Annotation.Label a, AnnotationHandle handle, Point target, Func<string, AnnotationStyle, Size>? measure)
    {
        if (handle is not (AnnotationHandle.TopLeft or AnnotationHandle.TopRight or AnnotationHandle.BottomLeft or AnnotationHandle.BottomRight)) return a;
        var box = a.HandleBox!.Value;
        bool left = handle is AnnotationHandle.TopLeft or AnnotationHandle.BottomLeft, top = handle is AnnotationHandle.TopLeft or AnnotationHandle.TopRight;
        var anchor = CornerAnchor(box, handle);
        float u = (target.X - anchor.X) * (left ? -1 : 1) / box.Width, v = (target.Y - anchor.Y) * (top ? -1 : 1) / box.Height;
        float font = Math.Clamp(MathF.Round(a.Style.FontSize * MathF.Max(0.15f, (u + v) * 0.5f) * 2) / 2, 10, 96);
        var style = a.Style with { FontSize = font };
        float ratio = font / MathF.Max(1, a.Style.FontSize);
        var size = measure?.Invoke(a.Text, style) ?? new Size(MathF.Max(20, box.Width * ratio), MathF.Max(20, box.Height * ratio));
        return a with { Style = style, Box = new Rect(left ? anchor.X - size.Width : anchor.X, top ? anchor.Y - size.Height : anchor.Y, size.Width, size.Height) };
    }

    static Annotation.Freehand ResizeStroke(Annotation.Freehand a, AnnotationHandle handle, Point target, bool keepAspect, float minSize)
    {
        if (a.Points.Length < 2) return a;
        var b = Geometry.Bounds(a.Points.AsSpan());
        var orig = new Rect(b.X, b.Y, MathF.Max(1, b.Width), MathF.Max(1, b.Height));
        var anchor = CornerAnchor(orig, handle);
        if (keepAspect)
        {
            float dx = target.X - anchor.X, dy = target.Y - anchor.Y;
            // Measured along the diagonal: a stroke that is nearly level would otherwise become endless with a small move across it.
            float scale = (MathF.Abs(dx) * orig.Width + MathF.Abs(dy) * orig.Height) / (orig.Width * orig.Width + orig.Height * orig.Height);
            target = new Point(anchor.X + (dx >= 0 ? 1 : -1) * orig.Width * scale, anchor.Y + (dy >= 0 ? 1 : -1) * orig.Height * scale);
        }
        var next = ResizeBox(orig, handle, target, false, minSize);
        bool flipX = handle is AnnotationHandle.TopLeft or AnnotationHandle.BottomLeft ? target.X > anchor.X : target.X < anchor.X;
        bool flipY = handle is AnnotationHandle.TopLeft or AnnotationHandle.TopRight ? target.Y > anchor.Y : target.Y < anchor.Y;
        float sx = next.Width / orig.Width, sy = next.Height / orig.Height;
        return a with
        {
            Points = Geometry.Map(a.Points, p => new Point(
                flipX ? next.Right - (p.X - orig.X) * sx : next.X + (p.X - orig.X) * sx,
                flipY ? next.Bottom - (p.Y - orig.Y) * sy : next.Y + (p.Y - orig.Y) * sy)),
        };
    }

    static Point CornerAnchor(Rect r, AnnotationHandle handle) => handle switch
    {
        AnnotationHandle.TopLeft => r.BottomRight,
        AnnotationHandle.TopRight => r.BottomLeft,
        AnnotationHandle.BottomLeft => r.TopRight,
        _ => r.TopLeft,
    };

    static Rect ResizeBox(Rect r, AnnotationHandle handle, Point t, bool shift, float min)
    {
        // An edge dragged past its opposite side flips; within the minimum it stops at the minimum size.
        static (float, float) Edge(float anchor, float target, float min, bool before) =>
            target <= anchor - min ? (target, anchor - target) : target >= anchor + min ? (anchor, target - anchor) : (before ? anchor - min : anchor, min);
        switch (handle)
        {
            case AnnotationHandle.Top: { var (y, h) = Edge(r.Bottom, t.Y, min, true); return new Rect(r.X, y, r.Width, h); }
            case AnnotationHandle.Bottom: { var (y, h) = Edge(r.Y, t.Y, min, false); return new Rect(r.X, y, r.Width, h); }
            case AnnotationHandle.Left: { var (x, w) = Edge(r.Right, t.X, min, true); return new Rect(x, r.Y, w, r.Height); }
            case AnnotationHandle.Right: { var (x, w) = Edge(r.X, t.X, min, false); return new Rect(x, r.Y, w, r.Height); }
            case AnnotationHandle.TopLeft or AnnotationHandle.TopRight or AnnotationHandle.BottomLeft or AnnotationHandle.BottomRight:
                var anchor = CornerAnchor(r, handle);
                var o = Geometry.Normalized(anchor, shift ? Geometry.SquareEnd(anchor, t) : t);
                float width = MathF.Max(min, o.Width), height = MathF.Max(min, o.Height);
                return new Rect(o.Width < min && t.X < anchor.X ? anchor.X - min : o.X, o.Height < min && t.Y < anchor.Y ? anchor.Y - min : o.Y, width, height);
            default: return r;
        }
    }
}
