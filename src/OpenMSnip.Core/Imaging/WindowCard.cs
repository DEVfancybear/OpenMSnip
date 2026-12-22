using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>A window on its own, with transparent corners and a soft shadow, or on the chosen gradient.</summary>
public static class WindowCard
{
    public const float Side = 34, Top = 24, Bottom = 44;

    /// <param name="marks">Marks in points from the corner of the window.</param>
    public static Bitmap Compose(Bitmap window, float scale, float corner, IReadOnlyList<Annotation> marks, ExportOptions options)
    {
        var whole = new Rect(0, 0, window.Width / scale, window.Height / scale);
        if (options.Backdrop != BackdropStyle.None) return AnnotationRenderer.Export(window, scale, whole, marks, options with { CornerRadius = MathF.Max(12, MathF.Max(corner, options.CornerRadius)) });
        float radius = MathF.Max(corner, options.CornerRadius);
        using var card = AnnotationRenderer.Export(window, scale, whole, marks, options with { CornerRadius = radius });
        int side = Margin(Side, scale), top = Margin(Top, scale), bottom = Margin(Bottom, scale);
        return Pixels.Render(new PixelSize(window.Width + side * 2, window.Height + top + bottom), scale, dc =>
        {
            var place = new Rect(side / scale, top / scale, whole.Width, whole.Height);
            dc.DrawBoxShadow(new RoundRect(place, radius), new BoxShadow(0, 10, 26, 0, Color.Black.WithAlpha(0.36f)));
            dc.DrawImage(card, place, ImageSampling.Nearest);
        });
    }

    public static int Margin(float points, float scale) => (int)MathF.Round(points * scale);
}
