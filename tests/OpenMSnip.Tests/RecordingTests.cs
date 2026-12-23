using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using OpenMSnip.Recording;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class RecordingTests
{
    const int W = 320, H = 200;

    /// <summary>A gradient with a box that moves, so that some frames have many colors and others few changes.</summary>
    static uint[] Scene(int step, bool gradient = false)
    {
        var p = new uint[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                bool box = x >= 10 + step * 8 && x < 60 + step * 8 && y is >= 40 and < 90;
                p[y * W + x] = box ? 0xFFE02020 : gradient ? 0xFF000000 | (uint)(x * 255 / W) << 16 | (uint)(y * 255 / H) << 8 | (uint)((x + y) * 255 / (W + H)) : y < H / 2 ? 0xFFFFFFFF : 0xFF2050C0;
            }
        return p;
    }

    static FrameSpool Record(int frames, bool gradient = false, int interval = 50)
    {
        var s = new FrameSpool(W, H);
        for (int i = 0; i < frames; i++) s.Add(Scene(i / 2, gradient), i * interval);
        s.Finish(frames * interval);
        return s;
    }

    public static void Run()
    {
        var folder = FrameSpool.Folder;
        FrameSpool.Folder = Directory.CreateTempSubdirectory("openmsnip-rec").FullName;
        try { RunAll(); ClipTests(); QualityTests(); }
        finally { Directory.Delete(FrameSpool.Folder, true); FrameSpool.Folder = folder; }
    }

    static void RunAll()
    {
        Test("rec: frames come back exactly, in any order", () =>
        {
            using var s = new FrameSpool(W, H);
            var random = new Random(3);
            var frames = new List<uint[]>();
            var current = Scene(0, true);
            for (int i = 0; i < 230; i++)
            {
                current = [.. current];
                for (int k = 0; k < 40; k++) current[random.Next(current.Length)] = 0xFF000000 | (uint)random.Next(1 << 24);
                frames.Add(current); True(s.Add(current, i * 10));
            }
            True(!s.Add(current, 5000)); Equal(5000, s.Duration);
            var buffer = new uint[W * H];
            foreach (int i in (int[])[0, 1, 2, 229, 100, 101, 89, 90, 91, 5, 180]) { s.Read(i, buffer); True(buffer.AsSpan().SequenceEqual(frames[i]), $"frame {i}"); }
            Equal(0, s.IndexAt(9)); Equal(1, s.IndexAt(10)); Equal(229, s.IndexAt(99999));
        });
        Test("rec: GIF with few colors is exact", () =>
        {
            using var s = Record(12);
            using var file = new MemoryStream();
            using (var gif = new GifEncoder(file, W, H))
            {
                foreach (var (index, delay) in new ClipPlan(0, 600, 1, 20).GifFrames(s)) { var p = new uint[W * H]; s.Read(index, p); gif.Add(p, delay); }
                gif.Finish();
            }
            var image = GifCodec.DecodeAnimation(file.ToArray());
            Equal(6, image.FrameCount); Equal(600, (int)image.TotalDuration.TotalMilliseconds); Equal(0, image.LoopCount);
            for (int i = 0; i < 6; i++)
            {
                using var frame = image.RenderFrame(i);
                var expected = Scene(i);
                for (int y = 0; y < H; y += 3) for (int x = 0; x < W; x += 3) { var c = frame.Sample(x, y); Equal(expected[y * W + x] & 0xFFFFFF, (uint)(c.R << 16 | c.G << 8 | c.B), $"frame {i} at {x},{y}"); }
            }
            if (Output is not null) File.WriteAllBytes(Path.Combine(Output, "few.gif"), file.ToArray());
        });
        Test("rec: GIF with many colors stays close, also in long code streams", () =>
        {
            var random = new Random(5);
            using var file = new MemoryStream();
            var frames = new List<uint[]> { Scene(0, true), Scene(3, true), new uint[W * H] };
            for (int i = 0; i < frames[2].Length; i++) frames[2][i] = 0xFF000000 | (uint)random.Next(4) * 0x404040;
            using (var gif = new GifEncoder(file, W, H)) { foreach (var f in frames) gif.Add(f, 5); gif.Finish(); }
            var image = GifCodec.DecodeAnimation(file.ToArray());
            Equal(3, image.FrameCount);
            for (int i = 0; i < 3; i++)
            {
                using var frame = image.RenderFrame(i);
                double error = 0;
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { var c = frame.Sample(x, y); uint e = frames[i][y * W + x]; error += Math.Abs(c.R - (int)(e >> 16 & 255)) + Math.Abs(c.G - (int)(e >> 8 & 255)) + Math.Abs(c.B - (int)(e & 255)); }
                True(error / (W * H * 3) < (i == 2 ? 0.01 : 9), $"frame {i} mean error {error / (W * H * 3):0.00}");
            }
        });
        Test("rec: plan respects trim and speed", () =>
        {
            using var s = Record(40);
            var plan = new ClipPlan(500, 1500, 2, 10);
            Equal(5, plan.FrameCount); Equal(700, plan.SourceTime(1)); Equal(50, plan.GifFrames(s).Sum(f => f.Hundredths));
            Equal(new PixelSize(160, 100), new ClipPlan(0, 1, 1, 10, 0.5f).Size(W, H, true));
        });
        Test("rec: only shortcuts and special keys are shown", () =>
        {
            string? Key(int vk, params int[] held) => InteractionHud.Describe(vk, held.Contains);
            Equal(null, Key('A')); Equal(null, Key('A', 0x10)); Equal(null, Key('7')); Equal(null, Key(0x20)); Equal(null, Key(0x11, 0x11)); Equal(null, Key('Q', 0x11, 0x12, 0xA5)); Equal(null, Key(0x08));
            Equal("Ctrl + C", Key('C', 0x11)); Equal("Ctrl + Shift + S", Key('S', 0x11, 0x10)); Equal("Enter", Key(0x0D)); Equal("F5", Key(0x74)); Equal("Win + →", Key(0x27, 0x5B));
        });
        Test("rec: control bar stays on the screen", () =>
        {
            var d = new OpenMSnip.Native.Display(1, "t", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1, true);
            foreach (var r in (PixelRect[])[new(100, 100, 400, 300), new(0, 900, 300, 140), new(0, 0, 1920, 1080), new(1800, 500, 100, 100)])
            {
                var p = RecordingSession.PlaceBelow(d, r, 430, 62);
                True(p.X >= 0 && p.Y >= 0 && p.X + 430 <= 1920 && p.Y + 62 <= 1040, $"{r} -> {p}");
            }
        });
        Test("rec: live recording keeps time, also with a pause and with sound", () =>
        {
            using var r = new ScreenRecorder(new PixelRect(0, 0, 320, 200), 30, true, true, false);
            // A busy computer sleeps longer than asked, so the length is compared with a clock.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Thread.Sleep(500); r.Pause(); clock.Stop(); long paused = r.Milliseconds; Thread.Sleep(300); Equal(paused, r.Milliseconds); r.Resume(); clock.Start(); Thread.Sleep(400);
            double least = clock.Elapsed.TotalMilliseconds;
            using var clip = r.Stop()!;
            double most = clock.Elapsed.TotalMilliseconds;
            True(clip.Frames.Count >= 1); True(clip.Frames.Duration > least - 90 && clip.Frames.Duration < most + 90, $"{clip.Frames.Duration} ms, the clock said {least:0} to {most:0}");
            foreach (var w in r.Warnings) Console.WriteLine("     note: " + w);
        });
        Test("rec: sound is placed by time and mixed", () =>
        {
            var t = new AudioTrack();
            var tone = Enumerable.Repeat(0.5f, 4410 * 2).ToArray();
            t.Add(tone, 2, 44100, 1000);
            var mix = new int[4];
            t.MixInto(mix, 48000 + 100); Near(16383, mix[0], 2); Near(16383, mix[1], 2);
            Array.Clear(mix); t.MixInto(mix, 47000); Equal(0, mix[0]);
            Array.Clear(mix); t.MixInto(mix, 48000 + 4900); Equal(0, mix[0]);
        });
        TestAsync("rec: MP4 has the right length, size and colors", async () =>
        {
            using var s = Record(40);
            var track = new AudioTrack();
            for (int i = 0; i < 100; i++) track.Add([.. Enumerable.Range(0, 960 * 2).Select(k => MathF.Sin((i * 960 + k / 2) * 0.06f) * 0.3f)], 2, 48000, i * 20);
            using var clip = new Clip(s, [track]);
            var path = Path.Combine(Path.GetTempPath(), $"openmsnip-test-{Guid.NewGuid():N}.mp4");
            try
            {
                await ClipExporter.ExportAsync(clip, new ClipPlan(0, 2000, 1, 30), RecordingFormat.Mp4, true, path, null, default);
                var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                var media = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
                var video = media.GetVideoEncodingProperties();
                Equal((uint)W, video.Width); Equal((uint)H, video.Height); Near(2000, media.OriginalDuration.TotalMilliseconds, 80); Equal(1, media.EmbeddedAudioTracks.Count);
                var composition = new global::Windows.Media.Editing.MediaComposition();
                composition.Clips.Add(media);
                using var thumb = await composition.GetThumbnailAsync(TimeSpan.FromMilliseconds(1020), W, H, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame);
                var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(thumb);
                var pixels = (await decoder.GetPixelDataAsync()).DetachPixelData();
                void Color(int x, int y, int r, int g, int b)
                {
                    int i = (y * W + x) * 4;
                    True(Math.Abs(pixels[i + 2] - r) < 24 && Math.Abs(pixels[i + 1] - g) < 24 && Math.Abs(pixels[i] - b) < 24, $"{x},{y}: {pixels[i + 2]},{pixels[i + 1]},{pixels[i]} instead of {r},{g},{b}");
                }
                // Top is white, bottom blue, the red box is at its place: neither mirrored nor with swapped channels.
                Color(300, 10, 255, 255, 255); Color(300, 190, 0x20, 0x50, 0xC0); Color(10 + 10 * 8 + 25, 65, 0xE0, 0x20, 0x20); Color(20, 65, 255, 255, 255);
                if (Output is not null) File.Copy(path, Path.Combine(Output, "clip.mp4"), true);
            }
            finally { File.Delete(path); }
        }).GetAwaiter().GetResult();
    }
}
