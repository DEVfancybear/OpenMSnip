using AwAUI.Graphics;
using OpenMSnip.Shelf;

namespace OpenMSnip.Pictures;

/// <summary>A picture that can be opened in the viewer. It is loaded only when it is shown.</summary>
public sealed record PictureItem(string Name, Func<Task<Bitmap?>> Load, string? Path = null, DateTime? Taken = null);

/// <summary>The window that shows pictures large, with paging between them.</summary>
public static class PictureViewer
{
    public static void Show(IReadOnlyList<PictureItem> pictures, int index = 0) => HistoryView.Show();
}
