using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Where pins and their bars stand, in physical pixels of the desktop. "Scale" is the one of the display, "work" its area without the task bar.</summary>
public static class PinGeometry
{
    public const float MinZoom = 0.05f, MaxZoom = 10;

    static int Px(float points, float scale) => (int)MathF.Round(points * scale);

    /// <summary>Limits a coordinate; when there is no room, the start of the range wins.</summary>
    static int Within(int value, int from, int to) => Math.Max(from, Math.Min(value, to));

    /// <summary>The edge or corner under the pointer, in logical points. The zone reaches a little out of the picture and shrinks with it.</summary>
    public static ResizeHandle? HitBorder(Point p, Rect picture)
    {
        float side = MathF.Min(picture.Width, picture.Height), corner = Math.Clamp(side * 0.28f, 6, 14), edge = Math.Clamp(side * 0.18f, 4, 7);
        if (side < 32 || !picture.Inflate(4).Contains(p)) return null;
        bool left = p.X <= picture.X + corner, right = p.X >= picture.Right - corner, top = p.Y <= picture.Y + corner, bottom = p.Y >= picture.Bottom - corner;
        if (top && left) return ResizeHandle.TopLeft;
        if (top && right) return ResizeHandle.TopRight;
        if (bottom && left) return ResizeHandle.BottomLeft;
        if (bottom && right) return ResizeHandle.BottomRight;
        return p.X <= picture.X + edge ? ResizeHandle.Left : p.X >= picture.Right - edge ? ResizeHandle.Right
            : p.Y <= picture.Y + edge ? ResizeHandle.Top : p.Y >= picture.Bottom - edge ? ResizeHandle.Bottom : null;
    }

    /// <summary>How much larger a drag makes the pin. A corner follows the pointer along the diagonal.</summary>
    public static float ResizeFactor(PixelRect start, ResizeHandle handle, int dx, int dy)
    {
        float w = start.Width, h = start.Height;
        if (handle is ResizeHandle.TopLeft or ResizeHandle.BottomLeft or ResizeHandle.Left) dx = -dx;
        if (handle is ResizeHandle.TopLeft or ResizeHandle.TopRight or ResizeHandle.Top) dy = -dy;
        return handle switch
        {
            ResizeHandle.Left or ResizeHandle.Right => (w + dx) / w,
            ResizeHandle.Top or ResizeHandle.Bottom => (h + dy) / h,
            _ => 1 + (dx * w + dy * h) / (w * w + h * h),
        };
    }

    /// <summary>Another size whose opposite corner stays in place. An edge keeps the middle of the other direction.</summary>
    public static PixelRect Resized(PixelRect start, ResizeHandle handle, PixelSize size) => new(
        handle switch
        {
            ResizeHandle.TopLeft or ResizeHandle.BottomLeft or ResizeHandle.Left => start.Right - size.Width,
            ResizeHandle.Top or ResizeHandle.Bottom => start.X + (start.Width - size.Width) / 2, _ => start.X,
        },
        handle switch
        {
            ResizeHandle.TopLeft or ResizeHandle.TopRight or ResizeHandle.Top => start.Bottom - size.Height,
            ResizeHandle.Left or ResizeHandle.Right => start.Y + (start.Height - size.Height) / 2, _ => start.Y,
        }, size.Width, size.Height);

    /// <summary>Another size that keeps the pixel under the given point where it is.</summary>
    public static PixelRect Zoomed(PixelRect start, PixelSize size, int x, int y) => new(
        (int)Math.Round(x - (x - start.X) / (double)start.Width * size.Width), (int)Math.Round(y - (y - start.Y) / (double)start.Height * size.Height), size.Width, size.Height);

    /// <summary>What always stays on a display in both directions, in points, so that a pin can be taken back with the mouse.</summary>
    public const int Reach = 48;

    /// <summary>Moves a pin that is nearly out of all displays back to the closest one.</summary>
    public static PixelRect Reachable(PixelRect pin, IReadOnlyList<(PixelRect Area, float Scale)> displays)
    {
        (PixelRect Bounds, long Way)? best = null;
        foreach (var (area, scale) in displays)
        {
            int keep = (int)MathF.Round(Reach * scale), w = Math.Min(keep, Math.Min(pin.Width, area.Width)), h = Math.Min(keep, Math.Min(pin.Height, area.Height));
            int x = Math.Clamp(pin.X, area.X + w - pin.Width, area.X + area.Width - w), y = Math.Clamp(pin.Y, area.Y + h - pin.Height, area.Y + area.Height - h);
            long way = Math.Abs((long)x - pin.X) + Math.Abs((long)y - pin.Y);
            if (best is null || way < best.Value.Way) best = (new PixelRect(x, y, pin.Width, pin.Height), way);
        }
        return best?.Bounds ?? pin;
    }

