using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pins;
using OpenMSnip.Services;

namespace OpenMSnip;

/// <summary>Owns the tray icon and global shortcuts and routes every command to its feature.</summary>
public sealed partial class AppController(Action shutdown)
{
    readonly List<IDisposable> _hotKeys = [];

    public PinManager Pins { get; } = new();
    /// <summary>Shortcuts that another program already owns, shown in the settings.</summary>
    public HashSet<GlobalAction> FailedHotKeys { get; } = [];
    readonly Dictionary<GlobalAction, KeyCombo?> _suggestions = [];
    static PlatformServices Platform => Application.Current!.Platform;

    public void Start()
    {
        RegisterHotKeys();
        CreateTray();
        if (FailedHotKeys.Count > 0)
            Toast.Show(L.T("Some shortcuts are used by another program: {0}", string.Join(", ", FailedHotKeys.Select(a => App.Config.HotKey(a)!.Value.Display))), ToastKind.Info, seconds: 8, actions: new ToastAction(L.T("Shortcuts"), () => Settings.SettingsView.Show(Settings.SettingsPage.Shortcuts)));
        StartServices();
    }

    partial void StartServices();
    partial void StopServices();

    // ---- shortcuts ----

    public void RegisterHotKeys()
    {
        UnregisterHotKeys();
        if (!App.Config.HotKeysEnabled) return;
        List<KeyCombo> twice = [];
        foreach (var action in Enum.GetValues<GlobalAction>())
        {
            if (App.Config.HotKey(action) is not { } combo) continue;
            if (combo.Twice) { twice.Add(combo); continue; }
            var registration = Platform.HotKeys.Register(combo.Gesture, () => Ui.Guard("hotkey", () => Run(action)));
            if (registration is null) { FailedHotKeys.Add(action); Log.Warn("hotkey", $"{combo} for {action} is not available"); }
            else _hotKeys.Add(registration);
        }
        if (twice.Count > 0) _hotKeys.Add(new DoubleTapWatcher(twice, RunShortcut));
    }

    void RunShortcut(KeyCombo combo)
    {
        foreach (var action in Enum.GetValues<GlobalAction>()) if (App.Config.HotKey(action) == combo) { Ui.Guard("hotkey", () => Run(action)); return; }
    }

    /// <summary>A free shortcut near the default ones, for an action whose own one is taken.</summary>
    public KeyCombo? Suggestion(GlobalAction action)
    {
        if (!_suggestions.TryGetValue(action, out var found))
            _suggestions[action] = found = ShortcutAdvice.Suggest(App.Config, combo =>
            {
                if (_suggestions.Values.Any(s => s is { } other && other.SameKeys(combo))) return false;
                using var test = Platform.HotKeys.Register(combo.Gesture, () => { });
                return test is not null;
            });
        return found;
    }

    /// <summary>Gives every action whose shortcut is taken a free one.</summary>
    public void ReplaceTakenHotKeys()
    {
        foreach (var action in FailedHotKeys.ToList()) if (Suggestion(action) is { } free) App.Config.SetHotKey(action, free);
        RegisterHotKeys();
    }

    /// <summary>Also used while the settings window records a new shortcut.</summary>
    public void UnregisterHotKeys()
    {
        foreach (var h in _hotKeys) h.Dispose();
        _hotKeys.Clear();
        FailedHotKeys.Clear();
        _suggestions.Clear();
    }

    public void Quit()
    {
        MainBar.CloseWindow();
        Settings.SettingsView.CloseWindow();
        UnregisterHotKeys();
        StopServices();
        DelayedCapture.Cancel(tell: false);
        CaptureSession.CancelCurrent();
        Pins.Shutdown();
        App.Config.Save();
        RemoveTray();
        Log.Info("app", "Quit");
        shutdown();
    }

    // ---- commands ----

    /// <summary>Set by tests, which then only learn what would have been started.</summary>
    internal static Action<GlobalAction>? Started;

    public void Run(GlobalAction action)
    {
        if (Started is { } started) { started(action); return; }
        if (CaptureSession.Handle(action)) return;
        // Another capture by hand takes the place of the one that is still being counted down.
        if (action is GlobalAction.Capture or GlobalAction.Ocr or GlobalAction.SilentOcr or GlobalAction.Translate or GlobalAction.Latex or GlobalAction.LongShot or GlobalAction.Record or GlobalAction.FullScreen or GlobalAction.RepeatCapture) DelayedCapture.Cancel(tell: false);
        if (action == GlobalAction.Pin && LongShot.LongShotSession.Current is { } scrolling) { scrolling.Finish(LongShot.LongShotOutcome.Pin); return; }
        switch (action)
        {
            case GlobalAction.Capture: CaptureSession.Start(null, OnCaptured); break;
            case GlobalAction.Ocr: CaptureSession.Start(CaptureAction.Ocr, OnCaptured); break;
            case GlobalAction.Translate: CaptureSession.Start(CaptureAction.Translate, OnCaptured); break;
            case GlobalAction.Latex: CaptureSession.Start(CaptureAction.Latex, OnCaptured); break;
            case GlobalAction.LongShot: CaptureSession.Start(CaptureAction.LongShot, OnCaptured); break;
            case GlobalAction.Record: if (!StopRecording()) CaptureSession.Start(CaptureAction.Record, OnCaptured); break;
            case GlobalAction.FullScreen: CaptureFullScreen(App.Config.FullScreenOutput); break;
            case GlobalAction.RepeatCapture: RepeatCapture(); break;
            case GlobalAction.DelayedCapture: StartDelayed(App.Config.DelaySeconds); break;
            case GlobalAction.Pin: Ui.Run("pin", async () => { if (!await Pins.PinClipboardAsync()) Toast.Show(L.T("There is nothing to pin. Copy a picture, a picture file or a text first"), ToastKind.Info); }); break;
            case GlobalAction.TogglePins: Pins.ToggleAll(); break;
            case GlobalAction.TextTranslate: TranslateSelection(replace: false); break;
            case GlobalAction.TranslateReplace: TranslateSelection(replace: true); break;
            case GlobalAction.ToggleShelf: ToggleShelf(); break;
            case GlobalAction.SilentOcr: CaptureSession.Start(CaptureAction.Ocr, r => CopyRecognized(r.RenderPlain())); break;
            case GlobalAction.History: Shelf.HistoryView.Show(); break;
            case GlobalAction.Collage: Shelf.CollageView.Show([]); break;
        }
    }

