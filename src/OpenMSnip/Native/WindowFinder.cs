using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Native;

public sealed record WindowInfo(nint Handle, PixelRect Bounds, string Title, IReadOnlyList<PixelRect> Children);

/// <summary>Snapshot of the windows on screen, front to back, taken just before the overlay covers them.</summary>
public static class WindowFinder
{
    /// <summary>True when the active program covers the whole display, taskbar included.</summary>
    public static unsafe bool IsFullScreen(Display d)
    {
        nint window = Win32.GetForegroundWindow();
        if (window == 0 || Win32.GetWindowRect(window, out var r) == 0) return false;
        Span<char> name = stackalloc char[64];
        int length;
        fixed (char* p = name) length = Win32.GetClassNameW(window, p, name.Length);
        // The desktop itself is as large as the display.
        if (name[..Math.Max(0, length)] is "Progman" or "WorkerW") return false;
        var b = r.ToPixelRect();
        bool covers = b.X <= d.Bounds.X && b.Y <= d.Bounds.Y && b.X + b.Width >= d.Bounds.X + d.Bounds.Width && b.Y + b.Height >= d.Bounds.Y + d.Bounds.Height;
        return covers && (Win32.GetWindowLongPtrW(window, Win32.GWL_STYLE) & Win32.WS_CAPTION) != Win32.WS_CAPTION;
    }

    [UnmanagedCallersOnly]
    static int Collect(nint hwnd, nint data)
    {
        GCHandle<List<nint>>.FromIntPtr(data).Target.Add(hwnd);
        return 1;
    }

    /// <summary>The windows of the desktop, or all windows inside of another one.</summary>
    static unsafe List<nint> Enumerate(nint? parent)
    {
        List<nint> found = [with(capacity: 256)];
        // SAFETY: Windows calls back only until these functions return, and the handle keeps the list alive for that long.
        using var handle = new GCHandle<List<nint>>(found);
        nint data = GCHandle<List<nint>>.ToIntPtr(handle);
        if (parent is { } p) Win32.EnumChildWindows(p, &Collect, data); else Win32.EnumWindows(&Collect, data);
        return found;
    }

    /// <summary>The windows of this program that are open, also when they are minimized.</summary>
    public static IEnumerable<nint> OwnVisible() => Enumerate(null).Where(w => Win32.GetWindowThreadProcessId(w, out uint process) != 0 && process == Environment.ProcessId && Win32.IsWindowVisible(w) != 0);

    public static List<WindowInfo> Snapshot(bool includeChildren)
    {
        uint self = (uint)Environment.ProcessId;
        List<WindowInfo> result = [with(capacity: 32)];
        foreach (nint hwnd in Enumerate(null))
        {
            if (Win32.IsWindowVisible(hwnd) == 0 || Win32.IsIconic(hwnd) != 0 || Win32.IsCloaked(hwnd)) continue;
            Win32.GetWindowThreadProcessId(hwnd, out uint pid);
            nint ex = Win32.GetWindowLongPtrW(hwnd, Win32.GWL_EXSTYLE);
            // Click-through layers (overlays of other tools) are not something the user can point at.
            if ((ex & Win32.WS_EX_TRANSPARENT) != 0 && (ex & Win32.WS_EX_LAYERED) != 0) continue;
            // A window that is missing in the frozen picture, such as the toolbar, cannot be chosen in it either.
            if (Win32.GetWindowDisplayAffinity(hwnd, out uint affinity) != 0 && affinity == Win32.WDA_EXCLUDEFROMCAPTURE) continue;
            if (Win32.ExtendedFrame(hwnd) is not { Width: > 20, Height: > 20 } frame) continue;
            var cls = Win32.ClassName(hwnd);
            if (pid == self && cls.Contains("Tray", StringComparison.OrdinalIgnoreCase)) continue;
            if (cls is "Progman" or "WorkerW") continue;
            result.Add(new WindowInfo(hwnd, frame, Win32.WindowText(hwnd), includeChildren ? Children(hwnd, frame) : []));
        }
        return result;
    }

    /// <summary>The visible parts of a window that are large enough to point at. Programs with thousands of them are cut off.</summary>
    static List<PixelRect> Children(nint window, PixelRect frame)
    {
        List<PixelRect> result = [];
        var all = CollectionsMarshal.AsSpan(Enumerate(window));
        foreach (nint child in all[..Math.Min(all.Length, 600)])
            if (Win32.IsWindowVisible(child) != 0 && Win32.GetWindowRect(child, out var r) != 0 && Intersect(r.ToPixelRect(), frame) is { Width: > 12, Height: > 12 } part)
                result.Add(part);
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
