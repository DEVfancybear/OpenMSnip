using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Native;

public sealed record WindowInfo(nint Handle, PixelRect Bounds, string Title, IReadOnlyList<PixelRect> Children);

/// <summary>Snapshot of the windows on screen, front to back, taken just before the overlay covers them.</summary>
public static unsafe class WindowFinder
{

    /// <summary>True when the active program covers the whole display, taskbar included.</summary>
    public static bool IsFullScreen(Display d)
    {
        nint window = Win32.GetForegroundWindow();
        if (window == 0 || Win32.GetWindowRect(window, out var r) == 0) return false;
        Span<char> name = stackalloc char[64];
        int length;
        fixed (char* p = name) length = Win32.GetClassNameW(window, p, name.Length);
        // The desktop itself is as large as the display.
        if (name[..Math.Max(0, length)] is "Progman" or "WorkerW") return false;
        var b = r.ToPixelRect();
        return b.X <= d.Bounds.X && b.Y <= d.Bounds.Y && b.X + b.Width >= d.Bounds.X + d.Bounds.Width && b.Y + b.Height >= d.Bounds.Y + d.Bounds.Height && Win32.GetWindowLongPtrW(window, -16) is var style && (style & 0x00C00000) != 0x00C00000;
    }
    sealed class Collector { public List<nint> Handles = []; }

    [UnmanagedCallersOnly]
    static int Collect(nint hwnd, nint data)
    {
        ((Collector)GCHandle.FromIntPtr(data).Target!).Handles.Add(hwnd);
        return 1;
    }

    static List<nint> Enumerate(nint? parent)
    {
        var collector = new Collector();
        var handle = GCHandle.Alloc(collector);
        try
        {
            if (parent is { } p) Win32.EnumChildWindows(p, &Collect, GCHandle.ToIntPtr(handle)); else Win32.EnumWindows(&Collect, GCHandle.ToIntPtr(handle));
        }
        finally { handle.Free(); }
        return collector.Handles;
    }

    public static List<WindowInfo> Snapshot(bool includeChildren)
    {
        uint self = (uint)Environment.ProcessId;
        var result = new List<WindowInfo>();
        foreach (nint hwnd in Enumerate(null))
        {
            if (Win32.IsWindowVisible(hwnd) == 0 || Win32.IsIconic(hwnd) != 0 || Win32.IsCloaked(hwnd)) continue;
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            nint ex = Win32.GetWindowLongPtrW(hwnd, Win32.GWL_EXSTYLE);
            // Click-through layers (overlays of other tools) are not something the user can point at.
            if ((ex & Win32.WS_EX_TRANSPARENT) != 0 && (ex & Win32.WS_EX_LAYERED) != 0) continue;
            if (Win32.ExtendedFrame(hwnd) is not { Width: > 20, Height: > 20 } frame) continue;
            var cls = Win32.ClassName(hwnd);
            if (pid == self && cls.Contains("Tray", StringComparison.OrdinalIgnoreCase)) continue;
            if (cls is "Progman" or "WorkerW") continue;
            var children = new List<PixelRect>();
            if (includeChildren)
                foreach (nint child in Enumerate(hwnd).Take(600))
                    if (Win32.IsWindowVisible(child) != 0 && Win32.GetWindowRect(child, out var r) != 0 && r.Right - r.Left > 12 && r.Bottom - r.Top > 12)
                        children.Add(Intersect(r.ToPixelRect(), frame));
            result.Add(new WindowInfo(hwnd, frame, Win32.WindowText(hwnd), [.. children.Where(c => c.Width > 12 && c.Height > 12)]));
        }
        return result;
    }

    public static PixelRect Intersect(PixelRect a, PixelRect b)
    {
        int x0 = Math.Max(a.X, b.X), y0 = Math.Max(a.Y, b.Y);
        return new PixelRect(x0, y0, Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - x0), Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - y0));
    }

    public static bool Contains(PixelRect r, int x, int y) => x >= r.X && y >= r.Y && x < r.X + r.Width && y < r.Y + r.Height;

    public static WindowInfo? At(IReadOnlyList<WindowInfo> windows, int x, int y)
    {
        foreach (var w in windows) if (Contains(w.Bounds, x, y)) return w;
        return null;
    }
}
