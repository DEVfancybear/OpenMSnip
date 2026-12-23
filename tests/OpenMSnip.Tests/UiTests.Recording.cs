using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using OpenMSnip.Shelf;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of recordings and the clip editor. The recorded picture and the loudspeaker are simulated.</summary>
public static partial class UiTests
{
    static readonly PixelRect s_recorded = new(100, 100, 640, 360);

    static HeadlessWindow? Titled(string title) => ((DesktopApplicationLifetime)Application.Current!.Lifetime!).Windows.FirstOrDefault(w => !w.IsClosed && w.Title == title)?.Host?.Window as HeadlessWindow;
    static HeadlessWindow Found(string title) => Titled(title) ?? throw new AssertException($"\"{title}\" is not open");
    static HeadlessWindow SetupWindow => Titled("OpenMSnip Recording Region") ?? throw new AssertException("the region is not open");
    static HeadlessWindow BarWindow => Titled("OpenMSnip Recording Controls") ?? throw new AssertException("the bar is not open");
    static HeadlessWindow InkWindow => Titled("OpenMSnip Drawing") ?? throw new AssertException("the drawing window is not open");

    /// <summary>A moving box, as in the clips of the other tests.</summary>
    static void Scenery(PixelRect region, Span<uint> pixels, long time)
    {
        pixels.Fill(0xFF2060C0);
        int x = (int)(time / 10 % (region.Width - 40));
        for (int y = 20; y < 60; y++) pixels.Slice(y * region.Width + x, 40).Fill(0xFFE02020);
    }

    /// <summary>Each test gets its own settings and its own folders, and leaves nothing open.</summary>
    static Task WithRecorder(Func<string, Task> body, RecordingFormat format = RecordingFormat.Mp4, bool countdown = false) => WithSaveFolder(async folder =>
    {
        var config = App.Config;
        var saved = (config.Recording, config.RecordInteractionHud, config.AutoAddToShelf, FrameSpool.Folder);
        (config.Recording, config.RecordingFormat, config.RecordInteractionHud, config.FilenameTemplate) = (new RecordingOptions { Countdown = countdown }, format, false, "clip");
        FrameSpool.Folder = Path.Combine(AppConfig.Directory, "recordings-" + Guid.NewGuid().ToString("N")[..8]);
        ScreenRecorder.Simulated = Scenery;
        ClipEditor.OpenSound = source => new Speaker(source);
        try { await body(folder); }
        finally
        {
            RecordingSession.CancelCurrent();
            CloseAll();
            await WaitFor(() => !RecordingSession.IsActive, "the end");
            await Frames(300);
            RecordingSession.Leave();
            ScreenRecorder.Simulated = null;
            (config.Recording, config.RecordInteractionHud, config.AutoAddToShelf, FrameSpool.Folder) = saved;
        }
    });

    sealed class Speaker : IDisposable
    {
        public static Speaker? Last;
        public static int Playing;
        readonly AudioPlayback.Source _source;
        public Speaker(AudioPlayback.Source source) { _source = source; Last = this; Playing++; }
        public short[] Next() { var samples = new short[ClipSound.Chunk * 2]; _source(samples); return samples; }
        public void Dispose() => Playing--;
    }

    /// <summary>A session that is already recording.</summary>
    static async Task<RecordingSession> Recorded(Action<Clip>? edit = null)
    {
        var session = new RecordingSession(s_screen, s_recorded, edit ?? (clip => ClipEditor.Show(clip)));
        session.Start();
        await WaitFor(() => session.State == RecordingState.Recording, "the recording");
        return session;
    }

    /// <summary>Three seconds with one color for each second, and a tone when wanted.</summary>
    static Clip ThreeColors(bool sound = false)
    {
        var spool = new FrameSpool(320, 200);
        foreach (var (i, color) in ((uint[])[0xFFE02020, 0xFF20A040, 0xFF2050C0]).Index())
        {
            var p = new uint[320 * 200];
            Array.Fill(p, color);
            for (int f = 0; f < 10; f++) { p[f] = 0xFFFFFFFF; spool.Add(p, i * 1000 + f * 100); }
        }
        spool.Finish(3000);
        if (!sound) return new Clip(spool, []);
        var track = new AudioTrack();
        for (int i = 0; i < 150; i++) track.Add([.. Enumerable.Range(0, 1920).Select(k => MathF.Sin((i * 960 + k / 2) * 0.06f) * 0.3f)], 2, 48000, i * 20);
        return new Clip(spool, [track]);
    }

