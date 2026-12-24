using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>Ready means that the region can still be changed; Saving that the file is being written.</summary>
public enum RecordingState { Ready, Countdown, Recording, Paused, Saving }

/// <summary>From the chosen region to a finished clip: region and options, countdown, recording with drawing, and the file.</summary>
public sealed class RecordingSession
{
    /// <summary>Smallest side of a region in logical points.</summary>
    public const int LeastSide = 48;
    /// <summary>A GIF ends by itself after this time.</summary>
    public const int LongestGif = 30_000;
    const int CountdownStep = 850;

    static RecordingSession? s_current;
    readonly Display _display;
    readonly Action<Clip> _edit;
    readonly List<IDisposable> _keys = [];
    readonly CancellationTokenSource _saving = new();
    PixelRect _region;
    Window? _setup, _panel;
    RecordingBar? _bar;
    RecordingFrame? _frame;
    InteractionHud? _hud;
    InkLayer? _ink;
    ScreenRecorder? _recorder;
    RecordingGuard? _guard;
    TaskCompletionSource? _skip;
    IDisposable? _unseen;
    bool _closed;

    public RecordingState State { get; private set; }
    public long Milliseconds => _recorder?.Milliseconds ?? 0;
    public PixelRect Region => _region;
    public string Size => $"{_region.Width} × {_region.Height}";
    /// <summary>Part of the file that is written, from 0 to 1.</summary>
    public double Progress { get; private set; }
    /// <summary>Seconds until the recording begins.</summary>
    public int Remaining { get; private set; }
    internal InkView? Ink => _ink is { IsActive: true } ink ? ink.View : null;
    public bool IsDrawing => _ink?.IsActive == true;
    static bool Video => App.Config.RecordingFormat == RecordingFormat.Mp4;

    /// <summary>Raised when a recording begins or ends, for the tray.</summary>
    public static event Action? Changed;
    /// <summary>True from the first recorded frame to the last one.</summary>
    public static bool IsRecording => s_current is { State: RecordingState.Recording or RecordingState.Paused };

    public RecordingSession(Display display, PixelRect region, Action<Clip> edit)
    {
        s_current?.Cancel();
        s_current = this;
        (_display, _edit, _region) = (display, edit, Fit(display, region));
        OpenSetup();
    }

    /// <summary>Regions that are too small grow around their middle.</summary>
    static PixelRect Fit(Display d, PixelRect r)
    {
        int least = (int)MathF.Ceiling(LeastSide * d.Scale), w = Math.Clamp(r.Width, Math.Min(least, d.Bounds.Width), d.Bounds.Width), h = Math.Clamp(r.Height, Math.Min(least, d.Bounds.Height), d.Bounds.Height);
        return new PixelRect(Math.Clamp(r.X - (w - r.Width) / 2, d.Bounds.X, d.Bounds.X + d.Bounds.Width - w), Math.Clamp(r.Y - (h - r.Height) / 2, d.Bounds.Y, d.Bounds.Y + d.Bounds.Height - h), w, h);
    }

