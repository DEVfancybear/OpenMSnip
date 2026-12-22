using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Capture;

public sealed partial class CaptureView
{
    static readonly Color s_accent = Color.Parse("#3b82f6"), s_panel = Color.Parse("#1d2027f2");

    void Paint(DrawingSurfacePaintContext context)
    {
        var dc = context.DrawingContext;
        dc.DrawImage(_shot, Bounds, ImageSampling.Nearest);
        if (!_drawn) { _drawn = true; _session.Drawn(); }
        if (_selection is { } selection) PaintSelection(dc, selection); else PaintHover(dc);
        if (_caliper && _hasMouse) PaintCaliper(dc);
        if (ShowsMagnifier) PaintMagnifier(dc);
    }

    static void Dim(DrawingContext dc, Rect full, Rect hole, float radius, float alpha)
    {
        var path = new PathBuilder { FillRule = FillRule.EvenOdd }.AddRect(full);
        if (radius > 0.5f) path.AddRoundRect(new RoundRect(hole, radius)); else path.AddRect(hole);
        dc.FillPath(path.ToPath(), Color.Black.WithAlpha(alpha));
    }

    void PaintSelection(DrawingContext dc, Rect s)
    {
        float radius = CornerRadius;
        if (_backdrop != BackdropStyle.None && _drag == Drag.None) PaintBackdropPreview(dc, s, ref radius);
        else Dim(dc, Bounds, s, radius, 0.46f);
        _ink.Paint(dc, _renderer, s);
        PaintTranslation(dc, s, radius);
        if (_watermark != WatermarkStyle.None)
            AnnotationRenderer.DrawWatermark(dc, Options.Watermark, s, _shot.IsDark(AnnotationRenderer.ToPixels(s, _display.Scale)));
        dc.StrokeRoundRect(new RoundRect(s.Inflate(0.5f), radius), s_accent, new Stroke(1.5f));
        if (_ink.Tool is null && _session.Immediate is null && _translation is null)
            foreach (var handle in Geometry.AllHandles)
            {
                var p = Geometry.HandlePoint(handle, s);
                dc.FillCircle(p, 4.6f, Color.White);
                dc.FillCircle(p, 3.4f, s_accent);
            }
        var px = AnnotationRenderer.ToPixels(s, _display.Scale);
        var label = TextRendering.Layout($"{px.Width} × {px.Height}", 12, Color.White, bold: true);
        float y = s.Y >= 28 ? s.Y - 26 : s.Y + 6;
        Pill(dc, new Point(MathF.Max(4, s.X), y), label);
    }

    static void Pill(DrawingContext dc, Point p, AwAUI.Text.TextLayout text)
    {
        dc.FillRoundRect(new RoundRect(new Rect(p.X, p.Y, text.Width + 14, 21), 5), s_panel);
        text.Paint(dc, new Point(p.X + 7, p.Y + (21 - text.Height) / 2));
    }

    /// <summary>The gradient is shown around the region at its real padding, over the dimmed screen.</summary>
    void PaintBackdropPreview(DrawingContext dc, Rect s, ref float radius)
    {
        if (radius <= 0.5f) radius = 12;
        float pad = Backdrops.Padding(s.Size), w = s.Width + pad * 2, h = s.Height + pad * 2;
        if (Config.BackdropAspect.Ratio() is { } ratio) { if (w / h < ratio) w = h * ratio; else h = w / ratio; }
        var frame = new Rect(s.Center.X - w / 2, s.Center.Y - h / 2, w, h);
        Dim(dc, Bounds, s, radius, 0.46f);
        var stops = _backdrop.Stops();
        var ring = new PathBuilder { FillRule = FillRule.EvenOdd }.AddRect(frame).AddRoundRect(new RoundRect(s, radius));
        dc.FillPath(ring.ToPath(), new LinearGradientBrush(frame.TopLeft, frame.BottomRight, [.. stops.Select((c, i) => new GradientStop(i / (float)(stops.Length - 1), c))]));
    }

    void PaintHover(DrawingContext dc)
    {
        if (!_hasMouse) { dc.FillRect(Bounds, Color.Black.WithAlpha(0.46f)); return; }
        if (HoverRect is { } hover)
        {
            Dim(dc, Bounds, hover, 0, 0.38f);
            dc.StrokeRect(hover.Inflate(-1), s_accent, new Stroke(2));
            var px = AnnotationRenderer.ToPixels(hover, _display.Scale);
            Pill(dc, new Point(MathF.Max(4, hover.X + 4), hover.Y >= 28 ? hover.Y - 25 : hover.Y + 6), TextRendering.Layout($"{px.Width} × {px.Height}", 12, Color.White, bold: true));
        }
        else dc.FillRect(Bounds, Color.Black.WithAlpha(0.3f));
        if (_drag != Drag.None || HoverRect is not null) return;
        var line = Color.White.WithAlpha(0.65f);
        dc.FillRect(new Rect(_mouse.X, 0, 1 / _display.Scale, Bounds.Height), line);
        dc.FillRect(new Rect(0, _mouse.Y, Bounds.Width, 1 / _display.Scale), line);
    }

