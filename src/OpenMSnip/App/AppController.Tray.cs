using AwAUI.Platform;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using OpenMSnip.Services;

namespace OpenMSnip;

/// <summary>The icon next to the clock and its menu.</summary>
public sealed partial class AppController
{
    TrayIcon? _tray;
    RecordingStage _stage;
    long _trayClicked;

    /// <summary>What the tray knows about a recording.</summary>
    enum RecordingStage { None, Prepared, Recording, Editing }

    static RecordingStage Stage => RecordingSession.Current?.State switch
    {
        null => ClipEditor.IsOpen ? RecordingStage.Editing : RecordingStage.None,
        RecordingState.Ready or RecordingState.Countdown => RecordingStage.Prepared,
        _ => RecordingStage.Recording,
    };

    internal void CreateTray()
    {
        if (!Platform.Tray.IsSupported) { Log.Warn("tray", "The tray is not available"); return; }
        _tray = Platform.Tray.Create();
        // The library could only show a menu of Windows, so it gets none and the right button is noticed here.
        TrayWindow.Follow(() => Ui.Post(ShowTrayMenu));
        _tray.Clicked += () => Ui.Guard("tray", TrayClicked);
        ShowStage();
        _tray.IsVisible = true;
        RecordingSession.Changed += FollowRecording;
        ClipEditor.Changed += FollowRecording;
    }

    internal void RemoveTray()
    {
        RecordingSession.Changed -= FollowRecording;
        ClipEditor.Changed -= FollowRecording;
        if (_tray is not null) _tray.IsVisible = false;
        _tray?.Dispose();
        _tray = null;
    }

    void TrayClicked()
    {
        bool recording = Stage == RecordingStage.Recording, shelf = Keys().Has(KeyModifiers.Alt);
        // A second click opens the menu again that its press has closed.
        if (!recording && !shelf && App.Config.TrayClick == TrayClick.Menu) { ShowTrayMenu(); return; }
        // The second click of a double click would close what the first one opened.
        long now = Environment.TickCount64, before = _trayClicked;
        _trayClicked = now;
        if (now - before < 500) return;
        if (recording) { StopRecording(); return; }
        if (shelf) { Run(GlobalAction.ToggleShelf); return; }
        switch (App.Config.TrayClick)
        {
            case TrayClick.Capture: Run(GlobalAction.Capture); break;
            case TrayClick.Window: ShowHome(); break;
            case TrayClick.Shelf: Run(GlobalAction.ToggleShelf); break;
            case TrayClick.Menu: break; // see above
        }
    }

    void FollowRecording() { if (Stage != _stage) ShowStage(); }

    void ShowStage()
    {
        _stage = Stage;
        if (_tray is null) return;
        bool recording = _stage == RecordingStage.Recording;
        _tray.Icon = AppIcon.Tray(recording);
        _tray.ToolTip = recording ? L.T("OpenMSnip is recording. Click to finish.") : "OpenMSnip";
    }

    /// <summary>Keys that are held during a click on the tray or its menu, which do not tell it themselves. Replaced by tests.</summary>
    internal static Func<KeyModifiers> Keys = () =>
    {
        static KeyModifiers Held(int vk, KeyModifiers m) => Win32.GetAsyncKeyState(vk) < 0 ? m : KeyModifiers.None;
        return Held(InputSimulator.Control, KeyModifiers.Control) | Held(InputSimulator.Shift, KeyModifiers.Shift) | Held(InputSimulator.Alt, KeyModifiers.Alt);
    };

    // ---- menu ----

    internal void ShowTrayMenu()
    {
        Updater.LookQuietly();
        TrayMenu().Show(null);
    }

    /// <summary>The shortcut as the end of a menu entry, or nothing when there is none.</summary>
    internal static string KeyOf(GlobalAction action) => App.Config.HotKeysEnabled && App.Config.HotKey(action) is { } key ? "\t" + key.Display : "";

    static string IconOf(GlobalAction action) => action switch
    {
        GlobalAction.Capture => "camera", GlobalAction.FullScreen => "fullscreen", GlobalAction.DelayedCapture => "timer", GlobalAction.RepeatCapture => "retry", GlobalAction.LongShot => "longshot", GlobalAction.Record => "video",
        GlobalAction.Ocr or GlobalAction.SilentOcr => "ocr", GlobalAction.Translate => "translate", GlobalAction.TextTranslate => "text", GlobalAction.TranslateReplace => "swap", GlobalAction.Latex => "formula",
        GlobalAction.Pin => "pin", GlobalAction.TogglePins => "eye", GlobalAction.ToggleShelf => "shelf", GlobalAction.History => "history", GlobalAction.Collage => "collage", _ => "",
    };

    /// <summary>The window of the menu has to be gone from the screen before a command begins.</summary>
    static void Add(PopupMenu menu, string icon, string text, Action run, GlobalAction? shortcut = null) => menu.Add(shortcut is { } s ? text + KeyOf(s) : text, () => Ui.After(120, run), icon: icon);

