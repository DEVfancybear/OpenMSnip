using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Scrolling screenshots on a simulated screen: a window with a page that follows the wheel.</summary>
public static partial class UiTests
{
    static readonly Display s_screen = new(1, "test", new PixelRect(0, 0, 1280, 720), new PixelRect(0, 0, 1280, 680), 1, true);
    /// <summary>The scrolling part of the simulated window.</summary>
    static readonly PixelRect s_browser = new(200, 60, 700, 560);

    /// <summary>The simulated screen. The page is a picture, so every result can be compared with it.</summary>
    sealed class FakeStage(Bitmap page, bool sideways) : ScrollStage
    {
        readonly byte[] _page = ImageActions.OpaqueBgra(page);
        readonly Lock _lock = new();
        byte[] _screen = [];
        int _offset;
        long _used;
        POINT _cursor = new() { X = 1000, Y = 30 };

        /// <summary>Pixels for one notch of the wheel.</summary>
        public int Notch = 80;
        /// <summary>Sideways only with the Shift key, as in many programs.</summary>
        public bool NeedsShift;
        /// <summary>The page inside of the window reacts, but the window around it cannot be found.</summary>
        public bool Hidden;
        public int Offset { get { lock (_lock) return _offset; } }
        public int End => (sideways ? page.Width - s_browser.Width : page.Height - s_browser.Height);

        /// <summary>Changes the page without any input, as an advertisement does.</summary>
        public void Jump(int offset) { lock (_lock) _offset = Math.Clamp(offset, 0, End); }

        /// <summary>The user turns the wheel or uses the keyboard.</summary>
        public void Use(int distance, bool wheel = true)
        {
            Interlocked.Exchange(ref _used, Environment.TickCount64);
            if (wheel) OnUserWheel(distance > 0 ? -ScrollPilot.Notch : ScrollPilot.Notch);
            Jump(Offset + distance);
        }

        public override ReadOnlySpan<byte> Grab(PixelRect area)
        {
            int offset = Offset, stride = area.Width * 4;
            if (_screen.Length != stride * area.Height) _screen = new byte[stride * area.Height];
            for (int y = 0; y < area.Height; y++)
                for (int x = 0; x < area.Width; x++)
                {
                    int px = area.X + x - s_browser.X, py = area.Y + y - s_browser.Y, at = y * stride + x * 4;
                    if (px < 0 || py < 0 || px >= s_browser.Width || py >= s_browser.Height) { _screen.AsSpan(at, 4).Fill(0x60); continue; }
                    if (sideways) px += offset; else py += offset;
                    _page.AsSpan((py * page.Width + px) * 4, 4).CopyTo(_screen.AsSpan(at));
                }
            return _screen;
        }

        public override void Wheel(int delta, bool horizontal, bool shifted)
        {
            var at = Cursor;
            if (!WindowFinder.Contains(s_browser, at.X, at.Y) || sideways != (NeedsShift ? shifted : horizontal && !shifted)) return;
            Jump(Offset - delta * Notch / ScrollPilot.Notch);
        }

        public override POINT Cursor { get { lock (_lock) return _cursor; } set { lock (_lock) _cursor = value; } }
        public override bool UserActive => Environment.TickCount64 - Interlocked.Read(ref _used) < 400;
        public override PixelRect? Surroundings(PixelRect region, ReadOnlySpan<nint> tools) => Hidden ? null : s_browser;
    }

    static Bitmap TallPage(int length = 3200) => Pixels.Render(new PixelSize(s_browser.Width, length), 1, dc =>
    {
        TextRendering.Layout("The history of the lighthouse", 26, Color.Parse("#1d4ed8"), bold: true).Paint(dc, new Point(28, 16));
        for (int i = 0; 70 + i * 34 < length - 50; i++)
        {
            if (i % 14 == 9) { dc.FillRoundRect(new RoundRect(new Rect(28, 74 + i * 34, 240, 24), 6), Color.Parse(i % 28 == 9 ? "#16a34a" : "#d97706")); continue; }
            TextRendering.Layout($"{i + 1}. The keeper wrote {i * 37 + 11} letters and lit {i * 53 + 7} lamps in that year.", 16, Color.Parse("#1b1f27")).Paint(dc, new Point(28, 74 + i * 34));
        }
    }, Color.White);

