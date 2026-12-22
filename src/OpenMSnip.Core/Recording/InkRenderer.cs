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
            foreach (var m in marks) if (m.Shape.Tool == ToolKind.Spotlight) dc.FillRoundRect(Light(m.Shape.Box), new Paint(Color.Black, BlendMode.DstOut));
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
        switch (a.Tool)
        {
            case ToolKind.Pen when a.Points.Length > 1:
                var path = Smooth(a.Points.AsSpan());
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
            case ToolKind.Highlighter when a.Points.Length > 1:
                float wide = MathF.Max(12, w * 4);
                dc.PushLayer(new LayerOptions(0.36f, BlendMode.SrcOver, Geometry.Bounds(a.Points, wide)));
                dc.StrokePath(Smooth(a.Points.AsSpan()), color, Line(wide));
                dc.PopLayer();
                break;
            case ToolKind.Arrow:
                DrawArrow(dc, a.Start, a.End, color, w);
                break;
            case ToolKind.Rect:
                var box = new RoundRect(a.Box, MathF.Min(4, MathF.Min(a.Box.Width, a.Box.Height) * 0.2f));
                dc.StrokeRoundRect(box, Halo(color), new Stroke(w + 2.2f));
                dc.StrokeRoundRect(box, color, new Stroke(w));
                break;
            case ToolKind.Ellipse:
                dc.StrokePath(VectorPath.FromEllipse(a.Box), Halo(color), new Stroke(w + 2.2f));
                dc.StrokePath(VectorPath.FromEllipse(a.Box), color, new Stroke(w));
                break;
            case ToolKind.Step:
                float r = StepRadius(w);
                if (a.HasTail && Geometry.Distance(a.Start, a.End) is var d && d > r + 5)
                    DrawArrow(dc, new Point(a.Start.X + (a.End.X - a.Start.X) / d * (r - 1), a.Start.Y + (a.End.Y - a.Start.Y) / d * (r - 1)), a.End, color, w);
                dc.FillCircle(a.Start, r + 1, Color.Black.WithAlpha(0.3f));
                dc.FillCircle(a.Start, r, color);
                dc.StrokePath(VectorPath.FromEllipse(new Rect(a.Start.X - r + 0.9f, a.Start.Y - r + 0.9f, r * 2 - 1.8f, r * 2 - 1.8f)), IsLight(color) ? new Color(0.12f, 0.14f, 0.18f, 0.5f) : Color.White, new Stroke(1.8f));
                var number = TextRendering.Layout(a.Number.ToString(CultureInfo.InvariantCulture), r * (a.Number >= 10 ? 0.98f : 1.15f), Ink(color), bold: true);
                number.Paint(dc, new Point(a.Start.X - number.Width / 2, a.Start.Y - number.Height / 2));
                break;
            case ToolKind.Text:
                var capsule = new RoundRect(a.Box, MathF.Min(10, a.Box.Height * 0.44f));
                dc.FillRoundRect(capsule, color.WithAlpha(0.94f));
                dc.StrokeRoundRect(capsule, IsLight(color) ? new Color(0.1f, 0.12f, 0.16f, 0.25f) : Color.White.WithAlpha(0.35f), new Stroke(1));
                var text = TextRendering.Layout(a.Text, a.Style.FontSize, Ink(color), bold: true, maxWidth: 2000);
                text.Paint(dc, new Point(a.Box.X + (a.Box.Width - text.Width) / 2, a.Box.Y + (a.Box.Height - text.Height) / 2));
                break;
            case ToolKind.Spotlight:
                dc.StrokeRoundRect(Light(a.Box), Color.White.WithAlpha(0.88f), new Stroke(1.6f));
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
