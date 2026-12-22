using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Pictures;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of the crop frame, the picture viewer, the picture editor, the collage and the history.</summary>
public static partial class UiTests
{
    /// <summary>A picture of 400 × 300 pixels at (60, 80), shown with the given zoom.</summary>
    sealed class CropHost : Component
    {
        readonly CropFrame _frame;
        public CropFrame Frame => _frame;
        public PixelRect? Result;
        public bool Cancelled;

        public CropHost(float zoom, PixelRect? start = null) =>
            _frame = new CropFrame(new PixelSize(400, 300), () => new Rect(60, 80, 400 * zoom, 300 * zoom), r => Result = r, () => Cancelled = true, start);

        protected override string GlobalStyleSheet => AnnotationToolbar.StyleSheet;
        protected override Node Build() => new Div
        {
            Class = AnnotationToolbar.Tone, Style = "position:relative;width:100%;height:100%;background-color:#6b8fc9",
            Children = [_frame, new Div { Style = "position:absolute;left:20px;bottom:10px", Children = [_frame.Bar] }],
        };
    }

    static async Task<(HeadlessWindow Window, CropHost Host)> OpenCrop(float zoom = 1, PixelRect? start = null)
    {
        var host = new CropHost(zoom, start);
        return (await Opened(() => ToolWindow.Show("Crop", host, new Size(700, 520))), host);
    }

    static async Task PicturesScenarios()
    {
        s_platform.DefaultScale = 1;
        await CropScenarios();
        await EditorScenarios();
    }

    static async Task CropScenarios()
    {
        await TestAsync("ui pictures: the crop frame is moved, resized and drawn again with the mouse", async () =>
        {
            var (w, host) = await OpenCrop();
            Equal(new PixelRect(30, 30, 340, 240), host.Frame.Region);
            Save(w, "crop-start");
            await Drag(w, new Point(200, 200), new Point(215, 190)); Equal(new PixelRect(45, 20, 340, 240), host.Frame.Region, "moved");
            await Drag(w, new Point(200, 200), new Point(600, 600)); Equal(new PixelRect(60, 60, 340, 240), host.Frame.Region, "stays inside");
            // The eight handles, taken a little beside their middle.
            var r = new Rect(60, 60, 340, 240);
            foreach (var handle in Geometry.AllHandles)
            {
                host.Frame.Region = new PixelRect(100, 80, 200, 160);
                var at = Geometry.HandlePoint(handle, new Rect(160, 160, 200, 160));
                await Drag(w, new Point(at.X + 2, at.Y + 1), new Point(at.X + 22, at.Y + 13));
                Equal(CropGeometry.ToPixels(CropGeometry.Resize(new Rect(100, 80, 200, 160), handle, new Point(at.X - 60 + 20, at.Y - 80 + 12), new Rect(0, 0, 400, 300), null, 8), new PixelSize(400, 300)), host.Frame.Region, handle.ToString());
            }
            // Outside of the frame a new one begins; a click there changes nothing.
            host.Frame.Region = new PixelRect(200, 150, 100, 100);
            await Drag(w, new Point(80, 100), new Point(180, 150)); Equal(new PixelRect(20, 20, 100, 50), host.Frame.Region, "a new frame");
            await Click(w, new Point(400, 340)); Equal(new PixelRect(20, 20, 100, 50), host.Frame.Region, "a click");
            await Drag(w, new Point(400, 340), new Point(350, 320), Shift); Equal(new PixelRect(290, 210, 50, 50), host.Frame.Region, "Shift makes a square");
            Save(w, "crop-square");
            True(host.Result is null && !host.Cancelled);
            CloseAll();
        });
        await TestAsync("ui pictures: the crop frame keeps a chosen shape", async () =>
        {
            var (w, host) = await OpenCrop();
            foreach (var (name, ratio) in new[] { ("Shape 16:9", 16f / 9), ("Shape 4:3", 4f / 3), ("Shape 1:1", 1f) })
            {
                await Push(w, name);
                T.Near(ratio, host.Frame.Region.Width / (double)host.Frame.Region.Height, 0.02, name);
                var r = host.Frame.Region;
                await Drag(w, new Point(60 + r.X + r.Width, 80 + r.Y + r.Height), new Point(60 + r.X + r.Width - 60, 80 + r.Y + r.Height - 10));
                True(host.Frame.Region != r, "the corner moved"); T.Near(ratio, host.Frame.Region.Width / (double)host.Frame.Region.Height, 0.02, name + " after dragging a corner");
                Save(w, "crop-" + name[6..].Replace(':', 'x'));
            }
            await Push(w, "Whole picture"); Equal(new PixelRect(50, 0, 300, 300), host.Frame.Region);
            await Push(w, "Any shape"); await Push(w, "Whole picture"); Equal(new PixelRect(0, 0, 400, 300), host.Frame.Region);
            await Push(w, "Crop ("); Equal(new PixelRect(0, 0, 400, 300), host.Result!.Value);
            await Push(w, "Do not crop"); True(host.Cancelled);
            CloseAll();
        });
        await TestAsync("ui pictures: the crop frame obeys the keyboard and a double click", async () =>
        {
            var (w, host) = await OpenCrop(start: new PixelRect(100, 80, 200, 160));
            foreach (var (key, modifiers, expected) in new[]
            {
                (PhysicalKey.ArrowLeft, None, new PixelRect(99, 80, 200, 160)), (PhysicalKey.ArrowDown, None, new PixelRect(99, 81, 200, 160)), (PhysicalKey.ArrowRight, None, new PixelRect(100, 81, 200, 160)), (PhysicalKey.ArrowUp, None, new PixelRect(100, 80, 200, 160)),
                (PhysicalKey.ArrowRight, Ctrl, new PixelRect(100, 80, 201, 160)), (PhysicalKey.ArrowUp, Ctrl, new PixelRect(100, 79, 201, 161)), (PhysicalKey.ArrowRight, Shift, new PixelRect(101, 79, 200, 161)), (PhysicalKey.ArrowUp, Shift, new PixelRect(101, 79, 200, 160)),
                (PhysicalKey.KeyA, Ctrl, new PixelRect(0, 0, 400, 300)),
            })
            {
                await Stroke(w, key, modifiers);
                Equal(expected, host.Frame.Region, $"{modifiers}+{key}");
            }
            host.Frame.Region = new PixelRect(100, 80, 200, 160);
            await Stroke(w, PhysicalKey.Enter); Equal(new PixelRect(100, 80, 200, 160), host.Result!.Value);
            host.Result = null; await Twice(w, new Point(260, 240)); Equal(new PixelRect(100, 80, 200, 160), host.Result!.Value, "double click");
            host.Result = null; await Twice(w, new Point(100, 120)); True(host.Result is null, "a double click outside of the frame does nothing");
            await Stroke(w, PhysicalKey.Escape); True(host.Cancelled);
            CloseAll();
        });
        await TestAsync("ui pictures: the crop frame counts in pixels of a zoomed picture", async () =>
        {
            foreach (float zoom in new[] { 0.5f, 1.25f })
            {
                var (w, host) = await OpenCrop(zoom, new PixelRect(100, 80, 200, 160));
                await Drag(w, new Point(60 + 100 * zoom, 80 + 80 * zoom), new Point(60 + 140 * zoom, 80 + 60 * zoom));
                Equal(new PixelRect(140, 60, 160, 180), host.Frame.Region, $"zoom {zoom}");
                Save(w, $"crop-zoom-{zoom * 100:0}");
                CloseAll();
            }
        });
    }

