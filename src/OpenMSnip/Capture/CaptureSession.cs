using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Capture;

public enum CaptureAction { Copy, CopyPath, QuickSave, SaveAs, Pin, Ocr, Translate, Latex, LongShot, Record, Shelf }

/// <summary>An action with the choice that belongs to it. Most actions have none.</summary>
public closed record CaptureCommand(CaptureAction Action)
{
    public sealed record Simple(CaptureAction Action) : CaptureCommand(Action);
    /// <summary>Saves at once, in this folder instead of the usual one.</summary>
    public sealed record SaveIn(string Folder) : CaptureCommand(CaptureAction.QuickSave);
    /// <summary>Recognizes or translates text and shows it in the view that is not the usual one.</summary>
    public sealed record OtherView(CaptureAction Action) : CaptureCommand(Action);

    public static implicit operator CaptureCommand(CaptureAction action) => new Simple(action);
}

/// <summary>What the user confirmed: the frozen display, the region on it and the marks drawn over it.</summary>
public sealed record CaptureResult(CaptureCommand Command, Display Display, Bitmap Shot, Rect Selection, IReadOnlyList<Annotation> Items, ExportOptions Options)
{
    public CaptureAction Action => Command.Action;
    public bool Alternate => Command is CaptureCommand.OtherView;
    public string? Folder => (Command as CaptureCommand.SaveIn)?.Folder;
    public PixelRect Region => Display.ToPhysical(Selection);
    /// <summary>The finished picture of a single window. The region is then the place of that window.</summary>
    public Bitmap? Window { get; init; }
    /// <summary>Where the picture lies on the desktop, or null when its frame makes it larger than what it shows.</summary>
    public PixelRect? Place => Options.Backdrop != BackdropStyle.None ? null
        : Window is { } w ? new PixelRect(Region.X - WindowCard.Margin(WindowCard.Side, Display.Scale), Region.Y - WindowCard.Margin(WindowCard.Top, Display.Scale), w.Width, w.Height) : Region;
    public Bitmap Render() => Window ?? AnnotationRenderer.Export(Shot, Display.Scale, Selection, Items, Options);
    /// <summary>The picture in the size that it would have on a display with 100 %.</summary>
    public Bitmap RenderUnscaled()
    {
        var image = Render();
        float scale = Display.Scale;
        if (scale <= 1.01f) return image;
        var smaller = image.Reduce(Math.Max(1, (int)MathF.Round(image.Width / scale)), Math.Max(1, (int)MathF.Round(image.Height / scale)));
        // A whole screen with 200 % takes 32 MB.
        if (image != Window) image.Dispose();
        return smaller;
    }
    /// <summary>
    /// The region for text recognition and translation: without decoration, but with its marks. What the user covered must
    /// stay covered, because the picture may go to a service.
    /// </summary>
    public Bitmap RenderPlain() => AnnotationRenderer.Export(Shot, Display.Scale, Selection, Items, new ExportOptions());
}

/// <summary>One capture: every display is frozen first, then covered by its own overlay window.</summary>
public sealed class CaptureSession
{
    static CaptureSession? s_current;
    readonly List<(Window Window, CaptureView View)> _overlays = [];
    readonly Action<CaptureResult> _completed;
    readonly nint _previousWindow = Win32.GetForegroundWindow();
    bool _closed;

    /// <summary>When set, releasing the mouse runs this action at once and no toolbar appears.</summary>
    public CaptureAction? Immediate { get; private set; }
    public IReadOnlyList<WindowInfo> Windows { get; private set; } = [];
    public static bool IsActive => s_current is not null;
    /// <summary>Takes the picture of a window. Tests have no real windows and put their own function here.</summary>
    internal static Func<WindowInfo, (Bitmap Picture, float Corner)?> WindowSource { get; set; } = static w => WindowPicture.Capture(w.Handle) is { } picture ? (picture, WindowPicture.Corner(w.Handle)) : null;
    public static PixelRect? LastRegion { get; private set; }
    static readonly Dictionary<nint, PixelRect> s_lastOn = [];