    static Bitmap WidePage() => Pixels.Render(new PixelSize(3000, s_browser.Height), 1, dc =>
    {
        for (int x = 0; x < 20; x++) for (int y = 0; y < 16; y++) TextRendering.Layout($"{x * 31 + y * 7} km {(char)('A' + (x * 5 + y) % 26)}{y}", 15, Color.Parse("#1b1f27")).Paint(dc, new Point(20 + x * 148, 14 + y * 34));
    }, Color.White);

    sealed record ScrollTools(LongShotSession Session, FakeStage Stage, HeadlessWindow Frame, HeadlessWindow Bar, HeadlessWindow Preview);

    static HeadlessWindow Titled(string title) => (HeadlessWindow)Application.Current!.WindowManager!.Windows.First(w => w.Title == title).Host!.Window;

    static async Task<ScrollTools> OpenLongShot(FakeStage stage, PixelRect region)
    {
        ScrollStage.Create = () => stage;
        s_platform.DefaultScale = 1;
        App.Controller.OnCaptured(new CaptureResult(CaptureAction.LongShot, s_screen, Pixels.Render(new PixelSize(1280, 720), 1, _ => { }, Color.White), s_screen.ToLocal(region), [], new ExportOptions()));
        await WaitFor(() => LongShotSession.Current?.State.Length > 0, "the first picture");
        await Frames(120);
        return new(LongShotSession.Current!, stage, Titled("OpenMSnip Region"), Titled("OpenMSnip Scrolling Screenshot"), Titled("OpenMSnip Scrolling Preview"));
    }

    /// <summary>Scrolls as a user does, a step about every 60 ms.</summary>
    static async Task Scroll(ScrollTools o, int distance, int step = 80, bool wheel = true)
    {
        for (int gone = 0; gone < Math.Abs(distance); gone += step) { o.Stage.Use(Math.Sign(distance) * Math.Min(step, Math.Abs(distance) - gone), wheel); await Frames(60); }
        await Frames(250);
    }

    static async Task<Bitmap> CopiedPicture() { await Frames(250); return await s_platform.Clipboard.GetImageAsync() ?? throw new AssertException("the clipboard has no picture"); }

    /// <summary>The picture must show exactly this part of the page.</summary>
    static void ShowsPage(Bitmap picture, Bitmap page, PixelRect part)
    {
        Equal((part.Width, part.Height), (picture.Width, picture.Height), "size");
        byte[] expected = ImageActions.OpaqueBgra(page.Crop(part)), actual = ImageActions.OpaqueBgra(picture);
        for (int i = 0; i < expected.Length; i++) if (Math.Abs(expected[i] - actual[i]) > 2) throw new AssertException($"pixel {i / 4 % part.Width}, {i / 4 / part.Width} differs from the page");
    }

    static async Task WithLongShot(Func<Task> body)
    {
        var (usual, presentation) = (ScrollStage.Create, App.Config.OcrPresentation);
        try { await body(); }
        finally
        {
            LongShotSession.CancelCurrent();
            await Frames(80);
            CloseAll();
            App.Controller.Pins.CloseAll();
            (ScrollStage.Create, App.Config.OcrPresentation) = (usual, presentation);
        }
    }

    /// <summary>The region on the page before anything was scrolled.</summary>
    static readonly PixelRect s_part = new(260, 140, 560, 380);
    static PixelRect OnPage(PixelRect region, int longer = 0) => new(region.X - s_browser.X, region.Y - s_browser.Y, region.Width, region.Height + longer);