    // ---- the editor ----

    sealed class EditorTest(HeadlessWindow window, EditorView view)
    {
        public HeadlessWindow Window => window;
        public ZoomStage Stage => view.Stage;
        public List<EditedPicture?> Results { get; } = [];
        /// <summary>The place of a pixel of the picture in the window.</summary>
        public Point At(float x, float y)
        {
            var origin = Named(window, "Picture").GetBoundingRect();
            var p = Stage.ToView(new Point(x, y));
            return new Point(origin.X + p.X, origin.Y + p.Y);
        }
        public async Task<Bitmap> Finish() { Results.Clear(); await Stroke(window, PhysicalKey.Enter); await WaitFor(() => Results.Count > 0, "the result"); return Results[0]!.Image; }
    }

    static async Task<EditorTest> OpenEditor(EditRequest request, Size? size = null)
    {
        EditorTest? test = null;
        var view = new EditorView(request, edited => test!.Results.Add(edited));
        var window = await Opened(() => ToolWindow.Show("Edit", view, size ?? new Size(900, 600)).ClosingRequested += view.Closing);
        return test = new EditorTest(window, view);
    }

    static Task<EditorTest> OpenEditor(Bitmap image, float scale = 1) => OpenEditor(new EditRequest(image, scale, "Picture"));

    static void SamePixels(Bitmap expected, Bitmap actual, string what)
    {
        Equal(expected.Size, actual.Size, what);
        True(ImageActions.OpaqueBgra(expected).AsSpan().SequenceEqual(ImageActions.OpaqueBgra(actual)), what + ": other pixels");
    }

