using System.Runtime.InteropServices.WindowsRuntime;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using OpenMSnip.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace OpenMSnip.Ocr;

/// <summary>Makes a picture small enough for a recognition service.</summary>
public static class ServicePicture
{
    static readonly float[] s_qualities = [0.88f, 0.76f, 0.62f, 0.55f];

    /// <summary>PNG when it fits, because letters stay sharp in it, else the best JPEG that fits.</summary>
    public static async Task<EncodedImage> EncodeAsync(Bitmap image, (int Edge, int Bytes) limit)
    {
        float zoom = MathF.Min(1, limit.Edge / (float)Math.Max(image.Width, image.Height));
        using var reduced = zoom < 1 ? await Task.Run(() => image.Resize(Math.Max(1, (int)(image.Width * zoom)), Math.Max(1, (int)(image.Height * zoom)))) : null;
        var small = reduced ?? image;
        var bytes = await Task.Run(() => PngWriter.Encode(small));
        if (bytes.Length <= limit.Bytes) return new EncodedImage(bytes);
        var pixels = ImageActions.OpaqueBgra(small);
        foreach (float quality in s_qualities)
        {
            bytes = await Jpeg(pixels, small.Width, small.Height, quality);
            if (bytes.Length <= limit.Bytes) break;
        }
        return new EncodedImage(bytes);
    }

    static async Task<byte[]> Jpeg(byte[] bgra, int width, int height, float quality)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(quality, global::Windows.Foundation.PropertyType.Single) });
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96, 96, bgra);
        await encoder.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }
}
