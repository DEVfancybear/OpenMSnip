using System.Collections.Frozen;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using PropertyType = Windows.Foundation.PropertyType;

namespace OpenMSnip.Services;

/// <summary>Reads and writes picture files. PNG goes through AwAUI, everything else through the codecs of Windows.</summary>
public static class PictureCodecs
{
    /// <summary>WICHeifCompressionAV1, which turns a HEIF file into an AVIF file.</summary>
    const byte Av1 = 3;
    /// <summary>WICJpegYCrCbSubsampling444.</summary>
    const byte FullColors = 3;
    const long MaxPixels = 250_000_000;

    // Replaced by tests, because most computers have no codec for HEIC and AVIF.
    internal static Func<Bitmap, ExportFormat, Task<byte[]>> Encoder = WithWindowsAsync;
    static Task<FrozenSet<ExportFormat>>? s_found;

    /// <summary>The formats that this computer can write. Trying the optional ones takes a moment, so the answer is kept.</summary>
    public static Task<FrozenSet<ExportFormat>> WritableAsync() => s_found ??= Task.Run(async () =>
    {
        List<ExportFormat> found = [];
        using var tiny = new Bitmap(new PixelSize(64, 64), PixelFormat.Bgra8888);
        foreach (var format in Enum.GetValues<ExportFormat>()) if (!format.Info().NeedsCodec || await WritesAsync(tiny, format)) found.Add(format);
        return found.ToFrozenSet();
    });

    /// <summary>What is known at this moment, without waiting.</summary>
    public static bool IsWritable(ExportFormat format) => !format.Info().NeedsCodec || s_found is { IsCompletedSuccessfully: true, Result: var found } && found.Contains(format);

    internal static void Forget() => s_found = null;

    /// <summary>Older codecs ignore the request for AV1 and write the other kind, so the content is looked at.</summary>
    static async Task<bool> WritesAsync(Bitmap tiny, ExportFormat format)
    {
        try { return (await Encoder(tiny, format)).AsSpan().IndexOf(format == ExportFormat.Avif ? "av01"u8 : "hvc1"u8) >= 0; }
        catch (Exception e) when (e is COMException or NotSupportedException or ArgumentException) { return false; }
    }

    /// <exception cref="NotSupportedException">Windows has no codec for the format, or the codec refuses this picture.</exception>
    public static async Task<byte[]> EncodeAsync(Bitmap image, ExportFormat format)
    {
        if (format == ExportFormat.Png) return await Task.Run(() => PngWriter.Encode(image));
        if (format.Info().NeedsCodec && !(await WritableAsync()).Contains(format)) throw Refused(null);
        try { return await Encoder(image, format); }
        catch (COMException e) { throw Refused(e); }

        NotSupportedException Refused(Exception? e) => new(L.T("Windows cannot write this picture as {0}", format.Info().Name), e);
    }

