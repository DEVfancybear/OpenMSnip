using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using Windows.Media.Editing;
using Windows.Storage;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Cutting, cropping, sound, recovery and drawing. What is written is read again by the decoders of Windows.</summary>
public static partial class RecordingTests
{
    static string TempFile(string extension) => Path.Combine(FrameSpool.Folder, Guid.NewGuid().ToString("N") + extension);

    static AudioTrack Tone(double hertz, int milliseconds, float level = 0.3f)
    {
        var track = new AudioTrack();
        for (int at = 0; at < milliseconds; at += 20)
        {
            int start = at * 48;
            track.Add([.. Enumerable.Range(0, 960 * 2).Select(k => (float)Math.Sin((start + k / 2) * hertz * Math.Tau / 48000) * level)], 2, 48000, at);
        }
        return track;
    }

    static short[] Render(ClipSound sound, int milliseconds)
    {
        var all = new short[milliseconds / 20 * ClipSound.Chunk * 2];
        for (int at = 0; at < all.Length; at += ClipSound.Chunk * 2) sound.Read(all.AsSpan(at, ClipSound.Chunk * 2));
        return all;
    }

    /// <summary>Frequency of a tone by the number of its upward crossings.</summary>
    static double Hertz(ReadOnlySpan<short> stereo)
    {
        int crossings = 0;
        for (int i = 2; i < stereo.Length; i += 2) if (stereo[i - 2] < 0 && stereo[i] >= 0) crossings++;
        return crossings * 48000.0 / (stereo.Length / 2);
    }

    /// <summary>A pixel of a video frame as red, green, blue.</summary>
    static async Task<Func<int, int, (int R, int G, int B)>> Frame(MediaClip media, int milliseconds, int width, int height)
    {
        var composition = new MediaComposition();
        composition.Clips.Add(media.Clone());
        using var thumb = await composition.GetThumbnailAsync(TimeSpan.FromMilliseconds(milliseconds), width, height, VideoFramePrecision.NearestFrame);
        var pixels = (await (await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(thumb)).GetPixelDataAsync()).DetachPixelData();
        return (x, y) => { int i = (y * width + x) * 4; return (pixels[i + 2], pixels[i + 1], pixels[i]); };
    }

    static void Close((int R, int G, int B) color, uint expected, string what)
    {
        int r = (int)(expected >> 16 & 255), g = (int)(expected >> 8 & 255), b = (int)(expected & 255);
        True(Math.Abs(color.R - r) < 26 && Math.Abs(color.G - g) < 26 && Math.Abs(color.B - b) < 26, $"{what}: {color} instead of ({r}, {g}, {b})");
    }

    /// <summary>One color for each half second.</summary>
    static readonly uint[] s_colors = [0xFFE02020, 0xFF20A040, 0xFF2050C0, 0xFFE0C020, 0xFF202020, 0xFFF0F0F0];

    static FrameSpool Colors()
    {
        var s = new FrameSpool(W, H);
        for (int i = 0; i < s_colors.Length; i++)
        {
            // The right half is always gray, so that a crop is visible.
            var p = new uint[W * H];
            for (int y = 0; y < H; y++) { p.AsSpan(y * W, W / 2).Fill(s_colors[i]); p.AsSpan(y * W + W / 2, W / 2).Fill(0xFF808080); }
            s.Add(p, i * 500);
        }
        s.Finish(s_colors.Length * 500);
        return s;
    }

