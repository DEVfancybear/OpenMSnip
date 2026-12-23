using System.Buffers.Binary;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>The size of a PNG file from its first bytes, without decoding the picture.</summary>
public static class PngHeader
{
    const int Length = 24;

    /// <summary>Null when the file cannot be read or is not a PNG.</summary>
    public static PixelSize? Size(string path)
    {
        Span<byte> head = stackalloc byte[Length];
        try
        {
            using var file = File.OpenRead(path);
            if (file.ReadAtLeast(head, Length, throwOnEndOfStream: false) < Length) return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
        return Size(head);
    }

    public static PixelSize? Size(ReadOnlySpan<byte> head)
    {
        if (head.Length < Length || !head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return null;
        int width = BinaryPrimitives.ReadInt32BigEndian(head[16..]), height = BinaryPrimitives.ReadInt32BigEndian(head[20..]);
        return width > 0 && height > 0 ? new PixelSize(width, height) : null;
    }
}
