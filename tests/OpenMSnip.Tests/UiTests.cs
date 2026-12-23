using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Drives the real windows on AwAUI's headless platform: no desktop, tray or clipboard of the user is touched.</summary>
public static partial class UiTests
{
    static HeadlessPlatform s_platform = null!;

    public static Task RunAsync()
    {
        if (T.Filter is { } filter && !filter.StartsWith("ui")) return Task.CompletedTask;
        var home = Directory.CreateTempSubdirectory("openmsnip-test").FullName;
        AppConfig.Directory = Path.Combine(home, "config");
        Log.Directory = Path.Combine(home, "logs");
        FrameSpool.Folder = Path.Combine(home, "recordings");
        // Pictures for other programs are named after the second: runs side by side would write and delete the same files.
        Environment.SetEnvironmentVariable("TMP", Directory.CreateDirectory(Path.Combine(home, "temp")).FullName);
        s_platform = new HeadlessPlatform();
        // The programs, the mouse and the clipboard of the user are out of reach for every test.
        OtherPrograms.Current = new FakePrograms { HasClipboard = false };
        Ui.Initialize(s_platform);
        // The size of windows must not depend on the computer that runs the tests.
        Displays.Simulated = [new Display(1, "test", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1, true)];
        AwAppBuilder.Create().UsePlatform(s_platform).UseShutdownMode(ShutdownMode.OnExplicitShutdown).Run<TestApp>([]);
        Directory.Delete(home, true);
        return Task.CompletedTask;
    }

    public sealed class TestApp : Application
    {
        public override void OnFrameworkInitializationCompleted()
        {
            Ui.Attach();
            RunScenarios();
        }

        async void RunScenarios()
        {
            try
            {
                App.Config.SaveDirectory = Path.Combine(AppConfig.Directory, "shots");
                (App.Config.HotKeysEnabled, App.Config.LookForUpdates) = (false, false);
                L.SetLanguage(AppLanguage.English);
                App.Controller = new AppController(() => { });
                await Scenarios();
            }
            catch (Exception e) { Failed++; Console.WriteLine("FAIL ui: " + e); }
            finally { Lifetime!.Shutdown(); }
        }
    }

    // ---- helpers ----

    static async Task Frames(int ms = 60) => await Task.Delay(ms);
    static HeadlessWindow Newest => s_platform.Windows[^1];
    static TimeSpan s_time = TimeSpan.FromSeconds(1);

