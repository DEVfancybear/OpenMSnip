using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Capture;

/// <summary>The magnifier with its keys, and the pixel ruler.</summary>
public sealed partial class CaptureView
{
    static readonly Color s_soft = Color.Parse("#a9b1c2"), s_guide = Color.Parse("#facc15"), s_ruler = Color.Parse("#ff3b6b");

    bool OverBars(Point p) => _barsBox.Inflate(4).Contains(p) || _pillsBox.Inflate(4).Contains(p) || _codePlaces.Any(c => c.Contains(p));

    /// <summary>With a region the magnifier shows up while its edges move, and otherwise as long as Alt is held.</summary>
    bool ShowsMagnifier => _hasMouse && _ink.Editing is null && !OverBars(_mouse)
        && (_eyedropper || _magnifierForced || _alt || _nextClick is not null || _magnifier && !_ink.IsDragging && (_caliper || _selection is null || _drag is Drag.Create or Drag.Resize));

    const int LensColumns = 21, LensRows = 11;
    const float LensCell = 9, LegendLine = 17;

    /// <summary>While something is dragged, the keys below the magnifier have no use.</summary>
    bool ShowsLegend => _drag is null && !_ink.IsDragging;

    /// <summary>Below and to the right of the pointer, or on another side where the screen ends or the shortcuts lie.</summary>
    Rect LensBox
    {
        get
        {
            float width = LensColumns * LensCell, height = LensRows * LensCell + 46 + (ShowsLegend ? 3 * LegendLine + 8 : 0);
            float right = _mouse.X + 18, left = _mouse.X - 18 - width, below = _mouse.Y + 22, above = _mouse.Y - 22 - height;
            foreach (var (x, y) in (ReadOnlySpan<(float, float)>)[(right, below), (left, below), (right, above), (left, above)])
                if (IsFree(new Rect(x, y, width, height))) return new Rect(x, y, width, height);
            return new Rect(Math.Clamp(right, 6, MathF.Max(6, Bounds.Width - width - 6)), Math.Clamp(above < 6 ? below : above, 6, MathF.Max(6, Bounds.Height - height - 6)), width, height);
        }
    }

    bool IsFree(Rect r) => r.X >= 4 && r.Y >= 4 && r.Right <= Bounds.Width - 4 && r.Bottom <= Bounds.Height - 4 && _tipsBox.Intersect(r).IsEmpty;

    void PaintMagnifier(DrawingContext dc)
    {
        const int cells = LensColumns, rows = LensRows;
        const float cell = LensCell, width = cells * cell, view = rows * cell;
        var (cx, cy) = MousePixel;
        var place = LensBox;
        var (x, y) = (place.X, place.Y);
        var card = new RoundRect(place, 9);
        dc.DrawBoxShadow(card, new BoxShadow(0, 4, 14, 0, Color.Black.WithAlpha(0.5f)));
        dc.Save();
        dc.ClipRoundRect(card);
        dc.FillRect(card.Rect, s_panel);
        // Whole pixels only: the source window is cut at the screen edge and its target is moved by the same amount.
        int sx = cx - cells / 2, sy = cy - rows / 2;
        int x0 = Math.Max(0, sx), y0 = Math.Max(0, sy), x1 = Math.Min(_shot.Width, sx + cells), y1 = Math.Min(_shot.Height, sy + rows);
        dc.DrawImage(_shot, new Rect(x0, y0, x1 - x0, y1 - y0), new Rect(x + (x0 - sx) * cell, y + (y0 - sy) * cell, (x1 - x0) * cell, (y1 - y0) * cell), ImageSampling.Nearest);
        var grid = Color.FromRgb(128, 128, 128).WithAlpha(0.26f);
        for (int i = 1; i < cells; i++) dc.FillRect(new Rect(x + i * cell - 0.25f, y, 0.5f, view), grid);
        for (int i = 1; i < rows; i++) dc.FillRect(new Rect(x, y + i * cell - 0.25f, width, 0.5f), grid);
        var center = new Rect(x + cells / 2 * cell, y + rows / 2 * cell, cell, cell);
        var guide = (_eyedropper ? s_guide : s_accent).WithAlpha(0.35f);
        dc.FillRect(new Rect(x, center.Y, center.X - x, cell), guide);
        dc.FillRect(new Rect(center.Right, center.Y, x + width - center.Right, cell), guide);
        dc.FillRect(new Rect(center.X, y, cell, center.Y - y), guide);
        dc.FillRect(new Rect(center.X, center.Bottom, cell, y + view - center.Bottom), guide);
        dc.StrokeRect(center, _eyedropper ? s_guide : Color.White, new Stroke(1.2f));
        var color = MouseColor;
        var (px, py) = Coordinates;
        var swatch = new RoundRect(new Rect(x + 8, y + view + 8, 12, 12), 3);
        dc.FillRoundRect(swatch, color.ToColor());
        dc.StrokeRoundRect(swatch, Color.White.WithAlpha(0.4f), new Stroke(1));
        TextRendering.Layout(color.Format(_format), 11.5f, Color.White, bold: true).Paint(dc, new Point(x + 26, y + view + 5));
        TextRendering.Layout($"{L.T(_relative ? "Relative" : "Absolute")} ({px}, {py})", 11, s_soft).Paint(dc, new Point(x + 8, y + view + 25));
        if (ShowsLegend) PaintLegend(dc, new Point(x + 8, y + view + 47), width / 2 - 4);
        dc.Restore();
        dc.StrokeRoundRect(card, Color.White.WithAlpha(0.25f), new Stroke(1));
    }

