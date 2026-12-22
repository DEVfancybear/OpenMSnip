using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static class LibraryTests
{
    static Bitmap Solid(int w, int h, string color) => Pixels.Render(new PixelSize(w, h), 1, _ => { }, Color.Parse(color));

    public static void Run()
    {
        Test("library: items survive a restart and old pictures are deleted", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-store").FullName;
            try
            {
                var folder = Path.Combine(root, "shelf");
                var store = new ItemStore(folder, 3);
                var png = PngCodec.Encode(Solid(4, 4, "#ff0000"));
                var first = store.AddPicture(png)!; store.AddPicture(png); store.AddText("note"); True(File.Exists(first.Path));
                var own = Path.Combine(root, "mine.txt"); File.WriteAllText(own, "x");
                store.AddFile(own);
                Equal(3, store.Items.Count); True(!File.Exists(first.Path), "the oldest picture was removed");
                var again = new ItemStore(folder, 3);
                Equal("mine.txt", again.Items[0].Name); Equal("note", again.Items[1].Text); Equal(ItemKind.Picture, again.Items[2].Kind);
                again.AddFile(own); Equal(3, again.Items.Count);
                again.Remove(again.Items.Select(i => i.Id)); Equal(0, again.Items.Count); True(File.Exists(own), "a file of the user is never deleted");
                Equal(0, Directory.GetFiles(folder, "*.png").Length); True(new ItemStore(folder, 0).AddPicture(png) is null);
            }
            finally { Directory.Delete(root, true); }
        });
        Test("library: a changed index cannot delete files elsewhere", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-store").FullName;
            try
            {
                var folder = Path.Combine(root, "shelf"); Directory.CreateDirectory(folder);
                var victim = Path.Combine(root, "photo.png"); File.WriteAllText(victim, "x");
                File.WriteAllText(Path.Combine(folder, "index.json"), $$"""[{"id":"a","kind":"Picture","path":{{System.Text.Json.JsonSerializer.Serialize(Path.Combine(folder, "..", "photo.png"))}},"text":"","added":"2026-01-01T00:00:00"}]""");
                var store = new ItemStore(folder, 5); Equal(1, store.Items.Count); store.Remove(["a"]);
                True(File.Exists(victim));
                File.WriteAllText(Path.Combine(folder, "index.json"), "{broken"); Equal(0, new ItemStore(folder, 5).Items.Count);
            }
            finally { Directory.Delete(root, true); }
        });
        Test("library: collage layouts", () =>
        {
            PixelSize[] sizes = [new(200, 100), new(100, 200), new(100, 100)];
            var o = new CollageOptions { Gap = 10, Padding = 20 };
            var (cells, canvas) = Collage.Arrange(sizes, o);
            Equal(new Rect(20, 20, 400, 200), cells[0]); Equal(new Rect(430, 20, 100, 200), cells[1]); Equal(new Size(760, 240), canvas);
            (cells, canvas) = Collage.Arrange(sizes, o with { Fit = CollageFit.Center }); Equal(new Rect(20, 70, 200, 100), cells[0]); Equal(new Size(460, 240), canvas);
            (cells, canvas) = Collage.Arrange(sizes, o with { Layout = CollageLayout.Vertical, Fit = CollageFit.Start }); Equal(new Rect(20, 130, 100, 200), cells[1]); Equal(new Size(240, 460), canvas);
            (cells, canvas) = Collage.Arrange(sizes, o with { Layout = CollageLayout.Grid }); Equal(new Size(250, 250), canvas); Equal(new Rect(20, 45, 100, 50), cells[0]);
            Equal("A", Collage.Letters(0)); Equal("Z", Collage.Letters(25)); Equal("AA", Collage.Letters(26));
        });
        Test("library: collage picture", () =>
        {
            Bitmap[] images = [Solid(200, 100, "#ff0000"), Solid(200, 100, "#00ff00")];
            using var picture = Collage.Render(images, new CollageOptions { Gap = 10, Padding = 20, Corner = 0, Background = CollageBackground.White });
            Equal(450, picture.Width); Equal(140, picture.Height);
            Equal(new Rgb(255, 255, 255), picture.Sample(5, 5)); Equal(new Rgb(255, 0, 0), picture.Sample(25, 25)); Equal(new Rgb(0, 255, 0), picture.Sample(400, 100)); Equal(new Rgb(255, 255, 255), picture.Sample(225, 70));
            using var square = Collage.Render(images, new CollageOptions { Aspect = BackdropAspect.Ratio1x1, Badge = CollageBadge.Numbers, Background = CollageBackground.Gradient }, limit: 300);
            Equal(300, square.Width); Equal(300, square.Height);
        });
    }
}