    static async Task LongShotScenarios()
    {
        await TestAsync("ui longshot: the first turn of the wheel starts, and the button copies exactly what went by", () => WithLongShot(async () =>
        {
            var page = TallPage();
            var o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
            True(o.Session.State.Adjustable);
            Save(o.Frame, "longshot-frame"); Save(o.Bar, "longshot-bar"); Save(o.Preview, "longshot-preview-start");
            o.Stage.Cursor = new() { X = 500, Y = 300 };
            await Turn(o.Frame, new Point(200, 200), -1);
            Equal(80, o.Stage.Offset, "the turn was handed on to the page");
            True(!o.Session.State.Adjustable);
            await Scroll(o, 900);
            Equal(380 + 980, o.Session.State.Length);
            Equal("3.6×", o.Session.State.Screens);
            Save(o.Frame, "longshot-frame-scrolling"); Save(o.Bar, "longshot-bar-scrolling"); Save(o.Preview, "longshot-preview");
            await Push(o.Bar, "Copy to clipboard");
            ShowsPage(await CopiedPicture(), page, OnPage(s_part, 980));
            True(LongShotSession.Current is null, "the session has ended");
        }));
        await TestAsync("ui longshot: scrolling with the keyboard starts too, and upwards works as well", () => WithLongShot(async () =>
        {
            var page = TallPage();
            var stage = new FakeStage(page, sideways: false);
            stage.Jump(1000);
            var o = await OpenLongShot(stage, s_part);
            await Scroll(o, -300, wheel: false); await Scroll(o, 500, 125, wheel: false);
            True(!o.Session.State.Adjustable);
            await Push(o.Bar, "Copy to clipboard");
            var part = OnPage(s_part, 500);
            ShowsPage(await CopiedPicture(), page, new PixelRect(part.X, part.Y + 700, part.Width, part.Height));
        }));
        await TestAsync("ui longshot: what changes while nobody scrolls is not recorded", () => WithLongShot(async () =>
        {
            var page = TallPage();
            var o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
            await Scroll(o, 240);
            Equal(620, o.Session.State.Length);
            await Frames(1100);
            o.Stage.Jump(500);
            await Frames(400);
            Equal(620, o.Session.State.Length);
            o.Stage.Jump(240);
            await Frames(200);
            await Scroll(o, 80);
            Equal(700, o.Session.State.Length);
        }));
        await TestAsync("ui longshot: the frame can be moved and resized before the first scrolling", () => WithLongShot(async () =>
        {
            var page = TallPage();
            var o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
            async Task Pull(Point from, int dx, int dy)
            {
                var start = o.Stage.Cursor = new() { X = 500, Y = 300 };
                s_time += TimeSpan.FromSeconds(1);
                Pointer(o.Frame, RawPointerEventType.Move, from);
                Pointer(o.Frame, RawPointerEventType.Down, from, PointerButtons.Left, PointerButtons.Left);
                for (int i = 1; i <= 4; i++) { o.Stage.Cursor = new() { X = start.X + dx * i / 4, Y = start.Y + dy * i / 4 }; Pointer(o.Frame, RawPointerEventType.Move, from, PointerButtons.None, PointerButtons.Left); }
                Pointer(o.Frame, RawPointerEventType.Up, from, PointerButtons.Left);
                await Frames(300);
            }
            // The region begins 10 beside and 40 below the corner of the window: border, handles and the line of text.
            await Pull(new Point(210, 200), 30, 20);
            Equal(new PixelRect(290, 160, 560, 380), o.Session.Region, "moved");
            await Pull(new Point(10, 40), -20, 15);
            Equal(new PixelRect(270, 175, 580, 365), o.Session.Region, "top left corner");
            await Pull(new Point(10 + 580, 40 + 365), 5, 25);
            Equal(new PixelRect(270, 175, 585, 390), o.Session.Region, "bottom right corner");
            await Pull(new Point(10 + 585, 40 + 190), -900, 40);
            Equal(new PixelRect(270, 175, LongShotSession.MinWidth, 390), o.Session.Region, "not narrower than needed");
            // The window stays wide enough for the line of text.
            Save(o.Frame, "longshot-frame-narrow");
            await Pull(new Point((420 + 48) / 2, 40 + 190), 400, 0);
            var region = new PixelRect(270, 175, 448, 390);
            Equal(region, o.Session.Region, "right edge");
            await Pull(new Point(210, 200), 5000, -5000);
            Equal(new PixelRect(1280 - 448, 0, 448, 390), o.Session.Region, "stays on the display");
            await Pull(new Point(210, 200), 270 - (1280 - 448), 175);
            Equal(region, o.Session.Region, "back again");
            await Scroll(o, 400);
            await Pull(new Point(210, 200), 50, 50);
            Equal(region, o.Session.Region, "fixed after the first scrolling");
            await Push(o.Bar, "Copy to clipboard");
            ShowsPage(await CopiedPicture(), page, OnPage(region, 400));
        }));
        await TestAsync("ui longshot: the shortcuts work from anywhere and leave Enter to the other programs", () => WithLongShot(async () =>
        {
            GlobalHotKeyGesture Key(PhysicalKey key, KeyModifiers m = None) => new(key, m);
            var page = TallPage();
            var keys = s_platform.GlobalHotKeys;
            var before = keys.RegisteredGestures.ToHashSet();
            var o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
            var added = keys.RegisteredGestures.Except(before).ToHashSet();
            True(added.SetEquals([Key(PhysicalKey.Escape), Key(PhysicalKey.KeyZ, Ctrl), Key(PhysicalKey.Enter, Ctrl)]), string.Join(", ", added));
            await Scroll(o, 240); await Frames(400); await Scroll(o, 160);
            Equal(780, o.Session.State.Length);
            True(o.Session.State.CanUndo);
            keys.Trigger(Key(PhysicalKey.KeyZ, Ctrl)); await Frames(250);
            Equal(620, o.Session.State.Length, "Ctrl+Z takes the last part back");
            Equal("Removed the last part · 560 × 620 px", o.Session.State.Note);
            Save(o.Frame, "longshot-frame-undone");
            await Push(o.Bar, "Remove the last part"); await Frames(250);
            Equal(380, o.Session.State.Length, "and so does the button");
            await Scroll(o, -160); await Scroll(o, 320);
            keys.Trigger(Key(PhysicalKey.Enter, Ctrl));
            // The page went from 400 up to 240 and down to 560. Only what was seen after the undo is added again.
            ShowsPage(await CopiedPicture(), page, OnPage(s_part, 560));
            True(before.SetEquals(keys.RegisteredGestures), "the shortcuts are free again");
            o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
            keys.Trigger(Key(PhysicalKey.Escape)); await Frames(120);
            True(LongShotSession.Current is null, "Esc cancels");
        }));
        await TestAsync("ui longshot: Ctrl+wheel stays with the program, the bar starts again and changes the direction", () => WithLongShot(async () =>
        {
            var o = await OpenLongShot(new FakeStage(TallPage(), sideways: false), s_part);
            await Scroll(o, 240);
            await Push(o.Bar, "Start again"); await Frames(300);
            Equal((380, true, false), (o.Session.State.Length, o.Session.State.Adjustable, o.Session.State.CanUndo));
            await Push(o.Bar, "Scroll sideways instead"); await Frames(300);
            True(o.Session.State.Horizontal); Equal("560 × 380 px", o.Session.State.Size);
            await Push(o.Bar, "Scroll up and down instead"); await Frames(300);
            True(!o.Session.State.Horizontal);
            await Push(o.Bar, "Cancel"); await Frames(120);
            True(LongShotSession.Current is null);
        }));
        await TestAsync("ui longshot: a page that scrolls sideways is noticed", () => WithLongShot(async () =>
        {
            var page = WidePage();
            var o = await OpenLongShot(new FakeStage(page, sideways: true), s_part);
            await Scroll(o, 640);
            True(o.Session.State.Horizontal); Equal($"{560 + 640} × 380 px", o.Session.State.Size);
            await Frames(200);
            Save(o.Preview, "longshot-preview-wide"); Save(o.Bar, "longshot-bar-wide");
            await Push(o.Bar, "Copy to clipboard");
            var part = OnPage(s_part);
            ShowsPage(await CopiedPicture(), page, new PixelRect(part.X, part.Y, part.Width + 640, part.Height));
        }));
        await TestAsync("ui longshot: automatic scrolling goes to the end and takes the last rows of the window too", () => WithLongShot(async () =>
        {
            var page = TallPage();
            var o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
            var home = o.Stage.Cursor;
            await Push(o.Bar, "Scroll down automatically");
            True(o.Session.AutoScrolling);
            await Frames(600);
            Save(o.Bar, "longshot-bar-auto");
            True(Has(o.Bar, "Stop the automatic scrolling"));
            await WaitFor(() => !o.Session.AutoScrolling, "the end of the page", 25);
            await Frames(200);
            Equal(o.Stage.End, o.Stage.Offset);
            Equal((home.X, home.Y), (o.Stage.Cursor.X, o.Stage.Cursor.Y), "the pointer is back");
            Save(o.Frame, "longshot-frame-end");
            True(o.Session.State.Note?.StartsWith("✓ Reached the bottom", StringComparison.Ordinal) == true, o.Session.State.Note ?? "no message");
            await Push(o.Bar, "Copy to clipboard");
            var part = OnPage(s_part);
            ShowsPage(await CopiedPicture(), page, new PixelRect(part.X, part.Y, part.Width, page.Height - part.Y));
        }));
        await TestAsync("ui longshot: automatic scrolling upwards, and turning the wheel by hand ends at the edge as well", () => WithLongShot(async () =>
        {
            var page = TallPage(1900);
            var stage = new FakeStage(page, sideways: false);
            stage.Jump(900);
            var o = await OpenLongShot(stage, s_part);
            await Push(o.Bar, "Scroll up automatically");
            await WaitFor(() => !o.Session.AutoScrolling, "the start of the page", 25);
            Equal(0, stage.Offset);
            await Scroll(o, stage.End, 90); await Frames(400);
            for (int i = 0; i < 5; i++) { stage.Use(80); await Frames(120); }
            await Frames(500);
            Equal(true, o.Session.State.Note?.StartsWith("✓ Reached the bottom", StringComparison.Ordinal), o.Session.State.Note ?? "no message");
            await Push(o.Bar, "Copy to clipboard");
            var part = OnPage(s_part);
            ShowsPage(await CopiedPicture(), page, new PixelRect(part.X, 0, part.Width, page.Height));
        }));
        await TestAsync("ui longshot: automatic scrolling sideways, also in programs that want the Shift key", () => WithLongShot(async () =>
        {
            var page = WidePage();
            foreach (bool shift in (bool[])[false, true])
            {
                var o = await OpenLongShot(new FakeStage(page, sideways: true) { NeedsShift = shift }, s_part);
                await Push(o.Bar, "Scroll sideways instead"); await Frames(200);
                await Push(o.Bar, "Scroll right automatically");
                await WaitFor(() => !o.Session.AutoScrolling, "the right end", 30);
                Equal(o.Stage.End, o.Stage.Offset, $"shift {shift}");
                await Push(o.Bar, "Copy to clipboard");
                var part = OnPage(s_part);
                ShowsPage(await CopiedPicture(), page, new PixelRect(part.X, part.Y, page.Width - part.X, part.Height));
            }
        }));
        await TestAsync("ui longshot: automatic scrolling waits for the pointer, gives way to the user and stops with Esc", () => WithLongShot(async () =>
        {
            var o = await OpenLongShot(new FakeStage(TallPage(6000), sideways: false) { Notch = 40 }, s_part);
            await Push(o.Bar, "Scroll down automatically"); await Frames(500);
            o.Stage.Cursor = new() { X = 1200, Y = 600 };
            await Frames(400);
            int at = o.Stage.Offset;
            await Frames(400);
            Equal(at, o.Stage.Offset, "nothing outside of the frame is scrolled");
            Equal("Automatic scrolling is paused. Move the pointer back into the frame", o.Session.State.Note);
            o.Stage.Cursor = new() { X = 500, Y = 300 };
            await WaitFor(() => o.Stage.Offset > at, "going on");
            o.Stage.Use(40);
            await WaitFor(() => !o.Session.AutoScrolling, "the user to take over");
            Equal((500, 300), (o.Stage.Cursor.X, o.Stage.Cursor.Y), "the pointer stays with the user");
            await Push(o.Bar, "Scroll down automatically"); await Frames(300);
            s_platform.GlobalHotKeys.Trigger(new GlobalHotKeyGesture(PhysicalKey.Escape, None));
            await WaitFor(() => !o.Session.AutoScrolling, "Esc");
            True(LongShotSession.Current is not null, "the picture is still there");
            await Push(o.Bar, "Scroll down automatically"); await Frames(300);
            await Push(o.Bar, "Stop the automatic scrolling");
            await WaitFor(() => !o.Session.AutoScrolling, "the button");
        }));
        await TestAsync("ui longshot: a place where nothing scrolls is told", () => WithLongShot(async () =>
        {
            var o = await OpenLongShot(new FakeStage(TallPage(s_browser.Height), sideways: false), s_part);
            await Push(o.Bar, "Scroll down automatically");
            await WaitFor(() => !o.Session.AutoScrolling, "giving up", 20);
            await Frames(150);
            Equal("Nothing scrolls here. Try another direction or another place", o.Session.State.Note);
        }));
        await TestAsync("ui longshot: the picture is saved, also with a chosen name", () => WithLongShot(() => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            App.Config.ExportFormat = ExportFormat.Png;
            var page = TallPage();
            var storage = s_platform.HeadlessStorageProvider;
            var expected = page.Crop(OnPage(s_part, 160));
            var o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
            await Scroll(o, 160); await Push(o.Bar, "Save");
            await WaitFor(() => SavedNames().Length == 1, "the file");
            await Frames(200); await CheckSaved(Path.Combine(folder, SavedNames()[0]), expected, ExportFormat.Png);
            foreach (bool alt in (bool[])[false, true])
            {
                var target = Path.Combine(folder, $"chosen {alt}.png");
                File.WriteAllText(target, "old");
                storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(target) ?? throw new AssertException("no target"));
                o = await OpenLongShot(new FakeStage(page, sideways: false), s_part);
                await Scroll(o, 160);
                if (alt) { var at = Named(o.Bar, "Save").GetBoundingClientRect().Center; Pointer(o.Bar, RawPointerEventType.Move, at, m: Alt); Pointer(o.Bar, RawPointerEventType.Down, at, PointerButtons.Left, PointerButtons.Left, Alt); Pointer(o.Bar, RawPointerEventType.Up, at, PointerButtons.Left, m: Alt); }
                else await Push(o.Bar, "Save as…");
                await WaitFor(() => new FileInfo(target).Length > 1000, "the chosen file");
                await Frames(300); await CheckSaved(target, expected, ExportFormat.Png);
            }
        })));
        await TestAsync("ui longshot: pin, draw, recognize and translate the long picture", () => WithLongShot(async () =>
        {
            var page = TallPage();
            async Task<ScrollTools> Ready() { var o = await OpenLongShot(new FakeStage(page, sideways: false), s_part); await Scroll(o, 160); return o; }
            await Push((await Ready()).Bar, "Pin to desktop"); await WaitFor(() => App.Controller.Pins.Count == 1, "the pin"); App.Controller.Pins.CloseAll();
            await Ready(); App.Controller.Run(GlobalAction.Pin); await WaitFor(() => App.Controller.Pins.Count == 1, "the pin by its shortcut"); App.Controller.Pins.CloseAll();
            var before = s_platform.Windows.Count;
            await Push((await Ready()).Bar, "Draw on the picture"); await WaitFor(() => LongShotSession.Current is null && s_platform.Windows.Count > 0, "the editor");
            await Frames(300); CloseAll(); App.Controller.Pins.CloseAll();

            App.Config.OcrPresentation = OcrPresentation.SilentCopy;
            await Push((await Ready()).Bar, "Recognize text");
            string? text = null;
            for (int i = 0; i < 60 && text?.Contains("keeper") != true; i++) text = await Copied();
            True(text?.Contains("letters and lit") == true, text ?? "no text");
            App.Config.OcrPresentation = OcrPresentation.DualPane;
            await Push((await Ready()).Bar, "Recognize text");
            await WaitFor(() => Application.Current!.WindowManager!.Windows.Any(w => w.Title == L.T("Recognized text")), "the window");
            await Frames(500); CloseAll();

            var services = App.Config.Translators;
            App.Config.Translators = [];
            try
            {
                await Push((await Ready()).Bar, "Translate");
                await WaitFor(() => Application.Current!.WindowManager!.Windows.Any(w => w.Title == L.T("Translate")), "the translation", 15);
                await Frames(300);
            }
            finally { App.Config.Translators = services; }
        }));
        await TestAsync("ui longshot: a region that is too small is refused, and the choice stays", async () =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, new Point(300, 200), new Point(340, 400));
            await Push(w, "Scrolling screenshot"); await Frames(100);
            True(result() is null && Has(w, "Copy to clipboard"), "still choosing");
            Save(w, "longshot-too-small");
            await Drag(w, new Point(340, 300), new Point(400, 300));
            await Push(w, "Scrolling screenshot"); await Frames(100);
            Equal((CaptureAction.LongShot, 100), (result()!.Action, result()!.Region.Width));
            CaptureSession.CancelCurrent(); Toast.Close(); await Frames(60);

            (w, result) = await OpenCapture(CaptureAction.LongShot);
            await Drag(w, new Point(300, 200), new Point(500, 250)); await Frames(60);
            True(result() is null, "50 is not high enough");
            await Drag(w, new Point(300, 200), new Point(500, 300)); await Frames(60);
            Equal(new PixelRect(300, 200, 200, 100), result()!.Region);
            CaptureSession.CancelCurrent(); Toast.Close(); await Frames(60);
        });
        await TestAsync("ui longshot: a tiny part of a window can be followed", () => WithLongShot(async () =>
        {
            var page = TallPage();
            var region = new PixelRect(300, 300, 200, 64);
            foreach (bool hidden in (bool[])[false, true])
            {
                var o = await OpenLongShot(new FakeStage(page, sideways: false) { Hidden = hidden }, region);
                // The rest of the window helps to follow steps that are longer than the region.
                await Scroll(o, 480, hidden ? 24 : 160);
                Equal(64 + 480, o.Session.State.Length, $"hidden {hidden}");
                await Push(o.Bar, "Copy to clipboard");
                ShowsPage(await CopiedPicture(), page, OnPage(region, 480));
            }
        }));
        await TestAsync("ui longshot: a jump leaves a line, and the bar says so", () => WithLongShot(async () =>
        {
            var o = await OpenLongShot(new FakeStage(TallPage(5000), sideways: false), s_part);
            await Scroll(o, 160); o.Stage.Use(1800); await Frames(200); await Scroll(o, 720);
            Equal(1, o.Session.State.Gaps);
            await Frames(200);
            Save(o.Frame, "longshot-frame-gap"); Save(o.Preview, "longshot-preview-gap");
        }));
    }
}