    void PaintLegend(DrawingContext dc, Point at, float column)
    {
        string copy = _selection is null || _eyedropper ? KeyOf(CanvasAction.Copy).ToString() : "Alt+" + KeyOf(CanvasAction.Copy);
        (string Key, string What)[] keys =
        [
            _eyedropper ? (L.T("Click"), L.T("picks")) : (copy, L.T("color")), ("Tab", L.T("format")),
            (KeyOf(CanvasAction.Caliper).ToString(), L.T("ruler")), (KeyOf(CanvasAction.CopyCoordinates).ToString(), L.T("position")),
            (KeyOf(CanvasAction.RelativeCoordinates).ToString(), L.T(_relative ? "absolute" : "relative")), (KeyOf(CanvasAction.ToggleMagnifier).ToString(), L.T("show / hide")),
        ];
        dc.FillRect(new Rect(at.X, at.Y - 4, column * 2 - 8, 0.5f), Color.White.WithAlpha(0.16f));
        for (int i = 0; i < keys.Length; i++)
        {
            var key = TextRendering.Layout(keys[i].Key, 10.5f, Color.White, bold: true);
            var p = new Point(at.X + i % 2 * column, at.Y + i / 2 * LegendLine);
            dc.FillRoundRect(new RoundRect(new Rect(p.X, p.Y, key.Width + 8, 14), 3.5f), Color.White.WithAlpha(0.16f));
            key.Paint(dc, new Point(p.X + 4, p.Y + (14 - key.Height) / 2));
            var what = TextRendering.Layout(keys[i].What, 10.5f, s_soft);
            what.Paint(dc, new Point(p.X + key.Width + 13, p.Y + (14 - what.Height) / 2));
        }
    }

    // ---- ruler ----

    /// <summary>The even area around the pointer that the ruler measures.</summary>
    Rect Measured
    {
        get
        {
            var (x, y) = MousePixel;
            var c = Caliper.Measure(_shot, x, y);
            float s = _display.Scale;
            return new Rect(c.Left / s, c.Top / s, (c.Right + 1 - c.Left) / s, (c.Bottom + 1 - c.Top) / s);
        }
    }

    void PaintCaliper(DrawingContext dc)
    {
        var box = Measured;
        var (x, y) = MousePixel;
        float s = _display.Scale, mx = (x + 0.5f) / s, my = (y + 0.5f) / s;
        var pen = new Stroke(1.2f);
        dc.FillRect(box, s_ruler.WithAlpha(0.07f));
        dc.StrokeRect(box, s_ruler.WithAlpha(0.35f), new Stroke(1));
        dc.DrawLine(new Point(box.X, my), new Point(box.Right, my), s_ruler, pen);
        dc.DrawLine(new Point(mx, box.Y), new Point(mx, box.Bottom), s_ruler, pen);
        foreach (float vx in (ReadOnlySpan<float>)[box.X, box.Right]) dc.DrawLine(new Point(vx, my - 5), new Point(vx, my + 5), s_ruler, pen);
        foreach (float vy in (ReadOnlySpan<float>)[box.Y, box.Bottom]) dc.DrawLine(new Point(mx - 5, vy), new Point(mx + 5, vy), s_ruler, pen);
        // The numbers lie on their own lines. A small box has them outside, on the sides that the magnifier leaves free.
        var lens = ShowsMagnifier ? LensBox : default;
        bool small = box.Width < 240 || box.Height < 96;
        Badge(box.Width, small ? [new Point(box.Center.X, box.Bottom + 16), new Point(box.Center.X, box.Y - 16)] : [new Point(box.X + box.Width / 4, my - 14)]);
        Badge(box.Height, small ? [new Point(box.X - 36, box.Center.Y), new Point(box.Right + 36, box.Center.Y)] : [new Point(mx - 34, box.Y + box.Height / 4)]);

        void Badge(float length, ReadOnlySpan<Point> centers)
        {
            var layout = TextRendering.Layout($"{(int)MathF.Round(length * s)} px", 12, Color.White, bold: true);
            float w = layout.Width + 14;
            var place = new Rect(centers[0].X - w / 2, centers[0].Y - 10, w, 21);
            foreach (var center in centers)
                if (new Rect(center.X - w / 2, center.Y - 10, w, 21) is var next && IsFree(next) && lens.Intersect(next).IsEmpty) { place = next; break; }
            Pill(dc, new Point(Math.Clamp(place.X, 4, MathF.Max(4, Bounds.Width - w - 4)), Math.Clamp(place.Y, 4, Bounds.Height - 25)), layout);
        }
    }
}
