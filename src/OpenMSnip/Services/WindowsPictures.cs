using System.Runtime.InteropServices.WindowsRuntime;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace OpenMSnip.Services;

/// <summary>Pictures that Windows reads: formats of its installed codecs, such as HEIC and AVIF, and the previews that Explorer shows for any file.</summary>
static class WindowsPictures
{
    public static async Task<Bitmap> DecodeAsync(byte[] file)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(file.AsBuffer());
        stream.Seek(0);
        return await DecodeAsync(stream);
    }

    static async Task<Bitmap> DecodeAsync(IRandomAccessStream stream)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        var pixels = data.DetachPixelData();
        var result = new Bitmap(new PixelSize((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight), PixelFormat.Bgra8888);
        int row = result.Width * 4;
        for (int y = 0; y < result.Height; y++) pixels.AsSpan(y * row, row).CopyTo(result.GetRow(y));
        result.Invalidate();
        return result;
    }

    /// <summary>A frame of a video, the first page of a document or the icon of the program for this file.</summary>
    public static async Task<Bitmap?> PreviewAsync(string path)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var preview = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 256, ThumbnailOptions.ResizeThumbnail);
            return preview is null ? null : await DecodeAsync(preview);
        }
        // The system reports every failure as another kind of error; a card without a preview still works.
        catch (Exception e) { Log.Warn("image", "Windows has no preview for a file", e); return null; }
    }
}
