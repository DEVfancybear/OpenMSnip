using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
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
        await ViewerScenarios();
        await HistoryScenarios();
        await CollageScenarios();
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
            await Push(w, "Crop this picture"); Save(w, "editor-crop"); await Push(w, "Do not crop"); True(!Has(w, "Crop frame"));
            await Push(w, "Crop this picture");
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
            await s_platform.Clipboard.ClearAsync(); await Stroke(w, PhysicalKey.Escape); await Stroke(w, PhysicalKey.KeyC, Ctrl); await Frames(200); SamePixels(expected, (await s_platform.Clipboard.GetImageAsync())!, "copied with the key");
            int pins = App.Controller.Pins.Count; await Push(w, "Pin to desktop"); await Frames(150); Equal(pins + 1, App.Controller.Pins.Count);
            var storage = s_platform.HeadlessStorageProvider;
            foreach (var format in Enum.GetValues<ExportFormat>().Where(PictureCodecs.IsWritable))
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
            // The button remembers whether mosaic or blur was used last, the key does not.
            await Stroke(t.Window, PhysicalKey.Digit8); await Push(t.Window, "Covers e-mail addresses");
            for (int i = 0; i < 20; i++) { await Frames(200); await t.Finish(); if (t.Results[0]!.Marks.Count > 0) break; }
            Save(t.Window, "editor-private");
            var mark = (Annotation.Shape)t.Results[0]!.Marks.Single(); True(mark.Kind == ToolKind.Mosaic && mark.Box.X > 80 && mark.Box.Y is > 40 and < 80, mark.Box.ToString());
            await Stroke(t.Window, PhysicalKey.KeyZ, Ctrl);
            await Stroke(t.Window, PhysicalKey.KeyW); await Click(t.Window, t.At(400, 200)); await Frames(150); t.Window.TypeText("Hello"); await Frames(); Save(t.Window, "editor-text");
            await Click(t.Window, t.At(700, 280)); await t.Finish(); var label = (Annotation.Label)t.Results[0]!.Marks.Single(); Equal("Hello", label.Text); T.Near(400, label.Box.X, 1.5); T.Near(200, label.Box.Y, 1.5);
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
            await Push(w, "Flip horizontally"); await Frames(200); await s_platform.Clipboard.ClearAsync(); await Push(w, "Done ("); await WaitFor(() => w.IsClosed, "the window to close");
            using var mirrored = picture.FlipHorizontal(); SamePixels(mirrored, (await s_platform.Clipboard.GetImageAsync())!, "copied");
            CloseAll();
        });
    }

    // ---- the viewer ----

    /// <summary>A picture of one color with its number, so that each one can be told from the others.</summary>
    static Bitmap Plate(int number, int width = 400, int height = 240) => Pixels.Render(new PixelSize(width, height), 1, dc => TextRendering.Layout($"{number}", 40, Color.White).Paint(dc, new Point(20, 20)), PlateColor(number).ToColor());
    static Rgb PlateColor(int number) => new((byte)(20 + number * 29 % 200), (byte)(20 + number * 67 % 200), (byte)(20 + number * 113 % 200));

    sealed class ViewerTest(HeadlessWindow window, ViewerView view)
    {
        public HeadlessWindow Window => window;
        public ViewerView View => view;
        public Rgb? Shown => view.Picture is { } p ? p.Sample(p.Width - 3, p.Height - 3) : null;
        public async Task Shows(int number) { await WaitFor(() => Shown == PlateColor(number), $"picture {number}"); await Frames(); }
        /// <summary>Opens the menu with the button and chooses an entry of it.</summary>
        public async Task Choose(string text)
        {
            var menu = await MenuOf(() => Push(window, "More actions"));
            (menu.Items.FirstOrDefault(i => i.Text?.Split('\t')[0] == text).Click ?? throw new Exception($"no {text} in {string.Join(", ", menu.Items.Select(i => i.Text))}"))();
            await Frames(150);
        }
    }

    static async Task<PopupMenu> MenuOf(Func<Task> open)
    {
        PopupMenu? menu = null;
        PopupMenu.Shown = m => menu = m;
        try { await open(); await Frames(); } finally { PopupMenu.Shown = null; }
        return menu ?? throw new Exception("no menu");
    }

    static async Task<ViewerTest> OpenViewer(IReadOnlyList<PictureItem> pictures, int index = 0)
    {
        ViewerView? view = null;
        var window = await Opened(() => { view = new ViewerView(pictures, index); ToolWindow.Show("Viewer", view, new Size(900, 600)).ClosingRequested += view.Closing; });
        await WaitFor(() => view!.Picture is not null, "the picture"); await Frames();
        return new ViewerTest(window, view!);
    }

    static List<PictureItem> Plates(int count, List<int>? loaded = null, params int[] broken) =>
        [.. Enumerable.Range(1, count).Select(n => new PictureItem($"Plate {n}", () => { loaded?.Add(n); return Task.FromResult(broken.Contains(n) ? null : Plate(n)); }))];

    static async Task ViewerScenarios()
    {
        await TestAsync("ui pictures: the viewer pages through pictures and skips what cannot be read", async () =>
        {
            var t = await OpenViewer(Plates(5, null, 3), 1);
            await t.Shows(2); await Frames(400);
            var cell = Named(t.Window, "Picture 5").GetBoundingRect(); Equal(new Size(48, 36), cell.Size);
            await WaitFor(() => Close(t.Window.Framebuffer!.Sample((int)cell.Center.X + 14, (int)cell.Center.Y + 8), PlateColor(5)), "the small picture"); Save(t.Window, "viewer");
            await Stroke(t.Window, PhysicalKey.ArrowRight); await t.Shows(4); await Stroke(t.Window, PhysicalKey.ArrowRight); await t.Shows(5); await Stroke(t.Window, PhysicalKey.ArrowRight); await t.Shows(1);
            await Stroke(t.Window, PhysicalKey.ArrowLeft); await t.Shows(5); await Push(t.Window, "Previous picture"); await t.Shows(4); await Push(t.Window, "Next picture"); await t.Shows(5);
            await Push(t.Window, "Picture 2"); await t.Shows(2); Equal(1, t.View.Index);
            await Push(t.Window, "Picture 3"); await t.Shows(4);
            await Stroke(t.Window, PhysicalKey.KeyF); True(!Has(t.Window, "Row of small pictures")); await t.Choose("Row of small pictures"); True(Has(t.Window, "Row of small pictures"));
            await Stroke(t.Window, PhysicalKey.Escape); True(t.Window.IsClosed);

            var single = await OpenViewer([new PictureItem("Wide", () => Task.FromResult<Bitmap?>(Plate(7, 3000, 700)))]);
            True(!Has(single.Window, "Next picture") && !Has(single.Window, "Row of small pictures"), "nothing to page");
            Equal(ZoomFit.Height, single.View.Stage.Fit); await Stroke(single.Window, PhysicalKey.ArrowRight); T.Near(140, single.View.Stage.Scroll.X, 1); await Stroke(single.Window, PhysicalKey.ArrowLeft); T.Near(0, single.View.Stage.Scroll.X, 1);
            await Stroke(single.Window, PhysicalKey.Space); True(single.Window.IsClosed);
        });
        await TestAsync("ui pictures: the viewer holds few pictures in memory", async () =>
        {
            var loaded = new List<int>();
            var plates = new WeakReference?[201];
            List<PictureItem> pictures = [.. Enumerable.Range(1, 200).Select(n => new PictureItem($"Plate {n}", () => { loaded.Add(n); var plate = Plate(n, 800, 600); plates[n] = new WeakReference(plate); return Task.FromResult<Bitmap?>(plate); }))];
            var t = await OpenViewer(pictures);
            await Frames(1200);
            True(loaded.Distinct().Count() is > 3 and < 40, $"only what is seen is read: {string.Join(",", loaded)}"); True(LazyThumb.Held is > 3 and < 40, $"{LazyThumb.Held}");
            for (int n = 2; n <= 30; n++) { await Stroke(t.Window, PhysicalKey.ArrowRight); await t.Shows(n); }
            await Frames(2500); True(LazyThumb.Held < 40, $"{LazyThumb.Held} small pictures");
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            int alive = plates.Count(p => p is { IsAlive: true }); True(alive <= 6, $"{alive} full pictures are still in memory");
            CloseAll(); await Frames(200); Equal(0, LazyThumb.Held);
        });
        await TestAsync("ui pictures: the viewer turns, flips and restores without touching the file", () => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            using var picture = Article();
            var path = await ImageActions.WriteAsync(picture, Path.Combine(folder, "source.png")); var before = File.ReadAllBytes(path);
            var t = await OpenViewer([new PictureItem("source.png", () => ImageActions.LoadAsync(path), path), new PictureItem("two", () => Task.FromResult<Bitmap?>(Plate(2)))]);
            using var right = picture.RotateClockwise(); using var left = picture.RotateCounterClockwise(); using var mirrored = picture.FlipHorizontal();
            await Stroke(t.Window, PhysicalKey.KeyR); await Frames(150); SamePixels(right, t.View.Picture!, "R");
            await Stroke(t.Window, PhysicalKey.ArrowRight); await t.Shows(2); await Stroke(t.Window, PhysicalKey.ArrowLeft); await Frames(150); SamePixels(right, t.View.Picture!, "kept while paging");
            await t.Choose("Back to the original"); SamePixels(picture, t.View.Picture!, "restored");
            await Stroke(t.Window, PhysicalKey.KeyR, Shift); await Frames(150); SamePixels(left, t.View.Picture!, "Shift+R"); await t.Choose("Rotate right"); SamePixels(picture, t.View.Picture!, "and back");
            await t.Choose("Rotate left"); SamePixels(left, t.View.Picture!, "menu"); await t.Choose("Rotate right"); await Stroke(t.Window, PhysicalKey.KeyH); await Frames(150); SamePixels(mirrored, t.View.Picture!, "H"); await t.Choose("Flip horizontally"); SamePixels(picture, t.View.Picture!, "flipped twice");
            True(before.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "the file is unchanged");
            var launcher = s_platform.HeadlessLauncher; int files = launcher.LaunchFileCalls.Count, reveals = launcher.RevealCalls.Count;
            await t.Choose("Open in the default app"); Equal(files + 1, launcher.LaunchFileCalls.Count); await t.Choose("Show in folder"); Equal(path, launcher.RevealCalls[reveals]);
            t.Window.Close(); True(t.Window.IsClosed, "turning alone needs no question");
        }));
        await TestAsync("ui pictures: text in the viewer is chosen, copied and let go", async () =>
        {
            using var wide = Article();
            var t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(wide)), new PictureItem("b", () => Task.FromResult<Bitmap?>(Plate(2)))]); var w = t.Window;
            True(t.View.Text is null); await Push(w, "Select text in the picture"); await WaitFor(() => t.View.Text is not null, "the text", 20); await Frames();
            var place = t.View.Stage.Place; float zoom = place.Width / wide.Width; Point At(float x, float y) => new(place.X + x * zoom, ViewerView.HeaderHeight + place.Y + y * zoom);
            await Twice(w, At(60, 33)); Equal("Release", t.View.Text!.SelectedText); Save(w, "viewer-text"); await Stroke(w, PhysicalKey.KeyC, Ctrl); Equal("Release", await Copied());
            await Stroke(w, PhysicalKey.KeyA, Ctrl); True(t.View.Text.SelectedText.Contains("Download now")); await Stroke(w, PhysicalKey.Escape); True(!w.IsClosed && !t.View.Text.HasSelection, "Esc lets go of the text first");
            await Stroke(w, PhysicalKey.KeyC, Ctrl); await Frames(300); Equal(620, (await s_platform.Clipboard.GetImageAsync())?.Width, "without a choice the picture is copied");
            await Stroke(w, PhysicalKey.ArrowRight); await WaitFor(() => t.View.Index == 1, "the next picture"); True(t.View.Text is null || t.View.Text.SelectedText.Length == 0); await Stroke(w, PhysicalKey.ArrowLeft); await WaitFor(() => t.View is { Index: 0, Text: not null }, "the text again", 20);
            await Stroke(w, PhysicalKey.KeyX); True(t.View.Text is null, "off"); CloseAll(); Toast.Close();
        });
        await TestAsync("ui pictures: the viewer copies, pins, stores and saves", () => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            using var picture = Article();
            var t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(picture))]);
            var w = t.Window; var clipboard = s_platform.Clipboard; var storage = s_platform.HeadlessStorageProvider;
            using var turned = picture.RotateClockwise(); await Stroke(w, PhysicalKey.KeyR); await Frames(150);
            async Task CopiedPicture(string what) { await Frames(150); SamePixels(turned, (await clipboard.GetImageAsync())!, what); await clipboard.ClearAsync(); }
            await Push(w, "Copy ("); await CopiedPicture("button"); await Stroke(w, PhysicalKey.KeyC, Ctrl); await CopiedPicture("key"); await t.Choose("Copy"); await CopiedPicture("menu");
            int pins = App.Controller.Pins.Count; await Push(w, "Pin to desktop"); await Stroke(w, PhysicalKey.KeyP); await t.Choose("Pin to desktop"); Equal(pins + 3, App.Controller.Pins.Count);
            int shelf = OpenMSnip.Shelf.Library.Shelf.Items.Count; await t.Choose("Add to shelf"); await WaitFor(() => OpenMSnip.Shelf.Library.Shelf.Items.Count == shelf + 1, "the shelf");
            SamePixels(turned, (await ImageActions.LoadAsync(OpenMSnip.Shelf.Library.Shelf.Items[0].Path))!, "stored as a new picture"); OpenMSnip.Shelf.Library.Shelf.Remove([OpenMSnip.Shelf.Library.Shelf.Items[0].Id]);
            foreach (var format in Enum.GetValues<ExportFormat>().Where(PictureCodecs.IsWritable))
            {
                App.Config.ExportFormat = format;
                for (int way = 0; way < 3; way++)
                {
                    var name = $"quick{way}." + format.Extension(); App.Config.FilenameTemplate = $"quick{way}";
                    if (way == 0) await Push(w, "Save ("); else if (way == 1) await Stroke(w, PhysicalKey.KeyS, Ctrl); else await t.Choose("Save");
                    await WaitFor(() => SavedNames(name).Length == 1, name); await Frames(100); await CheckSaved(Path.Combine(folder, name), turned, format);
                }
                foreach (bool key in new[] { false, true })
                {
                    var chosen = Path.Combine(folder, $"chosen{key}." + format.Extension()); File.WriteAllText(chosen, "old"); storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(chosen));
                    if (key) await Stroke(w, PhysicalKey.KeyS, Ctrl | Shift); else await t.Choose("Save as…");
                    await WaitFor(() => new FileInfo(chosen).Length > 3, "the chosen file"); await Frames(100); await CheckSaved(chosen, turned, format);
                }
            }
            var shared = await ShareSheet.WriteAsync(turned, folder); await CheckSaved(shared, turned, ExportFormat.Png);
            File.SetLastWriteTimeUtc(shared, DateTime.UtcNow.AddDays(-2)); await ShareSheet.WriteAsync(turned, folder); True(!File.Exists(shared) || File.GetLastWriteTimeUtc(shared) > DateTime.UtcNow.AddDays(-1), "old shared files are deleted");
            await Stroke(w, PhysicalKey.Enter, Ctrl); await WaitFor(() => w.IsClosed, "the window to close"); await CopiedPicture("copy and close");
        }));
        await TestAsync("ui pictures: drawing in the viewer can go on, is asked about and reaches the owner", async () =>
        {
            using var picture = Article();
            var dialogs = s_platform.Dialogs;
            var t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(picture)), new PictureItem("b", () => Task.FromResult<Bitmap?>(Plate(2)))]);
            var w = t.Window;
            async Task Rectangle(Point from, Point to) { await Stroke(w, PhysicalKey.KeyR); await Drag(w, from, to); }
            await Push(w, "Edit ("); await Frames(100); True(Has(w, "Done (")); Save(w, "viewer-edit");
            await Rectangle(new Point(300, 200), new Point(500, 300)); await Push(w, "Done ("); await Frames(200);
            using var once = t.View.Picture!.Clone(); True(!ImageActions.OpaqueBgra(once).AsSpan().SequenceEqual(ImageActions.OpaqueBgra(picture)), "drawn");
            await Stroke(w, PhysicalKey.KeyE); await Frames(100); True(Has(w, "Undo")); await Stroke(w, PhysicalKey.Escape); await Stroke(w, PhysicalKey.Escape); await Frames(100); SamePixels(once, t.View.Picture!, "left without a change");
            int asked = dialogs.Requests.Count; dialogs.Enqueue(MessageBoxResult.Cancel); await Stroke(w, PhysicalKey.Escape); Equal((asked + 1, false), (dialogs.Requests.Count, w.IsClosed));
            dialogs.Enqueue(MessageBoxResult.Cancel); w.Close(); await Frames(); Equal((asked + 2, false), (dialogs.Requests.Count, w.IsClosed));
            // The marks are still marks: going back to the original takes them away again.
            await Stroke(w, PhysicalKey.KeyE); await Frames(100); await Push(w, "Back to the original"); await Push(w, "Done ("); await Frames(200); SamePixels(picture, t.View.Picture!, "original");
            w.Close(); Equal((asked + 2, true), (dialogs.Requests.Count, w.IsClosed));

            Bitmap? received = null;
            t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(picture)) { Edited = i => received = i }]); w = t.Window;
            await Stroke(w, PhysicalKey.KeyE); await Frames(100); await Rectangle(new Point(300, 200), new Point(500, 300)); await Stroke(w, PhysicalKey.Enter); await Frames(200);
            True(received is not null && ReferenceEquals(received, t.View.Picture), "the owner has it"); w.Close(); True(w.IsClosed, "nothing is lost");
        });
        await TestAsync("ui pictures: the viewer shows a large picture as sharp as a smaller copy, also after zooming", async () =>
        {
            using var picture = Desktop(1600, 1200);
            var t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(picture))]);
            var surface = Tree(t.Window).First(e => e.HasClass("ps-paint"));
            // Every pixel of the visible part. The bars over the picture are left out.
            bool Sharp()
            {
                var (box, place, drawn) = (surface.GetBoundingRect(), t.View.Stage.Place, t.Window.Framebuffer!);
                float zoom = place.Width / picture.Width;
                using var expected = picture.Reduce(zoom, new PixelRect(0, 0, (int)MathF.Round(picture.Width * zoom), (int)MathF.Round(picture.Height * zoom)));
                int left = (int)MathF.Round(box.X + place.X), top = (int)MathF.Round(box.Y + place.Y);
                for (int y = 200; y < 400; y++) for (int x = 250; x < 650; x++) if (x - left >= 0 && x - left < expected.Width && y - top >= 0 && y - top < expected.Height && drawn.Sample(x, y) != expected.Sample(x - left, y - top)) return false;
                return true;
            }
            await WaitFor(Sharp, "the sharp picture"); Save(t.Window, "viewer-sharp");
            float fit = t.View.Stage.Zoom;
            // Without a pause between the steps the graphics card draws, and the sharp copy follows by itself.
            for (int i = 0; i < 4; i++) await Turn(t.Window, new Point(450, 300), 1, Ctrl);
            True(t.View.Stage.Zoom > fit && t.View.Stage.Zoom < 1, $"{t.View.Stage.Zoom}"); await WaitFor(Sharp, "the sharp picture after zooming");
            await Stroke(t.Window, PhysicalKey.Digit0); await WaitFor(Sharp, "the sharp picture in the first size");
            t.Window.Resize(new Size(780, 520), 1); await WaitFor(() => t.View.Stage.Zoom < fit && Sharp(), "the sharp picture in a smaller window");
            CloseAll();
        });
        await TestAsync("ui pictures: keys and buttons of the viewer zoom, and one window is used again", async () =>
        {
            using var picture = Desktop(1600, 1200);
            var t = await OpenViewer([new PictureItem("a", () => Task.FromResult<Bitmap?>(picture))]);
            var stage = t.View.Stage; float fit = stage.Zoom;
            await Stroke(t.Window, PhysicalKey.Equal); T.Near(fit * 1.25, stage.Zoom, 0.001); await Stroke(t.Window, PhysicalKey.Minus); T.Near(fit, stage.Zoom, 0.001);
            await Stroke(t.Window, PhysicalKey.Digit1); Equal(1f, stage.Zoom); await Stroke(t.Window, PhysicalKey.ArrowDown); await Stroke(t.Window, PhysicalKey.End); T.Near(stage.Reach.Height, stage.Scroll.Y, 1); await Stroke(t.Window, PhysicalKey.Home); T.Near(0, stage.Scroll.Y);
            await Stroke(t.Window, PhysicalKey.Digit0); T.Near(fit, stage.Zoom, 0.001); await t.Choose("Real size"); Equal(1f, stage.Zoom); await t.Choose("Whole picture"); T.Near(fit, stage.Zoom, 0.001);
            await Turn(t.Window, new Point(450, 300), 3, Ctrl); True(stage.Zoom > fit * 1.3f, $"{stage.Zoom}"); await Twice(t.Window, new Point(450, 300)); T.Near(fit, stage.Zoom, 0.001);
            await Stroke(t.Window, PhysicalKey.Digit1); var at = stage.Scroll; await Drag(t.Window, new Point(450, 300), new Point(350, 250)); T.Near(at.X + 100, stage.Scroll.X, 2); T.Near(at.Y + 50, stage.Scroll.Y, 2);
            CloseAll();

            int Windows() => s_platform.Windows.Count(o => !((HeadlessWindow)o).IsClosed);
            int before = Windows();
            var w = await Opened(() => PictureViewer.Show([new PictureItem("a", () => Task.FromResult<Bitmap?>(picture))])); await Frames(200);
            PictureViewer.Show(Plates(3), 2); await Frames(300); Equal(before + 1, Windows()); True(Has(w, "Picture 3")); Save(w, "viewer-again");
            CloseAll(); await Frames(50);
            True(PictureViewer.Current is (null, null), "a closed window does not keep its pictures");
        });
    }

    // ---- the history ----

    /// <summary>All texts of a window.</summary>

    /// <summary>Runs with a history of its own content and takes that away again.</summary>
    static async Task WithHistory(int count, Func<Task> action)
    {
        var history = OpenMSnip.Shelf.Library.History;
        int limit = history.Limit;
        history.Remove(history.Items.Select(i => i.Id)); history.Limit = Math.Max(limit, count);
        try
        {
            for (int n = 1; n <= count; n++) { using var plate = Plate(n, 300 + n, 200); await OpenMSnip.Shelf.Library.AddPictureAsync(history, plate); }
            await action();
        }
        finally { CloseAll(); history.Remove(history.Items.Select(i => i.Id)); history.Limit = limit; }
    }

    static async Task HistoryScenarios()
    {
        await TestAsync("ui pictures: the history holds only the cards in view", () => WithHistory(120, async () =>
        {
            var items = OpenMSnip.Shelf.Library.History.Items;
            var w = await Opened(OpenMSnip.Shelf.HistoryView.Show); await WaitFor(() => LazyThumb.Held > 11, "the small pictures"); await Frames(300);
            List<Element> Cards() => [.. Tree(w).Where(e => e.HasClass("hs-card"))];
            bool Seen(int index) => Tree(w).FirstOrDefault(e => e.AriaLabel == items[index].Name)?.GetBoundingRect() is { } r && r.Y > 40 && r.Bottom < w.Framebuffer!.Height && Close(w.Framebuffer.Sample((int)r.Center.X, (int)r.Center.Y), PlateColor(120 - index));
            True(Cards().Count is > 11 and < 32, $"{Cards().Count} cards"); Equal(4, Cards().Count(c => c.GetBoundingRect().Y == Cards()[0].GetBoundingRect().Y), "cards side by side"); True(Seen(0) && Seen(3) && Seen(4), "the newest pictures");
            for (int i = 0; i < 80 && !Has(w, items[^1].Name); i++) await Turn(w, new Point(400, 300), -1);
            for (int i = 0; i < 5; i++) await Turn(w, new Point(400, 300), -1);
            await WaitFor(() => Seen(119), "the oldest picture"); await Frames(300); Save(w, "history-end");
            True(!Has(w, items[0].Name), "the first card is gone"); True(Cards().Count < 32 && LazyThumb.Held < 32, $"{Cards().Count} cards, {LazyThumb.Held} small pictures");
            // Removing keeps the place, and an empty history says so.
            await Click(w, Named(w, items[^1].Name).GetBoundingRect().Center); await Push(w, "Delete"); await Frames(200); True(!Has(w, items[^1].Name) && Has(w, items[^2].Name));
            OpenMSnip.Shelf.Library.History.Remove(items.Select(i => i.Id)); await WaitFor(() => Words(w).Contains("New screenshots appear here") && LazyThumb.Held == 0, "the empty history");
            await OpenMSnip.Shelf.Library.AddPictureAsync(OpenMSnip.Shelf.Library.History, Plate(1)); await WaitFor(() => LazyThumb.Held == 1, "a new picture"); CloseAll(); await Frames(200); Equal(0, LazyThumb.Held);
        }));
        await TestAsync("ui pictures: cards of the history show the size and offer every action", () => WithHistory(3, () => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder); App.Config.ExportFormat = ExportFormat.Png; App.Config.FilenameTemplate = "shot";
            var history = OpenMSnip.Shelf.Library.History; var clipboard = s_platform.Clipboard; var storage = s_platform.HeadlessStorageProvider;
            var w = await Opened(OpenMSnip.Shelf.HistoryView.Show); await Frames(500);
            // The newest comes first: picture 3 is on the first card.
            var item = history.Items[1]; using var picture = (await ImageActions.LoadAsync(item.Path))!;
            True(Words(w).Contains("303 × 200") && Words(w).Contains("301 × 200"), Words(w));
            async Task Hover() { var r = Named(w, item.Name).GetBoundingRect(); Pointer(w, RawPointerEventType.Move, new Point(r.X + 20, r.Y + 20)); await Frames(100); }
            async Task Choose(string text) { await Hover(); (await MenuOf(() => Push(w, "More actions"))).Items.First(i => i.Text == text).Click!(); await Frames(150); }
            async Task CopiedPicture(string what) => SamePixels(picture, await CopiedImage(), what);
            await Hover(); Save(w, "history-card");
            await Push(w, "Copy"); await CopiedPicture("button"); await Choose("Copy"); await CopiedPicture("menu");
            var card = Named(w, item.Name).GetBoundingRect(); await DoubleClick(w, new Point(card.X + 40, card.Y + 40)); await CopiedPicture("double click");
            int pins = App.Controller.Pins.Count; await Hover(); await Push(w, "Pin to desktop"); await Frames(150); await Choose("Pin to desktop"); Equal(pins + 2, App.Controller.Pins.Count);
            await Choose("Save"); await WaitFor(() => SavedNames("shot.png").Length == 1, "the file"); await Frames(100); await CheckSaved(Path.Combine(folder, "shot.png"), picture, ExportFormat.Png);
            var chosen = Path.Combine(folder, "chosen.png"); File.WriteAllText(chosen, "old"); storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(chosen)); await Choose("Save as…");
            await WaitFor(() => new FileInfo(chosen).Length > 3, "the chosen file"); await Frames(100); await CheckSaved(chosen, picture, ExportFormat.Png);
            await Choose("Show in folder"); Equal(item.Path, s_platform.HeadlessLauncher.RevealCalls[^1]);
            var shelf = OpenMSnip.Shelf.Library.Shelf; int before = shelf.Items.Count; await Choose("Add to shelf"); await WaitFor(() => shelf.Items.Count == before + 1, "the shelf"); shelf.Remove([shelf.Items[0].Id]);

            await Hover(); var viewer = await OpenedBy(() => Push(w, "Open in the viewer")); await WaitFor(() => Words(viewer).Contains("302 × 200"), "picture 2");
            True(Words(viewer).Contains("2 / 3"), Words(viewer)); viewer.Close();
            await Hover(); var editor = await OpenedBy(() => Push(w, "Edit")); await Push(editor, "Flip horizontally"); await Frames(150); await Push(editor, "Done ("); await Frames(200);
            using (var mirrored = picture.FlipHorizontal()) SamePixels(mirrored, (await clipboard.GetImageAsync())!, "edited"); Equal(picture.Size, (await ImageActions.LoadAsync(item.Path))!.Size);
            await Hover(); await Push(w, "Delete"); await Frames(150); Equal(2, history.Items.Count); True(!File.Exists(item.Path)); item = history.Items[1]; await Choose("Delete"); Equal(1, history.Items.Count);
        })));
    }

    static string? TitleOf(HeadlessWindow w) => ((DesktopApplicationLifetime)Application.Current!.Lifetime!).Windows.FirstOrDefault(x => ReferenceEquals(x.Host?.Window, w))?.Title;

    /// <summary>The window that an action opens after some work. Messages do not count.</summary>
    static async Task<HeadlessWindow> OpenedBy(Func<Task> action)
    {
        var before = s_platform.Windows.ToList();
        await action();
        HeadlessWindow? window = null;
        await WaitFor(() => (window = s_platform.Windows.Except(before).FirstOrDefault(w => !w.IsClosed && TitleOf(w) != "OpenMSnip")) is not null, "a window");
        await Frames(400);
        return window!;
    }

    // ---- joining pictures ----

    static async Task<(HeadlessWindow Window, OpenMSnip.Shelf.CollageView View)> OpenCollage(params Bitmap[] images)
    {
        OpenMSnip.Shelf.CollageView? view = null;
        var window = await Opened(() => { view = new OpenMSnip.Shelf.CollageView(images); ToolWindow.Show("Join", view, new Size(1060, 700)).ClosingRequested += view.Closing; });
        return (window, view!);
    }

    /// <summary>Runs with the usual options and puts those of the user back.</summary>
    static async Task WithCollage(Func<Task> action)
    {
        var options = App.Config.Collage;
        App.Config.Collage = new() { Shadow = false };
        try { await action(); } finally { CloseAll(); await Frames(50); App.Config.Collage = options; }
    }

    static bool Close(Rgb a, Rgb b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 9;
    /// <summary>The picture in the clipboard, which is empty afterwards: the headless one keeps an old picture beside a new text.</summary>
    static async Task<Bitmap> CopiedImage()
    {
        await WaitFor(() => ((HeadlessClipboard)s_platform.Clipboard).Image is not null, "a picture in the clipboard");
        var image = (await s_platform.Clipboard.GetImageAsync())!;
        await s_platform.Clipboard.ClearAsync();
        return image;
    }

    /// <summary>Two clicks so close together that AwAUI counts them as one double click. Those of "Twice" are a second apart on its clock.</summary>
    static async Task DoubleClick(HeadlessWindow w, Point at)
    {
        s_time += TimeSpan.FromSeconds(1);
        Pointer(w, RawPointerEventType.Move, at);
        for (int i = 0; i < 2 && !w.IsClosed; i++) { Pointer(w, RawPointerEventType.Down, at, PointerButtons.Left, PointerButtons.Left); Pointer(w, RawPointerEventType.Up, at, PointerButtons.Left); }
        await Frames();
    }

    static async Task Pick(HeadlessWindow w, string box, string option)
    {
        await Push(w, box); await Frames(200);
        var found = Tree(w).Where(e => e.HasClass("aw-combobox-item")).FirstOrDefault(e => All(e).OfType<TextElement>().Any(t => t.Content == option)) ?? throw new Exception($"no \"{option}\" in \"{box}\"");
        await Click(w, found.GetBoundingClientRect().Center); await Frames(200);
    }

    static async Task CollageScenarios()
    {
        await TestAsync("ui pictures: the joined picture is copied, saved, pinned and kept in the history", () => WithHistory(0, () => WithCollage(() => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            var history = OpenMSnip.Shelf.Library.History; var storage = s_platform.HeadlessStorageProvider;
            Bitmap[] images = [Plate(1), Plate(2, 300, 240)];
            var (w, view) = await OpenCollage(images);
            using var expected = Collage.Render(images, view.Options);
            True(Words(w).Contains($"{expected.Width} × {expected.Height} px"), "the size is told"); await Frames(400); Save(w, "collage-new");
            Rgb At(string name, float x = 0.5f, float y = 0.5f) { var r = Named(w, name).GetBoundingRect(); return w.Framebuffer!.Sample((int)(r.X + r.Width * x), (int)(r.Y + r.Height * y)); }
            True(Close(At("Joined picture", 0.3f), PlateColor(1)) && Close(At("Joined picture", 0.75f), PlateColor(2)), "the preview shows both pictures"); True(Close(At("White"), new(255, 255, 255)) && Close(At("Dark"), new(24, 26, 32)), "colors to choose from");
            await Push(w, "Copy ("); SamePixels(expected, await CopiedImage(), "button"); Equal(1, history.Items.Count); SamePixels(expected, (await ImageActions.LoadAsync(history.Items[0].Path))!, "in the history");
            await Stroke(w, PhysicalKey.KeyC, Ctrl); SamePixels(expected, await CopiedImage(), "key"); Equal(1, history.Items.Count, "the same one is not kept twice");
            foreach (var format in Enum.GetValues<ExportFormat>().Where(PictureCodecs.IsWritable))
            {
                App.Config.ExportFormat = format;
                foreach (bool key in new[] { false, true })
                {
                    var name = $"quick{key}." + format.Extension(); App.Config.FilenameTemplate = $"quick{key}";
                    if (key) await Stroke(w, PhysicalKey.KeyS, Ctrl); else await Push(w, "Save (");
                    await WaitFor(() => SavedNames(name).Length == 1, name); await Frames(150); await CheckSaved(Path.Combine(folder, name), expected, format);
                    var chosen = Path.Combine(folder, $"chosen{key}." + format.Extension()); File.WriteAllText(chosen, "old"); storage.EnqueueSaveFile(await storage.TryGetFileFromPathAsync(chosen));
                    if (key) await Stroke(w, PhysicalKey.KeyS, Ctrl | Shift); else await Push(w, "Save as…");
                    await WaitFor(() => new FileInfo(chosen).Length > 3, "the chosen file"); await Frames(150); await CheckSaved(chosen, expected, format);
                }
            }
            await Push(w, "Size 200 %"); var twice = Collage.OutputSize([.. images.Select(i => i.Size)], view.Options); True(Words(w).Contains($"{twice.Width} × {twice.Height} px")); Equal(expected.Width * 2, twice.Width);
            await Push(w, "Copy ("); Equal(twice, (await CopiedImage()).Size); Equal(2, history.Items.Count); await Push(w, "Size 50 %"); await Push(w, "Copy ("); Equal(new PixelSize((expected.Width + 1) / 2, (expected.Height + 1) / 2), (await CopiedImage()).Size);
            int pins = App.Controller.Pins.Count; await Push(w, "Pin to desktop"); await WaitFor(() => w.IsClosed, "the window to close"); Equal((pins + 1, 3), (App.Controller.Pins.Count, history.Items.Count), "what was copied before is not kept a second time");
        }))));
        await TestAsync("ui pictures: pictures are added to a collage in every way", () => WithHistory(3, () => WithCollage(() => WithSaveFolder(async folder =>
        {
            Directory.CreateDirectory(folder);
            var clipboard = s_platform.Clipboard; var storage = s_platform.HeadlessStorageProvider;
            var file = await storage.TryGetFileFromPathAsync(await ImageActions.WriteAsync(Plate(5), Path.Combine(folder, "a.png"))); var note = Path.Combine(folder, "a.txt"); File.WriteAllText(note, "text");
            string Shown(OpenMSnip.Shelf.CollageView v) => string.Join(",", v.Pictures.Select(p => Enumerable.Range(1, 9).First(n => p.Sample(p.Width - 3, p.Height - 3) == PlateColor(n))));
            var (w, view) = await OpenCollage(); True(Words(w).Contains("Pictures: 0") && !Named(w, "Copy (").HasClass("on"), "empty");
            await Stroke(w, PhysicalKey.KeyC, Ctrl);
            storage.EnqueueOpenFile(file); await Push(w, "Add pictures"); await WaitFor(() => view.Pictures.Count == 1, "the chosen file");
            w.SendDragOver(new DataTransfer { Files = [file!] }, new Point(300, 300)); await Frames(); w.SendDrop(new DataTransfer { Files = [file!, (await storage.TryGetFileFromPathAsync(note))!] }, new Point(300, 300)); await WaitFor(() => view.Pictures.Count == 2, "the dropped file"); await Frames(150); Equal(2, view.Pictures.Count, "a text file is no picture");
            await clipboard.SetImageAsync(Plate(6)); await Stroke(w, PhysicalKey.KeyV, Ctrl); await WaitFor(() => view.Pictures.Count == 3, "the copied picture");
            await clipboard.SetFilesAsync([file!]); await Push(w, "Add from the clipboard"); await WaitFor(() => view.Pictures.Count == 4, "the copied file");
            await clipboard.ClearAsync(); await clipboard.SetTextAsync("only text"); await Push(w, "Add from the clipboard"); await Frames(150); Equal("5,5,6,5", Shown(view));
            var recent = await MenuOf(() => Push(w, "Add a recent screenshot")); Equal(3, recent.Items.Count()); True(recent.Items.ElementAt(1).Text!.EndsWith("302 × 200"), recent.Items.ElementAt(1).Text!); recent.Items.ElementAt(1).Click!(); await WaitFor(() => view.Pictures.Count == 5, "the screenshot"); Equal("5,5,6,5,2", Shown(view));
            Save(w, "collage-added"); CloseAll();

            var last = await Opened(() => OpenMSnip.Shelf.CollageView.Show([])); await WaitFor(() => Words(last).Contains("Pictures: 2"), "the last two screenshots"); await Push(last, "Copy ("); using var started = Collage.Render([Plate(2, 302, 200), Plate(3, 303, 200)], App.Config.Collage); SamePixels(started, await CopiedImage(), "the older one first"); last.Close();
            var shelf = OpenMSnip.Shelf.Library.Shelf; var text = shelf.AddText("A note for the picture").Item; await OpenMSnip.Shelf.Library.AddPictureAsync(shelf, Plate(4)); var picture = shelf.Items[0];
            var mixed = await OpenedBy(() => { OpenMSnip.Shelf.Library.OpenCollage([picture, text]); return Task.CompletedTask; }); await WaitFor(() => Words(mixed).Contains("Pictures: 2"), "a text becomes a picture"); await Frames(300); Save(mixed, "collage-note"); shelf.Remove([picture.Id, text.Id]);
        }))));
        await TestAsync("ui pictures: single pictures of a collage are changed, moved and removed", () => WithCollage(async () =>
        {
            Bitmap[] images = [Article(), Plate(2), Plate(3)];
            var (w, view) = await OpenCollage(images);
            Point Card(int n) => Named(w, $"Picture {n}").GetBoundingClientRect().Center;
            async Task Choose(string text) { (await MenuOf(() => Push(w, "More actions"))).Items.First(i => i.Text == text).Click!(); await Frames(250); }
            await Click(w, Card(1));
            using var right = images[0].RotateClockwise(); using var mirrored = images[0].FlipHorizontal();
            await Choose("Rotate right"); SamePixels(right, view.Pictures[0], "rotated"); await Choose("Rotate left"); SamePixels(images[0], view.Pictures[0], "and back"); await Choose("Flip horizontally"); SamePixels(mirrored, view.Pictures[0], "flipped");
            await Choose("Back to the original"); True(ReferenceEquals(images[0], view.Pictures[0]));
            await Push(w, "Edit this picture"); await Frames(150); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(400, 250), new Point(600, 350)); await Stroke(w, PhysicalKey.Enter); await Frames(300);
            var drawn = view.Pictures[0]; True(!ReferenceEquals(images[0], drawn) && drawn.Size == images[0].Size, "drawn on");
            await Push(w, "Edit this picture"); await Frames(150); True(Has(w, "Back to the original")); await Push(w, "Undo"); await Stroke(w, PhysicalKey.Escape); await Stroke(w, PhysicalKey.Escape); await Frames(100); if (!Has(w, "Edit this picture")) await Stroke(w, PhysicalKey.Escape); await Frames(150);
            True(ReferenceEquals(drawn, view.Pictures[0]), "left without a change"); await Choose("Crop"); True(Has(w, "Crop frame")); await Stroke(w, PhysicalKey.Enter); await Frames(250); await Stroke(w, PhysicalKey.Enter); await Frames(250);
            Equal(new PixelSize(560, 240), view.Pictures[0].Size, "a tenth of the short side is cut off all around, as the frame proposes");
            // Moving with the buttons and with the mouse.
            var cropped = view.Pictures[0]; await Push(w, "Move to the back"); True(ReferenceEquals(cropped, view.Pictures[1])); await Push(w, "Move to the front"); True(ReferenceEquals(cropped, view.Pictures[0]));
            await Drag(w, Card(1), Card(3)); await Frames(200); True(ReferenceEquals(cropped, view.Pictures[2]) && ReferenceEquals(images[1], view.Pictures[0]), "dragged to the end"); Save(w, "collage-moved");
            using (var expected = Collage.Render(view.Pictures, view.Options)) { await Push(w, "Copy ("); SamePixels(expected, await CopiedImage(), "in the new order"); }
            // The viewer pages through the pictures and brings changes back.
            var viewer = await OpenedBy(() => DoubleClick(w, Card(1))); await WaitFor(() => Words(viewer).Contains("1 / 3"), "the viewer"); await Stroke(viewer, PhysicalKey.KeyR); await WaitFor(() => view.Pictures[0].Size == new PixelSize(240, 400), "the turned picture"); viewer.Close();
            await Click(w, Card(2)); await Push(w, "Remove"); Equal(2, view.Pictures.Count); await Click(w, Card(1)); await Stroke(w, PhysicalKey.Delete); Equal(1, view.Pictures.Count);
            var dialogs = s_platform.Dialogs; int asked = dialogs.Requests.Count; dialogs.Enqueue(MessageBoxResult.Cancel); await Push(w, "Remove all pictures"); await Frames(100); Equal((asked + 1, 1), (dialogs.Requests.Count, view.Pictures.Count), "it was changed, so it is asked"); await Push(w, "Remove all pictures"); await Frames(100); Equal(0, view.Pictures.Count);
        }));
        await TestAsync("ui pictures: every option of a collage is used and remembered", () => WithCollage(async () =>
        {
            Bitmap[] images = [Plate(1), Plate(2, 200, 300), Plate(3)];
            var (w, view) = await OpenCollage(images);
            foreach (var (box, option, wanted) in new (string, string, Func<CollageOptions, CollageOptions>)[]
            {
                ("Arrangement", "Grid", o => o with { Layout = CollageLayout.Grid }), ("Columns", "3", o => o with { Columns = 3 }), ("Sizes", "Original, centered", o => o with { Fit = CollageFit.Center }), ("Shape", "16:9", o => o with { Aspect = BackdropAspect.Ratio16x9 }),
                ("Spacing", "Close together", o => o with { Spacing = CollageSpacing.Flush }), ("Spacing", "Wide", o => o with { Spacing = CollageSpacing.Show }), ("Labels", "Before and after", o => o with { Badge = CollageBadge.Compare }), ("Watermark", "Across the picture", o => o with { Watermark = new() { Style = WatermarkStyle.Tiled } }),
            })
            {
                var expected = wanted(view.Options); await Pick(w, box, option); Equal(expected, view.Options, box);
            }
            await Frames(400); Save(w, "collage-options");
            using (var expected = Collage.Render(images, view.Options)) { await Push(w, "Copy ("); SamePixels(expected, await CopiedImage(), "with these options"); }
            await Push(w, "Watermark text"); await Stroke(w, PhysicalKey.KeyA, Ctrl); w.TypeText("Mine"); await Frames(150); Equal("Mine", view.Options.Watermark.Text);
            await s_platform.Clipboard.ClearAsync(); await Stroke(w, PhysicalKey.KeyC, Ctrl); await Frames(200); True(view.Options.Watermark.Text == "Mine" && await s_platform.Clipboard.GetImageAsync() is null, "Ctrl+C belongs to the text box");
            await Push(w, "Transparent"); Equal(CollageBackground.None, view.Options.Background); await Push(w, "More colors"); await Push(w, "Obsidian"); Equal<CollageBackground>(new CollageBackground.Gradient(CollageGradient.Obsidian), view.Options.Background); await Push(w, "Slate"); Equal<CollageBackground>(new CollageBackground.Solid(new(30, 41, 59)), view.Options.Background);
            Save(w, "collage-colors"); await Push(w, "More colors");
            await Push(w, "Soft shadow"); True(view.Options.Shadow);
            await Pick(w, "Spacing", "Own values"); var slider = Named(w, "Border").GetBoundingClientRect(); await Click(w, new Point(slider.X + slider.Width * 0.75f, slider.Center.Y)); True(view.Options.Padding is > 75 and < 105, $"{view.Options.Padding}"); await DoubleClick(w, Named(w, "Border").GetBoundingClientRect().Center); Equal(32, view.Options.Padding, "a double click brings the usual value back");
            for (int i = 0; i < 20 && Named(w, "Bring the usual style back").GetBoundingClientRect().Bottom > 690; i++) await Turn(w, new Point(794, 400), -1);
            Save(w, "collage-end"); await Push(w, "Bring the usual style back"); Equal(new CollageOptions { Watermark = new() { Text = "Mine" } }, view.Options);
            await Pick(w, "Arrangement", "One below the other"); var kept = view.Options; w.Close(); await Frames(100); Equal(kept, App.Config.Collage); Equal(kept, AppConfig.Parse(App.Config.ToJson()).Collage);
        }));
        await TestAsync("ui pictures: drawing on the joined picture can go on and is put aside when the arrangement changes", () => WithCollage(async () =>
        {
            Bitmap[] images = [Plate(1), Plate(2)];
            var (w, view) = await OpenCollage(images); var dialogs = s_platform.Dialogs;
            using var joined = Collage.Render(images, view.Options);
            await Push(w, "Draw on the joined picture"); await WaitFor(() => Has(w, "Done ("), "the editor"); await Frames(150); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(400, 250), new Point(650, 350)); await Stroke(w, PhysicalKey.Enter); await Frames(300); Save(w, "collage-drawn");
            await Push(w, "Copy ("); var drawn = await CopiedImage(); Equal(joined.Size, drawn.Size); True(!ImageActions.OpaqueBgra(joined).AsSpan().SequenceEqual(ImageActions.OpaqueBgra(drawn)), "with the drawing");
            // Another size keeps the drawing, another arrangement puts it aside until it is brought back.
            await Push(w, "Size 200 %"); await Push(w, "Copy ("); Equal(new PixelSize(joined.Width * 2, joined.Height * 2), (await CopiedImage()).Size); await Push(w, "Size 100 %");
            await Pick(w, "Arrangement", "One below the other"); await Push(w, "Copy ("); using (var below = Collage.Render(images, view.Options)) SamePixels(below, await CopiedImage(), "without the drawing");
            await Pick(w, "Arrangement", "Side by side"); await Push(w, "Draw on the joined picture"); await WaitFor(() => Has(w, "Done ("), "the editor"); await Frames(150); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(400, 250), new Point(650, 350)); await Stroke(w, PhysicalKey.Enter); await Frames(300);
            await Pick(w, "Labels", "1, 2, 3"); HeadlessWindow? message = null; await WaitFor(() => (message = s_platform.Windows.FirstOrDefault(m => !m.IsClosed && TitleOf(m) == "OpenMSnip" && Has(m, "Restore the drawing"))) is not null, "the message"); await Push(message!, "Restore the drawing"); await Frames(200); await Push(w, "Copy ("); SamePixels(drawn, await CopiedImage(), "brought back"); Equal(CollageBadge.None, view.Options.Badge, "with its arrangement");
            await Push(w, "Draw on the joined picture"); await WaitFor(() => Has(w, "Done ("), "the editor"); await Frames(150); await Push(w, "Undo"); await Push(w, "Back to the original"); await Push(w, "Done ("); await Frames(200); await Push(w, "Copy ("); SamePixels(joined, await CopiedImage(), "the original again");
            await Push(w, "Draw on the joined picture"); await WaitFor(() => Has(w, "Done ("), "the editor"); await Frames(150); await Stroke(w, PhysicalKey.KeyR); await Drag(w, new Point(400, 250), new Point(650, 350)); await Stroke(w, PhysicalKey.Enter); await Frames(300);
            int asked = dialogs.Requests.Count; dialogs.Enqueue(MessageBoxResult.Cancel); await Stroke(w, PhysicalKey.Escape); Equal((asked + 1, false), (dialogs.Requests.Count, w.IsClosed), "asks before the drawing is lost"); await Push(w, "Copy ("); await Frames(150); await Stroke(w, PhysicalKey.KeyW, Ctrl); True(w.IsClosed, "copied, so nothing is lost");
            (w, view) = await OpenCollage(images); await Frames(300); var viewer = await OpenedBy(() => Click(w, Named(w, "Joined picture").GetBoundingClientRect().Center)); await Frames(200); await Stroke(viewer, PhysicalKey.KeyR); await Frames(200); viewer.Close(); await Push(w, "Copy ("); Equal(new PixelSize(joined.Height, joined.Width), (await CopiedImage()).Size, "what the viewer changed");
        }));
        await TestAsync("ui pictures: windows of their smallest size have room for the Vietnamese texts", () => WithHistory(2, () => WithCollage(async () =>
        {
            L.SetLanguage(AppLanguage.Vietnamese);
            try
            {
                foreach (var (name, size, content) in new (string, Size, Func<Component>)[]
                {
                    ("vi-viewer", new(720, 480), () => new ViewerView(Plates(5), 1)), ("vi-editor", new(840, 480), () => new EditorView(new EditRequest(Article(), 1, "Article"), _ => { })),
                    ("vi-history", new(480, 320), () => new OpenMSnip.Shelf.HistoryView()), ("vi-collage", new(820, 540), () => new OpenMSnip.Shelf.CollageView([Plate(1), Plate(2)])),
                })
                {
                    var w = await Opened(() => ToolWindow.Show(name, content(), size)); await Frames(600); Save(w, name);
                    var buttons = Tree(w).Where(e => e.HasClass("ib")).Select(e => (Name: e.AriaLabel, Box: e.GetBoundingRect())).ToList(); True(buttons.Count > 0, name);
                    foreach (var (label, box) in buttons)
                    {
                        True(box.X >= 0 && box.Right <= size.Width, $"{name}: \"{label}\" at {box}");
                        True(!buttons.Exists(o => o.Name != label && o.Box.Intersect(box) is { Width: > 1, Height: > 1 }), $"{name}: \"{label}\" lies on another button");
                    }
                    CloseAll();
                }
            }
            finally { L.SetLanguage(AppLanguage.English); }
        })));
    }
}
