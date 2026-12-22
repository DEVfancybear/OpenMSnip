using System.Diagnostics;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Controls;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>Plays a finished recording, cuts its start and end, and writes the file.</summary>
public sealed class ClipEditor : Component
{
    const int Thumbnails = 12;
    static readonly double[] s_speeds = [0.5, 1, 1.5, 2, 3, 4];
    static readonly int[] s_scales = [100, 75, 50, 33];
    readonly Clip _clip;
    readonly long _length;
    readonly Ref<Element> _root = new(), _view = new(), _bar = new();
    readonly Bitmap?[] _thumbs = new Bitmap?[Thumbnails];
    readonly uint[] _pixels;
    // The renderer may still read the last picture, so three take turns.
    readonly Bitmap[] _pictures;
    readonly CancellationTokenSource _closing = new();
    CancellationTokenSource? _export;
    Window? _window;
    RecordingFormat _format = App.Config.RecordingFormat;
    long _start, _end, _at;
    int _picture, _shown = -1, _drag, _speed = 1, _scale;
    bool _playing, _loading, _sound = true, _saved, _confirmed;
    double _progress;

    ClipEditor(Clip clip)
    {
        _clip = clip;
        _length = _end = Math.Max(1, clip.Frames.Duration);
        _pixels = new uint[clip.Frames.Width * clip.Frames.Height];
        _pictures = [.. Enumerable.Range(0, 3).Select(_ => new Bitmap(new PixelSize(clip.Frames.Width, clip.Frames.Height), PixelFormat.Bgra8888))];
    }

    static readonly List<Window> s_open = [];
    public static bool IsOpen { get { s_open.RemoveAll(w => w.IsClosed); return s_open.Count > 0; } }

    /// <summary>The tray menu leads back to a recording that is not saved yet.</summary>
    public static void BringBack()
    {
        if (!IsOpen) return;
        if (s_open[^1].WindowState == WindowState.Minimized) s_open[^1].WindowState = WindowState.Normal;
        s_open[^1].ForceForeground();
    }

    public static Window Show(Clip clip)
    {
        var editor = new ClipEditor(clip);
        float w = Math.Clamp(clip.Frames.Width / clip.DisplayScale + 32, 640, 1100), h = Math.Clamp(clip.Frames.Height / clip.DisplayScale + 190, 420, 780);
        var window = ToolWindow.Show(L.T("Recording"), editor, new Size(w, h), min: new Size(640, 380));
        editor._window = window;
        window.Closing += editor.MayClose;
        s_open.Add(window);
        return window;
    }

    int[] Rates => _format == RecordingFormat.Gif ? [8, 10, 15, 20, 25] : [15, 24, 30, 60];
    int _gifFps = App.Config.Recording.GifFps, _videoFps = App.Config.Recording.Fps;
    int Fps { get => _format == RecordingFormat.Gif ? _gifFps : _videoFps; set { if (_format == RecordingFormat.Gif) _gifFps = value; else _videoFps = value; } }
    ClipPlan Plan => new(_start, _end, s_speeds[_speed], Fps, s_scales[_scale] / 100f);

    protected override void OnMount()
    {
        _root.Current?.Focus();
        Ui.Run("clip", LoadThumbnails);
        Play();
    }

    protected override void OnUnmount()
    {
        _closing.Cancel();
        _export?.Cancel();
        // An export or a frame that is being read has to end before the file goes away.
        _ = Task.Run(async () => { for (int i = 0; i < 100 && (_loading || _export is not null); i++) await Task.Delay(50); _clip.Dispose(); });
    }

    /// <summary>A recording cannot be made again, so closing without saving asks first.</summary>
    bool MayClose()
    {
        if (_saved || _confirmed) return true;
        Ui.Run("clip", async () =>
        {
            if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Discard this recording?"), L.T("It has not been saved or copied."), L.T("Discard"), L.T("Keep"), destructive: true)) return;
            _confirmed = true;
            _window?.Close();
        });
        return false;
    }

    // ---- playback ----

    async Task LoadThumbnails()
    {
        var f = _clip.Frames;
        for (int i = 0; i < Thumbnails && !_closing.IsCancellationRequested; i++)
        {
            int index = f.IndexAt(_length * i / Thumbnails);
            _thumbs[i] = await Task.Run(() =>
            {
                var p = new uint[f.Width * f.Height];
                f.Read(index, p);
                float scale = Math.Min(1, 96f / f.Height);
                var size = new PixelSize(Math.Max(1, (int)MathF.Round(f.Width * scale)), Math.Max(1, (int)MathF.Round(f.Height * scale)));
                return VideoFrames.ToBitmap(VideoFrames.Scale(p, f.Width, f.Height, size, scale), size.Width, size.Height);
            });
            (_bar.Current as DrawingSurfaceElement)?.InvalidatePaint();
        }
    }

