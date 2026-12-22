using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>
/// Draws marks for both the live overlay and the exported image, so what is shown is what is saved.
/// Coordinates are logical points of the captured display; the source bitmap is in physical pixels.
/// </summary>
public sealed partial class AnnotationRenderer(Bitmap source, float scale) : IDisposable
{
    readonly record struct EffectKey(PixelRect Region, int Size, bool Blur);
    readonly Dictionary<EffectKey, Bitmap> _effects = [];
    readonly Queue<EffectKey> _order = new();

    public Bitmap Source => source;
    public float Scale => scale;

    public void Draw(DrawingContext dc, IReadOnlyCollection<Annotation> items, Rect area)
    {
        dc.Save();
        dc.ClipRect(area);
        if (items.Any(IsLight)) DrawSpotlightMask(dc, area, items);
        foreach (var item in items) DrawOne(dc, item);
        dc.Restore();
    }

    static bool IsLight(Annotation a) => a is Annotation.Shape { Kind: ToolKind.Spotlight, IsTrivial: false };

    static float SpotRadius(Rect r) => MathF.Min(6, MathF.Min(r.Width, r.Height) * 0.2f);

    static void DrawSpotlightMask(DrawingContext dc, Rect area, IReadOnlyCollection<Annotation> items)
    {
        // Cut each light out of one dimmed layer, so overlapping lights stay fully lit.
        dc.PushLayer(new LayerOptions(1, BlendMode.SrcOver, area));
        dc.FillRect(area, Color.Black.WithAlpha(0.48f));
        foreach (var item in items) if (item is Annotation.Shape { Box: var box } && IsLight(item)) dc.FillRoundRect(new RoundRect(box, SpotRadius(box)), new Paint(Color.Black, BlendMode.DstOut));
        dc.PopLayer();
    }

    public void DrawOne(DrawingContext dc, Annotation a)
    {
        var style = a.Style;
        var color = style.Color;
        var stroke = new Stroke(style.LineWidth, StrokeCap.Round, StrokeJoin.Round);
        switch (a)
        {
            case Annotation.Shape { Box: var box } shape:
                switch (shape.Kind)
                {
                    case ToolKind.Ellipse: dc.StrokePath(VectorPath.FromEllipse(box), color, stroke); break;
                    case ToolKind.Mosaic or ToolKind.Blur: DrawEffect(dc, box, style.BlockSize, blur: shape.Kind == ToolKind.Blur); break;
                    case ToolKind.Spotlight: dc.StrokeRoundRect(new RoundRect(box, SpotRadius(box)), Color.White.WithAlpha(0.85f), new Stroke(1.5f)); break;
                    default: dc.StrokeRoundRect(new RoundRect(box, 3), color, stroke); break;
                }
                break;
            case Annotation.Line { Kind: ToolKind.Arrow } l: DrawArrow(dc, l.Start, l.End, color, style.LineWidth); break;
            case Annotation.Line l: dc.DrawLine(l.Start, l.End, color, stroke); break;
            case Annotation.Freehand { Kind: ToolKind.Highlighter } f: DrawHighlighter(dc, f); break;
            case Annotation.Freehand f: DrawStroke(dc, f.Points.AsSpan(), color, stroke); break;
            case Annotation.Step s: DrawStep(dc, s); break;
            case Annotation.Label l: DrawText(dc, l); break;
        }
    }

    static void DrawArrow(DrawingContext dc, Point from, Point to, Color color, float width)
    {
        if (!Geometry.TryArrow(from, to, width, out var shaft, out var left, out var right)) return;
        dc.DrawLine(from, shaft, color, new Stroke(width));
        dc.FillPath(new PathBuilder().MoveTo(to).LineTo(left).LineTo(right).Close().ToPath(), color);
    }

