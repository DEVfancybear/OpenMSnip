using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;

namespace OpenMSnip.Pictures;

/// <summary>
/// Draws a picture of any size. The graphics card takes pictures only up to a limit and would show larger ones reduced and
/// blurred, so these are drawn in pieces, and only the pieces that can be seen.
/// </summary>
public sealed class PicturePainter(Bitmap image)
{
    const int Piece = 2048, Overlap = 16, LongestSide = 8192, Cell = 10;
    const long LargestArea = 24_000_000;

    /// <summary>Views into the picture, which has to stay alive as long as they do.</summary>
    readonly Dictionary<(int X, int Y), Bitmap> _pieces = [];
    static Bitmap? s_checkers;

    public Bitmap Image => image;
    bool Whole => Math.Max(image.Width, image.Height) <= LongestSide && (long)image.Width * image.Height <= LargestArea;

    /// <param name="place">Where the whole picture is.</param>
    /// <param name="view">The visible part of the surface.</param>
    public void Paint(DrawingContext dc, Rect place, Rect view, float displayScale)
    {
        float k = place.Width / image.Width, zoom = k * displayScale;
        // Exact and large pixels stay as they are, everything else is smoothed.
        var sampling = MathF.Abs(zoom - 1) < 0.001f || zoom >= 3 ? ImageSampling.Nearest : ImageSampling.Linear;
        if (Whole) { dc.DrawImage(image, place, sampling); return; }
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
                dc.DrawImage(piece, new Rect(place.X + Math.Max(0, x * Piece - Overlap) * k, place.Y + Math.Max(0, y * Piece - Overlap) * k, piece.Width * k, piece.Height * k), sampling);
                dc.Restore();
            }

        int Index(float offset, int count) => Math.Clamp((int)(offset / k) / Piece, 0, count - 1);
        // Pieces meet on whole pixels of the display, otherwise a fine line would show between them.
        float Edge(float start, float end, int index, int count) => index == 0 ? start : index == count ? end : MathF.Round((start + index * Piece * k) * displayScale) / displayScale;
    }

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
