using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace OpenMSnip.Services;

/// <summary>Clipboard and file output used by every feature.</summary>
public static class ImageActions
{
    static PlatformServices Platform => Application.Current!.Platform;

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "OpenMSnip");
    public static string SaveFolder => string.IsNullOrWhiteSpace(App.Config.SaveDirectory) ? DefaultFolder : App.Config.SaveDirectory;

    public static void CopyText(string text, string? message = null, Rgb? swatch = null) => Ui.Run("clipboard", async () =>
    {
        bool ok = await Platform.Clipboard.SetTextAsync(text);
        Toast.Show(ok ? message ?? L.T("Copied") : L.T("The clipboard is in use by another program"), ok ? ToastKind.Success : ToastKind.Error, swatch);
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

    public static string Extension(this ExportFormat format) => format switch { ExportFormat.Jpeg => "jpg", ExportFormat.Bmp => "bmp", ExportFormat.Tiff => "tiff", _ => "png" };

    public static async Task<byte[]> EncodeAsync(Bitmap image, ExportFormat format)
    {
        if (format == ExportFormat.Png) return await Task.Run(() => PngCodec.Encode(image));
        using var stream = new InMemoryRandomAccessStream();
        var id = format switch { ExportFormat.Jpeg => BitmapEncoder.JpegEncoderId, ExportFormat.Bmp => BitmapEncoder.BmpEncoderId, _ => BitmapEncoder.TiffEncoderId };
        var encoder = format == ExportFormat.Jpeg
            ? await BitmapEncoder.CreateAsync(id, stream, new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.92, global::Windows.Foundation.PropertyType.Single) })
            : await BitmapEncoder.CreateAsync(id, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)image.Width, (uint)image.Height, 96, 96, OpaqueBgra(image));
        await encoder.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        using var reader = new DataReader(stream);
        await reader.LoadAsync((uint)bytes.Length);
        reader.ReadBytes(bytes);
        return bytes;
    }

    /// <summary>Tightly packed BGRA over white, for formats and services without transparency.</summary>
    public static byte[] OpaqueBgra(Bitmap image)
    {
        var result = new byte[image.Width * image.Height * 4];
        bool rgba = image.Format == PixelFormat.Rgba8888;
        for (int y = 0; y < image.Height; y++)
        {
            var src = image.GetRow(y);
            var dst = result.AsSpan(y * image.Width * 4, image.Width * 4);
            for (int i = 0; i < dst.Length; i += 4)
            {
                int white = 255 - src[i + 3];
                dst[i] = (byte)Math.Min(255, src[rgba ? i + 2 : i] + white);
                dst[i + 1] = (byte)Math.Min(255, src[i + 1] + white);
                dst[i + 2] = (byte)Math.Min(255, src[rgba ? i : i + 2] + white);
                dst[i + 3] = 255;
            }
        }
        return result;
    }

    public static async Task<string> WriteAsync(Bitmap image, string path)
    {
        var format = Path.GetExtension(path).ToLowerInvariant() switch { ".jpg" or ".jpeg" => ExportFormat.Jpeg, ".bmp" => ExportFormat.Bmp, ".tif" or ".tiff" => ExportFormat.Tiff, _ => ExportFormat.Png };
        if (!Fits(image, format)) throw new NotSupportedException(L.T("This picture is too long for JPEG"));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, await EncodeAsync(image, format));
        return path;
    }

    /// <summary>JPEG cannot hold large scrolling screenshots.</summary>
    static bool Fits(Bitmap image, ExportFormat format) => format != ExportFormat.Jpeg || Math.Max(image.Width, image.Height) <= 65535;
    /// <summary>The format from the settings, or PNG when the picture does not fit.</summary>
    static ExportFormat FormatFor(Bitmap image) => Fits(image, App.Config.ExportFormat) ? App.Config.ExportFormat : ExportFormat.Png;

    static string FileName(Bitmap image) => FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, image.Width, image.Height, FormatFor(image).Extension());

    /// <summary>The folder, or the usual one while its drive is not connected.</summary>
    internal static string Reachable(string folder) => Path.GetPathRoot(folder) is { Length: > 0 } root && !Directory.Exists(root) ? DefaultFolder : folder;

    public static async Task<string?> QuickSaveAsync(Bitmap image, string? folder = null)
    {
        string wanted = folder ?? SaveFolder, reached = Reachable(wanted);
        var saved = await SaveAsync(image, () =>
        {
            Directory.CreateDirectory(reached);
            return FilenameTemplate.UniquePath(reached, FileName(image));
        }, reached == wanted ? null : L.T("{0} cannot be reached, so it is in {1}", wanted, reached));
        if (folder is not null && reached == wanted) Remember(saved);
        return saved;
    }

    /// <summary>The save menu offers the last folders again.</summary>
    static void Remember(string? path)
    {
        if (Path.GetDirectoryName(path) is not { Length: > 0 } folder) return;
        bool Same(string f) => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase);
        if (Same(SaveFolder)) return;
        App.Config.RecentFolders.RemoveAll(Same);
        App.Config.RecentFolders.Insert(0, folder);
        if (App.Config.RecentFolders.Count > 5) App.Config.RecentFolders.RemoveRange(5, App.Config.RecentFolders.Count - 5);
        App.SaveConfig();
    }

    static async Task<string?> SaveAsync(Bitmap image, Func<string> choose, string? note = null)
    {
        try
        {
            var path = await WriteAsync(image, choose());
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
        var format = FormatFor(image);
        var options = new FilePickerOptions { Title = L.T("Save screenshot"), SuggestedFileName = FileName(image), DefaultExtension = format.Extension() };
        foreach (var f in Enum.GetValues<ExportFormat>().Where(f => Fits(image, f)).OrderByDescending(f => f == format))
        {
            var type = new FilePickerFileType(f.ToString().ToUpperInvariant());
            type.Patterns.Add("*." + f.Extension());
            if (f == ExportFormat.Jpeg) type.Patterns.Add("*.jpeg");
            if (f == ExportFormat.Tiff) type.Patterns.Add("*.tif");
            options.FileTypes.Add(type);
        }
        var picked = await Platform.Files.PickSaveFileAsync(options);
        if (picked.Status != PickerStatus.Ok || picked.Value?.Path is not { } path) return null;
        var saved = await SaveAsync(image, () => path);
        Remember(saved);
        return saved;
    }

    public static void Reveal(string path) => Opener.Reveal(path);

    public static void OpenLink(string url) => Opener.Link(url);

    public static async Task<Bitmap?> LoadAsync(string path)
    {
        try { return await Task.Run(() => ImageDecoder.Decode(File.ReadAllBytes(path))); }
        catch (Exception e) { Log.Warn("image", "Decoding an image file failed", e); return null; }
    }
}