    static void Pointer(HeadlessWindow w, RawPointerEventType type, Point p, PointerButtons changed = PointerButtons.None, PointerButtons held = PointerButtons.None, KeyModifiers m = KeyModifiers.None)
    {
        s_time += TimeSpan.FromMilliseconds(30);
        w.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, p, changed, held, m, s_time));
    }

    public static async Task Drag(HeadlessWindow w, Point a, Point b, KeyModifiers m = KeyModifiers.None)
    {
        s_time += TimeSpan.FromSeconds(1);
        Pointer(w, RawPointerEventType.Move, a, m: m);
        Pointer(w, RawPointerEventType.Down, a, PointerButtons.Left, PointerButtons.Left, m);
        for (int i = 1; i <= 8; i++) Pointer(w, RawPointerEventType.Move, new Point(a.X + (b.X - a.X) * i / 8, a.Y + (b.Y - a.Y) * i / 8), PointerButtons.None, PointerButtons.Left, m);
        Pointer(w, RawPointerEventType.Up, b, PointerButtons.Left, PointerButtons.None, m);
        await Frames();
    }

    public static async Task Click(HeadlessWindow w, Point p, PointerButtons button = PointerButtons.Left)
    {
        s_time += TimeSpan.FromSeconds(1);
        Pointer(w, RawPointerEventType.Move, p);
        Pointer(w, RawPointerEventType.Down, p, button, button);
        Pointer(w, RawPointerEventType.Up, p, button);
        await Frames();
    }

    public static async Task Press(HeadlessWindow w, PhysicalKey key, KeyModifiers m = KeyModifiers.None) { w.TypeKey(key, m); await Frames(); }

    public static void Save(HeadlessWindow w, string name)
    {
        if (Output is null || w.Framebuffer is null) return;
        Directory.CreateDirectory(Output);
        PngCodec.Save(w.Framebuffer, Path.Combine(Output, name + ".png"));
    }

    /// <summary>A fake desktop with two windows.</summary>
    static Bitmap Desktop(int w, int h, float scale = 1) => Pixels.Render(new PixelSize(w, h), scale, dc =>
    {
        dc.FillRect(new Rect(0, 0, w, h), new LinearGradientBrush(new Point(0, 0), new Point(w, h), [new GradientStop(0, Color.Parse("#c7d8f5")), new GradientStop(1, Color.Parse("#7aa0dd"))]));
        dc.FillRoundRect(new RoundRect(new Rect(100, 80, 700, 480), 8), Color.White);
        dc.FillRect(new Rect(100, 80, 700, 36), Color.Parse("#e6e9ef"));
        TextRendering.Layout("Quarterly report", 14, Color.Parse("#1b1f27"), bold: true).Paint(dc, new Point(116, 88));
        for (int i = 0; i < 12; i++) TextRendering.Layout($"Line {i + 1}: the quick brown fox jumps over the lazy dog, 你好 {i * 137}", 15, Color.Parse("#2b303b")).Paint(dc, new Point(124, 134 + i * 32));
        dc.FillRoundRect(new RoundRect(new Rect(850, 160, 330, 260), 8), Color.Parse("#20242c"));
        TextRendering.Layout("dark window", 18, Color.White).Paint(dc, new Point(880, 190));
    });

    static readonly WindowInfo[] s_windows =
    [
        new(1, new PixelRect(850, 160, 330, 260), "dark", []), new(2, new PixelRect(100, 80, 700, 480), "report", [new PixelRect(100, 80, 700, 36)]),
    ];

    static async Task<(HeadlessWindow Window, Func<CaptureResult?> Result)> OpenCapture(CaptureAction? immediate = null, float scale = 1)
    {
        CaptureResult? result = null;
        s_platform.DefaultScale = scale;
        var display = new Display(1, "test", new PixelRect(0, 0, (int)(1280 * scale), (int)(720 * scale)), new PixelRect(0, 0, (int)(1280 * scale), (int)(680 * scale)), scale, true);
        CaptureSession.Start(immediate, r => result = r, [(display, Desktop((int)(1280 * scale), (int)(720 * scale), scale))], s_windows);
        await Frames(150);
        // The real pointer may be anywhere, but the capture greets the display with the pointer.
        // A message of the test before may still appear above it.
        var window = Window("OpenMSnip Capture");
        Pointer(window, RawPointerEventType.Move, new Point(640, 600));
        await Frames(20);
        return (window, () => result);
    }

    static async Task Scenarios()
    {
        await TestAsync("ui: a drag selects and Enter copies the region", async () =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, new Point(200, 150), new Point(500, 350));
            Save(w, "capture-selected");
            await Press(w, PhysicalKey.Enter);
            Equal(CaptureAction.Copy, result()!.Action); Equal(new PixelRect(200, 150, 300, 200), result()!.Region);
            True(!CaptureSession.IsActive);
        });
        await TestAsync("ui: a click takes the window under the cursor", async () =>
        {
            var (w, result) = await OpenCapture();
            Pointer(w, RawPointerEventType.Move, new Point(900, 300));
            await Frames();
            Save(w, "capture-hover");
            await Click(w, new Point(900, 300));
            await Press(w, PhysicalKey.Enter);
            Equal(new PixelRect(850, 160, 330, 260), result()!.Region);
        });
        await TestAsync("ui: tools draw marks that are exported", async () =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, new Point(100, 80), new Point(800, 560));
            await Press(w, PhysicalKey.KeyR);
            await Drag(w, new Point(130, 130), new Point(420, 200));
            await Press(w, PhysicalKey.KeyA);
            await Drag(w, new Point(600, 420), new Point(450, 200));
            await Press(w, PhysicalKey.KeyD, KeyModifiers.Shift);
            await Drag(w, new Point(130, 270), new Point(500, 272));
            await Press(w, PhysicalKey.KeyN);
            await Click(w, new Point(620, 300));
            await Drag(w, new Point(700, 300), new Point(740, 380));
            await Press(w, PhysicalKey.KeyM);
            await Drag(w, new Point(130, 330), new Point(420, 360));
            await Press(w, PhysicalKey.KeyM, KeyModifiers.Shift);
            await Drag(w, new Point(130, 390), new Point(420, 430));
            await Press(w, PhysicalKey.KeyW);
            await Click(w, new Point(150, 480));
            w.TypeText("Check this");
            await Frames();
            Save(w, "capture-typing");
            await Press(w, PhysicalKey.Enter);
            await Press(w, PhysicalKey.KeyW);
            Save(w, "capture-marks");
            await Press(w, PhysicalKey.Enter);
            var r = result()!;
            Equal(8, r.Items.Count);
            Equal("Check this", r.Items[^1].Text);
            var image = r.Render();
            Equal(700, image.Width);
            if (Output is not null) PngCodec.Save(image, Path.Combine(Output, "export-marks.png"));
        });
        await TestAsync("ui: Esc steps back before it quits", async () =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, new Point(200, 150), new Point(500, 350));
            await Press(w, PhysicalKey.KeyR);
            await Press(w, PhysicalKey.Escape); True(CaptureSession.IsActive);
            await Press(w, PhysicalKey.Escape); True(CaptureSession.IsActive);
            await Press(w, PhysicalKey.Escape); True(!CaptureSession.IsActive);
            Equal(null, result());
        });
        await TestAsync("ui: a 150% display exports physical pixels", async () =>
        {
            var (w, result) = await OpenCapture(scale: 1.5f);
            await Drag(w, new Point(200, 150), new Point(500, 350));
            await Press(w, PhysicalKey.KeyG);
            Save(w, "capture-150");
            await Press(w, PhysicalKey.Enter);
            Equal(new PixelRect(300, 225, 450, 300), result()!.Region); Equal(450, result()!.Render().Width);
            s_platform.DefaultScale = 1;
        });
        await TestAsync("ui: quick actions finish on mouse up", async () =>
        {
            var (w, result) = await OpenCapture(CaptureAction.Ocr);
            await Drag(w, new Point(200, 150), new Point(500, 350));
            Equal(CaptureAction.Ocr, result()!.Action);
        });
        await TestAsync("ui: backdrop panel", async () =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, new Point(300, 200), new Point(700, 420));
            await Press(w, PhysicalKey.KeyJ);
            Save(w, "capture-watermark");
            await Press(w, PhysicalKey.Enter);
            Equal(WatermarkStyle.Corner, result()!.Options.Watermark.Style);
        });
        await TestAsync("ui: icons parse", async () =>
        {
            foreach (var name in Icons.Names) _ = Icons.Get(name);
            await Task.CompletedTask;
        });
        await FeatureScenarios();
        await SaveScenarios();
        await KeyScenarios();
        await MoreKeyScenarios();
        await BarScenarios();
        await CaptureScenarios();
        await RecordingScenarios();
        await LongShotScenarios();
        await TextsScenarios();
        await TranslationScenarios();
        await SelectionScenarios();
        await PinsScenarios();
        await PicturesScenarios();
        await ShellScenarios();
    }

    private static partial Task FeatureScenarios();
}
