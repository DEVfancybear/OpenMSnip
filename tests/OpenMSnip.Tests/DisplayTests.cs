using AwAUI;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Arrangements of displays that this computer may not have: other scales, and displays left of or above the first one.</summary>
public static class DisplayTests
{
    static readonly Display[] s_displays =
    [
        new(1, "main", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1, true),
        new(2, "4K to the left", new PixelRect(-3840, -600, 3840, 2160), new PixelRect(-3840, -600, 3840, 2088), 2, false),
        new(3, "laptop above", new PixelRect(200, -1200, 1920, 1200), new PixelRect(200, -1200, 1920, 1140), 1.25f, false),
        new(4, "upright to the right", new PixelRect(1920, -300, 1440, 2560), new PixelRect(1980, -300, 1380, 2560), 1.75f, false),
    ];

    public static void Run()
    {
        Test("displays: a region is the same after conversion to points and back", () =>
        {
            var random = new Random(5);
            foreach (var d in s_displays)
                for (int i = 0; i < 2000; i++)
                {
                    int w = random.Next(1, d.Bounds.Width), h = random.Next(1, d.Bounds.Height);
                    var r = new PixelRect(d.Bounds.X + random.Next(d.Bounds.Width - w + 1), d.Bounds.Y + random.Next(d.Bounds.Height - h + 1), w, h);
                    Equal(r, d.ToPhysical(d.ToLocal(r)), d.Name);
                }
        });
        Test("displays: the nearest one is found, also between and outside of them", () =>
        {
            string At(int x, int y) => Displays.Nearest(s_displays, x, y).Name;
            Equal("main", At(0, 0)); Equal("4K to the left", At(-1, 0)); Equal("laptop above", At(300, -1)); Equal("main", At(100, 1079));
            Equal("upright to the right", At(1920, 500)); Equal("4K to the left", At(-9000, 9000)); Equal("upright to the right", At(9000, 9000)); Equal("laptop above", At(700, -5000));
        });
        Test("displays: panels stay on the display of the region and do not cover it when there is room", () =>
        {
            var random = new Random(6);
            foreach (var d in s_displays)
                for (int i = 0; i < 1000; i++)
                {
                    int w = random.Next(20, d.Bounds.Width), h = random.Next(20, d.Bounds.Height);
                    var r = new PixelRect(d.Bounds.X + random.Next(d.Bounds.Width - w + 1), d.Bounds.Y + random.Next(d.Bounds.Height - h + 1), w, h);
                    int pw = (int)(212 * d.Scale), ph = (int)(430 * d.Scale), bw = (int)(430 * d.Scale), bh = (int)(62 * d.Scale);
                    PixelRect side = LongShotSession.PlaceBeside(d, r, pw, ph), below = RecordingSession.PlaceBelow(d, r, bw, bh);
                    True(Inside(side, d.WorkArea), $"{d.Name}: side {side} for {r}");
                    True(Inside(below, d.WorkArea), $"{d.Name}: below {below} for {r}");
                    if (r.X + r.Width + pw + 40 * d.Scale < d.WorkArea.X + d.WorkArea.Width) True(!Overlap(side, r), $"{d.Name}: side {side} covers {r}");
                    if (r.Y >= d.WorkArea.Y && r.Y + r.Height + bh + 40 * d.Scale < d.WorkArea.Y + d.WorkArea.Height) True(!Overlap(below, r), $"{d.Name}: below {below} covers {r}");
                }
        });
    }

    static bool Inside(PixelRect r, PixelRect area) => r.X >= area.X && r.Y >= area.Y && r.X + r.Width <= area.X + area.Width && r.Y + r.Height <= area.Y + area.Height;
    static bool Overlap(PixelRect a, PixelRect b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
}