    /// <summary>Under the region, above it, or inside its lower edge when it fills the screen.</summary>
    public static PixelRect PlaceBelow(Display d, PixelRect r, int w, int h)
    {
        int gap = (int)(8 * d.Scale), bottom = d.WorkArea.Y + d.WorkArea.Height;
        int x = Math.Clamp(r.X + (r.Width - w) / 2, d.WorkArea.X, Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - w));
        int y = r.Y + r.Height + gap;
        if (y + h > bottom) y = r.Y - gap - h;
        if (y < d.WorkArea.Y) y = Math.Min(bottom, r.Y + r.Height) - h - gap;
        return new PixelRect(x, y, w, h);
    }

    // ---- entry points of the program ----

    /// <summary>The recording shortcut starts, and pressed again finishes. Returns false when nothing is open.</summary>
    public static bool Toggle()
    {
        if (s_current is not { } s) return false;
        switch (s.State)
        {
            case RecordingState.Ready: s.Start(); break;
            case RecordingState.Countdown: s.SkipCountdown(); break;
            default: s.Finish(App.Config.Recording.Finish); break;
        }
        return true;
    }

    static int s_finishing;
    /// <summary>Also true while a finished recording is on its way to the editor or into a file.</summary>
    public static bool IsActive => s_current is not null || s_finishing > 0;
    public static RecordingSession? Current => s_current;

    public static void CancelCurrent() => s_current?.Cancel();

    /// <summary>The program ends. What was recorded stays on the disk, and the next start offers it.</summary>
    public static void Leave()
    {
        Forget();
        if (s_current is not { } s) return;
        var recorder = s._recorder;
        s.Close();
        recorder?.Stop()?.Leave();
        s._unseen?.Dispose();
    }

    // ---- region and options ----

    void OpenSetup()
    {
        State = RecordingState.Ready;
        _setup = new Window(new WindowOptions
        {
            Title = "OpenMSnip Recording Region", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, Resizable = false, CornerPreference = WindowCornerPreference.None,
            Size = _display.LogicalSize, Position = new Point(_display.Bounds.X / _display.Scale, _display.Bounds.Y / _display.Scale),
        }) { Content = new RecordingSetup(this, _display, r => _region = Fit(_display, _display.ToPhysical(r))) };
        _setup.Show();
        _setup.SetPhysicalBounds(_display.Bounds);
        _setup.LeaveOut();
        _setup.ForceForeground();
        Changed?.Invoke();
    }

    /// <summary>Leaves the recording and opens the capture screen again.</summary>
    public void BackToCapture()
    {
        Cancel();
        Ui.After(120, () => App.Controller.Run(GlobalAction.Capture));
    }

    // ---- countdown ----

    void OpenPanel()
    {
        _bar = new RecordingBar(this);
        _panel = new Window(new WindowOptions
        {
            Title = "OpenMSnip Recording Controls", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            CanActivate = false, Resizable = false, Size = _bar.Size, Position = new Point(_display.Bounds.X / _display.Scale, _display.Bounds.Y / _display.Scale),
        }) { Content = _bar };
        _panel.Show();
        PlacePanel();
    }

    void PlacePanel()
    {
        if (_panel is not { IsClosed: false } panel) return;
        var size = _bar!.Size;
        panel.Resize(size);
        var place = PlaceBelow(_display, _region, (int)(size.Width * _display.Scale), (int)(size.Height * _display.Scale));
        panel.SetPhysicalBounds(place);
        // Beside the region it cannot get into the recording, and somebody who controls this computer from afar has to reach its buttons.
        panel.LeaveOut(recordings: WindowFinder.Intersect(place, _region) is { Width: > 0, Height: > 0 });
    }

    void Set(RecordingState state)
    {
        State = state;
        PlacePanel();
        Refresh();
        Changed?.Invoke();
    }

    /// <summary>Shows the current state in the bar and on the frame.</summary>
    void Refresh()
    {
        _bar?.Refresh();
        _frame?.Show(State switch
        {
            RecordingState.Countdown => L.T("The recording is about to begin"),
            RecordingState.Paused => L.T("Paused"),
            _ when IsDrawing => _ink!.View.Fades ? L.T("Drawing, marks fade away · Right click undoes · Esc ends drawing") : L.T("Drawing · Right click undoes · Esc ends drawing"),
            _ => L.T("Recording") + $" {(Video ? "MP4" : "GIF")} · {Size}",
        }, State == RecordingState.Paused);
    }

    void Keys(params ReadOnlySpan<(PhysicalKey Key, Action Action)> keys)
    {
        foreach (var k in _keys) k.Dispose();
        _keys.Clear();
        var service = Application.Current!.Platform.HotKeys;
        foreach (var (key, action) in keys)
            if (service.Register(new GlobalHotKeyGesture(key, KeyModifiers.None), action) is { } registered) _keys.Add(registered);
    }

    public void SkipCountdown() => _skip?.TrySetResult();

    /// <summary>Back to the region, which can be moved again.</summary>
    public void BackToRegion()
    {
        if (_closed || State != RecordingState.Countdown) return;
        CloseLive();
        _panel?.Close();
        _unseen?.Dispose();
        OpenSetup();
        SkipCountdown();
    }

    public void Start()
    {
        if (_closed || State != RecordingState.Ready) return;
        _setup!.Close();
        _unseen = Unseen.ForRecording();
        _frame = new RecordingFrame(_display, _region);
        _hud = new InteractionHud(_display, _region);
        State = RecordingState.Countdown;
        OpenPanel();
        Refresh();
        Changed?.Invoke();
        Ui.Run("record", async () =>
        {
            if (App.Config.Recording.Countdown) await CountDown();
            if (_closed || State != RecordingState.Countdown) return;
            // Enter and Esc belong to the recorded program again.
            Keys();
            _hud!.Countdown("");
            await Task.Delay(120);
            if (!_closed && State == RecordingState.Countdown) Begin();
        });
    }

    async Task CountDown()
    {
        var skip = _skip = new TaskCompletionSource();
        long begin = Environment.TickCount64, all = CountdownStep * 3;
        for (long passed = 0; passed < all && !_closed && !skip.Task.IsCompleted; passed = Environment.TickCount64 - begin)
        {
            // The Enter that started all this may still be held down.
            if (_keys.Count == 0 && Win32.GetAsyncKeyState(0x0D) >= 0) Keys((PhysicalKey.Enter, SkipCountdown), (PhysicalKey.Escape, BackToRegion));
            int number = 3 - (int)(passed / CountdownStep);
            _hud!.Countdown(number.ToString(), 1 - passed / (float)all, Video ? "MP4" : "GIF");
            if (Remaining != number) { Remaining = number; _bar?.Refresh(); }
            await Task.WhenAny(skip.Task, Task.Delay(33));
        }
        Remaining = 0;
    }

    // ---- recording ----

    void Begin()
    {
        var options = App.Config.Recording;
        _recorder = new ScreenRecorder(_region, ScreenRecorder.RateFor(options, Video), options.ShowCursor, Video && options.SystemAudio, Video && options.Microphone, _display.Scale);
        _recorder.Failed += e => Ui.Post(() => Finish(RecordingTarget.Save, L.T("Recording stopped: {0}", e.Message)));
        _guard = new RecordingGuard(_recorder, reason => Finish(RecordingTarget.Save, reason));
        _ink = new InkLayer(_display, _region, new InkLayer.Commands(ToggleDrawing, TogglePause, () => Finish(RecordingTarget.Copy), Refresh, () => _panel?.BringToTop()));
        foreach (var w in _recorder.Warnings)
            if (_recorder.MicrophoneMissing) Toast.Show(w, ToastKind.Error, seconds: 8, detail: L.T("Windows may not allow programs to use it"), actions: new ToastAction(L.T("Open Windows settings"), OpenMicrophoneSettings));
            else Toast.Show(w, ToastKind.Error);
        WatchInput();
        Set(RecordingState.Recording);
        Ui.Run("record", async () =>
        {
            while (!_closed)
            {
                _bar?.Tick();
                if (!Video && Milliseconds >= LongestGif) { Finish(App.Config.Recording.Finish, L.T("A GIF ends after 30 seconds. Choose MP4 for longer recordings")); return; }
                await Task.Delay(200);
            }
        });
    }

    static void OpenMicrophoneSettings() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true })?.Dispose();

    /// <summary>Clicks and shortcuts while drawing belong to the drawing, not to what is shown.</summary>
    void WatchInput() => _hud?.Watch(App.Config.RecordInteractionHud && !IsDrawing);

    public void ToggleInputDisplay()
    {
        App.Config.RecordInteractionHud = !App.Config.RecordInteractionHud;
        App.SaveConfig();
        WatchInput();
        Refresh();
    }

    public void ToggleDrawing()
    {
        if (_ink is not { } ink || State is not (RecordingState.Recording or RecordingState.Paused)) return;
        ink.SetActive(!ink.IsActive);
        WatchInput();
        PlacePanel();
        // The sheet came to the front and must not cover the bar.
        _panel!.BringToTop();
        Refresh();
    }

    public void ClearDrawing() => _ink?.View.Clear();

    public void TogglePause()
    {
        if (_closed || _recorder is null) return;
        if (State == RecordingState.Paused) { _recorder.Resume(); Set(RecordingState.Recording); }
        else { _recorder.Pause(); Set(RecordingState.Paused); }
    }

    /// <summary>Gives the bar the keyboard. Its buttons do not take it, because the recorded program would lose it.</summary>
    public void FocusBar() { if (_panel is { IsClosed: false } panel) panel.ForceForeground(); }

    // ---- end ----

    /// <summary>Ends the recording. The notice says why it ended by itself.</summary>
    public void Finish(RecordingTarget target, string? notice = null)
    {
        if (_closed || _recorder is not { } recorder) return;
        _closed = true;
        if (s_current == this) s_current = null;
        CloseLive();
        Set(RecordingState.Saving);
        Ui.Run("record", async () =>
        {
            s_finishing++;
            try
            {
                if (await StopAsync(recorder) is not { } clip) { Toast.Show(notice ?? L.T("Nothing was recorded"), ToastKind.Info); return; }
                if (target != RecordingTarget.Edit && await Deliver(clip, target, notice))
                {
                    clip.Frames.Settle();
                    clip.Dispose();
                    return;
                }
                // Without a file the recording is still there, so nothing is lost when a dialog is closed or the disk is full.
                if (target == RecordingTarget.Edit && notice is not null) Toast.Show(notice, ToastKind.Info, seconds: 6);
                _edit(clip);
            }
            finally { s_finishing--; _panel?.Close(); Changed?.Invoke(); }
        });
    }

    async Task<bool> Deliver(Clip clip, RecordingTarget target, string? notice)
    {
        var format = App.Config.RecordingFormat;
        var plan = ClipDelivery.DefaultPlan(clip, format);
        try
        {
            if (await ClipDelivery.ChooseAsync(clip, plan, format, target) is not { } path) return false;
            var progress = new Progress<double>(p => { if (p - Progress < 0.01) return; Progress = p; _bar?.Refresh(); });
            return await ClipDelivery.RunAsync(clip, plan, format, sound: true, target, path, progress, _saving.Token, notice);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn("record", "The folder is not usable", e);
            Toast.Show(L.T("Could not save: {0}", e.Message), ToastKind.Error);
            return false;
        }
    }

    /// <summary>Stops writing the file and opens the recording in the editor instead.</summary>
    public void EditInstead() => _saving.Cancel();

    /// <summary>Throws the recording away. A message brings it back for some seconds.</summary>
    public void Cancel()
    {
        if (_closed) return;
        var recorder = _recorder;
        Close();
        if (recorder is null) { _unseen?.Dispose(); return; }
        var edit = _edit;
        Ui.Run("record", async () =>
        {
            if (await StopAsync(recorder) is not { } clip) return;
            clip.Frames.Settle();
            if (clip.Frames.Duration < 2000) { clip.Dispose(); return; }
            Forget();
            s_discarded = clip;
            Toast.Show(L.T("The recording was discarded"), ToastKind.Info, seconds: 8, actions: new ToastAction(L.T("Bring it back"), () =>
            {
                if (s_discarded != clip) return;
                s_discarded = null;
                clip.Frames.Settle(false);
                edit(clip);
            }));
            // Longer than the message, which stays while the pointer is on it.
            await Task.Delay(30_000);
            if (s_discarded == clip) Forget();
        });
    }

    /// <summary>The last discarded recording, as long as it can still be brought back.</summary>
    static Clip? s_discarded;
    static void Forget() { s_discarded?.Dispose(); s_discarded = null; }

    /// <summary>The other windows of the program come back to the screens of others only after the last frame.</summary>
    async Task<Clip?> StopAsync(ScreenRecorder recorder)
    {
        try { return await Task.Run(recorder.Stop); } finally { _unseen?.Dispose(); }
    }

    /// <summary>Everything that is on the screen only while recording.</summary>
    void CloseLive()
    {
        Keys();
        _guard?.Dispose();
        _hud?.Dispose();
        _ink?.Dispose();
        _frame?.Dispose();
        (_guard, _hud, _ink, _frame) = (null, null, null, null);
    }

    void Close()
    {
        _closed = true;
        if (s_current == this) s_current = null;
        SkipCountdown();
        CloseLive();
        if (_setup is { IsClosed: false }) _setup.Close();
        _panel?.Close();
        Changed?.Invoke();
        Housekeeping.WorkEnded();
    }
}
