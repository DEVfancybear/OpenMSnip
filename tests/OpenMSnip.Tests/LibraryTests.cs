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
        Test("library: pictures added by hand stay, the same picture is there once", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-store").FullName;
            try
            {
                byte[] Png(int n) => PngCodec.Encode(Solid(4 + n, 4, "#102030"));
                ItemStore Open() => new(Path.Combine(root, "shelf"), 5) { Unique = true, KeptPictures = 2 };
                var store = Open();
                var kept = store.AddPicture(Png(0), keep: true)!; store.AddText("note");
                for (int i = 1; i < 9; i++) store.AddPicture(Png(i));
                Equal(5, store.Items.Count); True(store.Items.Any(i => i.Id == kept.Id) && store.Items.Any(i => i.Text == "note"), "pictures that come by themselves do not push it out"); True(File.Exists(kept.Path));
                Equal(4, Directory.GetFiles(Path.Combine(root, "shelf"), "*.png").Length, "the others are deleted");
                Equal(kept.Id, store.AddPicture(Png(0))!.Id); Equal(5, store.Items.Count); Equal(kept.Id, store.Items[0].Id, "it moves to the front"); True(store.Items[0].Kept);
                var second = store.Items.First(i => i is StoredPicture { Kept: false }); Equal(second.Id, store.AddPicture(File.ReadAllBytes(second.Path), keep: true)!.Id, "a picture from before is kept now"); True(store.Items[0].Kept);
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