    static void ClipTests()
    {
        Test("rec: parts are split, removed, trimmed and brought back", () =>
        {
            var e = new ClipEdit(3000);
            True(!e.IsChanged && !e.CanUndo && !e.Delete(), "a whole clip");
            True(!e.Split(50) && !e.Split(2950), "too close to an end");
            True(e.Split(1000)); True(e.Split(2000)); Equal(3, e.State.Parts.Length); Equal(2, e.State.Selected);
            e.Select(1); True(e.Delete());
            True(e.State.Parts.AsSpan().SequenceEqual([new ClipPart(0, 1000), new ClipPart(2000, 3000)])); Equal(2000, e.State.Length);
            Equal(999, e.State.SourceAt(999)); Equal(2000, e.State.SourceAt(1000)); Equal(3000, e.State.SourceAt(2000)); Equal(1, e.State.PartAt(1000));
            // One drag is one step, and it ends at the neighbour.
            e.Begin(); e.Trim(1, true, 1700); e.Trim(1, true, 500); e.Commit();
            Equal(new ClipPart(1000, 3000), e.State.Parts[1]);
            e.Trim(1, true, 2990); Equal(ClipEdit.LeastPart, (int)e.State.Parts[1].Length);
            e.Undo(); Equal(1000, e.State.Parts[1].Start); e.Undo(); Equal(2000, e.State.Parts[1].Start); e.Undo(); Equal(3, e.State.Parts.Length); e.Redo(); Equal(2, e.State.Parts.Length);
            e.SetSpeed(2); e.SetCrop(new Rect(0.5f, 0, 0.5f, 1)); e.SetSound(false); e.Reset(); True(!e.IsChanged && e.CanUndo, "the whole clip again"); e.Undo();
            Equal((2.0, false), (e.State.Speed, e.State.Sound)); True(e.State.Crop is { X: 0.5f, Width: 0.5f });
            Equal(null, ClipEdit.Limit(new Rect(0, 0, 1, 1))); Equal(new Rect(0.92f, 0, ClipEdit.LeastCrop, 1), ClipEdit.Limit(new Rect(0.99f, 0, 0.001f, 1)));
            for (int i = 0; i < 90; i++) e.SetSpeed(1 + i % 3);
            int steps = 0; while (e.CanUndo) { e.Undo(); steps++; } Equal(ClipEdit.MaxHistory, steps);
        });
        TestAsync("rec: a cut and cropped GIF shows the kept parts only", async () =>
        {
            using var clip = new Clip(Colors(), []);
            // Kept: the colors 0, 1 and 4. The left half only.
            var plan = new ClipPlan([new ClipPart(0, 1000), new ClipPart(2000, 2500)], 1, 10, 0.5f, new Rect(0, 0.5f, 0.5f, 0.5f));
            var path = TempFile(".gif");
            await ClipExporter.ExportAsync(clip, plan, RecordingFormat.Gif, true, path, null, default);
            var image = GifCodec.DecodeAnimation(File.ReadAllBytes(path));
            Equal(3, image.FrameCount); Equal(1500, (int)image.TotalDuration.TotalMilliseconds);
            for (int i = 0; i < 3; i++)
            {
                using var frame = image.RenderFrame(i);
                Equal((80, 50), (frame.Width, frame.Height));
                foreach (int x in (int[])[2, 77]) { var c = frame.Sample(x, 25); Close((c.R, c.G, c.B), s_colors[i == 2 ? 4 : i], $"frame {i} at {x}"); }
            }
            True(!File.Exists(path + ".part"));
        }).GetAwaiter().GetResult();
        TestAsync("rec: a cut and cropped MP4 shows the kept parts only", async () =>
        {
            using var clip = new Clip(Colors(), [Tone(440, 3000)]);
            var plan = new ClipPlan([new ClipPart(500, 1000), new ClipPart(1500, 3000)], 2, 30, 1, new Rect(0, 0, 0.5f, 1));
            Equal(1000.0, plan.Milliseconds);
            var path = TempFile(".mp4");
            await ClipExporter.ExportAsync(clip, plan, RecordingFormat.Mp4, true, path, null, default);
            var media = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
            var video = media.GetVideoEncodingProperties();
            Equal((160u, 200u), (video.Width, video.Height)); Near(1000, media.OriginalDuration.TotalMilliseconds, 80);
            Close((await Frame(media, 130, 160, 200))(150, 100), s_colors[1], "first part"); Close((await Frame(media, 380, 160, 200))(80, 100), s_colors[3], "second part"); Close((await Frame(media, 880, 160, 200))(10, 10), s_colors[5], "the end");
        }).GetAwaiter().GetResult();
        TestAsync("rec: every frame of a long export keeps its own picture", async () =>
        {
            // The number of the frame as black and white fields. The encoders use the memory of earlier pictures again.
            const int count = 90, bits = 7;
            using var s = new FrameSpool(W, H);
            var p = new uint[W * H];
            for (int i = 0; i < count; i++)
            {
                for (int k = 0; k < p.Length; k++) p[k] = (i >> k % W * bits / W & 1) != 0 ? 0xFFFFFFFF : 0xFF000000;
                s.Add(p, i * 100);
            }
            s.Finish(count * 100);
            using var clip = new Clip(s, []);
            static int Number(Func<int, int> red) { int n = 0; for (int b = 0; b < bits; b++) if (red((b * 2 + 1) * W / (bits * 2)) > 127) n |= 1 << b; return n; }
            var plan = new ClipPlan(0, count * 100, 1, 10);
            string gif = TempFile(".gif"), mp4 = TempFile(".mp4");
            await ClipExporter.ExportAsync(clip, plan, RecordingFormat.Gif, false, gif, null, default);
            var image = GifCodec.DecodeAnimation(File.ReadAllBytes(gif));
            Equal(count, image.FrameCount);
            for (int i = 0; i < count; i++) { using var frame = image.RenderFrame(i); Equal(i, Number(x => frame.Sample(x, H / 2).R), "GIF"); }
            await ClipExporter.ExportAsync(clip, plan, RecordingFormat.Mp4, false, mp4, null, default);
            var media = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(mp4));
            // Windows Server shows every picture of its own encoder one frame late. The distance has to stay the same to the end.
            int late = -1;
            for (int i = 4; i < count; i += 4)
            {
                var frame = await Frame(media, i * 100 + 50, W, H);
                int shown = Number(x => frame(x, H / 2).R);
                if (late < 0) True((late = i - shown) is 0 or 1, $"MP4: picture {shown} at {i}");
                Equal(i - late, shown, "MP4");
            }
        }).GetAwaiter().GetResult();
        TestAsync("rec: a muted clip has no sound track, and a GIF over a minute is refused", async () =>
        {
            using var clip = new Clip(Colors(), [Tone(440, 3000)]);
            var path = TempFile(".mp4");
            await ClipExporter.ExportAsync(clip, new ClipPlan(0, 600, 1, 15), RecordingFormat.Mp4, false, path, null, default);
            Equal(0, (await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(path))).EmbeddedAudioTracks.Count);
            bool refused = false;
            try { await ClipExporter.ExportAsync(clip, new ClipPlan(0, 61_000, 1, 10), RecordingFormat.Gif, true, TempFile(".gif"), null, default); } catch (ClipTooLongException) { refused = true; }
            True(refused, "61 seconds"); True(new ClipPlan(0, 61_000, 2, 10).Milliseconds < ClipPlan.LongestGif, "faster is possible");
        }).GetAwaiter().GetResult();
        Test("rec: a faster or slower voice keeps its pitch", () =>
        {
            using var tone = Tone(440, 4000);
            foreach (double speed in (double[])[0.5, 1, 1.5, 2, 4])
            {
                var plan = new ClipPlan(0, 4000, speed, 30);
                int length = (int)plan.Milliseconds / 20 * 20;
                var sound = Render(new ClipSound([tone], plan), length);
                Near(440, Hertz(sound.AsSpan((ClipSound.Chunk * 2)..^(ClipSound.Chunk * 4))), 8);
                int peak = sound.Max(s => Math.Abs((int)s));
                Near(9830, peak, 1200);
            }
        });
        Test("rec: sound follows the cuts and the place of the preview", () =>
        {
            using (var both = Tone(440, 1000)) using (var other = Tone(440, 1000)) Near(2 * 9830, Render(new ClipSound([both, other], new ClipPlan(0, 1000, 1, 30)), 900).Max(s => Math.Abs((int)s)), 100);
            // The tone changes after one second.
            var track = new AudioTrack();
            for (int i = 0; i < 100; i++) track.Add([.. Enumerable.Range(0, 1920).Select(k => MathF.Sin((i * 960 + k / 2) * (i < 50 ? 440 : 1000) * MathF.Tau / 48000) * 0.3f)], 2, 48000, i * 20);
            var plan = new ClipPlan([new ClipPart(1000, 1500), new ClipPart(0, 500)], 1, 30);
            var sound = Render(new ClipSound([track], plan), 1200);
            int Sample(int ms) => ms * 96;
            Near(1000, Hertz(sound.AsSpan(Sample(100)..Sample(400))), 12); Near(440, Hertz(sound.AsSpan(Sample(600)..Sample(900))), 12);
            Equal(0, sound.Skip(Sample(1010)).Max(s => Math.Abs((int)s)), "silence after the end"); True(Math.Abs((int)sound[Sample(500)]) < 400, "no click at the cut");
            Near(440, Hertz(Render(new ClipSound([track], plan, from: 600), 300)), 12);
        });
        Test("rec: a recording that was not finished is found again", () =>
        {
            var spool = Record(20);
            var sound = AudioTrack.ToFile(FrameSpool.SoundFiles(spool.FilePath)[1]);
            for (int i = 0; i < 100; i++) sound.Add(new float[1920], 2, 48000, i * 20);
            var last = new uint[W * H]; spool.Read(spool.Count - 1, last);
            True(FrameSpool.Unfinished().Count == 0, "files in use belong to a running program");
            spool.Leave(); sound.Leave();
            // The computer went off while the next frame was written.
            using (var file = new FileStream(spool.FilePath, FileMode.Append)) file.Write(new byte[45]);
            var found = FrameSpool.Unfinished().Single();
            Equal((W, H, spool.Count), (found.Width, found.Height, found.Count)); Equal(1000, found.Duration);
            var clip = Clip.Recover(found);
            var again = new uint[W * H]; clip.Frames.Read(clip.Frames.Count - 1, again);
            True(again.AsSpan().SequenceEqual(last)); Equal(1, clip.Audio.Count); Equal(2000, clip.Frames.Duration, "the sound went on");
            clip.Frames.Settle();
            clip.Leave();
            True(File.Exists(spool.FilePath)); Equal(0, FrameSpool.Unfinished().Count, "what was saved is not offered");
            True(!File.Exists(spool.FilePath) && !File.Exists(FrameSpool.SoundFiles(spool.FilePath)[1]), "and its files are deleted");
        });
        Test("rec: a still screen keeps its length after a crash", () =>
        {
            var spool = new FrameSpool(W, H);
            for (int i = 0; i <= 50; i++) spool.Add(Scene(0), i * 100);
            spool.Leave();
            using var found = FrameSpool.Unfinished().Single();
            Equal(1, found.Count); Near(5000, found.Duration, 1000);
        });
        Test("rec: marks are undone, cleared, and fade by themselves", () =>
        {
            Annotation Box(float x) => new Annotation.Shape(ToolKind.Rect, new Rect(x, 10, 40, 40));
            var ink = new RecordingInk();
            True(!ink.Add(new Annotation.Shape(ToolKind.Rect, new Rect(1, 1, 2, 2)), false, 0), "a click is no rectangle");
            ink.Add(Box(0), false, 0); ink.Add(Box(100), false, 0); ink.Clear(0); True(ink.Marks.IsEmpty); ink.Undo(0); Equal(2, ink.Marks.Count); ink.Undo(0); Equal(1, ink.Marks.Count); ink.Redo(0); Equal(2, ink.Marks.Count);
            ink.Add(Box(200), true, 1000); True(ink.IsFading);
            Equal(1f, RecordingInk.Opacity(ink.Marks[2], 1500)); Near(0.5, RecordingInk.Opacity(ink.Marks[2], 1000 + RecordingInk.FadeMilliseconds - RecordingInk.FadeTail / 2), 0.02);
            ink.Prune(1000 + RecordingInk.FadeMilliseconds + 1); Equal(2, ink.Marks.Count); True(!ink.IsFading);
            ink.Undo(9000); Equal(1, ink.Marks.Count, "the faded mark is no step any more");
            for (int i = 0; i < 100; i++) ink.Add(Box(i), false, 9000);
            Equal(RecordingInk.MaxMarks, ink.Marks.Count);
            var steps = new RecordingInk(); steps.Add(new Annotation.Step(steps.NextStep, Point.Zero), false, 0); Equal(2, steps.NextStep);
        });
        Test("rec: marks are drawn with a light edge, and a spotlight darkens the rest", () =>
        {
            Bitmap Draw(long now, params InkMark[] marks) => Pixels.Render(new PixelSize(200, 120), 1, dc => { dc.FillRect(new Rect(0, 0, 200, 120), Color.Parse("#404040")); InkRenderer.Draw(dc, new Rect(0, 0, 200, 120), marks, now); });
            var red = new AnnotationStyle { Color = Color.Parse("#e02020"), LineWidth = 4 };
            using var box = Draw(0, new InkMark(new Annotation.Shape(ToolKind.Rect, new Rect(50, 30, 100, 60)) { Style = red }, false, 0));
            Rgb line = box.Sample(100, 30), edge = box.Sample(100, 27), inside = box.Sample(100, 60);
            True(line.R > 200 && line.G < 60, $"line {line}"); True(edge.G > 90, $"edge {edge}"); Equal(0x40, inside.R);
            using var light = Draw(0, new InkMark(new Annotation.Shape(ToolKind.Spotlight, new Rect(50, 30, 100, 60)) { Style = red }, false, 0));
            Equal(0x40, light.Sample(100, 60).R); True(light.Sample(10, 10).R < 0x26, "dark outside");
            var pen = new InkMark(new Annotation.Freehand(ToolKind.Pen, [new Point(10, 60), new Point(100, 60), new Point(190, 60)]) { Style = red }, true, 0);
            using var gone = Draw(RecordingInk.FadeMilliseconds + 1, pen); Equal(0x40, gone.Sample(100, 60).R);
            using var half = Draw(RecordingInk.FadeMilliseconds - RecordingInk.FadeTail / 2, pen); using var full = Draw(0, pen); True(half.Sample(100, 60).R < full.Sample(100, 60).R && half.Sample(100, 60).R > 0x50, "half faded");
        });
        Test("rec: sizes, rates and settings stay in their limits", () =>
        {
            var whole = new PixelRect(0, 0, 3840, 2160);
            Equal(0.25f, ClipPlan.ScaleFor(whole, 960)); Equal(1f, ClipPlan.ScaleFor(whole, 0)); Equal(1f, ClipPlan.ScaleFor(new PixelRect(0, 0, 300, 200), 960));
            // Double size, unless the encoder would get too much to do.
            foreach (var (width, height, scale) in ((int, int, float)[])[(300, 200, 2), (1920, 1080, 2), (2048, 1152, 2), (1000, 2048, 2), (2050, 500, 1), (2048, 1300, 1), (3840, 2160, 1)]) Equal(scale, ClipPlan.ScaleFor(new PixelRect(0, 0, width, height), RecordingOptions.Doubled), $"{width} × {height}");
            Equal(120, ClipDelivery.VideoRate(120, new PixelRect(0, 0, 1920, 1080), 1)); Equal(60, ClipDelivery.VideoRate(120, new PixelRect(0, 0, 1920, 1080), 2)); Equal(120, ClipDelivery.VideoRate(120, new PixelRect(0, 0, 1000, 600), 2));
            True(ClipDelivery.Sizes(video: true).Contains(RecordingOptions.Doubled) && !ClipDelivery.Sizes(video: false).Contains(RecordingOptions.Doubled), "a GIF has all colors already");
            var doubled = AppConfig.Parse("""{ "recording": { "gifSize": -2, "videoSize": -2 } }""").Recording; Equal((0, RecordingOptions.Doubled), (doubled.GifSize, doubled.VideoSize));
            Equal(new PixelRect(100, 0, 160, 100), ClipPlan.Region(new Rect(0.3125f, 0, 0.503f, 0.5f), W, H, even: true));
            Equal(60, ScreenRecorder.Rate(120, whole)); Equal(120, ScreenRecorder.Rate(120, new PixelRect(0, 0, 1920, 1080))); Equal(120, ScreenRecorder.Rate(500, new PixelRect(0, 0, 100, 100)));
            var o = AppConfig.Parse("""{ "recording": { "fps": 900, "gifFps": 0, "gifSize": -4, "videoSize": 5, "finish": 77 } }""").Recording;
            Equal((120, 1, 0, 160, RecordingTarget.Edit), (o.Fps, o.GifFps, o.GifSize, o.VideoSize, o.Finish));
            True(AppConfig.Parse("""{ "recording": null }""").Recording.Countdown);
        });
    }
}