    /// <summary>A display without the toolbar and the other windows that are no part of pictures.</summary>
    static Bitmap Read(Display display) { using var unseen = Unseen.ForPicture(); return ScreenCapture.Capture(display.Bounds); }

    /// <summary>The whole display under the pointer.</summary>
    public void CaptureFullScreen(FullScreenOutput output)
    {
        var display = Displays.UnderCursor();
        var shot = Read(display);
        DeliverFullScreen(new CaptureResult(output == FullScreenOutput.Save ? CaptureAction.QuickSave : CaptureAction.Copy, display, shot, new Rect(0, 0, display.LogicalSize.Width, display.LogicalSize.Height), [], new ExportOptions()), output);
    }

    internal void DeliverFullScreen(CaptureResult r, FullScreenOutput output) => Ui.Run("capture", async () =>
    {
        if (output != FullScreenOutput.CopyAndSave) { await DeliverAsync(r, unseen: true); return; }
        var image = await FinishedAsync(r);
        bool copied = await ImageActions.CopyImageAsync(image);
        var path = await ImageActions.QuickSaveAsync(image);
        if (copied && path is not null) Toast.Show(L.T("Copied, and saved as {0}", Path.GetFileName(path)));
        OnImageProduced(image, r, path, unseen: true);
    });

    void RepeatCapture()
    {
        if (CaptureSession.LastRegion is not { } region) { Run(GlobalAction.Capture); return; }
        var display = Displays.At(region.X + region.Width / 2, region.Y + region.Height / 2);
        var shot = Read(display);
        Ui.Run("capture", () => DeliverAsync(new CaptureResult(CaptureAction.Copy, display, shot, display.ToLocal(region), [], new ExportOptions()), unseen: true));
    }

    /// <summary>Counts down first. The same command again calls it off.</summary>
    public void StartDelayed(int seconds) => DelayedCapture.Toggle(seconds, () => { if (!CaptureSession.IsActive) Run(GlobalAction.Capture); });

    internal void OnCaptured(CaptureResult result) => Ui.Run("capture", () => DeliverAsync(result));

    /// <summary>The picture with its marks, in the size that the settings ask for.</summary>
    static Task<Bitmap> FinishedAsync(CaptureResult r)
    {
        bool unscaled = App.Config.ExportAt1x && r.Action != CaptureAction.Pin;
        return Task.Run(() => unscaled ? r.RenderUnscaled() : r.Render());
    }

    /// <param name="unseen">The user did not see on the screen what was taken.</param>
    async Task DeliverAsync(CaptureResult r, bool unseen = false)
    {
        // Let the overlay leave the screen before a feature reads live pixels again.
        if (r.Action is CaptureAction.LongShot or CaptureAction.Record) await Task.Delay(120);
        switch (r.Action)
        {
            case CaptureAction.LongShot: StartLongShot(r.Display, r.Region); return;
            case CaptureAction.Record: StartRecording(r.Display, r.Region); return;
            case CaptureAction.Ocr: RecognizeText(r.RenderPlain(), r.Alternate, new Size(r.Display.Bounds.Width, r.Display.Bounds.Height), r.Display.Scale); return;
            case CaptureAction.Latex: RecognizeLatex(r.RenderPlain()); return;
            case CaptureAction.Translate: TranslateImage(r.RenderPlain(), null); return;
        }
        float scale = r.Display.Scale;
        var image = await FinishedAsync(r);
        string? path = null;
        switch (r.Action)
        {
            case CaptureAction.Copy: await ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height)); break;
            case CaptureAction.CopyPath:
                path = await ImageActions.QuickSaveAsync(image);
                if (path is not null) await ImageActions.CopyImageAsync(image, L.T("Saved. The picture and its path are on the clipboard"), path);
                break;
            case CaptureAction.QuickSave: path = await ImageActions.QuickSaveAsync(image, r.Folder); break;
            case CaptureAction.SaveAs: path = await ImageActions.SaveAsAsync(image); break;
            case CaptureAction.Pin:
                Pins.Pin(image, scale, r.Place);
                break;
            case CaptureAction.Shelf: AddToShelf(image); break;
        }
        OnImageProduced(image, r, path, unseen);
    }
}
