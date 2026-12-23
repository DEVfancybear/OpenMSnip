using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>Clipboard and file output used by every feature.</summary>
public static class ImageActions
{
    static PlatformServices Platform => Application.Current!.Platform;

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "OpenMSnip");
    public static string SaveFolder => string.IsNullOrWhiteSpace(App.Config.SaveDirectory) ? DefaultFolder : App.Config.SaveDirectory;

    public static void CopyText(string text, string? message = null, Rgb? swatch = null, string? detail = null, params ToastAction[] actions) => Ui.Run("clipboard", async () =>
    {
        bool ok = await Platform.Clipboard.SetTextAsync(text);
        Toast.Show(ok ? message ?? L.T("Copied") : L.T("The clipboard is in use by another program"), ok ? ToastKind.Success : ToastKind.Error, swatch, detail: detail, actions: ok ? actions : []);
    });

    /// <summary>With a path, programs that take only text get that.</summary>
    public static async Task<bool> CopyImageAsync(Bitmap image, string? message = null, string? path = null)
    {
        bool ok = await SmartClipboard.CopyAsync(image, path);
        if (message is not null || !ok) Toast.Show(ok ? message! : L.T("The clipboard is in use by another program"), ok ? ToastKind.Success : ToastKind.Error);
        return ok;
    }

    public static async Task<bool> CopyFilesAsync(IEnumerable<string> paths)
    {
        var files = new List<StorageFile>();
        foreach (var p in paths) if (await Platform.Files.TryGetFileFromPathAsync(p) is { } f) files.Add(f);
        return files.Count > 0 && await Platform.Clipboard.SetFilesAsync(files);
    }

    /// <summary>Tightly packed BGRA over white, for formats and services without transparency.</summary>
    public static byte[] OpaqueBgra(Bitmap image) => PixelBytes.OpaqueBgra(image);

    public static async Task<string> WriteAsync(Bitmap image, string path)
    {
        var format = ExportFormats.Of(path);
        if (!format.Fits(image)) throw new NotSupportedException(L.T("This picture is too long for JPEG"));
        return await WriteAsync(await PictureCodecs.EncodeAsync(image, format), path);
    }

    static async Task<string> WriteAsync(byte[] bytes, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    /// <summary>The format from the settings, or PNG when the picture does not fit or this computer cannot write it.</summary>
    static async Task<ExportFormat> FormatForAsync(Bitmap image)
    {
        var format = App.Config.ExportFormat;
        return format.Fits(image) && (!format.Info().NeedsCodec || (await PictureCodecs.WritableAsync()).Contains(format)) ? format : ExportFormat.Png;
    }

    static string FileName(Bitmap image, ExportFormat format) => FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, image.Width, image.Height, format.Extension());

    /// <summary>The folder, or the usual one while its drive is not connected.</summary>
    internal static string Reachable(string folder) => Path.GetPathRoot(folder) is { Length: > 0 } root && !Directory.Exists(root) ? DefaultFolder : folder;

    public static async Task<string?> QuickSaveAsync(Bitmap image, string? folder = null)
    {
        string wanted = folder ?? SaveFolder, reached = Reachable(wanted);
        var saved = await SaveAsync(image, async () =>
        {
            var format = await FormatForAsync(image);
            byte[] bytes;
            try { bytes = await PictureCodecs.EncodeAsync(image, format); }
            // A codec from the store may have limits of its own. The picture must not be lost for that.
            catch (NotSupportedException e) when (format.Info().NeedsCodec) { Log.Warn("save", "Saving as PNG instead", e); bytes = await PictureCodecs.EncodeAsync(image, format = ExportFormat.Png); }
            Directory.CreateDirectory(reached);
            return await WriteAsync(bytes, FilenameTemplate.UniquePath(reached, FileName(image, format)));
        }, reached == wanted ? null : L.T("{0} cannot be reached, so it is in {1}", wanted, reached));
        if (folder is not null && reached == wanted) Remember(saved);
        return saved;
    }

    /// <summary>The save menu offers the last folders again.</summary>
    internal static void Remember(string? path)
    {
        if (Path.GetDirectoryName(path) is not { Length: > 0 } folder) return;
        bool Same(string f) => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase);
        if (Same(SaveFolder)) return;
        App.Config.RecentFolders.RemoveAll(Same);
        App.Config.RecentFolders.Insert(0, folder);
        if (App.Config.RecentFolders.Count > 5) App.Config.RecentFolders.RemoveRange(5, App.Config.RecentFolders.Count - 5);
        App.SaveConfig();
    }

    static async Task<string?> SaveAsync(Bitmap image, Func<Task<string>> write, string? note = null)
    {
        try
        {
            var path = await write();
            Toast.Show(L.T("Saved: {0}", Path.GetFileName(path)), detail: note ?? Path.GetDirectoryName(path), actions: new ToastAction(L.T("Show in folder"), () => Reveal(path)));
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn("save", "Saving failed", e);
            Toast.Show(L.T("Could not save: {0}", e.Message), ToastKind.Error, actions:
                [new ToastAction(L.T("Save as…"), () => Ui.Run("save", () => SaveAsAsync(image))), new ToastAction(L.T("Settings"), () => Settings.SettingsView.Show())]);
            return null;
        }
    }

    public static async Task<string?> SaveAsAsync(Bitmap image)
    {
        // With a default extension, Windows adds the one of the chosen type to the name.
        var format = await FormatForAsync(image);
        var writable = await PictureCodecs.WritableAsync();
        var options = new FilePickerOptions { Title = L.T("Save screenshot"), SuggestedFileName = FileName(image, format), DefaultExtension = format.Extension() };
        foreach (var f in Enum.GetValues<ExportFormat>().Where(f => writable.Contains(f) && f.Fits(image)).OrderByDescending(f => f == format))
        {
            var type = new FilePickerFileType(f.Info().Name);
            foreach (var extension in f.Info().Extensions) type.Patterns.Add("*." + extension);
            options.FileTypes.Add(type);
        }
        var picked = await Platform.Files.PickSaveFileAsync(options);
        if (picked.Status != PickerStatus.Ok || picked.Value?.Path is not { } path) return null;
        var saved = await SaveAsync(image, () => WriteAsync(image, path));
        Remember(saved);
        return saved;
    }

    /// <summary>Opens a folder, which is created when nothing was saved in it yet.</summary>
    public static void OpenFolder(string path) => Ui.Run("folder", () => { Directory.CreateDirectory(path); Opener.Folder(path); return Task.CompletedTask; });

    public static void Reveal(string path) => Opener.Reveal(path);

    public static void OpenLink(string url) => Opener.Link(url);

    public static Task<Bitmap?> LoadAsync(string path) => PictureCodecs.LoadAsync(path);
    public static Task<Bitmap?> DecodeAsync(byte[] file) => PictureCodecs.DecodeAsync(file);
}
