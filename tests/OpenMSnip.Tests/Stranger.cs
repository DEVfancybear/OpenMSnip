using OpenMSnip.Native;

namespace OpenMSnip.Tests;

/// <summary>Watches the keyboard like a program for typing Vietnamese, which knows nothing about OpenMSnip. Changes nothing.</summary>
sealed class Stranger : IDisposable
{
    static readonly HashSet<int> s_seen = [];
    readonly ManualResetEventSlim _ready = new();
    uint _threadId;

    public Stranger()
    {
        new Thread(Loop) { IsBackground = true }.Start();
        _ready.Wait();
    }

    public void Forget() { lock (s_seen) s_seen.Clear(); }
    public bool Saw(params ReadOnlySpan<char> keys) { lock (s_seen) { foreach (char key in keys) if (s_seen.Contains(key)) return true; return false; } }
    public bool SawAll(string keys) { lock (s_seen) return keys.All(key => s_seen.Contains(key)); }

    void Loop()
    {
        _threadId = Win32.GetCurrentThreadId();
        // SAFETY: a static function that never goes away, with the signature that Windows calls.
        nint hook = unsafe(Win32.SetWindowsHookExW(13, &OnKey, Win32.GetModuleHandleW(0), 0));
        _ready.Set();
        Win32.MSG msg;
        while (unsafe(Win32.GetMessageW(&msg, 0, 0, 0)) > 0) { }
        if (hook != 0) Win32.UnhookWindowsHookEx(hook);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static nint OnKey(int code, nuint message, nint data)
    {
        // SAFETY: for these codes Windows passes the structure, which is valid during the call.
        if (code >= 0 && message is 0x100 or 0x104) lock (s_seen) s_seen.Add((int)unsafe(((Win32.KBDLLHOOKSTRUCT*)data)->vkCode));
        return Win32.CallNextHookEx(0, code, message, data);
    }

    public void Dispose() { Forget(); Win32.PostThreadMessageW(_threadId, 0x12, 0, 0); }
}
