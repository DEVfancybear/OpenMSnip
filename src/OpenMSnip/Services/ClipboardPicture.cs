using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Services;

/// <summary>The picture on the clipboard, in whatever form the other program has put it there.</summary>
public static class ClipboardPicture
{
    const uint Picture = 8;

    /// <summary>
    /// Null when there is none. AwAUI reads what most programs write. Some write only a PNG file, and older ones and scanners
    /// a picture with few colors, which Windows can read.
    /// </summary>
    public static async Task<Bitmap?> ReadAsync()
    {
        if (await Application.Current!.Platform.Clipboard.GetImageAsync() is { } image) return image;
        if (OtherPrograms.Current.Clipboard is not { } raw) return null;
        byte[]? png = null, pixels = null;
        await Task.Run(() => raw.Use(c => { if (c.TryRead(raw.Format("PNG"), long.MaxValue, out png) && png is null) c.TryRead(Picture, long.MaxValue, out pixels); }));
        return (png ?? ClipboardBytes.BmpFile(pixels)) is { } file ? await PictureCodecs.DecodeAsync(file) : null;
    }
}