    /// <summary>The menu as things stand at this moment.</summary>
    internal PopupMenu TrayMenu()
    {
        var menu = new PopupMenu();
        void Item(string icon, string text, Action run, GlobalAction? shortcut = null) => Add(menu, icon, text, run, shortcut);
        void Commands(params ReadOnlySpan<GlobalAction> actions) { foreach (var a in actions) Item(IconOf(a), a.Title(), () => Run(a), a); }

        switch (Stage)
        {
            case RecordingStage.Recording:
                Item("stop", L.T("Finish the recording"), () => StopRecording(), GlobalAction.Record);
                Item("copy", L.T("Finish and copy the recording"), () => RecordingSession.Current?.Finish(RecordingTarget.Copy));
                Item("trash", L.T("Discard the recording"), RecordingSession.CancelCurrent);
                menu.Separator();
                break;
            case RecordingStage.Prepared: Item("close", L.T("Cancel the recording"), RecordingSession.CancelCurrent); menu.Separator(); break;
            case RecordingStage.Editing: Item("video", L.T("Back to the finished recording"), ClipEditor.BringBack); menu.Separator(); break;
            case RecordingStage.None: break;
        }
        if (RecordingRecovery.HasAny) { Item("video", L.T("Open the unfinished recording"), RecordingRecovery.Open); menu.Separator(); }
        AddUpdate(menu);
        Item("home", L.T("Open the toolbar"), ShowHome);
        menu.Separator();
        Commands(GlobalAction.Capture, GlobalAction.FullScreen);
        if (App.Config.FullScreenOutput != FullScreenOutput.Save) Item("save", L.T("Save the full screen as a file"), () => CaptureFullScreen(FullScreenOutput.Save));
        AddDelays(menu);
        Commands(GlobalAction.RepeatCapture, GlobalAction.LongShot, GlobalAction.Record);
        menu.Separator();
        Commands(GlobalAction.Ocr, GlobalAction.Translate, GlobalAction.TextTranslate, GlobalAction.TranslateReplace, GlobalAction.Latex);
        menu.Separator();
        Commands(GlobalAction.Pin, GlobalAction.ToggleShelf);
        AddRecent(menu);
        Commands(GlobalAction.History, GlobalAction.Collage);
        AddPins(menu);
        menu.Separator();
        Item("folder", L.T("Open screenshot folder"), OpenFolder);
        Item("bulb", L.T("Quick tips"), Settings.TipsView.Show);
        Item("settings", L.T("Settings…"), ShowSettings);
        Item("close", L.T("Quit OpenMSnip"), Quit);
        return menu;
    }

    static void AddUpdate(PopupMenu menu)
    {
        static void ShowUpdate() => Settings.SettingsView.Show(Settings.SettingsPage.About);
        switch (Updater.State)
        {
            case UpdateState.Available a: Add(menu, "sparkle", L.T("Update to version {0}…", a.Offer.Version), ShowUpdate); menu.Separator(); break;
            case UpdateState.Downloading d: Add(menu, "sparkle", L.T("Downloading the update: {0} %", d.Percent), ShowUpdate); menu.Separator(); break;
            case UpdateState.Ready: Add(menu, "sparkle", L.T("Restart and install the update"), Updater.Restart); menu.Separator(); break;
            case UpdateState.Idle or UpdateState.Checking or UpdateState.Current or UpdateState.NoRelease or UpdateState.Failed: break;
        }
    }

    void AddDelays(PopupMenu menu)
    {
        string icon = IconOf(GlobalAction.DelayedCapture);
        if (DelayedCapture.IsRunning) { Add(menu, icon, L.T("Cancel the delayed screenshot"), () => DelayedCapture.Cancel()); return; }
        var delays = new PopupMenu();
        foreach (int s in AppConfig.Delays.Append(App.Config.DelaySeconds).Distinct().Order()) Add(delays, icon, L.T("After {0} seconds", s), () => StartDelayed(s), s == App.Config.DelaySeconds ? GlobalAction.DelayedCapture : null);
        menu.Submenu(GlobalAction.DelayedCapture.Title(), delays, icon);
    }

    void AddPins(PopupMenu menu)
    {
        if (Pins.Count > 0) Add(menu, IconOf(GlobalAction.TogglePins), Pins.Hidden ? L.T("Show all pins ({0})", Pins.Count) : L.T("Hide all pins ({0})", Pins.Count), Pins.ToggleAll, GlobalAction.TogglePins);
        if (Pins.ClickThroughCount is > 0 and var through) Add(menu, "cursor", L.T("Turn off click through ({0})", through), Pins.DisableClickThrough);
        if (Pins.CanReopen) Add(menu, "undo", L.T("Reopen last closed pin"), Pins.ReopenLast);
        if (Pins.Count > 0) Add(menu, "minus", L.T("Close all pins ({0})", Pins.Count), () => Pins.CloseAll());
    }

    internal static void OpenFolder() => ImageActions.OpenFolder(ImageActions.SaveFolder);
}
