using System.Collections.Immutable;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>
/// Lines and arrows that bend through points. The curve is a centripetal Catmull-Rom spline: it goes exactly through every point
/// and has no loops. It is handled as many short straight pieces, so that it can be measured and shortened easily.
/// </summary>
public static class Curve
{
    public const int MaxAnchors = 8;
    /// <summary>A shorter piece has no room for one more point.</summary>
    public const float MinInsert = 24;

    static Point Mix(Point a, Point b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    /// <summary>One point between b and c, where a and d are the points before and after them.</summary>
    static Point At(Point a, Point b, Point c, Point d, float t)
    {
        float before = Pace(a, b), own = Pace(b, c), after = Pace(c, d);
        float Axis(float a, float b, float c, float d)
        {
            float m1 = own * ((b - a) / before - (c - a) / (before + own) + (c - b) / own), m2 = own * ((c - b) / own - (d - b) / (own + after) + (d - c) / after);
            float c1 = b + m1 / 3, c2 = c - m2 / 3, u = 1 - t;
            return u * u * u * b + 3 * u * u * t * c1 + 3 * u * t * t * c2 + t * t * t * c;
        }
        return new Point(Axis(a.X, b.X, c.X, d.X), Axis(a.Y, b.Y, c.Y, d.Y));
        static float Pace(Point a, Point b) => MathF.Max(1e-3f, MathF.Sqrt(Geometry.Distance(a, b)));
    }

    /// <summary>The point in the middle of each piece where another anchor can be put in, with the length of that piece.</summary>
    public static IEnumerable<(Point Middle, float Length)> Middles(Annotation.Line line)
    {
        Point[] points = [line.Start, .. line.Anchors, line.End];
        for (int i = 0; i + 1 < points.Length; i++) yield return (Between(points, i, 0.5f), Geometry.Distance(points[i], points[i + 1]));
    }

    static Point Between(Point[] points, int i, float t)
    {
        var (b, c) = (points[i], points[i + 1]);
        // Before the first and after the last point the line would go straight on.
        return points.Length == 2 ? Mix(b, c, t) : At(i > 0 ? points[i - 1] : Mix(c, b, 2), b, c, i + 2 < points.Length ? points[i + 2] : Mix(b, c, 2), t);
    }

    /// <summary>The way of a line from start to end. A straight one has only these two points.</summary>
    public static Point[] Path(Annotation.Line line)
    {
        if (line.Anchors.IsEmpty) return [line.Start, line.End];
        Point[] points = [line.Start, .. line.Anchors, line.End];
        List<Point> path = [line.Start];
        for (int i = 0; i + 1 < points.Length; i++)
        {
            int steps = (int)Math.Clamp(Geometry.Distance(points[i], points[i + 1]) / 4, 16, 64);
            for (int s = 1; s <= steps; s++) path.Add(Between(points, i, s / (float)steps));
        }
        return [.. path];
    }

    public static float Length(ReadOnlySpan<Point> path)
    {
        float sum = 0;
        for (int i = 0; i + 1 < path.Length; i++) sum += Geometry.Distance(path[i], path[i + 1]);
        return sum;
    }

    /// <summary>The path without some length at both ends. Empty when nothing is left.</summary>
    public static Point[] Trim(ReadOnlySpan<Point> path, float start, float end)
    {
        float to = Length(path) - MathF.Max(0, end), from = MathF.Max(0, start), at = 0;
        if (to <= from + 0.5f) return [];
        List<Point> kept = [];
        for (int i = 0; i + 1 < path.Length; i++)
        {
            float length = Geometry.Distance(path[i], path[i + 1]), next = at + length;
            if (length > 1e-5f && next > from && at < to)
            {
                if (kept.Count == 0) kept.Add(Mix(path[i], path[i + 1], MathF.Max(0, from - at) / length));
                kept.Add(next <= to ? path[i + 1] : Mix(path[i], path[i + 1], (to - at) / length));
            }
            at = next;
        }
        return kept.Count < 2 ? [] : [.. kept];
    }

    /// <summary>The point at a distance from the end, measured along the path.</summary>
    public static Point FromEnd(ReadOnlySpan<Point> path, float distance)
    {
        for (int i = path.Length - 1; i > 0; i--)
        {
            float length = Geometry.Distance(path[i], path[i - 1]);
            if (length >= distance && length > 1e-5f) return Mix(path[i], path[i - 1], distance / length);
            distance -= length;
        }
        return path[0];
    }

    public static VectorPath ToPath(ReadOnlySpan<Point> points)
    {
        var path = new PathBuilder().MoveTo(points[0]);
        foreach (var p in points[1..]) path.LineTo(p);
        return path.ToPath();
    }

    /// <summary>Round caps make every dash longer, so the gaps grow with the width too.</summary>
    public static float[] Dashes(float width) => [MathF.Max(5.5f, width * 2.1f), MathF.Max(7.5f, width * 2.6f)];
}

/// <summary>The parts of an arrow: a shaft that is stroked, and heads that are filled or stroked.</summary>
public sealed record ArrowShape(Point[] Shaft, StrokeCap Cap, VectorPath? Filled, VectorPath? Stroked)
{
    /// <summary>Null when the arrow is too short to be seen.</summary>
    public static ArrowShape? Of(ReadOnlySpan<Point> path, ArrowStyle style, float width, bool dashed)
    {
        float total = Curve.Length(path);
        if (total < 1) return null;
        float depth = MathF.Max(1, width * 0.4f);
        switch (style)
        {
            case ArrowStyle.Tapered:
                float head = MathF.Min(total * 0.88f, MathF.Max(13, width * 4.4f));
                return !dashed && Taper(path, head, width) is { } whole ? new([], StrokeCap.Round, whole, null)
                    : new(Curve.Trim(path, 0, head * 0.65f), StrokeCap.Round, new Tip(path, head).Fill(0.44f, 0.72f), null);
            case ArrowStyle.Open:
                head = MathF.Min(total * 0.85f, MathF.Max(11, width * 3.8f));
                return new(Curve.Trim(path, 0, MathF.Min(total * 0.25f, width * 0.35f)), StrokeCap.Round, null, new Tip(path, head).Open(0.56f));
            case ArrowStyle.Double:
                head = MathF.Min(total * 0.44f, MathF.Max(12, width * 4));
                float inside = head - MathF.Min(head * 0.5f, depth);
                Point[] back = [.. path];
                Array.Reverse(back);
                return new(Curve.Trim(path, inside, inside), StrokeCap.Butt, new PathBuilder().AddPath(new Tip(path, head).Fill(0.46f)).AddPath(new Tip(back, head).Fill(0.46f)).ToPath(), null);
            case ArrowStyle.Classic:
            default:
                head = MathF.Min(total, MathF.Max(12, width * 4.2f));
                return new(Curve.Trim(path, 0, head - MathF.Min(head * 0.5f, depth)), StrokeCap.Butt, new Tip(path, head).Fill(0.46f), null);
        }
    }

