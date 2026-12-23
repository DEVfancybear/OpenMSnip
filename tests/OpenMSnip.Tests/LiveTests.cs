using System.Diagnostics;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>
/// "--live": the real platform on the real desktop. Opens a window of its own and works on that window only; other
/// parts of the screen are never kept. Settings go to a temporary folder and the clipboard is put back at the end.
/// Some tests move the mouse for a few seconds; they wait until nobody uses it.
/// </summary>
public static partial class LiveTests
{
    static string s_home = "";

    public static void Run()
    {
        s_home = Directory.CreateTempSubdirectory("openmsnip-live").FullName;
        AppConfig.Directory = Path.Combine(s_home, "config");
        Log.Directory = Path.Combine(s_home, "logs");
        var platform = DesktopPlatform.Create();
        Ui.Initialize(platform);
        AwAppBuilder.Create().UsePlatform(platform).UseGpuRenderer().UseShutdownMode(ShutdownMode.OnExplicitShutdown).Run<LiveApp>([]);
        (platform as IDisposable)?.Dispose();
        if (Failed > 0 && File.Exists(Log.FilePath)) Console.WriteLine("--- log\n" + File.ReadAllText(Log.FilePath));
        try { Directory.Delete(s_home, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public sealed class LiveApp : Application
    {
        public override void OnFrameworkInitializationCompleted() { Ui.Attach(); Run(); }

        async void Run()
        {
            ClipboardBackup? clipboard = null;
            var cursor = Win32.CursorPosition;
            try
            {
                clipboard = ClipboardBackup.Take();
                App.Config.SaveDirectory = Path.Combine(s_home, "shots");
                FrameSpool.Folder = Path.Combine(s_home, "recordings");
                App.Config.HotKeysEnabled = false;
                App.Config.ShelfTrigger = ShelfTrigger.ManualOnly;
                App.Config.SelectionBarEnabled = false;
                App.Config.QuickAccess = QuickAccessMode.Off;
                L.SetLanguage(AppLanguage.English);
                App.Controller = new AppController(() => { });
                App.Controller.Start();
                Target.Open();
                await Task.Delay(600);
                await ScreenTests();
                await SaveTests(); await DialogTests();
                await KeyTests();
                await DisplayTests();
                await OtherTests();
                await SelectionTests();
            }
            catch (Exception e) { Failed++; Console.WriteLine("FAIL live: " + e); }
            finally
            {
                App.Controller.Quit();
                clipboard?.Restore();
                if (s_movedMouse) Win32.SetCursorPos(cursor.X, cursor.Y);
                Lifetime!.Shutdown();
            }
        }
    }

    // ---- the window that is captured ----

    sealed class Target : Component
    {
        public const int Width = 900, Height = 640, LineHeight = 32, Lines = 90;
        static readonly Ref<Element> s_surface = new();
        static Window s_window = null!;
        public static float Offset;
        public static bool Covered, Wide;
        public static PixelRect Bounds => s_window.PhysicalBounds();
        public static nint Hwnd => s_window.Hwnd();

        public static void Open()
        {
            var d = Displays.All().First(d => d.Primary);
            s_window = new Window(new WindowOptions
            {
                Title = "OpenMSnip live target", Decorations = WindowDecorations.None, Topmost = true, ShowInTaskbar = false, Resizable = false, CornerPreference = WindowCornerPreference.None,
                Size = new Size(Width, Height), Position = new Point(200, 120),
            }) { Content = new Target() };
            s_window.Show();
        }

        /// <summary>A region inside the window, given in logical points of the window.</summary>
        public static PixelRect Region(int x, int y, int w, int h)
        {
            float s = Displays.At(Bounds.X, Bounds.Y).Scale;
            return new PixelRect(Bounds.X + (int)(x * s), Bounds.Y + (int)(y * s), (int)(w * s), (int)(h * s));
        }

        public static async Task Set(float offset = 0, bool covered = false, bool wide = false) { (Offset, Covered, Wide) = (offset, covered, wide); Paint(); await Task.Delay(120); }
        public static void Paint() => (s_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();

        public static string Line(int i) => i % 3 == 0 ? $"The quick brown fox number {i * 37 + 11}" : i % 3 == 1 ? $"jumps over the lazy dog on day {i * 53 + 7}" : $"while the river runs past house {i * 71 + 3}";

        protected override Node Build() => new DrawingSurface(c =>
        {
            var dc = c.DrawingContext;
            dc.FillRect(new Rect(0, 0, Width, Height), Covered ? Color.Parse("#ff00ff") : Color.White);
            if (Covered) return;
            for (int i = 0; i < Lines; i++)
            {
                float y = 16 + i * LineHeight - Offset;
                if (y < -LineHeight || y > Height) continue;
                dc.FillRect(new Rect(24, y + 4, 14, 18), new Color((byte)(i * 47 % 200), (byte)(i * 91 % 200), (byte)(i * 23 % 200), 255));
                TextRendering.Layout(Line(i), 18, Color.Parse("#1b1f27")).Paint(dc, new Point(52, y));
                // Something different in the other half, for the tests with two displays.
                if (Wide) TextRendering.Layout(Line(i + 40), 15, Color.Parse("#8a2be2")).Paint(dc, new Point(440, y));
            }
        })
        {
            Ref = s_surface, Style = $"display:block;width:{Width}px;height:{Height}px",
            OnWheel = e => { Offset = Math.Clamp(Offset + Math.Sign(e.DeltaY) * 90, 0, Lines * LineHeight - Height); Paint(); },
        };
    }

    // ---- helpers ----

    sealed class BusyStage : DesktopStage { public override bool UserActive => true; }
    sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    static async Task<TValue> Until<TValue>(string what, Func<TValue?> probe, int milliseconds = 5000)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var value = probe();
            if (value is not null && value is not false && value is not (nint)0) return value;
            if (clock.ElapsedMilliseconds > milliseconds) throw new AssertException("waited in vain for " + what);
            await Task.Delay(20);
        }
    }

    static nint OwnWindow(string title)
    {
        nint found = 0;
        while ((found = FindWindowExW(0, found, null, title)) != 0)
            if (Win32.GetWindowThreadProcessId(found, out uint pid) != 0 && pid == Environment.ProcessId && Win32.IsWindowVisible(found) != 0) return found;
        return 0;
    }

    /// <summary>The capture window of the display with the test window. A computer may have several displays.</summary>
    static nint Overlay() => OwnWindows("OpenMSnip Capture").FirstOrDefault(w => BoundsOf(w) is var b && Target.Bounds is var t && t.X >= b.X && t.Y >= b.Y && t.X < b.X + b.Width && t.Y < b.Y + b.Height);

    static nint At(int x, int y) => (nint)((y << 16) | (x & 0xFFFF));

    static async Task PostDrag(nint window, PixelRect from)
    {
        Win32.GetWindowRect(window, out var w);
        int x0 = from.X - w.Left, y0 = from.Y - w.Top, x1 = x0 + from.Width, y1 = y0 + from.Height;
        PostMessageW(window, 0x200, 0, At(x0, y0)); PostMessageW(window, 0x201, 1, At(x0, y0));
        for (int i = 1; i <= 6; i++) { PostMessageW(window, 0x200, 1, At(x0 + (x1 - x0) * i / 6, y0 + (y1 - y0) * i / 6)); await Task.Delay(12); }
        PostMessageW(window, 0x202, 0, At(x1, y1));
        await Task.Delay(120);
    }

    static async Task PostKey(nint window, ushort vk)
    {
        nint scan = (nint)(MapVirtualKeyW(vk, 0) << 16);
        PostMessageW(window, 0x100, vk, 1 | scan); PostMessageW(window, 0x101, vk, 1 | scan | unchecked((nint)0xC0000000));
        await Task.Delay(60);
    }

    /// <summary>Starts a command that opens the overlay and drags the region in it.</summary>
    static async Task<nint> Select(GlobalAction action, PixelRect region)
    {
        App.Controller.Run(action);
        nint overlay = await Until("the overlay", () => Overlay());
        await Task.Delay(250);
        await PostDrag(overlay, region);
        return overlay;
    }

    static async Task<Bitmap> ClipboardImage(uint after)
    {
        await Until("a new clipboard content", () => Win32.GetClipboardSequenceNumber() != after);
        await Task.Delay(60);
        return await Application.Current!.Platform.Clipboard.GetImageAsync() ?? throw new AssertException("the clipboard has no picture");
    }

    /// <summary>Share of pixels that differ by more than a rounding step.</summary>
    static double Difference(Bitmap a, Bitmap b, int fromY = 0, int bFromY = 0, int rows = int.MaxValue, Func<int, int, bool>? ignore = null)
    {
        Equal(a.Width, b.Width);
        rows = Math.Min(rows, Math.Min(a.Height - fromY, b.Height - bFromY));
        int different = 0, compared = 0;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < a.Width; x++)
            {
                if (ignore?.Invoke(x, y) == true) continue;
                var (p, q) = (a.Sample(x, fromY + y), b.Sample(x, bFromY + y));
                compared++;
                if (Math.Abs(p.R - q.R) > 2 || Math.Abs(p.G - q.G) > 2 || Math.Abs(p.B - q.B) > 2) different++;
            }
        return different / (double)Math.Max(1, compared);
    }

    static void Keep(Bitmap image, string name)
    {
        if (Output is null) return;
        Directory.CreateDirectory(Output);
        PngCodec.Save(image, Path.Combine(Output, "live-" + name + ".png"));
    }

    /// <summary>Real mouse movements would disturb a test, so each one begins in a quiet moment, and again after a disturbance.</summary>
    static Task Live(string name, Func<Task> body) => TestAsync(name, async () =>
    {
        for (int attempt = 1; ; attempt++)
        {
            var info = new LASTINPUTINFO { cbSize = 8 };
            await Until("a moment without mouse and keyboard input", () => GetLastInputInfo(ref info) && Environment.TickCount - (int)info.dwTime > 800, 300_000);
            try { await body(); return; }
            catch (DisturbedException) when (attempt < 4) { Console.WriteLine("     somebody moved the mouse, once more"); }
            finally { CaptureSession.CancelCurrent(); LongShotSession.CancelCurrent(); OpenMSnip.Recording.RecordingSession.CancelCurrent(); App.Controller.Pins.CloseAll(); Toast.Close(); }
        }
    });

    sealed class DisturbedException() : Exception("somebody moved the mouse");

    /// <summary>Moves the pointer and notices when it is not where it was put before.</summary>
    static void MoveTo(int x, int y)
    {
        var p = Win32.CursorPosition;
        if (s_placed is { } last && (Math.Abs(p.X - last.X) > 1 || Math.Abs(p.Y - last.Y) > 1)) { s_placed = null; throw new DisturbedException(); }
        Win32.SetCursorPos(x, y);
        s_placed = (x, y);
    }
    static (int X, int Y)? s_placed;

    // ---- screen ----

    static async Task ScreenTests()
    {
        var region = Target.Region(20, 12, 620, 400);

        await Live("live: preparing the first capture is invisible and takes no focus", async () =>
        {
            nint focus = Win32.GetForegroundWindow();
            var prepare = CaptureSession.WarmUpAsync();
            while (!prepare.IsCompleted)
            {
                Equal(focus, Win32.GetForegroundWindow(), "the focus stays");
                True(!CaptureSession.IsActive, "a capture can start meanwhile");
                nint window = OwnWindow("OpenMSnip");
                if (window != 0 && Win32.GetWindowRect(window, out var r) != 0) True(!Displays.All().Any(d => d.Contains(r.Left, r.Top) || d.Contains(r.Right, r.Bottom)), $"the window is out of sight: {r.Left},{r.Top}");
                await Task.Delay(10);
            }
            await prepare;
            await Until("the end", () => OwnWindow("OpenMSnip") == 0);
        });
        await Live("live: capture, draw a rectangle and copy", async () =>
        {
            await Target.Set();
            using var expected = ScreenCapture.Capture(region);
            uint before = Win32.GetClipboardSequenceNumber();
            var clock = Stopwatch.StartNew();
            App.Controller.Run(GlobalAction.Capture);
            nint overlay = await Until("the overlay", () => Overlay());
            Console.WriteLine($"     first overlay after {clock.ElapsedMilliseconds} ms");
            await Task.Delay(250);
            await PostDrag(overlay, region);
            await PostKey(overlay, '1');
            var mark = new PixelRect(region.X + 300, region.Y + 200, 200, 120);
            await PostDrag(overlay, mark);
            await PostKey(overlay, 13);
            using var image = await ClipboardImage(before);
            Keep(image, "capture");
            Equal(region.Width, image.Width); Equal(region.Height, image.Height); True(!CaptureSession.IsActive);
            bool Near(int x, int y) => x > 285 && x < 515 && y > 185 && y < 335;
            Equal(0.0, Difference(expected, image, ignore: Near), "pixels outside of the mark");
            True(Difference(expected, image, ignore: (x, y) => !Near(x, y)) > 0.02, "the rectangle is visible");
        });
        await Live("live: later overlays open quickly", async () =>
        {
            var clock = Stopwatch.StartNew();
            App.Controller.Run(GlobalAction.Capture);
            nint overlay = await Until("the overlay", () => Overlay());
            long ms = clock.ElapsedMilliseconds;
            await PostKey(overlay, 27);
            await Until("the end", () => !CaptureSession.IsActive);
            True(ms < 600, $"{ms} ms");
        });
        await Live("live: the whole screen, and the last region again", async () =>
        {
            await Target.Set();
            uint before = Win32.GetClipboardSequenceNumber();
            App.Controller.Run(GlobalAction.RepeatCapture);
            using (var again = await ClipboardImage(before)) { using var expected = ScreenCapture.Capture(region); Equal(0.0, Difference(expected, again)); }
            before = Win32.GetClipboardSequenceNumber();
            App.Controller.Run(GlobalAction.FullScreen);
            using var all = await ClipboardImage(before);
            var d = Displays.UnderCursor().Bounds;
            Equal(d.Width, all.Width); Equal(d.Height, all.Height);
        });
        await Live("live: a pin covers the captured place exactly", async () =>
        {
            await Target.Set();
            using var expected = ScreenCapture.Capture(region);
            nint overlay = await Select(GlobalAction.Capture, region);
            await PostKey(overlay, 'P');
            await Until("the pin", () => App.Controller.Pins.Count == 1);
            await Target.Set(covered: true);
            await Task.Delay(250);
            using (var pinned = ScreenCapture.Capture(region)) { Keep(pinned, "pin"); Equal(0.0, Difference(expected, pinned), "pinned pixels"); }
            App.Controller.Run(GlobalAction.TogglePins);
            await Task.Delay(250);
            using (var hidden = ScreenCapture.Capture(region)) Equal(new Rgb(255, 0, 255), hidden.Sample(300, 200));
            App.Controller.Run(GlobalAction.TogglePins);
            await Task.Delay(250);
            using (var shown = ScreenCapture.Capture(region)) Equal(0.0, Difference(expected, shown), "shown again");
            App.Controller.Pins.CloseAll();
            Equal(0, App.Controller.Pins.Count);
        });
        await Live("live: the mouse goes through frames, messages and click-through pins", async () =>
        {
            await Target.Set();
            nint Under(int x, int y) => Win32.GetAncestor(Win32.WindowFromPoint(new POINT { X = region.X + x, Y = region.Y + y }), 2);
            var display = Displays.At(region.X, region.Y);
            var frame = RegionFrame.Create(display, region, "#3b82f6");
            await Task.Delay(200);
            Equal(Target.Hwnd, Under(300, 200), "inside the frame"); Equal(Target.Hwnd, Under(-2, 200), "on the frame");
            frame.ExcludeFromCapture(false);
            await Task.Delay(200);
            using (var edge = ScreenCapture.Capture(new PixelRect(region.X - 4, region.Y + 100, 4, 4))) True(Enumerable.Range(0, 4).Any(x => edge.Sample(x, 2) == new Rgb(0x3b, 0x82, 0xf6)), "the frame is visible");
            frame.Close();
            using var picture = Pixels.Render(new PixelSize(200, 100), 1, _ => { }, Color.Parse("#00aa00"));
            var pin = App.Controller.Pins.Pin(picture, display.Scale, new PixelRect(region.X + 100, region.Y + 100, 200, 100));
            await Task.Delay(250);
            Equal(pin.Window.Hwnd(), Under(200, 150), "a normal pin takes the mouse");
            pin.SetClickThrough(true);
            await Task.Delay(200);
            Equal(Target.Hwnd, Under(200, 150), "a click-through pin does not");
            using (var shown = ScreenCapture.Capture(region)) True(shown.Sample(200, 150) is { R: > 30 and < 120, G: > 0xaa, B: > 30 and < 120 }, "it is paler, so that nobody waits for it to react");
            pin.SetClickThrough(false);
            await Task.Delay(200);
            Equal(pin.Window.Hwnd(), Under(200, 150), "and back");
            using (var shown = ScreenCapture.Capture(region)) Equal(new Rgb(0, 0xaa, 0), shown.Sample(200, 150));
            App.Controller.Pins.CloseAll();
        });
        await Live("live: windows without a background show what is below", async () =>
        {
            await Target.Set(covered: true);
            var display = Displays.At(region.X, region.Y);
            async Task Check(string title, bool middle = false)
            {
                nint window = await Until(title, () => OwnWindow(title));
                await Task.Delay(200);
                Win32.SetWindowDisplayAffinity(window, Win32.WDA_NONE);
                Win32.GetWindowRect(window, out var r);
                var (w, h) = (r.Right - r.Left, r.Bottom - r.Top);
                Win32.SetWindowPos(window, Win32.HWND_TOPMOST, Target.Bounds.X + 10, Target.Bounds.Y + 10, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
                await Task.Delay(250);
                using var image = ScreenCapture.Capture(new PixelRect(Target.Bounds.X + 10, Target.Bounds.Y + 10, w, h));
                // Shadows may darken the magenta, but nothing may add green to it.
                foreach (var (x, y) in ((int, int)[])[(0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1), .. middle ? [(w / 2, h / 2)] : Array.Empty<(int, int)>()])
                    True(image.Sample(x, y) is { G: < 8, R: > 200, B: > 200 }, $"{title} at {x},{y}: {image.Sample(x, y)}");
            }
            using var picture = Pixels.Render(new PixelSize(200, 100), 1, _ => { }, Color.Parse("#00aa00"));
            var frame = RegionFrame.Create(display, region, "#3b82f6"); await Check("OpenMSnip Region", middle: true); frame.Close();
            Toast.Show("Hello"); await Check("OpenMSnip"); Toast.Close();
            App.Controller.Pins.Pin(picture, display.Scale, region); await Check("OpenMSnip Pin"); App.Controller.Pins.CloseAll();
            App.Controller.Run(GlobalAction.ToggleShelf); await Check("OpenMSnip Shelf"); App.Controller.Run(GlobalAction.ToggleShelf);
            OpenMSnip.Shelf.QuickCard.Show(picture, display.Scale, null); await Check("OpenMSnip Preview"); OpenMSnip.Shelf.QuickCard.Close();
            _ = new LongShotSession(display, region, (_, _) => { }); await Check("OpenMSnip Scrolling Screenshot"); LongShotSession.CancelCurrent();
            App.Config.Recording = App.Config.Recording with { Countdown = false };
            new OpenMSnip.Recording.RecordingSession(display, region, _ => { }).Start();
            await Check("OpenMSnip Recording Controls"); await Check("OpenMSnip Recording", middle: true); await Check("OpenMSnip Drawing", middle: true);
        });
        await Live("live: the countdown is visible and the recorded program can be used", async () =>
        {
            await Target.Set(covered: true);
            var display = Displays.At(region.X, region.Y);
            using var hud = new OpenMSnip.Recording.InteractionHud(display, region);
            await Task.Delay(200);
            Win32.SetWindowDisplayAffinity(await Until("the overlay", () => OwnWindow("OpenMSnip Recording")), Win32.WDA_NONE);
            using var before = ScreenCapture.Capture(region);
            hud.Countdown("3");
            await Task.Delay(250);
            using var after = ScreenCapture.Capture(region);
            Keep(after, "countdown");
            True(Difference(before, after) > 0.002, "the countdown is drawn");
            Equal(Target.Hwnd, Win32.GetAncestor(Win32.WindowFromPoint(new POINT { X = region.X + 300, Y = region.Y + 200 }), 2), "clicks reach the program");
        });
        await Live("live: text on the screen is recognized and copied", async () =>
        {
            await Target.Set();
            uint before = Win32.GetClipboardSequenceNumber();
            await Select(GlobalAction.Ocr, region);
            await Until("the text", () => Win32.GetClipboardSequenceNumber() != before, 8000);
            await Task.Delay(60);
            var text = await Application.Current!.Platform.Clipboard.GetTextAsync() ?? "";
            True(text.Contains("quick brown fox", StringComparison.OrdinalIgnoreCase) && text.Contains("lazy dog", StringComparison.OrdinalIgnoreCase), text);
        });
        await Live("live: a scrolling screenshot joins what moved by", async () =>
        {
            // The content moves by itself here, which a session takes for an animation unless somebody uses the computer.
            var usual = ScrollStage.Create;
            ScrollStage.Create = () => new BusyStage();
            using var restore = new Restore(() => ScrollStage.Create = usual);
            await Target.Set();
            using var first = ScreenCapture.Capture(region);
            await Select(GlobalAction.LongShot, region);
            var session = await Until("the session", () => LongShotSession.Current);
            await Task.Delay(400);
            float scale = Displays.At(region.X, region.Y).Scale;
            const int distance = 1200;
            for (int y = 40; y <= distance; y += 40) { Target.Offset = y; Target.Paint(); await Task.Delay(110); }
            await Task.Delay(300);
            using var last = ScreenCapture.Capture(region);
            uint before = Win32.GetClipboardSequenceNumber();
            session.Finish(LongShotOutcome.Copy);
            using var image = await ClipboardImage(before);
            Keep(image, "longshot");
            Equal(region.Height + (int)(distance * scale), image.Height, "length");
            Equal(0.0, Difference(first, image), "start"); Equal(0.0, Difference(last, image, bFromY: image.Height - region.Height), "end");
        });
        await Live("live mouse: a scrolling screenshot scrolls by itself to the end", async () =>
        {
            await Target.Set();
            s_movedMouse = true;
            await Select(GlobalAction.LongShot, region);
            var session = await Until("the session", () => LongShotSession.Current);
            await Task.Delay(300);
            Equal(region, session.Region);
            session.ToggleAutoScroll();
            await Until("the end of the content", () => !session.AutoScrolling, 25_000);
            uint before = Win32.GetClipboardSequenceNumber();
            session.Finish(LongShotOutcome.Copy);
            using var image = await ClipboardImage(before);
            Keep(image, "autoscroll");
            Equal((float)(Target.Lines * Target.LineHeight - Target.Height), Target.Offset, "scrolled to");
            // At its end the picture also takes what the window shows below the region.
            Equal(Target.Lines * Target.LineHeight - (region.Y - Target.Bounds.Y), image.Height, "length");
        });
    }

    // ---- real mouse ----

    static bool s_movedMouse;

    static unsafe void Mouse(uint flags) { var i = new Win32.INPUT(); i.u.mi.dwFlags = flags; Win32.SendInput(1, &i, sizeof(Win32.INPUT)); }

    /// <summary>The program and the class of a window. Its title may be private.</summary>
    static string Kind(nint window)
    {
        Win32.GetWindowThreadProcessId(window, out uint id);
        using var owner = Process.GetProcessById((int)id);
        return $"{owner.ProcessName}, {Win32.ClassName(window)}, {(Win32.GetWindowRect(window, out var r) != 0 ? r.ToPixelRect() : default)}";
    }

    /// <summary>A real drag. It runs on its own thread because dragging blocks the UI thread. The button is released only over the expected window.</summary>
    static Task RealDrag((int X, int Y) from, (int X, int Y) to, Func<nint, bool> over) => Task.Run(() =>
    {
        nint WindowAt((int X, int Y) p) => Win32.GetAncestor(Win32.WindowFromPoint(new POINT { X = p.X, Y = p.Y }), 2);
        s_placed = null;
        MoveTo(from.X, from.Y); Thread.Sleep(150);
        MoveTo(from.X, from.Y);
        Mouse(2); Thread.Sleep(120);
        try
        {
            for (int i = 1; i <= 25; i++) { MoveTo(from.X + (to.X - from.X) * i / 25, from.Y + (to.Y - from.Y) * i / 25); Mouse(1); Thread.Sleep(16); }
            Thread.Sleep(250);
            MoveTo(to.X, to.Y);
            if (!over(WindowAt(to))) { Escape(); throw new AssertException("another window is at the end of the drag: " + Kind(WindowAt(to))); }
        }
        finally { Mouse(4); }
        Thread.Sleep(200);
    });

    static unsafe void Escape()
    {
        var i = new Win32.INPUT { type = 1 };
        i.u.ki.wVk = 27; Win32.SendInput(1, &i, sizeof(Win32.INPUT));
        i.u.ki.dwFlags = 2; Win32.SendInput(1, &i, sizeof(Win32.INPUT));
        Thread.Sleep(100);
    }

    // ---- native ----

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string? type, string? title);
    [DllImport("user32.dll")] static extern bool PostMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);

