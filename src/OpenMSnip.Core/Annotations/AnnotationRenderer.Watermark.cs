using System.Numerics;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>The size of a watermark as people set it: 1 to 100, where every step is felt alike and 40 is the normal size.</summary>
public static class WatermarkSize
{
    const float Smallest = 0.32f, Largest = 5.8f;
    const int Normal = 40;

    public static float ToScale(int level) => level == Normal ? 1 : Smallest * MathF.Pow(Largest / Smallest, (Math.Clamp(level, 1, 100) - 1) / 99f);
    public static int ToLevel(float scale) => Math.Clamp((int)MathF.Round(1 + 99 * MathF.Log(Math.Clamp(scale, Smallest, Largest) / Smallest) / MathF.Log(Largest / Smallest)), 1, 100);
}

public sealed partial class AnnotationRenderer
{
    /// <summary>Draws the text in proportion to the picture: as a small label in the corner or slanted over the whole area.</summary>
    /// <param name="cornerRadius">Rounded corners of the area; the label keeps clear of them.</param>
    public static void DrawWatermark(DrawingContext dc, WatermarkConfig config, Rect area, bool darkBackground, float cornerRadius = 0)
    {
        if (config.Style == WatermarkStyle.None || area.IsEmpty) return;
        float smaller = MathF.Min(area.Width, area.Height), size = MathF.Min(MathF.Sqrt(area.Width * area.Height), 2.2f * smaller);
        float scale = Math.Clamp(config.SizeScale, 0.32f, 5.8f), opacity = Math.Clamp(config.Opacity, 0.15f, 1);
        dc.Save();
        dc.ClipRect(area);
        if (config.Style == WatermarkStyle.Corner) DrawLabel(dc, config.ResolvedText(), area, smaller, size, scale, opacity, darkBackground, cornerRadius);
        else DrawTiles(dc, config.ResolvedText(), area, size, scale, opacity, darkBackground);
        dc.Restore();
    }

    static float HalfSteps(float font) => MathF.Round(font * 2) / 2;

    static void DrawLabel(DrawingContext dc, string text, Rect area, float smaller, float size, float scale, float opacity, bool dark, float cornerRadius)
    {
        float margin = MathF.Max(4, MathF.Min(MathF.Round(10 * MathF.Pow(size / 520, 0.55f)), MathF.Floor(0.08f * smaller)));
        float wanted = 13.5f * MathF.Pow(size / 520, 0.46f) * (size > 1600 ? MathF.Pow(size / 1600, 0.25f) : 1) * scale;
        float font = HalfSteps(Math.Clamp(wanted, 6, MathF.Max(6, MathF.Min(200, 0.58f * (area.Height - 2 * margin)))));
        // A long label would reach into the round corner on the other side.
        float widest = MathF.Min(1, 0.82f + 0.09f * MathF.Max(0, scale - 1)) * (area.Width - 2 * MathF.Max(margin, 0.3f * cornerRadius));
        var ink = Color.White.WithAlpha(0.92f * opacity);
        var layout = TextRendering.Layout(text, font, ink, bold: true);
        float padding = MathF.Max(4, 0.54f * font);
        if (layout.Width + 2 * padding > widest)
        {
            font = MathF.Max(5, font * widest / (layout.Width + 2 * padding));
            (layout, padding) = (TextRendering.Layout(text, font, ink, bold: true), MathF.Max(4, 0.54f * font));
        }
        float width = layout.Width + 2 * padding, height = MathF.Max(12, 1.5f * font), radius = 0.48f * height;
        float right = margin, bottom = margin;
        // In a rounded corner the label moves along the arc until its own corner fits.
        if (cornerRadius - margin - radius is > 0.5f and var gap)
        {
            bottom = MathF.Min((area.Height - height) / 2, margin + gap * (1 - MathF.Sqrt(0.5f)));
            float dy = cornerRadius - bottom - radius;
            right = MathF.Max(margin, cornerRadius - radius - MathF.Sqrt(MathF.Max(0, gap * gap - dy * dy)));
        }
        var box = new RoundRect(new Rect(area.Right - right - width, area.Bottom - bottom - height, width, height), radius);
        dc.FillRoundRect(box, new Color(0.06f, 0.08f, 0.12f).WithAlpha((dark ? 0.58f : 0.48f) * opacity));
        dc.StrokeRoundRect(box, Color.White.WithAlpha(0.22f * opacity), new Stroke(0.8f));
        layout.Paint(dc, new Point(box.Rect.X + padding, box.Rect.Center.Y - layout.Height / 2));
    }

    static void DrawTiles(DrawingContext dc, string text, Rect area, float size, float scale, float opacity, bool dark)
    {
        float diagonal = Geometry.Hypot(area.Width, area.Height), wanted = 20 * MathF.Pow(size / 520, 0.5f) * (size > 1600 ? MathF.Pow(size / 1600, 0.22f) : 1) * scale;
        float font = HalfSteps(Math.Clamp(wanted, 6, Math.Clamp(MathF.Min(0.24f * MathF.Max(area.Width, area.Height), 0.3f * size), 10, 260)));
        var ink = dark ? Color.White.WithAlpha(0.24f * opacity) : new Color(0.1f, 0.12f, 0.18f).WithAlpha(0.2f * opacity);
        var tile = TextRendering.Layout(text, font, ink, bold: true);
        float widest = MathF.Min(0.92f, 0.68f + 0.06f * MathF.Max(0, scale - 1)) * diagonal;
        if (tile.Width > widest) tile = TextRendering.Layout(text, font = MathF.Max(5, font * widest / tile.Width), ink, bold: true);
        float stepX = MathF.Max(tile.Width + 1.8f * font, 4.8f * font), stepY = MathF.Max(3.2f * font, 22);
        dc.Translate(area.Center.X, area.Center.Y);
        dc.Transform(Matrix3x2.CreateRotation(-24 * MathF.PI / 180));
        int rows = (int)MathF.Ceiling(diagonal / 2 / stepY), columns = (int)MathF.Ceiling(diagonal / 2 / stepX) + 1;
        for (int row = -rows; row <= rows; row++)
            for (int column = -columns; column <= columns; column++)
                tile.Paint(dc, new Point((column + (row % 2 == 0 ? 0 : 0.5f)) * stepX - tile.Width / 2, row * stepY - tile.Height / 2));
    }
}
