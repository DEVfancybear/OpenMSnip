using System.Diagnostics;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Joins generated pages with everything that real ones have, and compares the result with the page pixel by pixel.</summary>
public static class ScrollPageTests
{
    static void Check(string name, ScrollStitcher stitcher, ScrollScene scene, int from, int to)
    {
        using var result = stitcher.Compose();
        var wrong = scene.Compare(result, from, to, stitcher.Horizontal);
        if (wrong is null) return;
        if (Output is not null) { Directory.CreateDirectory(Output); PngCodec.Save(result, Path.Combine(Output, "scroll-" + name + ".png")); }
        throw new AssertException($"{name}: {wrong}");
    }

    /// <summary>Scrolls by the given steps and expects that no frame gets lost.</summary>
    static (ScrollStitcher Stitcher, int From, int To) Scroll(ScrollScene scene, int start, bool turned, params ReadOnlySpan<int> steps)
    {
        var s = new ScrollStitcher(turned);
        int at = start, from = start, to = start;
        s.Add(Picture(scene, at, turned));
        int most = (scene.View - scene.Header - scene.Footer) * 7 / 10;
        foreach (int step in steps)
        {
            int d = Math.Clamp(step, -most, most);
            at += d;
            (from, to) = (Math.Min(from, at), Math.Max(to, at));
            var result = s.Add(Picture(scene, at, turned));
            True(result is ScrollStep.Appended or ScrollStep.Moved, $"{result} at {at} after a step of {d}");
            Equal(d, s.LastMove, $"step to {at} on {scene.Width} × {scene.View}, sides {scene.Left} {scene.Right} {scene.Bar}, bars {scene.Header} {scene.Footer}, turned {turned}, table {scene.Table}");
        }
        return (s, from, to);
    }

    static Bitmap Picture(ScrollScene scene, int offset, bool turned)
    {
        var picture = scene.Show(offset);
        return turned ? ScrollScene.Turn(picture) : picture;
    }

