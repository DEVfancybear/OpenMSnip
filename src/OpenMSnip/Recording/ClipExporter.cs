using System.Runtime.InteropServices.WindowsRuntime;
using AwAUI;
using OpenMSnip.Core;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using AudioTrack = OpenMSnip.Core.AudioTrack;

namespace OpenMSnip.Recording;

/// <summary>A finished recording: frames and, for video, up to two sound tracks.</summary>
public sealed class Clip(FrameSpool frames, IReadOnlyList<AudioTrack> audio, float scale) : IDisposable
{
    public FrameSpool Frames => frames;
    public IReadOnlyList<AudioTrack> Audio { get; } = [.. audio.Where(a => !a.IsEmpty)];
    /// <summary>Scale of the display it was recorded on.</summary>
    public float DisplayScale => scale;
    public void Dispose() => frames.Dispose();
}

public static class ClipExporter
{
    public static async Task ExportAsync(Clip clip, ClipPlan plan, RecordingFormat format, bool sound, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        try
        {
            if (format == RecordingFormat.Gif) await Task.Run(() => Gif(clip, plan, temp, progress, cancel), cancel);
            else await Task.Run(() => Mp4(clip, plan, sound && clip.Audio.Count > 0, temp, progress, cancel), cancel);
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
            gif.Add(VideoFrames.Scale(pixels, f.Width, f.Height, size, plan.Scale), frames[i].Hundredths);
            progress?.Report((i + 1.0) / frames.Count);
        }
        gif.Finish();
    }

    static async Task Mp4(Clip clip, ClipPlan plan, bool sound, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        var f = clip.Frames;
        var size = plan.Size(f.Width, f.Height, even: true);
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, (uint)size.Width, (uint)size.Height);
        (input.FrameRate.Numerator, input.FrameRate.Denominator) = ((uint)plan.Fps, 1);
        var video = new VideoStreamDescriptor(input);
        const int chunk = AudioTrack.Rate / 50;
        var audio = sound ? new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(AudioTrack.Rate, 2, 16)) : null;
        var source = audio is null ? new MediaStreamSource(video) : new MediaStreamSource(video, audio);
        source.Duration = TimeSpan.FromMilliseconds(plan.Milliseconds);
        source.BufferTime = TimeSpan.Zero;
        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);

        int frame = 0, lastIndex = -1, audioChunk = 0, audioChunks = (int)Math.Ceiling(plan.Milliseconds / 20);
        var pixels = new uint[f.Width * f.Height];
        byte[] nv12 = [];
        Exception? failure = null;
        source.SampleRequested += (_, e) =>
        {
            try
            {
                if (cancel.IsCancellationRequested) return;
                if (e.Request.StreamDescriptor is VideoStreamDescriptor)
                {
                    if (frame >= plan.FrameCount) return;
                    int index = f.IndexAt(plan.SourceTime(frame));
                    if (index != lastIndex)
                    {
                        f.Read(index, pixels);
                        nv12 = VideoFrames.ToNv12(VideoFrames.Scale(pixels, f.Width, f.Height, size, plan.Scale), size.Width, size.Height);
                        lastIndex = index;
                    }
                    var sample = MediaStreamSample.CreateFromBuffer(nv12.AsBuffer(), TimeSpan.FromTicks(frame * TimeSpan.TicksPerSecond / plan.Fps));
                    sample.Duration = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / plan.Fps);
                    e.Request.Sample = sample;
                    frame++;
                    progress?.Report(frame / (double)plan.FrameCount);
                }
                else
                {
                    if (audioChunk >= audioChunks) return;
                    Span<int> mix = stackalloc int[chunk * 2];
                    mix.Clear();
                    double start = plan.Start * (double)AudioTrack.Rate / 1000 + (double)audioChunk * chunk * plan.Speed;
                    foreach (var track in clip.Audio) track.MixInto(mix, start, plan.Speed);
                    var bytes = new byte[chunk * 4];
                    var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes);
                    for (int i = 0; i < samples.Length; i++) samples[i] = (short)Math.Clamp(mix[i], short.MinValue, short.MaxValue);
                    var sample = MediaStreamSample.CreateFromBuffer(bytes.AsBuffer(), TimeSpan.FromMilliseconds(audioChunk * 20));
                    sample.Duration = TimeSpan.FromMilliseconds(20);
                    e.Request.Sample = sample;
                    audioChunk++;
                }
            }
            catch (Exception x) { failure = x; }
        };

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        (profile.Video.Width, profile.Video.Height) = ((uint)size.Width, (uint)size.Height);
        (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = ((uint)plan.Fps, 1);
        profile.Video.Bitrate = (uint)Math.Clamp((long)(size.Width * (long)size.Height * plan.Fps * 0.16), 1_500_000, 40_000_000);
        if (sound) profile.Audio = AudioEncodingProperties.CreateAac(AudioTrack.Rate, 2, 160_000); else profile.Audio = null;
        using (var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
        using (var stream = file.AsRandomAccessStream())
        {
            var prepared = await new MediaTranscoder { AlwaysReencode = true }.PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException(L.T("Windows cannot create this video: {0}", prepared.FailureReason));
            await prepared.TranscodeAsync().AsTask(cancel);
        }
        cancel.ThrowIfCancellationRequested();
        if (failure is not null) throw failure;
    }
}
