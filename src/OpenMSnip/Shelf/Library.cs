using System.Collections.Concurrent;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>The shelf and the history of this user, with thumbnails and the actions that both windows share.</summary>
public static class Library
{
    static readonly Lazy<ItemStore> s_shelf = new(() => new ItemStore(Path.Combine(AppConfig.Directory, "shelf"), 60));
    static readonly Lazy<ItemStore> s_history = new(() => new ItemStore(Path.Combine(AppConfig.Directory, "history"), App.Config.HistoryLimit));
    static readonly ConcurrentDictionary<string, Task<Bitmap?>> s_thumbs = new();
    static readonly string[] s_pictures = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"];

    public static ItemStore Shelf => s_shelf.Value;
    public static ItemStore History => s_history.Value;

    public static bool IsPicture(StoredItem i) => i.Kind == ItemKind.Picture || i.Kind == ItemKind.File && s_pictures.Contains(Path.GetExtension(i.Path).ToLowerInvariant());

    /// <summary>Returns the thumbnail when it is ready and calls back once otherwise.</summary>
    public static Bitmap? Thumbnail(StoredItem item, Action ready)
    {
        if (!IsPicture(item)) return null;
        var task = s_thumbs.GetOrAdd(item.Path, path => Task.Run(async () =>
        {
            if (await ImageActions.LoadAsync(path) is not { } image) return null;
            float scale = Math.Min(1, 320f / Math.Max(image.Width, image.Height));
            return scale == 1 ? image : image.Resize(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
        }));
        if (task.IsCompleted) return task.IsCompletedSuccessfully ? task.Result : null;
        task.ContinueWith(_ => Ui.Post(ready), TaskScheduler.Default);
        return null;
    }

    public static async Task AddPictureAsync(ItemStore store, Bitmap image)
    {
        var png = await Task.Run(() => PngCodec.Encode(image));
        await Task.Run(() => store.AddPicture(png));
    }

    public static void Copy(StoredItem item) => Ui.Run("library", async () =>
    {
        if (item.Kind == ItemKind.Text) ImageActions.CopyText(item.Text);
        else if (IsPicture(item) && await ImageActions.LoadAsync(item.Path) is { } image) await ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height));
        else if (await ImageActions.CopyFilesAsync([item.Path])) Toast.Show(L.T("Copied the file"));
    });

    public static void Pin(StoredItem item, float scale) => Ui.Run("library", async () =>
    {
        if (item.Kind == ItemKind.Text) App.Controller.Pins.PinText(item.Text);
        else if (IsPicture(item) && await ImageActions.LoadAsync(item.Path) is { } image) App.Controller.Pins.Pin(image, scale);
        else Toast.Show(L.T("Only pictures and text can be pinned"), ToastKind.Info);
    });

    public static async Task<DataTransfer?> TransferAsync(IReadOnlyList<StoredItem> items)
    {
        var files = new List<StorageFile>();
        foreach (var i in items) if (i.Kind != ItemKind.Text && await Application.Current!.Platform.Files.TryGetFileFromPathAsync(i.Path) is { } f) files.Add(f);
        var data = new DataTransfer { Files = files };
        var text = items.Where(i => i.Kind == ItemKind.Text).Select(i => i.Text).ToList();
        if (text.Count > 0) data.Text = string.Join("\n", text);
        return data.IsEmpty ? null : data;
    }

    public static void OpenCollage(IEnumerable<StoredItem> items) => Ui.Run("collage", async () =>
    {
        var images = new List<Bitmap>();
        foreach (var i in items.Where(IsPicture)) if (await ImageActions.LoadAsync(i.Path) is { } image) images.Add(image);
        if (images.Count == 0) Toast.Show(L.T("Choose some pictures first"), ToastKind.Info); else CollageView.Show(images);
    });
}

/// <summary>A picture that fills its box, for cards in the shelf, the history and the collage list.</summary>
public static class Thumb
{
    public static DrawingSurface Node(Bitmap? image, string css, bool cover = true) => new(c =>
    {
        if (image is null) return;
        var box = c.ContentBox;
        float fit = MathF.Min(box.Width / image.Width, box.Height / image.Height), scale = MathF.Min(cover ? MathF.Max(box.Width / image.Width, box.Height / image.Height) : fit, MathF.Max(fit * 1.6f, fit));
        float w = image.Width * scale, h = image.Height * scale;
        c.DrawingContext.Save();
        c.DrawingContext.ClipRoundRect(new RoundRect(box, 5));
        c.DrawingContext.DrawImage(image, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h), ImageSampling.Linear);
        c.DrawingContext.Restore();
    }) { Class = css };
}
