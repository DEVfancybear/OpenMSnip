using System.Collections.Concurrent;
using System.Collections.Frozen;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Pictures;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>The shelf and the history of this user, with thumbnails and the actions that both windows share.</summary>
public static class Library
{
    /// <summary>A small picture for a card. The size is that of the original, which only pictures have.</summary>
    sealed record Miniature(Bitmap Picture, PixelSize? Size);

    static readonly Lazy<ItemStore> s_shelf = new(() => Watched(new ItemStore(Path.Combine(AppConfig.Directory, "shelf"), 60) { Unique = true, KeptPictures = 24 }));
    static readonly Lazy<ItemStore> s_history = new(() => Watched(new ItemStore(Path.Combine(AppConfig.Directory, "history"), App.Config.HistoryLimit)));
    static readonly ConcurrentDictionary<string, Task<Miniature?>> s_previews = new(StringComparer.OrdinalIgnoreCase);
    static readonly FrozenSet<string> s_pictures = [with(StringComparer.OrdinalIgnoreCase), ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".heic", ".heif", ".avif"];
    static readonly FrozenSet<string>.AlternateLookup<ReadOnlySpan<char>> s_pictureLookup = s_pictures.GetAlternateLookup<ReadOnlySpan<char>>();

    public static ItemStore Shelf => s_shelf.Value;
    public static ItemStore History => s_history.Value;

    /// <summary>Previews of items that are gone would stay in memory for good.</summary>
    static ItemStore Watched(ItemStore store)
    {
        store.Changed += () =>
        {
            HashSet<string> known = [with(StringComparer.OrdinalIgnoreCase)];
            foreach (var used in (ReadOnlySpan<Lazy<ItemStore>>)[s_shelf, s_history]) if (used.IsValueCreated) known.UnionWith(used.Value.Items.Select(i => i.Path));
            foreach (var path in s_previews.Keys) if (!known.Contains(path)) s_previews.TryRemove(path, out _);
        };
        return store;
    }

    public static bool IsPicturePath(string path) => s_pictureLookup.Contains(Path.GetExtension(path.AsSpan()));
    public static bool IsPicture(StoredItem item) => item switch { StoredPicture => true, StoredFile f => IsPicturePath(f.File), StoredText => false };

    /// <summary>Returns the thumbnail when it is ready and calls back once otherwise. Other files get the preview or the icon that Explorer shows.</summary>
    public static Bitmap? Thumbnail(StoredItem item, Action ready)
    {
        if (item is StoredText) return null;
        bool picture = IsPicture(item);
        var task = s_previews.GetOrAdd(item.Path, path => Task.Run(() => PreviewAsync(path, picture)));
        if (task.IsCompleted) return task.IsCompletedSuccessfully ? task.Result?.Picture : null;
        task.ContinueWith(_ => Ui.Post(ready), TaskScheduler.Default);
        return null;
    }

    /// <summary>Known as soon as the thumbnail is.</summary>
    public static PixelSize? SizeOf(StoredItem item) => s_previews.TryGetValue(item.Path, out var task) && task.IsCompletedSuccessfully ? task.Result?.Size : null;

