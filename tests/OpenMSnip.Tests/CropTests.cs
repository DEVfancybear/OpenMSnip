using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using OpenMSnip.Pictures;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>The arithmetic of the crop frame and of zoomed pictures, and how large pictures are drawn.</summary>
public static class CropTests
{
    static readonly Rect s_limit = new(0, 0, 400, 300);

    static void Same(Rect expected, Rect actual, string what)
    {
        True(MathF.Abs(expected.X - actual.X) < 0.02f && MathF.Abs(expected.Y - actual.Y) < 0.02f && MathF.Abs(expected.Width - actual.Width) < 0.02f && MathF.Abs(expected.Height - actual.Height) < 0.02f, $"{what}: expected {expected}, got {actual}");
    }

    public static void Run()
    {
        Test("crop: the first frame leaves a tenth of the shorter side out", () =>
        {
            Same(new Rect(30, 30, 340, 240), CropGeometry.Start(s_limit), "free");
            var square = CropGeometry.Start(s_limit, 1);
            Near(square.Width, square.Height); True(square.Width <= 300 && s_limit.Contains(square.Center));
        });
        Test("crop: every handle keeps the opposite side", () =>
        {
            var frame = new Rect(100, 100, 100, 80);
            foreach (var (handle, to, expected) in new (ResizeHandle, Point, Rect)[]
            {
                (ResizeHandle.TopLeft, new(80, 70), new(80, 70, 120, 110)), (ResizeHandle.Top, new(0, 70), new(100, 70, 100, 110)), (ResizeHandle.TopRight, new(250, 90), new(100, 90, 150, 90)),
                (ResizeHandle.Right, new(260, 0), new(100, 100, 160, 80)), (ResizeHandle.BottomRight, new(150, 150), new(100, 100, 50, 50)), (ResizeHandle.Bottom, new(0, 200), new(100, 100, 100, 100)),
                (ResizeHandle.BottomLeft, new(90, 200), new(90, 100, 110, 100)), (ResizeHandle.Left, new(120, 0), new(120, 100, 80, 80)),
            })
                Same(expected, CropGeometry.Resize(frame, handle, to, s_limit, null, 8), handle.ToString());
        });
        Test("crop: a frame stays inside, keeps a smallest size and turns over", () =>
        {
            var frame = new Rect(100, 100, 100, 80);
            Same(new Rect(100, 100, 300, 200), CropGeometry.Resize(frame, ResizeHandle.BottomRight, new Point(900, 900), s_limit, null, 8), "outside");
            Same(new Rect(100, 100, 8, 80), CropGeometry.Resize(frame, ResizeHandle.Right, new Point(101, 0), s_limit, null, 8), "smallest");
            Same(new Rect(40, 100, 60, 80), CropGeometry.Resize(frame, ResizeHandle.Right, new Point(40, 0), s_limit, null, 8), "turned over");
            // There is no room beyond the edge of the picture.
            Same(new Rect(0, 0, 8, 80), CropGeometry.Resize(new Rect(0, 0, 100, 80), ResizeHandle.Right, new Point(-50, 0), s_limit, null, 8), "at the edge");
        });
        Test("crop: a ratio holds for every handle, also where the room ends", () =>
        {
            foreach (float ratio in new[] { 16f / 9, 4f / 3, 1f })
                foreach (var handle in Geometry.AllHandles)
                    foreach (var to in new Point[] { new(20, 20), new(390, 40), new(200, 290), new(-500, 700), new(150, 140), new(900, 100) })
                    {
                        var frame = CropGeometry.WithRatio(new Rect(100, 100, 100, 80), ratio, s_limit);
                        var r = CropGeometry.Resize(frame, handle, to, s_limit, ratio, 8);
                        Near(ratio, r.Width / r.Height, 0.01, $"{handle} to {to} with {ratio:0.00}: {r}");
                        True(r.X >= -0.01f && r.Y >= -0.01f && r.Right <= 400.01f && r.Bottom <= 300.01f && r.Width >= 7.9f * MathF.Min(1, ratio), $"{handle} to {to}: {r}");
                    }
        });
        Test("crop: another shape keeps the place and the area", () =>
        {
            var r = CropGeometry.WithRatio(new Rect(100, 100, 120, 120), 16f / 9, s_limit);
            Near(160, r.Center.X, 0.1); Near(160, r.Center.Y, 0.1); Near(14400, r.Width * r.Height, 10);
            Same(new Rect(50, 0, 300, 300), CropGeometry.WithRatio(s_limit, 1, s_limit), "the largest square");
        });
        Test("crop: whole pixels inside of the picture", () =>
        {
            Equal(new PixelRect(10, 21, 20, 9), CropGeometry.ToPixels(new Rect(10.4f, 20.6f, 20, 9.2f), new PixelSize(400, 300)));
            Equal(new PixelRect(399, 299, 1, 1), CropGeometry.ToPixels(new Rect(400, 300, 0, 0), new PixelSize(400, 300)));
        });
        Zooming();
        Reduced();
    }

