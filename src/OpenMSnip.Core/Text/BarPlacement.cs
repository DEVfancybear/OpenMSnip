using AwAUI;

namespace OpenMSnip.Core;

/// <summary>The side of the text on which the bar is wanted. It takes the other one where there is no room.</summary>
public enum BarPosition { Above = 0, Below = 1 }

/// <summary>Where the bar for selected text appears. Everything is in pixels of the screen.</summary>
public static class BarPlacement
{
    /// <summary>The place of a small icon in the middle of the bar, which grows around it.</summary>
    public static PixelRect Icon(PixelRect bar, int side) => new(bar.X + (bar.Width - side) / 2, bar.Y + (bar.Height - side) / 2, side, side);

    /// <summary>
    /// Close to the end of the selection where the button of the mouse was released, and never on top of the text. Without
    /// the place of the selection, above the pointer. <paramref name="scale"/> is the one of the display.
    /// </summary>
    public static PixelRect Place(int x, int y, PixelRect? selection, int width, int height, PixelRect area, float scale, BarPosition position = BarPosition.Above)
    {
        int Px(float v) => (int)MathF.Round(v * scale);
        int margin = Px(8), gap = Px(6);
        int left = area.X + margin, top = area.Y + margin, right = area.X + area.Width - margin, bottom = area.Y + area.Height - margin;
        int px = x - width / 2, py = y - Px(10) - height;
        if (position == BarPosition.Below && y + Px(20) + height <= bottom || py < top) py = y + Px(20);

        if (selection is { Width: > 0, Height: > 0 } s && x >= s.X - Px(20) && x <= s.X + s.Width + Px(20) && y >= s.Y - Px(20) && y <= s.Y + s.Height + Px(20))
        {
            int above = Math.Min(y, s.Y) - gap - height, below = Math.Max(y, s.Y + s.Height) + gap, after = s.X + s.Width + gap, before = s.X - gap - width;
            bool fitsAbove = above >= top, fitsBelow = below + height <= bottom, lowerEnd = position == BarPosition.Below || s.Height > Px(32) && y > s.Y + s.Height / 2;
            if (fitsAbove && !(lowerEnd && fitsBelow)) py = above;
            else if (fitsBelow) py = below;
            // The text fills the whole height, so the bar goes next to it.
            else if (after + width <= right && (x >= s.X + s.Width / 2 || before < left)) px = after;
            else if (before >= left) px = before;
        }
        return new PixelRect(Math.Clamp(px, left, Math.Max(left, right - width)), Math.Clamp(py, top, Math.Max(top, bottom - height)), width, height);
    }
}
