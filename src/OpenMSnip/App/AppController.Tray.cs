using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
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

    static Bitmap TrayBitmap(bool recording) => Pixels.Render(new PixelSize(32, 32), 1, dc =>
    {
        AppIcon.Draw(dc, 32);
        if (!recording) return;
        dc.FillCircle(new Point(23, 23), 9, Color.White);
        dc.FillCircle(new Point(23, 23), 7, Color.Parse("#ef4444"));
    });

    internal void CreateTray()
    {
        if (!Platform.Tray.IsSupported) { Log.Warn("tray", "The tray is not available"); return; }
        _tray = Platform.Tray.Create();
        _tray.Clicked += () => Ui.Guard("tray", TrayClicked);
        ShowStage();
        _tray.IsVisible = true;
        Pins.Changed += RebuildMenu;
        Updater.Changed += RebuildMenu;
        DelayedCapture.Changed += RebuildMenu;
        RecordingSession.Changed += FollowRecording;
        ClipEditor.Changed += FollowRecording;
        Shelf.Library.History.Changed += HistoryChanged;
    }

    void HistoryChanged() => Ui.Post(RebuildMenu);

    internal void RemoveTray()
    {
        Pins.Changed -= RebuildMenu;
        Updater.Changed -= RebuildMenu;
        DelayedCapture.Changed -= RebuildMenu;
        RecordingSession.Changed -= FollowRecording;
        ClipEditor.Changed -= FollowRecording;
        Shelf.Library.History.Changed -= HistoryChanged;
        if (_tray is not null) _tray.IsVisible = false;
        _tray?.Dispose();
        _tray = null;
    }

    void TrayClicked()
    {
        // The second click of a double click would close what the first one opened.
        long now = Environment.TickCount64, before = _trayClicked;
        _trayClicked = now;
        if (now - before < 500) return;
        if (Stage == RecordingStage.Recording) { StopRecording(); return; }
        if (Keys().Has(KeyModifiers.Alt)) { Run(GlobalAction.ToggleShelf); return; }
        switch (App.Config.TrayClick)
        {
            case TrayClick.Capture: Run(GlobalAction.Capture); break;
            case TrayClick.Window: ShowHome(); break;
            case TrayClick.Shelf: Run(GlobalAction.ToggleShelf); break;
            case TrayClick.Menu: break; // the platform opens it
        }
    }

    void FollowRecording() { if (Stage != _stage) ShowStage(); }

    void ShowStage()
    {
        _stage = Stage;
        if (_tray is null) return;
        bool recording = _stage == RecordingStage.Recording;
        _tray.Icon = TrayBitmap(recording);
        _tray.ToolTip = recording ? L.T("OpenMSnip is recording. Click to finish.") : "OpenMSnip";
        RebuildMenu();
    }

    /// <summary>Keys that are held during a click on the tray or its menu, which do not tell it themselves. Replaced by tests.</summary>
    internal static Func<KeyModifiers> Keys = () =>
    {
        static KeyModifiers Held(int vk, KeyModifiers m) => Win32.GetAsyncKeyState(vk) < 0 ? m : KeyModifiers.None;
        return Held(InputSimulator.Control, KeyModifiers.Control) | Held(InputSimulator.Shift, KeyModifiers.Shift) | Held(InputSimulator.Alt, KeyModifiers.Alt);
    };

    NativeMenuItem Item(string text, Action click, GlobalAction? shortcut = null)
    {
        // The combination is part of the label: the menu does not handle keys itself.
        if (shortcut is { } s && App.Config.HotKeysEnabled && App.Config.HotKey(s) is { } combo) text += "\t" + combo.Display;
        return new NativeMenuItem(text.Replace("&", "&&"), () => Ui.After(120, click));
    }

    NativeMenuItem Command(GlobalAction action) => Item(action.Title(), () => Run(action), action);

    static NativeMenuItem Submenu(string text, params ReadOnlySpan<NativeMenuItem> items)
    {
        var menu = new NativeMenu();
        foreach (var i in items) menu.Items.Add(i);
        return new NativeMenuItem(text) { Submenu = menu };
    }

    public void RebuildMenu()
    {
        if (_tray is null) return;
        var menu = new NativeMenu();
        void Add(params ReadOnlySpan<NativeMenuItem> items) { foreach (var i in items) menu.Items.Add(i); menu.Items.Add(NativeMenuItem.Separator()); }

        switch (_stage)
        {
            case RecordingStage.Recording: Add(Item(L.T("Finish the recording"), () => StopRecording(), GlobalAction.Record), Item(L.T("Finish and copy the recording"), () => RecordingSession.Current?.Finish(RecordingTarget.Copy)), Item(L.T("Discard the recording"), RecordingSession.CancelCurrent)); break;
            case RecordingStage.Prepared: Add(Item(L.T("Cancel the recording"), RecordingSession.CancelCurrent)); break;
            case RecordingStage.Editing: Add(Item(L.T("Back to the finished recording"), ClipEditor.BringBack)); break;
            case RecordingStage.None: break;
        }
        if (RecordingRecovery.HasAny) Add(Item(L.T("Open the unfinished recording"), () => RecordingRecovery.Open(RebuildMenu)));
        if (UpdateItem() is { } update) Add(update);
        Add(Item(L.T("Open OpenMSnip"), ShowHome));
        Add([Command(GlobalAction.Capture), Command(GlobalAction.FullScreen), .. App.Config.FullScreenOutput == FullScreenOutput.Save ? Array.Empty<NativeMenuItem>() : [Item(L.T("Save the full screen as a file"), () => CaptureFullScreen(FullScreenOutput.Save))],
            DelayMenu(), Command(GlobalAction.RepeatCapture), Command(GlobalAction.LongShot), Command(GlobalAction.Record)]);
        Add(Command(GlobalAction.Ocr), Command(GlobalAction.Translate), Command(GlobalAction.TextTranslate), Command(GlobalAction.TranslateReplace), Command(GlobalAction.Latex));
        Add([Command(GlobalAction.Pin), Command(GlobalAction.ToggleShelf), RecentMenu(), Command(GlobalAction.History), Command(GlobalAction.Collage), .. PinItems()]);
        Add(Item(L.T("Open screenshot folder"), OpenFolder), Item(L.T("Quick tips"), Settings.TipsView.Show), Item(L.T("Settings…"), ShowSettings), Item(L.T("Quit OpenMSnip"), Quit));
        menu.Items.RemoveAt(menu.Items.Count - 1);
        _tray.ClickBehavior = App.Config.TrayClick == TrayClick.Menu && _stage != RecordingStage.Recording ? TrayIconClickBehavior.ClickOpensMenu : TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu;
        _tray.Menu = menu;
    }

    NativeMenuItem? UpdateItem() => Updater.State switch
    {
        UpdateState.Available a => Item(L.T("Update to version {0}…", a.Offer.Version), ShowUpdate),
        UpdateState.Downloading d => Item(L.T("Downloading the update: {0} %", d.Percent), ShowUpdate),
        UpdateState.Ready => Item(L.T("Restart and install the update"), Updater.Restart),
        UpdateState.Idle or UpdateState.Checking or UpdateState.Current or UpdateState.NoRelease or UpdateState.Failed => null,
    };

    static void ShowUpdate() => Settings.SettingsView.Show(Settings.SettingsPage.About);

    NativeMenuItem DelayMenu() => DelayedCapture.IsRunning ? Item(L.T("Cancel the delayed screenshot"), () => DelayedCapture.Cancel()) : Submenu(GlobalAction.DelayedCapture.Title(),
        [.. AppConfig.Delays.Append(App.Config.DelaySeconds).Distinct().Order().Select(s => Item(L.T("After {0} seconds", s), () => StartDelayed(s), s == App.Config.DelaySeconds ? GlobalAction.DelayedCapture : null))]);

    IEnumerable<NativeMenuItem> PinItems()
    {
        if (Pins.Count > 0) yield return Item(Pins.Hidden ? L.T("Show all pins ({0})", Pins.Count) : L.T("Hide all pins ({0})", Pins.Count), Pins.ToggleAll, GlobalAction.TogglePins);
        if (Pins.ClickThroughCount is > 0 and var through) yield return Item(L.T("Turn off click through ({0})", through), Pins.DisableClickThrough);
        if (Pins.CanReopen) yield return Item(L.T("Reopen last closed pin"), Pins.ReopenLast);
        if (Pins.Count > 0) yield return Item(L.T("Close all pins ({0})", Pins.Count), () => Pins.CloseAll());
    }

    static void OpenFolder() => ImageActions.OpenFolder(ImageActions.SaveFolder);
}