    /// <summary>The last region on this display, or the visible part of the last one anywhere.</summary>
    internal static PixelRect? LastRegionOn(Display display) =>
        (s_lastOn.TryGetValue(display.Handle, out var own) ? own : LastRegion) is { } last && WindowFinder.Intersect(last, display.Bounds) is { Width: > 2, Height: > 2 } visible ? visible : null;

    internal void ForEach(Action<CaptureView> change) { foreach (var (_, view) in _overlays) change(view); }

    CaptureSession(CaptureAction? immediate, Action<CaptureResult> completed) => (Immediate, _completed) = (immediate, completed);

    /// <summary>Freezes every display and opens the overlay. Tests pass prepared displays instead.</summary>
    public static void Start(CaptureAction? immediate, Action<CaptureResult> completed, IReadOnlyList<(Display Display, Bitmap Shot)>? prepared = null, IReadOnlyList<WindowInfo>? windows = null)
    {
        if (s_current is not null) { s_current.Cancel(); return; }
        var session = s_current = new CaptureSession(immediate, completed);
        try { session.Open(prepared, windows); }
        catch (Exception e)
        {
            Log.Error("capture", "Opening the overlay failed", e);
            session.Close();
            Services.Toast.Show(L.T("Screen capture failed: {0}", e.Message), Services.ToastKind.Error);
        }
    }

    public static void CancelCurrent() => s_current?.Cancel();

    /// <summary>
    /// The first window needs about a second, because the graphics device and the code have to load. This opens an overlay
    /// out of sight shortly after the start, so that the first capture is as quick as the later ones.
    /// </summary>
    public static async Task WarmUpAsync()
    {
        if (s_current is not null) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        const int far = -30000;
        var bounds = new PixelRect(far, far, 640, 400);
        var display = new Display(0, "", bounds, bounds, 1, false);
        var session = new CaptureSession(null, _ => { }) { _drawn = true };
        await Task.Run(() => { ScreenCapture.Capture(new PixelRect(0, 0, 1, 1)).Dispose(); WindowFinder.Snapshot(false); });
        using var shot = Pixels.Render(new PixelSize(bounds.Width, bounds.Height), 1, _ => { }, Color.Black);
        using var view = new CaptureView(session, display, shot);
        var window = new Window(new WindowOptions
        {
            Title = "OpenMSnip", Decorations = WindowDecorations.None, ShowInTaskbar = false, ShowActivated = false, CanActivate = false, Resizable = false,
            Position = new Point(far, far), Size = display.LogicalSize,
        }) { Content = view };
        window.Show();
        await Task.Delay(150);
        view.Preview(new Rect(100, 60, 300, 200));
        await Task.Delay(150);
        window.Close();
        Log.Info("capture", $"Prepared in {clock.ElapsedMilliseconds} ms");
    }

    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    bool _drawn;
    internal void Drawn() { if (!_drawn) Log.Info("capture", $"First picture after {_clock.ElapsedMilliseconds} ms"); _drawn = true; }

