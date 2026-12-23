using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>The bytes of a picture and of files in the way Windows keeps them on the clipboard.</summary>
public static class ClipboardBytes
{
    const int PictureHeader = 40, FilesHeader = 20;

    /// <summary>
    /// An uncompressed picture, bottom row first. Many programs ignore the transparency, so what is fully transparent is white
    /// and not black. <paramref name="transparent"/> tells whether a format that keeps the transparency is worth adding.
    /// </summary>
    public static byte[] Picture(Bitmap image, out bool transparent)
    {
        int width = image.Width, height = image.Height, stride = checked(width * 4);
        var data = GC.AllocateUninitializedArray<byte>(checked(PictureHeader + stride * height));
        var header = data.AsSpan(0, PictureHeader);
        header.Clear();
        BinaryPrimitives.WriteInt32LittleEndian(header, PictureHeader);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], height);
        BinaryPrimitives.WriteInt16LittleEndian(header[12..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[14..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(header[20..], stride * height);
        bool rgba = image.Format == PixelFormat.Rgba8888;
        transparent = false;
        for (int y = 0; y < height; y++)
        {
            var from = MemoryMarshal.Cast<byte, uint>(image.GetRow(y)[..stride]);
            var to = MemoryMarshal.Cast<byte, uint>(data.AsSpan(PictureHeader + (height - 1 - y) * stride, stride));
            uint all = uint.MaxValue;
            foreach (uint p in from) all &= p;
            bool opaque = all >> 24 == 255;
            transparent |= !opaque;
            if (opaque && !rgba) { from.CopyTo(to); continue; }
            for (int x = 0; x < from.Length; x++) to[x] = opaque ? Swap(from[x]) : Straight(rgba ? Swap(from[x]) : from[x]);
        }
        return data;
    }

    /// <summary>The colors of a picture from <see cref="Picture"/>, without its transparency.</summary>
    public static Bitmap ToBitmap(ReadOnlySpan<byte> data)
    {
        int width = BinaryPrimitives.ReadInt32LittleEndian(data[4..]), height = BinaryPrimitives.ReadInt32LittleEndian(data[8..]), stride = width * 4;
        var image = new Bitmap(new PixelSize(width, height), PixelFormat.Bgra8888);
        for (int y = 0; y < height; y++) data.Slice(PictureHeader + (height - 1 - y) * stride, stride).CopyTo(image.GetRow(y));
        return image;
    }

    /// <summary>The same picture as a BMP file, which programs can read in every color depth. Null when the data is no picture.</summary>
    public static byte[]? BmpFile(ReadOnlySpan<byte> data)
    {
        const int FileHeader = 14, BitFields = 3;
        if (data.Length < PictureHeader) return null;
        int header = BinaryPrimitives.ReadInt32LittleEndian(data), depth = BinaryPrimitives.ReadInt16LittleEndian(data[14..]), colors = BinaryPrimitives.ReadInt32LittleEndian(data[32..]);
        if (header < PictureHeader || header > data.Length || depth is < 0 or > 32 || colors is < 0 or > 256) return null;
        // Between the header and the pixels are the masks for red, green and blue or the table of colors.
        int masks = header == PictureHeader && BinaryPrimitives.ReadInt32LittleEndian(data[16..]) == BitFields ? 12 : 0, table = 4 * (colors == 0 && depth <= 8 ? 1 << depth : colors);
        var file = new byte[FileHeader + data.Length];
        (file[0], file[1]) = ((byte)'B', (byte)'M');
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), FileHeader + header + masks + table);
        data.CopyTo(file.AsSpan(FileHeader));
        return file;
    }

    /// <summary>Exchanges red and blue.</summary>
    static uint Swap(uint p) => p & 0xFF00FF00 | (p & 0xFF) << 16 | p >> 16 & 0xFF;

    /// <summary>Colors are kept multiplied by their opacity in the app, but not on the clipboard.</summary>
    static uint Straight(uint p)
    {
        uint a = p >> 24;
        if (a == 0) return 0x00FFFFFF;
        uint Channel(int shift) => Math.Min(255, ((p >> shift & 0xFF) * 255 + a / 2) / a) << shift;
        return a == 255 ? p : a << 24 | Channel(16) | Channel(8) | Channel(0);
    }

    /// <summary>A list of files, as Explorer copies it.</summary>
    public static byte[] Files(params ReadOnlySpan<string> paths)
    {
        var names = Encoding.Unicode.GetBytes(string.Concat(string.Join('\0', paths), "\0\0"));
        var data = new byte[FilesHeader + names.Length];
        BinaryPrimitives.WriteInt32LittleEndian(data, FilesHeader);
        // The names are in Unicode.
        data[16] = 1;
        names.CopyTo(data, FilesHeader);
        return data;
    }
}
