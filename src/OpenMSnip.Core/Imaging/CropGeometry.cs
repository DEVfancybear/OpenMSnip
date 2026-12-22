using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>The arithmetic of a crop frame, in pixels of the picture. "Limit" is the whole picture and a ratio is width / height.</summary>
public static class CropGeometry
{
    /// <summary>The frame at the beginning: a tenth is left out on every side.</summary>
    public static Rect Start(Rect limit, float? ratio = null)
    {
        float inset = MathF.Min(limit.Width, limit.Height) * 0.1f;
        var frame = limit.Inflate(-inset);
        return ratio is { } r ? WithRatio(frame, r, limit) : frame;
    }

    /// <summary>Another shape at the same place with about the same area.</summary>
    public static Rect WithRatio(Rect frame, float ratio, Rect limit)
    {
        float w = MathF.Min(MathF.Sqrt(frame.Width * frame.Height * ratio), MathF.Min(limit.Width, limit.Height * ratio)), h = w / ratio;
        return Geometry.Clamp(new Rect(frame.Center.X - w / 2, frame.Center.Y - h / 2, w, h), limit);
    }

    /// <summary>A frame between a corner that stays and a point. With a ratio the longer side decides, as far as there is room.</summary>
    public static Rect FromCorner(Point corner, Point to, Rect limit, float? ratio, float min)
    {
        var (left, w, roomX) = Reach(corner.X, to.X, limit.X, limit.Right, min);
        var (up, h, roomY) = Reach(corner.Y, to.Y, limit.Y, limit.Bottom, min);
        if (ratio is { } r) { w = MathF.Min(MathF.Max(w, h * r), MathF.Min(roomX, roomY * r)); h = w / r; }
        return new Rect(left ? corner.X - w : corner.X, up ? corner.Y - h : corner.Y, w, h);
    }

    /// <summary>Drags a handle to a point; the opposite side stays. Beyond that side the frame turns over.</summary>
    public static Rect Resize(Rect frame, ResizeHandle handle, Point to, Rect limit, float? ratio, float min)
    {
        switch (handle)
        {
            case ResizeHandle.TopLeft: return FromCorner(frame.BottomRight, to, limit, ratio, min);
            case ResizeHandle.TopRight: return FromCorner(frame.BottomLeft, to, limit, ratio, min);
            case ResizeHandle.BottomLeft: return FromCorner(frame.TopRight, to, limit, ratio, min);
            case ResizeHandle.BottomRight: return FromCorner(frame.TopLeft, to, limit, ratio, min);
            case ResizeHandle.Left or ResizeHandle.Right:
            {
                float side = handle == ResizeHandle.Left ? frame.Right : frame.X;
                var (left, w, _) = Reach(side, to.X, limit.X, limit.Right, min);
                float h = frame.Height;
                if (ratio is { } r) { h = MathF.Min(w / r, limit.Height); w = h * r; }
                return new Rect(left ? side - w : side, Centered(frame.Center.Y, h, limit.Y, limit.Bottom), w, h);
            }
            default:
            {
                float side = handle == ResizeHandle.Top ? frame.Bottom : frame.Y;
                var (up, h, _) = Reach(side, to.Y, limit.Y, limit.Bottom, min);
                float w = frame.Width;
                if (ratio is { } r) { w = MathF.Min(h * r, limit.Width); h = w / r; }
                return new Rect(Centered(frame.Center.X, w, limit.X, limit.Right), up ? side - h : side, w, h);
            }
        }
    }

    /// <summary>Length from a fixed side towards a point, and on which side of it. Without room there it goes the other way.</summary>
    static (bool Back, float Length, float Room) Reach(float side, float to, float low, float high, float min)
    {
        bool back = to < side ? side - low >= min : high - side < min;
        float room = back ? side - low : high - side, length = Math.Clamp(to, low, high) - side;
        return (back, MathF.Min(room, MathF.Max(min, back ? -length : length)), room);
    }

    static float Centered(float center, float length, float low, float high) => MathF.Max(low, MathF.Min(center - length / 2, high - length));

    /// <summary>Whole pixels, at least one and never outside of the picture.</summary>
    public static PixelRect ToPixels(Rect frame, PixelSize picture)
    {
        int x = Math.Clamp((int)MathF.Round(frame.X), 0, picture.Width - 1), y = Math.Clamp((int)MathF.Round(frame.Y), 0, picture.Height - 1);
        return new PixelRect(x, y, Math.Clamp((int)MathF.Round(frame.Right) - x, 1, picture.Width - x), Math.Clamp((int)MathF.Round(frame.Bottom) - y, 1, picture.Height - y));
    }
}
