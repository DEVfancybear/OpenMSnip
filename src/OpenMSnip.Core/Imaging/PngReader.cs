using System.Runtime.InteropServices;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Reads a PNG file straight into the memory of the picture. The decoder of AwAUI needs three times as much on the way, which stays behind as garbage.</summary>
public static class PngReader
{
    internal static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);

    /// <summary>Null when the file has to be read in the usual way: other formats, rare kinds of PNG and damaged files.</summary>
    public static Bitmap? Read(string path)
    {
        try { using var file = Open(path); return Read(file); }
        catch (Exception e) when (IsUnreadable(e)) { return null; }
    }

    /// <inheritdoc cref="Read(string)"/>
    public static Bitmap? Read(Stream file)
    {
        Bitmap? result = null;
        try
        {
            using var rows = PngRows.Open(file);
            if (rows is null) return null;
            result = new Bitmap(rows.Size, PixelFormat.Bgra8888);
            for (int y = 0; y < result.Height; y++) Store(rows.Next(), MemoryMarshal.Cast<byte, uint>(result.GetRow(y))[..result.Width], rows.Channels);
            return result;
        }
        catch (Exception e) when (IsUnreadable(e)) { result?.Dispose(); return null; }
    }

    internal static bool IsUnreadable(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException or OutOfMemoryException;

    /// <summary>In memory blue comes first, and the colors are multiplied by the opacity, rounded as AwAUI does it.</summary>
    static void Store(ReadOnlySpan<byte> from, Span<uint> to, int channels)
    {
        if (channels == 3) { for (int x = 0, i = 0; x < to.Length; x++, i += 3) to[x] = 0xFF000000 | (uint)from[i] << 16 | (uint)from[i + 1] << 8 | from[i + 2]; return; }
        var pixels = MemoryMarshal.Cast<byte, uint>(from);
        if (PixelBytes.IsOpaque(pixels)) { PixelBytes.Swap(pixels, to); return; }
        for (int x = 0; x < to.Length; x++)
        {
            uint p = pixels[x], a = p >> 24;
            to[x] = a << 24 | Times(p & 255, a) << 16 | Times(p >> 8 & 255, a) << 8 | Times(p >> 16 & 255, a);
        }

        static uint Times(uint color, uint alpha) => (color * alpha + 127) / 255;
    }
}
