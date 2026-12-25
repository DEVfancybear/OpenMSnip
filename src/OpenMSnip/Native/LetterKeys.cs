using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

/// <summary>
/// Hands letters, digits and signs to a window of this program before other programs see them. Programs for typing Vietnamese and
/// other languages watch the keyboard too: they join letters that are pressed one after the other, keep the second one and send
/// Backspace instead. Where a letter is a command, it would be lost, and Backspace would delete something. Windows asks the watcher
/// first that came last, so this one is made anew each time that it is needed. No key is kept, and none goes to another program.
/// </summary>
public sealed class LetterKeys : IDisposable
{
    static volatile LetterKeys? s_current;
    readonly Func<nint, bool> _wants;
    /// <summary>
    /// The window that got a key which is still held, and when it was heard last. The rest of that key belongs to that window, also when
    /// the key opened another one, which must not take the repeats for new commands.
    /// </summary>
    static readonly (nint Window, long Time)[] s_held = new (nint, long)[256];
    /// <summary>Windows repeats a held key after a second at the latest. Later it is a new press, and its end was missed.</summary>
    const int Repeats = 1500;
    readonly ManualResetEventSlim _ready = new();
    uint _threadId;

    /// <summary>What a key does with the keyboard and the windows. Tests have neither.</summary>
    internal Func<int, bool> IsDown { get; init; } = static key => Win32.GetAsyncKeyState(key) < 0;
    internal Func<long> Now { get; init; } = static () => Environment.TickCount64;
    internal Func<nint> Front { get; init; } = Win32.GetForegroundWindow;
    internal Action<nint, uint, uint, nint> Post { get; init; } = static (window, message, key, data) => Win32.PostMessageW(window, message, key, data);

    /// <param name="wants">Whether the window in front takes letters as commands now. Runs on another thread.</param>
    internal LetterKeys(Func<nint, bool> wants) => _wants = wants;

    /// <summary>A window whose letters are commands gets them first as long as it is in front, except while a text is typed in it.</summary>
    public static void Serve(Window window) => _ = new Service(window);

    /// <summary>Whether a text is typed in the served window that is in front, or null when there is none.</summary>
    internal static bool? IsTyping => s_front?.Typing;
    static Service? s_front;

    sealed class Service
    {
        readonly Window _window;
        LetterKeys? _keys;
        bool _follows;
        /// <summary>Asked by the thread that listens.</summary>
        volatile bool _typing;
        public bool Typing => _typing;

        public Service(Window window)
        {
            _window = window;
            window.Activated += _ => Begin();
            window.Deactivated += _ => End();
            window.Closed += _ => End();
            if (window.IsActive) Begin();
        }

        static bool IsText(Element? element) => element is InputElement { InputType: not ("range" or "checkbox" or "radio" or "button" or "color") };

        void Begin()
        {
            s_front = this;
            // The window knows its focus only once it is shown. Without that, letters go their usual way.
            if (!_follows && _window.Host?.Root?.FocusManager is { } focus)
            {
                _follows = true;
                focus.FocusChanged += e => _typing = IsText(e.NewFocus);
                _typing = IsText(focus.FocusedElement);
            }
            if (_follows && _keys is null && _window.Hwnd() is not 0 and var own) _keys = Start(front => front == own && !_typing);
        }

        void End()
        {
            if (s_front == this) s_front = null;
            _keys?.Dispose();
            _keys = null;
        }
    }

    /// <summary>Begins to listen, without waiting for it.</summary>
    static LetterKeys Start(Func<nint, bool> wants)
    {
        var keys = new LetterKeys(wants);
        s_current = keys;
        new Thread(keys.Loop) { IsBackground = true, Name = "Letter keys" }.Start();
        return keys;
    }

    void Loop()
    {
        _threadId = Win32.GetCurrentThreadId();
        // SAFETY: a static function that never goes away, with the signature that Windows calls.
        nint hook = unsafe(Win32.SetWindowsHookExW(13, &OnKey, Win32.GetModuleHandleW(0), 0));
        if (hook == 0) Log.Warn("hook", "Letters go through other programs first, because Windows refused to hand them over");
        _ready.Set();
        Win32.MSG msg;
        while (unsafe(Win32.GetMessageW(&msg, 0, 0, 0)) > 0) { }
        if (hook != 0) Win32.UnhookWindowsHookEx(hook);
    }

    public void Dispose()
    {
        Interlocked.CompareExchange(ref s_current, null, this);
        _ready.Wait();
        Win32.PostThreadMessageW(_threadId, 0x12, 0, 0);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static nint OnKey(int code, nuint message, nint data)
    {
        if (code >= 0 && s_current is { } current)
        {
            // SAFETY: for these codes Windows passes the structure, which is valid during the call.
            var info = unsafe(*(Win32.KBDLLHOOKSTRUCT*)data);
            try
            {
                if (info.dwExtraInfo != InputSimulator.Mark && current.Takes((int)info.vkCode, info.scanCode, (info.flags & 1) != 0, up: message is 0x101 or 0x105))
                {
                    // Whoever watches the keyboard in this program still has to know: Ctrl, a letter and Ctrl is not Ctrl twice.
                    InputHook.Report(info, message);
                    return 1;
                }
            }
            catch (Exception e) { Log.Error("hook", "Handing over a letter failed", e); }
        }
        return Win32.CallNextHookEx(0, code, message, data);
    }

    /// <summary>Letters, digits and the signs that such programs use as well. Everything else goes its usual way.</summary>
    static bool IsLetter(int key) => key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDE;

    /// <summary>Whether the key was handed over, so that nobody else gets it.</summary>
    internal bool Takes(int key, uint scan, bool extended, bool up)
    {
        if (!IsLetter(key)) return false;
        long now = Now();
        nint owner = s_held[key].Window, data = (nint)(1 | (scan & 0xFF) << 16 | (extended ? 1u << 24 : 0));
        if (up)
        {
            if (owner == 0) return false;
            s_held[key] = default;
            Post(owner, 0x101, (uint)key, data | unchecked((nint)0xC0000000));
            return true;
        }
        if (owner != 0 && now - s_held[key].Time < Repeats)
        {
            s_held[key].Time = now;
            if (Front() == owner && _wants(owner)) Post(owner, 0x100, (uint)key, data | 1 << 30);
            return true;
        }
        s_held[key] = default;
        // With these it is a shortcut, which nobody joins with others. A key that is down already was pressed for somebody else.
        if (IsDown(0x11) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C) || IsDown(key)) return false;
        nint window = Front();
        if (window == 0 || !_wants(window)) return false;
        s_held[key] = (window, now);
        Post(window, 0x100, (uint)key, data);
        return true;
    }
}
