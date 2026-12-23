using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;

namespace OpenMSnip.Pictures;

/// <summary>
/// Draws a picture of any size. The graphics card takes pictures only up to a limit and would show larger ones reduced and
/// blurred, so these are drawn in pieces, and only the pieces that can be seen.
/// It also mixes only four pixels of the picture for each one on the display, which leaves out strokes of small text when the
/// picture is shown smaller than it is. A copy in exactly the shown size takes its place then.
/// </summary>
/// <param name="repaint">Draws the picture once more, after its size has come to rest. Without it the graphics card does everything.</param>
public sealed class PicturePainter(Bitmap image, Action? repaint = null)
{
    const int Piece = 2048, Overlap = 16, LongestSide = 8192, Cell = 10;
    const long LargestArea = 24_000_000;

    /// <summary>Views into the picture, which has to stay alive as long as they do.</summary>
    readonly Dictionary<(int X, int Y), Bitmap> _pieces = [];
    static Bitmap? s_checkers;

    /// <summary>While the size changes faster than this, making copies would hold the movement up.</summary>
    const int Rest = 120;
    const long LargestCopy = 4_000_000;
    Bitmap? _copy;
    /// <summary>What the copy shows, in its own pixels.</summary>
    PixelRect _part;
    /// <summary>Pixels of the display per pixel of the picture: of the copy, and the last one that was asked for.</summary>
    float _zoom, _asked;
    long _askedAt;
    bool _waiting;

    public Bitmap Image => image;
    bool Whole => Math.Max(image.Width, image.Height) <= LongestSide && (long)image.Width * image.Height <= LargestArea;

    /// <param name="place">Where the whole picture is.</param>
    /// <param name="view">The visible part of the surface.</param>
    /// <param name="checkers">Shows transparent places with gray and white squares.</param>
    public void Paint(DrawingContext dc, Rect place, Rect view, float displayScale, float opacity = 1, bool checkers = false)
    {
        float k = place.Width / image.Width, zoom = k * displayScale;
        if (Copy(zoom, place, view, displayScale) is { } copy)
        {
            // Pixel for pixel, which needs a place on whole ones.
            float x = MathF.Round(place.X * displayScale) + _part.X, y = MathF.Round(place.Y * displayScale) + _part.Y;
            var at = new Rect(x / displayScale, y / displayScale, copy.Width / displayScale, copy.Height / displayScale);
            // Exactly as large as the copy, or they would look out at its edges.
            if (checkers) PaintCheckers(dc, at.Intersect(view), displayScale);
            dc.DrawImage(copy, at, ImageSampling.Nearest, opacity);
            return;
        }
        if (checkers) PaintCheckers(dc, place.Intersect(view), displayScale);
        // Exact and large pixels stay as they are, everything else is smoothed.
        var sampling = MathF.Abs(zoom - 1) < 0.001f || zoom >= 3 ? ImageSampling.Nearest : ImageSampling.Linear;
        if (Whole) { dc.DrawImage(image, place, sampling, opacity); return; }
        var seen = place.Intersect(view);
        if (seen.IsEmpty) return;
        int columns = (image.Width + Piece - 1) / Piece, rows = (image.Height + Piece - 1) / Piece;
        int x0 = Index(seen.X - place.X, columns), x1 = Index(seen.Right - place.X, columns), y0 = Index(seen.Y - place.Y, rows), y1 = Index(seen.Bottom - place.Y, rows);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float left = Edge(place.X, place.Right, x, columns), top = Edge(place.Y, place.Bottom, y, rows);
                var piece = PieceAt(x, y);
                dc.Save();
                dc.ClipRect(new Rect(left, top, Edge(place.X, place.Right, x + 1, columns) - left, Edge(place.Y, place.Bottom, y + 1, rows) - top));
                dc.DrawImage(piece, new Rect(place.X + Math.Max(0, x * Piece - Overlap) * k, place.Y + Math.Max(0, y * Piece - Overlap) * k, piece.Width * k, piece.Height * k), sampling, opacity);
                dc.Restore();
            }

