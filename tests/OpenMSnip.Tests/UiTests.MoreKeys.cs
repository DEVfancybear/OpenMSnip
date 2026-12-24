using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Pictures;
using OpenMSnip.Recording;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Keys that were given to another command, and the second key for the same thing.</summary>
public static partial class UiTests
{
    static async Task MoreKeyScenarios()
    {
        await TestAsync("ui keys: every key that the settings accept runs the command it was given to", async () =>
        {
            var usable = Enum.GetValues<PhysicalKey>().Where(k => CanvasKeys.CharOf(k) is not null).Distinct().ToList();
            Equal(32, usable.Count);
            var custom = App.Config.CanvasKeyOverrides;
            try
            {
                foreach (var key in usable)
                {
                    custom.Clear(); CanvasKeys.Bind(custom, CanvasAction.Pin, CanvasKeys.CharOf(key)!.Value);
                    Equal(CaptureAction.Pin, (await After(w => Stroke(w, key)))?.Action, $"{key} with a region");
                    if (CanvasKeys.CharOf(key) is >= 'a' and <= 'z') continue;
                    // In a capture for one purpose the commands that look and measure are left.
                    custom.Clear(); CanvasKeys.Bind(custom, CanvasAction.Cancel, CanvasKeys.CharOf(key)!.Value);
                    var (w, _) = await OpenCapture(CaptureAction.Ocr); await Stroke(w, key); True(!CaptureSession.IsActive, $"{key} leaves a capture for one purpose"); CaptureSession.CancelCurrent();
                    // Drawing tools are chosen in another way than commands.
                    custom.Clear(); CanvasKeys.Bind(custom, CanvasAction.Step, CanvasKeys.CharOf(key)!.Value);
                    Equal(ToolKind.Step, (await After(async w => { await Stroke(w, key); await Drag(w, new Point(250, 200), new Point(350, 260)); await Stroke(w, PhysicalKey.Enter); }))?.Items.SingleOrDefault()?.Tool, $"{key} as a tool");
                }
            }
            finally { custom.Clear(); CaptureSession.CancelCurrent(); }
        });

        await TestAsync("ui keys: magnifier and tips have a sign of their own as long as nothing else has it", async () =>
        {
            await After(async w =>
            {
                Pointer(w, RawPointerEventType.Move, new Point(900, 400)); await Frames(500);
                foreach (var key in new[] { PhysicalKey.Backquote, PhysicalKey.Slash })
                {
                    var before = Picture(w); await Stroke(w, key); True(!before.AsSpan().SequenceEqual(Picture(w)), $"{key} changes the picture"); await Stroke(w, key); await WaitFor(() => before.AsSpan().SequenceEqual(Picture(w)), $"{key} to put it back");
                }
            }, select: false);
        });

        await TestAsync("ui keys: a pin obeys the number pad too and saves with Ctrl+S", () => WithSaveFolder(folder => OnDesk(async () =>
        {
            var pin = PinAt(600, 400); await Frames(60); await Click(PinWindow, new Point(120, 100));
            await Stroke(PinWindow, PhysicalKey.NumpadAdd); Near(1.1f, pin.Zoom, "+"); await Stroke(PinWindow, PhysicalKey.NumpadAdd); await Stroke(PinWindow, PhysicalKey.NumpadSubtract); Near(1.1f, pin.Zoom, "-"); await Stroke(PinWindow, PhysicalKey.Numpad0); Near(1, pin.Zoom, "0");
            await Stroke(PinWindow, PhysicalKey.Equal, Shift); Near(1.1f, pin.Zoom, "Shift and the key with the plus"); await Stroke(PinWindow, PhysicalKey.Digit1); Near(1, pin.Zoom, "1");
            await Stroke(PinWindow, PhysicalKey.KeyS, Ctrl); await WaitFor(() => SavedNames().Length == 1, "the file of Ctrl+S"); await CheckSaved(Path.Combine(folder, SavedNames().Single()), pin.Content.Image, App.Config.ExportFormat);
            var chosen = Path.Combine(folder, "chosen.png"); s_platform.HeadlessStorageProvider.EnqueueSaveFile(HeadlessStorageFile.FromTempPath(chosen));
            await Stroke(PinWindow, PhysicalKey.KeyS, Ctrl | Shift); await WaitFor(() => File.Exists(chosen), "the file of Ctrl+Shift+S");
            // Every letter of the drawing tools, the background of texts, and the number pad for "Done".
            var picture = pin.Content.Image;
            foreach (var (key, m) in new[] { (PhysicalKey.KeyR, None), (PhysicalKey.KeyR, Shift), (PhysicalKey.KeyA, None), (PhysicalKey.KeyA, Shift), (PhysicalKey.KeyD, None), (PhysicalKey.KeyD, Shift), (PhysicalKey.KeyN, None), (PhysicalKey.KeyM, None), (PhysicalKey.KeyM, Shift) })
            {
                await Stroke(PinWindow, PhysicalKey.KeyE); True(pin.View.Editing);
                // The tool of the last time is there again, and its own key would put it away.
                await Stroke(PinWindow, PhysicalKey.Digit0); await Stroke(PinWindow, key, m); await Drag(PinWindow, new Point(90, 90), new Point(180, 150)); await Stroke(PinWindow, PhysicalKey.NumpadEnter);
                True(!pin.View.Editing && !ReferenceEquals(picture, pin.Content.Image), $"{m}+{key} draws"); picture = pin.Content.Image;
            }
            await Stroke(PinWindow, PhysicalKey.KeyE); var ink = pin.View.Ink!; bool capsule = ink.ShownStyle.TextCapsule; await Stroke(PinWindow, PhysicalKey.KeyB, Ctrl); Equal(!capsule, ink.ShownStyle.TextCapsule, "Ctrl+B"); await Stroke(PinWindow, PhysicalKey.KeyK); Equal(capsule, ink.ShownStyle.TextCapsule, "K");
        })));

        await TestAsync("ui keys: the background of a text changes with the keys that its button names, also in the picture editor", async () =>
        {
            using var picture = Desktop(1600, 1200); var t = await OpenEditor(picture); bool capsule = App.Config.TextCapsule;
            async Task<bool> Typed(int y, params (PhysicalKey, KeyModifiers)[] keys)
            {
                await Stroke(t.Window, PhysicalKey.Digit1); await Stroke(t.Window, PhysicalKey.KeyW); True(Has(t.Window, "Text background (K)"), "the button names the key");
                foreach (var (key, m) in keys) await Stroke(t.Window, key, m);
                await Click(t.Window, t.At(300, y)); await Frames(80); t.Window.TypeText("abc"); await Frames(); await Stroke(t.Window, PhysicalKey.Enter); await t.Finish(); return t.Results[0]!.Marks[^1].Style.TextCapsule;
            }
            Equal(capsule, await Typed(200)); Equal(!capsule, await Typed(400, (PhysicalKey.KeyK, None)), "K"); Equal(capsule, await Typed(600, (PhysicalKey.KeyB, Ctrl)), "Ctrl+B"); CloseAll();
        });

        await TestAsync("ui keys: the recording editor and the drawing layer know both ways to undo, split and remove", () => WithRecorder(async _ =>
        {
            var w = await Opened(() => ClipEditor.Show(ThreeColors()));
            await Stroke(w, PhysicalKey.Space); await Click(w, At(w, 0.35f)); await Stroke(w, PhysicalKey.KeyB, Ctrl); True(HasText(w, "2 parts"), "Ctrl+B splits");
            await Stroke(w, PhysicalKey.Backspace); True(!HasText(w, "parts"), "Backspace removes"); await Stroke(w, PhysicalKey.KeyZ, Ctrl); True(HasText(w, "2 parts"), "Ctrl+Z"); await Stroke(w, PhysicalKey.KeyY, Ctrl); True(!HasText(w, "parts"), "Ctrl+Y");
            await s_platform.Clipboard.SetFilesAsync([]); await Stroke(w, PhysicalKey.NumpadEnter); await WaitFor(() => s_platform.HeadlessClipboard.Files.Count == 1, "the copied file", 20); await Frames(200);
            await Stroke(w, PhysicalKey.Escape); True(w.IsClosed, "Esc closes after copying");

            var session = await Recorded(_ => { }); await Push(BarWindow, "Draw on the screen"); var (ink, view) = (InkWindow, session.Ink!); await Frames(150);
            bool fades = view.Fades; await Stroke(ink, PhysicalKey.KeyF); Equal(!fades, view.Fades, "F"); view.Fades = false;
            await Stroke(ink, PhysicalKey.Digit1); await Drag(ink, new Point(60, 60), new Point(200, 160)); Equal(1, view.Marks.Count); await Stroke(ink, PhysicalKey.KeyZ, Ctrl); Equal(0, view.Marks.Count); await Stroke(ink, PhysicalKey.KeyY, Ctrl); Equal(1, view.Marks.Count, "Ctrl+Y");
            await s_platform.Clipboard.SetFilesAsync([]); await Stroke(ink, PhysicalKey.Enter); await WaitFor(() => !RecordingSession.IsActive, "Enter while drawing ends the recording", 20);
        }, RecordingFormat.Gif));

        await TestAsync("ui keys: the viewer reads, pages, zooms and closes", async () =>
        {
            using var picture = Desktop(1600, 1200);
            var t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(picture))]); var (w, stage) = (t.Window, t.View.Stage); float fit = stage.Zoom;
            await Stroke(w, PhysicalKey.NumpadAdd); T.Near(fit * 1.25, stage.Zoom, 0.001); await Stroke(w, PhysicalKey.NumpadSubtract); T.Near(fit, stage.Zoom, 0.001); await Stroke(w, PhysicalKey.Equal, Ctrl | Shift); T.Near(fit * 1.25, stage.Zoom, 0.001); await Stroke(w, PhysicalKey.Numpad1); Equal(1f, stage.Zoom);
            await Stroke(w, PhysicalKey.Home); await Stroke(w, PhysicalKey.PageDown); T.Near(420, stage.Scroll.Y, 1); await Stroke(w, PhysicalKey.PageUp); T.Near(0, stage.Scroll.Y, 1); await Stroke(w, PhysicalKey.ArrowRight); True(stage.Scroll.X > 0, "the arrows scroll one picture"); await Stroke(w, PhysicalKey.ArrowLeft); T.Near(0, stage.Scroll.X, 1); await Stroke(w, PhysicalKey.Numpad0); T.Near(fit, stage.Zoom, 0.001);
            await Stroke(w, PhysicalKey.KeyW, Ctrl); True(w.IsClosed, "Ctrl+W");
            using var text = Article(); App.Config.OcrPresentation = OcrPresentation.DualPane;
            try
            {
                t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(text))]); int windows = s_platform.Windows.Count; await Stroke(t.Window, PhysicalKey.KeyO); await WaitFor(() => s_platform.Windows.Count > windows, "O reads the text");
                using var clear = Pixels.Render(new PixelSize(400, 240), 1, dc => dc.FillRect(new Rect(0, 0, 100, 100), Color.Black)); t = await OpenViewer([new PictureItem("b", () => Task.FromResult<Bitmap?>(clear))]);
                var plain = Picture(t.Window); await Stroke(t.Window, PhysicalKey.KeyT); True(!plain.AsSpan().SequenceEqual(Picture(t.Window)), "T changes the ground"); await Stroke(t.Window, PhysicalKey.KeyT); True(plain.AsSpan().SequenceEqual(Picture(t.Window)), "and back");
                await Stroke(t.Window, PhysicalKey.Space); True(t.Window.IsClosed, "Space closes");
            }
            finally { App.Config.OcrPresentation = OcrPresentation.Auto; CloseAll(); }
        });

        await TestAsync("ui keys: letters grow with Ctrl and the plus of both places, text gets its background with Ctrl+B", () => WithTextSettings(async () =>
        {
            OcrView.Show(Article()); await WaitFor(() => WindowWith("Copy the marked text") is not null, "the window"); var w = WindowWith("Copy the marked text")!; float size = App.Config.TextWindowFontSize;
            await Stroke(w, PhysicalKey.Equal, Ctrl | Shift); Equal(size + 1, App.Config.TextWindowFontSize); await Stroke(w, PhysicalKey.NumpadAdd, Ctrl); Equal(size + 2, App.Config.TextWindowFontSize); await Stroke(w, PhysicalKey.NumpadSubtract, Ctrl); Equal(size + 1, App.Config.TextWindowFontSize); await Stroke(w, PhysicalKey.Numpad0, Ctrl); Equal(AppConfig.DefaultTextWindowFontSize, App.Config.TextWindowFontSize); CloseAll();
            bool capsule = App.Config.TextCapsule;
            var typed = (await After(async c => { await Stroke(c, PhysicalKey.KeyW); await Click(c, new Point(250, 200)); await Frames(80); c.TypeText("abc"); await Frames(); await Stroke(c, PhysicalKey.KeyB, Ctrl); Equal(!capsule, App.Config.TextCapsule); await Stroke(c, PhysicalKey.KeyB, Ctrl); await Stroke(c, PhysicalKey.NumpadEnter); await Stroke(c, PhysicalKey.Enter); }))!;
            Equal(("abc", capsule), (typed.Items.Single().Text, App.Config.TextCapsule));
        }));

        await TestAsync("ui keys: Esc closes the history and the tips, also after a click", () => WithHistory(3, async () =>
        {
            var w = await Opened(OpenMSnip.Shelf.HistoryView.Show); await Frames(500); await Stroke(w, PhysicalKey.Escape); True(w.IsClosed, "at once");
            w = await Opened(OpenMSnip.Shelf.HistoryView.Show); await Frames(500); var card = Named(w, OpenMSnip.Shelf.Library.History.Items[0].Name).GetBoundingClientRect().Center;
            Pointer(w, RawPointerEventType.Move, card); await Frames(100); Save(w, "keys-history"); await Push(w, "Delete"); await Frames(300); await Stroke(w, PhysicalKey.Escape); True(w.IsClosed, "after a click on a button that is gone");
            w = await Opened(OpenMSnip.Shelf.HistoryView.Show); await Frames(500); await Click(w, new Point(60, 60)); await Stroke(w, PhysicalKey.Escape); True(w.IsClosed, "after a click on a picture");
            var tips = await Opened(OpenMSnip.Settings.TipsView.Show); await Frames(300); Save(tips, "keys-tips"); await Stroke(tips, PhysicalKey.Escape); True(tips.IsClosed, "the tips");
        }));

        await TestAsync("ui keys: the toolbar goes backwards with Shift+Tab and round the end, and Space presses", () => OnDesk(async () =>
        {
            var run = new List<GlobalAction>(); AppController.Started = run.Add; App.Config.ToolbarHintSeen = true;
            try
            {
                var bar = await Opened(AppController.ShowHome);
                await Stroke(bar, PhysicalKey.Tab); await Stroke(bar, PhysicalKey.Tab); await Stroke(bar, PhysicalKey.Tab, Shift); await Stroke(bar, PhysicalKey.Space); await WaitFor(() => run.Count > 0, "the first button", 3); Equal(GlobalAction.Capture, run.Single());
                await Stroke(bar, PhysicalKey.Tab, Shift); var buttons = Tree(bar).Where(e => e.HasClass("mb-button")).ToList(); True(buttons.Count > 8 && buttons.Single(b => b.HasClass("chosen")) == buttons[^1], "from the first to the last");
                await Stroke(bar, PhysicalKey.ArrowRight); True(buttons[0].HasClass("chosen"), "and from the last to the first");
            }
            finally { AppController.Started = null; CloseAll(); }
        }));
    }
}