    public static void Run()
    {
        Test("scroll page: every fixed part appears once", () =>
        {
            foreach (var (name, scene) in new (string, ScrollScene)[]
            {
                ("plain", new(900, 600, 6000)),
                ("bars", new(900, 600, 6000) { Header = 70, Footer = 50 }),
                ("left", new(900, 600, 6000) { Left = 210 }),
                ("right", new(900, 600, 6000) { Right = 180 }),
                ("both sides and bars", new(1000, 640, 6000) { Left = 200, Right = 170, Header = 60, Footer = 40 }),
                ("scroll bar", new(900, 600, 6000) { Bar = 17 }),
                ("everything", new(1100, 700, 6000) { Left = 190, Bar = 17, Header = 64, Footer = 36 }),
                ("table", new(900, 600, 6000) { Table = true, Header = 50 }),
                ("small", new(300, 200, 3000)),
                ("tiny", new(120, 64, 3000)),
            })
                foreach (bool turned in (bool[])[false, true])
                {
                    var (s, from, to) = Scroll(scene, 0, turned, 60, 45, 90, 7, 30, 100, 24, 12, 90, 80);
                    Check(name + " down" + (turned ? " turned" : ""), s, scene, from, to);
                    (s, from, to) = Scroll(scene, 1500, turned, -60, -45, -90, -7, -30, -100, 40, 200, 100, 120);
                    Check(name + " up and down" + (turned ? " turned" : ""), s, scene, from, to);
                }
        });
        Test("scroll page: a slow start shows the header only once", () =>
        {
            var scene = new ScrollScene(900, 600, 6000) { Header = 70, Left = 150 };
            var s = new ScrollStitcher();
            s.Add(scene.Show(500));
            Equal(ScrollStep.Unchanged, s.Add(scene.Show(501)), "too little to tell anything");
            Equal(ScrollStep.Unchanged, s.Add(scene.Show(504)));
            Equal(ScrollStep.Appended, s.Add(scene.Show(511)));
            Equal(11, s.LastMove);
            int at = 511;
            foreach (int d in (int[])[20, 1, 1, 2, 60, 1, -3, 5, 90]) s.Add(scene.Show(at += d));
            Check("slow start", s, scene, 500, at);
        });
        Test("scroll page: a floating button is not repeated", () =>
        {
            var scene = new ScrollScene(900, 600, 6000) { Button = new PixelRect(800, 480, 56, 56), Header = 50 };
            foreach (int d in (int[])[20, 47, 90, 200, 330])
            {
                var (s, from, to) = Scroll(scene, 300, false, [.. Enumerable.Repeat(d, 1200 / d)]);
                Check($"button {d}", s, scene, from, to);
            }
        });
        Test("scroll page: moving pictures disturb nothing around them", () =>
        {
            var scene = new ScrollScene(900, 600, 6000) { Video = new PixelRect(200, 700, 500, 280) };
            var (s, from, to) = Scroll(scene, 0, false, [.. Enumerable.Repeat(70, 25)]);
            Check("video", s, scene, from, to);
            // The page rests while the video plays.
            s = new ScrollStitcher();
            s.Add(scene.Show(600));
            for (int i = 0; i < 5; i++) Equal(ScrollStep.Unchanged, s.Add(scene.Show(600)));
            Equal(600, s.Length);
        });
        Test("scroll page: a picture that loads late is taken over", () =>
        {
            foreach (int until in (int[])[3, 9])
            {
                var scene = new ScrollScene(900, 600, 6000) { Loading = (new PixelRect(150, 640, 400, 200), until) };
                var s = new ScrollStitcher();
                s.Add(scene.Show(0));
                int at = 0;
                for (int i = 0; i < 6; i++) s.Add(scene.Show(at += 60));
                for (int i = 0; i < 3; i++) s.Add(scene.Show(at));
                Check("loading " + until, s, scene, 0, at);
            }
        });
        Test("scroll page: a half transparent header", () =>
        {
            var scene = new ScrollScene(900, 600, 6000) { Header = 70, Frosted = true };
            var (s, from, to) = Scroll(scene, 1500, false, -50, -90, -30, -120, -60, 300, 90, 200);
            Check("frosted", s, scene, from, to);
        });
        Test("scroll page: random ways over random pages", () =>
        {
            for (int seed = 0; seed < 60; seed++)
            {
                var r = new Random(seed);
                int width = r.Next(200, 1300), view = r.Next(200, 900);
                bool wide = width > 700, high = view > 400;
                var scene = new ScrollScene(width, view, 9000)
                {
                    Left = wide && r.Next(3) == 0 ? r.Next(90, 220) : 0, Right = wide && r.Next(4) == 0 ? r.Next(90, 220) : 0, Bar = wide && r.Next(2) == 0 ? 17 : 0,
                    Header = high && r.Next(2) == 0 ? r.Next(30, 90) : 0, Footer = high && r.Next(3) == 0 ? r.Next(30, 70) : 0, Table = r.Next(4) == 0,
                };
                int at = r.Next(2000, 5000), body = view - scene.Header - scene.Footer;
                List<int> steps = [];
                for (int i = 0, way = 1; i < 30; i++) { if (r.Next(8) == 0) way = -way; int d = way * r.Next(i == 0 ? 8 : 1, body * (scene.Table ? 4 : 7) / 10); if (at + steps.Sum() + d is > 0 and < 7000) steps.Add(d); }
                var (s, from, to) = Scroll(scene, at, seed % 3 == 0, [.. steps]);
                Check("random " + seed, s, scene, from, to);
            }
        });
        Test("scroll page: a jump leaves a line, and scrolling back closes the gap", () =>
        {
            var scene = new ScrollScene(900, 600, 9000) { Header = 60, Footer = 40, Bar = 17 };
            foreach (int way in (int[])[1, -1])
            {
                var s = new ScrollStitcher();
                int at = 4000;
                s.Add(scene.Show(at));
                for (int i = 0; i < 3; i++) s.Add(scene.Show(at += way * 150));
                int edge = at;
                Equal(ScrollStep.Lost, s.Add(scene.Show(at += way * 1100)));
                Equal(1050, s.Length, "a strange view is not yet a part of the page");
                for (int i = 0; i < 4; i++) s.Add(scene.Show(at += way * 120));
                Equal(1, s.Gaps);
                Equal(1050 + 2 + 600 + 480 - 60 - 40, s.Length);
                int far = at;
                while (s.Gaps > 0 && at * way > edge * way) s.Add(scene.Show(at -= way * 130));
                Equal(0, s.Gaps, "gaps after scrolling back");
                Check("jump " + way, s, scene, Math.Min(4000, far), Math.Max(4000, far));
            }
        });
        Test("scroll page: a jump to a place that was seen before goes on there", () =>
        {
            var scene = new ScrollScene(900, 600, 9000) { Header = 60, Left = 200 };
            var (s, from, to) = Scroll(scene, 2000, false, [.. Enumerable.Repeat(200, 15)]);
            Equal(ScrollStep.Moved, s.Add(scene.Show(2700)));
            Equal(ScrollStep.Appended, s.Add(scene.Show(1800)));
            Equal(ScrollStep.Moved, s.Add(scene.Show(4100)));
            Equal(ScrollStep.Appended, s.Add(scene.Show(5250)));
            Equal(0, s.Gaps);
            Check("recall", s, scene, 1800, 5250);
        });
        Test("scroll page: two gaps are closed one after the other", () =>
        {
            var scene = new ScrollScene(800, 500, 12000);
            var s = new ScrollStitcher();
            int at = 1000;
            void Go(int d, int n) { for (int i = 0; i < n; i++) s.Add(scene.Show(at += d)); }
            s.Add(scene.Show(at));
            Go(150, 3); Go(900, 1); Go(150, 4); Go(1200, 1); Go(150, 4);
            Equal(2, s.Gaps);
            int end = at;
            Go(-200, 8); Equal(1, s.Gaps);
            Go(-200, 10); Equal(0, s.Gaps);
            Check("two gaps", s, scene, 1000, end);
        });
        Test("scroll page: what changes while nobody scrolls is left out", () =>
        {
            var scene = new ScrollScene(900, 600, 6000);
            var s = new ScrollStitcher();
            s.Add(scene.Show(500));
            // An advertisement opened above before the user did anything: the picture starts with the page as it is now.
            Equal(ScrollStep.Unchanged, s.Add(scene.Show(680), active: false));
            for (int i = 1; i <= 5; i++) Equal(ScrollStep.Appended, s.Add(scene.Show(680 + i * 90)));
            Equal(ScrollStep.Unchanged, s.Add(scene.Show(1300), active: false));
            Equal(1050, s.Length);
            Check("idle", s, scene, 680, 1130);
        });
        Test("scroll page: undo after a jump and after closing a gap", () =>
        {
            var scene = new ScrollScene(800, 500, 9000);
            var (s, _, _) = Scroll(scene, 1000, false, 150, 150);
            int at = 2600;
            for (int i = 0; i < 5; i++) s.Add(scene.Show(at += 150));
            Equal(1, s.Gaps);
            int length = s.Length;
            while (s.Gaps > 0) s.Add(scene.Show(at -= 170));
            Check("closed", s, scene, 1000, 3350);
            while (s.Length > length) True(s.Undo());
            while (s.Gaps > 0) True(s.Undo());
            Check("undone", s, scene, 1000, 1300);
            // Coming back from below brings nothing back that was just removed. Only going on downwards does.
            Equal(ScrollStep.Moved, s.Add(scene.Show(1400)));
            Equal(ScrollStep.Appended, s.Add(scene.Show(1500)));
            Check("continued", s, scene, 1000, 1500);
        });
        Test("scroll page: small selections use what is around them", () =>
        {
            // The window is 700 high, the user chose 160 rows in the middle of it.
            var scene = new ScrollScene(800, 700, 6000) { Header = 60, Footer = 50 };
            var s = new ScrollStitcher(before: 300, after: 240);
            int at = 1000;
            s.Add(scene.Show(at));
            Equal(160, s.Length);
            for (int i = 0; i < 4; i++) Equal(ScrollStep.Appended, s.Add(scene.Show(at += 330)), "a step longer than the selection");
            using (var result = s.Compose()) { Equal(160 + 1320, result.Height); for (int y = 0; y < result.Height; y += 7) Equal(scene.Page(333, 1300 + y), System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(result.GetRow(y))[333], $"row {y}"); }
            // At the end of the page everything up to the footer belongs to the picture.
            True(s.ReachEdge(atEnd: true));
            Equal(160 + 1320 + 190, s.Length);
        });
        Test("scroll page: a large screen is handled quickly", () =>
        {
            var scene = new ScrollScene(2560, 1440, 20000) { Left = 300, Header = 90, Bar = 17 };
            Bitmap[] views = [.. Enumerable.Range(0, 24).Select(i => scene.Show(i * 260))];
            var strange = scene.Show(12000);
            double Time(Action act) { var clock = Stopwatch.StartNew(); act(); return clock.Elapsed.TotalMilliseconds; }
            ScrollStitcher s = new();
            List<double> times = [];
            long allocated = 0;
            // The first round only lets the compiler finish its work.
            for (int round = 0; round < 3; round++)
            {
                (s, allocated) = (new ScrollStitcher(), 0);
                times.Clear();
                for (int i = 0; i < views.Length; i++)
                {
                    long before = GC.GetTotalAllocatedBytes(precise: true);
                    double t = Time(() => s.Add(views[i]));
                    // The buffers are made with the first frames and then used again.
                    if (i >= 4) { times.Add(t); allocated += GC.GetTotalAllocatedBytes(precise: true) - before; }
                }
            }
            times.Sort();
            double same = Time(() => s.Add(views[^1])), lost = Time(() => s.Add(strange)), preview = Time(() => s.Preview(420, 1400)!.Dispose()), compose = Time(() => s.Compose().Dispose());
            Console.WriteLine($"   2560 x 1440: a step of 260 rows takes {times[times.Count / 2]:0.0} ms (fastest {times[0]:0.0}, slowest {times[^1]:0.0}) and {allocated / times.Count / 1024} KB, of which {260 * 2560 * 4 / 1024} KB are the new rows; unchanged {same:0.0} ms, lost {lost:0.0} ms, preview {preview:0.0} ms, result of {s.Length} rows {compose:0.0} ms");
            // The fastest one, because other programs may use the processor at the same time.
            True(times[0] < 50, $"a frame took {times[0]:0.0} ms");
        });
    }
}
