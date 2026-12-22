using System.Buffers.Binary;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pictures;
using OpenMSnip.Services;
using OpenMSnip.Shelf;

namespace OpenMSnip;

/// <summary>The last screenshots in the tray menu. A native menu of AwAUI has no pictures, so each one is named by its time and size.</summary>
public sealed partial class AppController
{
    const int RecentShown = 15;
    readonly Dictionary<string, PixelSize?> _sizes = [];

    NativeMenuItem RecentMenu()
    {
        var all = Library.History.Items;
        var items = all.Take(RecentShown).ToList();
        foreach (var gone in _sizes.Keys.Except(items.Select(i => i.Id)).ToList()) _sizes.Remove(gone);
        static NativeMenuItem Note(string text) => new(text) { IsEnabled = false };
        var folder = Item(L.T("Open the folder of the history"), () => ImageActions.OpenFolder(Path.Combine(AppConfig.Directory, "history")));
        if (items.Count == 0) return Submenu(L.T("Recent screenshots"), Note(App.Config.HistoryLimit == 0 ? L.T("The history is turned off in the settings") : L.T("New screenshots appear here")), NativeMenuItem.Separator(), folder);
        return Submenu(L.T("Recent screenshots ({0})", all.Count),
        [
            Note(L.T("Click copies, Ctrl pins, Shift reads the text")), NativeMenuItem.Separator(),
            .. items.Select((item, i) => new NativeMenuItem(Name(item), () => { var keys = Keys(); Ui.After(120, () => UseRecent(item, i, keys)); })),
            NativeMenuItem.Separator(), Item(L.T("Open in the picture viewer"), () => ViewRecent(0)), folder, Item(L.T("Delete all…"), ClearRecent),
        ]);
    }

    string Name(StoredItem item)
    {
        if (!_sizes.TryGetValue(item.Id, out var size)) _sizes[item.Id] = size = PngSize(item.Path);
        var time = item.Added.Date == DateTime.Today ? item.Added.ToString("HH:mm:ss") : item.Added.ToString("g");
        return size is { } s ? $"{time}  ·  {s.Width} × {s.Height}" : time;
    }

    /// <summary>The size from the first bytes of the file, without decoding the picture.</summary>
    internal static PixelSize? PngSize(string path)
    {
        Span<byte> head = stackalloc byte[24];
        try { using var file = File.OpenRead(path); file.ReadExactly(head); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return head[1..4].SequenceEqual("PNG"u8) ? new PixelSize(BinaryPrimitives.ReadInt32BigEndian(head[16..]), BinaryPrimitives.ReadInt32BigEndian(head[20..])) : null;
    }

    void UseRecent(StoredItem item, int index, KeyModifiers keys)
    {
        if (keys.Has(KeyModifiers.Alt)) ViewRecent(index);
        else if (keys.Has(KeyModifiers.Control)) Library.Pin(item, Displays.UnderCursor().Scale);
        else if (keys.Has(KeyModifiers.Shift)) Ui.Run("recent", async () => { if (await ImageActions.LoadAsync(item.Path) is { } image) RecognizeText(image, false); });
        else Library.Copy(item);
    }

    static void ViewRecent(int index) => PictureViewer.Show([.. Library.History.Items.Select(i => new PictureItem(i.Name, () => ImageActions.LoadAsync(i.Path), i.Path, i.Added))], index);

    static void ClearRecent() => Ui.Run("recent", async () =>
    {
        if (await Platform.Dialogs.ConfirmAsync(L.T("Delete the whole history?"), L.T("The pictures are deleted from this computer. Saved files stay."), L.T("Delete"), L.T("Cancel"), destructive: true))
            Library.History.Remove(Library.History.Items.Select(i => i.Id));
    });
}
