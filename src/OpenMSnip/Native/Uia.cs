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
    const int TextPatternId = 10014, ValuePatternId = 10002, IsReadOnlyAttribute = 40015, ScopeChildren = 2;
    nint _automation;

    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint result);
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint mode);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayAccessData(nint array, out void* data);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayUnaccessData(nint array);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayDestroy(nint array);
    [LibraryImport("oleaut32.dll")] private static partial int SafeArrayGetUBound(nint array, uint dimension, out int bound);
    [LibraryImport("oleaut32.dll")] private static partial int VariantClear(VARIANT* value);

    [StructLayout(LayoutKind.Sequential)] struct VARIANT { public ushort Kind, A, B, C; public nint Value, More; }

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

    static string Text(nint element, int slot)
    {
        nint text = 0;
        if (((delegate* unmanaged<nint, nint*, int>)V(element)[slot])(element, &text) < 0 || text == 0) return "";
        try { return Marshal.PtrToStringBSTR(text); } finally { Marshal.FreeBSTR(text); }
    }

    /// <summary>Copies and frees an array of numbers that UI Automation handed over.</summary>
    static T[] Numbers<T>(nint array) where T : unmanaged
    {
        if (array == 0) return [];
        try
        {
            if (SafeArrayGetUBound(array, 1, out int last) < 0 || last < 0 || SafeArrayAccessData(array, out void* data) < 0) return [];
            var result = new ReadOnlySpan<T>(data, last + 1).ToArray();
            SafeArrayUnaccessData(array);
            return result;
        }
        finally { SafeArrayDestroy(array); }
    }

    nint Focused()
    {
        nint element = 0;
        return ((delegate* unmanaged<nint, nint*, int>)V(_automation)[8])(_automation, &element) < 0 ? 0 : element;
    }

    static nint Pattern(nint element, int id, Guid type)
    {
        nint pattern = 0;
        if (((delegate* unmanaged<nint, int, nint*, int>)V(element)[16])(element, id, &pattern) < 0 || pattern == 0) return 0;
        try { return Marshal.QueryInterface(pattern, in type, out nint typed) < 0 ? 0 : typed; } finally { Marshal.Release(pattern); }
    }

    /// <summary>Terminals inside an editor are web pages of their own.</summary>
    public bool FocusIsTerminal()
    {
        nint element = Focused();
        if (element == 0) return false;
        try { return Text(element, 30).Contains("xterm", StringComparison.OrdinalIgnoreCase) || Text(element, 23).StartsWith("Terminal ", StringComparison.Ordinal); }
        finally { Free(ref element); }
    }

    /// <summary>The selected text of the focused control.</summary>
    public SelectionReading ReadSelection(int limit)
    {
        nint element = Focused(), pattern = 0, ranges = 0;
        if (element == 0) return new SelectionReading.Unknown();
        try
        {
            if (Flag(element, 35)) return new SelectionReading.Secret();
            nint id = 0;
            ((delegate* unmanaged<nint, nint*, int>)V(element)[4])(element, &id);
            var control = string.Join('.', Numbers<int>(id));
            pattern = Pattern(element, TextPatternId, new("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"));
            if (pattern == 0 || ((delegate* unmanaged<nint, nint*, int>)V(pattern)[5])(pattern, &ranges) < 0 || ranges == 0) return new SelectionReading.Unknown();
            int count = 0;
            ((delegate* unmanaged<nint, int*, int>)V(ranges)[3])(ranges, &count);

            var text = new System.Text.StringBuilder();
            PixelRect? bounds = null;
            bool? editable = null;
            int parts = 0;
            for (int i = 0; i < count && text.Length <= limit; i++)
            {
                nint range = 0, part = 0;
                if (((delegate* unmanaged<nint, int, nint*, int>)V(ranges)[4])(ranges, i, &range) < 0 || range == 0) continue;
                try
                {
                    editable ??= IsReadOnly(range) is { } fixedText ? !fixedText : null;
                    // One more than wanted shows that there is more.
                    if (((delegate* unmanaged<nint, int, nint*, int>)V(range)[12])(range, limit + 1 - text.Length, &part) < 0 || part == 0) continue;
                    var piece = Marshal.PtrToStringBSTR(part);
                    Marshal.FreeBSTR(part);
                    if (piece.Length == 0) continue;
                    if (parts++ > 0) text.Append('\n');
                    text.Append(piece);
                    nint boxes = 0;
                    if (((delegate* unmanaged<nint, nint*, int>)V(range)[10])(range, &boxes) >= 0) bounds = Around(bounds, Numbers<double>(boxes));
                }
                finally { Free(ref range); }
            }
            editable ??= ValueIsReadOnly(element) is { } value ? !value : null;
            if (parts == 0) return new SelectionReading.Empty(control, editable == true);
            bool complete = text.Length <= limit;
            return new SelectionReading.Selected(complete ? text.ToString() : text.ToString(0, limit), complete, bounds, control, editable, parts);
        }
        finally { Free(ref ranges); Free(ref pattern); Free(ref element); }
    }

    /// <summary>Joins the rectangles of the lines, given as left, top, width and height.</summary>
    static PixelRect? Around(PixelRect? bounds, double[] boxes)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        if (bounds is { } b) (left, top, right, bottom) = (b.X, b.Y, b.X + b.Width, b.Y + b.Height);
        for (int i = 0; i + 3 < boxes.Length; i += 4)
            if (boxes[i + 2] > 0 && boxes[i + 3] > 0) (left, top, right, bottom) = (Math.Min(left, boxes[i]), Math.Min(top, boxes[i + 1]), Math.Max(right, boxes[i] + boxes[i + 2]), Math.Max(bottom, boxes[i + 1] + boxes[i + 3]));
        return right > left ? new PixelRect((int)left, (int)top, (int)(right - left), (int)(bottom - top)) : null;
    }

    /// <summary>Null when the program does not say, or when only a part of the text is fixed.</summary>
    static bool? IsReadOnly(nint range)
    {
        const ushort Boolean = 11;
        var value = new VARIANT();
        if (((delegate* unmanaged<nint, int, VARIANT*, int>)V(range)[9])(range, IsReadOnlyAttribute, &value) < 0) return null;
        bool? result = value.Kind == Boolean ? (short)value.Value != 0 : null;
        VariantClear(&value);
        return result;
    }

    static bool? ValueIsReadOnly(nint element)
    {
        nint pattern = Pattern(element, ValuePatternId, new("a94cd8b1-0844-4cd6-9d2d-640537ab39e9"));
        if (pattern == 0) return null;
        try { return Flag(pattern, 5); } finally { Free(ref pattern); }
    }
}