    void Play()
    {
        if (_playing) { _playing = false; Invalidate(); return; }
        _playing = true;
        if (_at < _start || _at >= _end) _at = _start;
        Invalidate();
        Ui.Run("clip", async () =>
        {
            var clock = Stopwatch.StartNew();
            double last = 0;
            while (_playing && !_closing.IsCancellationRequested)
            {
                double now = clock.Elapsed.TotalMilliseconds;
                _at += (long)((now - last) * s_speeds[_speed]);
                last = now;
                if (_at >= _end) _at = _start;
                await ShowFrame();
                await Task.Delay(15);
            }
        });
    }

    async Task ShowFrame()
    {
        (_bar.Current as DrawingSurfaceElement)?.InvalidatePaint();
        if (_loading) return;
        _loading = true;
        try
        {
            // Scrubbing moves on while a frame is read, so the newest position is read until it is reached.
            for (int index; (index = _clip.Frames.IndexAt(_at)) != _shown && !_closing.IsCancellationRequested;)
            {
                var target = _pictures[(_picture + 1) % 3];
                await Task.Run(() =>
                {
                    _clip.Frames.Read(index, _pixels);
                    for (int y = 0; y < target.Height; y++) _pixels.AsSpan(y * target.Width, target.Width).CopyTo(MemoryMarshal.Cast<byte, uint>(target.GetRow(y)));
                });
                target.Invalidate();
                _picture = (_picture + 1) % 3;
                _shown = index;
                (_view.Current as DrawingSurfaceElement)?.InvalidatePaint();
            }
        }
        finally { _loading = false; }
    }

    // ---- export ----

