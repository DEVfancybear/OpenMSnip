using System.Diagnostics;
using System.Globalization;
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

/// <summary>Plays a finished recording, cuts and crops it, and writes the file.</summary>
public sealed class ClipEditor : Component
{
    const int Thumbnails = 32;
    static readonly double[] s_speeds = [0.5, 1, 1.5, 2, 3, 4];
    static readonly int[] s_gifRates = [8, 10, 12, 15, 20, 25], s_videoRates = [15, 24, 30, 60, 120];

    /// <summary>Tests listen here instead of the loudspeaker.</summary>
    internal static Func<AudioPlayback.Source, IDisposable> OpenSound = static source => new AudioPlayback(source);

    /// <summary>What the pressed mouse does on the time line.</summary>
    closed record BarDrag;
    sealed record Scrub : BarDrag;
    /// <summary>"Milliseconds" are those of one point.</summary>
    sealed record Trim(ClipTimeline.End End, float From, ClipPart Before, double Milliseconds) : BarDrag;

    /// <summary>A part of a frame and how many pixels of the display each of its pixels gets, at most one.</summary>
    readonly record struct Look(PixelRect Region, float Zoom)
    {
        public PixelSize Size => new(Math.Max(1, (int)MathF.Round(Region.Width * Zoom)), Math.Max(1, (int)MathF.Round(Region.Height * Zoom)));
    }

    readonly Clip _clip;
    readonly ClipEdit _edit;
    readonly long _length;
    readonly ClipTimeline _line = new();
    readonly Ref<Element> _root = new(), _view = new(), _bar = new();
    readonly Bitmap?[] _thumbs = new Bitmap?[Thumbnails];
    readonly uint[] _pixels;
    // The renderer may still read the last picture, so three take turns.
    readonly Bitmap?[] _pictures = new Bitmap?[3];
    uint[] _scaled = [];
    /// <summary>What the last picture shows. Its size is that on the display, because the graphics card would blur text in making it smaller.</summary>
    Look _look;
    float _displayScale;
    readonly CancellationTokenSource _closing = new();
    CancellationTokenSource? _export;
    CropFrame? _crop;
    IDisposable? _playback;
    Window? _window;
    RecordingFormat _format = App.Config.RecordingFormat;
    /// <summary>Position on the time line: only kept parts count, and the speed does not.</summary>
    long _at;
    int _picture, _shown = -1, _playRun;
    BarDrag? _drag;
    bool _playing, _loading, _saved, _confirmed, _left;
    double _progress;

    ClipEditor(Clip clip)
    {
        _clip = clip;
        _length = Math.Max(1, clip.Frames.Duration);
        _edit = new ClipEdit(_length);
        _pixels = new uint[clip.Frames.Width * clip.Frames.Height];
        _displayScale = clip.DisplayScale;
    }

    static readonly List<(Window Window, ClipEditor Editor)> s_open = [];
    /// <summary>An editor was opened or closed.</summary>
    public static event Action? Changed;
    public static bool IsOpen { get { s_open.RemoveAll(o => o.Window.IsClosed); return s_open.Count > 0; } }

    /// <summary>The program ends: recordings that were not saved stay on the disk for the next start.</summary>
    public static void LeaveAll()
    {
        foreach (var (window, editor) in s_open.Where(o => !o.Window.IsClosed).ToList())
        {
            (editor._left, editor._confirmed) = (!editor._saved, true);
            window.Close();
        }
    }

    /// <summary>The tray menu leads back to a recording that is not saved yet.</summary>
    public static void BringBack()
    {
        if (!IsOpen) return;
        var window = s_open[^1].Window;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.ForceForeground();
    }

    public static Window Show(Clip clip)
    {
        var editor = new ClipEditor(clip);
        float w = Math.Clamp(clip.Frames.Width / clip.DisplayScale + 32, 760, 1100), h = Math.Clamp(clip.Frames.Height / clip.DisplayScale + 230, 460, 820);
        var window = ToolWindow.Show(L.T("Recording"), editor, new Size(w, h), min: new Size(720, 420));
        LetterKeys.Serve(window);
        editor._window = window;
        window.Closing += editor.MayClose;
        s_open.Add((window, editor));
        window.Closed += _ => Changed?.Invoke();
        Changed?.Invoke();
        return window;
    }