    static Rect TimeLine(HeadlessWindow w) => Named(w, "Time line").GetBoundingClientRect();
    /// <summary>A place on the bar with the parts, from 0 to 1.</summary>
    static Point At(HeadlessWindow w, float part) { var r = TimeLine(w); return new Point(r.X + 10 + (r.Width - 20) * part, r.Center.Y); }
    static uint Middle(HeadlessWindow w) { var r = Named(w, "Preview").GetBoundingClientRect(); var c = w.Framebuffer!.Sample((int)r.Center.X, (int)r.Center.Y); return (uint)(c.R << 16 | c.G << 8 | c.B); }
    static bool HasText(HeadlessWindow w, string text) => Tree(w).Any(e => e.TextContent.Contains(text, StringComparison.Ordinal));

    /// <summary>A click with a key held, as Alt+click.</summary>
    static async Task Push(HeadlessWindow w, string name, KeyModifiers m)
    {
        var p = Named(w, name).GetBoundingClientRect().Center;
        s_time += TimeSpan.FromSeconds(1);
        Pointer(w, RawPointerEventType.Move, p, m: m); Pointer(w, RawPointerEventType.Down, p, PointerButtons.Left, PointerButtons.Left, m); Pointer(w, RawPointerEventType.Up, p, PointerButtons.Left, m: m);
        await Frames();
    }

    static async Task RecordingScenarios()
    {
        await SessionScenarios();
        await DrawingScenarios();
        await ClipEditorScenarios();
    }