    bool ShowsMagnifier => _hasMouse && (_eyedropper || _magnifierForced
        || (_magnifier && _ink.Tool is null && !_ink.IsDragging && (_selection is null || _drag is Drag.Create or Drag.Resize)));

    void PaintMagnifier(DrawingContext dc)
    {
        const int cells = 17, rows = 11;
        const float cell = 9, width = cells * cell, view = rows * cell, info = 46;
        var (cx, cy) = MousePixel;
        float x = _mouse.X + 18, y = _mouse.Y + 22;
        if (x + width > Bounds.Width - 6) x = _mouse.X - 18 - width;
        if (y + view + info > Bounds.Height - 6) y = _mouse.Y - 22 - view - info;
        x = Math.Clamp(x, 6, Bounds.Width - width - 6);
        y = Math.Clamp(y, 6, Bounds.Height - view - info - 6);
        var card = new RoundRect(new Rect(x, y, width, view + info), 9);
        dc.DrawBoxShadow(card, new BoxShadow(0, 4, 14, 0, Color.Black.WithAlpha(0.5f)));
        dc.Save();
        dc.ClipRoundRect(card);
        dc.FillRect(card.Rect, s_panel);
        // Whole pixels only: the source window is cut at the screen edge and its target is moved by the same amount.
        int sx = cx - cells / 2, sy = cy - rows / 2;
        int x0 = Math.Max(0, sx), y0 = Math.Max(0, sy), x1 = Math.Min(_shot.Width, sx + cells), y1 = Math.Min(_shot.Height, sy + rows);
        dc.DrawImage(_shot, new Rect(x0, y0, x1 - x0, y1 - y0), new Rect(x + (x0 - sx) * cell, y + (y0 - sy) * cell, (x1 - x0) * cell, (y1 - y0) * cell), ImageSampling.Nearest);
        var center = new Rect(x + cells / 2 * cell, y + rows / 2 * cell, cell, cell);
        var guide = s_accent.WithAlpha(0.35f);
        dc.FillRect(new Rect(x, center.Y, center.X - x, cell), guide);
        dc.FillRect(new Rect(center.Right, center.Y, x + width - center.Right, cell), guide);
        dc.FillRect(new Rect(center.X, y, cell, center.Y - y), guide);
        dc.FillRect(new Rect(center.X, center.Bottom, cell, y + view - center.Bottom), guide);
        dc.StrokeRect(center, Color.White, new Stroke(1.2f));
        var color = MouseColor;
        var (px, py) = Coordinates;
        dc.FillRoundRect(new RoundRect(new Rect(x + 8, y + view + 8, 12, 12), 3), color.ToColor());
        TextRendering.Layout(color.Format(_format), 11.5f, Color.White, bold: true).Paint(dc, new Point(x + 26, y + view + 5));
        TextRendering.Layout($"{(_relative ? "Δ " : "")}{px}, {py}", 11, Color.Parse("#a9b1c2")).Paint(dc, new Point(x + 8, y + view + 25));
        dc.Restore();
        dc.StrokeRoundRect(card, Color.White.WithAlpha(0.25f), new Stroke(1));
    }

    void PaintCaliper(DrawingContext dc)
    {
        var (x, y) = MousePixel;
        var c = Caliper.Measure(_shot, x, y);
        float s = _display.Scale;
        var color = Color.Parse("#ff3b6b");
        float my = (c.Y + 0.5f) / s, mx = (c.X + 0.5f) / s, left = c.Left / s, right = (c.Right + 1) / s, top = c.Top / s, bottom = (c.Bottom + 1) / s;
        var pen = new Stroke(1.2f);
        dc.DrawLine(new Point(left, my), new Point(right, my), color, pen);
        dc.DrawLine(new Point(mx, top), new Point(mx, bottom), color, pen);
        foreach (float vx in (ReadOnlySpan<float>)[left, right]) dc.DrawLine(new Point(vx, my - 5), new Point(vx, my + 5), color, pen);
        foreach (float vy in (ReadOnlySpan<float>)[top, bottom]) dc.DrawLine(new Point(mx - 5, vy), new Point(mx + 5, vy), color, pen);
        Pill(dc, new Point(mx + 12, my - 30), TextRendering.Layout($"{c.WidthPx} × {c.HeightPx} px", 12, Color.White, bold: true));
    }
}
