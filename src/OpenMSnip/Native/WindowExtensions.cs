using AwAUI;
using AwAUI.UI;

namespace OpenMSnip.Native;

public static class WindowExtensions
{
    public static nint Hwnd(this Window w) => w.TryGetPlatformHandle() is { } h ? h.Handle : 0;

    /// <summary>Places a window in physical pixels, which stays correct across monitors with different scales.</summary>
    public static void SetPhysicalBounds(this Window w, PixelRect r, bool topmost = true)
    {
        nint hwnd = w.Hwnd();
        if (hwnd == 0) return;
        // The first move may change the window's DPI and make the framework resize it, so set the size again afterwards.
        for (int i = 0; i < 2; i++)
        {
            Win32.SetWindowPos(hwnd, topmost ? Win32.HWND_TOPMOST : 0, r.X, r.Y, r.Width, r.Height, Win32.SWP_NOACTIVATE | (topmost ? 0 : Win32.SWP_NOZORDER));
            Displays.Placed?.Invoke(hwnd);
        }
    }

    /// <summary>
    /// Moves a window without choosing its size. Windows adapts the size to the scale of the display. Logical start
    /// positions are ambiguous when displays have different scales, so windows are moved after they were opened.
    /// </summary>
    public static void MovePhysical(this Window w, int x, int y)
    {
        nint hwnd = w.Hwnd();
        if (hwnd == 0) return;
        for (int i = 0; i < 2; i++)
        {
            Win32.SetWindowPos(hwnd, 0, x, y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            Displays.Placed?.Invoke(hwnd);
        }
    }

    public static PixelRect PhysicalBounds(this Window w) => Win32.GetWindowRect(w.Hwnd(), out var r) != 0 ? r.ToPixelRect() : default;

    /// <summary>Above all other windows that stay on top, without taking the focus.</summary>
    public static void BringToTop(this Window w)
    {
        if (w.Hwnd() is var hwnd and not 0) Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    /// <summary>Hides the window from screen captures and recordings (Windows 10 2004 or later), and so also from everybody who
    /// controls this computer from afar. For windows that belong to a region being read; all others use <see cref="Unseen"/>.
    /// </summary>
    public static bool ExcludeFromCapture(this Window w, bool exclude = true)
    {
        nint hwnd = w.Hwnd();
        // Setting the same value again does nothing, and that is what ShowAgain needs.
        return Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_NONE) != 0 && (!exclude || Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_EXCLUDEFROMCAPTURE) != 0);
    }

    /// <summary>
    /// Shows a window that was hidden and is not part of captures. Windows 10 forgets half of that while a window is hidden:
    /// it would be a black area in every capture from then on, also in those of other programs.
    /// </summary>
    public static void ShowAgain(this Window w)
    {
        w.Show();
        w.LeaveOut();
    }

    /// <summary>
    /// Lets the mouse reach the windows below, also those of other programs. The framework's InputRegion does nothing on
    /// Windows, and WS_EX_TRANSPARENT works across processes only together with WS_EX_LAYERED.
    /// </summary>
    public static void SetClickThrough(this Window w, bool on = true)
    {
        nint hwnd = w.Hwnd();
        if (hwnd == 0) return;
        const nint both = Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED;
        nint style = Win32.GetWindowLongPtrW(hwnd, Win32.GWL_EXSTYLE);
        Win32.SetWindowLongPtrW(hwnd, Win32.GWL_EXSTYLE, on ? style | both : style & ~both);
        // A layered window stays invisible until it gets an opacity.
        if (on) Win32.SetLayeredWindowAttributes(hwnd, 0, 255, 2);
    }

    /// <summary>
    /// Takes the keyboard focus. Windows blocks a background process from doing so; a synthetic key press marks the
    /// process as the last one to receive input, which lifts the block.
    /// </summary>
    public static void ForceForeground(this Window w)
    {
        nint hwnd = w.Hwnd();
        if (hwnd == 0 || Win32.GetForegroundWindow() == hwnd) return;
        if (Win32.SetForegroundWindow(hwnd) == 0 || Win32.GetForegroundWindow() != hwnd)
        {
            Win32.INPUT down = new() { type = 1 }, up = new() { type = 1 };
            down.u.ki.wVk = up.u.ki.wVk = 0xE8; // unassigned key: no visible effect
            up.u.ki.dwFlags = 2;
            InputSimulator.Send(down, up);
            Win32.SetForegroundWindow(hwnd);
        }
        w.Activate();
    }
}
