using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

public enum RecordingState { Ready, Countdown, Recording, Paused }

/// <summary>From the chosen region to a finished clip: options, countdown, recording and its control bar.</summary>
public sealed class RecordingSession
{
    static RecordingSession? s_current;
    readonly Display _display;
    readonly PixelRect _region;
    readonly Action<Clip> _completed;
    readonly Window _frame, _panel;
    readonly RecordingBar _bar;
    readonly InteractionHud _hud;
    readonly List<IDisposable> _keys = [];
    ScreenRecorder? _recorder;
    bool _closed;

    public RecordingState State { get; private set; }
    public long Milliseconds => _recorder?.Milliseconds ?? 0;
    public string Size => $"{_region.Width} × {_region.Height}";

    public RecordingSession(Display display, PixelRect region, Action<Clip> completed)
    {
        s_current?.Cancel();
        s_current = this;
        (_display, _region, _completed) = (display, region, completed);
        _frame = RegionFrame.Create(display, region, "#ef4444");
        _hud = new InteractionHud(display, region);
        _bar = new RecordingBar(this);
        const float width = 430, height = 62;
        _panel = new Window(new WindowOptions
        {
            Title = "OpenMSnip Recording Controls", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            CanActivate = false, Resizable = false, Size = new Size(width, height), Position = new Point(display.Bounds.X / display.Scale, display.Bounds.Y / display.Scale),
        }) { Content = _bar };
        _panel.Show();
        _panel.SetPhysicalBounds(PlaceBelow(display, region, (int)(width * display.Scale), (int)(height * display.Scale)));
        _panel.ExcludeFromCapture();
        var hotKeys = Application.Current!.Platform.HotKeys;
        void Key(PhysicalKey key, Action action) { if (hotKeys.Register(new GlobalHotKeyGesture(key, KeyModifiers.None), action) is { } k) _keys.Add(k); }
        Key(PhysicalKey.Escape, Cancel);
        Key(PhysicalKey.Enter, Start);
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

    /// <summary>The recording shortcut starts, and pressed again finishes. Returns false when nothing is open.</summary>
    public static bool Toggle()
    {
        if (s_current is not { } s) return false;
        if (s.State == RecordingState.Ready) s.Start(); else if (s.State != RecordingState.Countdown) s.Finish();
        return true;
    }

    /// <summary>For the tray: null when no recording is open.</summary>
    public static RecordingState? Current => s_current?.State;

    static int s_finishing;
    /// <summary>Also true while a finished recording is on its way to the editor.</summary>
    public static bool IsActive => s_current is not null || s_finishing > 0;

    public static void CancelCurrent() => s_current?.Cancel();

    void Set(RecordingState state) { State = state; _bar.Refresh(); }

    /// <summary>Enter and Esc belong to the recorded program again once recording begins.</summary>
    void ReleaseKeys() { foreach (var k in _keys) k.Dispose(); _keys.Clear(); }

    public void Start()
    {
        if (_closed || State != RecordingState.Ready) return;
        Ui.Run("record", async () =>
        {
            var options = App.Config.Recording;
            Set(RecordingState.Countdown);
            if (options.Countdown)
                for (int i = 3; i > 0 && !_closed; i--) { _hud.Countdown(i.ToString()); await Task.Delay(800); }
            if (_closed) return;
            ReleaseKeys();
            _hud.Countdown("");
            await Task.Delay(120);
            if (_closed) return;
            if (App.Config.RecordInteractionHud) _hud.Watch();
            bool video = App.Config.RecordingFormat == RecordingFormat.Mp4;
            _recorder = new ScreenRecorder(_region, video ? options.Fps : options.GifFps, options.ShowCursor, video && options.SystemAudio, video && options.Microphone);
            _recorder.Failed += e => Ui.Post(() => { Toast.Show(L.T("Recording stopped: {0}", e.Message), ToastKind.Error); Finish(); });
            foreach (var w in _recorder.Warnings) Toast.Show(w, ToastKind.Error);
            Set(RecordingState.Recording);
            while (!_closed) { _bar.Refresh(); await Task.Delay(250); }
        });
    }

    public void TogglePause()
    {
        if (_recorder is null) return;
        if (State == RecordingState.Paused) { _recorder.Resume(); Set(RecordingState.Recording); }
        else { _recorder.Pause(); Set(RecordingState.Paused); }
    }

    public void Finish()
    {
        if (_closed || _recorder is not { } recorder) return;
        Close();
        Ui.Run("record", async () =>
        {
            s_finishing++;
            try
            {
                var clip = await Task.Run(() => recorder.Stop(_display.Scale));
                if (clip is not null) _completed(clip); else Toast.Show(L.T("Nothing was recorded"), ToastKind.Info);
            }
            finally { s_finishing--; }
        });
    }

    public void Cancel()
    {
        if (_closed) return;
        Close();
        if (_recorder is { } r) _ = Task.Run(r.Dispose);
    }

    void Close()
    {
        _closed = true;
        if (s_current == this) s_current = null;
        ReleaseKeys();
        _hud.Dispose();
        _frame.Close();
        _panel.Close();
    }
}

sealed class RecordingBar(RecordingSession session) : Component
{
    string? _tip;

