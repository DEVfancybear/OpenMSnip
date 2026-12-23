using System.Globalization;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>
/// Draws the marks of a recording. The content below is unknown and moves, so every mark has an outline that keeps it
/// readable on light and on dark pictures. A fading pen looks like the light of a laser pointer.
/// </summary>
public static class InkRenderer
{
    static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) * 255;
    static bool IsLight(Color c) => Luma(c) > 195;
    static Color Halo(Color c) => IsLight(c) ? new Color(0.08f, 0.10f, 0.14f, 0.52f) : Color.White.WithAlpha(0.68f);
    static Color Ink(Color c) => IsLight(c) ? new Color(0.10f, 0.11f, 0.14f) : Color.White;

    public static float StepRadius(float width) => MathF.Max(12, 9.5f + width * 1.3f);
    public static float FontSize(float width) => MathF.Max(13, 12 + width * 1.4f);

    public static void Draw(DrawingContext dc, Rect area, IReadOnlyList<InkMark> marks, long now)
    {
        dc.Save();
        dc.ClipRect(area);
        float dim = 0;
        foreach (var m in marks) if (m.Shape.Tool == ToolKind.Spotlight) dim = MathF.Max(dim, RecordingInk.Opacity(m, now));
        if (dim > 0)
        {
            // Lights are cut out of one dark layer, so overlapping ones stay fully lit.
            dc.PushLayer(new LayerOptions(1, BlendMode.SrcOver, area));
            dc.FillRect(area, Color.Black.WithAlpha(0.48f * dim));
            foreach (var m in marks) if (m.Shape is Annotation.Shape { Kind: ToolKind.Spotlight } s) dc.FillRoundRect(Light(s.Box), new Paint(Color.Black, BlendMode.DstOut));
            dc.PopLayer();
        }
        foreach (var m in marks)
        {
            float opacity = RecordingInk.Opacity(m, now);
            if (opacity <= 0) continue;
            if (opacity < 1) dc.PushLayer(new LayerOptions(opacity, BlendMode.SrcOver, area));
            Draw(dc, m.Shape, m.Fades);
            if (opacity < 1) dc.PopLayer();
        }
        dc.Restore();
    }

    static RoundRect Light(Rect r) => new(r, MathF.Min(8, MathF.Min(r.Width, r.Height) * 0.2f));
    static Stroke Line(float width) => new(width, StrokeCap.Round, StrokeJoin.Round);

    static void Draw(DrawingContext dc, Annotation a, bool laser)
    {
        var color = a.Style.Color;
        float w = a.Style.LineWidth;
        switch (a)
        {
            case Annotation.Freehand { Points.Length: < 2 }: break;
            case Annotation.Freehand { Kind: ToolKind.Pen } f:
                var path = Smooth(f.Points.AsSpan());
                if (laser)
                {
                    dc.StrokePath(path, color.WithAlpha(0.28f), Line(w * 2.5f));
                    dc.StrokePath(path, color, Line(w * 1.15f));
                    dc.StrokePath(path, Color.White.WithAlpha(0.78f), Line(w * 0.42f));
                    break;
                }
                dc.StrokePath(path, Halo(color), Line(w + 2.4f));
                dc.StrokePath(path, color, Line(w));
                break;
            case Annotation.Freehand f:
                float wide = MathF.Max(12, w * 4);
                dc.PushLayer(new LayerOptions(0.36f, BlendMode.SrcOver, Geometry.Bounds(f.Points.AsSpan(), wide)));
                dc.StrokePath(Smooth(f.Points.AsSpan()), color, Line(wide));
                dc.PopLayer();
                break;
            case Annotation.Line l:
                DrawArrow(dc, l.Start, l.End, color, w);
                break;
            case Annotation.Shape { Kind: ToolKind.Rect } s:
                var box = new RoundRect(s.Box, MathF.Min(4, MathF.Min(s.Box.Width, s.Box.Height) * 0.2f));
                dc.StrokeRoundRect(box, Halo(color), new Stroke(w + 2.2f));
                dc.StrokeRoundRect(box, color, new Stroke(w));
                break;
            case Annotation.Shape { Kind: ToolKind.Ellipse } s:
                dc.StrokePath(VectorPath.FromEllipse(s.Box), Halo(color), new Stroke(w + 2.2f));
                dc.StrokePath(VectorPath.FromEllipse(s.Box), color, new Stroke(w));
                break;
            case Annotation.Step { Center: var at } s:
                float r = StepRadius(w);
                if (s.Tail is { } tail && Geometry.Distance(at, tail) is var d && d > r + 5)
                    DrawArrow(dc, new Point(at.X + (tail.X - at.X) / d * (r - 1), at.Y + (tail.Y - at.Y) / d * (r - 1)), tail, color, w);
                dc.FillCircle(at, r + 1, Color.Black.WithAlpha(0.3f));
                dc.FillCircle(at, r, color);
                dc.StrokePath(VectorPath.FromEllipse(new Rect(at.X - r + 0.9f, at.Y - r + 0.9f, r * 2 - 1.8f, r * 2 - 1.8f)), IsLight(color) ? new Color(0.12f, 0.14f, 0.18f, 0.5f) : Color.White, new Stroke(1.8f));
                var number = TextRendering.Layout(s.Number.ToString(CultureInfo.InvariantCulture), r * (s.Number >= 10 ? 0.98f : 1.15f), Ink(color), bold: true);
                number.Paint(dc, new Point(at.X - number.Width / 2, at.Y - number.Height / 2));
                break;
            case Annotation.Label l:
                var capsule = new RoundRect(l.Box, MathF.Min(10, l.Box.Height * 0.44f));
                dc.FillRoundRect(capsule, color.WithAlpha(0.94f));
                dc.StrokeRoundRect(capsule, IsLight(color) ? new Color(0.1f, 0.12f, 0.16f, 0.25f) : Color.White.WithAlpha(0.35f), new Stroke(1));
                var text = TextRendering.Layout(l.Text, a.Style.FontSize, Ink(color), bold: true, maxWidth: 2000);
                text.Paint(dc, new Point(l.Box.X + (l.Box.Width - text.Width) / 2, l.Box.Y + (l.Box.Height - text.Height) / 2));
                break;
            case Annotation.Shape s:
                dc.StrokeRoundRect(Light(s.Box), Color.White.WithAlpha(0.88f), new Stroke(1.6f));
                break;
        }
    }

    static void DrawArrow(DrawingContext dc, Point from, Point to, Color color, float width)
    {
        if (!Geometry.TryArrow(from, to, width, out var shaft, out var left, out var right)) return;
        var head = new PathBuilder().MoveTo(to).LineTo(left).LineTo(right).Close().ToPath();
        dc.DrawLine(from, shaft, Halo(color), Line(width + 2.4f));
        dc.StrokePath(head, Halo(color), Line(2.4f));
        dc.DrawLine(from, shaft, color, Line(width));
        dc.FillPath(head, color);
    }

    static VectorPath Smooth(ReadOnlySpan<Point> points)
    {
        var path = new PathBuilder().MoveTo(points[0]);
        for (int i = 1; i < points.Length - 1; i++) path.QuadTo(points[i], new Point((points[i].X + points[i + 1].X) / 2, (points[i].Y + points[i + 1].Y) / 2));
        return path.LineTo(points[^1]).ToPath();
    }
}