    /// <summary>Every format that is plain memory. Formats such as CF_BITMAP are made by Windows from the others.</summary>
    sealed class ClipboardBackup
    {
        readonly List<(uint Format, byte[] Data)> _items = [];

        public static ClipboardBackup? Take()
        {
            if (!Open()) return null;
            var backup = new ClipboardBackup();
            try
            {
                for (uint f = 0; (f = EnumClipboardFormats(f)) != 0;)
                {
                    if (f is 2 or 3 or 9 or 14 or (>= 0x80 and <= 0x8F) or (>= 0x300 and <= 0x3FF)) continue;
                    nint h = GetClipboardData(f), size = h == 0 ? 0 : GlobalSize(h), p = size == 0 ? 0 : GlobalLock(h);
                    if (p == 0) continue;
                    var data = new byte[size];
                    Marshal.Copy(p, data, 0, data.Length);
                    GlobalUnlock(h);
                    backup._items.Add((f, data));
                }
            }
            finally { CloseClipboard(); }
            return backup;
        }

        public void Restore()
        {
            if (!Open()) { Console.WriteLine("     the clipboard could not be restored"); return; }
            try
            {
                EmptyClipboard();
                foreach (var (format, data) in _items)
                {
                    nint h = GlobalAlloc(2, data.Length), p = h == 0 ? 0 : GlobalLock(h);
                    if (p == 0) continue;
                    Marshal.Copy(data, 0, p, data.Length);
                    GlobalUnlock(h);
                    if (SetClipboardData(format, h) == 0) GlobalFree(h);
                }
            }
            finally { CloseClipboard(); }
        }

        static bool Open() { for (int i = 0; i < 40; i++) { if (OpenClipboard(0)) return true; Thread.Sleep(25); } return false; }

        [DllImport("user32.dll")] static extern bool OpenClipboard(nint owner);
        [DllImport("user32.dll")] static extern bool CloseClipboard();
        [DllImport("user32.dll")] static extern bool EmptyClipboard();
        [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint format);
        [DllImport("user32.dll")] static extern nint GetClipboardData(uint format);
        [DllImport("user32.dll")] static extern nint SetClipboardData(uint format, nint data);
        [DllImport("kernel32.dll")] static extern nint GlobalSize(nint h);
        [DllImport("kernel32.dll")] static extern nint GlobalLock(nint h);
        [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint h);
        [DllImport("kernel32.dll")] static extern nint GlobalAlloc(uint flags, nint size);
        [DllImport("kernel32.dll")] static extern nint GlobalFree(nint h);
    }
}