    static readonly Rgb s_ink = new((byte)MathF.Round(App.Config.DefaultStyle().Color.R * 255), (byte)MathF.Round(App.Config.DefaultStyle().Color.G * 255), (byte)MathF.Round(App.Config.DefaultStyle().Color.B * 255));

    static async Task EditorScenarios()
    {
        await TestAsync("ui pictures: the editor draws at the right place, also zoomed and scrolled", async () =>
        {
            using var picture = Article();
            var t = await OpenEditor(picture);
            Save(t.Window, "editor");
            await Push(t.Window, "Rectangle");
            await Drag(t.Window, t.At(100, 100), t.At(300, 200));
            Save(t.Window, "editor-rect");
            var done = await t.Finish();
            Equal(s_ink, done.Sample(100, 150)); Equal(s_ink, done.Sample(200, 200)); Equal(picture.Sample(200, 150), done.Sample(200, 150)); Equal(new PixelSize(620, 300), done.Size);
            Equal(new Rgb(255, 255, 255), picture.Sample(100, 150), "the picture itself stays"); CloseAll();

            using var tall = Pixels.Render(new PixelSize(700, 9000), 1, dc => { for (int i = 0; i < 90; i++) TextRendering.Layout($"Row {i * 100}", 16, Color.Black).Paint(dc, new Point(30, i * 100)); }, Color.White);
            t = await OpenEditor(tall);
            Equal(ZoomFit.Width, t.Stage.Fit); Near(16, t.Stage.Place.Y, "from the top");
            await Turn(t.Window, t.At(300, 200), -30); True(t.Stage.Scroll.Y > 2900, $"{t.Stage.Scroll}");
            await Turn(t.Window, t.At(300, 3200), 3, Ctrl); True(t.Stage.Zoom > 1.4f, $"{t.Stage.Zoom}");
            await Stroke(t.Window, PhysicalKey.KeyR);
            Save(t.Window, "editor-long");
            await Drag(t.Window, t.At(200, 3150), t.At(400, 3250));
            done = await t.Finish();
            Equal(s_ink, done.Sample(200, 3200)); Equal(s_ink, done.Sample(300, 3150)); Equal(new Rgb(255, 255, 255), done.Sample(200, 3100)); Equal(tall.Size, done.Size);
            CloseAll();
        });
        await TestAsync("ui pictures: the editor crops, turns and flips, and takes each step back", async () =>
        {
            using var picture = Article();
            var t = await OpenEditor(picture);
            var w = t.Window;
            await Push(w, "Crop the picture"); Save(w, "editor-crop"); await Push(w, "Do not crop"); True(!Has(w, "Crop frame"));
            await Push(w, "Crop the picture");
            await Drag(w, t.At(30, 30), t.At(20, 180)); await Drag(w, t.At(590, 270), t.At(220, 260));
            await Stroke(w, PhysicalKey.Enter); await Frames(200);
            var cropped = await t.Finish(); True(cropped.Width is > 150 and < 300 && cropped.Height is < 120, $"{cropped.Size}");
            int left = 0; while (left < 200 && !Matches(left)) left++;
            True(left < 200, "a part of the picture");
            bool Matches(int x) { for (int y0 = 0; y0 + cropped.Height <= 300; y0++) if (cropped.Sample(9, 9) == picture.Sample(x + 9, y0 + 9) && ImageActions.OpaqueBgra(picture.Crop(new PixelRect(x, y0, cropped.Width, cropped.Height))).AsSpan().SequenceEqual(ImageActions.OpaqueBgra(cropped))) return true; return false; }

            using var right = cropped.RotateClockwise(); using var back = cropped.RotateCounterClockwise(); using var mirrored = cropped.FlipHorizontal();
            await Push(w, "Rotate right"); await Frames(150); SamePixels(right, await t.Finish(), "rotated right");
            await Stroke(w, PhysicalKey.KeyZ, Ctrl); SamePixels(cropped, await t.Finish(), "taken back");
            await Push(w, "Rotate left"); await Frames(150); SamePixels(back, await t.Finish(), "rotated left");
            await Push(w, "Take the last crop or turn back"); SamePixels(cropped, await t.Finish(), "taken back with the button");
            await Push(w, "Flip horizontally"); await Frames(150); SamePixels(mirrored, await t.Finish(), "flipped");
            // A mark becomes part of a turned picture and is a mark again when the turn is taken back.
            await Push(w, "Rectangle"); await Drag(w, t.At(20, 20), t.At(90, 70)); await Push(w, "Rotate right"); await Frames(150);
            Equal(0, t.Results.Count > 0 && await t.Finish() is not null ? t.Results[0]!.Marks.Count : -1); await Stroke(w, PhysicalKey.KeyZ, Ctrl); await t.Finish(); Equal(1, t.Results[0]!.Marks.Count);
            await Push(w, "Back to the original"); SamePixels(picture, await t.Finish(), "the original"); True(ReferenceEquals(picture, t.Results[0]!.Image));
            CloseAll();
        });
        await TestAsync("ui pictures: the editor copies, pins and saves what is seen", () => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            using var picture = Article();
            var t = await OpenEditor(picture);
            var w = t.Window;
            await Push(w, "Arrow"); await Stroke(w, PhysicalKey.KeyR); await Drag(w, t.At(100, 100), t.At(300, 200));
            using var expected = await t.Finish();
            await Push(w, "Copy ("); await Frames(200); SamePixels(expected, (await s_platform.Clipboard.GetImageAsync())!, "copied");
            await s_platform.Clipboard.SetTextAsync("x"); await Stroke(w, PhysicalKey.Escape); await Stroke(w, PhysicalKey.KeyC, Ctrl); await Frames(200); SamePixels(expected, (await s_platform.Clipboard.GetImageAsync())!, "copied with the key");
            int pins = App.Controller.Pins.Count; await Push(w, "Pin to desktop"); await Frames(150); Equal(pins + 1, App.Controller.Pins.Count);
            var storage = s_platform.HeadlessStorageProvider;
            foreach (var format in Enum.GetValues<ExportFormat>())
            {
                App.Config.ExportFormat = format;
                foreach (bool key in new[] { false, true })
                {
                    App.Config.FilenameTemplate = $"quick{key}";
                    if (key) await Stroke(w, PhysicalKey.KeyS, Ctrl); else await Push(w, "Save (");
                    await WaitFor(() => SavedNames($"quick{key}." + format.Extension()).Length == 1, "the file"); await CheckSaved(Path.Combine(folder, $"quick{key}." + format.Extension()), expected, format);
                    var chosen = Path.Combine(folder, $"chosen{key}." + format.Extension()); File.WriteAllText(chosen, "old"); storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(chosen));
                    if (key) await Stroke(w, PhysicalKey.KeyS, Ctrl | Shift); else await Push(w, "Save as…");
                    await WaitFor(() => new FileInfo(chosen).Length > 3, "the chosen file"); await Frames(100); await CheckSaved(chosen, expected, format);
                }
            }
        }));
        await TestAsync("ui pictures: the editor asks before changes are lost", async () =>
        {
            using var picture = Article();
            var dialogs = s_platform.Dialogs;
            var t = await OpenEditor(picture);
            int asked = dialogs.Requests.Count;
            await Push(t.Window, "Back without the changes"); await Frames(); True(t.Results is [null] && dialogs.Requests.Count == asked, "nothing to lose");
            t.Results.Clear(); await Drag(t.Window, t.At(100, 100), t.At(300, 200));
            dialogs.Enqueue(MessageBoxResult.Cancel); await Push(t.Window, "Back without the changes"); await Frames(); Equal((asked + 1, 0), (dialogs.Requests.Count, t.Results.Count));
            dialogs.Enqueue(MessageBoxResult.Cancel); t.Window.Close(); await Frames(); Equal((asked + 2, false), (dialogs.Requests.Count, t.Window.IsClosed), "the close button asks too");
            for (int i = 0; i < 4 && t.Results.Count == 0; i++) await Stroke(t.Window, PhysicalKey.Escape);
            True(t.Results is [null], "discarded with Esc"); Equal(asked + 3, dialogs.Requests.Count);
            await Push(t.Window, "Copy ("); await Frames(200); t.Window.Close(); Equal((asked + 3, true), (dialogs.Requests.Count, t.Window.IsClosed), "copied changes are not lost");
            CloseAll();
        });
        await TestAsync("ui pictures: the editor covers private data and writes text", async () =>
        {
            using var picture = Pixels.Render(new PixelSize(800, 300), 1, dc =>
            {
                TextRendering.Layout("Contact: maria.example@example.com", 20, Color.Black).Paint(dc, new Point(20, 60));
                TextRendering.Layout("Nothing private in this line", 20, Color.Black).Paint(dc, new Point(20, 110));
            }, Color.White);
            var t = await OpenEditor(picture);
            await Push(t.Window, "Mosaic"); await Push(t.Window, "Covers e-mail addresses");
            for (int i = 0; i < 20; i++) { await Frames(200); await t.Finish(); if (t.Results[0]!.Marks.Count > 0) break; }
            Save(t.Window, "editor-private");
            var mark = t.Results[0]!.Marks.Single(); True(mark.Tool == ToolKind.Mosaic && mark.Box.X > 80 && mark.Box.Y is > 40 and < 80, mark.Box.ToString());
            await Stroke(t.Window, PhysicalKey.KeyZ, Ctrl);
            await Stroke(t.Window, PhysicalKey.KeyW); await Click(t.Window, t.At(400, 200)); await Frames(150); t.Window.TypeText("Hello"); await Frames(); Save(t.Window, "editor-text");
            await Click(t.Window, t.At(700, 280)); await t.Finish(); mark = t.Results[0]!.Marks.Single(); Equal(("Hello", ToolKind.Text), (mark.Text, mark.Tool)); T.Near(400, mark.Box.X, 1.5); T.Near(200, mark.Box.Y, 1.5);
            CloseAll();
        });
        await TestAsync("ui pictures: keys of the editor choose tools and zoom", async () =>
        {
            using var picture = Desktop(1600, 1200);
            var t = await OpenEditor(new EditRequest(picture, 1, "Picture") { Crop = true });
            True(Has(t.Window, "Crop frame"), "begins with the crop frame"); await Stroke(t.Window, PhysicalKey.Escape); True(!Has(t.Window, "Crop frame"));
            float fit = t.Stage.Zoom;
            await Stroke(t.Window, PhysicalKey.Equal, Ctrl); T.Near(fit * 1.25, t.Stage.Zoom, 0.001); await Stroke(t.Window, PhysicalKey.Minus, Ctrl); T.Near(fit, t.Stage.Zoom, 0.001);
            await Stroke(t.Window, PhysicalKey.Digit1, Ctrl); Equal(1f, t.Stage.Zoom); await Stroke(t.Window, PhysicalKey.PageDown); True(t.Stage.Scroll.Y > 0); await Stroke(t.Window, PhysicalKey.Digit0, Ctrl); T.Near(fit, t.Stage.Zoom, 0.001);
            await Push(t.Window, "Zoom in"); T.Near(fit * 1.25, t.Stage.Zoom, 0.001); await Push(t.Window, "Zoom out"); T.Near(fit, t.Stage.Zoom, 0.001); await Push(t.Window, "Real size or whole picture"); T.Near(fit, t.Stage.Zoom, 0.001);
            await Stroke(t.Window, PhysicalKey.Escape);
            foreach (var (key, shift, tool) in new[]
            {
                (PhysicalKey.KeyR, false, ToolKind.Rect), (PhysicalKey.KeyR, true, ToolKind.Ellipse), (PhysicalKey.KeyA, false, ToolKind.Arrow), (PhysicalKey.KeyA, true, ToolKind.Line), (PhysicalKey.KeyD, false, ToolKind.Pen), (PhysicalKey.KeyD, true, ToolKind.Highlighter),
                (PhysicalKey.KeyN, false, ToolKind.Step), (PhysicalKey.KeyM, false, ToolKind.Mosaic), (PhysicalKey.KeyM, true, ToolKind.Blur), (PhysicalKey.Digit4, false, ToolKind.Line),
            })
            {
                await Stroke(t.Window, key, shift ? Shift : None); await Drag(t.Window, t.At(300, 300), t.At(600, 500)); await t.Finish();
                Equal(tool, t.Results[0]!.Marks[^1].Tool); await Stroke(t.Window, PhysicalKey.Delete, Ctrl | Shift);
            }
            CloseAll();
        });
        await TestAsync("ui pictures: the entry point of the editor hands the result over or copies it", async () =>
        {
            using var picture = Article();
            Bitmap? result = null;
            var w = await Opened(() => PictureEditor.Show(picture, 1, i => result = i));
            await Push(w, "Rotate right"); await Frames(200); await Push(w, "Done ("); await WaitFor(() => result is not null, "the result"); Equal(new PixelSize(300, 620), result!.Size); True(w.IsClosed);
            w = await Opened(() => PictureEditor.Show(picture, 1));
            await Push(w, "Flip horizontally"); await Frames(200); await s_platform.Clipboard.SetTextAsync("x"); await Push(w, "Done ("); await WaitFor(() => w.IsClosed, "the window to close");
            using var mirrored = picture.FlipHorizontal(); SamePixels(mirrored, (await s_platform.Clipboard.GetImageAsync())!, "copied");
            CloseAll();
        });
    }
}
