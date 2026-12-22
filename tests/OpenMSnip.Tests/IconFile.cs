using AwAUI.Imaging;

namespace OpenMSnip.Tests;

/// <summary>Writes the program icon from the same drawing that the tray uses: "OpenMSnip.Tests --icon app.ico".</summary>
public static class IconFile
{
    public static void Write(string path)
    {
        int[] sizes = [16, 20, 24, 32, 48, 64, 128, 256];
        var pictures = sizes.Select(s => PngCodec.Encode(AppIcon.Bitmap(s))).ToList();
        using var w = new BinaryWriter(File.Create(path));
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)32); w.Write(pictures[i].Length); w.Write(offset);
            offset += pictures[i].Length;
        }
        foreach (var p in pictures) w.Write(p);
    }
}
