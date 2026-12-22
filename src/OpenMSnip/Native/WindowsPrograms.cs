using AwAUI;
using AwAUI.Platform;

namespace OpenMSnip.Native;

/// <summary>The programs on the desktop of the user.</summary>
sealed class WindowsPrograms : IOtherPrograms
{
    const int TextCursor = 32513, Ancestor = 2;
    const uint QueryLimitedInformation = 0x1000;

    public IRawClipboard Clipboard { get; } = new WindowsClipboard();

    public ActiveProgram Active
    {
        get
        {
            nint window = Win32.GetForegroundWindow();
            Win32.GetWindowThreadProcessId(window, out uint process);
            return new(window, (int)process, NameOf(process), Win32.ClassName(window));
        }
    }

    public string NameOf(nint window) => Win32.GetWindowThreadProcessId(window, out uint process) == 0 ? "" : NameOf(process);

    static unsafe string NameOf(uint process)
    {
        nint handle = Win32.OpenProcess(QueryLimitedInformation, 0, process);
        if (handle == 0) return "";
        char* name = stackalloc char[1024];
        uint length = 1024;
        bool ok = Win32.QueryFullProcessImageNameW(handle, 0, name, &length) != 0;
        Win32.CloseHandle(handle);
        return ok ? Path.GetFileNameWithoutExtension(new string(name, 0, (int)length)) : "";
    }

    public nint WindowAt(int x, int y) => Win32.GetAncestor(Win32.WindowFromPoint(new POINT { X = x, Y = y }), Ancestor);
    public PixelRect BoundsOf(nint window) => Win32.GetWindowRect(window, out var r) != 0 ? r.ToPixelRect() : default;

    public unsafe bool TextPointer
    {
        get
        {
            var info = new Win32.CURSORINFO { cbSize = (uint)sizeof(Win32.CURSORINFO) };
            return Win32.GetCursorInfo(&info) != 0 && info.hCursor != 0 && info.hCursor == Win32.LoadCursorW(0, TextCursor);
        }
    }

    public KeyModifiers Modifiers
    {
        get
        {
            var held = KeyModifiers.None;
            foreach (var (key, flag) in ((int, KeyModifiers)[])[(InputSimulator.Control, KeyModifiers.Control), (InputSimulator.Shift, KeyModifiers.Shift), (InputSimulator.Alt, KeyModifiers.Alt), (InputSimulator.LeftWin, KeyModifiers.Meta), (InputSimulator.RightWin, KeyModifiers.Meta)])
                if ((Win32.GetAsyncKeyState(key) & 0x8000) != 0) held |= flag;
            return held;
        }
    }

    public SelectionReading Read(int limit)
    {
        using var uia = Uia.Create();
        return uia?.ReadSelection(limit) ?? new SelectionReading.Unknown();
    }

    public bool FocusIsTerminal()
    {
        using var uia = Uia.Create();
        return uia?.FocusIsTerminal() == true;
    }

    public Task PressAsync(char key) => InputSimulator.ControlKeyAsync(key);
    public void Activate(nint window) => Win32.SetForegroundWindow(window);
    public bool MayRun(string extension) => Win32.AssocIsDangerous(extension) != 0;

    public unsafe string? DefaultProgram(string extension)
    {
        const int Executable = 2;
        char* path = stackalloc char[1024];
        uint length = 1024;
        return extension.Length > 1 && Win32.AssocQueryStringW(0, Executable, extension, "open", path, &length) == 0 ? Path.GetFileNameWithoutExtension(new string(path)) : null;
    }

    public IDisposable Watch(Action<MouseInput>? mouse, Action<int, bool>? key, Action<nint>? focus) => new InputHook(mouse, key, focus);
}
