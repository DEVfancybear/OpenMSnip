using AwAUI;

namespace OpenMSnip.Core;

/// <summary>
/// What is captured for a selection. A small selection shows too little to follow the page, so more of the window around
/// it is captured along the scroll direction. Those rows only help to find the place.
/// </summary>
/// <param name="Before">Pixels in front of the selection.</param>
/// <param name="After">Pixels behind it.</param>
public readonly record struct ScrollPlan(PixelRect Area, int Before, int After)
{
    public static ScrollPlan Exact(PixelRect region) => new(region, 0, 0);

    /// <param name="window">The window, or its scrolling part, in which the selection lies.</param>
    /// <param name="wanted">Pixels along the scroll direction that are enough.</param>
    public static ScrollPlan For(PixelRect region, PixelRect? window, bool horizontal, int wanted)
    {
        const int tolerance = 6;
        if (window is not { } w) return Exact(region);
        bool inside = horizontal ? region.Y >= w.Y - tolerance && region.Y + region.Height <= w.Y + w.Height + tolerance : region.X >= w.X - tolerance && region.X + region.Width <= w.X + w.Width + tolerance;
        if (!inside) return Exact(region);
        var (start, length, first, size) = horizontal ? (region.X, region.Width, w.X, w.Width) : (region.Y, region.Height, w.Y, w.Height);
        int more = Math.Max(0, wanted - length), roomBefore = Math.Max(0, start - first), roomAfter = Math.Max(0, first + size - start - length);
        int before = Math.Min(roomBefore, more / 2), after = Math.Min(roomAfter, more - before);
        before = Math.Min(roomBefore, more - after);
        if (before + after < 24) return Exact(region);
        return new(horizontal ? new PixelRect(start - before, region.Y, before + length + after, region.Height) : new PixelRect(region.X, start - before, region.Width, before + length + after), before, after);
    }
}
