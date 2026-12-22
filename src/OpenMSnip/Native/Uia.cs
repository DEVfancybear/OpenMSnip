using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Native;

/// <summary>
/// The few UI Automation calls the app needs, made through COM vtable slots (order from UIAutomationClient.idl).
/// All calls may block on another process, so use a background thread.
/// </summary>
public sealed unsafe partial class Uia : IDisposable
{
    static readonly Guid s_clsid = new("ff48dba4-60ef-4201-aa87-54103eef594e"), s_iid = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
    const int TextPatternId = 10014, ScopeChildren = 2;
    nint _automation;

    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint result);
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint mode);

    public static Uia? Create()
    {
        CoInitializeEx(0, 0);
        return CoCreateInstance(s_clsid, 0, 1, s_iid, out nint p) >= 0 ? new Uia { _automation = p } : null;
    }

    static void** V(nint p) => *(void***)p;
    static void Free(ref nint p) { if (p != 0) Marshal.Release(p); p = 0; }
    public void Dispose() => Free(ref _automation);

    static PixelRect? Bounds(nint element)
    {
        RECT r;
        return ((delegate* unmanaged<nint, RECT*, int>)V(element)[43])(element, &r) >= 0 ? r.ToPixelRect() : null;
    }

    static bool Flag(nint element, int slot)
    {
        int value = 0;
        return ((delegate* unmanaged<nint, int*, int>)V(element)[slot])(element, &value) >= 0 && value != 0;
    }

    /// <summary>Rectangles of the nested controls under a point, outermost first.</summary>
    public List<PixelRect> ControlPath(nint hwnd, int x, int y, int maxDepth, CancellationToken cancel)
    {
        var path = new List<PixelRect>();
        nint element = 0, condition = 0;
        try
        {
            if (((delegate* unmanaged<nint, nint, nint*, int>)V(_automation)[6])(_automation, hwnd, &element) < 0 || element == 0) return path;
            // Slot 18 is ControlViewCondition: elements a user would call a control.
            if (((delegate* unmanaged<nint, nint*, int>)V(_automation)[18])(_automation, &condition) < 0) return path;
            for (int depth = 0; depth < maxDepth && !cancel.IsCancellationRequested; depth++)
            {
                nint list = 0, next = 0;
                if (((delegate* unmanaged<nint, int, nint, nint*, int>)V(element)[6])(element, ScopeChildren, condition, &list) < 0 || list == 0) break;
                int count = 0;
                ((delegate* unmanaged<nint, int*, int>)V(list)[3])(list, &count);
                long bestArea = long.MaxValue;
                PixelRect best = default;
                for (int i = 0; i < Math.Min(count, 400) && !cancel.IsCancellationRequested; i++)
                {
                    nint child = 0;
                    if (((delegate* unmanaged<nint, int, nint*, int>)V(list)[4])(list, i, &child) < 0 || child == 0) continue;
                    if (Bounds(child) is { Width: > 4, Height: > 4 } r && x >= r.X && y >= r.Y && x < r.X + r.Width && y < r.Y + r.Height
                        && (long)r.Width * r.Height < bestArea && !Flag(child, 38))
                    {
                        Free(ref next);
                        (next, best, bestArea) = (child, r, (long)r.Width * r.Height);
                    }
                    else Free(ref child);
                }
                Free(ref list);
                if (next == 0) break;
                Free(ref element);
                element = next;
                if (path.Count == 0 || path[^1] != best) path.Add(best);
            }
            return path;
        }
        finally { Free(ref element); Free(ref condition); }
    }

    /// <summary>Selected text of the focused control. Null when the control exposes no text pattern or is a password box.</summary>
    public string? FocusedSelection(out PixelRect? bounds, out bool isPassword)
    {
        bounds = null; isPassword = false;
        nint element = 0, pattern = 0, ranges = 0, range = 0, text = 0;
        try
        {
            if (((delegate* unmanaged<nint, nint*, int>)V(_automation)[8])(_automation, &element) < 0 || element == 0) return null;
            if (Flag(element, 35)) { isPassword = true; return null; }
            bounds = Bounds(element);
            if (((delegate* unmanaged<nint, int, nint*, int>)V(element)[16])(element, TextPatternId, &pattern) < 0 || pattern == 0) return null;
            nint typed = 0;
            var iid = new Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a");
            if (Marshal.QueryInterface(pattern, in iid, out typed) < 0) return null;
            Free(ref pattern);
            pattern = typed;
            if (((delegate* unmanaged<nint, nint*, int>)V(pattern)[5])(pattern, &ranges) < 0 || ranges == 0) return null;
            int count = 0;
            ((delegate* unmanaged<nint, int*, int>)V(ranges)[3])(ranges, &count);
            if (count == 0 || ((delegate* unmanaged<nint, int, nint*, int>)V(ranges)[4])(ranges, 0, &range) < 0 || range == 0) return null;
            if (((delegate* unmanaged<nint, int, nint*, int>)V(range)[12])(range, 20000, &text) < 0) return null;
            return text == 0 ? null : Marshal.PtrToStringBSTR(text);
        }
        finally
        {
            if (text != 0) Marshal.FreeBSTR(text);
            Free(ref range); Free(ref ranges); Free(ref pattern); Free(ref element);
        }
    }
}
