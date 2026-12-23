using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Native;

namespace OpenMSnip;

/// <summary>
/// The app icon: a picture, two peaks like the M of the name and a sun, inside the corners of a selection. Drawn, so every size
/// stays sharp. The small sizes of the tray and of lists have a drawing of their own, whose edges lie between the pixels.
/// </summary>
public static class AppIcon
{
    static readonly Color s_from = Color.Parse("#22a5ff"), s_to = Color.Parse("#3f3ce8"), s_sun = Color.Parse("#ffc53d");

    public static Bitmap Bitmap(int size) => Core.Pixels.Render(new PixelSize(size, size), 1, dc => Draw(dc, size));

    /// <summary>
    /// Gives a window the icons of the program file. The framework only scales one bitmap, which blurs the small one in the title.
    /// The tests have no icon in their file and keep that one.
    /// </summary>
    public static void Give(Window window)
    {
        const int programIcon = 32512, bigWidth = 11, smallWidth = 49;
        nint hwnd = window.Hwnd(), module = Win32.GetModuleHandleW(0);
        foreach (var (kind, metric) in (ReadOnlySpan<(uint, int)>)[(0, smallWidth), (1, bigWidth)])
        {
            int size = Win32.GetSystemMetricsForDpi(metric, Win32.GetDpiForWindow(hwnd));
            if (Win32.LoadImageW(module, programIcon, 1, size, size, Win32.LR_SHARED) is not 0 and nint icon) Win32.SendMessageW(hwnd, Win32.WM_SETICON, kind, icon);
        }
    }

    /// <summary>The icon next to the clock, in the size that Windows shows it. A recording adds a red dot.</summary>
    public static Bitmap Tray(bool recording) => Tray(Math.Max(16, Win32.GetSystemMetrics(49)), recording);

    public static Bitmap Tray(int size, bool recording) => Core.Pixels.Render(new PixelSize(size, size), 1, dc =>
    {
        Draw(dc, size);
        if (!recording) return;
        float u = size / 32f;
        dc.FillCircle(new Point(22 * u, 22 * u), 10 * u, Color.White);
        dc.FillCircle(new Point(22 * u, 22 * u), 7.5f * u, Color.Parse("#ef4444"));
    });

    public static void Draw(DrawingContext dc, float size)
    {
        var tile = new LinearGradientBrush(new Point(0, 0), new Point(size, size), [new GradientStop(0, s_from), new GradientStop(1, s_to)]);
        if (size < 32) Small(dc, (int)size, tile); else Large(dc, size / 32, tile);
    }

    static void Large(DrawingContext dc, float u, Brush tile)
    {
        dc.FillRoundRect(new RoundRect(new Rect(u, u, 30 * u, 30 * u), 7.5f * u), tile);
        var pen = new Stroke(2 * u, StrokeCap.Round, StrokeJoin.Round);
        void Corner(float x, float y, float dx, float dy) => dc.StrokePath(new PathBuilder().MoveTo(x * u, (y + dy) * u).LineTo(x * u, y * u).LineTo((x + dx) * u, y * u).ToPath(), Color.White, pen);
        Corner(6, 6, 5, 5); Corner(26, 6, -5, 5); Corner(6, 26, 5, -5); Corner(26, 26, -5, -5);
        dc.FillPath(new PathBuilder().MoveTo(8.6f * u, 23 * u).LineTo(13.4f * u, 12.4f * u).LineTo(16.5f * u, 18 * u).LineTo(19 * u, 14.2f * u).LineTo(23.4f * u, 23 * u).Close().ToPath(), Color.White);
        dc.FillCircle(new Point(20.8f * u, 10.4f * u), 1.9f * u, s_sun);
    }

    static void Small(DrawingContext dc, int size, Brush tile)
    {
        float Snap(float part) => MathF.Round(part * size);
        dc.FillRoundRect(new RoundRect(new Rect(0, 0, size, size), Snap(0.22f)), tile);
        float near = Snap(0.13f), far = size - near, length = Snap(0.25f), width = Math.Max(1, MathF.Floor(size * 0.085f));
        foreach (float x in (ReadOnlySpan<float>)[near, far - length]) foreach (float y in (ReadOnlySpan<float>)[near, far - width]) dc.FillRect(new Rect(x, y, length, width), Color.White);
        foreach (float x in (ReadOnlySpan<float>)[near, far - width]) foreach (float y in (ReadOnlySpan<float>)[near, far - length]) dc.FillRect(new Rect(x, y, width, length), Color.White);
        float bottom = far - width - 1, left = near + width + 1, right = size - left;
        dc.FillPath(new PathBuilder().MoveTo(left, bottom).LineTo(left + (right - left) * 0.34f, Snap(0.33f)).LineTo(size * 0.54f, Snap(0.56f)).LineTo(size * 0.66f, Snap(0.44f)).LineTo(right, bottom).Close().ToPath(), Color.White);
        float sun = Math.Max(2, Snap(0.12f));
        dc.FillRect(new Rect(right - sun, left, sun, sun), s_sun);
    }
}
