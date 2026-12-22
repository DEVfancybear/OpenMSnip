using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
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
}
