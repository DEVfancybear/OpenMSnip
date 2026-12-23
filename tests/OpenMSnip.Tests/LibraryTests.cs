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
                var first = store.AddPicture(png)!.Item; store.AddPicture(png); store.AddText("note"); True(File.Exists(first.Path));
                var own = Path.Combine(root, "mine.txt"); File.WriteAllText(own, "x");
                store.AddFile(own);
                Equal(3, store.Items.Count); True(!File.Exists(first.Path), "the oldest picture was removed");
                var again = new ItemStore(folder, 3);
                Equal("mine.txt", again.Items[0].Name); Equal("note", again.Items[1].Text); True(again.Items[2] is StoredPicture);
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
        Test("library: adding can be undone, and what was there before is back at its place", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-store").FullName;
            try
            {
                byte[] Png(int n) => PngCodec.Encode(Solid(4 + n, 4, "#102030"));
                ItemStore Open() => new(root, 20) { Unique = true, KeptPictures = 5 };
                var store = Open(); var picture = store.AddPicture(Png(0))!.Item; store.AddText("note"); store.AddFile(@"C:\Windows\win.ini"); store.AddPicture(Png(1));
                var before = store.Items;
                void Back(Addition? added, string what)
                {
                    True(added is { Before: not null } && store.Items[0].Id == added.Item.Id && store.Items.Count == before.Count && !store.Items.SequenceEqual(before), what);
                    store.Undo(added!); True(store.Items.SequenceEqual(before), what + " is back"); True(Open().Items.SequenceEqual(before), what + " is back after a restart"); True(File.Exists(picture.Path));
                }
                Back(store.AddPicture(Png(0), keep: true), "a picture"); True(!store.Items[^1].Kept, "it still came by itself");
                Back(store.AddText("note"), "a text"); Back(store.AddFile(@"c:\windows\WIN.INI"), "a file"); Back(store.AddPicture(Png(1)), "the first one");

                // New things are gone again, a picture with its file.
                var fresh = store.AddPicture(Png(2))!; True(fresh.Before is null && File.Exists(fresh.Item.Path)); store.Undo(fresh); True(store.Items.SequenceEqual(before) && !File.Exists(fresh.Item.Path));
                // Something newer came by itself before the button was pressed.
                var again = store.AddPicture(Png(0))!; var newer = store.AddText("newer").Item; store.Undo(again); True(store.Items.SequenceEqual([newer, .. before]), "the newer one stays in front");
                // What was removed in the meantime does not come back without its file.
                var removed = store.AddPicture(Png(0))!; store.Remove([removed.Item.Id]); int told = 0; store.Changed += () => told++; store.Undo(removed); store.Undo(removed); Equal((0, 4), (told, store.Items.Count));
            }
            finally { Directory.Delete(root, true); }
        });
        Test("library: pictures added by hand stay, the same picture is there once", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-store").FullName;
            try
            {
                byte[] Png(int n) => PngCodec.Encode(Solid(4 + n, 4, "#102030"));
                ItemStore Open() => new(Path.Combine(root, "shelf"), 5) { Unique = true, KeptPictures = 2 };
                var store = Open();
                var kept = store.AddPicture(Png(0), keep: true)!.Item; store.AddText("note");
                for (int i = 1; i < 9; i++) store.AddPicture(Png(i));
                Equal(5, store.Items.Count); True(store.Items.Any(i => i.Id == kept.Id) && store.Items.Any(i => i.Text == "note"), "pictures that come by themselves do not push it out"); True(File.Exists(kept.Path));
                Equal(4, Directory.GetFiles(Path.Combine(root, "shelf"), "*.png").Length, "the others are deleted");
                Equal(kept.Id, store.AddPicture(Png(0))!.Item.Id); Equal(5, store.Items.Count); Equal(kept.Id, store.Items[0].Id, "it moves to the front"); True(store.Items[0].Kept);
                var second = store.Items.First(i => i is StoredPicture { Kept: false }); Equal(second.Id, store.AddPicture(File.ReadAllBytes(second.Path), keep: true)!.Item.Id, "a picture from before is kept now"); True(store.Items[0].Kept);
                True(store.IsFull && store.AddPicture(Png(20), keep: true) is null, "two are the limit here"); True(store.AddPicture(Png(21)) is not null, "others still come");
                store.Remove([kept.Id]); True(!store.IsFull && store.AddPicture(Png(20), keep: true) is not null);
                var again = Open(); Equal(store.Items.Count(i => i.Kept), again.Items.Count(i => i.Kept), "it is remembered");
                File.Delete(again.Items.First(i => i is StoredPicture).Path); int count = again.Items.Count, told = 0; again.Changed += () => told++; again.Refresh(); again.Refresh(); Equal((count - 1, 1), (again.Items.Count, told), "missing files disappear");
            }
            finally { Directory.Delete(root, true); }
        });
        Test("library: the lists of version 0.1.0 are still read", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-old").FullName;
            try
            {
                string picture = Path.Combine(root, "20251102-091500-0a1b2c3d4e5f.png"), file = Path.Combine(root, "plan.txt"), index = Path.Combine(root, "index.json");
                File.WriteAllBytes(picture, PngCodec.Encode(Solid(8, 8, "#ffffff"))); File.WriteAllText(file, "x");
                string Quoted(string path) => path.Replace("\\", "\\\\");
                File.WriteAllText(index, $$"""
                    [
                      {
                        "id": "111111111111",
                        "kind": "Text",
                        "path": "",
                        "text": "Ghi ch\u00FA",
                        "added": "2025-11-02T09:16:00.1234567+07:00",
                        "name": "Ghi ch\u00FA"
                      },
                      {
                        "id": "0a1b2c3d4e5f",
                        "kind": "Picture",
                        "path": "{{Quoted(picture)}}",
                        "text": "",
                        "added": "2025-11-02T09:15:00.1234567+07:00",
                        "name": "20251102-091500-0a1b2c3d4e5f.png"
                      },
                      {
                        "id": "222222222222",
                        "kind": "File",
                        "path": "{{Quoted(file)}}",
                        "text": "",
                        "added": "2025-11-01T09:15:00.1234567+07:00",
                        "name": "plan.txt"
                      },
                      { "id": "333333333333", "kind": "File", "path": "{{Quoted(root)}}\\gone.txt", "text": "", "added": "2025-11-01T09:15:00+07:00", "name": "gone.txt" },
                      { "kind": "Text", "text": "without a number" }, null
                    ]
                    """);
                var store = new ItemStore(root, 20);
                Equal(3, store.Items.Count, "what is still there"); var added = new DateTimeOffset(2025, 11, 2, 9, 16, 0, TimeSpan.FromHours(7)).LocalDateTime;
                True(store.Items[0] is StoredText { Id: "111111111111", Content: "Ghi chú", Name: "Ghi chú", Path: "", Kept: false } text && Math.Abs((text.Added - added).TotalSeconds) < 1, store.Items[0].ToString());
                True(store.Items[1] is StoredPicture { Name: "20251102-091500-0a1b2c3d4e5f.png", Text: "" } p && p.Path == picture); True(store.Items[2] is StoredFile { Name: "plan.txt" } f && f.Path == file);
                // The list is written anew with the first change and holds the same things.
                store.AddText("new"); var again = new ItemStore(root, 20); True(store.Items.SequenceEqual(again.Items), "nothing is lost"); True(File.ReadAllText(index).Contains("\"kind\": \"Picture\""));
                again.Remove(["0a1b2c3d4e5f", "222222222222"]); True(!File.Exists(picture) && File.Exists(file), "only the picture of the store is deleted");
            }
            finally { Directory.Delete(root, true); }
        });
        Test("library: the shelf knows when it is wanted", () =>
        {
            var watch = new ShelfWatch();
            bool Rest(int from, int ms, ShelfMoment m, bool empty = false) { bool open = false; for (int t = 0; t <= ms; t += 10) open |= watch.ShouldOpen(m with { Time = from + t }, empty); watch.ShouldOpen(new ShelfMoment(from + ms), empty); return open; }
            var edge = new ShelfMoment(0, AtEdge: true, AtTop: true);
            True(!Rest(0, 540, edge) && Rest(1000, 550, edge)); True(!Rest(2000, 70, edge with { Alt = true }) && Rest(3000, 80, edge with { Alt = true }));
            True(!Rest(4000, 900, edge, empty: true) && Rest(5000, 80, edge with { Alt = true }, empty: true)); True(!Rest(6000, 900, edge with { Held = true })); True(Rest(7000, 80, edge with { Held = true, Carrying = true }, empty: true));
            watch.ShouldOpen(edge with { Time = 8000, Clicked = true }, false); True(!Rest(8010, 1100, edge)); True(Rest(9200, 550, edge));
            watch.Opened(10_000, byHand: false); True(!watch.ShouldClose(new ShelfMoment(10_490)) && watch.ShouldClose(new ShelfMoment(10_500)));
            True(!watch.ShouldClose(new ShelfMoment(11_000, Near: true)) && !watch.ShouldClose(new ShelfMoment(11_490)) && watch.ShouldClose(new ShelfMoment(11_500)));
            watch.Opened(12_000, byHand: true); True(!watch.ShouldClose(new ShelfMoment(20_000)), "it waits for the pointer"); True(!watch.ShouldClose(new ShelfMoment(21_000, Near: true, Inside: true)) && watch.ShouldClose(new ShelfMoment(21_500)));
            watch.Opened(22_000, byHand: true); True(watch.ShouldClose(new ShelfMoment(22_010, Escape: true))); True(watch.ShouldClose(new ShelfMoment(22_020, AtTop: true, Clicked: true))); True(!watch.ShouldClose(new ShelfMoment(22_030, Clicked: true)));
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
