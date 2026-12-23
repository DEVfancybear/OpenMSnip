using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Pictures as tightly packed BGRA, the form that the codecs and the text recognition of Windows take.</summary>
public static class PixelBytes
{
    static ReadOnlySpan<uint> Row(Bitmap image, int y) => MemoryMarshal.Cast<byte, uint>(image.GetRow(y))[..image.Width];

    internal static bool IsOpaque(ReadOnlySpan<uint> row)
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

    /// <summary>On white, for formats and services without transparency.</summary>
    public static byte[] OpaqueBgra(this Bitmap image)
    {
        var result = GC.AllocateUninitializedArray<byte>(image.Width * image.Height * 4);
        var pixels = MemoryMarshal.Cast<byte, uint>(result.AsSpan());
        bool rgba = image.Format == PixelFormat.Rgba8888;
        for (int y = 0; y < image.Height; y++) OnWhite(Row(image, y), pixels.Slice(y * image.Width, image.Width), rgba);
        return result;
    }

    /// <summary>Colors in memory are multiplied by their opacity, so what is missing to 255 is white in all of them. The same sum makes the opacity itself 255.</summary>
    static void OnWhite(ReadOnlySpan<uint> from, Span<uint> to, bool rgba)
    {
        var source = MemoryMarshal.Cast<uint, Vector<uint>>(from);
        var target = MemoryMarshal.Cast<uint, Vector<uint>>(to);
        Vector<uint> full = new(255), everywhere = new(0x01010101);
        for (int i = 0; i < source.Length; i++)
        {
            var p = rgba ? Swapped(source[i]) : source[i];
            target[i] = Vector.AddSaturate(p.As<uint, byte>(), ((full - Vector.ShiftRightLogical(p, 24)) * everywhere).As<uint, byte>()).As<byte, uint>();
        }
        for (int x = source.Length * Vector<uint>.Count; x < from.Length; x++)
        {
            uint p = rgba ? Swapped(from[x]) : from[x], white = 255 - (p >> 24);
            to[x] = 0xFF000000 | Math.Min(255, (p >> 16 & 255) + white) << 16 | Math.Min(255, (p >> 8 & 255) + white) << 8 | Math.Min(255, (p & 255) + white);
        }
    }

    /// <summary>Colors as they are without their transparency. Bitmaps in memory have them multiplied.</summary>
    public static byte[] StraightBgra(this Bitmap image)
    {
        var result = new byte[image.Width * image.Height * 4];
        var pixels = MemoryMarshal.Cast<byte, uint>(result.AsSpan());
        bool rgba = image.Format == PixelFormat.Rgba8888;
        for (int y = 0; y < image.Height; y++) Straight(Row(image, y), pixels.Slice(y * image.Width, image.Width), rgba);
        return result;
    }

    /// <summary>One row with red first, as files have it, and the colors as they are without their transparency.</summary>
    internal static void StraightRgba(this Bitmap image, int y, Span<uint> to) => Straight(Row(image, y), to, image.Format != PixelFormat.Rgba8888);

    static void Straight(ReadOnlySpan<uint> from, Span<uint> to, bool swap)
    {
        if (IsOpaque(from)) { if (swap) Swap(from, to); else from.CopyTo(to); return; }
        for (int x = 0; x < from.Length; x++)
        {
            uint p = swap ? Swapped(from[x]) : from[x], a = p >> 24;
            to[x] = a == 255 ? p : a == 0 ? 0 : a << 24 | Color(p >> 16 & 255, a) << 16 | Color(p >> 8 & 255, a) << 8 | Color(p & 255, a);
        }

        static uint Color(uint color, uint alpha) => Math.Min(255, (color * 255 + alpha / 2) / alpha);
    }

    /// <summary>Exchanges red and blue in a row.</summary>
    internal static void Swap(ReadOnlySpan<uint> from, Span<uint> to)
    {
        var source = MemoryMarshal.Cast<uint, Vector<uint>>(from);
        var target = MemoryMarshal.Cast<uint, Vector<uint>>(to);
        for (int i = 0; i < source.Length; i++) target[i] = Swapped(source[i]);
        for (int x = source.Length * Vector<uint>.Count; x < from.Length; x++) to[x] = Swapped(from[x]);
    }

    /// <summary>Exchanges red and blue.</summary>
    static Vector<uint> Swapped(Vector<uint> p) => p & new Vector<uint>(0xFF00FF00) | Vector.ShiftRightLogical(p, 16) & new Vector<uint>(0xFF) | Vector.ShiftLeft(p & new Vector<uint>(0xFF), 16);
    static uint Swapped(uint p) => p & 0xFF00FF00 | p >> 16 & 0xFF | (p & 0xFF) << 16;
}
