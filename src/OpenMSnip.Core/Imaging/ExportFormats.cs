using System.Collections.Frozen;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public enum ExportFormat { Png, Jpeg, Bmp, Tiff, Heic, Avif }

/// <summary>What a picture file can hold.</summary>
/// <param name="Extensions">The usual one first.</param>
/// <param name="Quality">Between 0 and 1, for formats that give up details for size.</param>
/// <param name="NeedsCodec">Windows writes it only with an extension from its store.</param>
public sealed record FormatInfo(string Name, string[] Extensions, bool Transparent = false, float? Quality = null, int MaxSide = int.MaxValue, bool NeedsCodec = false);

public static class ExportFormats
{
    static readonly FrozenDictionary<ExportFormat, FormatInfo> s_all = new Dictionary<ExportFormat, FormatInfo>
    {
        [ExportFormat.Png] = new("PNG", ["png"], Transparent: true),
        [ExportFormat.Jpeg] = new("JPEG", ["jpg", "jpeg"], Quality: 0.92f, MaxSide: 65535),
        [ExportFormat.Bmp] = new("BMP", ["bmp"]),
        [ExportFormat.Tiff] = new("TIFF", ["tiff", "tif"], Transparent: true),
        [ExportFormat.Heic] = new("HEIC", ["heic", "heif"], Quality: 0.86f, NeedsCodec: true),
        [ExportFormat.Avif] = new("AVIF", ["avif"], Quality: 0.84f, NeedsCodec: true),
    }.ToFrozenDictionary();

    static readonly FrozenDictionary<string, ExportFormat> s_byExtension =
        s_all.SelectMany(f => f.Value.Extensions, (f, e) => KeyValuePair.Create("." + e, f.Key)).ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static FormatInfo Info(this ExportFormat format) => s_all[format];
    public static string Extension(this ExportFormat format) => format.Info().Extensions[0];

    /// <summary>The format that the name of a file asks for. Names without a known extension get PNG.</summary>
    public static ExportFormat Of(string path) => s_byExtension.GetValueOrDefault(Path.GetExtension(path), ExportFormat.Png);

    /// <summary>JPEG cannot hold long scrolling screenshots.</summary>
    public static bool Fits(this ExportFormat format, Bitmap image) => Math.Max(image.Width, image.Height) <= format.Info().MaxSide;
}
