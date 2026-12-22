using System.Runtime.InteropServices;

namespace OpenMSnip.Native;

public static unsafe partial class Win32
{
    public const uint ES_SYSTEM_REQUIRED = 1, ES_DISPLAY_REQUIRED = 2, ES_CONTINUOUS = 0x80000000;

    [StructLayout(LayoutKind.Sequential)]
    public struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { public delegate* unmanaged<nint, uint, nint, uint> Callback; public nint Context; }

    [LibraryImport("kernel32.dll")] public static partial uint SetThreadExecutionState(uint flags);
    [LibraryImport("powrprof.dll")] public static partial uint PowerRegisterSuspendResumeNotification(uint flags, DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS* recipient, out nint handle);
}

/// <summary>Tells when the computer is about to sleep.</summary>
public static unsafe class PowerEvents
{
    static readonly Lock s_lock = new();
    static Action? s_suspending;
    static bool s_registered;

    /// <summary>Raised on a thread of Windows. The computer sleeps about two seconds later, whether the handlers are done or not.</summary>
    public static event Action? Suspending
    {
        add { lock (s_lock) { s_suspending += value; Register(); } }
        remove { lock (s_lock) s_suspending -= value; }
    }

    static void Register()
    {
        if (s_registered) return;
        // The registration lasts as long as the process.
        var recipient = new Win32.DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { Callback = &OnPower };
        uint error = Win32.PowerRegisterSuspendResumeNotification(2, &recipient, out _);
        if (error != 0) Core.Log.Warn("power", $"Sleep is not reported ({error})");
        s_registered = true;
    }

    [UnmanagedCallersOnly]
    static uint OnPower(nint context, uint type, nint setting)
    {
        if (type == 4) RaiseSuspending();
        return 0;
    }

    /// <summary>Also called by tests.</summary>
    internal static void RaiseSuspending()
    {
        try { s_suspending?.Invoke(); } catch (Exception e) { Core.Log.Error("power", "A handler failed", e); }
    }
}
