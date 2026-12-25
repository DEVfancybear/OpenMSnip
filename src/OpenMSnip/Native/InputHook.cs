using System.Runtime.InteropServices;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

public enum MouseKind { Down, Up, Wheel, Move }
public readonly record struct MouseInput(MouseKind Kind, int Button, int X, int Y, int Delta);

/// <summary>
/// Watches the mouse of the whole desktop and, only while keys are displayed in a recording, the bar for selected text is open or a
/// shortcut is set that has to be pressed twice, the keyboard. Can also tell when the keyboard focus moves to another place.
/// Events are passed on to a handler in this process and never stored.
/// </summary>
public sealed class InputHook : IDisposable
{
    static Action<MouseInput>? s_mouse;
    static Action<int, bool>? s_keyboard;
    static Action<nint>? s_focus;
    static readonly Lock s_lock = new();
    readonly Action<MouseInput>? _mouse;
    readonly Action<int, bool>? _keyboard;
    readonly Action<nint>? _focus;
    readonly Thread _thread;
    uint _threadId;

    /// <summary>Handlers run on the hook thread and must return quickly.</summary>
    public InputHook(Action<MouseInput>? mouse, Action<int, bool>? keyboard = null, Action<nint>? focus = null)
    {
        (_mouse, _keyboard, _focus) = (mouse, keyboard, focus);
        lock (s_lock) { s_mouse += mouse; s_keyboard += keyboard; s_focus += focus; }
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "Input hook" };
        _thread.Start();
        ready.Wait();
    }

    void Loop(ManualResetEventSlim ready)
    {
        _threadId = Win32.GetCurrentThreadId();
        nint module = Win32.GetModuleHandleW(0);
        // SAFETY: static functions that never go away, with the signature that Windows calls.
        nint mouse = _mouse is null ? 0 : unsafe(Win32.SetWindowsHookExW(14, &OnMouse, module, 0)), keyboard = _keyboard is null ? 0 : unsafe(Win32.SetWindowsHookExW(13, &OnKeyboard, module, 0));
        // Another window, and another control inside a window.
        nint window = _focus is null ? 0 : unsafe(Win32.SetWinEventHook(3, 3, 0, &OnFocus, 0, 0, 0)), control = _focus is null ? 0 : unsafe(Win32.SetWinEventHook(0x8005, 0x8005, 0, &OnFocus, 0, 0, 0));
        if (_mouse is not null && mouse == 0 || _keyboard is not null && keyboard == 0) Log.Warn("hook", "Installing an input hook failed");
        ready.Set();
        Win32.MSG msg;
        while (unsafe(Win32.GetMessageW(&msg, 0, 0, 0)) > 0) { }
        if (mouse != 0) Win32.UnhookWindowsHookEx(mouse);
        if (keyboard != 0) Win32.UnhookWindowsHookEx(keyboard);
        if (window != 0) Win32.UnhookWinEvent(window);
        if (control != 0) Win32.UnhookWinEvent(control);
    }

    // One hook per instance; only the first instance's hook reports, so that handlers do not run twice.
    static uint s_lastMouse;
    static int s_lastMouseMessage;
    static (uint Time, uint Key, nuint Message) s_lastKey;

    [UnmanagedCallersOnly]
    static nint OnMouse(int code, nuint message, nint data)
    {
        if (code >= 0)
        {
            // SAFETY: for these codes Windows passes the structure, which is valid during the call.
            var info = unsafe(*(Win32.MSLLHOOKSTRUCT*)data);
            int m = (int)message;
            if (m == 0x200 || s_lastMouse != info.time || s_lastMouseMessage != m)
            {
                (s_lastMouse, s_lastMouseMessage) = (info.time, m);
                MouseInput? input = m switch
                {
                    0x200 => new(MouseKind.Move, 0, info.pt.X, info.pt.Y, 0),
                    0x201 or 0x204 or 0x207 => new(MouseKind.Down, (m - 0x201) / 3, info.pt.X, info.pt.Y, 0),
                    0x202 or 0x205 or 0x208 => new(MouseKind.Up, (m - 0x202) / 3, info.pt.X, info.pt.Y, 0),
                    0x20A => new(MouseKind.Wheel, 0, info.pt.X, info.pt.Y, (short)(info.mouseData >> 16)),
                    _ => null,
                };
                if (input is { } i) try { s_mouse?.Invoke(i); } catch (Exception e) { Log.Error("hook", "Mouse handler failed", e); }
            }
        }
        return Win32.CallNextHookEx(0, code, message, data);
    }


    [UnmanagedCallersOnly]
    static nint OnKeyboard(int code, nuint message, nint data)
    {
        if (code >= 0)
        {
            // SAFETY: see above.
            var info = unsafe(*(Win32.KBDLLHOOKSTRUCT*)data);
            Report(info, message);
        }
        return Win32.CallNextHookEx(0, code, message, data);
    }

    internal static void Report(in Win32.KBDLLHOOKSTRUCT info, nuint message)
    {
        // Keys that the app presses itself are no input of the user.
        if (info.dwExtraInfo == InputSimulator.Mark || s_lastKey == (info.time, info.vkCode, message)) return;
        s_lastKey = (info.time, info.vkCode, message);
        try { s_keyboard?.Invoke((int)info.vkCode, message is 0x100 or 0x104); } catch (Exception e) { Log.Error("hook", "Keyboard handler failed", e); }
    }

    [UnmanagedCallersOnly]
    static void OnFocus(nint hook, uint kind, nint window, int item, int child, uint thread, uint time)
    {
        try { s_focus?.Invoke(window); } catch (Exception e) { Log.Error("hook", "Focus handler failed", e); }
    }

    public void Dispose()
    {
        lock (s_lock) { s_mouse -= _mouse; s_keyboard -= _keyboard; s_focus -= _focus; }
        Win32.PostThreadMessageW(_threadId, 0x12, 0, 0);
    }
}
