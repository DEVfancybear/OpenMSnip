using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>The arithmetic of pins in physical pixels, at the usual scales of displays.</summary>
public static class PinTests
{
    static readonly float[] s_scales = [1, 1.25f, 1.5f, 2];
    static bool IsInside(PixelRect r, PixelRect work) => r.X >= work.X && r.Y >= work.Y && r.Right <= work.Right && r.Bottom <= work.Bottom;

    public static void Run()
    {
        Test("pin: every edge and corner resizes, the middle does not", () =>
        {
            var r = new Rect(14, 14, 300, 200);
            foreach (var (x, y, expected) in new (float, float, ResizeHandle?)[]
            {
                (11, 11, ResizeHandle.TopLeft), (26, 20, ResizeHandle.TopLeft), (312, 12, ResizeHandle.TopRight), (15, 215, ResizeHandle.BottomLeft), (317, 217, ResizeHandle.BottomRight),
                (12, 100, ResizeHandle.Left), (20, 100, ResizeHandle.Left), (22, 100, null), (316, 100, ResizeHandle.Right), (150, 11, ResizeHandle.Top), (150, 216, ResizeHandle.Bottom), (150, 100, null), (9, 100, null), (150, 220, null),
            }) Equal(expected, PinGeometry.HitBorder(new Point(x, y), r), $"{x},{y}");
            Equal(null, PinGeometry.HitBorder(new Point(14, 14), new Rect(14, 14, 24, 24)), "a tiny pin can only be moved");
            // On a small pin the zones shrink, so that it can still be moved.
            Equal(null, PinGeometry.HitBorder(new Point(32, 32), new Rect(14, 14, 36, 36)));
        });
        Test("pin: resizing keeps the opposite side at every scale", () =>
        {
            foreach (var scale in s_scales)
            {
                var start = new PixelRect((int)(400 * scale), (int)(300 * scale), (int)(301 * scale), (int)(200 * scale));
                PixelRect Resize(ResizeHandle handle, float dx, float dy)
                {
                    float f = PinGeometry.ResizeFactor(start, handle, (int)(dx * scale), (int)(dy * scale));
                    return PinGeometry.Resized(start, handle, new PixelSize((int)MathF.Round(start.Width * f), (int)MathF.Round(start.Height * f)));
                }
                var r = Resize(ResizeHandle.BottomRight, 60, 40); Equal((start.X, start.Y), (r.X, r.Y)); True(r.Width > start.Width * 1.15 && r.Height > start.Height * 1.15);
                r = Resize(ResizeHandle.TopLeft, 60, 40); Equal((start.Right, start.Bottom), (r.Right, r.Bottom)); True(r.Width < start.Width);
                r = Resize(ResizeHandle.TopRight, 60, -40); Equal((start.X, start.Bottom), (r.X, r.Bottom)); True(r.Width > start.Width);
                r = Resize(ResizeHandle.BottomLeft, -60, 40); Equal((start.Right, start.Y), (r.Right, r.Y)); True(r.Width > start.Width);
                r = Resize(ResizeHandle.Right, 75, 500); Equal(start.X, r.X); Near(start.Width + (int)(75 * scale), r.Width, 1); Near(start.Y + start.Height / 2.0, r.Y + r.Height / 2.0, 1); Near(start.Width / (double)start.Height, r.Width / (double)r.Height, 0.02);
                r = Resize(ResizeHandle.Left, -75, 500); Equal(start.Right, r.Right); Near(start.Width + (int)(75 * scale), r.Width, 1);
                r = Resize(ResizeHandle.Top, 500, -50); Equal(start.Bottom, r.Bottom); Near(start.Height + (int)(50 * scale), r.Height, 1); Near(start.X + start.Width / 2.0, r.X + r.Width / 2.0, 1);
                r = Resize(ResizeHandle.Bottom, 500, 50); Equal(start.Y, r.Y); Near(start.Height + (int)(50 * scale), r.Height, 1);
                // The wheel keeps the pixel under the pointer.
                r = PinGeometry.Zoomed(start, new PixelSize(start.Width * 2, start.Height * 2), start.X + start.Width / 4, start.Y); Equal(start.Y, r.Y); Near(start.X - start.Width / 4.0, r.X, 1);
            }
        });
        Test("pin: moving snaps to the display and to other pins at every scale", () =>
        {
            foreach (var scale in s_scales)
            {
                int P(float v) => (int)MathF.Round(v * scale);
                var work = new PixelRect(P(-1920), 0, P(1920), P(1040));
                var other = new PixelRect(P(-1000), P(400), P(200), P(100));
                PixelRect Move(float x, float y) => PinGeometry.Snapped(new PixelRect(P(x), P(y), P(300), P(150)), work, [other], scale);
                Equal((work.X, 0), (Move(-1913, 7).X, Move(-1913, 7).Y), "corner of the display");
                Equal((work.Right, work.Bottom), (Move(-306, 884).Right, Move(-306, 884).Bottom), "lower right corner");
                Equal(other.Right, Move(-795, 700).X, "beside another pin"); Equal(other.X, Move(-1305, 700).Right, "on its other side"); Equal(other.X, Move(-1004, 700).X, "the same left edge");
                Equal(other.Bottom, Move(-600, 505).Y, "below another pin"); Equal((P(-600), P(700)), (Move(-600, 700).X, Move(-600, 700).Y), "nothing is near");
                Equal(P(-1911), Move(-1911, 700).X, "nine points are too far");
            }
        });
        Test("pin: a part always stays where the mouse can take it", () =>
        {
            (PixelRect, float)[] two = [(new PixelRect(0, 0, 1920, 1040), 1), (new PixelRect(1920, 0, 2560, 1400), 1.5f)];
            string At(int x, int y, int w = 400, int h = 300) { var r = PinGeometry.Reachable(new PixelRect(x, y, w, h), two); Equal(w, r.Width); return $"{r.X},{r.Y}"; }
            foreach (var (x, y) in new[] { (100, 100), (-352, 0), (1700, 500), (0, 992), (4400, 1300) }) Equal($"{x},{y}", At(x, y), "stays");
            Equal("-352,0", At(-900, 0)); Equal("0,992", At(0, 5000)); Equal("4408,1328", At(9000, 9000)); Equal("-352,-252", At(-9999, -9999));
            Equal("0,1010", At(0, 1100, 30, 30), "a small pin stays whole");
        });
        Test("pin: new pins stand in the middle, stepped, and always on the display", () =>
        {
            foreach (var scale in s_scales)
            {
                var work = new PixelRect((int)(1920 * scale), (int)(-200 * scale), (int)(1920 * scale), (int)(1040 * scale));
                var size = new PixelSize((int)(400 * scale), (int)(300 * scale));
                var first = PinGeometry.Fitted(size, work, scale);
                Equal(size, first.Size); Near(work.X + work.Width / 2.0, first.X + first.Width / 2.0, 1); Near(work.Y + work.Height / 2.0, first.Y + first.Height / 2.0, 1);
                var third = PinGeometry.Fitted(size, work, scale, 2); Equal((first.X + 2 * (int)MathF.Round(22 * scale), first.Y + 2 * (int)MathF.Round(22 * scale)), (third.X, third.Y));
                Equal(first, PinGeometry.Fitted(size, work, scale, 6), "the seventh stands where the first one was");
                for (int step = 0; step < 6; step++)
                    foreach (var large in new PixelSize[] { new(9000, 500), new(300, 12000), new((int)(1900 * scale), (int)(1000 * scale)), new(5, 5) })
                    {
                        var r = PinGeometry.Fitted(large, work, scale, step);
                        True(IsInside(r, work), $"{large} at {scale} gives {r}"); Near(large.Width / (double)large.Height, r.Width / (double)r.Height, large.Width / (double)large.Height * 0.03);
                    }
            }
        });
        Test("pin: bars stand next to the pin and never leave the display", () =>
        {
            foreach (var scale in s_scales)
            {
                int P(float v) => (int)MathF.Round(v * scale);
                var work = new PixelRect(0, 0, P(1920), P(1040));
                PixelSize bar = new(P(250), P(30)), tools = new(P(560), P(76));
                PixelRect Pin(float x, float y, float w = 300, float h = 200) => new(P(x), P(y), P(w), P(h));
                var pin = Pin(600, 400); var r = PinGeometry.HoverBar(pin, bar, work, scale); Equal((pin.Right, pin.Y - P(6)), (r.Right, r.Bottom), "above at the right");
                pin = Pin(600, 10); r = PinGeometry.HoverBar(pin, bar, work, scale); Equal((pin.Right, pin.Bottom + P(6)), (r.Right, r.Y), "below at the top edge");
                pin = Pin(600, 0, 300, 1040); r = PinGeometry.HoverBar(pin, bar, work, scale); True(r.Y >= pin.Y && r.Bottom <= pin.Bottom, "inside of a tall pin");
                pin = Pin(600, 400); r = PinGeometry.EditorBar(pin, tools, work, scale); Equal(pin.Bottom + P(8), r.Y, "below"); Near(pin.X + pin.Width / 2.0, r.X + r.Width / 2.0, 1);
                pin = Pin(600, 800); r = PinGeometry.EditorBar(pin, tools, work, scale); Equal(pin.Y - P(8), r.Bottom, "above at the bottom edge");
                pin = Pin(600, 20, 300, 1000); r = PinGeometry.EditorBar(pin, tools, work, scale); True(r.Y > pin.Y && r.Bottom < pin.Bottom, "inside of a tall pin");
                foreach (var far in new[] { Pin(-280, -190), Pin(1900, 1030), Pin(-280, 1030), Pin(1900, -190), Pin(-500, -500, 3000, 2000) })
                {
                    r = PinGeometry.HoverBar(far, bar, work, scale); True(IsInside(r, work), $"bar of {far}: {r}");
                    r = PinGeometry.EditorBar(far, tools, work, scale); True(IsInside(r, work), $"tools of {far}: {r}");
                }
            }
        });
        Test("pin: round corners of a picture are found", () =>
        {
            Bitmap Round(float radius) => Pixels.Render(new PixelSize(300, 200), 1, dc => dc.FillRoundRect(new RoundRect(new Rect(0, 0, 300, 200), radius), Color.White));
            Near(24, PinGeometry.CornerRadius(Round(24)), 2.5); Near(60, PinGeometry.CornerRadius(Round(60)), 3); Equal(0f, PinGeometry.CornerRadius(Round(0)));
            Equal(0f, PinGeometry.CornerRadius(Pixels.Render(new PixelSize(300, 200), 1, dc => dc.FillCircle(new Point(150, 100), 40, Color.White))), "a drawing on a clear ground");
            Equal(0f, PinGeometry.CornerRadius(Pixels.Render(new PixelSize(300, 200), 1, dc => dc.FillRoundRect(new RoundRect(new Rect(0, 0, 300, 240), 24), Color.White))), "only two corners are round");
        });
    }
}
