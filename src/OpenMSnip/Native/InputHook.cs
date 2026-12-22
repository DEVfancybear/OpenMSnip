using System.Runtime.InteropServices;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

public enum MouseKind { Down, Up, Wheel, Move }
public readonly record struct MouseInput(MouseKind Kind, int Button, int X, int Y, int Delta);

/// <summary>
/// Watches mouse and keyboard input of the whole desktop. The keyboard only while recording with key display, or while a shortcut is set that has to be pressed twice.
/// Events are passed on to a handler in this process and never stored.
/// </summary>
public sealed unsafe class InputHook : IDisposable
{
    static Action<MouseInput>? s_mouse;
    static Action<int, bool>? s_keyboard;
    static readonly Lock s_lock = new();
    readonly Action<MouseInput>? _mouse;
    readonly Action<int, bool>? _keyboard;
    readonly Thread _thread;
    uint _threadId;

    /// <summary>Handlers run on the hook thread and must return quickly.</summary>
    public InputHook(Action<MouseInput>? mouse, Action<int, bool>? keyboard = null)
    {
        (_mouse, _keyboard) = (mouse, keyboard);
        lock (s_lock) { s_mouse += mouse; s_keyboard += keyboard; }
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "Input hook" };
        _thread.Start();
        ready.Wait();
    }

    void Loop(ManualResetEventSlim ready)
    {
        _threadId = Win32.GetCurrentThreadId();
        nint module = Win32.GetModuleHandleW(0);
        nint mouse = _mouse is null ? 0 : Win32.SetWindowsHookExW(14, &OnMouse, module, 0), keyboard = _keyboard is null ? 0 : Win32.SetWindowsHookExW(13, &OnKeyboard, module, 0);
        if (_mouse is not null && mouse == 0 || _keyboard is not null && keyboard == 0) Log.Warn("hook", "Installing an input hook failed");
        ready.Set();
        Win32.MSG msg;
        while (Win32.GetMessageW(&msg, 0, 0, 0) > 0) { }
        if (mouse != 0) Win32.UnhookWindowsHookEx(mouse);
        if (keyboard != 0) Win32.UnhookWindowsHookEx(keyboard);
    }

    // One hook per instance; only the first instance's hook reports, so that handlers do not run twice.
    static uint s_lastMouse;
    static int s_lastMouseMessage;

    [UnmanagedCallersOnly]
    static nint OnMouse(int code, nuint message, nint data)
    {
        if (code >= 0)
        {
            var info = (Win32.MSLLHOOKSTRUCT*)data;
            int m = (int)message;
            if (m == 0x200 || s_lastMouse != info->time || s_lastMouseMessage != m)
            {
                (s_lastMouse, s_lastMouseMessage) = (info->time, m);
                MouseInput? input = m switch
                {
                    0x200 => new(MouseKind.Move, 0, info->pt.X, info->pt.Y, 0),
                    0x201 or 0x204 or 0x207 => new(MouseKind.Down, (m - 0x201) / 3, info->pt.X, info->pt.Y, 0),
                    0x202 or 0x205 or 0x208 => new(MouseKind.Up, (m - 0x202) / 3, info->pt.X, info->pt.Y, 0),
                    0x20A => new(MouseKind.Wheel, 0, info->pt.X, info->pt.Y, (short)(info->mouseData >> 16)),
                    _ => null,
                };
                if (input is { } i) try { s_mouse?.Invoke(i); } catch (Exception e) { Log.Error("hook", "Mouse handler failed", e); }
            }
        }
        return Win32.CallNextHookEx(0, code, message, data);
    }

    static (uint Time, uint Key, nuint Message) s_lastKey;

    [UnmanagedCallersOnly]
    static nint OnKeyboard(int code, nuint message, nint data)
    {
        if (code >= 0)
        {
            var info = (Win32.KBDLLHOOKSTRUCT*)data;
            var now = (info->time, info->vkCode, message);
            if (s_lastKey != now)
            {
                s_lastKey = now;
                try { s_keyboard?.Invoke((int)info->vkCode, message is 0x100 or 0x104); } catch (Exception e) { Log.Error("hook", "Keyboard handler failed", e); }
            }
        }
        return Win32.CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        lock (s_lock) { s_mouse -= _mouse; s_keyboard -= _keyboard; }
        Win32.PostThreadMessageW(_threadId, 0x12, 0, 0);
    }
}
