using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

/// <summary>Pictures of single windows. The window draws itself, so it may be covered by others.</summary>
public static partial class WindowPicture
{
    [LibraryImport("user32.dll")] internal static partial int PrintWindow(nint hwnd, nint dc, uint flags);
    [LibraryImport("user32.dll")] private static partial int IsZoomed(nint hwnd);

    /// <summary>Null when the window is gone, does not answer or hides its content from other programs. Call it in the background.</summary>
    public static Bitmap? Capture(nint hwnd)
    {
        if (Win32.GetWindowRect(hwnd, out var r) == 0 || Win32.ExtendedFrame(hwnd) is not { Width: > 0, Height: > 0 } frame) return null;
        var outer = r.ToPixelRect();
        if (outer.Width <= 0 || outer.Height <= 0) return null;
        using var grabber = new ScreenCapture.Grabber(outer.Width, outer.Height);
        if (!grabber.GrabWindow(hwnd)) return null;
        using var all = grabber.ToBitmap();
        // The invisible border around the frame is where Windows lets the user resize the window.
        var visible = WindowFinder.Intersect(new PixelRect(frame.X - outer.X, frame.Y - outer.Y, frame.Width, frame.Height), new PixelRect(0, 0, outer.Width, outer.Height));
        return visible is { Width: > 0, Height: > 0 } && !IsEmpty(all) ? all.Crop(visible) : null;
    }

    /// <summary>Programs that refuse deliver one flat black picture.</summary>
    static bool IsEmpty(Bitmap b)
    {
        for (int y = 0; y < b.Height; y++) if (MemoryMarshal.Cast<byte, uint>(b.GetRow(y))[..b.Width].ContainsAnyExcept(0xFF000000u)) return false;
        return true;
    }

    /// <summary>Radius of the window corners in points. Only Windows 11 rounds them, and a program can turn that off.</summary>
    public static unsafe float Corner(nint hwnd)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || IsZoomed(hwnd) != 0) return 0;
        int preference = 0;
        Win32.DwmGetWindowAttribute(hwnd, 33, &preference, sizeof(int));
        bool framed = (Win32.GetWindowLongPtrW(hwnd, -16) & 0x00C40000) != 0;
        return preference switch { 1 => 0, 2 => 8, 3 => 4, _ => framed ? 8 : 0 };
    }
}
