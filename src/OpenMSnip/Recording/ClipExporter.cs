using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;
using AudioTrack = OpenMSnip.Core.AudioTrack;

namespace OpenMSnip.Recording;

/// <summary>A finished recording: frames and, for video, up to two sound tracks. It owns their files.</summary>
public sealed class Clip : IDisposable
{
    public FrameSpool Frames { get; }
    public IReadOnlyList<AudioTrack> Audio { get; }
    /// <summary>Scale of the display it was recorded on.</summary>
    public float DisplayScale => Frames.Scale;

    public Clip(FrameSpool frames, IReadOnlyList<AudioTrack> audio)
    {
        Frames = frames;
        foreach (var silent in audio.Where(a => a.IsEmpty)) silent.Dispose();
        Audio = [.. audio.Where(a => !a.IsEmpty)];
    }

    /// <summary>A recording that an earlier run did not finish, with the sound that belongs to it.</summary>
    public static Clip Recover(FrameSpool frames)
    {
        List<AudioTrack> tracks = [.. FrameSpool.SoundFiles(frames.FilePath).Where(File.Exists).Select(AudioTrack.ToFile)];
        frames.Finish(tracks.Select(t => t.Duration).DefaultIfEmpty(0).Max());
        return new Clip(frames, tracks);
    }

    /// <summary>The picture that a plan makes of the frame at a time of the recording.</summary>
    public Bitmap Picture(ClipPlan plan, long time)
    {
        var pixels = new uint[Frames.Width * Frames.Height];
        Frames.Read(Frames.IndexAt(time), pixels);
        var size = plan.Size(Frames.Width, Frames.Height, even: false);
        return VideoFrames.ToBitmap(plan.Picture(pixels, Frames.Width, Frames.Height, even: false), size.Width, size.Height);
    }

    /// <summary>Closes the files and leaves them for the next start, because the program ends.</summary>
    public void Leave()
    {
        Frames.Leave();
        foreach (var a in Audio) a.Leave();
    }

    public void Dispose()
    {
        Frames.Dispose();
        foreach (var a in Audio) a.Dispose();
    }
}

public static class ClipExporter
{
    public static async Task ExportAsync(Clip clip, ClipPlan plan, RecordingFormat format, bool sound, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        if (format == RecordingFormat.Gif && plan.Milliseconds > ClipPlan.LongestGif + 100) throw new ClipTooLongException();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        try
        {
            if (format == RecordingFormat.Gif) await Task.Run(() => Gif(clip, plan, temp, progress, cancel), cancel);
            else await Task.Run(() => Mp4(clip, plan, sound && clip.Audio.Count > 0 ? new ClipSound(clip.Audio, plan) : null, temp, progress, cancel), cancel);
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    static void Gif(Clip clip, ClipPlan plan, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        var f = clip.Frames;
        var size = plan.Size(f.Width, f.Height, even: false);
        var frames = plan.GifFrames(f);
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        using var gif = new GifEncoder(file, size.Width, size.Height);
        var pixels = new uint[f.Width * f.Height];
        for (int i = 0; i < frames.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            f.Read(frames[i].Index, pixels);
            var canvas = gif.Canvas();
            plan.Picture(pixels, f.Width, f.Height, even: false, canvas);
            gif.Add(canvas, frames[i].Hundredths);
            progress?.Report((i + 1.0) / frames.Count);
        }
        gif.Finish();
    }

    static async Task Mp4(Clip clip, ClipPlan plan, ClipSound? sound, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        var f = clip.Frames;
        var size = plan.Size(f.Width, f.Height, even: true);
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, (uint)size.Width, (uint)size.Height);
        (input.FrameRate.Numerator, input.FrameRate.Denominator) = ((uint)plan.Fps, 1);
        var source = new MediaStreamSource(new VideoStreamDescriptor(input));
        if (sound is not null) source.AddStreamDescriptor(new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(AudioTrack.Rate, 2, 16)));
        source.Duration = TimeSpan.FromMilliseconds(plan.Milliseconds);
        source.BufferTime = TimeSpan.Zero;
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);

