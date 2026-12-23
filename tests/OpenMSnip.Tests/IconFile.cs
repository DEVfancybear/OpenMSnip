using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;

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

    /// <summary>
    /// Draws the icon and the picture that links to the project show, around a picture of the toolbar from the tests:
    /// "OpenMSnip.Tests --preview screens/toolbar-large.png docs".
    /// </summary>
    public static void WritePreview(string toolbar, string folder)
    {
        PngCodec.Save(AppIcon.Bitmap(256), Path.Combine(folder, "icon.png"));
        using var bar = PngCodec.Decode(File.ReadAllBytes(toolbar));
        using var icon = AppIcon.Bitmap(200);
        using var preview = Pixels.Render(new PixelSize(1280, 640), 1, dc =>
        {
            dc.FillRect(new Rect(0, 0, 1280, 640), new LinearGradientBrush(new Point(0, 0), new Point(1280, 640), [new GradientStop(0, Color.Parse("#0f1d45")), new GradientStop(1, Color.Parse("#241a6b"))]));
            dc.DrawImage(icon, new Rect(96, 104, 200, 200));
            TextRendering.Layout("OpenMSnip", 92, Color.White, bold: true).Paint(dc, new Point(336, 96));
            TextRendering.Layout("Screenshot tool and screen recorder for Windows", 34, Color.Parse("#c9d6ff")).Paint(dc, new Point(340, 222));
            TextRendering.Layout("Draw · Pin · Scroll · GIF and MP4 · Read text · Translate", 26, Color.Parse("#93a5e6")).Paint(dc, new Point(340, 274));
            float width = Math.Min(1200, bar.Width), height = width * bar.Height / bar.Width;
            dc.DrawImage(bar, new Rect((1280 - width) / 2, 420, width, height), ImageSampling.Linear);
        });
        PngCodec.Save(preview, Path.Combine(folder, "social-preview.png"));
    }
}
