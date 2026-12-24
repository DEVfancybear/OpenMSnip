using System.Diagnostics;
using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using OpenMSnip.Services;

namespace OpenMSnip.LongShot;

public enum LongShotOutcome { Copy, Save, SaveAs, Pin, Ocr, Translate, Annotate }

/// <summary>What the bar, the preview and the frame show.</summary>
/// <param name="View">Pixels of the picture that the screen shows at once.</param>
/// <param name="Auto">Direction of the automatic scrolling, true for forward. Null when it is off.</param>
/// <param name="Gaps">Lines in the picture that stand for a part which was skipped.</param>
/// <param name="Note">Something that just happened. It goes away after a while.</param>
internal sealed record LongShotState(int Width, int Length, int View, bool Horizontal, bool Adjustable, bool? Auto, bool CanUndo, int Gaps, string? Note)
{
    public static readonly LongShotState Empty = new(0, 0, 0, false, true, null, false, 0, null);
    public string Size => Horizontal ? $"{Length} × {Width} px" : $"{Width} × {Length} px";
    /// <summary>Length of the picture in screens.</summary>
    public string Screens => $"{(Length / (double)Math.Max(1, View)).ToString("0.0", CultureInfo.InvariantCulture)}×";
}

/// <summary>Records a region while the user (or the automatic scrolling) moves the content, and joins the frames.</summary>
public sealed class LongShotSession
{
    /// <summary>Smallest region in logical pixels in which a page can be followed.</summary>
    public const int MinWidth = 48, MinHeight = 64;
    /// <summary>Logical pixels along the scroll direction that are enough to find the place on any page.</summary>
    const int Enough = 1000;
    /// <summary>Milliseconds between two frames, while the page may move and while nobody does anything.</summary>
    const int FrameTime = 28, RestTime = 70;
    const double PreviewTime = 0.06, NoteTime = 3.5;

    static LongShotSession? s_current;
    /// <summary>The wheel was found to work the other way round, which is a property of the mouse and stays so.</summary>
    static bool s_inverted;

    readonly Display _display;
    readonly Action<Bitmap, LongShotOutcome> _completed;
    readonly CancellationTokenSource _stop = new();
    readonly List<IDisposable> _keys = [];
    readonly ScrollStage _stage = ScrollStage.Create();
    readonly LongShotFrame _frame;
    readonly LongShotBar _bar;
    readonly LongShotPreview _preview = new();
    readonly Window _barWindow, _previewWindow;
    readonly nint[] _tools;
    readonly Task _capture;
    readonly IDisposable _unseen;
    PixelRect _region;
    bool _closed;

    // Everything below is guarded by the lock: the frames arrive on a thread of their own.
    readonly Lock _lock = new();
    ScrollStitcher _stitcher;
    ScrollPlan _plan;
    ScrollPilot? _pilot;
    CancellationTokenSource? _autoStop;
    bool _started, _adjusting, _planned, _forward = true, _lost, _sideHint;
    byte[] _origin = [];
    double _lastMotion = double.NegativeInfinity, _autoEnded = double.NegativeInfinity, _noteUntil = double.PositiveInfinity;
    string? _note;
    /// <summary>The windows do not show the current state yet.</summary>
    volatile bool _outdated = true;
    readonly AutoResetEvent _wake = new(false);

    // The hook thread must never wait, so it only leaves numbers here.
    int _pushed;
    long _pushedSince;
    volatile bool _takeOver;
    volatile bool _shifted;

    static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public static bool IsActive => s_current is not null;
    /// <summary>A session started or ended.</summary>
    public static event Action? Changed;
    internal static LongShotSession? Current => s_current;
    internal PixelRect Region => _region;
    internal Display Display => _display;
    internal ScrollStage Stage => _stage;
    public bool AutoScrolling { get { lock (_lock) return _pilot is not null; } }
    public bool Horizontal { get { lock (_lock) return _stitcher.Horizontal; } }
    internal LongShotState State { get; private set; } = LongShotState.Empty;

    /// <summary>Tells whether a page can be followed in a region of this size, in logical pixels.</summary>