    /// <summary>Fine lines and dots, of which nothing is left when a picture is made smaller in a careless way.</summary>
    static Bitmap Fine(int width, int height)
    {
        var picture = new Bitmap(new PixelSize(width, height), PixelFormat.Bgra8888);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) { var p = picture.GetRow(y).Slice(x * 4, 4); (p[0], p[1], p[2], p[3]) = ((byte)(x % 3 == 0 ? 0 : 250), (byte)(y % 5 == 0 ? 10 : 240), (byte)(x * 31 + y * 17), 255); }
        return picture;
    }

    static void Reduced()
    {
        Test("zoom: a part of a smaller copy is the same as in the whole copy", () =>
        {
            using var picture = Fine(613, 407);
            foreach (float scale in (float[])[0.93f, 0.5f, 0.217f])
            {
                var size = new PixelSize((int)MathF.Round(613 * scale), (int)MathF.Round(407 * scale));
                using var whole = picture.Reduce(scale, new PixelRect(0, 0, size.Width, size.Height));
                foreach (var part in (PixelRect[])[new(0, 0, 20, 30), new(size.Width / 3, size.Height / 2, 41, 27), new(size.Width - 9, size.Height - 5, 9, 5)])
                {
                    using var copy = picture.Reduce(scale, part);
                    Equal(new PixelSize(part.Width, part.Height), copy.Size);
                    for (int y = 0; y < part.Height; y++) True(whole.GetRow(part.Y + y).Slice(part.X * 4, part.Width * 4).SequenceEqual(copy.GetRow(y)[..(part.Width * 4)]), $"{part} at {scale}, row {y}");
                }
            }
        });
        Test("zoom: a picture that is shown smaller is its reduced copy, pixel for pixel", () =>
        {
            using var picture = Fine(900, 700);
            foreach (float display in (float[])[1, 1.5f])
                foreach (float zoom in (float[])[0.7f, 0.413f])
                {
                    // The place is between two pixels of the display, which would blur everything once more.
                    var place = new Rect(20.3f, 10.6f, 900 * zoom / display, 700 * zoom / display);
                    float shown = place.Width / 900 * display;
                    var size = new PixelSize((int)MathF.Round(900 * shown), (int)MathF.Round(700 * shown));
                    using var expected = picture.Reduce(shown, new PixelRect(0, 0, size.Width, size.Height));
                    using var drawn = Pixels.Render(new PixelSize(size.Width + 80, size.Height + 80), display, dc => new PicturePainter(picture, static () => { }).Paint(dc, place, new Rect(0, 0, 2000, 2000), display, checkers: true), Color.Black);
                    int left = (int)MathF.Round(place.X * display), top = (int)MathF.Round(place.Y * display);
                    for (int y = 0; y < size.Height; y += 3) for (int x = 0; x < size.Width; x++) Equal(expected.Sample(x, y), drawn.Sample(left + x, top + y), $"{x},{y} at {zoom}, display {display}");
                    // Nothing looks out from under the picture.
                    for (int y = 0; y < size.Height; y++) Equal(new Rgb(0, 0, 0), drawn.Sample(left + size.Width, top + y), $"right edge at {zoom}, display {display}");
                    for (int x = 0; x < size.Width; x++) Equal(new Rgb(0, 0, 0), drawn.Sample(left + x, top + size.Height), $"lower edge at {zoom}, display {display}");
                }
        });
        Test("zoom: far down in a long picture only the part in view is made smaller", () =>
        {
            using var picture = Fine(1000, 12000);
            var painter = new PicturePainter(picture, static () => { });
            var view = new Rect(0, 0, 800, 500);
            foreach (int from in (int[])[0, 130, 260, 5000, 4700, 9600 - 500])
            {
                using var drawn = Pixels.Render(new PixelSize(800, 500), 1, dc => painter.Paint(dc, new Rect(0, -from, 800, 9600), view, 1), Color.Black);
                using var expected = picture.Reduce(0.8f, new PixelRect(0, from, 800, 500));
                for (int y = 0; y < 500; y += 7) for (int x = 0; x < 800; x += 3) Equal(expected.Sample(x, y), drawn.Sample(x, y), $"{x},{from + y}");
            }
        });
        Test("zoom: a picture in real size or larger, and one of a few pixels, are left to the graphics card", () =>
        {
            using var picture = Fine(120, 90);
            foreach (float zoom in (float[])[1, 3, 0.01f])
            {
                using var drawn = Pixels.Render(new PixelSize(400, 300), 1, dc => new PicturePainter(picture, static () => { }).Paint(dc, new Rect(0, 0, 120 * zoom, 90 * zoom), new Rect(0, 0, 400, 300), 1), Color.Black);
                if (zoom >= 1) for (int i = 0; i < 90; i++) Equal(picture.Sample(i, i), drawn.Sample((int)(i * zoom), (int)(i * zoom)), $"{i} at {zoom}");
            }
        });
    }

    static ZoomStage Stage(int width, int height, Size? view = null, float scale = 1)
    {
        var stage = new ZoomStage();
        stage.Open(new PixelSize(width, height));
        stage.Resize(view ?? new Size(832, 632), scale);
        return stage;
    }

    static void Zooming()
    {
        Test("zoom: pictures open whole, long ones at a width that can be read", () =>
        {
            var small = Stage(400, 300); Equal((1f, ZoomFit.Window), (small.Zoom, small.Fit)); Same(new Rect(216, 166, 400, 300), small.Place, "small, in the middle"); True(!small.CanScroll);
            var large = Stage(1600, 1200); Near(0.5, large.Zoom); Same(new Rect(16, 16, 800, 600), large.Place, "large");
            var tall = Stage(1000, 9000); Equal(ZoomFit.Width, tall.Fit); Near(0.8, tall.Zoom); Same(new Rect(16, 16, 800, 7200), tall.Place, "long"); Near(7200 + 32 - 632, tall.Reach.Height);
            var narrow = Stage(200, 9000); Equal((1f, 316f), (narrow.Zoom, narrow.Place.X), "a narrow one is not enlarged");
            var wide = Stage(9000, 800); Equal(ZoomFit.Height, wide.Fit); Near(0.75, wide.Zoom); Near(16, wide.Place.X);
            // On a display with 150 % a picture of the same display has two thirds of the points.
            var fine = Stage(600, 300, scale: 1.5f); Equal(1f, fine.Zoom); Same(new Rect(216, 216, 400, 200), fine.Place, "150 %");
        });
        Test("zoom: the point under the pointer stays, and the limits hold", () =>
        {
            var stage = Stage(4000, 3000);
            var at = new Point(300, 200);
            var kept = stage.ToPicture(at);
            foreach (float factor in new[] { 1.25f, 1.25f, 1.25f, 1.25f, 1.25f, 1.25f, 0.8f, 1.5f, 0.97f, 1.03f, 0.97f, 1.03f, 0.97f, 1.03f, 0.97f, 1.03f })
            {
                stage.ZoomBy(factor, at);
                // Only the rounding to whole display pixels is left, and it does not add up.
                var now = stage.ToView(kept);
                True(MathF.Abs(now.X - at.X) < 1.1f && MathF.Abs(now.Y - at.Y) < 1.1f, $"{stage.Zoom}: {at} became {now}");
            }
            for (int i = 0; i < 20; i++) stage.ZoomBy(1.25f);
            Equal(6f, stage.Zoom);
            for (int i = 0; i < 40; i++) stage.ZoomBy(0.8f);
            Near(0.08, stage.Zoom);
            var huge = Stage(40000, 30000); Near(0.02, huge.Zoom, 1e-4); huge.ZoomBy(1.25f); huge.ZoomBy(0.8f); huge.ZoomBy(0.8f); Near(0.02, huge.Zoom, 1e-4);
        });
        Test("zoom: steps stop at the real size, and a double click goes there and back", () =>
        {
            var stage = Stage(1200, 900); Near(0.6667, stage.Zoom, 0.001);
            stage.ZoomBy(1.25f); stage.ZoomBy(1.25f); Equal(1f, stage.Zoom); stage.ZoomBy(1.25f); Equal(1.25f, stage.Zoom); stage.ZoomBy(0.7f); Equal(1f, stage.Zoom);
            stage.Toggle(); Equal(ZoomFit.Window, stage.Fit); stage.Toggle(new Point(100, 100)); Equal((1f, ZoomFit.None), (stage.Zoom, stage.Fit)); stage.Toggle(); Near(0.6667, stage.Zoom, 0.001);
            var small = Stage(300, 200); small.Toggle(); Equal(2f, small.Zoom); small.Toggle(); Equal(1f, small.Zoom);
        });
        Test("zoom: scrolling ends at the edges, and a resized window keeps the picture in place", () =>
        {
            var stage = Stage(1000, 9000);
            True(!stage.ScrollBy(0, -50)); True(stage.ScrollBy(0, 1000)); Near(16 - 1000, stage.Place.Y); True(stage.ScrollBy(0, 99999)); Near(632 - 16, stage.Place.Bottom, 0.5); True(!stage.ScrollBy(0, 1));
            stage.UseFit(ZoomFit.Width); stage.ScrollBy(0, 1000);
            var top = stage.ToPicture(new Point(16, 16)).Y;
            stage.Resize(new Size(432, 632), 1); Near(0.4, stage.Zoom); Near(top, stage.ToPicture(new Point(16, 16)).Y, 4);
            stage.ZoomTo(1); var middle = stage.ToPicture(new Point(216, 316));
            stage.Resize(new Size(632, 432), 1); Equal(1f, stage.Zoom); var now = stage.ToPicture(new Point(316, 216)); Near(middle.X, now.X, 1.5); Near(middle.Y, now.Y, 1.5);
        });
        Test("zoom: a long picture is drawn in pieces without a gap", () =>
        {
            // Every row has its own color, so a missing, doubled or blurred row would show.
            using var picture = new Bitmap(new PixelSize(60, 9000), PixelFormat.Bgra8888);
            for (int y = 0; y < picture.Height; y++)
                for (int x = 0; x < 60; x++) { var p = picture.GetRow(y).Slice(x * 4, 4); (p[0], p[1], p[2], p[3]) = ((byte)(y * 7), (byte)(y / 40), (byte)(x * 4), 255); }
            var painter = new PicturePainter(picture);
            foreach (int from in new[] { 0, 1900, 4000, 6100, 8500 })
            {
                using var shown = Pixels.Render(new PixelSize(60, 500), 1, dc => painter.Paint(dc, new Rect(0, -from, 60, 9000), new Rect(0, 0, 60, 500), 1), Color.Parse("#ff00ff"));
                for (int y = 0; y < 500; y++) for (int x = 0; x < 60; x += 7) Equal(picture.Sample(x, from + y), shown.Sample(x, y), $"row {from + y}");
            }
            // Smoothed, the result is the same as that of the whole picture in one go.
            using var smooth = new Bitmap(new PixelSize(60, 9000), PixelFormat.Bgra8888);
            for (int y = 0; y < smooth.Height; y++) { var row = smooth.GetRow(y)[..240]; for (int i = 0; i < 240; i++) row[i] = (byte)(i % 4 == 3 ? 255 : 128 + 100 * MathF.Sin(y / 30f)); }
            painter = new PicturePainter(smooth);
            foreach (float zoom in new[] { 0.73f, 0.31f, 1.7f })
            {
                var size = new PixelSize((int)(60 * zoom), (int)(9000 * zoom));
                var place = new Rect(0, 0, 60 * zoom, 9000 * zoom);
                using var pieces = Pixels.Render(size, 1, dc => painter.Paint(dc, place, new Rect(0, 0, size.Width, size.Height), 1), Color.Parse("#ff00ff"));
                using var whole = Pixels.Render(size, 1, dc => dc.DrawImage(smooth, place, ImageSampling.Linear), Color.Parse("#ff00ff"));
                for (int y = 0; y < size.Height; y++) { var (a, b) = (pieces.Sample(9, y), whole.Sample(9, y)); True(Math.Abs(a.R - b.R) <= 3 && Math.Abs(a.G - b.G) <= 3, $"zoom {zoom}, row {y}: {a} and {b}"); }
            }
        });
    }
}
