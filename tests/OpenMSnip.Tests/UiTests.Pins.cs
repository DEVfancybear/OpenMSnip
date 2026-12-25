using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pins;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of pins and the shelf.</summary>
public static partial class UiTests
{
    static PopupMenu? s_menu;

    /// <summary>A display of 1920 × 1080 points whose pointer belongs to the test. Menus are caught instead of shown.</summary>
    static async Task OnDesk(Func<Task> body, float scale = 1, Display[]? displays = null)
    {
        App.Controller.Pins.CloseAll();
        CloseAll();
        s_platform.DefaultScale = scale;
        int P(float v) => (int)MathF.Round(v * scale);
        Displays.Simulated = displays ?? [new Display(1, "test", new PixelRect(0, 0, P(1920), P(1080)), new PixelRect(0, 0, P(1920), P(1040)), scale, true)];
        Win32.SimulatedCursor = new POINT { X = P(960), Y = P(700) };
        PopupMenu.Shown = m => s_menu = m;
        try { await body(); }
        finally
        {
            App.Controller.Pins.CloseAll();
            CloseAll();
            (Displays.Simulated, Win32.SimulatedCursor, PopupMenu.Shown, s_menu, s_platform.DefaultScale) = (null, s_pointer, null, null, 1);
        }
    }

    static HeadlessWindow? Shown(string title) => s_platform.Windows.LastOrDefault(w => w.Options.Title == title && !w.IsClosed && w.IsVisible);
    static HeadlessWindow Window(string title) => Shown(title) ?? throw new AssertException($"there is no window \"{title}\"");
    static HeadlessWindow PinWindow => Window("OpenMSnip Pin");
    static HeadlessWindow PinBar => Window("OpenMSnip Pin Bar");
    static HeadlessWindow PinTools => Window("OpenMSnip Pin Tools");
    static PinWindow ThePin => App.Controller.Pins.All.Single();

    /// <summary>Sends the pointer to a place of the desk in physical pixels. The window hears of it at the place where it stands now.</summary>
    static void Reach(HeadlessWindow w, RawPointerEventType type, int x, int y, PointerButtons changed = PointerButtons.None, PointerButtons held = PointerButtons.None, KeyModifiers m = None)
    {
        Win32.SimulatedCursor = new POINT { X = x, Y = y };
        float s = (float)s_platform.DefaultScale;
        Pointer(w, type, new Point(x / s - w.Position.X, y / s - w.Position.Y), changed, held, m);
    }

    static async Task Haul(HeadlessWindow w, (int X, int Y) a, (int X, int Y) b, KeyModifiers m = None, PointerButtons button = PointerButtons.Left, bool drop = true)
    {
        s_time += TimeSpan.FromSeconds(1);
        Reach(w, RawPointerEventType.Move, a.X, a.Y, m: m);
        Reach(w, RawPointerEventType.Down, a.X, a.Y, button, button, m);
        for (int i = 1; i <= 8; i++) Reach(w, RawPointerEventType.Move, a.X + (b.X - a.X) * i / 8, a.Y + (b.Y - a.Y) * i / 8, PointerButtons.None, button, m);
        if (drop) Reach(w, RawPointerEventType.Up, b.X, b.Y, button, m: m);
        await Frames();
    }

    /// <summary>Puts the pointer on the pin and waits for its bar.</summary>
    static async Task<HeadlessWindow> Hover(PinWindow pin)
    {
        var r = pin.ImageBounds;
        Reach(PinWindow, RawPointerEventType.Move, r.X + r.Width / 2, r.Y + r.Height / 2);
        await WaitFor(() => Shown("OpenMSnip Pin Bar")?.Framebuffer is not null, "the bar");
        return PinBar;
    }

    static async Task Pick(string text, string? below = null)
    {
        var menu = below is null ? s_menu! : s_menu!.Below(below) ?? throw new AssertException($"there is no menu \"{below}\"");
        var item = menu.Items.FirstOrDefault(i => i.Text?.Split('\t')[0] == text);
        True(item.Click is not null, $"the menu has no \"{text}\", only {string.Join(" | ", menu.Items.Select(i => i.Text))}");
        item.Click!();
        await Frames(100);
    }

    static async Task ChooseFromMenu(string text, string? below = null)
    {
        var r = ThePin.ImageBounds;
        Reach(PinWindow, RawPointerEventType.Down, r.X + r.Width / 2, r.Y + r.Height / 2, PointerButtons.Right, PointerButtons.Right);
        Reach(PinWindow, RawPointerEventType.Up, r.X + r.Width / 2, r.Y + r.Height / 2, PointerButtons.Right);
        await Pick(text, below);
    }

    static PinWindow PinAt(int x, int y, int w = 300, int h = 200) => App.Controller.Pins.Pin(Desktop(w, h), 1, new PixelRect(x, y, w, h));
    static bool Same(Bitmap a, Bitmap b) => a.Size == b.Size && ImageActions.OpaqueBgra(a).AsSpan().SequenceEqual(ImageActions.OpaqueBgra(b));
    static PixelRect Place(HeadlessWindow w) { double s = s_platform.DefaultScale; return new((int)Math.Round(w.Position.X * s), (int)Math.Round(w.Position.Y * s), (int)Math.Round(w.ClientSize.Width * s), (int)Math.Round(w.ClientSize.Height * s)); }
    static void Close(double expected, double actual, double by = 0.005, string what = "") => True(Math.Abs(expected - actual) <= by, $"{what} {expected} != {actual}");

