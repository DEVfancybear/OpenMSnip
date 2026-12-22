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

    public static async Task<bool> CopyImageAsync(Bitmap image, string? message = null)
    {
        bool ok = await Platform.Clipboard.SetImageAsync(image);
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
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, await EncodeAsync(image, format));
        return path;
    }

    static string FileName(Bitmap image) => FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, image.Width, image.Height, App.Config.ExportFormat.Extension());

    public static async Task<string?> QuickSaveAsync(Bitmap image)
    {
        try
        {
            Directory.CreateDirectory(SaveFolder);
            var path = await WriteAsync(image, FilenameTemplate.UniquePath(SaveFolder, FileName(image)));
            Toast.Show(L.T("Saved: {0}", Path.GetFileName(path)));
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warn("save", "Quick save failed", e);
            Toast.Show(L.T("Could not save: {0}", e.Message), ToastKind.Error);
            return null;
        }
    }

    public static async Task<string?> SaveAsAsync(Bitmap image)
    {
        var options = new FilePickerOptions { Title = L.T("Save screenshot"), SuggestedFileName = FileName(image) };
        foreach (var f in Enum.GetValues<ExportFormat>().OrderByDescending(f => f == App.Config.ExportFormat))
        {
            var type = new FilePickerFileType(f.ToString().ToUpperInvariant());
            type.Patterns.Add("*." + f.Extension());
            options.FileTypes.Add(type);
        }
        var picked = await Platform.Files.PickSaveFileAsync(options);
        if (picked.Status != PickerStatus.Ok || picked.Value?.Path is not { } path) return null;
        if (Path.GetExtension(path).Length == 0) path += "." + App.Config.ExportFormat.Extension();
        await WriteAsync(image, path);
        Toast.Show(L.T("Saved: {0}", Path.GetFileName(path)));
        return path;
    }

    public static void Reveal(string path) => Ui.Run("reveal", async () => await Platform.Launcher.RevealAsync(path));

    /// <summary>Opens web links only; anything else could start a program.</summary>
    public static void OpenLink(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto") Ui.Run("link", async () => await Platform.Launcher.LaunchUriAsync(uri));
    }

    public static async Task<Bitmap?> LoadAsync(string path)
    {
        try { return await Task.Run(() => ImageDecoder.Decode(File.ReadAllBytes(path))); }
        catch (Exception e) { Log.Warn("image", "Decoding an image file failed", e); return null; }
    }
}
