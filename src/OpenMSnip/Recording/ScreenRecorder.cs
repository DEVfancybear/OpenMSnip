using System.Diagnostics;
using System.Runtime.InteropServices;
using AwAUI;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Recording;

/// <summary>Grabs a region at a steady rate into a <see cref="FrameSpool"/>, with sound on the same clock.</summary>
public sealed class ScreenRecorder : IDisposable
{
    /// <summary>Tests put another picture here, so that nothing of the real screen is recorded.</summary>
    internal static Action<PixelRect, Span<uint>, long>? Simulated;

    readonly PixelRect _region;
    readonly int _fps;
    readonly bool _cursor;
    readonly FrameSpool _spool;
    readonly Stopwatch _clock = new();
    readonly List<AudioTrack> _tracks = [];
    readonly List<AudioCapture> _sources = [];
    readonly ManualResetEventSlim _wake = new(true);
    readonly Thread _thread;
    volatile bool _stop;

    /// <summary>Raised on the recording thread when grabbing stops by itself, for example because the disk is full.</summary>
    public event Action<Exception>? Failed;
    public long Milliseconds => _clock.ElapsedMilliseconds;
    public bool IsPaused => !_clock.IsRunning;
    /// <summary>Sound that was asked for but is not available.</summary>
    public List<string> Warnings { get; } = [];
    /// <summary>The microphone is missing or Windows does not allow its use.</summary>
    public bool MicrophoneMissing { get; private set; }

    public ScreenRecorder(PixelRect region, int fps, bool cursor, bool systemAudio, bool microphone, float scale = 1)
    {
        (_region, _fps, _cursor) = (region, Rate(fps, region), cursor);
        _spool = new FrameSpool(region.Width, region.Height, scale);
        if (systemAudio) AddSound(false);
        if (microphone) AddSound(true);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Screen recorder", Priority = ThreadPriority.AboveNormal };
        _clock.Start();
        _thread.Start();
    }

    /// <summary>Very large pictures cannot be read more than 60 times a second.</summary>
    public static int Rate(int fps, PixelRect region) => Math.Clamp(fps, 1, Math.Max(region.Width, region.Height) > 2560 ? 60 : 120);

    /// <summary>
    /// The editor can still make an MP4 of a recording that began as a GIF. A multiple of the rate of the GIF gives it more
    /// pictures, and those of the GIF keep equal distances.
    /// </summary>
    public static int RateFor(RecordingOptions options, bool video) => video ? options.Fps : options.GifFps * Math.Max(1, options.Fps / options.GifFps);

    void AddSound(bool microphone)
    {
        var track = AudioTrack.ToFile(FrameSpool.SoundFiles(_spool.FilePath)[microphone ? 1 : 0]);
        try
        {
            _sources.Add(new AudioCapture(microphone, samples =>
            {
                if (_clock.IsRunning) track.Add(samples, 2, AudioTrack.Rate, _clock.Elapsed.TotalMilliseconds - samples.Length / 2 * 1000.0 / AudioTrack.Rate);
            }));
            _tracks.Add(track);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidCastException)
        {
            track.Dispose();
            Log.Warn("audio", microphone ? "Microphone is not available" : "System audio is not available", e);
            Warnings.Add(microphone ? L.T("The microphone is not available") : L.T("System sound is not available"));
            MicrophoneMissing |= microphone;
        }
    }

    public void Pause() { _clock.Stop(); _wake.Reset(); }
    public void Resume() { _clock.Start(); _wake.Set(); }

    void Loop()
    {
        Win32.timeBeginPeriod(1);
        // Neither the display nor the computer goes to sleep while this thread records, also during a pause.
        Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS | Win32.ES_SYSTEM_REQUIRED | Win32.ES_DISPLAY_REQUIRED);
        try
        {
            using var feed = Simulated is null ? new RegionFeed(_region, _cursor) : null;
            if (feed is { IsFast: false }) Log.Info("record", "The graphics card does not offer the picture of this display; reading it through GDI");
            var pixels = new uint[_region.Width * _region.Height];
            double next = 0, step = 1000.0 / _fps;
            // The next picture of the display is worth a short wait, because a tick can come just before it.
            int patience = (int)Math.Min(step / 2, 8);
            while (!_stop)
            {
                _wake.Wait();
                if (_stop) break;
                double now = _clock.Elapsed.TotalMilliseconds;
                if (now < next) { Thread.Sleep(Math.Max(1, (int)(next - now))); continue; }
                bool changed = true;
                if (feed is null) Simulated?.Invoke(_region, pixels, (long)now); else changed = feed.Read(pixels, patience);
                // The time of the tick, not that of its small delay: an export then finds one frame for each of its own.
                if (changed) _spool.Add(pixels, (long)next); else _spool.Still((long)next);
                // A slow computer drops frames instead of falling behind.
                next = Math.Max(next + step, now - step);
            }
        }
        catch (Exception e)
        {
            _clock.Stop();
            Log.Error("record", "Recording stopped", e);
            Failed?.Invoke(e);
        }
        finally
        {
            Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS);
            Win32.timeEndPeriod(1);
        }
    }

    /// <summary>Returns null when not a single frame was recorded.</summary>
    public Clip? Stop()
    {
        _stop = true;
        _clock.Stop();
        _wake.Set();
        foreach (var s in _sources) s.Dispose();
        _sources.Clear();
        _thread.Join();
        var clip = new Clip(_spool, _tracks);
        if (_spool.Count > 0) { _spool.Finish(_clock.ElapsedMilliseconds); return clip; }
        clip.Dispose();
        return null;
    }

    /// <summary>Stops and throws the recording away.</summary>
    public void Dispose() => Stop()?.Dispose();
}
