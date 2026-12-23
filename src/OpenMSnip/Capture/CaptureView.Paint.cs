using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Capture;

public sealed partial class CaptureView
{
    static readonly Color s_accent = Color.Parse("#3b82f6"), s_panel = Color.Parse("#1d2027f2");

    void Paint(DrawingSurfacePaintContext context)
    {
        var dc = context.DrawingContext;
        dc.DrawImage(_shot, Bounds, ImageSampling.Nearest);
        if (!_drawn) { _drawn = true; _session.Drawn(); }
        if (_selection is { } selection) PaintSelection(dc, selection); else if (!_caliper && _nextClick is null) PaintHover(dc);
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
        if (_backdrop != BackdropStyle.None && _drag is null) PaintBackdropPreview(dc, s, ref radius);
        else Dim(dc, Bounds, s, radius, 0.46f);
        _ink.Paint(dc, _renderer, s);
        PaintTranslation(dc, s, radius);
        if (_watermark != WatermarkStyle.None)
            AnnotationRenderer.DrawWatermark(dc, Options.Watermark, s, _shot.IsDark(AnnotationRenderer.ToPixels(s, _display.Scale)));
        dc.StrokeRoundRect(new RoundRect(s.Inflate(0.5f), radius), s_accent, new Stroke(1.5f));
        if (_session.Immediate is null && _translation is null)
            foreach (var handle in Geometry.AllHandles)
            {
                var p = Geometry.HandlePoint(handle, s);
                dc.FillCircle(p, 4.6f, Color.White);
                dc.FillCircle(p, 3.4f, s_accent);
            }
        PaintCodes(dc);
        Pill(dc, SizeLabel(s).TopLeft, SizeText(s));
    }

    AwAUI.Text.TextLayout SizeText(Rect s)
    {
        var px = AnnotationRenderer.ToPixels(s, _display.Scale);
        string purpose = _session.Immediate is { } mode ? ModeName(mode) + " · " : "", corners = _radiusRatio > 0 && _session.Immediate is null ? " · " + L.T("corners {0}%", (int)MathF.Round(_radiusRatio * 100)) : "";
        return TextRendering.Layout($"{purpose}{px.Width} × {px.Height}{corners}", 12, Color.White, bold: true);
    }

    /// <summary>The size of the region above its corner, or inside it where the bars or the edge of the screen are in the way.</summary>
    Rect SizeLabel(Rect s)
    {
        float width = SizeText(s).Width + 14, x = Math.Clamp(s.X, 4, MathF.Max(4, Bounds.Width - width - 4));
        var above = new Rect(x, s.Y - 26, width, 21);
        return s.Y >= 28 && _barsBox.Intersect(above).IsEmpty ? above : new Rect(MathF.Min(x + 6, MathF.Max(4, Bounds.Width - width - 4)), s.Y + 6, width, 21);
    }

    static string ModeName(CaptureAction mode) => mode switch
    {
        CaptureAction.Record => L.T("Record"), CaptureAction.LongShot => L.T("Scrolling"), CaptureAction.Ocr => L.T("Text"), CaptureAction.Latex => L.T("Formula to LaTeX"), CaptureAction.Translate => L.T("Translate"),
        CaptureAction.Pin => L.T("Pin to desktop"), CaptureAction.Shelf => L.T("Add to shelf"), CaptureAction.QuickSave or CaptureAction.SaveAs => L.T("Save"), _ => L.T("Copy"),
    };

    /// <summary>What kind of element a click would take, and how many larger and smaller ones the wheel reaches.</summary>
    string LevelText(Rect hover)
    {
        static bool Close(Rect a, Rect b, float d) => MathF.Abs(a.X - b.X) <= d && MathF.Abs(a.Y - b.Y) <= d && MathF.Abs(a.Right - b.Right) <= d && MathF.Abs(a.Bottom - b.Bottom) <= d;
        string kind = Close(hover, Bounds, 4) ? L.T("Screen") : _session.Windows.Any(w => Close(_display.ToLocal(w.Bounds), hover, 6)) ? L.T("Window") : hover is { Width: <= 160, Height: <= 72 } ? L.T("Control") : L.T("Area");
        return _candidates.Count > 1 ? $"{kind} {Math.Clamp(_level, 0, _candidates.Count - 1) + 1}/{_candidates.Count} · {L.T("wheel")}" : kind;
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

    readonly bool _noMotion = Motion.IsReduced;
    SnapGlide _glide;
    float _pull = SnapGlide.Hover;
    long _glideAt;
    bool _gliding;

    /// <summary>The frame slides to the next element, so that the eye can follow. What a click takes changes at once.</summary>
    Rect Glide(Rect goal)
    {
        _glide.To(goal, _noMotion);
        if (_glide.Resting) { _pull = SnapGlide.Hover; return goal; }
        if (!_gliding) { (_gliding, _glideAt) = (true, Environment.TickCount64); Ui.After(12, StepGlide); }
        return _glide.Shown;
    }

    void StepGlide()
    {
        _gliding = false;
        if (_closing.IsCancellationRequested) return;
        _glide.Step(_pull, (Environment.TickCount64 - _glideAt) / 1000f);
        Repaint();
    }

    void PaintHover(DrawingContext dc)
    {
        if (!_hasMouse) { dc.FillRect(Bounds, Color.Black.WithAlpha(0.46f)); return; }
        if (HoverRect is { } hover)
        {
            var frame = Glide(hover);
            Dim(dc, Bounds, frame, 0, 0.38f);
            dc.StrokeRect(frame.Inflate(-1), s_accent, new Stroke(2));
            var px = AnnotationRenderer.ToPixels(hover, _display.Scale);
            Pill(dc, new Point(MathF.Max(4, hover.X + 4), hover.Y >= 28 ? hover.Y - 25 : hover.Y + 6), TextRendering.Layout($"{(_session.Immediate is { } mode ? ModeName(mode) + " · " : "")}{px.Width} × {px.Height} · {LevelText(hover)}", 12, Color.White, bold: true));
        }
        else dc.FillRect(Bounds, Color.Black.WithAlpha(0.3f));
        if (_drag is not null || HoverRect is not null) return;
        var line = Color.White.WithAlpha(0.65f);
        dc.FillRect(new Rect(_mouse.X, 0, 1 / _display.Scale, Bounds.Height), line);
        dc.FillRect(new Rect(0, _mouse.Y, Bounds.Width, 1 / _display.Scale), line);
    }
}
