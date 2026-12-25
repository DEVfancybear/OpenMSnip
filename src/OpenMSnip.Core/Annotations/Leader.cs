using AwAUI;

namespace OpenMSnip.Core;

/// <summary>The line from a text to the thing that it is about.</summary>
public static class Leader
{
    /// <summary>A shorter drag with the text tool is only a click.</summary>
    public const float MinDrag = 10;

    /// <summary>The frame that is shown until there is a text.</summary>
    public static Size EmptySize(AnnotationStyle style) => new(96, MathF.Max(26, MathF.Ceiling(style.FontSize * (style.TextCapsule ? 1.55f : 1.35f))));

    public static float Width(AnnotationStyle style) => Math.Clamp(style.FontSize * 0.12f, 1.8f, 3.2f);

    /// <summary>Puts the text on the far side of where the drag ended, so that the line does not cross it.</summary>
    public static Point Place(Point target, Point end, Size box, Rect limit)
    {
        float dx = end.X - target.X, x, y = end.Y - box.Height / 2;
        if (dx >= 8) x = end.X;
        else if (dx <= -8) x = end.X - box.Width;
        else (x, y) = (end.X - box.Width / 2, end.Y < target.Y ? end.Y - box.Height : end.Y);
        if (limit is { Width: >= 20, Height: >= 20 })
        {
            x = Math.Clamp(x, limit.X, MathF.Max(limit.X, limit.Right - box.Width));
            y = Math.Clamp(y, limit.Y, MathF.Max(limit.Y, limit.Bottom - box.Height));
        }
        return new Point(MathF.Round(x), MathF.Round(y));
    }

    /// <summary>The line from the edge of the text to its end. Beside the text it starts with a short level piece. Empty when the end lies in the text.</summary>
    public static Point[] Points(Rect box, Point tail)
    {
        if (box.Inflate(4).Contains(tail)) return [];
        float middle = box.Center.Y;
        bool left = tail.X < box.X;
        float side = left ? box.X : box.Right, away = left ? box.X - tail.X : tail.X - box.Right;
        if (away > 12)
        {
            Point start = new(side, middle);
            if (MathF.Abs(tail.Y - middle) <= 6 || away <= 18) return [start, tail];
            return [start, new Point(left ? MathF.Max(tail.X + 6, side - 10) : MathF.Min(tail.X - 6, side + 10), middle), tail];
        }
        if (away > 4 && tail.Y >= box.Y - 4 && tail.Y <= box.Bottom + 4)
        {
            float inset = MathF.Min(4, box.Height * 0.25f);
            return [new Point(side, Math.Clamp(tail.Y, box.Y + inset, box.Bottom - inset)), tail];
        }
        float pad = MathF.Min(10, box.Width * 0.3f);
        return [new Point(Math.Clamp(tail.X, box.X + pad, box.Right - pad), tail.Y < middle ? box.Y : box.Bottom), tail];
    }

    public static bool Hit(Point p, Rect box, Point tail, float tolerance) =>
        Geometry.Distance(p, tail) <= MathF.Max(8, tolerance + 3) || Points(box, tail) is { Length: > 1 } line && Geometry.DistanceToPolyline(p, line) <= MathF.Max(6, tolerance);

    /// <summary>Where the end goes when a finished text gets a line: down to the left, or where there is room for it.</summary>
    public static Point Suggest(Rect box, Rect limit)
    {
        float x = box.X - 36 >= limit.X ? box.X - 36 : box.Right + 36, y = box.Bottom + 36 <= limit.Bottom ? box.Bottom + 36 : box.Y - 36;
        return Geometry.Clamp(new Point(x, y), limit);
    }
}
