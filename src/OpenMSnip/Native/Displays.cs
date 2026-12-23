using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Native;

/// <summary>A monitor in physical pixels of the virtual desktop. Scale is physical pixels per logical point.</summary>
public sealed record Display(nint Handle, string Name, PixelRect Bounds, PixelRect WorkArea, float Scale, bool Primary)
{
    public Size LogicalSize => new(Bounds.Width / Scale, Bounds.Height / Scale);
    public bool Contains(int x, int y) => x >= Bounds.X && y >= Bounds.Y && x < Bounds.X + Bounds.Width && y < Bounds.Y + Bounds.Height;
    public Point ToLocal(int x, int y) => new((x - Bounds.X) / Scale, (y - Bounds.Y) / Scale);
    public PixelRect ToPhysical(Rect local)
    {
        int x0 = (int)MathF.Round(local.X * Scale), y0 = (int)MathF.Round(local.Y * Scale);
        return new PixelRect(Bounds.X + x0, Bounds.Y + y0, Math.Max(1, (int)MathF.Round(local.Right * Scale) - x0), Math.Max(1, (int)MathF.Round(local.Bottom * Scale) - y0));
    }
    public Rect ToLocal(PixelRect r) => new((r.X - Bounds.X) / Scale, (r.Y - Bounds.Y) / Scale, r.Width / Scale, r.Height / Scale);
}

public static class Displays
{
    /// <summary>Tests put another arrangement here. "Placed" then does what Windows does when a window arrives on a display.</summary>
    internal static IReadOnlyList<Display>? Simulated;
    internal static Action<nint>? Placed;

    [ThreadStatic] static List<Display>? t_found;

    public static unsafe IReadOnlyList<Display> All()
    {
        if (Simulated is { } simulated) return simulated;
        var found = t_found = [];
        Win32.EnumDisplayMonitors(0, 0, &OnMonitor, 0);
        t_found = null;
        return found;
    }

    [UnmanagedCallersOnly]
    static unsafe int OnMonitor(nint monitor, nint dc, RECT* rect, nint data)
    {
        if (Describe(monitor) is { } d) t_found?.Add(d);
        return 1;
    }

    static unsafe Display? Describe(nint monitor)
    {
        Win32.MONITORINFOEXW info;
        info.cbSize = (uint)sizeof(Win32.MONITORINFOEXW);
        if (Win32.GetMonitorInfoW(monitor, &info) == 0) return null;
        float scale = Win32.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96f : 1;
        return new Display(monitor, new string(info.szDevice), info.rcMonitor.ToPixelRect(), info.rcWork.ToPixelRect(), scale, (info.dwFlags & 1) != 0);
    }

    /// <summary>Pictures a second of the fastest display, or 0 when it is not known.</summary>
    public static unsafe int FastestRate()
    {
        if (Simulated is not null) return 0;
        int fastest = 0;
        foreach (var display in All())
        {
            Win32.DEVMODEW mode = default;
            mode.dmSize = (ushort)sizeof(Win32.DEVMODEW);
            // 0 and 1 stand for "whatever the display does by itself".
            if (Win32.EnumDisplaySettingsW(display.Name, -1, &mode) != 0 && mode.dmDisplayFrequency > 1) fastest = Math.Max(fastest, WholeRate((int)mode.dmDisplayFrequency));
        }
        return fastest;
    }

    /// <summary>Windows cuts rates like 59.94 off.</summary>
    internal static int WholeRate(int rate) => (rate + 1) % 10 == 0 || (rate + 1) % 12 == 0 ? rate + 1 : rate;

    public static Display At(int x, int y) => Simulated is { } simulated ? Nearest(simulated, x, y) : Describe(Win32.MonitorFromPoint(new POINT { X = x, Y = y }, 2)) ?? All()[0];
    public static Display UnderCursor() { var p = Win32.CursorPosition; return At(p.X, p.Y); }

    internal static Display Nearest(IReadOnlyList<Display> displays, int x, int y) => displays.MinBy(d =>
    {
        long dx = Math.Max(0, Math.Max(d.Bounds.X - x, x - (d.Bounds.X + d.Bounds.Width - 1))), dy = Math.Max(0, Math.Max(d.Bounds.Y - y, y - (d.Bounds.Y + d.Bounds.Height - 1)));
        return dx * dx + dy * dy;
    })!;
}