    void Open(IReadOnlyList<(Display Display, Bitmap Shot)>? prepared, IReadOnlyList<WindowInfo>? windows)
    {
        var clock = _clock;
        var displays = prepared?.Select(p => p.Display).ToList() ?? Displays.All();
        if (displays.Count == 0) throw new InvalidOperationException("No display was found.");
        var shots = new Bitmap[displays.Count];
        long captured;
        // What is missing in the pictures is missing in the list of windows as well.
        using (prepared is null ? Unseen.ForPicture() : null)
        {
            Parallel.For(0, displays.Count, i => shots[i] = prepared?[i].Shot ?? ScreenCapture.Capture(displays[i].Bounds));
            captured = clock.ElapsedMilliseconds;
            if (windows is not null) Windows = windows;
            else if (App.Config.AutoSnap != AutoSnapMode.Off) Windows = WindowFinder.Snapshot(App.Config.AutoSnap == AutoSnapMode.WindowAndControls);
        }
        var underCursor = Displays.UnderCursor().Handle;
        int front = Math.Max(0, displays.Select(d => d.Handle).ToList().IndexOf(underCursor));
        for (int i = 0; i < displays.Count; i++)
        {
            var d = displays[i];
            var view = new CaptureView(this, d, shots[i]);
            var window = new Window(new WindowOptions
            {
                Title = "OpenMSnip Capture", Decorations = WindowDecorations.None, Topmost = true, ShowInTaskbar = false, ShowActivated = i == front, Resizable = false,
                CornerPreference = WindowCornerPreference.None, Position = new Point(d.Bounds.X / d.Scale, d.Bounds.Y / d.Scale), Size = d.LogicalSize,
            }) { Content = view };
            _overlays.Add((window, view));
            window.Closed += _ => Cancel();
            LetterKeys.Serve(window);
            window.Show();
            window.SetPhysicalBounds(d.Bounds);
        }
        // Only when all of them are open: a window that is shown later would take the keyboard away from the display with the pointer.
        _overlays[front].Window.ForceForeground();
        _overlays[front].View.FocusCanvas();
        Log.Info("capture", $"Frozen in {captured} ms, overlay ready in {clock.ElapsedMilliseconds} ms, {displays.Count} display(s), {Windows.Count} window(s)");
    }

    /// <summary>
    /// A global shortcut that is pressed during a capture uses the chosen region. Without one it changes what this capture
    /// is for, and the same shortcut again closes it. Everything else waits: it would act on the overlay or discard the marks.
    /// </summary>
    public static bool Handle(GlobalAction action)
    {
        if (s_current is not { } session) return false;
        CaptureAction? wanted = action switch
        {
            GlobalAction.Pin => CaptureAction.Pin, GlobalAction.Ocr => CaptureAction.Ocr, GlobalAction.Translate => CaptureAction.Translate, GlobalAction.Latex => CaptureAction.Latex,
            GlobalAction.LongShot => CaptureAction.LongShot, GlobalAction.Record => CaptureAction.Record, _ => null,
        };
        var views = session._overlays.Select(o => o.View).ToList();
        if (views.FirstOrDefault(v => v.HasSelection) is { } chosen) { if (wanted is { } use && session.Immediate is null) chosen.Use(use); }
        else if (action is GlobalAction.Pin or GlobalAction.FullScreen) (views.FirstOrDefault(v => v.HasPointer) ?? views[0]).Use(wanted ?? CaptureAction.Copy, all: wanted is null);
        else if (action == GlobalAction.Capture || wanted is not null)
        {
            if (session.Immediate == wanted) { session.Cancel(); return true; }
            session.SetMode(wanted);
        }
        return true;
    }

    /// <summary>What happens when the region is chosen; null shows the toolbar.</summary>
    public void SetMode(CaptureAction? mode)
    {
        Immediate = mode;
        foreach (var (_, view) in _overlays) view.ModeChanged();
    }

    /// <summary>Only one display holds a selection at a time.</summary>
    public void Claim(CaptureView owner)
    {
        foreach (var (window, view) in _overlays)
            if (view != owner) view.ClearSelection(); else window.ForceForeground();
    }

    public void Complete(CaptureResult result)
    {
        LastRegion = s_lastOn[result.Display.Handle] = result.Region;
        Close();
        Ui.Guard("capture", () => _completed(result));
    }

    public void Cancel()
    {
        if (_closed) return;
        Close();
        if (_previousWindow != 0) Win32.SetForegroundWindow(_previousWindow);
    }

    void Close()
    {
        if (_closed) return;
        _closed = true;
        if (s_current == this) s_current = null;
        foreach (var (window, view) in _overlays) { view.Dispose(); if (!window.IsClosed) window.Close(); }
        Services.Housekeeping.WorkEnded();
    }
}
