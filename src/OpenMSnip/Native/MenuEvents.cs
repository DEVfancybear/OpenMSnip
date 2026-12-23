using System.Runtime.InteropServices;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

/// <summary>Tells when a native menu of this program opens. The framework reports only what was chosen in it.</summary>
public static partial class MenuEvents
{
    static Action? s_opened;

    /// <summary>Call once on the UI thread, whose message loop delivers the event. It lasts as long as the program.</summary>
    public static void Watch(Action opened)
    {
        const uint popupStart = 6;
        s_opened = opened;
        // SAFETY: a static function that never goes away, with the signature that Windows calls.
        if (unsafe(Win32.SetWinEventHook(popupStart, popupStart, 0, &OnOpened, (uint)Environment.ProcessId, 0, 0)) == 0) Log.Warn("tray", "Watching the menu failed");
    }

    [UnmanagedCallersOnly]
    static void OnOpened(nint hook, uint type, nint hwnd, int target, int child, uint thread, uint time)
    {
        try { s_opened?.Invoke(); } catch (Exception e) { Log.Error("tray", "Handling the menu event failed", e); }
    }
}