    static async Task SessionScenarios()
    {
        await TestAsync("ui recording: the region is moved, resized and drawn anew before the start", () => WithRecorder(async _ =>
        {
            var session = new RecordingSession(s_screen, s_recorded, _ => { });
            await Frames(200);
            var w = SetupWindow;
            Save(w, "recording-setup");
            Equal("MP4 640 × 360, 30 fps", ClipDelivery.Outcome(session.Region, RecordingFormat.Mp4)); Equal("GIF 960 × 540, 12 fps", ClipDelivery.Outcome(new PixelRect(0, 0, 1920, 1080), RecordingFormat.Gif));
            var bar = Named(w, "Cancel").Parent!;
            T.Near(420, bar.GetBoundingClientRect().Center.X, 1); T.Near(468, bar.GetBoundingClientRect().Y, 1);
            await Drag(w, new Point(300, 200), new Point(340, 230)); Equal(new PixelRect(140, 130, 640, 360), session.Region);
            True(Named(w, "Cancel").Parent == bar); T.Near(460, bar.GetBoundingClientRect().Center.X, 1); T.Near(498, bar.GetBoundingClientRect().Y, 1); True(HasText(w, "640 × 360"));
            await Drag(w, new Point(780, 490), new Point(700, 420)); Equal(new PixelRect(140, 130, 560, 290), session.Region);
            await Drag(w, new Point(140, 270), new Point(690, 270)); Equal(new PixelRect(652, 130, 48, 290), session.Region, "the smallest region");
            await Drag(w, new Point(100, 500), new Point(300, 640)); Equal(new PixelRect(100, 500, 200, 140), session.Region, "a new region");
            await Stroke(w, PhysicalKey.ArrowRight); await Stroke(w, PhysicalKey.ArrowUp, Shift); Equal(new PixelRect(101, 490, 200, 140), session.Region);
            await Drag(w, new Point(200, 560), new Point(-400, 1400)); Equal(new PixelRect(0, 580, 200, 140), session.Region, "it stays on the screen");
            await Stroke(w, PhysicalKey.Escape); True(!RecordingSession.IsActive && w.IsClosed, "Esc cancels");
        }));
        await TestAsync("ui recording: a tiny region is enlarged", () => WithRecorder(folder =>
        {
            Equal(new PixelRect(0, 81, 48, 48), new RecordingSession(s_screen, new PixelRect(3, 100, 10, 10), _ => { }).Region);
            return Task.CompletedTask;
        }));
        await TestAsync("ui recording: the options before the start are kept, and sound chooses MP4", () => WithRecorder(async _ =>
        {
            var session = new RecordingSession(s_screen, s_recorded, _ => { });
            await Frames(200);
            var w = SetupWindow;
            await Push(w, "Record the microphone"); Equal((RecordingFormat.Mp4, true), (App.Config.RecordingFormat, App.Config.Recording.Microphone));
            await Push(w, "GIF"); Equal(RecordingFormat.Gif, App.Config.RecordingFormat);
            await Push(w, "Record system sound"); Equal((RecordingFormat.Mp4, true), (App.Config.RecordingFormat, App.Config.Recording.SystemAudio));
            await Push(w, "Record system sound"); True(!App.Config.Recording.SystemAudio);
            await Push(w, "Show the mouse pointer"); True(!App.Config.Recording.ShowCursor);
            await Push(w, "Show clicks and shortcuts"); True(App.Config.RecordInteractionHud);
            var before = AppController.Started;
            GlobalAction? started = null;
            AppController.Started = a => started = a;
            try { await Push(w, "Back to the screenshot"); await WaitFor(() => started is not null, "the capture screen"); Equal(GlobalAction.Capture, started); }
            finally { AppController.Started = before; }
            True(session.State == RecordingState.Ready && !RecordingSession.IsActive);
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: the countdown runs by itself, goes back with Esc and is skipped", () => WithRecorder(async _ =>
        {
            var session = new RecordingSession(s_screen, s_recorded, _ => { });
            await Frames(150);
            await Stroke(SetupWindow, PhysicalKey.Enter); Equal(RecordingState.Countdown, session.State);
            await Frames(200);
            Save(BarWindow, "recording-countdown-bar"); Save(Titled("OpenMSnip Recording")!, "recording-countdown");
            Equal(3, session.Remaining);
            await Push(BarWindow, "Back to the region"); Equal(RecordingState.Ready, session.State); True(Titled("OpenMSnip Recording Controls") is null);
            await Twice(SetupWindow, new Point(400, 250));
            Equal(RecordingState.Countdown, session.State, "a double click starts");
            await Push(BarWindow, "Start now"); await WaitFor(() => session.State == RecordingState.Recording, "the recording", 1);
            RecordingSession.CancelCurrent();
            var second = new RecordingSession(s_screen, s_recorded, _ => { });
            second.Start();
            long begin = Environment.TickCount64;
            await WaitFor(() => second.State == RecordingState.Recording, "the end of the countdown", 6);
            True(Environment.TickCount64 - begin is > 2300 and < 5000, $"{Environment.TickCount64 - begin} ms");
        }, countdown: true));
        await TestAsync("ui recording: pause, and finishing straight to the clipboard with the keys of the bar", () => WithRecorder(async _ =>
        {
            var session = await Recorded(_ => throw new AssertException("the editor is not wanted"));
            var bar = BarWindow;
            await Frames(400);
            Save(bar, "recording-bar");
            await Click(bar, new Point(34, 27)); await Stroke(bar, PhysicalKey.Space); Equal(RecordingState.Paused, session.State);
            long paused = session.Milliseconds; await Frames(200); Equal(paused, session.Milliseconds);
            Save(bar, "recording-paused"); Save(Titled("OpenMSnip Region")!, "recording-frame-paused");
            await Push(bar, "Continue"); Equal(RecordingState.Recording, session.State);
            await Frames(400);
            await s_platform.Clipboard.SetFilesAsync([]);
            await Stroke(bar, PhysicalKey.Enter);
            await WaitFor(() => !RecordingSession.IsActive, "the file", 20);
            var file = s_platform.HeadlessClipboard.Files.Single().Path;
            Equal("clip.mp4", Path.GetFileName(file));
            var video = await global::Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromFileAsync(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(file));
            True(video.Video is { Width: 640, Height: 360 }, "size"); Equal(0, Directory.GetFiles(FrameSpool.Folder, "recording-*").Length, "the raw recording is gone");
            True(Titled("OpenMSnip") is { } toast && HasText(toast, "Copied the file") && Has(toast, "Show in folder"), "the message");
        }));
        await TestAsync("ui recording: save, save as, and the editor when the dialog is closed", () => WithRecorder(async folder =>
        {
            App.Config.AutoAddToShelf = true;
            var before = Library.Shelf.Items.Count;
            await Recorded(); await Frames(300);
            await Push(BarWindow, "Finish and save"); await WaitFor(() => !RecordingSession.IsActive, "the file", 20);
            Equal("clip.gif", SavedNames().Single()); Equal(before + 1, Library.Shelf.Items.Count, "it is on the shelf");
            True(GifCodec.DecodeAnimation(File.ReadAllBytes(Path.Combine(folder, "clip.gif"))).FrameCount > 1, "it moves");

            var storage = s_platform.HeadlessStorageProvider;
            var mine = Path.Combine(folder, "mine.gif");
            storage.ClearRequests(); File.WriteAllText(mine, ""); storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(mine));
            await Recorded(); await Frames(300);
            await Push(BarWindow, "Finish and save", Alt); await WaitFor(() => !RecordingSession.IsActive, "the chosen file", 20);
            Equal("clip.gif", storage.SaveFileRequests.Single().SuggestedFileName); True(new FileInfo(mine).Length > 100, "the clip under the chosen name");

            storage.EnqueueSaveFile(null);
            await Recorded(); await Frames(300);
            await Push(BarWindow, "Finish and save", Alt); await WaitFor(() => ClipEditor.IsOpen, "the editor", 20);
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: the shortcut finishes the way the settings say", () => WithRecorder(async _ =>
        {
            App.Config.Recording = App.Config.Recording with { Finish = RecordingTarget.Save };
            True(!RecordingSession.Toggle(), "nothing is open");
            var session = new RecordingSession(s_screen, s_recorded, _ => { });
            True(RecordingSession.Toggle()); await WaitFor(() => session.State == RecordingState.Recording, "the recording");
            await Frames(300); True(RecordingSession.Toggle());
            await WaitFor(() => !RecordingSession.IsActive, "the file", 20); Equal("clip.gif", SavedNames().Single());
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: a discarded recording comes back", () => WithRecorder(async _ =>
        {
            Clip? result = null;
            var session = await Recorded(c => result = c);
            await WaitFor(() => session.Milliseconds > 2100, "two seconds");
            await Push(BarWindow, "Discard"); True(!RecordingSession.IsActive);
            await WaitFor(() => Titled("OpenMSnip") is { } t && Has(t, "Bring it back"), "the message");
            await Push(Titled("OpenMSnip")!, "Bring it back"); await WaitFor(() => result is not null, "the clip");
            using (result) True(result!.Frames.Duration > 2000);
        }));
        await TestAsync("ui recording: a full disk and a computer that goes to sleep save the recording", () => WithRecorder(async folder =>
        {
            var (free, interval) = (RecordingGuard.FreeBytes, RecordingGuard.Interval);
            try
            {
                long left = RecordingGuard.LeastFree * 2;
                (RecordingGuard.FreeBytes, RecordingGuard.Interval) = (_ => left, 100);
                await Recorded(); await Frames(400); True(RecordingSession.IsActive);
                left = RecordingGuard.LeastFree - 1;
                await WaitFor(() => SavedNames().Length == 1 && !RecordingSession.IsActive, "the saved recording", 20);
                True(HasText(Titled("OpenMSnip")!, "The disk is almost full"), "the reason");
            }
            finally { (RecordingGuard.FreeBytes, RecordingGuard.Interval) = (free, interval); }
            await Recorded(); await Frames(300);
            PowerEvents.RaiseSuspending();
            await WaitFor(() => SavedNames().Length == 2 && !RecordingSession.IsActive, "the second recording", 20);
            True(HasText(Titled("OpenMSnip")!, "going to sleep"), "the reason"); Save(Titled("OpenMSnip")!, "recording-interrupted");
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: a recording that was cut off is offered at the next start", () => WithRecorder(async _ =>
        {
            await Recorded(); await Frames(400);
            RecordingSession.Leave(); True(!RecordingSession.IsActive); await Frames(200);
            RecordingRecovery.Search();
            await WaitFor(() => RecordingRecovery.HasAny && Titled("OpenMSnip") is { } t && Has(t, "Open"), "the offer");
            Save(Titled("OpenMSnip")!, "recording-recovery");
            await Push(Titled("OpenMSnip")!, "Open"); await WaitFor(() => ClipEditor.IsOpen, "the editor"); True(!RecordingRecovery.HasAny);
            // The program ends while the editor is open: the clip is still there.
            ClipEditor.LeaveAll(); await Frames(100);
            RecordingRecovery.Search(); await WaitFor(() => RecordingRecovery.HasAny, "the clip of the editor");
            RecordingRecovery.Delete(); Equal(0, Directory.GetFiles(FrameSpool.Folder, "recording-*").Length); True(!RecordingRecovery.HasAny);
        }));
        await TestAsync("ui recording: Enter and Esc work everywhere during the countdown only, and the tray ends a recording", () => WithRecorder(async _ =>
        {
            var controller = new AppController(() => { });
            controller.Start();
            var tray = s_platform.TrayIcons.Icons[^1];
            bool Press(PhysicalKey key) => s_platform.GlobalHotKeys.Trigger(new GlobalHotKeyGesture(key, KeyModifiers.None));
            async Task Menu(string text) { controller.TrayMenu().Entries.OfType<MenuEntry.Command>().First(c => c.Text == text).Run(); await Frames(250); }
            try
            {
                var session = new RecordingSession(s_screen, s_recorded, _ => { });
                True(!Press(PhysicalKey.Enter), "not before"); session.Start(); await Frames(100);
                True(Press(PhysicalKey.Escape)); await Frames(100); Equal(RecordingState.Ready, session.State);
                session.Start(); await Frames(100); True(Press(PhysicalKey.Enter)); await WaitFor(() => session.State == RecordingState.Recording, "the recording", 2);
                True(!Press(PhysicalKey.Enter) && !Press(PhysicalKey.Escape), "the keys belong to the recorded program");
                Equal("OpenMSnip is recording. Click to finish.", tray.ToolTip); int dot = tray.Icon!.Width * 22 / 32; True(tray.Icon.Sample(dot, dot) is { R: > 200, G: < 110 }, "a red dot");
                await Frames(300); await Menu("Finish and copy the recording"); await WaitFor(() => !RecordingSession.IsActive, "the file", 20);
                Equal("OpenMSnip", tray.ToolTip); True(!Labels(controller.TrayMenu().Entries).Contains("Discard the recording")); Equal(1, s_platform.HeadlessClipboard.Files.Count);
                App.Config.Recording = App.Config.Recording with { Countdown = false }; await Recorded(); await Menu("Discard the recording"); True(!RecordingSession.IsActive);
            }
            finally { controller.Quit(); }
        }, RecordingFormat.Gif, countdown: true));
        await TestAsync("ui recording: the settings of recordings", () => WithRecorder(async _ =>
        {
            SettingsView.Show(SettingsPage.Recording);
            await Frames(300);
            var w = Newest;
            Save(w, "recording-settings");
            foreach (var name in (string[])["MP4 size", "GIF size", "After recording"]) True(HasText(w, name), name);
            SettingsView.CloseWindow();
        }));
    }

    static async Task DrawingScenarios()
    {
        await TestAsync("ui recording: drawing with every tool, by button and by key", () => WithRecorder(async _ =>
        {
            var session = await Recorded(_ => { });
            var bar = BarWindow;
            True(!session.IsDrawing); await Push(bar, "Draw on the screen"); True(session.IsDrawing);
            var ink = InkWindow;
            var view = session.Ink!;
            await Frames(150);
            Save(bar, "recording-drawing-bar");
            view.Fades = false;
            foreach (var (i, tool) in RecordingInk.Tools.Index())
            {
                await Stroke(ink, (PhysicalKey)((int)PhysicalKey.Digit1 + i)); Equal(tool, view.Tool, "the key");
                await Push(bar, AnnotationToolbar.Name(RecordingInk.Tools[(i + 1) % 8])); await Push(bar, AnnotationToolbar.Name(tool)); Equal(tool, view.Tool, "the button");
                float x = 30 + i % 4 * 150, y = 40 + i / 4 * 160;
                if (tool == ToolKind.Text)
                {
                    await Click(ink, new Point(x, y)); await Frames(80); ink.SendText("Look here"); await Frames(80); Save(ink, "recording-typing"); await Stroke(ink, PhysicalKey.Enter);
                }
                else await Drag(ink, new Point(x, y), new Point(x + 110, y + 90));
                Equal(i + 1, view.Marks.Count, tool.ToString());
            }
            Save(ink, "recording-drawing");
            await Stroke(ink, PhysicalKey.KeyZ, Ctrl); Equal(7, view.Marks.Count); await Click(ink, new Point(300, 300), PointerButtons.Right); Equal(6, view.Marks.Count);
            await Stroke(ink, PhysicalKey.KeyZ, Ctrl | Shift); Equal(7, view.Marks.Count); await Push(bar, "Undo"); Equal(6, view.Marks.Count); await Push(bar, "Redo"); Equal(7, view.Marks.Count);
            await Stroke(ink, PhysicalKey.KeyC); Equal(0, view.Marks.Count); await Push(bar, "Undo"); Equal(7, view.Marks.Count); await Push(bar, "Remove all marks"); Equal(0, view.Marks.Count);
            await Push(bar, "Line width: 6.5"); Equal(6.5f, view.Width); await Turn(ink, new Point(200, 200), 1); True(view.Width is 6 or 7, "the wheel");
            await Push(bar, "#"); await Stroke(ink, PhysicalKey.Space); Equal(RecordingState.Paused, session.State); await Stroke(ink, PhysicalKey.Space); Equal(RecordingState.Recording, session.State);
            await Stroke(ink, PhysicalKey.Escape); True(!session.IsDrawing && RecordingSession.IsActive, "Esc ends the drawing only");
        }));
        await TestAsync("ui recording: marks fade away, stay after drawing, and Alt+click removes them", () => WithRecorder(async _ =>
        {
            var session = await Recorded(_ => { });
            session.ToggleDrawing();
            var (ink, view) = (InkWindow, session.Ink!);
            view.Tool = ToolKind.Rect; view.Fades = false;
            await Drag(ink, new Point(50, 50), new Point(150, 150));
            await Stroke(ink, PhysicalKey.KeyF); True(view.Fades);
            await Drag(ink, new Point(250, 50), new Point(350, 150)); Equal(2, view.Marks.Count);
            await WaitFor(() => view.Marks.Count == 1, "the mark that fades", 5);
            Equal(50f, view.Marks[0].Shape.Box.X, "the other one stays");
            session.ToggleDrawing(); Equal(1, view.Marks.Count);
            await Push(BarWindow, "Draw on the screen", Alt); Equal(0, view.Marks.Count); True(!session.IsDrawing);
            view.Fades = false;
        }));
        await TestAsync("ui recording: Shift makes squares and straight lines", () => WithRecorder(async _ =>
        {
            var session = await Recorded(_ => { });
            session.ToggleDrawing();
            var (ink, view) = (InkWindow, session.Ink!);
            view.Tool = ToolKind.Rect; await Drag(ink, new Point(50, 50), new Point(150, 90), Shift); var square = (Annotation.Shape)view.Marks[^1].Shape; Equal(square.Box.Width, square.Box.Height);
            view.Tool = ToolKind.Highlighter; await Drag(ink, new Point(50, 200), new Point(250, 230), Shift); True(((Annotation.Freehand)view.Marks[^1].Shape).Points.All(p => p.Y == 200), "horizontal");
            view.Tool = ToolKind.Arrow; await Drag(ink, new Point(300, 100), new Point(400, 104), Shift); Equal(100f, ((Annotation.Line)view.Marks[^1].Shape).End.Y);
            await Stroke(ink, PhysicalKey.Enter); await WaitFor(() => !RecordingSession.IsActive, "Enter finishes", 20);
        }, RecordingFormat.Gif));
    }

    static async Task ClipEditorScenarios()
    {
        await TestAsync("ui recording: cutting the middle out, undo and reset", () => WithRecorder(async folder =>
        {
            var w = await Opened(() => ClipEditor.Show(ThreeColors()));
            await Stroke(w, PhysicalKey.Space);
            await Click(w, At(w, 0.35f)); await Stroke(w, PhysicalKey.KeyS);
            await Click(w, At(w, 0.68f)); await Push(w, "Split here"); True(HasText(w, "3 parts"));
            await Click(w, At(w, 0.5f)); await Frames(150); Equal(0x20A040u, Middle(w), "the green part"); Save(w, "clip-parts");
            await Stroke(w, PhysicalKey.Delete); await Frames(150); True(HasText(w, "2 parts")); Equal(0x2050C0u, Middle(w), "the part after it");
            await Push(w, "Undo"); True(HasText(w, "3 parts")); await Stroke(w, PhysicalKey.KeyZ, Ctrl | Shift); True(HasText(w, "2 parts"));
            await Push(w, "Save (Ctrl+S)"); await WaitFor(() => SavedNames().Contains("clip.gif"), "the file", 20);
            var image = GifCodec.DecodeAnimation(File.ReadAllBytes(Path.Combine(folder, "clip.gif")));
            T.Near(2010, image.TotalDuration.TotalMilliseconds, 30);
            using (var first = image.RenderFrame(0)) True(first.Sample(100, 100).R > 200, "red first"); using (var last = image.RenderFrame(image.FrameCount - 1)) True(last.Sample(100, 100).B > 150, "blue last");
            await Push(w, "Back to the whole recording"); True(!HasText(w, "parts")); await Push(w, "Undo"); True(HasText(w, "2 parts"));
            await Push(w, "Remove the selected part"); True(!HasText(w, "parts")); await Stroke(w, PhysicalKey.Delete); True(HasText(Titled("OpenMSnip")!, "Split the clip first"), "the last part stays");
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: the preview is as sharp as its size allows, also in another window size and while cropping", () => WithRecorder(async _ =>
        {
            // Lines of one pixel. The graphics card would mix them to gray.
            const int width = 1600, height = 1000;
            var picture = new uint[width * height];
            for (int i = 0; i < picture.Length; i++) picture[i] = i % width % 3 == 0 || i / width % 4 == 0 ? 0xFF000000 : i % 7 < 3 ? 0xFFFFFFFF : 0xFF30A0E0;
            var spool = new FrameSpool(width, height); spool.Add(picture, 0); spool.Finish(1000);
            var w = await Opened(() => ClipEditor.Show(new Clip(spool, []))); await Stroke(w, PhysicalKey.Space);
            // The middle only, because the frame for cropping lies over the edges.
            bool Sharp()
            {
                var box = Named(w, "Preview").GetBoundingRect();
                float zoom = MathF.Min(box.Width / width, box.Height / height);
                var size = new PixelSize((int)MathF.Round(width * zoom), (int)MathF.Round(height * zoom));
                var expected = new uint[size.Width * size.Height];
                VideoFrames.Scale(picture, width, new PixelRect(0, 0, width, height), expected, size, zoom);
                int left = (int)MathF.Round(box.X + (box.Width - width * zoom) / 2), top = (int)MathF.Round(box.Y + (box.Height - height * zoom) / 2);
                for (int y = size.Height / 3; y < size.Height / 2 - 20; y++)
                    for (int x = size.Width / 3; x < size.Width / 2 - 20; x++) { var c = w.Framebuffer!.Sample(left + x, top + y); if ((uint)(c.R << 16 | c.G << 8 | c.B) != (expected[y * size.Width + x] & 0xFFFFFF)) return false; }
                return true;
            }
            await WaitFor(Sharp, "the sharp preview"); Save(w, "clip-sharp");
            w.Resize(new Size(800, 600), 1); await WaitFor(Sharp, "the sharp preview in a smaller window");
            await Push(w, "Crop the picture"); await WaitFor(Sharp, "the sharp preview while cropping"); await Stroke(w, PhysicalKey.Escape); await WaitFor(Sharp, "the sharp preview after it");
        }));
        await TestAsync("ui recording: double size is offered for an MP4 only", () => WithRecorder(async _ =>
        {
            var w = await Opened(() => ClipEditor.Show(ThreeColors())); await Stroke(w, PhysicalKey.Space);
            await Pick(w, "Longest side", "Double size"); True(HasText(w, "640 × 400"), "twice the size"); Save(w, "clip-double");
            await Push(w, "GIF"); True(HasText(w, "320 × 200"), "a GIF keeps its own size");
            await Push(w, "Longest side"); await Frames(200); True(!Tree(w).Any(e => e.HasClass("aw-combobox-item") && e.TextContent == "Double size"), "not for a GIF"); await Stroke(w, PhysicalKey.Escape);
            await Push(w, "MP4"); True(HasText(w, "640 × 400"), "and the MP4 has it still");
        }));
        await TestAsync("ui recording: the ends of a part are dragged and pulled back", () => WithRecorder(async folder =>
        {
            var w = await Opened(() => ClipEditor.Show(ThreeColors()));
            await Stroke(w, PhysicalKey.Space);
            string Length() => Tree(w).Select(e => e.TextContent).Where(t => t.Contains(" / 0:0", StringComparison.Ordinal)).MinBy(t => t.Length)![^6..];
            await Drag(w, At(w, 0), At(w, 0.34f)); await Frames(150); Equal("0:01.9", Length()); Equal(0x20A040u, Middle(w), "the new first frame"); Save(w, "clip-trimmed");
            await Drag(w, At(w, 1), At(w, 0.5f)); await Frames(150); Equal("0:00.9", Length());
            await Stroke(w, PhysicalKey.KeyZ, Ctrl); await Frames(100); Equal("0:01.9", Length(), "one drag is one step");
            await Stroke(w, PhysicalKey.KeyZ, Ctrl); await Frames(100); Equal("0:03.0", Length());
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: cropping the picture", () => WithRecorder(async folder =>
        {
            var w = await Opened(() => ClipEditor.Show(ThreeColors()));
            await Stroke(w, PhysicalKey.Space);
            await Push(w, "Crop the picture"); await Frames(150); Save(w, "clip-crop");
            await Push(w, "Shape 1:1"); await Stroke(w, PhysicalKey.Enter); await Frames(150);
            True(HasText(w, "180 × 180") || HasText(w, "200 × 200") || HasText(w, "160 × 160"), "a square: " + string.Join(" ", Tree(w).Select(e => e.TextContent).Where(t => t.Contains('×')).Distinct())); Save(w, "clip-cropped");
            await Stroke(w, PhysicalKey.KeyS, Ctrl); await WaitFor(() => SavedNames().Contains("clip.gif"), "the file", 20);
            var image = GifCodec.DecodeAnimation(File.ReadAllBytes(Path.Combine(folder, "clip.gif"))); using var frame = image.RenderFrame(0); Equal(frame.Width, frame.Height); True(frame.Width < 201);
            await Push(w, "Crop the picture"); await Stroke(w, PhysicalKey.Escape); True(!w.IsClosed, "Esc leaves the crop only"); await Push(w, "Undo"); True(HasText(w, "320 × 200"));
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: the current frame is copied, kept in the history and pinned", () => WithRecorder(async _ =>
        {
            var w = await Opened(() => ClipEditor.Show(ThreeColors()));
            await Stroke(w, PhysicalKey.Space); await Click(w, At(w, 0.5f));
            int before = Library.History.Items.Count, pins = App.Controller.Pins.Count;
            await Push(w, "Copy this frame"); await WaitFor(() => Library.History.Items.Count == before + 1, "the picture in the history");
            using (var copied = (await s_platform.Clipboard.GetImageAsync())!) { Equal((320, 200), (copied.Width, copied.Height)); True(copied.Sample(100, 100) is { G: > 150, R: < 60 }, "the green frame"); }
            await Push(w, "Copy this frame", Alt); await WaitFor(() => App.Controller.Pins.Count == pins + 1, "the pin");
        }, RecordingFormat.Gif));
        await TestAsync("ui recording: the preview plays the sound and stops at the end", () => WithRecorder(async _ =>
        {
            Speaker.Playing = 0;
            var w = await Opened(() => ClipEditor.Show(ThreeColors(sound: true)));
            Equal(1, Speaker.Playing); True(Enumerable.Range(0, 5).SelectMany(_ => Speaker.Last!.Next()).Max(s => (int)s) > 5000, "the tone");
            await Push(w, "Sound"); Equal(0, Speaker.Playing); await Stroke(w, PhysicalKey.Space); Equal(0, Speaker.Playing, "muted");
            await Stroke(w, PhysicalKey.Space); await Push(w, "Sound"); await Click(w, At(w, 0.9f)); await Stroke(w, PhysicalKey.Space); Equal(1, Speaker.Playing);
            await WaitFor(() => Speaker.Playing == 0, "the end of the clip"); Equal(0x2050C0u, Middle(w));
        }));
        await TestAsync("ui recording: size, speed, steps of a second, Enter copies and Esc asks", () => WithRecorder(async _ =>
        {
            App.Config.Recording = App.Config.Recording with { GifSize = 160 };
            var w = await Opened(() => ClipEditor.Show(ThreeColors()));
            await Stroke(w, PhysicalKey.Space); await Click(w, At(w, 0)); await Frames(100);
            True(HasText(w, "160 × 100"), "the size of the settings");
            await Stroke(w, PhysicalKey.ArrowRight, Shift); await Frames(150); Equal(0x20A040u, Middle(w), "a second on"); await Push(w, "One frame back", Shift); await Frames(150); Equal(0xE02020u, Middle(w), "and back");
            int asked = s_platform.Dialogs.Requests.Count;
            s_platform.Dialogs.Enqueue(MessageBoxResult.Cancel); await Stroke(w, PhysicalKey.Escape); await Frames(100); True(!w.IsClosed && s_platform.Dialogs.Requests.Count == asked + 1, "it asks first");
            await s_platform.Clipboard.SetFilesAsync([]); await Stroke(w, PhysicalKey.Enter);
            await WaitFor(() => s_platform.HeadlessClipboard.Files.Count == 1, "the copied file", 20); await Frames(200);
            await Stroke(w, PhysicalKey.KeyW, Ctrl); True(w.IsClosed, "after copying it just closes");
        }, RecordingFormat.Gif));
    }
}