    static async Task<byte[]> WithWindowsAsync(Bitmap image, ExportFormat format)
    {
        var info = format.Info();
        var options = new BitmapPropertySet();
        if (info.Quality is { } quality) options["ImageQuality"] = new BitmapTypedValue(quality, PropertyType.Single);
        // Without this option the encoder halves the resolution of the colors, and colored text gets dirty edges.
        if (format == ExportFormat.Jpeg) options["JpegYCrCbSubsampling"] = new BitmapTypedValue(FullColors, PropertyType.UInt8);
        if (format == ExportFormat.Avif) options["HeifCompressionMethod"] = new BitmapTypedValue(Av1, PropertyType.UInt8);
        var id = format switch { ExportFormat.Jpeg => BitmapEncoder.JpegEncoderId, ExportFormat.Bmp => BitmapEncoder.BmpEncoderId, ExportFormat.Tiff => BitmapEncoder.TiffEncoderId, _ => BitmapEncoder.HeifEncoderId };
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(id, stream, options);
        bool transparent = info.Transparent && image.HasTransparency();
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, transparent ? BitmapAlphaMode.Straight : BitmapAlphaMode.Ignore, (uint)image.Width, (uint)image.Height, 96, 96, transparent ? image.StraightBgra() : image.OpaqueBgra());
        await encoder.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        using var reader = new DataReader(stream);
        await reader.LoadAsync((uint)bytes.Length);
        reader.ReadBytes(bytes);
        return bytes;
    }

    /// <summary>Whole pictures are read for some of the small ones, so few at a time.</summary>
    static readonly SemaphoreSlim s_whole = new(2);

    /// <summary>A picture for a card and the size of the whole one. Null when neither AwAUI nor Windows can read the file.</summary>
    public static async Task<(Bitmap Picture, PixelSize Whole)?> LoadSmallAsync(string path, int longest)
    {
        if (await Task.Run(() => SmallPng.Read(path, longest)) is { } small) return small;
        await s_whole.WaitAsync();
        try
        {
            if (await LoadAsync(path) is not { } whole) return null;
            float scale = Math.Min(1, (float)longest / Math.Max(whole.Width, whole.Height));
            if (scale == 1) return (whole, whole.Size);
            using (whole) return (await Task.Run(() => whole.Resize(Math.Max(1, (int)(whole.Width * scale)), Math.Max(1, (int)(whole.Height * scale)))), whole.Size);
        }
        finally { s_whole.Release(); }
    }

    /// <summary>Null when neither AwAUI nor Windows can read the file.</summary>
    public static async Task<Bitmap?> LoadAsync(string path)
    {
        if (await Task.Run(() => PngReader.Read(path)) is { } png) return png;
        byte[] bytes;
        try { bytes = await File.ReadAllBytesAsync(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("image", "Reading an image file failed", e); return null; }
        return await DecodeAsync(bytes);
    }

    /// <summary>Null when neither AwAUI nor Windows can read the content of the file.</summary>
    public static Task<Bitmap?> DecodeAsync(byte[] file) => Task.Run<Bitmap?>(async () =>
    {
        try
        {
            using (var content = new MemoryStream(file, writable: false)) if (PngReader.Read(content) is { } png) return png;
            if (ImageDecoder.CanDecode(file)) try { return ImageDecoder.Decode(file); } catch (Exception e) { Log.Info("image", $"Windows reads this file instead: {e.GetType().Name}"); }
            // TIFF, HEIC and AVIF, and unusual files of the other kinds.
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream)) { writer.WriteBytes(file); await writer.StoreAsync(); writer.DetachStream(); }
            stream.Seek(0);
            return await ReadAsync(stream);
        }
        catch (Exception e) { Log.Warn("image", "Decoding a picture failed", e); return null; }
        // The unpacked rows of the file are as large as the picture and of no use now.
        finally { Housekeeping.WorkEnded(); }
    });

    /// <summary>What Explorer shows for a file: a frame of a video, the first page of a document or the icon of the program.</summary>
    public static async Task<Bitmap?> PreviewAsync(string path)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var preview = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 256, ThumbnailOptions.ResizeThumbnail);
            return preview is null ? null : await ReadAsync(preview);
        }
        // The system reports every failure as another kind of error; a card without a preview still works.
        catch (Exception e) { Log.Warn("image", "Windows has no preview for a file", e); return null; }
    }

    static async Task<Bitmap> ReadAsync(IRandomAccessStream stream)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);
        if ((long)decoder.PixelWidth * decoder.PixelHeight > MaxPixels) throw new NotSupportedException("The picture is too large");
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        var data = pixels.DetachPixelData();
        var result = new Bitmap(new PixelSize((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight), PixelFormat.Bgra8888);
        for (int y = 0; y < result.Height; y++) data.AsSpan(y * result.Width * 4, result.Width * 4).CopyTo(result.GetRow(y));
        return result;
    }
}
