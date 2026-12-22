using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip;

/// <summary>The app icon: a selection frame around a cut corner. Drawn, so every size stays sharp.</summary>
public static class AppIcon
{
    public static Bitmap Bitmap(int size) => Core.Pixels.Render(new PixelSize(size, size), 1, dc => Draw(dc, size));

    public static void Draw(DrawingContext dc, float size)
    {
        float u = size / 32;
        dc.FillRoundRect(new RoundRect(new Rect(u, u, 30 * u, 30 * u), 8 * u), new LinearGradientBrush(new Point(0, 0), new Point(size, size), [new GradientStop(0, Color.Parse("#4f8cff")), new GradientStop(1, Color.Parse("#6d4be8"))]));
        var pen = new Stroke(2.6f * u, StrokeCap.Round, StrokeJoin.Round);
        void Corner(float x, float y, float dx, float dy) => dc.StrokePath(new PathBuilder().MoveTo(new Point(x * u, (y + dy) * u)).LineTo(new Point(x * u, y * u)).LineTo(new Point((x + dx) * u, y * u)).ToPath(), Color.White, pen);
        Corner(8, 8, 5, 5); Corner(24, 8, -5, 5); Corner(8, 24, 5, -5); Corner(24, 24, -5, -5);
        dc.FillCircle(new Point(16 * u, 16 * u), 3.4f * u, Color.White);
    }
}
