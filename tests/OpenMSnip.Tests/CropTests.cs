using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>The arithmetic of the crop frame.</summary>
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
    }
}
