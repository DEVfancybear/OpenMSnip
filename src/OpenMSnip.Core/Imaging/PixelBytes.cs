using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Pictures as tightly packed BGRA, the form that the codecs and the text recognition of Windows take.</summary>
public static class PixelBytes
{
    static ReadOnlySpan<uint> Row(Bitmap image, int y) => MemoryMarshal.Cast<byte, uint>(image.GetRow(y))[..image.Width];

    static bool IsOpaque(ReadOnlySpan<uint> row)
    {
        var all = Vector<uint>.AllBitsSet;
        var blocks = MemoryMarshal.Cast<uint, Vector<uint>>(row);
        foreach (var block in blocks) all &= block;
        uint rest = uint.MaxValue;
        foreach (uint pixel in row[(blocks.Length * Vector<uint>.Count)..]) rest &= pixel;
        return Vector.GreaterThanOrEqualAll(all, new Vector<uint>(0xFF000000)) && rest >= 0xFF000000;
    }

    public static bool HasTransparency(this Bitmap image)
    {
        for (int y = 0; y < image.Height; y++) if (!IsOpaque(Row(image, y))) return true;
        return false;
    }

    /// <summary>Colors as they are without their transparency. Bitmaps in memory have them multiplied.</summary>
    public static byte[] StraightBgra(this Bitmap image)
    {
        var result = new byte[image.Width * image.Height * 4];
        var pixels = MemoryMarshal.Cast<byte, uint>(result.AsSpan());
        bool rgba = image.Format == PixelFormat.Rgba8888;
        for (int y = 0; y < image.Height; y++)
        {
            var from = Row(image, y);
            var to = pixels.Slice(y * image.Width, image.Width);
            for (int x = 0; x < from.Length; x++)
            {
                uint p = rgba ? Swapped(from[x]) : from[x], a = p >> 24;
                to[x] = a == 255 ? p : a == 0 ? 0 : a << 24 | Straight(p >> 16 & 255, a) << 16 | Straight(p >> 8 & 255, a) << 8 | Straight(p & 255, a);
            }
        }
        return result;

        static uint Straight(uint color, uint alpha) => Math.Min(255, (color * 255 + alpha / 2) / alpha);
    }

    /// <summary>Exchanges red and blue.</summary>
    static uint Swapped(uint p) => p & 0xFF00FF00 | p >> 16 & 0xFF | (p & 0xFF) << 16;
}
