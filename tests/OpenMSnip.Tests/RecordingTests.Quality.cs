using AwAUI;
using AwAUI.Imaging;
using global::Windows.Media.Editing;
using global::Windows.Storage;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>What makes a recording look good: every picture once, sharp text, and the right colors.</summary>
public static partial class RecordingTests
{
    static void QualityTests()
    {
        Test("rec: a frame that comes a little late is neither lost nor shown twice", () =>
        {
            foreach (int fps in (int[])[12, 25, 30, 60, 120])
            {
                using var s = new FrameSpool(16, 16);
                var random = new Random(fps);
                var p = new uint[256];
                for (int i = 0; i < fps; i++) { p[0] = 0xFF000000 | (uint)i; s.Add(p, (long)(i * 1000.0 / fps) + (fps < 100 ? random.Next(3) : 0)); }
                s.Finish(1000);
                var plan = new ClipPlan(0, 1000, 1, fps);
                True(Enumerable.Range(0, fps).All(i => s.IndexAt(plan.ShownTime(i)) == i), $"{fps} fps");
                if (fps == 25) True(plan.GifFrames(s).All(f => f.Hundredths == 4), "equal delays");
            }
        });
        Test("rec: a smaller picture keeps flat colors exactly and stays sharp", () =>
        {
            // Sizes that do not divide, as with a region of 1874 pixels in a file of 960.
            const int w = 469, h = 301;
            foreach (float scale in (float[])[0.9f, 0.512f, 0.5f, 0.13f])
            {
                var source = new uint[w * h];
                Array.Fill(source, 0xFF0D1117);
                var size = new PixelSize((int)MathF.Round(w * scale), (int)MathF.Round(h * scale));
                var target = new uint[size.Width * size.Height];
                VideoFrames.Scale(source, w, new PixelRect(0, 0, w, h), target, size, scale);
                True(target.All(p => p == 0xFF0D1117), $"one color at {scale}");
                // The left half is black, the right half white: away from the edge nothing changes, and the edge is narrow.
                for (int i = 0; i < source.Length; i++) source[i] = i % w < w / 2 ? 0xFF000000 : 0xFFFFFFFF;
                VideoFrames.Scale(source, w, new PixelRect(0, 0, w, h), target, size, scale);
                var row = target.AsSpan(size.Height / 2 * size.Width, size.Width);
                int between = 0;
                foreach (uint p in row) if (p is not (0xFF000000 or 0xFFFFFFFF)) between++;
                True(row[0] == 0xFF000000 && row[^1] == 0xFFFFFFFF && between <= 4, $"{between} gray pixels at {scale}");
            }
        });
        Test("rec: double size repeats every pixel", () =>
        {
            var source = new uint[W * H];
            for (int i = 0; i < source.Length; i++) source[i] = 0xFF000000 | (uint)(i * 2654435761);
            var region = new PixelRect(17, 5, 122, 90);
            var target = new uint[region.Width * 2 * region.Height * 2];
            VideoFrames.Scale(source, W, region, target, new PixelSize(region.Width * 2, region.Height * 2), 2);
            for (int y = 0; y < region.Height * 2; y++) for (int x = 0; x < region.Width * 2; x++) Equal(source[(region.Y + y / 2) * W + region.X + x / 2], target[y * region.Width * 2 + x], $"{x},{y}");
        });
        TestAsync("rec: thin colored lines keep their color in an MP4 of double size", async () =>
        {
            // Red lines of one pixel on white, as the strokes of small text.
            const uint red = 0xFFE02020;
            var p = new uint[W * H];
            for (int i = 0; i < p.Length; i++) p[i] = i % W % 8 == 3 ? red : 0xFFFFFFFF;
            var s = new FrameSpool(W, H);
            s.Add(p, 0); s.Finish(1000);
            using var clip = new Clip(s, []);
            async Task<int> Error(float scale)
            {
                var path = TempFile(".mp4");
                await ClipExporter.ExportAsync(clip, new ClipPlan(0, 1000, 1, 30, scale), RecordingFormat.Mp4, false, path, null, default);
                var media = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
                var video = media.GetVideoEncodingProperties();
                Equal(((uint)(W * scale), (uint)(H * scale)), (video.Width, video.Height));
                var frame = await Frame(media, 500, (int)(W * scale), (int)(H * scale));
                // Players mix the colors of neighbours, so a line is never exact. The better one of its two pixels counts.
                return Enumerable.Range(0, (int)scale).Min(k => { var c = frame((int)((W / 2 / 8 * 8 + 3) * scale) + k, (int)(H / 2 * scale)); return Math.Max(Math.Abs(c.R - 0xE0), Math.Max(Math.Abs(c.G - 0x20), Math.Abs(c.B - 0x20))); });
            }
            int single = await Error(1), twice = await Error(2);
            // How far off depends on the encoder: 89 and 33 with a graphics card, 99 and 49 without one, as on Windows Server.
            True(twice * 3 < single * 2, $"off by {single} at the same size and {twice} at double size");
        }).GetAwaiter().GetResult();
        Test("rec: backgrounds in a GIF keep their exact color next to a colorful picture", () =>
        {
            // Two dark colors that are almost the same, as in the dark windows of programs, and noise that needs all other colors.
            const uint back = 0xFF161B22, card = 0xFF151A21;
            var random = new Random(9);
            var frames = new List<uint[]>();
            for (int f = 0; f < 4; f++)
            {
                var p = new uint[W * H];
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        p[y * W + x] = x < 100 ? 0xFF000000 | (uint)random.Next(1 << 24) : x >= 140 + f * 30 && x < 200 + f * 30 && y is > 50 and < 120 ? card : back;
                frames.Add(p);
            }
            using var file = new MemoryStream();
            using (var gif = new GifEncoder(file, W, H)) { foreach (var f in frames) gif.Add([.. f], 4); gif.Finish(); }
            var image = GifCodec.DecodeAnimation(file.ToArray());
            Equal(4, image.FrameCount);
            for (int i = 0; i < 4; i++)
            {
                using var frame = image.RenderFrame(i);
                for (int y = 0; y < H; y++) for (int x = 100; x < W; x++) { var c = frame.Sample(x, y); Equal(frames[i][y * W + x] & 0xFFFFFF, (uint)(c.R << 16 | c.G << 8 | c.B), $"frame {i} at {x},{y}"); }
            }
        });
        Test("rec: the parameter set of a video says that its colors are BT.709", () =>
        {
            // Written by the encoders of Windows, and what ffmpeg makes of them (h264_metadata).
            foreach (var (before, after) in ((string, string)[])[
                ("274d001f95a032041f9f011000000300100000078e84003a980003a981bdef83b4386540", "274d001f95a032041f9f016a02020280000003008000003c742001d4c0001d4c0def7c1da1c32a"),
                ("274d002a95a01e0089f9701100000300010000030078e840004bf0000012fb61bdef83b4386540", "274d002a95a01e0089f97016a0202028000003000800000303c74200025f80000097db0def7c1da1c32a"),
                ("6742c00c95a0506684000003000400000300c83682211a80", "6742c00c95a050669a808080a0000003002000000641b41108d4")])
            {
                var changed = VideoColors.ParameterSet(Convert.FromHexString(before));
                Equal(after, Convert.ToHexStringLower(changed ?? []));
                Equal(null, VideoColors.ParameterSet(changed), "a second time");
            }
            // One without a description of the video at all.
            const string start = "01100111" + "01000010" + "11000000" + "00011110" + "1" + "1" + "1" + "1" + "010" + "0" + "000010100" + "0001100" + "1" + "1" + "0";
            Equal(Pack(start + "1" + "00" + "1" + "101" + "0" + "1" + "000000010000000100000001" + "000000" + "1"), Convert.ToHexStringLower(VideoColors.ParameterSet(Convert.FromHexString(Pack(start + "0" + "1"))) ?? []));
            Equal(null, VideoColors.ParameterSet([0x67, 0x42]), "cut off"); Equal(null, VideoColors.ParameterSet([0x67, 0x64, 0, 0, 0, 0, 0, 0]), "nonsense"); Equal(null, VideoColors.ParameterSet([0x68, 1, 2, 3, 4, 5]), "another kind");
            True(!VideoColors.Describe(new MemoryStream(new byte[100])) && !VideoColors.Describe(new MemoryStream()), "no video");

            static string Pack(string bits)
            {
                bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
                return Convert.ToHexStringLower([.. bits.Chunk(8).Select(b => Convert.ToByte(new string(b), 2))]);
            }
        });
        TestAsync("rec: an MP4 says what its colors mean, with sound and without", async () =>
        {
            foreach (bool sound in (bool[])[false, true])
            {
                using var clip = new Clip(Record(10), sound ? [Tone(440, 500)] : []);
                var path = TempFile(".mp4");
                await ClipExporter.ExportAsync(clip, new ClipPlan(0, 500, 1, 30), RecordingFormat.Mp4, sound, path, null, default);
                var bytes = File.ReadAllBytes(path);
                int at = bytes.AsSpan().IndexOf("avcC"u8) + 4, length = bytes[at + 6] << 8 | bytes[at + 7];
                True(length > 10 && (bytes[at + 8] & 31) == 7, "a parameter set");
                Equal(null, VideoColors.ParameterSet(bytes.AsSpan(at + 8, length)), "it has them");
            }
        }).GetAwaiter().GetResult();
        Test("rec: rates follow the settings, and a GIF is recorded for a later MP4 too", () =>
        {
            var o = new RecordingOptions { Fps = 120, GifFps = 25 };
            Equal(120, ScreenRecorder.RateFor(o, video: true)); Equal(100, ScreenRecorder.RateFor(o, video: false));
            Equal(24, ScreenRecorder.RateFor(new RecordingOptions(), video: false)); Equal(25, ScreenRecorder.RateFor(o with { Fps = 15 }, video: false));
            foreach (var (told, real) in ((int, int)[])[(59, 60), (60, 60), (119, 120), (143, 144), (144, 144), (165, 165), (239, 240), (75, 75)]) Equal(real, Displays.WholeRate(told));
        });
        Test("rec: a picture from the graphics card is what GDI gives", () =>
        {
            // Something may move on the screen just now, so one equal moment is enough. Without a graphics card both are GDI.
            var region = new PixelRect(0, 0, 200, 120);
            using var feed = new RegionFeed(region, cursor: false);
            var pixels = new uint[region.Width * region.Height];
            True(feed.Read(pixels, 0), "the first picture is always new");
            True(pixels.All(p => p >> 24 == 255), "opaque");
            bool equal = false;
            for (int i = 0; i < 40 && !equal; i++)
            {
                feed.Read(pixels, 4);
                using var expected = ScreenCapture.Capture(region);
                equal = true;
                for (int y = 0; y < region.Height && equal; y++) equal = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(expected.GetRow(y))[..region.Width].SequenceEqual(pixels.AsSpan(y * region.Width, region.Width));
            }
            True(equal, "equal pixels");
        });
    }
}
