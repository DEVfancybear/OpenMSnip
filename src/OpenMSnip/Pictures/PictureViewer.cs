using AwAUI.Graphics;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pictures;

/// <summary>A picture that can be opened in the viewer. It is loaded only when it is shown.</summary>
public sealed record PictureItem(string Name, Func<Task<Bitmap?>> Load, string? Path = null, DateTime? Taken = null)
{
    /// <summary>Receives the picture when it was drawn on, cropped or turned in the viewer. Without it the change lasts as long as the window.</summary>
    public Action<Bitmap>? Edited { get; init; }
}

/// <summary>The window that shows pictures large, with paging between them.</summary>
public static class PictureViewer
{
    static AwAUI.UI.Window? s_window;
    static ViewerView? s_view;

    public static void Show(IReadOnlyList<PictureItem> pictures, int index = 0)
    {
        if (pictures.Count == 0) return;
        index = Math.Clamp(index, 0, pictures.Count - 1);
        if (s_window is { IsClosed: false } open && s_view is { Replaceable: true } view) { view.Open(pictures, index); open.ForceForeground(); return; }
        s_view = view = new ViewerView(pictures, index);
        // The size is known before the picture is read, so the window appears at once and does not jump.
        var size = pictures[index].Path is { } path && PngHeader.Size(path) is { } s ? s : new AwAUI.PixelSize(1280, 800);
        var least = new AwAUI.Size(720, 480);
        s_window = ToolWindow.Show(L.T("Pictures"), view, PictureEditor.SizeFor(size, new AwAUI.Size(0, pictures.Count > 1 ? ViewerView.HeaderHeight + ViewerView.StripHeight : ViewerView.HeaderHeight), least), min: least);
        s_window.ClosingRequested += view.Closing;
    }
}