    public LongShotSession(Display display, PixelRect region, Action<Bitmap, LongShotOutcome> completed)
    {
        s_current?.Cancel();
        s_current = this;
        (_display, _region, _completed) = (display, region, completed);
        (_stitcher, _plan) = (new ScrollStitcher(), ScrollPlan.Exact(region));
        _unseen = Unseen.ForRecording();
        _frame = new LongShotFrame(this);
        _bar = new LongShotBar(this);
        _barWindow = Tool("OpenMSnip Scrolling Screenshot", LongShotBar.Size, _bar);
        _previewWindow = Tool("OpenMSnip Scrolling Preview", LongShotPreview.SizeFor(display, region, horizontal: false), _preview);
        _tools = [_frame.Handle, _barWindow.Hwnd(), _previewWindow.Hwnd()];
        Arrange();
        _stage.UserWheel += OnUserWheel;
        var hotKeys = Application.Current!.Platform.HotKeys;
        void Key(PhysicalKey key, KeyModifiers modifiers, Action action) { if (hotKeys.Register(new GlobalHotKeyGesture(key, modifiers), action) is { } k) _keys.Add(k); }
        Key(PhysicalKey.Escape, KeyModifiers.None, Escape);
        Key(PhysicalKey.KeyZ, KeyModifiers.Control, Undo);
        // Enter alone belongs to the program that is scrolled.
        Key(PhysicalKey.Enter, KeyModifiers.Control, () => Finish(LongShotOutcome.Copy));
        _capture = Task.Run(CaptureLoop);
        Changed?.Invoke();
    }

    /// <summary>A window that never takes the focus from the scrolled program and is not part of the picture.</summary>
    Window Tool(string title, Size size, Component content)
    {
        var window = new Window(new WindowOptions
        {
            Title = title, Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            CanActivate = false, Resizable = false, Size = size, Position = new Point(_display.Bounds.X / _display.Scale, _display.Bounds.Y / _display.Scale),
        }) { Content = content };
        window.Show();
        window.ExcludeFromCapture();
        return window;
    }

    /// <summary>Puts the tools around the region.</summary>
    void Arrange()
    {
        _barWindow.SetPhysicalBounds(RecordingSession.PlaceBelow(_display, _region, Physical(LongShotBar.Size.Width), Physical(LongShotBar.Size.Height)));
        bool horizontal = Horizontal;
        var size = LongShotPreview.SizeFor(_display, _region, horizontal);
        if (_previewWindow.ClientSize != size) _previewWindow.Resize(size);
        int w = Physical(size.Width), h = Physical(size.Height);
        _previewWindow.SetPhysicalBounds(horizontal ? PlaceAbove(_display, _region, w, h, Physical(LongShotBar.Size.Height)) : PlaceBeside(_display, _region, w, h));
        _frame.Place();
    }

    int Physical(float logical) => (int)(logical * _display.Scale);

