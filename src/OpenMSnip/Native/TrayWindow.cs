using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace OpenMSnip.Native;

/// <summary>
/// Windows sends "TaskbarCreated" not only when Explorer has started again, but also when the scaling of the main display has changed.
/// The icon next to the clock is then still there, so that the library cannot add it once more, takes it for lost, and neither
/// changes nor removes it from then on: it would stay behind when the program ends. Here the old icon goes first.
/// </summary>
internal static unsafe partial class TrayWindow
{
    const int WindowProcedure = -4;
    const uint Delete = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct NOTIFYICONDATAW
    {
        public uint cbSize; public nint hWnd; public uint uID, uFlags, uCallbackMessage; public nint hIcon; public fixed char szTip[128];
        public uint dwState, dwStateMask; public fixed char szInfo[256]; public uint uVersion; public fixed char szInfoTitle[64]; public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }

    static uint s_taskbarCreated, s_icon;
    static nint s_window, s_library;

    /// <summary>Called after an icon was created. The library numbers its icons in the order of their creation.</summary>
    public static void Follow()
    {
        s_icon++;
        if (s_window != 0) return;
        nint found = 0;
        EnumThreadWindows(Win32.GetCurrentThreadId(), &Find, (nint)(&found));
        if (found == 0) return; // no real desktop
        fixed (char* name = "TaskbarCreated") s_taskbarCreated = RegisterWindowMessageW(name);
        s_window = found;
        s_library = Win32.SetWindowLongPtrW(found, WindowProcedure, (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&Receive);
    }

    [UnmanagedCallersOnly]
    static int Find(nint window, nint found)
    {
        if (Win32.ClassName(window) != "AwAUIMessageWindow") return 1;
        *(nint*)found = window;
        return 0;
    }

    [UnmanagedCallersOnly]
    static nint Receive(nint window, uint message, nint w, nint l)
    {
        if (message == s_taskbarCreated && message != 0)
        {
            var icon = new NOTIFYICONDATAW { cbSize = (uint)Unsafe.SizeOf<NOTIFYICONDATAW>(), hWnd = window, uID = s_icon };
            _ = Shell_NotifyIconW(Delete, &icon);
        }
        return CallWindowProcW(s_library, window, message, w, l);
    }

    [LibraryImport("user32.dll")] private static partial int EnumThreadWindows(uint thread, delegate* unmanaged<nint, nint, int> callback, nint data);
    [LibraryImport("user32.dll")] private static partial uint RegisterWindowMessageW(char* name);
    [LibraryImport("user32.dll")] private static partial nint CallWindowProcW(nint procedure, nint window, uint message, nint w, nint l);
    [LibraryImport("shell32.dll")] private static partial int Shell_NotifyIconW(uint message, NOTIFYICONDATAW* data);
}