    int[] Rates => _format == RecordingFormat.Gif ? s_gifRates : s_videoRates;
    int _gifFps = App.Config.Recording.GifFps, _videoFps = App.Config.Recording.Fps, _gifSize = App.Config.Recording.GifSize, _videoSize = App.Config.Recording.VideoSize;
    int Fps { get => _format == RecordingFormat.Gif ? _gifFps : _videoFps; set { if (_format == RecordingFormat.Gif) _gifFps = value; else _videoFps = value; } }
    int LongestSide { get => _format == RecordingFormat.Gif ? _gifSize : _videoSize; set { if (_format == RecordingFormat.Gif) _gifSize = value; else _videoSize = value; } }
    ClipState State => _edit.State;
    ClipPlan Plan
    {
        get
        {
            var region = ClipPlan.Region(State.Crop, _clip.Frames.Width, _clip.Frames.Height, _format == RecordingFormat.Mp4);
            float scale = ClipPlan.ScaleFor(region, LongestSide);
            return new ClipPlan(State.Parts, State.Speed, _format == RecordingFormat.Mp4 ? ClipDelivery.VideoRate(Fps, region, scale) : Fps, scale, State.Crop);
        }
    }

    protected override void OnMount()
    {
        _root.Current?.Focus();
        Ui.Run("clip", LoadThumbnails);
        Play();
    }