    static void DrawStroke(DrawingContext dc, ReadOnlySpan<Point> pts, Color color, Stroke stroke)
    {
        if (pts.Length < 2) return;
        var path = new PathBuilder().MoveTo(pts[0]);
        for (int i = 1; i < pts.Length - 1; i++)
            path.QuadTo(pts[i], new Point((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2));
        dc.StrokePath(path.LineTo(pts[^1]).ToPath(), color, stroke);
    }

    void DrawHighlighter(DrawingContext dc, Annotation.Freehand a)
    {
        if (a.Points.Length < 2) return;
        var mid = a.Points[a.Points.Length / 2];
        // Multiply keeps dark text crisp on light pages; on dark pages it would be invisible.
        bool light = source.Sample((int)MathF.Round(mid.X * scale), (int)MathF.Round(mid.Y * scale)).Luma > 135;
        var area = a.Bounds;
        dc.PushLayer(light ? new LayerOptions(0.42f, BlendMode.Multiply, area) : new LayerOptions(0.38f, BlendMode.SrcOver, area));
        DrawStroke(dc, a.Points.AsSpan(), a.Style.Color.WithAlpha(1), new Stroke(a.Style.HighlighterWidth, StrokeCap.Round, StrokeJoin.Round));
        dc.PopLayer();
    }

    static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) * 255;

    static void DrawStep(DrawingContext dc, Annotation.Step a)
    {
        float r = a.Style.StepRadius;
        var (color, at) = (a.Style.Color, a.Center);
        bool light = Luma(color) > 200;
        var badge = new Rect(at.X - r, at.Y - r, r * 2, r * 2);
        dc.DrawBoxShadow(new RoundRect(badge, r), new BoxShadow(0, 1.5f, 3.5f, 0, Color.Black.WithAlpha(0.34f)));
        if (a.Tail is { } tail && Geometry.Distance(at, tail) is var d && d > r + 5)
        {
            var from = new Point(at.X + (tail.X - at.X) / d * (r - 1), at.Y + (tail.Y - at.Y) / d * (r - 1));
            DrawArrow(dc, from, tail, color, MathF.Max(2.5f, a.Style.LineWidth));
        }
        dc.FillCircle(at, r, color);
        dc.StrokePath(VectorPath.FromEllipse(badge.Inflate(-0.5f)), light ? new Color(0.12f, 0.14f, 0.18f, 0.35f) : Color.White.WithAlpha(0.94f), new Stroke(1.8f));
        float font = MathF.Max(11, r * (a.Number >= 100 ? 0.82f : a.Number >= 10 ? 0.94f : 1.08f));
        var label = TextRendering.Layout(Math.Max(1, a.Number).ToString(), font, light ? new Color(0.11f, 0.12f, 0.15f) : Color.White, bold: true);
        label.Paint(dc, new Point(at.X - label.Width / 2, at.Y - label.Height / 2));
    }

    static void DrawText(DrawingContext dc, Annotation.Label a)
    {
        var style = a.Style;
        if (!style.TextCapsule)
        {
            TextRendering.Layout(a.Text, style.FontSize, style.Color, bold: true, maxWidth: 2000, shadow: true).Paint(dc, a.Box.TopLeft);
            return;
        }
        bool light = Luma(style.Color) > 195;
        var size = TextRendering.MeasureAnnotation(a.Text, style);
        var pill = new Rect(a.Box.X, a.Box.Y, MathF.Max(a.Box.Width, size.Width), MathF.Max(a.Box.Height, size.Height));
        var shape = new RoundRect(pill, MathF.Min(12, pill.Height * 0.42f));
        dc.DrawBoxShadow(shape, new BoxShadow(0, 2, 5, 0, Color.Black.WithAlpha(0.32f)));
        dc.FillRoundRect(shape, style.Color);
        dc.StrokeRoundRect(shape, light ? new Color(0.1f, 0.12f, 0.16f, 0.22f) : Color.White.WithAlpha(0.32f), new Stroke(1.2f));
        var text = TextRendering.Layout(a.Text, style.FontSize, light ? new Color(0.10f, 0.11f, 0.14f) : Color.White, bold: true, maxWidth: 2000);
        text.Paint(dc, new Point(pill.X + (pill.Width - text.Width) / 2, pill.Y + (pill.Height - text.Height) / 2));
    }