    public void Refresh() => Invalidate();

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .rec { width: 100%; height: 100%; padding: 6px; }
        .tb.rec-panel { width: 100%; height: 100%; padding: 0 10px; display: flex; flex-direction: row; align-items: center; gap: 5px; }
        .rec-time { font-size: 15px; font-weight: 600; min-width: 52px; }
        .rec-dot { width: 9px; height: 9px; border-radius: 5px; background-color: #ef4444; margin: 0 4px; }
        .rec-hold { background-color: #fbbf24; }
        .rec-tip { flex: 1; min-width: 0; font-size: 12px; color: var(--tb-soft); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        """;

    static void Change(Func<RecordingOptions, RecordingOptions> change) { App.Config.Recording = change(App.Config.Recording); App.Config.Save(); }

    Node Toggle(string icon, string tip, bool on, Action change, bool enabled = true) =>
        Ui.IconButton(icon, tip, _ => { change(); Invalidate(); }, on, enabled, t => { _tip = t; Invalidate(); });

    protected override Node Build()
    {
        var o = App.Config.Recording;
        bool video = App.Config.RecordingFormat == RecordingFormat.Mp4;
        Node[] items = session.State is RecordingState.Ready or RecordingState.Countdown
            ?
            [
                Ui.IconButton(video ? "video" : "image", L.T("Format"), _ => { App.Config.RecordingFormat = video ? RecordingFormat.Gif : RecordingFormat.Mp4; App.Config.Save(); Invalidate(); }, true, label: video ? "MP4" : "GIF"),
                Toggle("speaker", video ? L.T("Record system sound") : L.T("GIF has no sound"), video && o.SystemAudio, () => Change(x => x with { SystemAudio = !x.SystemAudio }), video),
                Toggle("mic", video ? L.T("Record the microphone") : L.T("GIF has no sound"), video && o.Microphone, () => Change(x => x with { Microphone = !x.Microphone }), video),
                Toggle("cursor", L.T("Show the mouse pointer"), o.ShowCursor, () => Change(x => x with { ShowCursor = !x.ShowCursor })),
                Toggle("keyboard", L.T("Show clicks and shortcuts"), App.Config.RecordInteractionHud, () => { App.Config.RecordInteractionHud = !App.Config.RecordInteractionHud; App.Config.Save(); }),
                new Text(_tip ?? session.Size) { Class = "rec-tip" },
                Ui.IconButton("close", L.T("Cancel") + " (Esc)", _ => session.Cancel(), css: "danger"),
                Ui.IconButton("record", L.T("Start") + " (Enter)", _ => session.Start(), css: "primary", label: L.T("Record"), enabled: session.State == RecordingState.Ready),
            ]
            :
            [
                new Div { Class = session.State == RecordingState.Paused ? "rec-dot rec-hold" : "rec-dot" },
                new Text(Time(session.Milliseconds)) { Class = "rec-time" },
                new Text(session.State == RecordingState.Paused ? L.T("Paused") : $"{(video ? "MP4" : "GIF")} · {session.Size}") { Class = "rec-tip" },
                Ui.IconButton(session.State == RecordingState.Paused ? "play" : "pause", session.State == RecordingState.Paused ? L.T("Continue") : L.T("Pause"), _ => session.TogglePause()),
                Ui.IconButton("trash", L.T("Discard"), _ => session.Cancel(), css: "danger"),
                Ui.IconButton("stop", L.T("Finish"), _ => session.Finish(), css: "primary", label: L.T("Finish")),
            ];
        return new Div { Class = "root rec " + AnnotationToolbar.Tone, Children = [new Div { Class = "tb rec-panel", Children = [.. items] }] };
    }

    public static string Time(long ms) => ms >= 3_600_000 ? $"{ms / 3_600_000}:{ms / 60_000 % 60:00}:{ms / 1000 % 60:00}" : $"{ms / 60_000:00}:{ms / 1000 % 60:00}";
}