    /// <summary>A head at the end of a path. It looks along the last piece of the path that it covers, so that it sits straight on a curve.</summary>
    readonly struct Tip
    {
        readonly Point _end;
        readonly float _x, _y, _length;

        public Tip(ReadOnlySpan<Point> path, float length)
        {
            (_end, _length) = (path[^1], length);
            var from = Curve.FromEnd(path, length);
            float d = MathF.Max(1e-4f, Geometry.Distance(from, _end));
            (_x, _y) = ((_end.X - from.X) / d, (_end.Y - from.Y) / d);
        }

        /// <summary>A place behind the end and beside the axis, as parts of the length.</summary>
        public Point At(float back, float side) => new(_end.X - (_x * back + _y * side) * _length, _end.Y - (_y * back - _x * side) * _length);

        public VectorPath Fill(float wing, float notch = 1) => new PathBuilder().MoveTo(_end).LineTo(At(1, wing)).LineTo(At(notch, 0)).LineTo(At(1, -wing)).Close().ToPath();
        public VectorPath Open(float wing) => new PathBuilder().MoveTo(At(1, wing)).LineTo(_end).LineTo(At(1, -wing)).ToPath();
    }

    /// <summary>One outline that grows from a thin tail to a head with a notch.</summary>
    static VectorPath? Taper(ReadOnlySpan<Point> path, float head, float width)
    {
        var tip = new Tip(path, head);
        var shaft = Curve.Trim(path, 0, head * 0.72f);
        float length = Curve.Length(shaft);
        if (length < 1.5f) return tip.Fill(0.44f, 0.72f);
        float tail = MathF.Max(0.85f, width * 0.24f), neck = MathF.Min(head * 0.44f * 0.58f, MathF.Max(1.9f, width * 0.62f));
        // A straight shaft needs points in between as well, because its width does not grow evenly.
        if (shaft.Length == 2) { var (a, b) = (shaft[0], shaft[1]); shaft = [.. Enumerable.Range(0, 13).Select(i => new Point(a.X + (b.X - a.X) * i / 12, a.Y + (b.Y - a.Y) * i / 12))]; }
        var left = new Point[shaft.Length];
        var right = new Point[shaft.Length];
        float at = 0;
        for (int i = 0; i < shaft.Length; i++)
        {
            if (i > 0) at += Geometry.Distance(shaft[i - 1], shaft[i]);
            Point p = shaft[i], before = shaft[Math.Max(0, i - 1)], after = shaft[Math.Min(shaft.Length - 1, i + 1)];
            float half = tail + (neck - tail) * MathF.Pow(Math.Clamp(at / length, 0, 1), 0.85f), d = MathF.Max(1e-5f, Geometry.Distance(before, after));
            float nx = -(after.Y - before.Y) / d * half, ny = (after.X - before.X) / d * half;
            (left[i], right[i]) = (new Point(p.X - nx, p.Y - ny), new Point(p.X + nx, p.Y + ny));
        }
        var outline = new PathBuilder().MoveTo(left[0]);
        foreach (var p in left.AsSpan(1)) outline.LineTo(p);
        outline.LineTo(tip.At(1, -0.44f)).LineTo(path[^1]).LineTo(tip.At(1, 0.44f));
        for (int i = right.Length - 1; i >= 0; i--) outline.LineTo(right[i]);
        float first = MathF.Max(1e-4f, Geometry.Distance(shaft[0], shaft[1])), round = tail * 1.15f / first;
        outline.QuadTo(new Point(shaft[0].X + (shaft[0].X - shaft[1].X) * round, shaft[0].Y + (shaft[0].Y - shaft[1].Y) * round), left[0]);
        return outline.Close().ToPath();
    }
}