    static async Task<Miniature?> PreviewAsync(string path, bool picture)
    {
        if (picture && await ImageActions.LoadAsync(path) is { } image)
        {
            float scale = Math.Min(1, 320f / Math.Max(image.Width, image.Height));
            if (scale == 1) return new Miniature(image, image.Size);
            using (image) return new Miniature(image.Resize(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale))), image.Size);
        }
        return await WindowsPictures.PreviewAsync(path) is { } preview ? new Miniature(preview, null) : null;
    }

    /// <param name="keep">Added by hand, so that pictures which come by themselves do not push it out.</param>
    /// <returns>False when the picture was not added.</returns>
    public static async Task<bool> AddPictureAsync(ItemStore store, Bitmap image, bool keep = false)
    {
        var png = await Task.Run(() => PngCodec.Encode(image));
        return await Task.Run(() => store.AddPicture(png, keep)) is not null;
    }

    /// <summary>Puts a picture on the shelf because the user asked for it, and says what became of it.</summary>
    public static async Task KeepAsync(Bitmap image)
    {
        if (await AddPictureAsync(Shelf, image, keep: true)) Toast.Show(L.T("Added to the shelf"));
        else if (Shelf.IsFull) Toast.Show(L.T("The shelf is full. Remove a picture first"), ToastKind.Error);
        else Toast.Show(L.T("Could not add the picture to the shelf"), ToastKind.Error);
    }

    static bool IsAnimation(string path) => Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);

    public static void Copy(StoredItem item) => Ui.Run("library", async () =>
    {
        if (item is StoredText text) ImageActions.CopyText(text.Content);
        // As a picture an animation would stand still.
        else if (IsPicture(item) && !IsAnimation(item.Path) && await ImageActions.LoadAsync(item.Path) is { } image) await ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height));
        else await CopyFileAsync(item);
    });

    public static async Task CopyFileAsync(StoredItem item)
    {
        if (await ImageActions.CopyFilesAsync([item.Path])) Toast.Show(L.T("Copied the file"));
        else Toast.Show(L.T("The file does not exist any more"), ToastKind.Error);
    }

    public static void Pin(StoredItem item, float scale) => Ui.Run("library", async () =>
    {
        if (item is StoredText text) App.Controller.Pins.PinText(text.Content);
        else if (!IsPicture(item) || await App.Controller.Pins.PinFileAsync(item.Path) is null) Toast.Show(L.T("Only pictures and text can be pinned"), ToastKind.Info);
    });

    /// <summary>Loads a picture for a command; without a picture there is only a message.</summary>
    public static void With(StoredItem item, Action<Bitmap> action) => Ui.Run("library", async () =>
    {
        if (await ImageActions.LoadAsync(item.Path) is { } image) action(image);
        else Toast.Show(L.T("This picture cannot be opened"), ToastKind.Error);
    });

    /// <summary>The viewer pages through all pictures of the list.</summary>
    public static void Preview(IReadOnlyList<StoredItem> items, StoredItem first)
    {
        var pictures = items.Where(IsPicture).ToList();
        PictureViewer.Show([.. pictures.Select(i => new PictureItem(i.Name, () => ImageActions.LoadAsync(i.Path), i.Path, i.Added))], Math.Max(0, pictures.IndexOf(first)));
    }

    public static void Open(StoredItem item) => Ui.Run("library", async () =>
    {
        var platform = Application.Current!.Platform;
        bool opened = Directory.Exists(item.Path) ? await platform.Files.TryGetFolderFromPathAsync(item.Path) is { } folder && await platform.Launcher.LaunchFolderAsync(folder)
            : await platform.Files.TryGetFileFromPathAsync(item.Path) is { } file && await platform.Launcher.LaunchFileAsync(file);
        if (!opened) Toast.Show(L.T("Windows cannot open this file"), ToastKind.Error);
    });

    public static async Task<DataTransfer?> TransferAsync(IReadOnlyList<StoredItem> items)
    {
        List<StorageFile> files = [with(capacity: items.Count)];
        foreach (var i in items) if (i is not StoredText && await Application.Current!.Platform.Files.TryGetFileFromPathAsync(i.Path) is { } f) files.Add(f);
        var data = new DataTransfer { Files = files };
        if (string.Join("\n", items.OfType<StoredText>().Select(t => t.Content)) is { Length: > 0 } text) data.Text = text;
        return data.IsEmpty ? null : data;
    }

    public static void OpenCollage(IEnumerable<StoredItem> items) => Ui.Run("collage", async () =>
    {
        List<Bitmap> images = [];
        foreach (var i in items.Where(IsPicture)) if (await ImageActions.LoadAsync(i.Path) is { } image) images.Add(image);
        if (images.Count == 0) Toast.Show(L.T("Choose some pictures first"), ToastKind.Info); else CollageView.Show(images);
    });

    /// <summary>A copied address of a file on this computer stands for the file, with or without quotation marks.</summary>
    public static string? PathIn(string text)
    {
        text = text.Trim().Trim('`');
        if (text.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(text, UriKind.Absolute, out var uri)) text = uri.LocalPath;
        return Translation.SelectionBar.PathIn(text);
    }

    public static void AddFiles(IReadOnlyList<string> paths)
    {
        foreach (var path in paths) Shelf.AddFile(path);
        if (paths.Count > 0) Toast.Show(paths.Count == 1 ? L.T("Added to the shelf") : L.T("Added {0} files to the shelf", paths.Count));
    }

    /// <summary>Puts dropped or copied data on the shelf: files, a picture, a picture of a web page, the path of a file, or text.</summary>
    public static async Task AddAsync(DataTransfer data, Bitmap? picture = null)
    {
        // A pin that is dragged here comes as a temporary file, so the shelf keeps the picture itself.
        if (data.Files is [var only] && Pins.PinFiles.IsTemporary(only.Path) && !IsAnimation(only.Path) && await ImageActions.LoadAsync(only.Path) is { } dragged) { await KeepAsync(dragged); return; }
        if (data.Files.Count > 0) { AddFiles([.. data.Files.Select(f => f.Path)]); return; }
        if (picture is not null) { await KeepAsync(picture); return; }
        if (DroppedPicture.AddressIn(data) is { } address)
        {
            Toast.Show(L.T("Loading the picture…"), ToastKind.Busy);
            if (await DroppedPicture.LoadAsync(address) is { } loaded) await KeepAsync(loaded);
            else Toast.Show(L.T("The picture could not be loaded"), ToastKind.Error);
            return;
        }
        if (string.IsNullOrWhiteSpace(data.Text)) { Toast.Show(L.T("There is nothing for the shelf in it"), ToastKind.Info); return; }
        if (PathIn(data.Text) is { } path) { AddFiles([path]); return; }
        Shelf.AddText(data.Text.Trim());
        Toast.Show(L.T("Added to the shelf"));
    }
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
