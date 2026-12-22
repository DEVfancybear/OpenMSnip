using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>
/// Draws marks for both the live overlay and the exported image, so what is shown is what is saved.
/// Coordinates are logical points of the captured display; the source bitmap is in physical pixels.
/// </summary>
public sealed class AnnotationRenderer(Bitmap source, float scale) : IDisposable
{
    readonly record struct EffectKey(PixelRect Region, int Size, bool Blur);
    readonly Dictionary<EffectKey, Bitmap> _effects = [];
    readonly Queue<EffectKey> _order = new();

    public Bitmap Source => source;
    public float Scale => scale;

    public void Draw(DrawingContext dc, IEnumerable<Annotation> items, Rect area)
    {
        var list = items as IReadOnlyList<Annotation> ?? [.. items];
        dc.Save();
        dc.ClipRect(area);
        var lights = list.Where(a => a.Tool == ToolKind.Spotlight && !a.IsTrivial).ToList();
        if (lights.Count > 0) DrawSpotlightMask(dc, area, lights);
        foreach (var item in list) DrawOne(dc, item);
        dc.Restore();
    }

    static float SpotRadius(Rect r) => MathF.Min(6, MathF.Min(r.Width, r.Height) * 0.2f);

    static void DrawSpotlightMask(DrawingContext dc, Rect area, List<Annotation> lights)
    {
        // Cut each light out of one dimmed layer, so overlapping lights stay fully lit.
        dc.PushLayer(new LayerOptions(1, BlendMode.SrcOver, area));
        dc.FillRect(area, Color.Black.WithAlpha(0.48f));
        foreach (var light in lights) dc.FillRoundRect(new RoundRect(light.Box, SpotRadius(light.Box)), new Paint(Color.Black, BlendMode.DstOut));
        dc.PopLayer();
    }

