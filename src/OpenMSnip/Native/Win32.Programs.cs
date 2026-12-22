using System.Runtime.InteropServices;

namespace OpenMSnip.Native;

/// <summary>Calls about other programs and the clipboard.</summary>
public static partial class Win32
{
    [LibraryImport("kernel32.dll")] public static partial nint OpenProcess(uint access, int inherit, uint process);
    [LibraryImport("kernel32.dll")] public static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32.dll")] public static unsafe partial int QueryFullProcessImageNameW(nint process, uint flags, char* name, uint* length);
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int AssocIsDangerous(string extension);
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)] public static unsafe partial int AssocQueryStringW(uint flags, int what, string extension, string? verb, char* result, uint* length);
    [LibraryImport("user32.dll")] public static partial nint LoadCursorW(nint module, nint name);
    [LibraryImport("user32.dll")] public static unsafe partial nint SetWinEventHook(uint first, uint last, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> proc, uint process, uint thread, uint flags);
    [LibraryImport("user32.dll")] public static partial int UnhookWinEvent(nint hook);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial nint CreateWindowExW(uint exStyle, string className, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint parameter);
    [LibraryImport("user32.dll")] public static partial int OpenClipboard(nint owner);
    [LibraryImport("user32.dll")] public static partial int CloseClipboard();
    [LibraryImport("user32.dll")] public static partial int EmptyClipboard();
    [LibraryImport("user32.dll")] public static partial uint EnumClipboardFormats(uint previous);
    [LibraryImport("user32.dll")] public static partial nint GetClipboardData(uint format);
    [LibraryImport("user32.dll")] public static partial nint SetClipboardData(uint format, nint handle);
    [LibraryImport("user32.dll")] public static partial nint GetClipboardOwner();
    [LibraryImport("user32.dll")] public static partial int IsHungAppWindow(nint hwnd);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial uint RegisterClipboardFormatW(string name);
    [LibraryImport("kernel32.dll")] public static partial nint GlobalAlloc(uint flags, nuint size);
    [LibraryImport("kernel32.dll")] public static partial nint GlobalFree(nint handle);
    [LibraryImport("kernel32.dll")] public static partial nuint GlobalSize(nint handle);
    [LibraryImport("kernel32.dll")] public static unsafe partial void* GlobalLock(nint handle);
    [LibraryImport("kernel32.dll")] public static partial int GlobalUnlock(nint handle);
    [LibraryImport("gdi32.dll")] public static unsafe partial uint GetEnhMetaFileBits(nint file, uint size, byte* data);
    [LibraryImport("gdi32.dll")] public static unsafe partial nint SetEnhMetaFileBits(uint size, byte* data);
    [LibraryImport("gdi32.dll")] public static partial int DeleteEnhMetaFile(nint file);
}
