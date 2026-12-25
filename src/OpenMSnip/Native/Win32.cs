using System.Runtime.InteropServices;

namespace OpenMSnip.Native;

[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left, Top, Right, Bottom;
    public readonly AwAUI.PixelRect ToPixelRect() => new(Left, Top, Right - Left, Bottom - Top);
}

public static partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct MONITORINFOEXW { public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; public fixed char szDevice[32]; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant, bmiColors;
    }
    [StructLayout(LayoutKind.Sequential)] public struct CURSORINFO { public uint cbSize, flags; public nint hCursor; public POINT ptScreenPos; }
    [StructLayout(LayoutKind.Sequential)] public struct ICONINFO { public int fIcon; public uint xHotspot, yHotspot; public nint hbmMask, hbmColor; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }
    [StructLayout(LayoutKind.Sequential)] public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public nint hwnd; public uint message; public nuint wParam; public nint lParam; public uint time; public POINT pt; public uint lPrivate; }

    public const uint SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000;
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const nint WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000, WS_CAPTION = 0x00C00000;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    public const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
    public static readonly nint HWND_TOPMOST = -1, HWND_NOTOPMOST = -2;

    [LibraryImport("user32.dll")] public static unsafe partial int EnumDisplayMonitors(nint hdc, nint clip, delegate* unmanaged<nint, nint, RECT*, nint, int> callback, nint data);
    /// <summary>Only the fields that are used, at their places.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 220)] public struct DEVMODEW { [FieldOffset(68)] public ushort dmSize; [FieldOffset(184)] public uint dmDisplayFrequency; }
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static unsafe partial int EnumDisplaySettingsW(string device, int mode, DEVMODEW* settings);
    [LibraryImport("user32.dll")] public static unsafe partial int GetMonitorInfoW(nint monitor, MONITORINFOEXW* info);
    [LibraryImport("user32.dll")] public static partial nint MonitorFromPoint(POINT pt, uint flags);
    [LibraryImport("shcore.dll")] public static partial int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [LibraryImport("user32.dll")] public static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] public static unsafe partial nint CreateDIBSection(nint dc, BITMAPINFO* info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] public static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] public static partial int DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] public static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll", SetLastError = true)] public static partial int BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
    [LibraryImport("gdi32.dll")] public static partial int GdiFlush();
    [LibraryImport("user32.dll")] public static partial int GetCursorPos(out POINT p);
    [LibraryImport("user32.dll")] public static partial int SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] public static unsafe partial int GetCursorInfo(CURSORINFO* info);
    [LibraryImport("user32.dll")] public static partial int GetIconInfo(nint icon, out ICONINFO info);
    [LibraryImport("user32.dll")] public static partial int DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint step, nint brush, uint flags);
    [LibraryImport("user32.dll")] public static unsafe partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint data);
    [LibraryImport("user32.dll")] public static unsafe partial int EnumChildWindows(nint parent, delegate* unmanaged<nint, nint, int> callback, nint data);
    [LibraryImport("user32.dll")] public static partial int IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindowW(string? className, string? title);
    [LibraryImport("user32.dll")] public static partial int IsIconic(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int GetWindowRect(nint hwnd, out RECT rect);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [LibraryImport("user32.dll")] public static partial nint GetWindowLongPtrW(nint hwnd, int index);
    [LibraryImport("user32.dll")] public static partial nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [LibraryImport("user32.dll")] public static unsafe partial int GetWindowTextW(nint hwnd, char* text, int max);
    [LibraryImport("user32.dll")] public static unsafe partial int GetClassNameW(nint hwnd, char* text, int max);
    [LibraryImport("dwmapi.dll")] public static partial int DwmFlush();
    [LibraryImport("dwmapi.dll")] public static unsafe partial int DwmGetWindowAttribute(nint hwnd, uint attribute, void* value, uint size);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial int SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [LibraryImport("user32.dll")] public static partial int SetForegroundWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] public static partial nint WindowFromPoint(POINT p);
    [LibraryImport("user32.dll")] public static partial nint GetAncestor(nint hwnd, uint flags);
    [LibraryImport("user32.dll")] public static partial int SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll")] public static partial int SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [LibraryImport("user32.dll")] public static partial int GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    [LibraryImport("ole32.dll")] public static partial int CoIncrementMTAUsage(out nint cookie);
    [LibraryImport("user32.dll")] public static unsafe partial uint SendInput(uint count, INPUT* inputs, int size);
    /// <summary>When the input that is being handled was made, which can be long before a busy window gets to it.</summary>
    [LibraryImport("user32.dll")] public static partial int GetMessageTime();
    [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int vk);
    [LibraryImport("user32.dll")] private static partial int GetCurrentInputMessageSource(out InputSource source);
    struct InputSource { public uint Device, Origin; }
    /// <summary>Whether a program made the input that this thread is handling, and not a mouse or a keyboard.</summary>
    public static bool IsInputInjected() => GetCurrentInputMessageSource(out var source) != 0 && source.Origin == 2;
    [LibraryImport("user32.dll")] public static partial uint GetClipboardSequenceNumber();
    [LibraryImport("user32.dll", SetLastError = true)] public static unsafe partial nint SetWindowsHookExW(int id, delegate* unmanaged<int, nuint, nint, nint> proc, nint module, uint thread);
    [LibraryImport("user32.dll")] public static partial int UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] public static partial nint CallNextHookEx(nint hook, int code, nuint w, nint l);
    [LibraryImport("user32.dll")] public static unsafe partial int GetMessageW(MSG* msg, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll")] public static partial int PostMessageW(nint window, uint msg, nuint w, nint l);
    [LibraryImport("user32.dll")] public static partial int PostThreadMessageW(uint thread, uint msg, nuint w, nint l);
    [LibraryImport("kernel32.dll")] public static partial uint GetCurrentThreadId();
    [LibraryImport("kernel32.dll")] public static partial nint GetModuleHandleW(nint name);
    public const uint LR_SHARED = 0x8000, WM_SETICON = 0x80;
    [LibraryImport("user32.dll")] public static partial nint LoadImageW(nint module, nint name, uint type, int width, int height, uint flags);
    [LibraryImport("user32.dll")] public static partial nint SendMessageW(nint hwnd, uint msg, nuint w, nint l);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetricsForDpi(int index, uint dpi);
    [LibraryImport("user32.dll")] public static partial uint GetDpiForWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static unsafe partial int GetKeyNameTextW(int lParam, char* text, int size);
    [LibraryImport("winmm.dll")] public static partial uint timeBeginPeriod(uint ms);
    [LibraryImport("winmm.dll")] public static partial uint timeEndPeriod(uint ms);

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint Size, Time; }
    [LibraryImport("user32.dll")] private static partial int GetLastInputInfo(ref LASTINPUTINFO info);

    /// <summary>When mouse or keyboard were used last, in the milliseconds of Environment.TickCount.</summary>
    public static uint LastInput()
    {
        var info = new LASTINPUTINFO { Size = 8 };
        return GetLastInputInfo(ref info) != 0 ? info.Time : 0;
    }

    public static TimeSpan SinceInput() => TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - LastInput()));

    public static unsafe AwAUI.PixelRect? ExtendedFrame(nint hwnd)
    {
        RECT r;
        if (DwmGetWindowAttribute(hwnd, 9, &r, (uint)sizeof(RECT)) != 0 && GetWindowRect(hwnd, out r) == 0) return null;
        return r.ToPixelRect();
    }

    public static unsafe bool IsCloaked(nint hwnd)
    {
        int cloaked = 0;
        return DwmGetWindowAttribute(hwnd, 14, &cloaked, 4) == 0 && cloaked != 0;
    }

    public static unsafe string WindowText(nint hwnd)
    {
        char* buffer = stackalloc char[256];
        return new string(buffer, 0, GetWindowTextW(hwnd, buffer, 256));
    }

    public static unsafe string ClassName(nint hwnd)
    {
        char* buffer = stackalloc char[256];
        return new string(buffer, 0, GetClassNameW(hwnd, buffer, 256));
    }

    /// <summary>Tests put the pointer here instead of reading the real one.</summary>
    internal static POINT? SimulatedCursor;
    public static POINT CursorPosition { get { if (SimulatedCursor is { } simulated) return simulated; GetCursorPos(out var p); return p; } }
}