        int Index(float offset, int count) => Math.Clamp((int)(offset / k) / Piece, 0, count - 1);
        // Pieces meet on whole pixels of the display, otherwise a fine line would show between them.
        float Edge(float start, float end, int index, int count) => index == 0 ? start : index == count ? end : MathF.Round((start + index * Piece * k) * displayScale) / displayScale;
    }

    /// <summary>The visible part in the size that is shown, or null when the graphics card draws it as well or the size is still changing.</summary>
    Bitmap? Copy(float zoom, Rect place, Rect view, float displayScale)
    {
        if (repaint is null || zoom > 0.999f) return null;
        int width = Math.Max(1, (int)MathF.Round(image.Width * zoom)), height = Math.Max(1, (int)MathF.Round(image.Height * zoom));
        var seen = place.Intersect(view);
        if (seen.IsEmpty) return null;
        int left = Math.Clamp((int)((seen.X - place.X) * displayScale) - 1, 0, width), right = Math.Clamp((int)((seen.Right - place.X) * displayScale) + 2, left, width);
        int top = Math.Clamp((int)((seen.Y - place.Y) * displayScale) - 1, 0, height), bottom = Math.Clamp((int)((seen.Bottom - place.Y) * displayScale) + 2, top, height);
        if (left == right || top == bottom) return null;
        if (_copy is not null && _zoom == zoom && left >= _part.X && top >= _part.Y && right <= _part.X + _part.Width && bottom <= _part.Y + _part.Height) return _copy;

        if (_asked != zoom)
        {
            long now = Environment.TickCount64, before = _askedAt;
            (_asked, _askedAt) = (zoom, now);
            if (before != 0 && now - before < Rest) Wait();
        }
        if (_waiting) return null;
        Forget();
        if ((long)width * height > LargestCopy)
        {
            // Half a view more on each side, so that scrolling does not need a new copy at every step.
            int across = (right - left) / 2, down = (bottom - top) / 2;
            (left, right, top, bottom) = (Math.Max(0, left - across), Math.Min(width, right + across), Math.Max(0, top - down), Math.Min(height, bottom + down));
        }
        else (left, right, top, bottom) = (0, width, 0, height);
        (_zoom, _part) = (zoom, new PixelRect(left, top, right - left, bottom - top));
        return _copy = image.Reduce(zoom, _part);
    }

    void Wait()
    {
        if (_waiting) return;
        _waiting = true;
        Look();

        void Look() => Controls.Ui.After(Rest, () =>
        {
            if (Environment.TickCount64 - _askedAt < Rest) { Look(); return; }
            _waiting = false;
            repaint!();
        });
    }

    /// <summary>Lets the copy go, because another picture is shown now. The picture itself belongs to its owner.</summary>
    public void Forget() { Release(_copy); _copy = null; }

    /// <summary>A piece reaches a little over its edges, so that smoothing finds its neighbours.</summary>
    Bitmap PieceAt(int x, int y)
    {
        if (_pieces.TryGetValue((x, y), out var piece)) return piece;
        int left = Math.Max(0, x * Piece - Overlap), top = Math.Max(0, y * Piece - Overlap);
        int right = Math.Min(image.Width, (x + 1) * Piece + Overlap), bottom = Math.Min(image.Height, (y + 1) * Piece + Overlap);
        return _pieces[(x, y)] = Bitmap.Wrap(image.Address + (nint)top * image.RowBytes + left * 4, new PixelSize(right - left, bottom - top), image.RowBytes, image.Format);
    }

    /// <summary>Gray and white squares that show through transparent places.</summary>
    public static void PaintCheckers(DrawingContext dc, Rect area, float displayScale)
    {
        const int side = Cell * 40;
        var checkers = s_checkers ??= Pixels.Render(new PixelSize(side, side), 1, dc =>
        {
            for (int i = 0; i < 1600; i++) if ((i / 40 + i % 40) % 2 == 0) dc.FillRect(new Rect(i % 40 * Cell, i / 40 * Cell, Cell, Cell), Color.Parse("#d5dae3"));
        }, Color.White);
        dc.Save();
        dc.ClipRect(area);
        float step = side / displayScale;
        for (float y = area.Y; y < area.Bottom; y += step)
            for (float x = area.X; x < area.Right; x += step) dc.DrawImage(checkers, new Rect(x, y, step, step), ImageSampling.Nearest);
        dc.Restore();
    }

    /// <summary>
    /// Lets a picture go that is no longer shown. Its owner may still use it and a frame may still be on its way to the
    /// display, so it is not freed here: the garbage collector does that, which does not know how large pictures are.
    /// </summary>
    public static void Release(params IEnumerable<Bitmap?> pictures)
    {
        List<Bitmap> kept = [.. pictures.OfType<Bitmap>()];
        long bytes = kept.Sum(b => (long)b.RowBytes * b.Height);
        if (bytes == 0) return;
        Controls.Ui.After(1500, () =>
        {
            kept.Clear();
            if (Interlocked.Add(ref s_released, bytes) < 48 << 20) return;
            s_released = 0;
            Task.Run(static () => GC.Collect());
        });
    }

    static long s_released;
}