        int frame = 0, step = 0, lastIndex = -1, steps = (int)Math.Ceiling(plan.Milliseconds / 20);
        uint[] pixels = new uint[f.Width * f.Height], scaled = new uint[size.Width * size.Height];
        var pictures = new List<VideoPicture>();
        VideoPicture? picture = null;
        Exception? failure = null;
        source.SampleRequested += (_, e) =>
        {
            try
            {
                if (cancel.IsCancellationRequested) return;
                if (e.Request.StreamDescriptor is AudioStreamDescriptor)
                {
                    if (step >= steps) return;
                    var bytes = new byte[ClipSound.Chunk * 4];
                    sound!.Read(MemoryMarshal.Cast<byte, short>(bytes));
                    var sample = MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(), TimeSpan.FromMilliseconds(step++ * 20));
                    sample.Duration = TimeSpan.FromMilliseconds(20);
                    e.Request.Sample = sample;
                }
                else
                {
                    if (frame >= plan.FrameCount) return;
                    int index = f.IndexAt(plan.ShownTime(frame));
                    if (picture is null || index != lastIndex)
                    {
                        f.Read(index, pixels);
                        plan.Picture(pixels, f.Width, f.Height, even: true, scaled);
                        picture = pictures.Find(p => p.IsFree);
                        if (picture is null) pictures.Add(picture = new VideoPicture(VideoFrames.Nv12Bytes(size)));
                        VideoFrames.ToNv12(scaled, size.Width, size.Height, picture.Data);
                        lastIndex = index;
                    }
                    var sample = picture.Sample(TimeSpan.FromTicks(frame * TimeSpan.TicksPerSecond / plan.Fps));
                    sample.Duration = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / plan.Fps);
                    e.Request.Sample = sample;
                    frame++;
                    progress?.Report(frame / (double)plan.FrameCount);
                }
            }
            catch (Exception x) { failure = x; }
        };

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        (profile.Video.Width, profile.Video.Height) = ((uint)size.Width, (uint)size.Height);
        (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = ((uint)plan.Fps, 1);
        // At double size four pixels are the same, so half of the data for each one shows no difference.
        double bits = plan.Scale > 1 ? 0.08 : 0.16;
        profile.Video.Bitrate = (uint)Math.Clamp((long)(size.Width * (long)size.Height * plan.Fps * bits), 1_500_000, 40_000_000);
        profile.Video.ProfileId = H264ProfileIds.High;
        profile.Audio = sound is null ? null : AudioEncodingProperties.CreateAac(AudioTrack.Rate, 2, 160_000);
        using (var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
        using (var stream = file.AsRandomAccessStream())
        {
            var prepared = await new MediaTranscoder { AlwaysReencode = true }.PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException(L.T("Windows cannot create this video: {0}", prepared.FailureReason));
            await prepared.TranscodeAsync().AsTask(cancel);
        }
        cancel.ThrowIfCancellationRequested();
        if (failure is not null) throw failure;
        using var written = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
        if (!VideoColors.Describe(written)) Log.Warn("clip", "The video does not say what its colors mean");
    }
}

/// <summary>
/// A picture for the video encoder. Windows reads it some time after it asked for it, so the memory serves another
/// picture only when all samples with it were processed.
/// </summary>
sealed class VideoPicture
{
    readonly IBuffer _buffer;
    int _samples;

    public byte[] Data { get; }
    public bool IsFree => Volatile.Read(ref _samples) == 0;

    public VideoPicture(int bytes) => _buffer = (Data = new byte[bytes]).AsBuffer();

    public MediaStreamSample Sample(TimeSpan time)
    {
        var sample = MediaStreamSample.CreateFromBuffer(_buffer, time);
        Interlocked.Increment(ref _samples);
        sample.Processed += (_, _) => Interlocked.Decrement(ref _samples);
        return sample;
    }
}

/// <summary>The message tells the user what to do.</summary>
public sealed class ClipTooLongException() : InvalidOperationException(L.T("A GIF can be at most 60 seconds long. Cut the clip, make it faster or choose MP4"));