    /// <summary>Right of the region if there is room, otherwise left of it, otherwise inside its corner.</summary>
    public static PixelRect PlaceBeside(Display d, PixelRect r, int w, int h)
    {
        int gap = (int)(12 * d.Scale), y = Math.Clamp(r.Y, d.WorkArea.Y, Math.Max(d.WorkArea.Y, d.WorkArea.Y + d.WorkArea.Height - h));
        int x = r.X + r.Width + gap;
        if (x + w > d.WorkArea.X + d.WorkArea.Width) x = r.X - gap - w;
        if (x < d.WorkArea.X) x = Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - w - gap);
        return new PixelRect(x, y, w, h);
    }

    /// <summary>Above the region, otherwise under the bar below it, otherwise at the top of the display.</summary>
    public static PixelRect PlaceAbove(Display d, PixelRect r, int w, int h, int bar)
    {
        int label = (int)(LongShotFrame.LabelHeight * d.Scale), gap = (int)(8 * d.Scale);
        int x = Math.Clamp(r.X + (r.Width - w) / 2, d.WorkArea.X, Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - w)), y = r.Y - label - gap - h;
        if (y < d.WorkArea.Y) y = r.Y + r.Height + bar + gap * 2;
        if (y + h > d.WorkArea.Y + d.WorkArea.Height) y = d.WorkArea.Y;
        return new PixelRect(x, y, w, h);
    }

    // ---- the region ----

    /// <summary>Until the page scrolls for the first time, the region can still be moved and resized.</summary>
    internal bool Adjustable { get { lock (_lock) return !_started; } }

    internal void Adjust(PixelRect region)
    {
        if (!Adjustable || region == _region) return;
        lock (_lock) (_region, _adjusting) = (region, true);
        Arrange();
    }

    /// <summary>The frame was let go: the picture begins again in the new region.</summary>
    internal void Adjusted() => Reset(Horizontal);

    /// <summary>From now on the mouse belongs to the program below.</summary>
    void Start()
    {
        lock (_lock)
        {
            if (_started) return;
            // What changes within the next second comes from this turn of the wheel.
            (_started, _lastMotion) = (true, Now);
        }
        _frame.Place();
        Outdate();
    }

    /// <summary>The first turn of the wheel arrives at the frame, which hands it on.</summary>
    internal void StartWith(int delta, bool sideways)
    {
        Start();
        _stage.Wheel(delta, sideways, shifted: false);
    }

    void Reset(bool horizontal)
    {
        StopAutoScroll();
        lock (_lock)
        {
            (_stitcher, _plan, _planned) = (new ScrollStitcher(horizontal), ScrollPlan.Exact(_region), false);
            (_started, _adjusting, _lost, _sideHint, _forward, _note, _lastMotion) = (false, false, false, false, true, null, double.NegativeInfinity);
        }
        Arrange();
        Outdate();
    }

    /// <summary>Forgets the picture and starts with what is in the region now.</summary>
    public void Restart() => Reset(Horizontal);
    public void SwitchAxis() => Reset(!Horizontal);

    // ---- frames ----

    void CaptureLoop()
    {
        try
        {
            byte[] previous = [];
            ScrollStitcher? known = null;
            bool wasActive = false;
            double published = 0;
            WaitHandle[] signals = [_stop.Token.WaitHandle, _wake];
            while (!_stop.IsCancellationRequested)
            {
                double started = Now;
                var (stitcher, plan, active) = Next(_stage.UserActive, started);
                var pixels = _stage.Grab(plan.Area);
                // Identical frames cost one comparison only.
                bool changed = stitcher != known || active != wasActive || !pixels.SequenceEqual(previous);
                if (changed)
                {
                    if (previous.Length != pixels.Length) previous = new byte[pixels.Length];
                    pixels.CopyTo(previous);
                    lock (_lock)
                    {
                        if (stitcher == _stitcher) Take(pixels, started, active);
                        // The frame is known to the new picture too, if it had to be started in another way.
                        (known, wasActive) = (_stitcher.Length > 0 ? _stitcher : null, active);
                    }
                }
                CheckPush(started);
                if (changed || _noteUntil < Now) _outdated = true;
                if (_outdated && Now - published >= PreviewTime) { published = Now; Publish(); }
                WaitHandle.WaitAny(signals, (int)Math.Max(4, (active ? FrameTime : RestTime) - (Now - started) * 1000));
            }
        }
        catch (Exception e)
        {
            Log.Error("longshot", "Capture loop failed", e);
            Ui.Post(() => { Toast.Show(L.T("Screen capture failed: {0}", e.Message), ToastKind.Error); Cancel(); });
        }
    }

    /// <summary>What to capture next, and whether a change may come from scrolling.</summary>
    (ScrollStitcher, ScrollPlan, bool Active) Next(bool used, double now)
    {
        ScrollStitcher stitcher;
        ScrollPlan plan;
        lock (_lock)
        {
            (stitcher, plan) = (_stitcher, _plan);
            if (_planned) return (stitcher, plan, !_adjusting && (used || _pilot is not null || now - _lastMotion < 1));
        }
        // Listing all windows takes a while, so the lock is free during that time.
        plan = ScrollPlan.For(plan.Area, _stage.Surroundings(plan.Area, _tools), stitcher.Horizontal, Physical(Enough));
        lock (_lock)
        {
            if (stitcher == _stitcher) (_stitcher, _plan, _planned) = (new ScrollStitcher(stitcher.Horizontal, before: plan.Before, after: plan.After), plan, true);
            return (_stitcher, _plan, false);
        }
    }

    void Take(ReadOnlySpan<byte> pixels, double now, bool active)
    {
        var area = _plan.Area;
        bool first = !_stitcher.HasMoved;
        var step = _stitcher.Add(pixels, area.Width, area.Height, area.Width * 4, active, part: now - _lastMotion > 0.25);
        if (first && step is ScrollStep.Started or ScrollStep.Unchanged)
        {
            if (_origin.Length != pixels.Length) _origin = new byte[pixels.Length];
            pixels.CopyTo(_origin);
        }
        if (first && step == ScrollStep.Lost && (_plan != ScrollPlan.Exact(_region) && Reread(pixels, _stitcher.Horizontal) || Reread(pixels, !_stitcher.Horizontal))) step = ScrollStep.Appended;
        _lost = step == ScrollStep.Lost;
        _pilot?.Note(step, _stitcher.LastMove, _stitcher.BodyLength, now);
        if (step == ScrollStep.LimitReached) Say(L.T("Maximum length reached"));
        if (step is not (ScrollStep.Appended or ScrollStep.Moved)) return;
        _lastMotion = now;
        // The page was moved with the keyboard or its scroll bar, so the frame has to let the mouse through now.
        if (!_started) { _started = true; Ui.Post(() => { if (!_closed) _frame.Place(); }); }
        Volatile.Write(ref _pushed, 0);
        if (_stitcher.LastMove != 0 && _pilot is null && now - _autoEnded > 0.25) _forward = _stitcher.LastMove > 0;
        if (_stitcher.HasSideColumn && !_sideHint) { _sideHint = true; Say(L.T("For a cleaner picture, select only the part that scrolls")); }
    }

    /// <summary>
    /// The first movement does not fit. The page may scroll the other way, or what is around the selection may not
    /// belong to it. The first and the current frame show which one is right.
    /// </summary>
    bool Reread(ReadOnlySpan<byte> pixels, bool horizontal)
    {
        var area = _plan.Area;
        int stride = area.Width * 4, from = (_region.Y - area.Y) * stride + (_region.X - area.X) * 4;
        if (_origin.Length != pixels.Length) return false;
        var other = new ScrollStitcher(horizontal);
        other.Add(_origin.AsSpan(from), _region.Width, _region.Height, stride);
        if (other.Add(pixels[from..], _region.Width, _region.Height, stride) != ScrollStep.Appended) return false;
        bool turned = horizontal != _stitcher.Horizontal;
        (_stitcher, _plan) = (other, ScrollPlan.Exact(_region));
        if (turned) Ui.Post(() => { if (!_closed) Arrange(); });
        return true;
    }

    // ---- the ends of the page ----

    void OnUserWheel(int delta)
    {
        if (Volatile.Read(ref _pushed) == 0) Interlocked.Exchange(ref _pushedSince, Environment.TickCount64);
        Interlocked.Add(ref _pushed, delta);
        _takeOver = true;
    }

    /// <summary>The wheel turns and nothing moves any more: the page has ended.</summary>
    void CheckPush(double now)
    {
        int pushed = Volatile.Read(ref _pushed);
        if (Math.Abs(pushed) < ScrollPilot.Notch * 2 || Environment.TickCount64 - Interlocked.Read(ref _pushedSince) < 350) return;
        Volatile.Write(ref _pushed, 0);
        lock (_lock) if (_pilot is null && _stitcher.HasMoved && !_lost && now - _lastMotion >= 0.35) ReachEdge(pushed < 0);
    }

    void ReachEdge(bool forward)
    {
        _stitcher.ReachEdge(forward);
        var place = (_stitcher.Horizontal, forward) switch { (false, true) => L.T("Reached the bottom"), (false, false) => L.T("Reached the top"), (true, true) => L.T("Reached the right end"), (true, false) => L.T("Reached the left end") };
        Say($"✓ {place} · {Size}");
    }

    // ---- automatic scrolling ----

    /// <summary>Starts the automatic scrolling, or stops it when it already goes that way.</summary>
    /// <param name="forward">Null goes on in the direction of the last movement.</param>
    public void ToggleAutoScroll(bool? forward = null)
    {
        bool running;
        lock (_lock) running = _pilot is { } p && (forward is null || p.Forward == forward);
        StopAutoScroll();
        if (running) { Outdate(); return; }
        Start();
        ScrollPilot pilot;
        CancellationToken stop;
        lock (_lock)
        {
            (_forward, _shifted, _note) = (forward ?? _forward, false, null);
            _pilot = pilot = NewPilot();
            _autoStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            stop = _autoStop.Token;
        }
        _takeOver = false;
        _ = Task.Run(() => AutoScroll(pilot, stop));
        Outdate();
    }

    ScrollPilot NewPilot() => new(_stitcher.Length > 0 ? _stitcher.BodyLength : _stitcher.Horizontal ? _region.Width : _region.Height, 100.0 * _display.Scale / ScrollPilot.Notch, _forward, s_inverted, ScrollPilot.Probes(_region.Width).Length);

    void StopAutoScroll()
    {
        lock (_lock)
        {
            if (_pilot is null) return;
            (_pilot, _autoEnded, _note) = (null, Now, null);
            _autoStop?.Cancel();
        }
    }

    async Task AutoScroll(ScrollPilot pilot, CancellationToken stop)
    {
        try
        {
            var home = _stage.Cursor;
            POINT placed = home;
            ScrollEnd? end = null;
            int probe = -1;
            while (end is null && !_takeOver && !pilot.Contradicted)
            {
                if (pilot.Probe != probe)
                {
                    var (x, y) = ScrollPilot.Probes(_region.Width)[probe = pilot.Probe];
                    _stage.Cursor = placed = new POINT { X = _region.X + (int)(_region.Width * x), Y = _region.Y + (int)(_region.Height * y) };
                    await Task.Delay(60, stop);
                }
                var cursor = _stage.Cursor;
                if (!WindowFinder.Contains(_region, cursor.X, cursor.Y))
                {
                    // The wheel would scroll something else.
                    lock (_lock) Say(L.T("Automatic scrolling is paused. Move the pointer back into the frame"), 0.3);
                    await Task.Delay(50, stop);
                    continue;
                }
                ScrollCommand command;
                bool horizontal;
                lock (_lock) (command, horizontal) = (pilot.Next(Now, _stitcher.Length), _stitcher.Horizontal);
                if (command is ScrollCommand.Turn(var turn)) _stage.Wheel(pilot.Delta(turn), horizontal, _shifted);
                if (command is ScrollCommand.Finish(var reason))
                {
                    end = reason;
                    if (reason == ScrollEnd.NotScrolling && horizontal && !_shifted)
                    {
                        // Many programs scroll sideways only with the Shift key.
                        (_shifted, end, probe) = (true, null, -1);
                        lock (_lock) if (_pilot == pilot) _pilot = pilot = NewPilot();
                    }
                }
                await Task.Delay(16, stop);
            }
            // A pointer that the user did not touch goes back to where it was.
            var at = _stage.Cursor;
            if (end is not null && Math.Abs(at.X - placed.X) + Math.Abs(at.Y - placed.Y) <= 16) _stage.Cursor = home;
            lock (_lock)
            {
                if (_pilot != pilot) return;
                (_pilot, _autoEnded) = (null, Now);
                if (pilot.InvertedProven || end == ScrollEnd.Edge) s_inverted = pilot.Inverted;
                switch (end)
                {
                    case ScrollEnd.Edge: ReachEdge(pilot.Forward); break;
                    case ScrollEnd.NotScrolling: Say(L.T("Nothing scrolls here. Try another direction or another place")); break;
                    case ScrollEnd.Lost: Say(L.T("The page changed too much. Scroll on by hand")); break;
                }
                _outdated = true;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("longshot", "Automatic scrolling failed", e);
            StopAutoScroll();
        }
    }

    // ---- what is shown ----

    string Size => _stitcher.Horizontal ? $"{_stitcher.Length} × {_stitcher.Width} px" : $"{_stitcher.Width} × {_stitcher.Length} px";

    /// <summary>Shows a message on the frame for a while. Call it with the lock held.</summary>
    void Say(string note, double seconds = NoteTime) => (_note, _noteUntil, _outdated) = (note, Now + seconds, true);

    /// <summary>The next round of the capture thread shows the new state.</summary>
    void Outdate()
    {
        _outdated = true;
        _wake.Set();
    }

    void Publish()
    {
        LongShotState state;
        ScrollPreview? preview;
        lock (_lock)
        {
            if (_noteUntil < Now) (_note, _noteUntil) = (null, double.PositiveInfinity);
            _outdated = false;
            var room = LongShotPreview.PictureRoom(LongShotPreview.SizeFor(_display, _region, _stitcher.Horizontal), _stitcher.Horizontal);
            preview = _stitcher.Preview(Physical(room.Across), Physical(room.Along));
            state = new(_stitcher.Width, _stitcher.Length, _stitcher.ViewLength, _stitcher.Horizontal, !_started, _pilot?.Forward, _stitcher.CanUndo, _stitcher.Gaps, _note);
        }
        Ui.Post(() =>
        {
            if (_closed) { preview?.Dispose(); return; }
            if (state != State)
            {
                State = state;
                _bar.Refresh();
                _frame.Refresh();
            }
            _preview.Show(state, preview);
        });
    }

    // ---- commands ----

    public void Undo()
    {
        StopAutoScroll();
        lock (_lock) if (_stitcher.Undo()) Say($"{L.T("Removed the last part")} · {Size}");
        Outdate();
    }

    /// <summary>Esc first stops the automatic scrolling, so that nothing gets lost.</summary>
    void Escape()
    {
        if (!AutoScrolling) { Cancel(); return; }
        StopAutoScroll();
        Outdate();
    }

    public void Finish(LongShotOutcome outcome)
    {
        if (_closed) return;
        Close();
        Ui.Run("longshot", async () =>
        {
            var image = await Task.Run(() => { lock (_lock) return _stitcher.Length > 0 ? _stitcher.Compose() : null; });
            if (image is not null) _completed(image, outcome);
        });
    }

    public void Cancel() => Close();
    public static void CancelCurrent() => s_current?.Cancel();

    void Close()
    {
        if (_closed) return;
        _closed = true;
        if (s_current == this) s_current = null;
        StopAutoScroll();
        _stop.Cancel();
        foreach (var k in _keys) k.Dispose();
        _stage.UserWheel -= OnUserWheel;
        _frame.Close();
        _barWindow.Close();
        _previewWindow.Close();
        _unseen.Dispose();
        Changed?.Invoke();
        // The capture thread may still be in the middle of a frame.
        _ = _capture.ContinueWith(_ => { _stage.Dispose(); _wake.Dispose(); Services.Housekeeping.WorkEnded(); }, TaskScheduler.Default);
    }
}

/// <summary>A border around a live region. Clicks pass through it and it never appears in captures.</summary>
public static class RegionFrame
{
    public static Window Create(Display display, PixelRect region, string color)
    {
        int pad = (int)MathF.Ceiling(4 * display.Scale);
        var bounds = new PixelRect(region.X - pad, region.Y - pad, region.Width + pad * 2, region.Height + pad * 2);
        var tone = Color.Parse(color);
        var window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Region", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false, Resizable = false,
            InputRegion = WindowInputRegion.Empty, Size = new Size(bounds.Width / display.Scale, bounds.Height / display.Scale), Position = new Point(bounds.X / display.Scale, bounds.Y / display.Scale),
            CornerPreference = WindowCornerPreference.None,
        })
        {
            Content = new DrawingSurface(c =>
            {
                float inset = pad / display.Scale - 1;
                c.DrawingContext.StrokeRect(c.ContentBox.Inflate(-inset), tone, new Stroke(2));
            }) { Style = "position:absolute;left:0;top:0;right:0;bottom:0" },
        };
        window.Show();
        window.SetPhysicalBounds(bounds);
        window.SetClickThrough();
        window.ExcludeFromCapture();
        return window;
    }
}