    protected override void OnUnmount()
    {
        StopSound();
        _closing.Cancel();
        _export?.Cancel();
        // An export or a frame that is being read has to end before the file goes away.
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 100 && (_loading || _export is not null); i++) await Task.Delay(50);
            if (_left) _clip.Leave(); else _clip.Dispose();
            foreach (var t in _thumbs) t?.Dispose();
        });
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

    // ---- changes ----

    /// <summary>Makes a change that does not depend on the running playback, and shows the result.</summary>
    void Change(Action change)
    {
        if (_export is not null) return;
        Pause();
        change();
        _at = Math.Clamp(_at, 0, State.Length);
        Refresh();
    }

    void Refresh()
    {
        Invalidate();
        (_bar.Current as DrawingSurfaceElement)?.InvalidatePaint();
        (_view.Current as DrawingSurfaceElement)?.InvalidatePaint();
        Ui.Run("clip", ShowFrame);
    }

    void Undo() => Change(_edit.Undo);
    void Redo() => Change(_edit.Redo);

    void Split() => Change(() => { if (!_edit.Split(_at)) Toast.Show(L.T("Too close to the end of a part"), ToastKind.Info); });

    void DeletePart() => Change(() =>
    {
        long start = State.Offset(State.Selected);
        if (_edit.Delete()) _at = start; else Toast.Show(L.T("Split the clip first, then remove what you do not need"), ToastKind.Info);
    });

    void SetSpeed(double speed) => Change(() => _edit.SetSpeed(speed));

    void Crop()
    {
        if (_crop is not null || _export is not null) return;
        Pause();
        int w = _clip.Frames.Width, h = _clip.Frames.Height;
        void Close() { _crop = null; Refresh(); _root.Current?.Focus(); }
        _crop = new CropFrame(new PixelSize(w, h), () => PictureBox(new PixelRect(0, 0, w, h)), r => { _edit.SetCrop(new Rect(r.X / (float)w, r.Y / (float)h, r.Width / (float)w, r.Height / (float)h)); Close(); }, Close,
            State.Crop is { } c ? ClipPlan.Region(c, w, h, even: false) : null);
        Refresh();
    }

    /// <summary>The visible frame in the original size.</summary>
    void TakeFrame(bool pin) => Ui.Run("clip", async () =>
    {
        Pause();
        long time = State.SourceAt(_at);
        var plan = Plan with { Scale = 1 };
        var image = await Task.Run(() => _clip.Picture(plan, time));
        if (pin) App.Controller.Pins.Pin(image, _clip.DisplayScale); else await ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height));
        if (App.Config.HistoryLimit > 0) await Shelf.Library.AddPictureAsync(Shelf.Library.History, image);
    });

    // ---- playback ----

    async Task LoadThumbnails()
    {
        var small = new ClipPlan(0, _length, 1, 1, Math.Min(1, 96f / _clip.Frames.Height));
        for (int i = 0; i < Thumbnails && !_closing.IsCancellationRequested; i++)
        {
            long time = _length * i / Thumbnails;
            _thumbs[i] = await Task.Run(() => _clip.Picture(small, time));
            (_bar.Current as DrawingSurfaceElement)?.InvalidatePaint();
        }
    }

    Bitmap? Thumbnail(long time) => _thumbs[Math.Clamp((int)(time * Thumbnails / _length), 0, Thumbnails - 1)];

    void Pause()
    {
        StopSound();
        if (!_playing) return;
        _playing = false;
        Invalidate();
    }

    void StopSound() { _playback?.Dispose(); _playback = null; }

    void StartSound()
    {
        StopSound();
        if (_format != RecordingFormat.Mp4 || !State.Sound || _clip.Audio.Count == 0) return;
        var sound = new ClipSound(_clip.Audio, Plan, _at / State.Speed);
        _playback = OpenSound(sound.Read);
    }

    void Play()
    {
        if (_playing) { Pause(); return; }
        _playing = true;
        if (_at >= State.Length - 1) _at = 0;
        Invalidate();
        StartSound();
        int run = ++_playRun;
        Ui.Run("clip", async () =>
        {
            var clock = Stopwatch.StartNew();
            double last = 0;
            while (_playing && run == _playRun && !_closing.IsCancellationRequested)
            {
                double now = clock.Elapsed.TotalMilliseconds;
                _at += (long)((now - last) * State.Speed);
                last = now;
                if (_at >= State.Length)
                {
                    // A GIF loops wherever it is shown, a video stops.
                    if (_format == RecordingFormat.Mp4) { _at = State.Length; Pause(); await ShowFrame(); return; }
                    _at = 0;
                }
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
            while (!_closing.IsCancellationRequested)
            {
                var (index, look, next) = (_clip.Frames.IndexAt(State.SourceAt(_at)), Wanted(), (_picture + 1) % 3);
                if (index == _shown && look == _look) break;
                var size = look.Size;
                if (_pictures[next] is not { } target || target.Size != size)
                {
                    Pictures.PicturePainter.Release(_pictures[next]);
                    target = _pictures[next] = new Bitmap(size, PixelFormat.Bgra8888);
                }
                await Task.Run(() =>
                {
                    _clip.Frames.Read(index, _pixels);
                    var (source, stride, first) = (_pixels, _clip.Frames.Width, look.Region.Y * _clip.Frames.Width + look.Region.X);
                    if (look.Zoom < 1)
                    {
                        if (_scaled.Length < size.Width * size.Height) _scaled = new uint[size.Width * size.Height];
                        VideoFrames.Scale(_pixels, stride, look.Region, _scaled, size, look.Zoom);
                        (source, stride, first) = (_scaled, size.Width, 0);
                    }
                    for (int y = 0; y < size.Height; y++) source.AsSpan(first + y * stride, size.Width).CopyTo(MemoryMarshal.Cast<byte, uint>(target.GetRow(y)));
                });
                target.Invalidate();
                (_picture, _shown, _look) = (next, index, look);
                (_view.Current as DrawingSurfaceElement)?.InvalidatePaint();
            }
        }
        finally { _loading = false; }
    }

    /// <summary>One frame, or one second with Shift.</summary>
    void Step(int direction, bool second)
    {
        Pause();
        if (second) _at = Math.Clamp(_at + direction * 1000, 0, State.Length);
        else
        {
            var f = _clip.Frames;
            int part = State.PartAt(_at), index = Math.Clamp(f.IndexAt(State.SourceAt(_at)) + direction, 0, f.Count - 1);
            var (start, end) = State.Parts[part];
            long time = f.TimeOf(index);
            // Over the edge of a part goes on in the next one.
            _at = time >= end ? Math.Min(State.Length, State.Offset(part) + end - start) : time < start ? Math.Max(0, State.Offset(part) - (_at == State.Offset(part) ? 1 : 0)) : State.Offset(part) + time - start;
        }
        Refresh();
    }

    // ---- export ----

    void Export(RecordingTarget target) => Ui.Run("clip", async () =>
    {
        if (_export is not null || _crop is not null) return;
        Pause();
        var (plan, format) = (Plan, _format);
        _export = new CancellationTokenSource();
        try
        {
            if (await ClipDelivery.ChooseAsync(_clip, plan, format, target) is not { } path) return;
            _progress = 0;
            Invalidate();
            long shown = 0;
            var progress = new Progress<double>(p => { if (Environment.TickCount64 - shown < 80) return; shown = Environment.TickCount64; _progress = p; Invalidate(); });
            if (!await ClipDelivery.RunAsync(_clip, plan, format, State.Sound, target, path, progress, _export.Token)) return;
            _saved = true;
            _clip.Frames.Settle();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("clip", "The folder is not usable", e); Toast.Show(L.T("Could not save: {0}", e.Message), ToastKind.Error); }
        finally { _export = null; if (!_closing.IsCancellationRequested) Invalidate(); }
    });

    // ---- view ----

    protected override string GlobalStyleSheet => AnnotationToolbar.StyleSheet + """
        .clip { width: 100%; height: 100%; display: flex; flex-direction: column; gap: 10px; padding: 12px; outline: none; }
        .clip-view { position: relative; flex: 1; min-height: 0; width: 100%; border-radius: 8px; background-color: #00000040; }
        .clip-picture { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .clip-crop { height: 34px; flex-shrink: 0; display: flex; justify-content: center; align-items: center; }
        .clip-bar { height: 58px; width: 100%; flex-shrink: 0; cursor: pointer; }
        .clip-box { width: 92px; }
        .clip-wide { width: 124px; }
        .clip-clock { font-size: 13px; font-weight: 600; min-width: 112px; }
        """;

    static ComboBox Choice(IEnumerable<string> items, int selected, Action<int> set, string name, string css = "clip-box") =>
        new() { Class = css, AriaLabel = name, ItemsSource = items.ToList(), SelectedIndex = selected, SelectedIndexChanged = i => { if (i >= 0 && i != selected) set(i); } };

    public static string Time(long milliseconds) => $"{milliseconds / 60_000}:{milliseconds / 1000 % 60:00}.{milliseconds / 100 % 10}";

    void KeyDown(KeyEvent e)
    {
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift);
        if (_crop is { } crop ? crop.KeyDown(e) : Handle()) e.PreventDefault();

        bool Handle()
        {
            switch (e.PhysicalKey)
            {
                case PhysicalKey.Space: if (!e.IsRepeat) Play(); return true;
                case PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight: Step(e.PhysicalKey == PhysicalKey.ArrowRight ? 1 : -1, shift); return true;
                case PhysicalKey.KeyZ when ctrl: if (shift) Redo(); else Undo(); return true;
                case PhysicalKey.KeyY when ctrl: Redo(); return true;
                case PhysicalKey.KeyB when ctrl && !e.IsRepeat: Split(); return true;
                case PhysicalKey.KeyS when !e.IsRepeat:
                    if (!ctrl) Split(); else Export(shift ? RecordingTarget.SaveAs : RecordingTarget.Save);
                    return true;
                case PhysicalKey.Delete or PhysicalKey.Backspace when !e.IsRepeat: DeletePart(); return true;
                case PhysicalKey.Enter or PhysicalKey.NumpadEnter when !e.IsRepeat: Export(RecordingTarget.Copy); return true;
                // An open list has used the key already.
                case PhysicalKey.Escape when !e.IsRepeat && !e.DefaultPrevented: Leave(); return true;
                case PhysicalKey.KeyW when ctrl && !e.IsRepeat: Leave(); return true;
                default: return false;
            }
        }
    }

    /// <summary>The same as the close button of the window.</summary>
    void Leave() { if (MayClose()) _window?.Close(); }

    protected override Node Build()
    {
        bool video = _format == RecordingFormat.Mp4, busy = _export is not null;
        var size = Plan.Size(_clip.Frames.Width, _clip.Frames.Height, video);
        void Format(RecordingFormat f) { Pause(); _format = f; App.Config.RecordingFormat = f; App.SaveConfig(); Invalidate(); }
        var sizes = ClipDelivery.Sizes(video);
        int rate = Array.IndexOf(Rates, Rates.MinBy(r => Math.Abs(r - Fps))), longest = Math.Max(0, Array.IndexOf(sizes, LongestSide));
        string parts = State.Parts.Length > 1 ? "  ·  " + L.T("{0} parts", State.Parts.Length) : "";
        return new Div
        {
            Class = "clip", TabIndex = 0, Ref = _root, OnKeyDown = KeyDown,
            Children =
            [
                new Div { Class = "clip-view", Children =
                [
                    new DrawingSurface(PaintView) { Class = "clip-picture", Ref = _view, AriaLabel = L.T("Preview"), OnClick = _ => { if (_crop is null) Play(); } },
                    _crop,
                ] },
                _crop is { } crop ? new Div { Class = "clip-crop " + AnnotationToolbar.Tone, Children = [crop.Bar] } : Ui.Row(
                    Ui.IconButton("undo", L.T("Undo") + " (Ctrl+Z)", _ => Undo(), enabled: _edit.CanUndo),
                    Ui.IconButton("redo", L.T("Redo") + " (Ctrl+Shift+Z)", _ => Redo(), enabled: _edit.CanRedo),
                    Ui.IconButton("scissors", L.T("Split here") + " (S)", _ => Split(), label: L.T("Split")),
                    Ui.IconButton("trash", L.T("Remove the selected part") + " (Delete)", _ => DeletePart(), enabled: State.Parts.Length > 1, css: "danger", label: L.T("Remove part")),
                    Ui.IconButton("crop", L.T("Crop the picture"), _ => Crop(), State.Crop is not null, label: L.T("Crop picture")),
                    Ui.IconButton("camera", L.T("Copy this frame (Alt+click pins it)"), e => TakeFrame(e.Modifiers.Has(KeyModifiers.Alt)), label: L.T("Copy frame")),
                    new Div { Class = "grow" },
                    Ui.IconButton("retry", L.T("Back to the whole recording"), _ => Change(_edit.Reset), enabled: _edit.IsChanged, label: L.T("Reset"))),
                new DrawingSurface(PaintBar)
                {
                    Class = "clip-bar", Ref = _bar, AriaLabel = L.T("Time line"), OnPointerDown = Press, OnPointerMove = Drag, OnPointerUp = Release,
                },
                Ui.Row(
                    Ui.IconButton(_playing ? "pause" : "play", L.T("Play") + " (Space)", _ => Play()),
                    Ui.IconButton("chevron-left", L.T("One frame back (Shift: one second)"), e => Step(-1, e.Modifiers.Has(KeyModifiers.Shift))),
                    Ui.IconButton("chevron-right", L.T("One frame on (Shift: one second)"), e => Step(1, e.Modifiers.Has(KeyModifiers.Shift))),
                    new ClipClock(() => Time((long)(_at / State.Speed)) + " / " + Time((long)Plan.Milliseconds)),
                    new Text($"{size.Width} × {size.Height}{parts}") { Class = "muted grow" },
                    Ui.IconButton("image", "GIF", _ => Format(RecordingFormat.Gif), !video, label: "GIF"),
                    Ui.IconButton("video", "MP4", _ => Format(RecordingFormat.Mp4), video, label: "MP4"),
                    video && _clip.Audio.Count > 0 ? Ui.IconButton("speaker", L.T("Sound"), _ => Change(() => _edit.SetSound(!State.Sound)), State.Sound) : null),
                Ui.Row(
                    Choice(Rates.Select(r => $"{r} fps"), rate, i => { Fps = Rates[i]; Invalidate(); }, L.T("Frames per second")),
                    Choice(s_speeds.Select(s => $"{s.ToString(CultureInfo.InvariantCulture)}×"), Array.IndexOf(s_speeds, State.Speed), i => SetSpeed(s_speeds[i]), L.T("Speed")),
                    Choice(sizes.Select(ClipDelivery.SizeName), longest, i => { LongestSide = sizes[i]; Invalidate(); }, L.T("Longest side"), "clip-wide"),
                    new Text(busy ? L.T("Exporting… {0} %", (int)(_progress * 100)) : "") { Class = "muted grow" },
                    busy ? Ui.IconButton("close", L.T("Cancel"), _ => _export?.Cancel(), css: "danger", label: L.T("Cancel")) : null,
                    Ui.IconButton("folder", L.T("Save as…") + " (Ctrl+Shift+S)", _ => Export(RecordingTarget.SaveAs), enabled: !busy && _crop is null, label: L.T("Save as…")),
                    Ui.IconButton("save", L.T("Save") + " (Ctrl+S)", _ => Export(RecordingTarget.Save), enabled: !busy && _crop is null, label: L.T("Save")),
                    Ui.IconButton("copy", L.T("Copy the file") + " (Enter)", _ => Export(RecordingTarget.Copy), enabled: !busy && _crop is null, css: "primary", label: L.T("Copy"))),
            ],
        };
    }

    /// <summary>The running time is a component of its own, so that playing does not build the whole window again.</summary>
    sealed class ClipClock(Func<string> text) : Component
    {
        bool _closed;
        string _shown = "";

        protected override void OnMount() => Ui.Run("clip", async () =>
        {
            while (!_closed) { if (text() != _shown) Invalidate(); await Task.Delay(60); }
        });
        protected override void OnUnmount() => _closed = true;
        protected override Node Build() => new Text(_shown = text()) { Class = "clip-clock" };
    }

    /// <summary>Where a part of the picture is shown, inside of the preview.</summary>
    Rect PictureBox(PixelRect region)
    {
        var box = _view.Current?.GetBoundingRect() ?? default;
        float scale = MathF.Min(1 / _clip.DisplayScale, MathF.Min(box.Width / region.Width, box.Height / region.Height)), w = region.Width * scale, h = region.Height * scale;
        return new Rect((box.Width - w) / 2, (box.Height - h) / 2, w, h);
    }

    Look Wanted()
    {
        // While cropping, the whole picture is needed.
        var region = ClipPlan.Region(_crop is null ? State.Crop : null, _clip.Frames.Width, _clip.Frames.Height, _format == RecordingFormat.Mp4);
        float zoom = PictureBox(region).Width * _displayScale / region.Width;
        return new Look(region, zoom is > 0 and < 0.999f ? zoom : 1);
    }

    void PaintView(DrawingSurfacePaintContext c)
    {
        _displayScale = c.Scale;
        if (_shown < 0 || _pictures[_picture] is not { } image) return;
        var box = PictureBox(_look.Region).Offset(c.ContentBox.X, c.ContentBox.Y);
        bool exact = MathF.Abs(box.Width * c.Scale - image.Width) < 1;
        if (exact) box = new Rect(MathF.Round(box.X * c.Scale) / c.Scale, MathF.Round(box.Y * c.Scale) / c.Scale, image.Width / c.Scale, image.Height / c.Scale);
        c.DrawingContext.DrawImage(image, box, exact ? ImageSampling.Nearest : ImageSampling.Linear);
        // The window got another size, or cropping has begun or ended.
        if (Wanted() != _look) Ui.Post(() => Ui.Run("clip", ShowFrame));
    }

    // ---- time line ----

    float Local(float x) => x + _line.Box.X - (_bar.Current?.GetBoundingRect().X ?? 0);

    void Press(PointerEvent e)
    {
        if (e.Button != PointerButtons.Left || _export is not null || _crop is not null) return;
        _bar.Current!.SetPointerCapture(e.PointerId);
        Pause();
        float x = Local(e.Position.X);
        if (_line.EndAt(State, x) is { } end)
        {
            _edit.Select(end.Part);
            _edit.Begin();
            _drag = new Trim(end, x, State.Parts[end.Part], _line.BeginTrim(State));
        }
        else
        {
            _edit.Select(State.PartAt(_line.PositionAt(State, x)));
            _drag = new Scrub();
        }
        Invalidate();
        Drag(e);
    }

    void Drag(PointerEvent e)
    {
        if (_drag is not { } drag) return;
        float x = Local(e.Position.X);
        _at = drag switch { Scrub => _line.PositionAt(State, x), Trim trim => Move(trim, x) };
        Ui.Run("clip", ShowFrame);
    }

    /// <summary>Moves an end and gives the position of the frame there.</summary>
    long Move(Trim trim, float x)
    {
        var (end, before) = (trim.End, trim.Before);
        _edit.Trim(end.Part, end.IsStart, (end.IsStart ? before.Start : before.End) + (long)((x - trim.From) * trim.Milliseconds));
        var now = State.Parts[end.Part];
        if (!end.IsStart) return State.Offset(end.Part) + now.Length - 1;
        _line.Shift(end.Part, (float)((now.Start - before.Start) / trim.Milliseconds));
        return State.Offset(end.Part);
    }

    void Release(PointerEvent e)
    {
        if (_drag is null) return;
        _bar.Current!.ReleasePointerCapture(e.PointerId);
        _drag = null;
        _line.EndTrim();
        _edit.Commit();
        Refresh();
    }

    void PaintBar(DrawingSurfacePaintContext c)
    {
        _line.Box = c.ContentBox;
        _line.Paint(c.DrawingContext, State, _at, State.Speed, Thumbnail, (_drag as Trim)?.End);
    }
}
