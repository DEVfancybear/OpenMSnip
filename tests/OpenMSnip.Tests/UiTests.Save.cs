using System.Runtime.InteropServices.WindowsRuntime;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using OpenMSnip.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Saving pictures and clips. The files are read back with Windows, not with the code that wrote them.</summary>
public static partial class UiTests
{
    public sealed record SavedPicture(Guid Codec, int Width, int Height, int Frames, byte[] Bgra);

    public static async Task<SavedPicture> ReadBack(string path)
    {
        // The name appears before the content is complete.
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); ; await Task.Delay(50))
        {
            try { using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) break; }
            catch (IOException) when (clock.Elapsed.TotalSeconds < 5) { }
        }
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream)) { writer.WriteBytes(File.ReadAllBytes(path)); await writer.StoreAsync(); writer.DetachStream(); }
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return new(decoder.DecoderInformation.CodecId, (int)decoder.PixelWidth, (int)decoder.PixelHeight, (int)decoder.FrameCount, data.DetachPixelData());
    }

    public static Guid Codec(ExportFormat format) => format switch
    {
        ExportFormat.Jpeg => BitmapDecoder.JpegDecoderId, ExportFormat.Bmp => BitmapDecoder.BmpDecoderId, ExportFormat.Tiff => BitmapDecoder.TiffDecoderId, _ => BitmapDecoder.PngDecoderId,
    };

    /// <summary>Compares a saved file with the picture. JPEG may differ a little everywhere, the others nowhere.</summary>
    public static async Task CheckSaved(string path, Bitmap picture, ExportFormat format)
    {
        var saved = await ReadBack(path);
        Equal(Codec(format), saved.Codec, "the content of " + Path.GetFileName(path)); Equal((picture.Width, picture.Height), (saved.Width, saved.Height));
        var expected = ImageActions.OpaqueBgra(picture);
        long sum = 0; int worst = 0;
        for (int i = 0; i < expected.Length; i++) { int d = Math.Abs(expected[i] - saved.Bgra[i]); sum += d; worst = Math.Max(worst, d); }
        if (format == ExportFormat.Jpeg) True(sum / (double)expected.Length < 2.5, $"{sum / (double)expected.Length:0.00} on average"); else Equal(0, worst, $"largest difference in {format}");
    }

    static string[] SavedNames(string pattern = "*") => Directory.Exists(ImageActions.SaveFolder) ? [.. Directory.GetFiles(ImageActions.SaveFolder, pattern).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)] : [];

    /// <summary>Each test saves into an empty folder of its own.</summary>
    static async Task WithSaveFolder(Func<string, Task> body)
    {
        var config = App.Config;
        var saved = (config.SaveDirectory, config.FilenameTemplate, config.ExportFormat, config.RecordingFormat, config.QuickAccess);
        var folder = Path.Combine(AppConfig.Directory, "save-" + Guid.NewGuid().ToString("N")[..8]);
        config.SaveDirectory = folder;
        config.QuickAccess = QuickAccessMode.Off;
        try { await body(folder); }
        catch { Console.WriteLine(File.Exists(Log.FilePath) ? string.Join("\n", File.ReadLines(Log.FilePath).TakeLast(12)) : "no log"); Console.WriteLine("saved: " + string.Join(", ", SavedNames())); throw; }
        finally { CloseAll(); App.Controller.Pins.CloseAll(); (config.SaveDirectory, config.FilenameTemplate, config.ExportFormat, config.RecordingFormat, config.QuickAccess) = saved; }
    }

    /// <summary>The window that this opens. Messages and preview cards can appear at any time, so the newest one may be another.</summary>
    static async Task<HeadlessWindow> Opened(Action open, int wait = 0)
    {
        var before = s_platform.Windows.ToList();
        open();
        if (wait > 0) await Frames(wait);
        var window = s_platform.Windows.Except(before).First();
        await Frames(400);
        return window;
    }

    /// <summary>The formats that every Windows can write.</summary>
    internal static readonly ExportFormat[] s_always = [ExportFormat.Png, ExportFormat.Jpeg, ExportFormat.Bmp, ExportFormat.Tiff];

    static async Task SaveScenarios()
    {
        await TestAsync("ui save: a file of every format holds the picture", () => WithSaveFolder(async folder =>
        {
            using var picture = Desktop(643, 401);
            foreach (var format in s_always)
            {
                App.Config.ExportFormat = format;
                var path = await ImageActions.QuickSaveAsync(picture) ?? throw new AssertException($"{format} was not saved");
                Equal("." + format.Extension(), Path.GetExtension(path));
                await CheckSaved(path, picture, format);
            }
            Equal(4, SavedNames().Length);
        }));
        await TestAsync("ui save: transparency stays in PNG and TIFF and becomes white elsewhere", () => WithSaveFolder(async folder =>
        {
            using var picture = Pixels.Render(new PixelSize(40, 30), 1, dc => dc.FillRect(new Rect(0, 0, 20, 30), Color.Parse("#ff000080")));
            foreach (var format in new[] { ExportFormat.Png, ExportFormat.Tiff })
            {
                var path = await ImageActions.WriteAsync(picture, Path.Combine(folder, "a." + format.Extension())); var file = await ReadBack(path);
                Equal(0, (int)file.Bgra[^1], format.ToString()); True(file.Bgra[3] is 128 && file.Bgra[2] > 250 && file.Bgra[0] < 5, $"{format} is half red: {file.Bgra[2]} {file.Bgra[1]} {file.Bgra[0]} {file.Bgra[3]}");
                using var again = await ImageActions.LoadAsync(path) ?? throw new AssertException($"{format} cannot be opened again"); Equal((40, 30), (again.Width, again.Height)); True(again.HasTransparency());
            }
            foreach (var format in new[] { ExportFormat.Jpeg, ExportFormat.Bmp })
            {
                var file = await ReadBack(await ImageActions.WriteAsync(picture, Path.Combine(folder, "a." + format.Extension())));
                True(file.Bgra[^4] > 250 && file.Bgra[^3] > 250 && file.Bgra[^2] > 250, $"{format} is white where nothing was"); True(file.Bgra[2] > 245 && Math.Abs(file.Bgra[0] - 127) < 8, $"{format} is light red");
            }
        }));
        await TestAsync("ui save: thin colored lines keep their color in a JPEG", () => WithSaveFolder(async folder =>
        {
            using var picture = Pixels.Render(new PixelSize(64, 64), 1, dc => { for (int x = 0; x < 64; x += 4) dc.FillRect(new Rect(x, 0, 1, 64), Color.Parse("#ff6050")); }, Color.Parse("#101418"));
            var file = await ReadBack(await ImageActions.WriteAsync(picture, Path.Combine(folder, "a.jpg"))); var expected = ImageActions.OpaqueBgra(picture);
            int worst = 0;
            for (int i = 0; i < expected.Length; i++) worst = Math.Max(worst, Math.Abs(expected[i] - file.Bgra[i]));
            True(worst < 40, $"largest difference {worst}");
        }));
        await TestAsync("ui save: at 100 % a capture has the size that it has on a normal display", () => WithSaveFolder(async folder =>
        {
            var display = new Display(1, "test", new PixelRect(0, 0, 960, 540), new PixelRect(0, 0, 960, 500), 1.5f, true);
            bool before = App.Config.ExportAt1x; var format = App.Config.ExportFormat; App.Config.ExportFormat = ExportFormat.Png;
            try
            {
                foreach (var (small, options) in new[] { (true, new ExportOptions()), (true, new ExportOptions { CornerRadius = 12 }), (false, new ExportOptions()) })
                {
                    App.Config.ExportAt1x = small;
                    var taken = new CaptureResult(CaptureAction.QuickSave, display, Desktop(960, 540), new Rect(20, 20, 200, 121), [], options);
                    int count = SavedNames().Length; App.Controller.OnCaptured(taken); await WaitFor(() => SavedNames().Length > count, "the file");
                    using var expected = small ? taken.RenderUnscaled() : taken.Render();
                    Equal(small ? new PixelSize(200, 121) : new PixelSize(300, 182), expected.Size, "size"); Equal(options.CornerRadius > 0, expected.HasTransparency(), "round corners");
                    // With the opacity, which CheckSaved leaves out.
                    var file = await ReadBack(Directory.GetFiles(folder).OrderBy(File.GetLastWriteTimeUtc).Last());
                    Equal((expected.Width, expected.Height), (file.Width, file.Height)); True(expected.StraightBgra().AsSpan().SequenceEqual(file.Bgra), $"the file holds the picture, small {small}, corners {options.CornerRadius}");
                }
            }
            finally { (App.Config.ExportAt1x, App.Config.ExportFormat) = (before, format); }
        }));
        await TestAsync("ui save: the extension decides about the format", () => WithSaveFolder(async folder =>
        {
            using var picture = Article();
            foreach (var (name, format) in new[] { ("a.JPEG", ExportFormat.Jpeg), ("b.jpg", ExportFormat.Jpeg), ("c.TIF", ExportFormat.Tiff), ("d.bmp", ExportFormat.Bmp), ("e.png", ExportFormat.Png), ("ảnh chụp số 1.png", ExportFormat.Png) })
                await CheckSaved(await ImageActions.WriteAsync(picture, Path.Combine(folder, "new", "deeper", name)), picture, format);
        }));
        await TestAsync("ui save: names count up and nothing is overwritten", () => WithSaveFolder(async folder =>
        {
            App.Config.FilenameTemplate = "Ảnh {w}x{h}";
            using Bitmap first = Article(), second = Desktop(620, 300);
            await ImageActions.QuickSaveAsync(first); await ImageActions.QuickSaveAsync(second); await ImageActions.QuickSaveAsync(first);
            Equal("Ảnh 620x300-2.png|Ảnh 620x300-3.png|Ảnh 620x300.png", string.Join("|", SavedNames()));
            await CheckSaved(Path.Combine(folder, "Ảnh 620x300.png"), first, ExportFormat.Png); await CheckSaved(Path.Combine(folder, "Ảnh 620x300-2.png"), second, ExportFormat.Png);
        }));
        await TestAsync("ui save: when it is not possible, the person hears about it", () => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            var blocked = Path.Combine(folder, "a file"); File.WriteAllText(blocked, "mine");
            App.Config.SaveDirectory = blocked;
            using var picture = Article();
            True(await ImageActions.QuickSaveAsync(picture) is null);
            Equal("mine", File.ReadAllText(blocked));
            await Frames(200);
            Save(Newest, "save-failed");
        }));
        await TestAsync("ui save: a picture that is too long for JPEG is saved as PNG", () => WithSaveFolder(async folder =>
        {
            App.Config.ExportFormat = ExportFormat.Jpeg;
            using var picture = Pixels.Render(new PixelSize(24, 66000), 1, dc => dc.FillRect(new Rect(0, 0, 12, 66000), Color.Parse("#3b82f6")), Color.White);
            var path = await ImageActions.QuickSaveAsync(picture) ?? throw new AssertException("nothing was saved");
            Equal(".png", Path.GetExtension(path)); await CheckSaved(path, picture, ExportFormat.Png);
        }));
        await TestAsync("ui save: from the capture, a pin and the preview card", () => WithSaveFolder(async folder =>
        {
            App.Config.FilenameTemplate = "{w}x{h}";
            App.Config.QuickAccess = QuickAccessMode.SaveAndCapture;
            // The keys of the overlay, and what the program does with them.
            foreach (var (keys, action) in new[] { (KeyModifiers.None, CaptureAction.QuickSave), (KeyModifiers.Shift, CaptureAction.SaveAs) })
            {
                var (w, result) = await OpenCapture();
                await Drag(w, new Point(200, 150), new Point(500, 350));
                await Press(w, PhysicalKey.KeyS, keys);
                Equal(action, result()!.Action);
                if (action != CaptureAction.QuickSave) continue;
                App.Controller.OnCaptured(result()!);
                await WaitFor(() => SavedNames().Length == 1, "the saved capture");
                using var expected = result()!.Render();
                Equal("300x200.png", SavedNames()[0]); await CheckSaved(Path.Combine(folder, "300x200.png"), expected, ExportFormat.Png);
            }
            using var picture = Article();
            var pin = await Opened(() => App.Controller.Pins.Pin(Article(), 1));
            // A pin does not take the keyboard until it is clicked.
            await Click(pin, new Point(60, 60));
            await Press(pin, PhysicalKey.KeyS, KeyModifiers.Control);
            await WaitFor(() => SavedNames().Contains("620x300.png"), "the saved pin");
            await CheckSaved(Path.Combine(folder, "620x300.png"), picture, ExportFormat.Png);
        }));
        await TestAsync("ui save: a clip is saved as GIF and as MP4", () => WithSaveFolder(async folder =>
        {
            App.Config.FilenameTemplate = "clip";
            foreach (var format in new[] { RecordingFormat.Gif, RecordingFormat.Mp4 })
            {
                App.Config.RecordingFormat = format;
                var spool = new FrameSpool(160, 120);
                for (int i = 0; i < 20; i++) { var p = new uint[160 * 120]; Array.Fill(p, 0xFF2060C0); for (int y = 40; y < 80; y++) p.AsSpan(y * 160 + i * 5, 30).Fill(0xFFE02020); spool.Add(p, i * 50); }
                spool.Finish(1000);
                var w = await Opened(() => ClipEditor.Show(new Clip(spool, [])));
                await Press(w, PhysicalKey.KeyS, KeyModifiers.Control);
                var path = Path.Combine(folder, format == RecordingFormat.Gif ? "clip.gif" : "clip.mp4");
                await WaitFor(() => File.Exists(path) && !SavedNames().Any(n => n is not ("clip.gif" or "clip.mp4")) && Unlocked(path), "the saved clip", 20);
                CloseAll();
                if (format == RecordingFormat.Gif)
                {
                    var gif = await ReadBack(path);
                    Equal(BitmapDecoder.GifDecoderId, gif.Codec); Equal((160, 120), (gif.Width, gif.Height)); True(gif.Frames >= 10, $"{gif.Frames} pictures");
                    True(gif.Bgra[0] > 150 && gif.Bgra[2] < 80, "the background is blue");
                }
                else
                {
                    var video = await global::Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromFileAsync(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path));
                    True(video.Video is { Width: 160, Height: 120 }, $"{video.Video?.Width} × {video.Video?.Height}");
                }
            }
        }));
    }

    public static bool Unlocked(string path) { try { using var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None); return f.Length > 0; } catch (IOException) { return false; } }
}
