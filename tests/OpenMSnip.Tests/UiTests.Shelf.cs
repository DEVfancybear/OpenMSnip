using System.Text;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using OpenMSnip.Services;
using OpenMSnip.Shelf;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class UiTests
{
    static HeadlessWindow ShelfWindow => Window("OpenMSnip Shelf");
    static Bitmap Plain(int w, int h, string color) => Pixels.Render(new PixelSize(w, h), 1, _ => { }, Color.Parse(color));
    static string Written(string name, byte[] content) { var path = Path.Combine(Directory.CreateDirectory(AppConfig.Directory).FullName, name); File.WriteAllBytes(path, content); return path; }

    /// <summary>An empty shelf of its own on the simulated display. Keys and buttons are those of the test, not of the person at the computer.</summary>
    static Task OnShelf(Func<Shelf.ShelfWindow, Task> body, float scale = 1) => OnDesk(async () =>
    {
        Library.Shelf.Remove(Library.Shelf.Items.Select(i => i.Id));
        var keys = Shelf.ShelfWindow.KeyState;
        Shelf.ShelfWindow.KeyState = _ => 0;
        App.Config.ShelfTrigger = ShelfTrigger.ManualOnly;
        using var shelf = new Shelf.ShelfWindow();
        try { await body(shelf); }
        finally { Shelf.ShelfWindow.KeyState = keys; App.Config.ShelfTrigger = ShelfTrigger.TopEdgeHover; Library.Shelf.Remove(Library.Shelf.Items.Select(i => i.Id)); }
    }, scale);

    static Point CardAt(int index) { var r = Tree(ShelfWindow).Where(e => e.HasClass("sh-card")).ElementAt(index).GetBoundingClientRect(); return new Point(r.Center.X, r.Y + 34); }

    static async Task PointAt(int card) { Pointer(ShelfWindow, RawPointerEventType.Move, CardAt(card)); await Frames(120); }


    static async Task ShelfScenarios()
    {
        await TestAsync("ui shelf: a click copies, Ctrl chooses in order", () => OnShelf(async shelf =>
        {
            using Bitmap red = Plain(200, 100, "#ff0000"), green = Plain(120, 160, "#00ff00"), blue = Plain(300, 100, "#0000ff");
            foreach (var p in new[] { red, green, blue }) await Library.AddPictureAsync(Library.Shelf, p, keep: true);
            Library.Shelf.AddText("A note\nwith two lines"); Library.Shelf.AddFile(Written("letter.txt", "Hello"u8.ToArray()));
            shelf.Toggle(); await Frames(900); await PointAt(3); Save(ShelfWindow, "shelf-cards");
            var texts = Tree(ShelfWindow).OfType<TextElement>().Select(t => t.Content).ToList();
            foreach (var expected in new[] { "300×100", "120×160", "200×100", "TXT", "letter", "21 characters", $"{DateTime.Now:HH}" }) True(texts.Any(t => t?.Contains(expected) == true), $"{expected} in {string.Join(" | ", texts)}");
            // Newest first: file, text, blue, green, red.
            await Click(ShelfWindow, CardAt(3)); True(Same(green, (await CopiedPicture())!)); True(shelf.IsOpen, "the shelf stays open");
            await Click(ShelfWindow, CardAt(1)); Equal("A note\nwith two lines", await Copied());
            async Task Choose(int card) { Pointer(ShelfWindow, RawPointerEventType.Move, CardAt(card)); Pointer(ShelfWindow, RawPointerEventType.Down, CardAt(card), PointerButtons.Left, PointerButtons.Left, Ctrl); Pointer(ShelfWindow, RawPointerEventType.Up, CardAt(card), PointerButtons.Left, m: Ctrl); await Frames(); }
            await Choose(4); await Choose(2); await Choose(3); await Choose(3); await Choose(3); Save(ShelfWindow, "shelf-order");
            Equal("1,2,3", string.Join(",", new[] { 4, 2, 3 }.Select(i => Tree(ShelfWindow).Where(e => e.HasClass("sh-card")).ElementAt(i)).Select(c => All(c).First(e => e.HasClass("sh-order")).Children.OfType<TextElement>().Single().Content)));
            await Push(ShelfWindow, "Copy the files"); await Frames(150);
            Equal("200,300,120", string.Join(",", (await s_platform.Clipboard.GetFilesAsync()).Select(f => ImageDecoder.Load(f.Path).Width)), "in the order of the clicks");
            await Push(ShelfWindow, "Join the pictures (3)"); await Frames(900); True(!shelf.IsOpen); await Push(Newest, "Copy"); var joined = (await CopiedPicture())!;
            Equal("#FF0000 #0000FF #00FF00", string.Join(" ", Colors(joined).Select(c => $"#{c.R:X2}{c.G:X2}{c.B:X2}")), $"the collage of {joined.Size} has the same order");
        }));
        await TestAsync("ui shelf: every card has buttons and a menu", () => OnShelf(async shelf =>
        {
            using var picture = Article(); await Library.AddPictureAsync(Library.Shelf, picture, keep: true); Library.Shelf.AddText("Some words"); var file = Written("table.csv", "a;b"u8.ToArray()); Library.Shelf.AddFile(file);
            async Task Fresh() { App.Controller.Pins.CloseAll(); foreach (var w in Application.Current!.WindowManager!.Windows.ToList()) if (w.Title != "OpenMSnip Shelf") w.Close(); if (!shelf.IsOpen) shelf.Toggle(); await Frames(300); }
            async Task Menu(int card, string text) { await Fresh(); await Click(ShelfWindow, CardAt(card), PointerButtons.Right); await Pick(text); await Frames(200); }
            async Task Button(int card, string name) { await Fresh(); await PointAt(card); await Push(ShelfWindow, name); await Frames(300); }
            int Others() => s_platform.Windows.Count(w => !w.IsClosed && w.Options.Title is not ("OpenMSnip Shelf" or "OpenMSnip" or "OpenMSnip Tip"));
            await Button(2, "Copy"); True(Same(picture, (await CopiedPicture())!)); await Button(2, "Pin to desktop"); Equal(620, ThePin.Content.Image.Width);
            await Button(2, "Edit"); Equal(1, Others(), "the editor"); App.Config.OcrPresentation = OcrPresentation.DualPane; await Button(2, "Recognize text"); Equal(1, Others(), "the recognized text"); App.Config.OcrPresentation = OcrPresentation.Auto;
            await Button(1, "Copy text"); Equal("Some words", await Copied()); await Button(1, "Pin to desktop"); Equal("Some words", ThePin.Content.Text);
            await Fresh(); await PointAt(0); Save(ShelfWindow, "shelf-tools"); True(Has(ShelfWindow, "Show in folder") && !Has(ShelfWindow, "Edit"), "a file that is no picture");
            await Menu(2, "Show large"); Equal(1, Others(), "the viewer"); await Menu(2, "Copy"); True(Same(picture, (await CopiedPicture())!)); await Menu(2, "Edit"); Equal(1, Others()); await Menu(2, "Pin to desktop"); Equal(1, App.Controller.Pins.Count);
            await Menu(2, "Copy the file"); Equal(Library.Shelf.Items[2].Path, (await s_platform.Clipboard.GetFilesAsync()).Single().Path);
            await Menu(1, "Copy text"); Equal("Some words", await Copied()); await Menu(1, "Pin as a note"); Equal("Some words", ThePin.Content.Text);
            await Menu(0, "Copy the file"); Equal(file, (await s_platform.Clipboard.GetFilesAsync()).Single().Path); foreach (var name in new[] { "Open", "Show in folder" }) True(s_menu!.Items.Any(i => i.Text == name && i.Click is not null), name);
            await Menu(1, "Remove"); Equal(2, Library.Shelf.Items.Count); await Button(0, "Remove"); Equal(1, Library.Shelf.Items.Count); True(File.Exists(file), "the file itself stays");
        }));
        await TestAsync("ui shelf: dropped and copied things find their place", () => OnShelf(async shelf =>
        {
            shelf.Toggle(); await Frames(200); Save(ShelfWindow, "shelf-empty");
            var http = DroppedPicture.Http; var asked = new List<string>();
            using var picture = Plain(90, 60, "#c02060"); var png = PngCodec.Encode(picture);
            DroppedPicture.Http = new HttpClient(new UpdateTests.Server(u => { asked.Add(u.AbsoluteUri); return u.AbsolutePath == "/cat.png" ? png : null; }));
            async Task Drop(DataTransfer data, int count) { ShelfWindow.SendDragEnter(data, new Point(150, 90)); ShelfWindow.SendDragOver(data, new Point(150, 90)); ShelfWindow.SendDrop(data, new Point(150, 90)); await WaitFor(() => Library.Shelf.Items.Count == count, $"{count} items"); }
            try
            {
                await Drop(new DataTransfer { Html = """<meta charset='utf-8'><img src="https://example.org/cat.png?a=1&amp;b=2" alt="A cat">""", Text = "https://example.org/cat.png", Uris = [new Uri("https://example.org/cat.png")] }, 1);
                Equal("https://example.org/cat.png?a=1&b=2", asked.Single()); True(Same(picture, ImageDecoder.Load(Library.Shelf.Items[0].Path)));
                using var other = Plain(40, 30, "#20c060"); await Drop(new DataTransfer { Html = $"<img src='data:image/png;base64,{Convert.ToBase64String(PngCodec.Encode(other))}'>" }, 2); True(Same(other, ImageDecoder.Load(Library.Shelf.Items[0].Path))); Equal(1, asked.Count);
                await Drop(new DataTransfer { Html = """<p>Some text <img src="https://example.org/cat.png"> of a page</p>""", Text = "Some text of a page" }, 3); Equal("Some text of a page", Library.Shelf.Items[0].Text); Equal(1, asked.Count, "selected text loads nothing");
                ShelfWindow.SendDrop(new DataTransfer { Html = """<img src="https://example.org/gone.png">""" }, new Point(150, 90)); await Frames(200); True(Message().Contains("The picture could not be loaded"), Message()); Equal(3, Library.Shelf.Items.Count);
                ShelfWindow.SendDrop(new DataTransfer { Html = """<img src="file:///C:/Windows/win.ini">""", Text = " " }, new Point(150, 90)); await Frames(150); Equal(3, Library.Shelf.Items.Count);
            }
            finally { DroppedPicture.Http = http; }
            // A copied path, a copied picture that is there already, and copied text.
            var path = Written("plan.txt", "x"u8.ToArray());
            foreach (var form in new[] { $"\"{path}\"", new Uri(path).AbsoluteUri, path }) { await s_platform.Clipboard.ClearAsync(); await s_platform.Clipboard.SetTextAsync(form); await Push(ShelfWindow, "Add the clipboard"); await Frames(150); Equal((4, path), (Library.Shelf.Items.Count, Library.Shelf.Items[0].Path)); }
            await s_platform.Clipboard.SetImageAsync(picture); await Push(ShelfWindow, "Add the clipboard"); await Frames(300); Equal(4, Library.Shelf.Items.Count, "the same picture is not added twice"); True(Library.Shelf.Items[0] is StoredPicture);
            // A pin that is dragged here stays although its temporary file goes.
            using var pinned = Plain(44, 33, "#805020"); var temporary = await Pins.PinFiles.WriteAsync(new Pins.PinContent(pinned, 1)); var handed = new DataTransfer { Files = [(await Application.Current!.Platform.Files.TryGetFileFromPathAsync(temporary))!] };
            await Drop(handed, 5); File.Delete(temporary); Library.Shelf.Refresh(); True(Library.Shelf.Items[0] is StoredPicture { Kept: true } && Same(pinned, ImageDecoder.Load(Library.Shelf.Items[0].Path))); Library.Shelf.Remove([Library.Shelf.Items[0].Id]);
            // What was moved away is gone when the shelf opens again.
            shelf.Toggle(); File.Delete(path); shelf.Toggle(); await WaitFor(() => Library.Shelf.Items.Count == 3, "the missing file to disappear");
        }));
        await TestAsync("ui shelf: it is as wide as its cards, and arrows page through more of them", () => OnShelf(async shelf =>
        {
            shelf.Toggle(); await Frames(100); Equal(440, (int)ShelfWindow.ClientSize.Width);
            for (int i = 0; i < 5; i++) Library.Shelf.AddText($"Text {i}"); await Frames(150); int five = (int)ShelfWindow.ClientSize.Width; True(five is > 600 and < 720, $"{five}"); True(!Has(ShelfWindow, "Next"));
            for (int i = 5; i < 14; i++) Library.Shelf.AddText($"Text {i}"); await Frames(200); Equal(1140, (int)ShelfWindow.ClientSize.Width); Equal(390, Place(ShelfWindow).X, "in the middle"); Save(ShelfWindow, "shelf-many");
            float before = CardAt(5).X; await Push(ShelfWindow, "Next"); await Frames(700); float after = CardAt(5).X; Close(340, before - after, 2, "one page");
            await Push(ShelfWindow, "Previous"); await Frames(700); Close(before, CardAt(5).X, 2);
            await Turn(ShelfWindow, CardAt(4), -1); await Frames(500); True(CardAt(5).X < before - 50, "the wheel moves the cards too");
        }));
        foreach (float scale in new[] { 1f, 1.5f })
            await TestAsync($"ui shelf: it opens at the top edge and closes by itself at {scale * 100}%", () => OnShelf(async shelf =>
            {
                App.Config.ShelfTrigger = ShelfTrigger.TopEdgeHover; shelf.Dispose();
                long now = 1_000_000; int held = 0, alt = 0, escape = 0; bool carrying = false, full = false; var (drag, clock, screen) = (Shelf.ShelfWindow.IsCarrying, Shelf.ShelfWindow.Clock, Shelf.ShelfWindow.IsFullScreen); Shelf.ShelfWindow.IsFullScreen = _ => full; Shelf.ShelfWindow.IsCarrying = () => carrying; Shelf.ShelfWindow.Clock = () => now;
                Shelf.ShelfWindow.KeyState = vk => vk switch { 1 => held, 0x12 => alt, 0x1B => escape, _ => 0 };
                void At(float x, float y) => Win32.SimulatedCursor = new POINT { X = (int)(x * scale), Y = (int)(y * scale) };
                bool Wait(int ms) { for (int i = 0; i < ms; i += 20) { now += 20; shelf.Look(); } return shelf.IsOpen; }
                try
                {
                    At(960, 0); True(!Wait(2000), "an empty shelf stays closed"); alt = 0x8000; True(Wait(140), "with Alt it opens at once"); alt = 0; At(960, 700); True(!Wait(600));
                    Library.Shelf.AddText("Something");
                    At(960, 0); True(!Wait(500), "half a second is too short"); True(Wait(120)); At(960, 180); True(Wait(3000), "near the shelf"); At(960, 400); True(Wait(400)); True(!Wait(200), "it closes half a second later");
                    At(100, 0); True(!Wait(2000), "a corner of the display is something else");
                    At(960, 0); held = 0x8000; True(!Wait(2000), "a window that is moved to the edge"); carrying = true; True(Wait(140), "a file that is dragged there"); At(960, 600); True(Wait(2000), "while the button is held it waits"); held = 0; carrying = false; True(!Wait(600));
                    At(960, 0); Wait(700); True(shelf.IsOpen); escape = 1; Wait(20); escape = 0; True(!shelf.IsOpen, "Esc"); At(960, 500); Wait(100);
                    At(960, 0); Wait(700); True(shelf.IsOpen); At(200, 10); held = 1; Wait(20); held = 0; True(!shelf.IsOpen, "a click on a tab or title bar"); At(960, 0); True(!Wait(1100), "and it stays away for a moment"); True(Wait(800)); At(960, 500); Wait(600);
                    shelf.Toggle(); True(Wait(3000), "after a shortcut it waits for the pointer"); At(960, 60); Wait(100); At(960, 500); True(!Wait(600));
                    shelf.Toggle(); shelf.ToggleKept(); At(960, 60); Wait(100); At(960, 500); escape = 1; True(Wait(3000), "kept open"); escape = 0; shelf.ToggleKept(); True(!Wait(600));
                    full = true; At(960, 0); True(!Wait(2000), "a program that uses the whole screen"); full = false; At(960, 500); Wait(40);
                    App.Config.ShelfTrigger = ShelfTrigger.ManualOnly; At(960, 0); True(!Wait(2000), "shortcut only");
                }
                finally { (Shelf.ShelfWindow.IsCarrying, Shelf.ShelfWindow.Clock, Shelf.ShelfWindow.IsFullScreen) = (drag, clock, screen); }
                await Frames();
            }, scale));
        await TestAsync("ui shelf: always shown", () => OnShelf(async shelf =>
        {
            App.Config.ShelfTrigger = ShelfTrigger.AlwaysShown; shelf.Apply(); True(shelf.IsOpen, "the setting takes effect at once"); await Frames(700); True(shelf.IsOpen);
            await Push(ShelfWindow, "Close"); True(!shelf.IsOpen); await Frames(300); True(!shelf.IsOpen, "closed by hand it stays closed"); shelf.Arrived(); True(shelf.IsOpen, "until something new comes");
            await Frames(100); True(Has(ShelfWindow, "Keep the shelf open")); App.Config.ShelfTrigger = ShelfTrigger.ManualOnly; shelf.Apply(); True(!shelf.IsOpen);
            shelf.Toggle(); await Frames(100); await Push(ShelfWindow, "Keep the shelf open"); True(shelf.IsKept && Has(ShelfWindow, "Close by itself again")); await Push(ShelfWindow, "Close by itself again"); True(!shelf.IsKept);
            Equal(ShelfTrigger.AlwaysShown, AppConfig.Parse("""{"shelfTrigger":"AlwaysShown"}""").ShelfTrigger);
        }));
        await TestAsync("ui shelf: recordings and other files have a preview", () => OnShelf(async shelf =>
        {
            var spool = new FrameSpool(320, 180); for (int i = 0; i < 20; i++) { var frame = new uint[320 * 180]; frame.AsSpan().Fill(0xFFD02020); spool.Add(frame, i * 50); } spool.Finish(1000);
            var path = Path.Combine(Directory.CreateDirectory(AppConfig.Directory).FullName, $"clip-{Guid.NewGuid():N}.mp4");
            using (var clip = new Clip(spool, [])) await ClipExporter.ExportAsync(clip, new ClipPlan(0, 1000, 1, 20), RecordingFormat.Mp4, false, path, null, default);
            App.Controller.RecordingSaved(path); Equal(path, Library.Shelf.Items.Single().Path); True(!Library.Shelf.Items[0].Kept, "it came by itself");
            Library.Shelf.AddFile(Written("readme.txt", "Hello"u8.ToArray()));
            shelf.Toggle(); await WaitFor(() => Library.Shelf.Items.All(i => Library.Thumbnail(i, () => { }) is not null), "the previews", 20); await Frames(150); Save(ShelfWindow, "shelf-files");
            // Windows Server shows the icon of the program instead.
            using (var explorer = await (await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path)).GetThumbnailAsync(global::Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 256))
                if (explorer?.Type == global::Windows.Storage.FileProperties.ThumbnailType.Image) { var preview = Library.Thumbnail(Library.Shelf.Items[1], () => { })!; var c = preview.Sample(preview.Width / 2, preview.Height / 2); True(c.R > 150 && c.G < 90, $"a frame of the video: {c}"); }
                else Console.WriteLine("     note: Windows shows an icon for videos");
            bool auto = App.Config.AutoAddToShelf; App.Config.AutoAddToShelf = false; App.Controller.RecordingSaved(Written("other.gif", [1])); Equal(2, Library.Shelf.Items.Count, "the setting for screenshots counts too"); App.Config.AutoAddToShelf = auto;
        }));
        await TestAsync("ui shelf: animations stay animations, and Windows helps with rare formats", () => OnShelf(async shelf =>
        {
            var gif = Written("wave.gif", GifCodec_Encode()); Library.Shelf.AddFile(gif);
            // The codec of JPEG XR is part of Windows, that of HEIC may be missing. Both take the same way.
            using var picture = Plain(80, 50, "#3060c0"); var rare = Written("holiday.heic", await WithWindows(picture)); Library.Shelf.AddFile(rare); True(Library.IsPicture(Library.Shelf.Items[0]));
            foreach (var name in new[] { "a.HEIF", "b.avif", "c.JFIF", "d.png" }) True(Library.IsPicturePath(name), name); True(!Library.IsPicturePath("e.txt"));
            shelf.Toggle(); await Frames(600);
            await Click(ShelfWindow, CardAt(0)); var copied = (await CopiedPicture())!; Equal((80, 50), (copied.Width, copied.Height)); var c = copied.Sample(40, 25); True(Math.Abs(c.R - 0x30) < 8 && Math.Abs(c.B - 0xc0) < 8, c.ToString());
            await Click(ShelfWindow, CardAt(1)); await Frames(200); Equal(gif, (await s_platform.Clipboard.GetFilesAsync()).Single().Path, "a GIF is copied as the file");
            await PointAt(1); await Push(ShelfWindow, "Pin to desktop"); await Frames(200); Equal(gif, ThePin.Content.File, "also from the pin");
        }));

        static List<Rgb> Colors(Bitmap b) { var seen = new List<Rgb>(); for (int x = 0; x < b.Width; x++) { var c = b.Sample(x, b.Height / 2); if (c.R + c.G + c.B == 255 && Math.Max(c.R, Math.Max(c.G, c.B)) == 255 && !seen.Contains(c)) seen.Add(c); } return seen; }

        static byte[] GifCodec_Encode()
        {
            using var file = new MemoryStream();
            using var gif = new GifEncoder(file, 32, 32);
            for (int i = 0; i < 2; i++) { var frame = new uint[32 * 32]; frame.AsSpan().Fill(i == 0 ? 0xFFFF0000 : 0xFF0000FF); gif.Add(frame, 10); }
            gif.Finish();
            return file.ToArray();
        }

        static async Task<byte[]> WithWindows(Bitmap picture)
        {
            using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            var encoder = await global::Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(global::Windows.Graphics.Imaging.BitmapEncoder.JpegXREncoderId, stream);
            encoder.SetPixelData(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Ignore, (uint)picture.Width, (uint)picture.Height, 96, 96, ImageActions.OpaqueBgra(picture));
            await encoder.FlushAsync();
            using var reader = new global::Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
            var bytes = new byte[stream.Size];
            await reader.LoadAsync((uint)bytes.Length);
            reader.ReadBytes(bytes);
            return bytes;
        }
    }
}