    static async Task PinsScenarios()
    {
        await ShelfScenarios();
        await TestAsync("ui pins: a bar with buttons appears on the pin and goes away again", () => OnDesk(async () =>
        {
            var pin = PinAt(600, 400);
            await Frames(80);
            True(Shown("OpenMSnip Pin Bar") is null, "without the pointer there is only the picture");
            var bar = await Hover(pin);
            Save(bar, "pin-bar"); Save(PinWindow, "pin-hover");
            var r = Place(bar);
            True(r.Bottom <= 400 && r.Bottom > 390 && r.Right is > 895 and < 910, $"above the pin at the right: {r}");
            foreach (var name in new[] { "Move the pin", "Draw on this pin", "Crop", "Recognize text", "Translate", "Copy", "Save", "More", "Close" }) True(Has(bar, name), name);
            // From the pin over the gap to the bar.
            Reach(PinWindow, RawPointerEventType.Leave, 700, 398); await Frames(100); Reach(bar, RawPointerEventType.Move, 700, 380); await Frames(400);
            True(Shown("OpenMSnip Pin Bar") is not null, "it stays below the pointer");
            Reach(bar, RawPointerEventType.Move, (int)(bar.Position.X + Named(bar, "Crop").GetBoundingClientRect().Center.X), 380); await Frames(550);
            Save(Window("OpenMSnip Tip"), "pin-tip"); Equal("Crop (C)", Tree(Window("OpenMSnip Tip")).OfType<TextElement>().First().Content);
            Reach(bar, RawPointerEventType.Leave, 700, 300); await Frames(400);
            True(Shown("OpenMSnip Pin Bar") is null && Shown("OpenMSnip Tip") is null, "it goes away with the pointer");
            // The margin with the light around the picture is not the pin.
            Reach(PinWindow, RawPointerEventType.Move, 590, 500); await Frames(100); True(Shown("OpenMSnip Pin Bar") is null, "beside the picture");
            await Hover(pin); pin.MoveTo(600, 5); r = Place(PinBar); True(r.Y > 205, $"below the pin at the top of the display: {r}");
            pin.Close(); True(Shown("OpenMSnip Pin Bar") is null, "without a pin there is no bar");
        }));
        await TestAsync("ui pins: every button of the bar works", () => WithSaveFolder(folder => OnDesk(async () =>
        {
            var pin = PinAt(600, 400); var picture = pin.Content.Image;
            await Push(await Hover(pin), "Copy"); await Frames(150); True(Same(picture, (await s_platform.Clipboard.GetImageAsync())!), "the picture is copied");
            await Push(await Hover(pin), "Save"); await WaitFor(() => SavedNames().Length == 1, "the file");
            await CheckSaved(Path.Combine(folder, SavedNames().Single()), picture, App.Config.ExportFormat);
            // Shift asks for a name.
            var chosen = Path.Combine(folder, "chosen.png");
            s_platform.HeadlessStorageProvider.EnqueueSaveFile(HeadlessStorageFile.FromTempPath(chosen));
            var bar = await Hover(pin); var at = Named(bar, "Save").GetBoundingClientRect().Center;
            Pointer(bar, RawPointerEventType.Move, at, m: Shift); Pointer(bar, RawPointerEventType.Down, at, PointerButtons.Left, PointerButtons.Left, Shift); Pointer(bar, RawPointerEventType.Up, at, PointerButtons.Left, m: Shift);
            await WaitFor(() => File.Exists(chosen), "the chosen file");
            await Push(await Hover(pin), "Draw on this pin"); True(pin.View.Editing && Shown("OpenMSnip Pin Bar") is null, "the tools take the place of the bar"); await Stroke(PinWindow, PhysicalKey.Escape); await Stroke(PinWindow, PhysicalKey.Escape); True(!pin.View.Editing);
            await Push(await Hover(pin), "Crop"); True(pin.View.Cropping); await Stroke(PinWindow, PhysicalKey.Escape); True(!pin.View.Cropping);
            App.Config.OcrPresentation = OcrPresentation.DualPane;
            var before = s_platform.Windows.Count; await Push(await Hover(pin), "Recognize text"); True(s_platform.Windows.Count > before, "the window with the text"); App.Config.OcrPresentation = OcrPresentation.Auto;
            await Push(await Hover(pin), "Translate"); await WaitFor(() => Shown("Picture and translation") is not null, "the window with the translation");
            await Push(await Hover(pin), "More"); True(s_menu is not null, "the menu");
            bar = await Hover(pin); await Haul(bar, ((int)bar.Position.X + 12, (int)bar.Position.Y + 18), ((int)bar.Position.X + 112, (int)bar.Position.Y + 98), Alt);
            Equal(new PixelRect(700, 480, 300, 200), pin.ImageBounds, "the handle moves the pin"); True(Place(PinBar).Right > 995, "and the bar goes with it");
            await Push(await Hover(pin), "Close"); Equal(0, App.Controller.Pins.Count);
        })));
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
            await TestAsync($"ui pins: the border resizes at {scale * 100}%, the opposite corner stays", () => OnDesk(async () =>
            {
                var start = new PixelRect(600, 400, 300, 200);
                var pin = App.Controller.Pins.Pin(Desktop(300, 200), scale, start); await Frames(80);
                await Haul(PinWindow, (899, 599), (1049, 699), drop: false);
                Equal((600, 400), (pin.ImageBounds.X, pin.ImageBounds.Y)); Close(450, pin.ImageBounds.Width, 1); Close(300, pin.ImageBounds.Height, 1); Close(1.5, pin.Zoom, 0.01);
                await WaitFor(() => PinWindow.Cursor == CursorShape.ResizeNwse, "the cursor of the corner");
                if (scale == 1) Save(PinWindow, "pin-resizing");
                Reach(PinWindow, RawPointerEventType.Up, 1049, 699, PointerButtons.Left);
                var window = Place(PinWindow); int margin = (int)MathF.Round(14 * scale); Close(600 - margin, window.X, 1); Close(450 + margin * 2, window.Width, 2);
                await Haul(PinWindow, (601, 550), (751, 560)); Close(1050, pin.ImageBounds.Right, 1); Close(300, pin.ImageBounds.Width, 1); Close(550, pin.ImageBounds.Y + pin.ImageBounds.Height / 2.0, 1); Equal(1f, pin.Zoom, "it catches at the original size");
                await Haul(PinWindow, (900, 451), (900, 401)); Close(650, pin.ImageBounds.Bottom, 1); Close(250, pin.ImageBounds.Height, 1);
                await Haul(PinWindow, (900, 500), (930, 540), Alt); Close(250, pin.ImageBounds.Height, 1, "the middle moves");
            }, scale));
        await TestAsync("ui pins: moving snaps to edges and other pins, Alt moves freely", () => OnDesk(async () =>
        {
            var other = PinAt(1000, 300); var pin = PinAt(400, 400);
            var w = s_platform.Windows.Last(x => x.Options.Title == "OpenMSnip Pin");
            await Haul(w, (450, 450), (55, 55)); Equal((0, 0), (pin.ImageBounds.X, pin.ImageBounds.Y), "corner of the display");
            await Haul(w, (50, 50), (745, 650)); Equal((1000, 600), (pin.ImageBounds.Right, pin.ImageBounds.Y), "beside the other pin");
            await Haul(w, (750, 650), (756, 653), Alt); Equal((706, 603), (pin.ImageBounds.X, pin.ImageBounds.Y), "Alt");
            other.Close();
        }));
        await TestAsync("ui pins: a pin keeps its pixels on a display with another scale", () => OnDesk(async () =>
        {
            var pin = PinAt(1500, 300); await Frames(60);
            var w = PinWindow;
            await Haul(w, (1550, 350), (2200, 450), Alt);
            Equal(new PixelRect(2150, 400, 300, 200), pin.ImageBounds); Close(1 / 1.5, pin.Zoom, 0.001);
        }, displays: [new(1, "left", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1, true), new(2, "right", new PixelRect(1920, 0, 2880, 1620), new PixelRect(1920, 0, 2880, 1560), 1.5f, false)]));
        await TestAsync("ui pins: with Ctrl the picture is dragged out as a file", () => OnDesk(async () =>
        {
            var pin = PinAt(600, 400); await Frames(60);
            await Haul(PinWindow, (700, 500), (760, 520), Ctrl); await Frames(300);
            var file = PinWindow.DragSource.Starts.Single().Data.Files.Single();
            Equal(".png", Path.GetExtension(file.Path)); True(Same(pin.Content.Image, ImageDecoder.Load(file.Path)), "the file holds the picture"); Equal(600, pin.ImageBounds.X);
        }));
        await TestAsync("ui pins: keys and the middle button", () => OnDesk(async () =>
        {
            async Task<PinWindow> Fresh() { App.Controller.Pins.CloseAll(); var p = PinAt(600, 400); await Frames(60); await Click(PinWindow, new Point(120, 100)); return p; }
            var pin = await Fresh();
            await Stroke(PinWindow, PhysicalKey.KeyE); True(pin.View.Editing, "E draws"); await Stroke(PinWindow, PhysicalKey.Escape); await Stroke(PinWindow, PhysicalKey.Escape);
            await Stroke(PinWindow, PhysicalKey.KeyC); True(pin.View.Cropping, "C crops"); await Stroke(PinWindow, PhysicalKey.Escape);
            App.Config.OcrPresentation = OcrPresentation.DualPane; int windows = s_platform.Windows.Count; await Stroke(PinWindow, PhysicalKey.KeyT); True(s_platform.Windows.Count > windows, "T reads the text"); App.Config.OcrPresentation = OcrPresentation.Auto;
            await Stroke(PinWindow, PhysicalKey.KeyY); await WaitFor(() => Shown("Picture and translation") is not null, "Y translates");
            await Stroke(PinWindow, PhysicalKey.KeyH); Equal(pin.Content.Image.Sample(0, 0), Desktop(300, 200).Sample(299, 0), "H flips"); True(Message().Contains("Flipped"));
            await Stroke(PinWindow, PhysicalKey.KeyR); Equal(200, pin.Content.Image.Width, "R rotates"); True(Message().Contains("Rotated"));
            await Stroke(PinWindow, PhysicalKey.KeyP); True(pin.ClickThrough, "P lets clicks through"); Close(0.68, pin.Opacity); Save(PinWindow, "pin-through");
            await Push(Window("OpenMSnip"), "Turn off"); True(!pin.ClickThrough, "the message has a way back"); Close(1, pin.Opacity);
            pin.SetOpacity(0.5); pin.SetClickThrough(true); Close(0.5, pin.Opacity, what: "a pale pin stays as it is"); App.Controller.Pins.DisableClickThrough(); Close(0.5, pin.Opacity); True(Message().Contains("Click through is off (1)"), Message());
            pin = await Fresh();
            await Haul(PinWindow, (700, 500), (720, 500), button: PointerButtons.Middle); Equal(1, App.Controller.Pins.Count, "a middle drag does nothing");
            await Haul(PinWindow, (700, 500), (702, 501), button: PointerButtons.Middle); Equal(0, App.Controller.Pins.Count, "a middle click closes");
        }));
        await TestAsync("ui pins: the menu", () => OnDesk(async () =>
        {
            var pins = App.Controller.Pins;
            var pin = PinAt(600, 400); await Frames(60);
            await ChooseFromMenu("50%", "Zoom"); Equal(150, pin.ImageBounds.Width); await ChooseFromMenu("Half transparent"); Close(0.55, pin.Opacity); await ChooseFromMenu("Half transparent"); Close(1, pin.Opacity);
            await ChooseFromMenu("50%", "Opacity"); await ChooseFromMenu("Original size, not transparent"); Equal(300, pin.ImageBounds.Width); Close(1, pin.Opacity);
            await ChooseFromMenu("Rotate right"); Equal(200, pin.Content.Image.Width); await ChooseFromMenu("Flip horizontally"); await ChooseFromMenu("Draw on this pin"); True(pin.View.Editing); await Stroke(PinWindow, PhysicalKey.Escape); await Stroke(PinWindow, PhysicalKey.Escape);
            await ChooseFromMenu("Crop"); True(pin.View.Cropping); await Stroke(PinWindow, PhysicalKey.Escape);
            await ChooseFromMenu("Copy the path of the picture"); await Frames(200); True(Same(pin.Content.Image, ImageDecoder.Load((await Copied())!)), "the path leads to the picture");
            await ChooseFromMenu("Read QR or bar code"); await Frames(200); True(Message().Contains("No code was found"), Message());
            await ChooseFromMenu("Click through"); True(pin.ClickThrough); pin.SetClickThrough(false);
            pins.CloseAll();
            pin = pins.Pin(QrEncoder.Draw(QrEncoder.Encode("https://example.org/hello"), 6), 1); await Frames(60);
            await ChooseFromMenu("Read QR or bar code"); await Frames(300); Equal("https://example.org/hello", await Copied()); True(Has(Window("OpenMSnip"), "Open link")); Save(Window("OpenMSnip"), "pin-code");
            pins.CloseAll();
            pin = pins.Pin(Desktop(2600, 1500), 1, new PixelRect(0, 0, 2600, 1500)); await Frames(60);
            await ChooseFromMenu("Fit to the screen"); True(pin.ImageBounds is { X: > 0, Y: > 0, Right: < 1920, Bottom: < 1040 }, pin.ImageBounds.ToString());
            var second = PinAt(100, 100); s_menu = null;
            Pointer(s_platform.Windows.Last(x => x.Options.Title == "OpenMSnip Pin"), RawPointerEventType.Down, new Point(100, 100), PointerButtons.Right, PointerButtons.Right); await Pick("Close other pins"); Equal(second, pins.All.Single());
            PinAt(100, 100); await Pick("Close all pins"); Equal(0, pins.Count);
        }));
        await TestAsync("ui pins: the light around pins can be changed and leaves the picture alone", () => OnDesk(async () =>
        {
            App.Config.PinGlow = 45;
            var image = Pixels.Render(new PixelSize(300, 200), 1, _ => { }, Color.Parse("#00aa00"));
            var pin = App.Controller.Pins.Pin(image, 1, new PixelRect(600, 400, 300, 200)); await Frames(80);
            int Light() { var f = PinWindow.Framebuffer!; int sum = 0; for (int y = 0; y < 13; y++) for (int x = 0; x < f.Width; x++) sum += f.GetRow(y)[x * 4 + 3]; return sum; }
            void Untouched() { for (int y = 14; y < 214; y += 7) for (int x = 14; x < 314; x++) Equal(new Rgb(0, 0xaa, 0), PinWindow.Framebuffer!.Sample(x, y), $"{x},{y}"); }
            int normal = Light(); Save(PinWindow, "pin-glow-45"); Untouched();
            App.Controller.Pins.SetGlow(100); await Frames(); int strong = Light(); Save(PinWindow, "pin-glow-100"); Untouched();
            App.Controller.Pins.SetGlow(0); await Frames(); Equal(0, Light(), "0 is only the picture");
            True(strong > normal * 1.3 && normal > 0, $"{normal} {strong}");
            await Turn(PinWindow, new Point(150, 100), 2, Alt); Equal(16, App.Config.PinGlow, "Alt and the wheel"); await WaitFor(() => AppConfig.Load().PinGlow == 16, "the saved setting"); Save(PinWindow, "pin-glow-wheel");
            await Turn(PinWindow, new Point(150, 100), -5, Alt); Equal(0, App.Config.PinGlow);
            await ChooseFromMenu("45%", "Glow"); Equal(45, App.Config.PinGlow);
            App.Controller.Pins.CloseAll();
            App.Controller.Pins.Pin(Pixels.Render(new PixelSize(300, 200), 1, dc => dc.FillRoundRect(new RoundRect(new Rect(0, 0, 300, 200), 30), Color.Parse("#f4d35e"))), 1, new PixelRect(600, 400, 300, 200)); await Frames(80); Save(PinWindow, "pin-glow-round");
            Equal(0, AppConfig.Parse("""{"pinGlow":-5}""").PinGlow); Equal(100, AppConfig.Parse("""{"pinGlow":500}""").PinGlow); Equal(45, AppConfig.Parse("{}").PinGlow);
            // The slider in the settings and the wheel on a pin belong together.
            SettingsView.Show(SettingsPage.Shelf); await Frames(200); var settings = Window("OpenMSnip"); Save(settings, "pin-settings");
            var track = Tree(settings).First(e => e.AriaLabel == "Glow around pins").GetBoundingClientRect(); await Click(settings, new Point(track.X + track.Width * 0.8f, track.Center.Y)); True(App.Config.PinGlow is > 70 and < 90, $"the slider: {App.Config.PinGlow}");
            App.Controller.Pins.SetGlow(45); await Frames(); True(Tree(settings).OfType<TextElement>().Any(t => t.Content == "45%"), "the page shows the new value");
        }));
        await TestAsync("ui pins: marks on a pin can be changed later", () => OnDesk(async () =>
        {
            var pin = PinAt(600, 300); var picture = pin.Content.Image; await Frames(60);
            await Click(PinWindow, new Point(40, 40));
            await Stroke(PinWindow, PhysicalKey.KeyE); await Haul(PinWindow, (640, 330), (720, 380)); await Frames(60);
            Save(PinTools, "pin-editor-tools"); Save(PinWindow, "pin-editor");
            await Push(PinTools, "Done"); var drawn = pin.Content.Image; True(!Same(picture, drawn), "the drawing is in the picture");
            await Stroke(PinWindow, PhysicalKey.KeyE); Equal(1, pin.View.Ink!.Items.Count); True(Same(drawn, pin.Content.Image));
            await Stroke(PinWindow, PhysicalKey.KeyZ, Ctrl); Equal(0, pin.View.Ink!.Items.Count, "the history is still there"); await Stroke(PinWindow, PhysicalKey.Enter); True(Same(picture, pin.Content.Image), "without marks it is the picture from before");
            await Stroke(PinWindow, PhysicalKey.KeyE); await Stroke(PinWindow, PhysicalKey.KeyY, Ctrl); await Stroke(PinWindow, PhysicalKey.Enter); True(Same(drawn, pin.Content.Image), "and back again");
            await Stroke(PinWindow, PhysicalKey.KeyE); await Stroke(PinWindow, PhysicalKey.KeyZ, Ctrl); await Push(PinTools, "Discard changes"); True(Same(drawn, pin.Content.Image), "given up");
            await Stroke(PinWindow, PhysicalKey.KeyR); await Stroke(PinWindow, PhysicalKey.KeyE); Equal(0, pin.View.Ink!.Items.Count, "after rotating the marks belong to the picture"); await Stroke(PinWindow, PhysicalKey.Escape); await Stroke(PinWindow, PhysicalKey.Escape);
            // The letters that the buttons name choose the tools, as in a capture.
            await Stroke(PinWindow, PhysicalKey.KeyE);
            foreach (var (action, plain, shifted) in new[] { (CanvasAction.Rect, ToolKind.Rect, ToolKind.Ellipse), (CanvasAction.Arrow, ToolKind.Arrow, ToolKind.Line), (CanvasAction.Pen, ToolKind.Pen, ToolKind.Highlighter), (CanvasAction.Mosaic, ToolKind.Mosaic, ToolKind.Blur), (CanvasAction.Text, ToolKind.Text, ToolKind.Text), (CanvasAction.Step, ToolKind.Step, ToolKind.Step), (CanvasAction.Eraser, ToolKind.Eraser, ToolKind.Eraser) })
                foreach (var (m, tool) in new[] { (None, plain), (Shift, shifted) })
                {
                    if (pin.View.Ink!.Tool == tool) pin.View.Ink.ToggleTool(tool);
                    await Stroke(PinWindow, (PhysicalKey)((int)PhysicalKey.KeyA + char.ToUpperInvariant(CanvasKeys.Key(App.Config.CanvasKeyOverrides, action)) - 'A'), m); Equal(tool, pin.View.Ink!.Tool, $"{action} {m}");
                }
        }));
        await TestAsync("ui pins: the drawing tools stand beside the pin and can be moved", () => OnDesk(async () =>
        {
            async Task<PixelRect> Tools(PinWindow pin) { pin.View.BeginEdit(); await Frames(200); var r = Place(PinTools); True(r is { X: >= -8, Y: >= -8, Right: <= 1928, Bottom: <= 1048 }, $"on the display: {r}"); return r; }
            var below = await Tools(PinAt(600, 300)); True(below.Y is >= 500 - 8 and < 520, $"below: {below}"); App.Controller.Pins.CloseAll(); True(Shown("OpenMSnip Pin Tools") is null, "the tools close with the pin");
            var above = await Tools(PinAt(600, 830)); True(above.Bottom is <= 830 + 8 and > 800, $"above: {above}"); Save(PinTools, "pin-tools-above"); App.Controller.Pins.CloseAll();
            var pin = PinAt(0, 0, 1920, 1040); var inside = await Tools(pin); True(inside.Bottom > 900, $"inside: {inside}");
            var grip = Named(PinTools, "Move the toolbar").GetBoundingClientRect().Center; int x = inside.X + (int)grip.X, y = inside.Y + (int)grip.Y;
            await Haul(PinTools, (x, y), (x - 200, y - 300)); var moved = Place(PinTools); Equal((inside.X - 200, inside.Y - 300), (moved.X, moved.Y));
        }));
        await TestAsync("ui pins: private data on a pin is covered in one step", () => OnDesk(async () =>
        {
            foreach (var tool in new[] { ToolKind.Mosaic, ToolKind.Blur })
            {
                var pin = App.Controller.Pins.Pin(Pixels.Render(new PixelSize(700, 160), 1, dc =>
                {
                    TextRendering.Layout("Contact: maria.example@example.com", 20, Color.Black).Paint(dc, new Point(20, 30));
                    TextRendering.Layout("Nothing private in this line", 20, Color.Black).Paint(dc, new Point(20, 90));
                }, Color.White), 1, new PixelRect(500, 300, 700, 160));
                var picture = pin.Content.Image; await Frames(60);
                pin.View.BeginEdit(); await Frames(); pin.View.Ink!.ToggleTool(tool); await Frames(100);
                await Push(PinTools, "Covers e-mail addresses"); await WaitFor(() => pin.View.Ink!.Items.Count > 0, "the covers", 20); True(pin.View.Ink!.Items.All(i => i.Tool == tool), tool.ToString());
                await Stroke(PinWindow, PhysicalKey.Enter); Save(PinWindow, $"pin-private-{tool}");
                var (before, after) = (ImageActions.OpaqueBgra(picture), ImageActions.OpaqueBgra(pin.Content.Image)); int half = 80 * 700 * 4;
                True(!before.AsSpan(0, half).SequenceEqual(after.AsSpan(0, half)), "the address is covered"); True(before.AsSpan(half).SequenceEqual(after.AsSpan(half)), "the other line is not");
                App.Controller.Pins.CloseAll();
            }
        }));
        await TestAsync("ui pins: cropping keeps the part at its place", () => OnDesk(async () =>
        {
            var pin = PinAt(600, 400); var picture = pin.Content.Image; await Frames(60);
            await Click(PinWindow, new Point(40, 40)); await Stroke(PinWindow, PhysicalKey.KeyC); await Frames(100); Save(PinWindow, "pin-crop"); Save(PinTools, "pin-crop-bar");
            await Stroke(PinWindow, PhysicalKey.Escape); True(ReferenceEquals(picture, pin.Content.Image) && !pin.View.Cropping && Shown("OpenMSnip Pin Tools") is null, "Esc leaves everything as it was");
            await Stroke(PinWindow, PhysicalKey.KeyC); await Stroke(PinWindow, PhysicalKey.Enter);
            Equal(new PixelRect(620, 420, 260, 160), pin.ImageBounds); True(Same(picture.Crop(new PixelRect(20, 20, 260, 160)), pin.Content.Image), "a tenth of the height is cut off on every side");
            await Stroke(PinWindow, PhysicalKey.KeyC); await Haul(PinWindow, (632, 422), (640, 426), drop: true); await Stroke(PinWindow, PhysicalKey.Escape);
            pin.SetZoom(2); var at = pin.ImageBounds; await Stroke(PinWindow, PhysicalKey.KeyC); await Push(PinTools, "Crop"); Equal((at.X + 32, at.Y + 32, 228, 128), (pin.ImageBounds.X, pin.ImageBounds.Y, pin.Content.Image.Width, pin.Content.Image.Height), "with zoom");
        }));
        await TestAsync("ui pins: text on a pin can be selected", () => OnDesk(async () =>
        {
            var pin = App.Controller.Pins.Pin(Article(), 1, new PixelRect(200, 200, 620, 300)); await Frames(60);
            Reach(PinWindow, RawPointerEventType.Move, 300, 480); await WaitFor(() => pin.View.HasText, "the text", 20); await Frames();
            await Haul(PinWindow, (226, 234), (500, 234)); Save(PinWindow, "pin-text"); Equal((200, 200), (pin.ImageBounds.X, pin.ImageBounds.Y), "the pin stays");
            await Stroke(PinWindow, PhysicalKey.KeyC, Ctrl); Equal("Release notes for March", await Copied());
            await Stroke(PinWindow, PhysicalKey.Escape); Equal(1, App.Controller.Pins.Count, "Esc only ends the selection");
            await Stroke(PinWindow, PhysicalKey.KeyC, Ctrl); await Frames(150); True(Same(pin.Content.Image, (await s_platform.Clipboard.GetImageAsync())!), "without a selection the picture is copied");
            await Stroke(PinWindow, PhysicalKey.KeyA, Ctrl); await ChooseFromMenu("Copy", "Text in the picture"); True((await Copied())!.Contains("Download now"), "everything is selected");
            await Stroke(PinWindow, PhysicalKey.Escape);
            await ChooseFromMenu("Show where text is", "Text in the picture"); Save(PinWindow, "pin-text-places"); True(!Same(pin.Content.Image, PinWindow.Framebuffer!.Crop(new PixelRect(14, 14, 620, 300))), "the places are marked");
            await ChooseFromMenu("Show where text is", "Text in the picture"); Reach(PinWindow, RawPointerEventType.Leave, 100, 100); await Frames(100); True(Same(pin.Content.Image, PinWindow.Framebuffer!.Crop(new PixelRect(14, 14, 620, 300))), "the picture is untouched again");
            await s_platform.Clipboard.SetTextAsync("before"); await Stroke(PinWindow, PhysicalKey.KeyC, Ctrl); await Frames(150); True(Same(pin.Content.Image, (await s_platform.Clipboard.GetImageAsync())!), "the keys still reach the pin when the text layer is gone");
            await Haul(PinWindow, (300, 234), (400, 334), Alt); Equal((300, 300), (pin.ImageBounds.X, pin.ImageBounds.Y), "Alt moves the pin at its text");
            // Vietnamese numbers have a comma, which a style sheet does not understand.
            var culture = System.Globalization.CultureInfo.CurrentCulture; System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
            try
            {
                pin.MoveTo(100, 100); pin.SetZoom(1.37f); var r = pin.ImageBounds; int At(int v) => (int)(v * 1.37f); await Frames(100);
                await Haul(PinWindow, (r.X + At(26), r.Y + At(34)), (r.X + At(300), r.Y + At(34))); await Stroke(PinWindow, PhysicalKey.KeyC, Ctrl); Equal("Release notes for March", await Copied(), "the text lies on the picture at 137%");
            }
            finally { System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture; }
        }));
        await TestAsync("ui pins: new pins stand one beside the other, and the oldest one makes room", () => OnDesk(async () =>
        {
            var pins = App.Controller.Pins;
            for (int i = 0; i < 7; i++) pins.Pin(Desktop(300, 200), 1);
            var first = pins.All[0].ImageBounds; Equal((810, 420), (first.X, first.Y), "in the middle of the display");
            Equal((first.X + 22, first.Y + 22), (pins.All[1].ImageBounds.X, pins.All[1].ImageBounds.Y)); Equal(first, pins.All[6].ImageBounds, "the seventh starts again");
            var oldest = pins.All[0]; for (int i = pins.Count; i < PinManager.MaxPins; i++) pins.Pin(Desktop(300, 200), 1);
            True(pins.All.Contains(oldest)); pins.Pin(Desktop(300, 200), 1); Equal(PinManager.MaxPins, pins.Count); True(!pins.All.Contains(oldest)); await Frames(80); True(Message().Contains("The oldest one was closed"), Message()); Save(Window("OpenMSnip"), "pin-limit");
            pins.ToggleAll(); await Frames(80); True(pins.Hidden && Message().Contains("Pins are hidden (20)"), Message()); True(Shown("OpenMSnip Pin") is null); await Push(Window("OpenMSnip"), "Show"); True(!pins.Hidden && Message().Contains("Pins are shown (20)"), Message());
            pins.CloseAll(); pins.ToggleAll(); await Frames(80); True(Message().Contains("There are no pins"), Message());
            // Larger than the display: it is made to fit.
            var large = pins.Pin(Desktop(2600, 1500), 1); True(large.ImageBounds is { X: >= 0, Y: >= 0, Right: <= 1920, Bottom: <= 1040 }, large.ImageBounds.ToString());
        }));
        await TestAsync("ui pins: text and code become notes", () => OnDesk(async () =>
        {
            var pins = App.Controller.Pins;
            pins.PinText("Buy milk\nCall the office at three"); await Frames(80); Save(PinWindow, "pin-note"); pins.CloseAll();
            pins.PinText("public static int Add(int a, int b)\n{\n    return a + b;\n}"); await Frames(80); Save(PinWindow, "pin-code-note"); pins.CloseAll();
            pins.PinText(string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Line {i}"))); await Frames(80); Save(PinWindow, "pin-long-note"); True(ThePin.ImageBounds.Height <= 640, ThePin.ImageBounds.ToString());
            await Click(PinWindow, new Point(200, 30)); await Stroke(PinWindow, PhysicalKey.KeyC, Ctrl); True((await Copied())!.EndsWith("Line 60"), "all of the text is copied");
            foreach (var code in new[] { "{ \"a\": 1 }", "var x = list.Where(i => i > 3);", "Error: file not found", "https://example.org" }) True(NoteCard.LooksLikeCode(code), code);
            foreach (var text in new[] { "Buy milk", "Meeting (Monday), room 3; bring the list", "" }) True(!NoteCard.LooksLikeCode(text), text);
        }));
        await TestAsync("ui pins: the button pins every kind of picture, and says above the toolbar when there is none", () => WithProgram((program, _) => OnDesk(async () =>
        {
            var raw = program.Raw; var pins = App.Controller.Pins; using var picture = Article();
            async Task Pinned(string what, int width, int height)
            {
                await WaitFor(() => pins.Count == 0, "no pin"); App.Controller.Run(GlobalAction.Pin); await WaitFor(() => pins.Count == 1, what);
                Equal((width, height), (ThePin.Content.Image.Width, ThePin.Content.Image.Height), what);
            }
            await s_platform.Clipboard.ClearAsync(); True(await s_platform.Clipboard.GetImageAsync() is null, "nothing is left from another test");
            raw.Write(50, (raw.Format("PNG"), PngCodec.Encode(picture))); await Pinned("only a PNG file", picture.Width, picture.Height); Equal(picture.Sample(5, 5), ThePin.Content.Image.Sample(5, 5)); pins.CloseAll();
            // Two colors, 3 x 2 points, the bottom row first: a scanner or an old program.
            byte[] few = [40, 0, 0, 0, 3, 0, 0, 0, 2, 0, 0, 0, 1, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, /* red, blue */ 0, 0, 255, 0, 255, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0];
            raw.Write(50, (FakeClipboard.Picture, few)); await Pinned("a picture with a table of colors", 3, 2);
            Equal(new Rgb(0, 0, 255), ThePin.Content.Image.Sample(0, 0)); Equal(new Rgb(255, 0, 0), ThePin.Content.Image.Sample(2, 1)); pins.CloseAll();

            App.Config.ToolbarHintSeen = true; Win32.SimulatedCursor = new POINT { X = 960, Y = 960 }; MainBar.Open(activate: false); await Frames(150);
            foreach (byte[] broken in (byte[][])[[], few[..30], few[..50]])
            {
                raw.Write(50, (FakeClipboard.Picture, broken)); App.Controller.Run(GlobalAction.Pin); await Says("There is nothing to pin"); Equal(0, pins.Count);
                PixelRect message = Toast.Bounds, toolbar = Place(StartBar); True(message.Bottom <= toolbar.Y && message.Bottom > toolbar.Y - 30, $"{message} above {toolbar}"); Toast.Close();
            }
            MainBar.CloseWindow(); await Frames(); Toast.Show("Something was said before"); await Frames(); var before = Toast.Bounds;
            MainBar.Open(activate: false); await Frames(150); True(Toast.Bounds.Bottom <= Place(StartBar).Y && before.Bottom > Place(StartBar).Y, "the message makes room for the toolbar"); Toast.Close();
        })));
        await TestAsync("ui pins: a pinned animation is copied as the file", () => OnDesk(async () =>
        {
            var path = Path.Combine(Directory.CreateDirectory(AppConfig.Directory).FullName, "moving.gif");
            using (var file = File.Create(path)) using (var gif = new GifEncoder(file, 64, 48))
            {
                for (int i = 0; i < 3; i++) { var frame = new uint[64 * 48]; frame.AsSpan().Fill(0xFF000000u | 0x50u << i * 8); gif.Add(frame, 10); }
                gif.Finish();
            }
            True(await ImageActions.CopyFilesAsync([path])); True(await App.Controller.Pins.PinClipboardAsync()); Equal(64, ThePin.Content.Image.Width);
            await s_platform.Clipboard.SetTextAsync("something else"); await Click(PinWindow, new Point(30, 30)); await Stroke(PinWindow, PhysicalKey.KeyC, Ctrl); await Frames(150);
            Equal(path, (await s_platform.Clipboard.GetFilesAsync()).Single().Path); True(Message().Contains("Copied the file"), Message());
            await Stroke(PinWindow, PhysicalKey.KeyR); await Stroke(PinWindow, PhysicalKey.KeyC, Ctrl); await Frames(150); Equal(48, (await s_platform.Clipboard.GetImageAsync())!.Width, "after a change only the picture is left");
        }));
    }
}