    void DrawEffect(DrawingContext dc, Rect box, float blockSize, bool blur)
    {
        var region = Pixels.ClampTo(new PixelRect((int)MathF.Floor(box.X * scale), (int)MathF.Floor(box.Y * scale),
            (int)MathF.Ceiling(box.Width * scale) + 1, (int)MathF.Ceiling(box.Height * scale) + 1), source);
        if (region.Width < 2 || region.Height < 2) return;
        int size = Math.Max(blur ? 6 : 4, (int)MathF.Round(blockSize * scale * (blur ? 1.45f : 1)));
        var key = new EffectKey(region, size, blur);
        if (!_effects.TryGetValue(key, out var patch))
        {
            patch = blur ? source.Blurred(region, size) : source.Mosaic(region, size);
            _effects[key] = patch;
            _order.Enqueue(key);
            // A resize drag makes one patch per frame. Dropped bitmaps may still be referenced by a frame in flight, so the GC frees them.
            if (_order.Count > 32) _effects.Remove(_order.Dequeue());
        }
        dc.Save();
        if (blur) dc.ClipRoundRect(new RoundRect(box, 3)); else dc.ClipRect(box);
        float w = blur ? region.Width : patch.Width * size, h = blur ? region.Height : patch.Height * size;
        dc.DrawImage(patch, new Rect(region.X / scale, region.Y / scale, w / scale, h / scale), blur ? ImageSampling.Linear : ImageSampling.Nearest);
        dc.Restore();
    }

    public void Dispose() { _effects.Clear(); _order.Clear(); }

    // ---- export ----

    /// <summary>Final image of a selection: pixels 1:1, then marks, watermark, rounded corners and backdrop.</summary>
    public static Bitmap Export(Bitmap source, float scale, Rect selection, IReadOnlyList<Annotation> items, ExportOptions options)
    {
        var region = Pixels.ClampTo(ToPixels(selection, scale), source);
        if (items.Count == 0 && options.IsPlain) return source.Crop(region);

        var card = new Size(region.Width / scale, region.Height / scale);
        bool backdrop = options.Backdrop != BackdropStyle.None;
        float radius = options.CornerRadius > 0.5f ? MathF.Min(options.CornerRadius, MathF.Min(card.Width, card.Height) / 2) : backdrop ? 12 : 0;
        int pad = backdrop ? (int)MathF.Round(Backdrops.Padding(card) * scale) : 0;
        int w = region.Width + pad * 2, h = region.Height + pad * 2;
        if (backdrop && options.Aspect.Ratio() is { } ratio)
        {
            if ((float)w / h < ratio) w = (int)MathF.Round(h * ratio); else h = (int)MathF.Round(w / ratio);
        }
        using var renderer = new AnnotationRenderer(source, scale);
        return Pixels.Render(new PixelSize(w, h), scale, dc =>
        {
            float left = (w - region.Width) / 2 / scale, top = (h - region.Height) / 2 / scale;
            var frame = new Rect(left, top, card.Width, card.Height);
            var shape = new RoundRect(frame, radius);
            if (backdrop)
            {
                var stops = options.Backdrop.Stops();
                dc.FillRect(new Rect(0, 0, w / scale, h / scale), new LinearGradientBrush(new Point(0, 0), new Point(w / scale, h / scale),
                    [.. stops.Select((c, i) => new GradientStop(i / (float)(stops.Length - 1), c))]));
                dc.DrawBoxShadow(shape, new BoxShadow(0, 10, 28, 0, Color.Black.WithAlpha(0.38f)));
            }
            dc.Save();
            if (radius > 0.5f) dc.ClipRoundRect(shape); else dc.ClipRect(frame);
            dc.DrawImage(source, new Rect(region.X, region.Y, region.Width, region.Height), frame, ImageSampling.Nearest);
            dc.Translate(left - region.X / scale, top - region.Y / scale);
            var area = new Rect(region.X / scale, region.Y / scale, card.Width, card.Height);
            renderer.Draw(dc, items, area);
            DrawWatermark(dc, options.Watermark, area, source.IsDark(region), radius);
            dc.Restore();
            // A hairline separates a light picture from a light gradient.
            if (backdrop) dc.StrokeRoundRect(shape, Color.White.WithAlpha(0.24f), new Stroke(0.85f));
        });
    }

    public static PixelRect ToPixels(Rect r, float scale)
    {
        int x0 = (int)MathF.Round(r.X * scale), y0 = (int)MathF.Round(r.Y * scale);
        return new PixelRect(x0, y0, Math.Max(1, (int)MathF.Round(r.Right * scale) - x0), Math.Max(1, (int)MathF.Round(r.Bottom * scale) - y0));
    }
}
