using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static class LibraryTests
{
    static Bitmap Solid(int w, int h, string color) => Pixels.Render(new PixelSize(w, h), 1, _ => { }, Color.Parse(color));
    static void Same(Rect expected, Rect actual) => True(MathF.Abs(expected.X - actual.X) + MathF.Abs(expected.Y - actual.Y) + MathF.Abs(expected.Width - actual.Width) + MathF.Abs(expected.Height - actual.Height) < 0.01f, $"expected {expected}, got {actual}");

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
                File.WriteAllText(Path.Combine(folder, "index.json"), $$"""[{"id":"a","kind":"Picture","path":"{{System.Text.Json.JsonEncodedText.Encode(Path.Combine(folder, "..", "photo.png"))}}","text":"","added":"2026-01-01T00:00:00"}]""");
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
            // The median height is 100, so the tall picture gets smaller instead of the others larger.
            var (cells, canvas) = Collage.Arrange(sizes, o);
            Same(new Rect(20, 20, 200, 100), cells[0]); Same(new Rect(230, 20, 50, 100), cells[1]); Equal(new Size(410, 140), canvas);
            (cells, canvas) = Collage.Arrange(sizes, o with { Fit = CollageFit.Center }); Same(new Rect(20, 70, 200, 100), cells[0]); Equal(new Size(460, 240), canvas);
            (cells, canvas) = Collage.Arrange(sizes, o with { Layout = CollageLayout.Vertical, Fit = CollageFit.Start }); Same(new Rect(20, 130, 100, 200), cells[1]); Equal(new Size(240, 460), canvas);
            // Cells of a grid are never tiny. Filled ones are all the same, otherwise the whole picture is inside of its cell.
            (cells, canvas) = Collage.Arrange(sizes, o with { Layout = CollageLayout.Grid }); Equal(new Size(290, 290), canvas); Same(new Rect(20, 20, 120, 120), cells[0]); Same(new Rect(20, 150, 120, 120), cells[2]);
            (cells, canvas) = Collage.Arrange(sizes, o with { Layout = CollageLayout.Grid, Fit = CollageFit.Center }); Same(new Rect(20, 50, 120, 60), cells[0]); Same(new Rect(180, 20, 60, 120), cells[1]);
            (cells, canvas) = Collage.Arrange(sizes, o with { Layout = CollageLayout.Grid, Fit = CollageFit.Start }); Same(new Rect(20, 20, 120, 60), cells[0]); Equal(new Size(290, 290), canvas);
            (cells, canvas) = Collage.Arrange([new(5000, 9000), new(6000, 9000)], o); T.Near(2400, cells[0].Height); T.Near(20 + 1333.33 + 10 + 1600 + 20, canvas.Width); T.Near(2440, canvas.Height);
            Equal("A", Collage.Letters(0)); Equal("Z", Collage.Letters(25)); Equal("AA", Collage.Letters(26));
            Equal("Before,2,3,After", string.Join(",", Enumerable.Range(0, 4).Select(i => Collage.Label(CollageBadge.Compare, i, 4)))); Equal("Before", Collage.Label(CollageBadge.Compare, 0, 1));
        });
        Test("library: collage picture", () =>
        {
            Bitmap[] images = [Solid(200, 100, "#ff0000"), Solid(200, 100, "#00ff00")];
            var plain = new CollageOptions { Gap = 10, Padding = 20, Corner = 0, Shadow = false, Background = CollageBackground.White };
            using var picture = Collage.Render(images, plain);
            Equal(450, picture.Width); Equal(140, picture.Height);
            Equal(new Rgb(255, 255, 255), picture.Sample(5, 5)); Equal(new Rgb(255, 0, 0), picture.Sample(25, 25)); Equal(new Rgb(0, 255, 0), picture.Sample(400, 100)); Equal(new Rgb(255, 255, 255), picture.Sample(225, 70));
            using var square = Collage.Render(images, new CollageOptions { Aspect = BackdropAspect.Ratio1x1, Badge = CollageBadge.Numbers, Background = new CollageBackground.Gradient(CollageGradient.Aurora) }, limit: 300);
            Equal(300, square.Width); Equal(300, square.Height);
            using var clear = Collage.Render(images, plain with { Background = CollageBackground.None, Shadow = true }); Equal(0, clear.GetRow(5)[5 * 4 + 3]); Equal(255, clear.GetRow(60)[60 * 4 + 3]);
            // The shadow lies below the pictures only, and an outline is drawn on their edge.
            using var soft = Collage.Render(images, plain with { Shadow = true, Padding = 40 });
            int under = soft.Sample(140, 145).G, above = soft.Sample(140, 34).G; True(under < 250 && under < above, $"below {under}, above {above}"); Equal(new Rgb(255, 0, 0), soft.Sample(140, 90)); True(soft.Sample(140, 40).R < 255, "outline");
        });
        Test("library: a grid cuts a picture of another shape at both sides", () =>
        {
            using var wide = Pixels.Render(new PixelSize(400, 100), 1, dc => { dc.FillRect(new Rect(0, 0, 100, 100), Color.Parse("#ff0000")); dc.FillRect(new Rect(300, 0, 100, 100), Color.Parse("#0000ff")); }, Color.Parse("#00ff00"));
            using var first = Solid(200, 200, "#ffffff"); using var last = Solid(200, 200, "#ffffff");
            using var grid = Collage.Render([first, wide, last], new CollageOptions { Layout = CollageLayout.Grid, Columns = 3, Gap = 0, Padding = 0, Corner = 0, Shadow = false });
            Equal(new PixelSize(600, 200), grid.Size); Equal(new Rgb(0, 255, 0), grid.Sample(205, 100)); Equal(new Rgb(0, 255, 0), grid.Sample(395, 100));
        });
        Test("library: size of a collage", () =>
        {
            Bitmap[] images = [Solid(200, 100, "#ff0000"), Solid(200, 100, "#00ff00")];
            var o = new CollageOptions { Gap = 10, Padding = 20, Corner = 0, Shadow = false };
            foreach (var (percent, size) in new[] { (100, new PixelSize(450, 140)), (50, new(225, 70)), (200, new(900, 280)), (25, new(113, 35)) })
            {
                Equal(size, Collage.OutputSize([.. images.Select(i => i.Size)], o with { Percent = percent }));
                using var picture = Collage.Render(images, o with { Percent = percent }); Equal(size, picture.Size); Equal(new Rgb(255, 0, 0), picture.Sample(size.Width / 4, size.Height / 2));
                using var joined = Collage.Render(images, o); var resized = Collage.Resized(joined, percent); Equal(size, resized.Size); True(ReferenceEquals(joined, resized) == (percent == 100));
            }
            // The longest side of a result is limited, whatever is asked for.
            var huge = Collage.OutputSize([new(2000, 12000), new(2000, 12000)], new CollageOptions { Layout = CollageLayout.Vertical, Percent = 200, Gap = 0, Padding = 0 }); Equal(16384, huge.Height); Equal(1365, huge.Width);
        });
        Test("library: backgrounds of a collage in the settings, also those of version 0.1.0", () =>
        {
            foreach (var (background, text) in new[] { (CollageBackground.LightGray, "#F4F6FA"), (new CollageBackground.Gradient(CollageGradient.Mint), "mint"), (CollageBackground.None, "transparent") })
            {
                var json = new AppConfig { Collage = new() { Background = background } }.ToJson(); True(json.Contains($"\"background\": \"{text}\""), json); True(!json.Contains("\"gradient\""), "the old name is not written"); Equal(background, AppConfig.Parse(json).Collage.Background);
            }
            static CollageOptions Old(string background, string gradient) => AppConfig.Parse($$$$"""{"collage":{"layout":"Grid","fit":"Center","background":"{{{{background}}}}","gradient":"{{{{gradient}}}}","aspect":"Ratio4x3","badge":"Letters","gap":16,"padding":24,"corner":10,"columns":3,"watermark":{"style":"None","text":"","opacity":0.78,"sizeScale":1,"includeDate":false}}}""").Collage;
            var old = Old("Dark", "OceanAurora"); Equal(new CollageOptions { Layout = CollageLayout.Grid, Fit = CollageFit.Center, Background = CollageBackground.Dark, Aspect = BackdropAspect.Ratio4x3, Badge = CollageBadge.Letters, Gap = 16, Padding = 24, Corner = 10, Columns = 3 }, old);
            Equal(CollageBackground.LightGray, Old("LightGray", "WarmSunset").Background); Equal(CollageBackground.White, Old("White", "WarmSunset").Background); Equal(CollageBackground.None, Old("Transparent", "WarmSunset").Background);
            foreach (var (name, colors) in new[] { ("OceanAurora", CollageGradient.Aurora), ("WarmSunset", CollageGradient.Sunset), ("EmeraldMist", CollageGradient.Mint), ("CleanStudio", CollageGradient.Dawn), ("NoirCarbon", CollageGradient.Obsidian) })
                Equal<CollageBackground>(new CollageBackground.Gradient(colors), Old("Gradient", name).Background);
            Equal(new CollageOptions(), AppConfig.Parse("""{"collage":{"background":"plaid"}}""").Collage); Equal(new CollageOptions(), AppConfig.Parse("""{"collage":{"background":null,"watermark":null}}""").Collage);
            var wild = AppConfig.Parse("""{"collage":{"gap":-5,"padding":9000,"corner":900,"percent":1,"columns":-2}}""").Collage; Equal((0, 120, 60, 25, 0), (wild.Gap, wild.Padding, wild.Corner, wild.Percent, wild.Columns));
        });
        Test("library: the size of a PNG from its first bytes", () =>
        {
            var path = Path.Combine(Path.GetTempPath(), $"openmsnip-{Guid.NewGuid():N}.png");
            try
            {
                using var picture = Solid(321, 123, "#ff0000"); File.WriteAllBytes(path, AwAUI.Imaging.PngCodec.Encode(picture)); Equal(new PixelSize(321, 123), PngHeader.Size(path));
                File.WriteAllText(path, "short"); True(PngHeader.Size(path) is null); File.WriteAllBytes(path, new byte[64]); True(PngHeader.Size(path) is null);
            }
            finally { File.Delete(path); }
            True(PngHeader.Size(path) is null, "gone"); True(PngHeader.Size("") is null);
        });
    }
}