    string FileName() => FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, Plan.Size(_clip.Frames.Width, _clip.Frames.Height, false).Width, Plan.Size(_clip.Frames.Width, _clip.Frames.Height, false).Height, _format == RecordingFormat.Gif ? "gif" : "mp4");

    void Export(Func<Task<string?>> choose, Func<string, Task> done) => Ui.Run("clip", async () =>
    {
        if (_export is not null) return;
        _playing = false;
        if (await choose() is not { } path) return;
        _export = new CancellationTokenSource();
        _progress = 0;
        Invalidate();
        long shown = 0;
        try
        {
            var progress = new Progress<double>(p => { if (Environment.TickCount64 - shown < 80) return; shown = Environment.TickCount64; _progress = p; Invalidate(); });
            await ClipExporter.ExportAsync(_clip, Plan, _format, _sound, path, progress, _export.Token);
            _saved = true;
            App.Controller.RecordingSaved(path);
            await done(path);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Error("clip", "Export failed", e); Toast.Show(L.T("Could not save: {0}", e.Message), ToastKind.Error); }
        finally { _export = null; if (!_closing.IsCancellationRequested) Invalidate(); }
    });

    static string SizeOf(string path) => new FileInfo(path).Length is var n && n < 1_000_000 ? $"{n / 1000.0:0} KB" : $"{n / 1_000_000.0:0.0} MB";

    void Save() => Export(() => { Directory.CreateDirectory(ImageActions.SaveFolder); return Task.FromResult<string?>(FilenameTemplate.UniquePath(ImageActions.SaveFolder, FileName())); }, path =>
    {
        Toast.Show(L.T("Saved: {0}", $"{Path.GetFileName(path)} ({SizeOf(path)})"));
        return Task.CompletedTask;
    });

    void SaveAs() => Export(async () =>
    {
        string extension = _format == RecordingFormat.Gif ? "gif" : "mp4";
        var type = new FilePickerFileType(extension.ToUpperInvariant());
        type.Patterns.Add("*." + extension);
        var options = new FilePickerOptions { Title = L.T("Save recording"), SuggestedFileName = FileName(), DefaultExtension = extension };
        options.FileTypes.Add(type);
        var picked = await Application.Current!.Platform.Files.PickSaveFileAsync(options);
        if (picked.Status != PickerStatus.Ok || picked.Value?.Path is not { } path) return null;
        // The format is chosen in this window, so a name like "clip.mp4" for a GIF gets the right extension too.
        return Path.GetExtension(path).Equals("." + extension, StringComparison.OrdinalIgnoreCase) ? path : FilenameTemplate.UniquePath(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "." + extension);
    }, path => { Toast.Show(L.T("Saved: {0}", $"{Path.GetFileName(path)} ({SizeOf(path)})")); return Task.CompletedTask; });

    /// <summary>The clipboard holds a file, which chat programs and folders accept.</summary>
    void Copy() => Export(() => Task.FromResult<string?>(FilenameTemplate.UniquePath(ClipFolder(), FileName())), async path =>
    {
        bool ok = await ImageActions.CopyFilesAsync([path]);
        Toast.Show(ok ? L.T("Copied the file ({0})", SizeOf(path)) : L.T("The clipboard is in use by another program"), ok ? ToastKind.Success : ToastKind.Error);
    });

    /// <summary>Copied clips live in the temporary folder for some days.</summary>
    static string ClipFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenMSnip", "clips"));
        foreach (var old in folder.EnumerateFiles().Where(f => f.Extension is ".gif" or ".mp4" && f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-3)))
            try { old.Delete(); } catch (IOException) { }
        return folder.FullName;
    }

    // ---- view ----

    protected override string GlobalStyleSheet => """
        .clip { width: 100%; height: 100%; display: flex; flex-direction: column; gap: 10px; padding: 12px; outline: none; }
        .clip-view { flex: 1; min-height: 0; width: 100%; border-radius: 8px; background-color: #00000040; }
        .clip-bar { height: 58px; width: 100%; flex-shrink: 0; cursor: pointer; }
        .clip-box { width: 92px; }
        """;

    static ComboBox Choice(IEnumerable<string> items, int selected, Action<int> set) =>
        new() { Class = "clip-box", ItemsSource = items.ToList(), SelectedIndex = selected, SelectedIndexChanged = i => { if (i >= 0) set(i); } };

    protected override Node Build()
    {
        bool video = _format == RecordingFormat.Mp4, busy = _export is not null;
        var size = Plan.Size(_clip.Frames.Width, _clip.Frames.Height, video);
        void Format(RecordingFormat f) { _format = f; App.Config.RecordingFormat = f; Invalidate(); }
        int rate = Array.IndexOf(Rates, Rates.MinBy(r => Math.Abs(r - Fps)));
        return new Div
        {
            Class = "clip", TabIndex = 0, Ref = _root,
            OnKeyDown = e =>
            {
                if (e.PhysicalKey == PhysicalKey.Space) { e.PreventDefault(); Play(); }
                else if (e.PhysicalKey is PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight) { e.PreventDefault(); Step(e.PhysicalKey == PhysicalKey.ArrowRight ? 1 : -1); }
                else if (e.PhysicalKey == PhysicalKey.KeyS && e.Modifiers.Has(KeyModifiers.Control) && !e.IsRepeat) { e.PreventDefault(); if (e.Modifiers.Has(KeyModifiers.Shift)) SaveAs(); else Save(); }
            },
            Children =
            [
                new DrawingSurface(PaintView) { Class = "clip-view", Ref = _view, OnClick = _ => Play() },
                new DrawingSurface(PaintBar)
                {
                    Class = "clip-bar", Ref = _bar,
                    OnPointerDown = e => { _bar.Current!.SetPointerCapture(e.PointerId); _drag = Hit(e.Position.X); _playing = false; Drag(e.Position.X); },
                    OnPointerMove = e => { if (_drag != 0) Drag(e.Position.X); },
                    OnPointerUp = e => { _bar.Current!.ReleasePointerCapture(e.PointerId); _drag = 0; Invalidate(); },
                },
                Ui.Row(
                    Ui.IconButton(_playing ? "pause" : "play", L.T("Play") + " (Space)", _ => Play()),
                    new Text($"{TimeSpan.FromMilliseconds(_start):m\\:ss\\.f} – {TimeSpan.FromMilliseconds(_end):m\\:ss\\.f}  ·  {Plan.Milliseconds / 1000:0.0} s  ·  {size.Width} × {size.Height}") { Class = "muted grow" },
                    Ui.IconButton("image", "GIF", _ => Format(RecordingFormat.Gif), !video, label: "GIF"),
                    Ui.IconButton("video", "MP4", _ => Format(RecordingFormat.Mp4), video, label: "MP4"),
                    video && _clip.Audio.Count > 0 ? Ui.IconButton("speaker", L.T("Sound"), _ => { _sound = !_sound; Invalidate(); }, _sound) : null),
                Ui.Row(
                    Choice(Rates.Select(r => $"{r} fps"), rate, i => { Fps = Rates[i]; Invalidate(); }),
                    Choice(s_speeds.Select(s => $"{s.ToString(System.Globalization.CultureInfo.InvariantCulture)}×"), _speed, i => { _speed = i; Invalidate(); }),
                    Choice(s_scales.Select(s => $"{s} %"), _scale, i => { _scale = i; Invalidate(); }),
                    new Text(busy ? L.T("Exporting… {0} %", (int)(_progress * 100)) : "") { Class = "muted grow" },
                    busy ? Ui.IconButton("close", L.T("Cancel"), _ => _export?.Cancel(), css: "danger", label: L.T("Cancel")) : null,
                    Ui.IconButton("folder", L.T("Save as…") + " (Ctrl+Shift+S)", _ => SaveAs(), enabled: !busy, label: L.T("Save as…")),
                    Ui.IconButton("save", L.T("Save") + " (Ctrl+S)", _ => Save(), enabled: !busy, label: L.T("Save")),
                    Ui.IconButton("copy", L.T("Copy the file"), _ => Copy(), enabled: !busy, css: "primary", label: L.T("Copy"))),
            ],
        };
    }

    void Step(int direction)
    {
        _playing = false;
        int index = Math.Clamp(_clip.Frames.IndexAt(_at) + direction, 0, _clip.Frames.Count - 1);
        _at = Math.Clamp(_clip.Frames.TimeOf(index), _start, _end);
        Invalidate();
        Ui.Run("clip", ShowFrame);
    }

    void PaintView(DrawingSurfacePaintContext c)
    {
        if (_shown < 0) return;
        var image = _pictures[_picture];
        var box = c.ContentBox;
        float scale = MathF.Min(1 / _clip.DisplayScale, MathF.Min(box.Width / image.Width, box.Height / image.Height)), w = image.Width * scale, h = image.Height * scale;
        c.DrawingContext.DrawImage(image, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h), ImageSampling.Linear);
    }

    // ---- time bar ----

    const float Edge = 10;
    Rect _box;
    float X(long time) => _box.X + Edge + (_box.Width - Edge * 2) * time / _length;

    int Hit(float x)
    {
        x += _box.X - (_bar.Current?.GetBoundingRect().X ?? 0);
        return Math.Abs(x - X(_start)) < 12 ? 1 : Math.Abs(x - X(_end)) < 12 ? 2 : 3;
    }

    void Drag(float x)
    {
        x += _box.X - (_bar.Current?.GetBoundingRect().X ?? 0);
        long time = Math.Clamp((long)((x - _box.X - Edge) / (_box.Width - Edge * 2) * _length), 0, _length), least = Math.Min(_length, 100);
        if (_drag == 1) _at = _start = Math.Min(time, _end - least);
        else if (_drag == 2) { _end = Math.Max(time, _start + least); _at = Math.Max(_start, _end - 1); }
        else _at = Math.Clamp(time, _start, _end);
        Invalidate();
        Ui.Run("clip", ShowFrame);
    }

    void PaintBar(DrawingSurfacePaintContext c)
    {
        var dc = c.DrawingContext;
        _box = c.ContentBox;
        var strip = new Rect(_box.X + Edge, _box.Y + 4, _box.Width - Edge * 2, _box.Height - 8);
        dc.FillRect(strip, Color.Parse("#00000050"));
        float cell = strip.Width / Thumbnails;
        for (int i = 0; i < Thumbnails; i++)
            if (_thumbs[i] is { } t)
            {
                // Cover the cell with the middle of the picture.
                float scale = MathF.Max(cell / t.Width, strip.Height / t.Height), w = cell / scale, h = strip.Height / scale;
                dc.DrawImage(t, new Rect((t.Width - w) / 2, (t.Height - h) / 2, w, h), new Rect(strip.X + i * cell, strip.Y, cell, strip.Height), ImageSampling.Linear);
            }
        float a = X(_start), b = X(_end), p = X(_at);
        var dim = Color.Parse("#000000a0");
        dc.FillRect(new Rect(strip.X, strip.Y, a - strip.X, strip.Height), dim);
        dc.FillRect(new Rect(b, strip.Y, strip.Right - b, strip.Height), dim);
        var tone = Color.Parse("#fbbf24");
        dc.FillRect(new Rect(a, strip.Y - 2, b - a, 2), tone);
        dc.FillRect(new Rect(a, strip.Bottom, b - a, 2), tone);
        foreach (float x in (float[])[a - 8, b])
        {
            dc.FillRoundRect(new RoundRect(new Rect(x, strip.Y - 2, 8, strip.Height + 4), 3), tone);
            dc.FillRect(new Rect(x + 3.25f, strip.Y + strip.Height / 2 - 8, 1.5f, 16), Color.Parse("#00000080"));
        }
        dc.FillRect(new Rect(p - 1, strip.Y - 4, 2, strip.Height + 8), Color.White);
    }
}
