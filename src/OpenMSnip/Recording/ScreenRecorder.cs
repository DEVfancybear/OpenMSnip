using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Recording;

/// <summary>Grabs a region at a steady rate into a <see cref="FrameSpool"/>, with sound on the same clock.</summary>
public sealed class ScreenRecorder : IDisposable
{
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

    public ScreenRecorder(PixelRect region, int fps, bool cursor, bool systemAudio, bool microphone)
    {
        (_region, _fps, _cursor) = (region, Math.Clamp(fps, 1, 60), cursor);
        _spool = new FrameSpool(region.Width, region.Height);
        if (systemAudio) AddSound(false);
        if (microphone) AddSound(true);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Screen recorder", Priority = ThreadPriority.AboveNormal };
        _clock.Start();
        _thread.Start();
    }

    void AddSound(bool microphone)
    {
        var track = new AudioTrack();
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
            Log.Warn("audio", microphone ? "Microphone is not available" : "System audio is not available", e);
            Warnings.Add(microphone ? L.T("The microphone is not available") : L.T("System sound is not available"));
        }
    }

    public void Pause() { _clock.Stop(); _wake.Reset(); }
    public void Resume() { _clock.Start(); _wake.Set(); }

    void Loop()
    {
        Win32.timeBeginPeriod(1);
        try
        {
            using var grabber = new ScreenCapture.Grabber(_region.Width, _region.Height);
            var pixels = new uint[_region.Width * _region.Height];
            double next = 0, step = 1000.0 / _fps;
            while (!_stop)
            {
                _wake.Wait();
                if (_stop) break;
                double now = _clock.Elapsed.TotalMilliseconds;
                if (now < next) { Thread.Sleep(Math.Max(1, (int)(next - now))); continue; }
                grabber.Grab(_region.X, _region.Y, _cursor);
                Opaque(MemoryMarshal.Cast<byte, uint>(grabber.Pixels), pixels);
                _spool.Add(pixels, (long)now);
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
        finally { Win32.timeEndPeriod(1); }
    }

    static void Opaque(ReadOnlySpan<uint> source, Span<uint> target)
    {
        var alpha = new Vector<uint>(0xFF000000);
        int i = 0;
        for (; i <= source.Length - Vector<uint>.Count; i += Vector<uint>.Count) (new Vector<uint>(source[i..]) | alpha).CopyTo(target[i..]);
        for (; i < source.Length; i++) target[i] = source[i] | 0xFF000000;
    }

    void End()
    {
        _stop = true;
        _clock.Stop();
        _wake.Set();
        foreach (var s in _sources) s.Dispose();
        _sources.Clear();
        _thread.Join();
    }

    /// <summary>Returns null when not a single frame was recorded.</summary>
    public Clip? Stop(float scale)
    {
        End();
        _spool.Finish(_clock.ElapsedMilliseconds);
        if (_spool.Count > 0) return new Clip(_spool, _tracks, scale);
        _spool.Dispose();
        return null;
    }

    /// <summary>Stops and throws the recording away.</summary>
    public void Dispose() { End(); _spool.Dispose(); }
}
