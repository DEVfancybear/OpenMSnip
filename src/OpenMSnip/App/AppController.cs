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
    TrayIcon? _tray;

    public PinManager Pins { get; } = new();
    /// <summary>Shortcuts that another program already owns, shown in the settings.</summary>
    public HashSet<GlobalAction> FailedHotKeys { get; } = [];
    static PlatformServices Platform => Application.Current!.Platform;

    public void Start()
    {
        RegisterHotKeys();
        CreateTray();
        if (FailedHotKeys.Count > 0)
            Toast.Show(L.T("Some shortcuts are used by another program: {0}", string.Join(", ", FailedHotKeys.Select(a => App.Config.HotKey(a)!.Value.Display))), ToastKind.Info, seconds: 5);
        StartServices();
    }

    partial void StartServices();
    partial void StopServices();

    // ---- shortcuts ----

    public void RegisterHotKeys()
    {
        UnregisterHotKeys();
        if (!App.Config.HotKeysEnabled) return;
        foreach (var action in Enum.GetValues<GlobalAction>())
        {
            if (App.Config.HotKey(action) is not { } combo) continue;
            var registration = Platform.HotKeys.Register(combo.Gesture, () => Ui.Guard("hotkey", () => Run(action)));
            if (registration is null) { FailedHotKeys.Add(action); Log.Warn("hotkey", $"{combo} for {action} is not available"); }
            else _hotKeys.Add(registration);
        }
    }

    /// <summary>Also used while the settings window records a new shortcut.</summary>
    public void UnregisterHotKeys()
    {
        foreach (var h in _hotKeys) h.Dispose();
        _hotKeys.Clear();
        FailedHotKeys.Clear();
    }

    // ---- tray ----

    static Bitmap TrayBitmap() => Pixels.Render(new PixelSize(32, 32), 1, dc => AppIcon.Draw(dc, 32));

    void CreateTray()
    {
        _tray = Platform.Tray.Create();
        if (_tray is null) { Log.Warn("tray", "The tray is not available"); return; }
        _tray.Icon = TrayBitmap();
        _tray.ToolTip = "OpenMSnip";
        _tray.Clicked += () => Ui.Guard("tray", () => Run(GlobalAction.Capture));
        RebuildMenu();
        _tray.IsVisible = true;
    }

    NativeMenuItem Item(string text, Action click, GlobalAction? shortcut = null)
    {
        // The combination is part of the label: the menu does not handle keys itself.
        if (shortcut is { } s && App.Config.HotKeysEnabled && App.Config.HotKey(s) is { } combo) text += "\t" + combo.Display;
        return new NativeMenuItem(text, () => Ui.After(120, click));
    }

    NativeMenuItem Command(GlobalAction action) => Item(action.Title(), () => Run(action), action);

    public void RebuildMenu()
    {
        if (_tray is null) return;
        var menu = new NativeMenu();
        void Add(params ReadOnlySpan<NativeMenuItem> items) { foreach (var i in items) menu.Items.Add(i); }
        Add(Item(L.T("Open OpenMSnip"), ShowHome), NativeMenuItem.Separator());
        Add(Command(GlobalAction.Capture), Command(GlobalAction.FullScreen), Command(GlobalAction.DelayedCapture), Command(GlobalAction.LongShot), Command(GlobalAction.Record), NativeMenuItem.Separator());
        Add(Command(GlobalAction.Ocr), Command(GlobalAction.Translate), Command(GlobalAction.TextTranslate), Command(GlobalAction.TranslateReplace), Item(GlobalAction.Latex.Title(), () => Run(GlobalAction.Latex), GlobalAction.Latex), NativeMenuItem.Separator());
        Add(Command(GlobalAction.Pin), Item(L.T("Show or hide pins"), () => Run(GlobalAction.TogglePins)), Item(L.T("Reopen last closed pin"), Pins.ReopenLast), Item(L.T("Turn off click through"), Pins.DisableClickThrough), Item(L.T("Close all pins"), () => Pins.CloseAll()), NativeMenuItem.Separator());
        AddToolItems(menu);
        Add(NativeMenuItem.Separator(), Item(L.T("Open screenshot folder"), OpenFolder), Item(L.T("Settings…"), ShowSettings), Item(L.T("Quit OpenMSnip"), Quit));
        _tray.Menu = menu;
    }

    partial void AddToolItems(NativeMenu menu);

    static void OpenFolder()
    {
        Directory.CreateDirectory(ImageActions.SaveFolder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { ImageActions.SaveFolder } })?.Dispose();
    }

    public void Quit()
    {
        Settings.SettingsView.CloseWindow();
        UnregisterHotKeys();
        StopServices();
        CaptureSession.CancelCurrent();
        Pins.Shutdown();
        App.Config.Save();
        if (_tray is not null) _tray.IsVisible = false;
        _tray?.Dispose();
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
        if (action == GlobalAction.Pin && LongShot.LongShotSession.Current is { } scrolling) { scrolling.Finish(LongShot.LongShotOutcome.Pin); return; }
        switch (action)
        {
            case GlobalAction.Capture: CaptureSession.Start(null, OnCaptured); break;
            case GlobalAction.Ocr: CaptureSession.Start(CaptureAction.Ocr, OnCaptured); break;
            case GlobalAction.Translate: CaptureSession.Start(CaptureAction.Translate, OnCaptured); break;
            case GlobalAction.Latex: CaptureSession.Start(CaptureAction.Latex, OnCaptured); break;
            case GlobalAction.LongShot: CaptureSession.Start(CaptureAction.LongShot, OnCaptured); break;
            case GlobalAction.Record: if (!StopRecording()) CaptureSession.Start(CaptureAction.Record, OnCaptured); break;
            case GlobalAction.FullScreen: CaptureFullScreen(); break;
            case GlobalAction.RepeatCapture: RepeatCapture(); break;
            case GlobalAction.DelayedCapture: Ui.Run("delay", DelayedCapture); break;
            case GlobalAction.Pin: Ui.Run("pin", async () => { if (!await Pins.PinClipboardAsync()) Toast.Show(L.T("The clipboard has nothing to pin"), ToastKind.Info); }); break;
            case GlobalAction.TogglePins: Pins.ToggleAll(); break;
            case GlobalAction.TextTranslate: TranslateSelection(replace: false); break;
            case GlobalAction.TranslateReplace: TranslateSelection(replace: true); break;
            case GlobalAction.ToggleShelf: ToggleShelf(); break;
        }
    }

    void CaptureFullScreen()
    {
        var display = Displays.UnderCursor();
        var shot = ScreenCapture.Capture(display.Bounds);
        Ui.Run("capture", () => DeliverAsync(new CaptureResult(CaptureAction.Copy, display, shot, new Rect(0, 0, display.LogicalSize.Width, display.LogicalSize.Height), [], new ExportOptions())));
    }

    void RepeatCapture()
    {
        if (CaptureSession.LastRegion is not { } region) { Run(GlobalAction.Capture); return; }
        var display = Displays.At(region.X + region.Width / 2, region.Y + region.Height / 2);
        var shot = ScreenCapture.Capture(display.Bounds);
        Ui.Run("capture", () => DeliverAsync(new CaptureResult(CaptureAction.Copy, display, shot, display.ToLocal(region), [], new ExportOptions()), unseen: true));
    }

    async Task DelayedCapture()
    {
        for (int i = 3; i > 0; i--) { Toast.Show(L.T("Capturing in {0}…", i), ToastKind.Busy); await Task.Delay(1000); }
        Toast.Close();
        await Task.Delay(80);
        Run(GlobalAction.Capture);
    }

    internal void OnCaptured(CaptureResult result) => Ui.Run("capture", () => DeliverAsync(result));

    /// <param name="unseen">The user did not see on the screen what was taken.</param>
    async Task DeliverAsync(CaptureResult r, bool unseen = false)
    {
        // Let the overlay leave the screen before a feature reads live pixels again.
        if (r.Action is CaptureAction.LongShot or CaptureAction.Record) await Task.Delay(120);
        switch (r.Action)
        {
            case CaptureAction.LongShot: StartLongShot(r.Display, r.Region); return;
            case CaptureAction.Record: StartRecording(r.Display, r.Region); return;
            case CaptureAction.Ocr: RecognizeText(r.RenderPlain(), r.Alternate); return;
            case CaptureAction.Latex: RecognizeLatex(r.RenderPlain()); return;
            case CaptureAction.Translate: TranslateImage(r.RenderPlain(), r.Alternate ? null : r.Region); return;
        }
        float scale = r.Display.Scale;
        var image = await Task.Run(r.Render);
        if (App.Config.ExportAt1x && scale > 1.01f && r.Action != CaptureAction.Pin)
            image = await Task.Run(() => image.Resize((int)(image.Width / scale), (int)(image.Height / scale)));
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
                bool plain = r.Options.Backdrop == BackdropStyle.None;
                Pins.Pin(image, scale, plain ? r.Region : null);
                break;
            case CaptureAction.Shelf: AddToShelf(image); break;
        }
        OnImageProduced(image, r, path, unseen);
    }
}