    public void DrawOne(DrawingContext dc, Annotation a)
    {
        var style = a.Style;
        var color = style.Color;
        var stroke = new Stroke(style.LineWidth, StrokeCap.Round, StrokeJoin.Round);
        switch (a.Tool)
        {
            case ToolKind.Rect: dc.StrokeRoundRect(new RoundRect(a.Box, 3), color, stroke); break;
            case ToolKind.Ellipse: dc.StrokePath(VectorPath.FromEllipse(a.Box), color, stroke); break;
            case ToolKind.Line: dc.DrawLine(a.Start, a.End, color, stroke); break;
            case ToolKind.Arrow: DrawArrow(dc, a.Start, a.End, color, style.LineWidth); break;
            case ToolKind.Pen: DrawStroke(dc, a.Points.AsSpan(), color, stroke); break;
            case ToolKind.Highlighter: DrawHighlighter(dc, a); break;
            case ToolKind.Step: DrawStep(dc, a); break;
            case ToolKind.Mosaic: DrawEffect(dc, a.Box, style.BlockSize, blur: false); break;
            case ToolKind.Blur: DrawEffect(dc, a.Box, style.BlockSize, blur: true); break;
            case ToolKind.Spotlight: dc.StrokeRoundRect(new RoundRect(a.Box, SpotRadius(a.Box)), Color.White.WithAlpha(0.85f), new Stroke(1.5f)); break;
            case ToolKind.Text: DrawText(dc, a); break;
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

    void DrawHighlighter(DrawingContext dc, Annotation a)
    {
        if (a.Points.Length < 2) return;
        var mid = a.Points[a.Points.Length / 2];
        // Multiply keeps dark text crisp on light pages; on dark pages it would be invisible.
        bool light = source.Sample((int)MathF.Round(mid.X * scale), (int)MathF.Round(mid.Y * scale)).Luma > 135;
        dc.PushLayer(light ? new LayerOptions(0.42f, BlendMode.Multiply, a.Bounds) : new LayerOptions(0.38f, BlendMode.SrcOver, a.Bounds));
        DrawStroke(dc, a.Points.AsSpan(), a.Style.Color.WithAlpha(1), new Stroke(a.Style.HighlighterWidth, StrokeCap.Round, StrokeJoin.Round));
        dc.PopLayer();
    }

    static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) * 255;

    static void DrawStep(DrawingContext dc, Annotation a)
    {
        float r = a.Style.StepRadius;
        var color = a.Style.Color;
        bool light = Luma(color) > 200;
        var badge = new Rect(a.Start.X - r, a.Start.Y - r, r * 2, r * 2);
        dc.DrawBoxShadow(new RoundRect(badge, r), new BoxShadow(0, 1.5f, 3.5f, 0, Color.Black.WithAlpha(0.34f)));
        if (a.HasTail && Geometry.Distance(a.Start, a.End) is var d && d > r + 5)
        {
            var from = new Point(a.Start.X + (a.End.X - a.Start.X) / d * (r - 1), a.Start.Y + (a.End.Y - a.Start.Y) / d * (r - 1));
            DrawArrow(dc, from, a.End, color, MathF.Max(2.5f, a.Style.LineWidth));
        }
        dc.FillCircle(a.Start, r, color);
        dc.StrokePath(VectorPath.FromEllipse(badge.Inflate(-0.5f)), light ? new Color(0.12f, 0.14f, 0.18f, 0.35f) : Color.White.WithAlpha(0.94f), new Stroke(1.8f));
        float font = MathF.Max(11, r * (a.Number >= 100 ? 0.82f : a.Number >= 10 ? 0.94f : 1.08f));
        var label = TextRendering.Layout(Math.Max(1, a.Number).ToString(), font, light ? new Color(0.11f, 0.12f, 0.15f) : Color.White, bold: true);
        label.Paint(dc, new Point(a.Start.X - label.Width / 2, a.Start.Y - label.Height / 2));
    }

    static void DrawText(DrawingContext dc, Annotation a)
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
            DrawWatermark(dc, options.Watermark, area, source.IsDark(region));
            dc.Restore();
        });
    }

    public static PixelRect ToPixels(Rect r, float scale)
    {
        int x0 = (int)MathF.Round(r.X * scale), y0 = (int)MathF.Round(r.Y * scale);
        return new PixelRect(x0, y0, Math.Max(1, (int)MathF.Round(r.Right * scale) - x0), Math.Max(1, (int)MathF.Round(r.Bottom * scale) - y0));
    }

    public static void DrawWatermark(DrawingContext dc, WatermarkConfig config, Rect area, bool darkBackground)
    {
        if (config.Style == WatermarkStyle.None || area.IsEmpty) return;
        float font = Math.Clamp(MathF.Min(area.Width, area.Height) * 0.035f, 11, 26) * Math.Clamp(config.SizeScale, 0.32f, 5.8f);
        float opacity = Math.Clamp(config.Opacity, 0.15f, 1);
        var ink = darkBackground ? Color.White : new Color(0.08f, 0.1f, 0.14f);
        if (config.Style == WatermarkStyle.Corner)
        {
            var text = TextRendering.Layout(config.ResolvedText(), font, ink.WithAlpha(opacity), bold: true);
            float margin = MathF.Max(8, font * 0.8f);
            text.Paint(dc, new Point(area.Right - text.Width - margin, area.Bottom - text.Height - margin));
            return;
        }
        var tile = TextRendering.Layout(config.ResolvedText(), font, ink.WithAlpha(opacity * 0.35f), bold: true);
        float stepX = tile.Width + font * 4, stepY = tile.Height + font * 4, reach = Geometry.Hypot(area.Width, area.Height) / 2;
        dc.Save();
        dc.ClipRect(area);
        dc.Translate(area.Center.X, area.Center.Y);
        dc.Transform(System.Numerics.Matrix3x2.CreateRotation(-MathF.PI / 7));
        int row = 0;
        for (float y = -reach; y < reach; y += stepY, row++)
            for (float x = -reach - (row % 2) * stepX / 2; x < reach; x += stepX) tile.Paint(dc, new Point(x, y));
        dc.Restore();
    }
}