    /// <summary>Moves a pin to the nearest edge of the work area or of another pin, each direction on its own.</summary>
    public static PixelRect Snapped(PixelRect moving, PixelRect work, IEnumerable<PixelRect> others, float scale)
    {
        int reach = Px(8, scale), dx = reach + 1, dy = reach + 1;
        void Try(ref int best, int distance) { if (Math.Abs(distance) < Math.Abs(best)) best = distance; }
        Try(ref dx, work.X - moving.X); Try(ref dx, work.Right - moving.Right);
        Try(ref dy, work.Y - moving.Y); Try(ref dy, work.Bottom - moving.Bottom);
        foreach (var o in others)
        {
            Try(ref dx, o.X - moving.X); Try(ref dx, o.Right - moving.Right); Try(ref dx, o.X - moving.Right); Try(ref dx, o.Right - moving.X);
            Try(ref dy, o.Y - moving.Y); Try(ref dy, o.Bottom - moving.Bottom); Try(ref dy, o.Y - moving.Bottom); Try(ref dy, o.Bottom - moving.Y);
        }
        return new PixelRect(moving.X + (Math.Abs(dx) <= reach ? dx : 0), moving.Y + (Math.Abs(dy) <= reach ? dy : 0), moving.Width, moving.Height);
    }

    /// <summary>The middle of the display. Pictures that are too large become smaller, and each further pin stands a step to the lower right.</summary>
    public static PixelRect Fitted(PixelSize size, PixelRect work, float scale, int step = 0)
    {
        float fit = 1;
        if (size.Width > work.Width - Px(24, scale) || size.Height > work.Height - Px(48, scale))
            fit = MathF.Min(1, MathF.Min((work.Width - 2f * Px(36, scale)) / size.Width, (work.Height - 2f * Px(52, scale)) / size.Height));
        int w = Math.Max(1, (int)MathF.Round(size.Width * fit)), h = Math.Max(1, (int)MathF.Round(size.Height * fit)), offset = Px(22, scale) * (step % 6), margin = Px(16, scale);
        return new PixelRect(Within(work.X + (work.Width - w) / 2 + offset, work.X + margin, work.Right - w - margin), Within(work.Y + (work.Height - h) / 2 + offset, work.Y + margin, work.Bottom - h - margin), w, h);
    }

    /// <summary>The bar that appears with the pointer: above the pin at the right, otherwise below it, otherwise inside.</summary>
    public static PixelRect HoverBar(PixelRect pin, PixelSize bar, PixelRect work, float scale)
    {
        int gap = Px(6, scale), margin = Px(4, scale), above = pin.Y - gap - bar.Height, below = pin.Bottom + gap;
        int y = above >= work.Y + Px(2, scale) ? above : below + bar.Height <= work.Bottom - margin ? below : Math.Max(pin.Y, work.Y) + Px(8, scale);
        return new PixelRect(Within(pin.Right - bar.Width, work.X + margin, work.Right - bar.Width - margin), Within(y, work.Y + margin, work.Bottom - bar.Height - margin), bar.Width, bar.Height);
    }

    /// <summary>The bar of the drawing tools: below the pin, otherwise above it, otherwise at the bottom inside.</summary>
    public static PixelRect EditorBar(PixelRect pin, PixelSize bar, PixelRect work, float scale)
    {
        int gap = Px(8, scale), below = pin.Bottom + gap, above = pin.Y - gap - bar.Height;
        int y = below >= work.Y && below + bar.Height <= work.Bottom - gap ? below : above >= work.Y + gap ? above : Math.Min(pin.Bottom, work.Bottom) - bar.Height - Px(10, scale);
        return Inside(new PixelRect(pin.X + (pin.Width - bar.Width) / 2, y, bar.Width, bar.Height), work, gap);
    }

    /// <summary>Moves a window back onto the display.</summary>
    public static PixelRect Inside(PixelRect r, PixelRect work, int margin) =>
        new(Within(r.X, work.X + margin, work.Right - r.Width - margin), Within(r.Y, work.Y + margin, work.Bottom - r.Height - margin), r.Width, r.Height);

    /// <summary>
    /// Radius in pixels of the round corners that a picture brings along, such as one with a backdrop or of a rounded window, otherwise 0.
    /// All four corners have to be empty and about equally round, while the middle of every side is solid.
    /// </summary>
    public static float CornerRadius(Bitmap image)
    {
        int w = image.Width, h = image.Height, reach = Math.Min(w, h) / 2;
        int Alpha(int x, int y) => image.GetRow(y)[x * 4 + 3];
        if (reach < 8 || Alpha(w / 2, 0) < 200 || Alpha(w / 2, h - 1) < 200 || Alpha(0, h / 2) < 200 || Alpha(w - 1, h / 2) < 200) return 0;
        int least = int.MaxValue, most = 0;
        foreach (var (right, bottom) in ((bool, bool)[])[(false, false), (true, false), (false, true), (true, true)])
        {
            int At(int d) => Alpha(right ? w - 1 - d : d, bottom ? h - 1 - d : d);
            if (At(0) >= 64) return 0;
            int solid = 1;
            while (solid < reach && At(solid) < 128) solid++;
            (least, most) = (Math.Min(least, solid), Math.Max(most, solid));
        }
        // The arc crosses the diagonal at r - r / √2.
        return most - least > Math.Max(2, most / 8) ? 0 : MathF.Min(reach, (least + most) / 2f / (1 - MathF.Sqrt(0.5f)));
    }
}
