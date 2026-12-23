using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of settings, shortcuts, the tray and the command line.</summary>
public static partial class UiTests
{
    // ---- helpers ----

    static HeadlessTrayIcon s_tray = null!;

    static string Label(NativeMenuItem i) => i.Text.Replace("&&", "&").Split('\t')[0];

    /// <summary>Finds an item of the tray menu by the start of its texts, submenus separated by '/'.</summary>
    static NativeMenuItem? Entry(string path)
    {
        var menu = s_tray.Menu;
        NativeMenuItem? found = null;
        foreach (var part in path.Split('/')) { found = menu?.Items.FirstOrDefault(i => !i.IsSeparator && Label(i).StartsWith(part, StringComparison.Ordinal)); menu = found?.Submenu; }
        return found;
    }

    static async Task Choose(string path)
    {
        var item = Entry(path);
        True(item is not null, $"the tray has no \"{path}\": {string.Join(" | ", s_tray.Menu!.Items.Where(i => !i.IsSeparator).Select(Label))}");
        item!.RaiseClick();
        await Frames(220);
    }

    /// <summary>A tray icon for one test, with the history and the settings it had before put back afterwards.</summary>
    static async Task WithTray(Func<Task> body)
    {
        var keys = AppController.Keys;
        App.Controller.CreateTray();
        s_tray = s_platform.TrayIcons.Icons[^1];
        try { await body(); }
        finally
        {
            (AppController.Keys, AppController.Started) = (keys, null);
            DelayedCapture.Cancel(tell: false);
            App.Controller.RemoveTray();
            CloseAll();
        }
    }

    static async Task<bool> Refused(Func<Task> action) { try { await action(); return false; } catch (NotSupportedException) { return true; } }

    sealed class Ended(Action end) : IDisposable { public void Dispose() => end(); }

    static HeadlessWindow? Countdown => s_platform.Windows.LastOrDefault(w => !w.IsClosed && Has(w, "Freeze now"));

    static async Task ShellScenarios()
    {
        await TestAsync("ui shell: a window opens again in the size it was closed with", async () =>
        {
            App.Config.WindowSizes.Clear();
            var w = await Opened(() => SettingsView.Show(SettingsPage.General)); var first = w.ClientSize; CloseAll();
            Equal(0, App.Config.WindowSizes.Count, "a size that nobody changed is not kept");
            w = await Opened(() => SettingsView.Show(SettingsPage.General)); w.Resize(new Size(first.Width + 90, first.Height - 60), 1); await Frames(); CloseAll();
            w = await Opened(() => SettingsView.Show(SettingsPage.General)); Equal(new Size(first.Width + 90, first.Height - 60), w.ClientSize); CloseAll();
            // A damaged or foreign file cannot make a window unusable.
            App.Config.WindowSizes["settings"] = AppConfig.Parse("""{"windowSizes":{"settings":{"width":-5,"height":1e9}}}""").WindowSizes["settings"];
            w = await Opened(() => SettingsView.Show(SettingsPage.General)); True(w.ClientSize is { Width: >= 720, Height: >= 460 and < 2000 }, w.ClientSize.ToString()); CloseAll();
            App.Config.WindowSizes.Clear();
        });
        await TestAsync("ui shell: a delayed capture counts down, can be moved, started at once and called off", async () =>
        {
            var run = new List<GlobalAction>();
            var cursor = DelayedCapture.Cursor;
            AppController.Started = a => { if (a == GlobalAction.DelayedCapture) App.Controller.StartDelayed(App.Config.DelaySeconds); else run.Add(a); };
            var escape = new GlobalHotKeyGesture(PhysicalKey.Escape, KeyModifiers.None);
            try
            {
                App.Controller.Run(GlobalAction.DelayedCapture); await Frames(300);
                var w = Countdown!; Save(w, "delay"); True(w.ClientSize.Width < 420, "a small bar");
                // Dragged by its text.
                var at = DelayedCapture.Place!.Value;
                DelayedCapture.Cursor = () => new POINT { X = 500, Y = 100 }; Pointer(w, RawPointerEventType.Down, new Point(90, 30), PointerButtons.Left, PointerButtons.Left);
                DelayedCapture.Cursor = () => new POINT { X = 460, Y = 190 }; Pointer(w, RawPointerEventType.Move, new Point(95, 32), PointerButtons.None, PointerButtons.Left);
                Pointer(w, RawPointerEventType.Up, new Point(95, 32), PointerButtons.Left); await Frames();
                Equal(new PixelRect(at.X - 40, at.Y + 90, at.Width, at.Height), DelayedCapture.Place!.Value); True(DelayedCapture.IsRunning);
                await Push(w, "Freeze now"); True(!DelayedCapture.IsRunning && w.IsClosed); await Frames(150); Equal(GlobalAction.Capture, run.Single()); run.Clear();
                // The second press ends the first countdown and starts none.
                App.Controller.Run(GlobalAction.DelayedCapture); await Frames(); App.Controller.Run(GlobalAction.DelayedCapture); await Frames(); True(!DelayedCapture.IsRunning && Countdown is null);
                App.Controller.Run(GlobalAction.DelayedCapture); await Frames(); True(s_platform.GlobalHotKeys.Trigger(escape), "Esc works without the focus"); await Frames(); True(!DelayedCapture.IsRunning);
                True(!s_platform.GlobalHotKeys.RegisteredGestures.Contains(escape), "Esc belongs to the other programs again");
                App.Controller.Run(GlobalAction.DelayedCapture); await Frames(); await Click(Countdown!, new Point(90, 30), PointerButtons.Right); True(!DelayedCapture.IsRunning, "a right click cancels");
                App.Controller.Run(GlobalAction.DelayedCapture); await Frames(); await Push(Countdown!, "Cancel"); True(!DelayedCapture.IsRunning, "the button cancels");
                await Frames(200); Equal(0, run.Count);
                App.Controller.StartDelayed(1); await WaitFor(() => run.Count > 0, "the end of the countdown", 4); Equal(GlobalAction.Capture, run.Single()); True(!DelayedCapture.IsRunning);
            }
            finally { DelayedCapture.Cancel(tell: false); (DelayedCapture.Cursor, AppController.Started) = (cursor, null); CloseAll(); }
        });
        await TestAsync("ui shell: the home page offers other delays and saves the whole screen with Alt", async () =>
        {
            var run = new List<GlobalAction>();
            AppController.Started = run.Add;
            try
            {
                App.Config.DelaySeconds = 5;
                var w = await Opened(() => SettingsView.Show(SettingsPage.Home)); Save(w, "home-shell");
                True(Has(w, "Capture in 5 seconds") && Has(w, "Capture in 3 seconds") && Has(w, "Capture in 10 seconds"));
                await Push(w, "Capture in 10 seconds"); await WaitFor(() => DelayedCapture.IsRunning, "the countdown", 3); DelayedCapture.Cancel(tell: false);
                Equal(0, run.Count, "the chip is not the tile");
            }
            finally { App.Config.DelaySeconds = 3; AppController.Started = null; DelayedCapture.Cancel(tell: false); CloseAll(); }
        });
        await TestAsync("ui shell: the whole screen is copied, saved or both", () => WithSaveFolder(async folder =>
        {
            var shot = new CaptureResult(CaptureAction.Copy, new Display(1, "test", new PixelRect(0, 0, 320, 200), new PixelRect(0, 0, 320, 200), 1, true), Desktop(320, 200), new Rect(0, 0, 320, 200), [], new ExportOptions());
            string[] Files() => Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
            async Task<bool> Copied() => await s_platform.Clipboard.GetImageAsync() is { Width: 320, Height: 200 };
            await s_platform.Clipboard.SetTextAsync("before"); App.Controller.DeliverFullScreen(shot, FullScreenOutput.Copy); await Frames(400); True(await Copied()); Equal(0, Files().Length);
            await s_platform.Clipboard.SetTextAsync("before"); App.Controller.DeliverFullScreen(shot with { Command = CaptureAction.QuickSave }, FullScreenOutput.Save); await WaitFor(() => Files().Length == 1, "the file"); Equal("before", await s_platform.Clipboard.GetTextAsync());
            App.Controller.DeliverFullScreen(shot, FullScreenOutput.CopyAndSave); await WaitFor(() => Files().Length == 2, "the second file"); True(await Copied());
            CloseAll();
        }));
        await TestAsync("ui shell: the tray menu lists recent screenshots, and the held key decides what happens to one", () => WithTray(async () =>
        {
            var history = OpenMSnip.Shelf.Library.History;
            history.Remove([.. history.Items.Select(i => i.Id)]); await Frames();
            True(Entry("Recent screenshots/New screenshots appear here") is { IsEnabled: false });
            await OpenMSnip.Shelf.Library.AddPictureAsync(history, Desktop(320, 200)); await OpenMSnip.Shelf.Library.AddPictureAsync(history, Article()); await Frames(200);
            var list = Entry("Recent screenshots (2)")!.Submenu!.Items.Where(i => !i.IsSeparator).Select(Label).ToList();
            True(list[1].EndsWith("620 × 300") && list[2].EndsWith("320 × 200") && list[1].StartsWith(DateTime.Now.ToString("HH:")), string.Join(" | ", list));
            var newest = "Recent screenshots/" + list[1];
            AppController.Keys = () => KeyModifiers.None; await s_platform.Clipboard.SetTextAsync("before"); await Choose(newest); await Frames(200); Equal(620, (await s_platform.Clipboard.GetImageAsync())!.Width);
            int pins = App.Controller.Pins.Count;
            AppController.Keys = () => KeyModifiers.Control; await Choose(newest); await Frames(300); Equal(pins + 1, App.Controller.Pins.Count);
            True(Entry($"Hide all pins ({pins + 1})") is not null, "the menu follows the pins"); await Choose("Hide all pins"); True(App.Controller.Pins.Hidden); await Choose("Show all pins"); True(!App.Controller.Pins.Hidden);
            App.Controller.Pins.All[^1].SetClickThrough(true); await Choose("Turn off click through (1)"); Equal(0, App.Controller.Pins.ClickThroughCount); True(Entry("Turn off click through") is null);
            await Choose("Close all pins"); Equal(0, App.Controller.Pins.Count); True(Entry("Hide all pins") is null && Entry("Close all pins") is null); await Choose("Reopen last closed pin"); Equal(1, App.Controller.Pins.Count); App.Controller.Pins.CloseAll();
            AppController.Keys = () => KeyModifiers.Alt; var viewer = await Opened(() => Entry("Recent screenshots/" + list[2])!.RaiseClick(), wait: 500); Save(viewer, "tray-viewer"); viewer.Close();
            AppController.Keys = () => KeyModifiers.None;
            // Nothing is deleted before the question is answered.
            s_platform.Dialogs.Enqueue(MessageBoxResult.Cancel); await Choose("Recent screenshots/Delete all"); Equal(2, history.Items.Count);
            s_platform.Dialogs.Enqueue(MessageBoxResult.Yes); await Choose("Recent screenshots/Delete all"); Equal(0, history.Items.Count, s_platform.Dialogs.Requests[^1].Title);
        }));
        await TestAsync("ui shell: tray items start their functions, and a click does what the settings say", () => WithTray(async () =>
        {
            var run = new List<GlobalAction>();
            AppController.Started = run.Add; AppController.Keys = () => KeyModifiers.None;
            foreach (var action in new[] { GlobalAction.Capture, GlobalAction.FullScreen, GlobalAction.RepeatCapture, GlobalAction.LongShot, GlobalAction.Record, GlobalAction.Ocr, GlobalAction.Translate, GlobalAction.TextTranslate, GlobalAction.TranslateReplace, GlobalAction.Latex, GlobalAction.Pin, GlobalAction.ToggleShelf, GlobalAction.History, GlobalAction.Collage })
            { run.Clear(); await Choose(action.Title()); Equal(action, run.Single()); }
            run.Clear();
            await Choose("Delayed Screenshot/After 10 seconds"); True(DelayedCapture.IsRunning); await Choose("Cancel the delayed screenshot"); True(!DelayedCapture.IsRunning && Entry("Delayed Screenshot/After 3 seconds") is not null);
            async Task<List<GlobalAction>> Tray(TrayClick setting, KeyModifiers keys = KeyModifiers.None) { run.Clear(); App.Config.TrayClick = setting; App.Controller.RebuildMenu(); AppController.Keys = () => keys; await Task.Delay(520); s_tray.RaiseClick(); s_tray.RaiseClick(); await Frames(); return run; }
            // Without a choice it shows the toolbar, also when that was closed or hidden, and starts nothing.
            foreach (Action leave in (Action[])[() => { }, MainBar.CloseWindow, () => { MainBar.CloseWindow(); MainBar.OpenHidden(); True(MainBar.IsHidden); }])
            {
                leave(); await Frames(); Equal(0, (await Tray(new AppConfig().TrayClick)).Count, "nothing is started"); await Frames(200); True(MainBar.IsOpen && !MainBar.IsHidden, "the toolbar"); Equal(1, s_platform.Windows.Count(w => !w.IsClosed && w.Options.Title == MainBar.Title));
            }
            CloseAll(); await Frames();
            Equal(GlobalAction.Capture, (await Tray(TrayClick.Capture)).Single(), "a double click counts once");
            Equal(GlobalAction.ToggleShelf, (await Tray(TrayClick.Shelf)).Single()); Equal(GlobalAction.ToggleShelf, (await Tray(TrayClick.Capture, KeyModifiers.Alt)).Single());
            Equal(TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu, s_tray.ClickBehavior); App.Config.TrayClick = TrayClick.Menu; App.Controller.RebuildMenu(); Equal(TrayIconClickBehavior.ClickOpensMenu, s_tray.ClickBehavior);
            var before = s_platform.Windows.ToList(); await Tray(TrayClick.Window); True(s_platform.Windows.Except(before).Any(w => Has(w, "Record the screen")), "the window opens");
            var tips = await Opened(() => Entry("Quick tips")!.RaiseClick(), wait: 500); Save(tips, "tips"); await Push(tips, "Got it"); True(tips.IsClosed && App.Config.TipsSeen);
            App.Config.TrayClick = new AppConfig().TrayClick;
        }));
        await TestAsync("ui shell: a newer version is noticed quietly, at most every ten minutes", () => WithTray(async () =>
        {
            var http = Updater.Http; int asked = 0; string answer = "";
            try
            {
                Updater.Reset();
                Updater.Http = new HttpClient(new UpdateTests.Server(_ => { asked++; return System.Text.Encoding.UTF8.GetBytes(answer); }));
                SettingsView.Show(SettingsPage.About); await Frames(200); Equal(0, asked, "it is turned off"); CloseAll();
                App.Config.LookForUpdates = true; answer = UpdateTests.Json("v0.0.1");
                SettingsView.Show(SettingsPage.General); await Frames(300); Equal(1, asked); True(Updater.State is UpdateState.Current); CloseAll();
                SettingsView.Show(SettingsPage.General); await Frames(200); Updater.LookQuietly(); await Frames(); Equal(1, asked, "the answer is still fresh"); CloseAll();
                True(!Entry("Open the toolbar")!.Text.Contains("Update") && Entry("Update to version") is null);
                Updater.Reset(); answer = UpdateTests.Json("v9.1.0", extra: ""","body":"## News\r\n- **Pins** can be [grouped](https://evil.example)\r\n- `Esc` works"  """);
                SettingsView.Show(SettingsPage.About); await Frames(400);
                Equal("Update to version 9.1.0…", Label(s_tray.Menu!.Items[0])); var w = s_platform.Windows.Last(x => Has(x, "Check now") || Has(x, "Open")); Save(w, "update-notes");
                Equal("News\n• Pins can be grouped\n• Esc works", Updater.Offer!.Notes); True(Has(w, "New in version 9.1.0")); CloseAll();
                // Without an answer everything stays as it was.
                Updater.Reset(); Updater.Http = new HttpClient(new UpdateTests.Server(_ => throw new HttpRequestException("offline"))); Updater.LookQuietly(); await Frames(200); True(Updater.State is UpdateState.Idle);
            }
            finally { App.Config.LookForUpdates = false; Updater.Http = http; Updater.Reset(); }
        }));
        await TestAsync("ui shell: shortcuts are checked, taken ones replaced, and own ones marked and reset", async () =>
        {
            var keys = s_platform.GlobalHotKeys;
            App.Config.HotKeysEnabled = true;
            try
            {
                keys.ReservedGestures.Add(new GlobalHotKeyGesture(PhysicalKey.KeyA, KeyModifiers.Alt)); keys.ReservedGestures.Add(new GlobalHotKeyGesture(PhysicalKey.KeyG, KeyModifiers.Alt));
                App.Controller.RegisterHotKeys();
                var w = await Opened(() => SettingsView.Show(SettingsPage.Shortcuts)); Save(w, "keys-taken");
                True(Has(w, "Use Alt+Z"), "the first free one"); True(!Has(w, "Changed by you"));
                await Push(w, "Replace all that are taken"); Equal("Alt+Z", App.Config.HotKey(GlobalAction.Capture)!.Value.Display); Equal(0, App.Controller.FailedHotKeys.Count);
                True(keys.RegisteredGestures.Contains(new GlobalHotKeyGesture(PhysicalKey.KeyZ, KeyModifiers.Alt))); True(Has(w, "Changed by you") && !Has(w, "Replace all"));
                keys.ReservedGestures.Clear(); await Push(w, "Check for conflicts"); await Push(w, "Back to Alt+A"); Equal(0, App.Config.HotKeys.Count); True(keys.RegisteredGestures.Contains(new GlobalHotKeyGesture(PhysicalKey.KeyA, KeyModifiers.Alt)));
                CloseAll();
            }
            finally { keys.ReservedGestures.Clear(); App.Config.HotKeys.Clear(); App.Config.HotKeysEnabled = false; App.Controller.RegisterHotKeys(); CloseAll(); }
        });
        await TestAsync("ui shell: a recorded shortcut may need a second press, and Backspace turns one off", async () =>
        {
            try
            {
                var w = await Opened(() => SettingsView.Show(SettingsPage.Shortcuts));
                async Task<KeyCombo?> Set(params (PhysicalKey Key, KeyModifiers Modifiers)[] presses) { await Push(w, "Quick OCR: "); foreach (var (key, m) in presses) await Stroke(w, key, m); await Frames(); return App.Config.HotKey(GlobalAction.Ocr); }
                Equal("Alt+E", (await Set((PhysicalKey.KeyC, Ctrl)))!.Value.Display, "asks first"); Save(w, "keys-essential"); await Stroke(w, PhysicalKey.KeyC, Ctrl); Equal("Ctrl+C", App.Config.HotKey(GlobalAction.Ocr)!.Value.Display);
                Equal("Ctrl+C", (await Set((PhysicalKey.Tab, Alt)))!.Value.Display, "belongs to Windows"); await Press(w, PhysicalKey.Escape);
                Equal("Ctrl+C", (await Set((PhysicalKey.KeyC, KeyModifiers.None)))!.Value.Display, "a letter alone"); await Press(w, PhysicalKey.Escape);
                Equal("F13", (await Set((PhysicalKey.F13, KeyModifiers.None)))!.Value.Display); Equal("Ctrl+T", (await Set((PhysicalKey.KeyT, Ctrl)))!.Value.Display);
                True(await Set((PhysicalKey.Backspace, KeyModifiers.None)) is null, "off"); True(Has(w, "Quick OCR: None"));
                Equal("Ctrl ×2", (await Set((PhysicalKey.Unknown, Ctrl), (PhysicalKey.Unknown, Ctrl)))!.Value.Display); Save(w, "keys-twice");
                Equal("Alt+G", (await Set((PhysicalKey.KeyG, Alt)))!.Value.Display);
                await Click(w, Tree(w).Where(e => e.AriaLabel == "Press it twice").MinBy(e => MathF.Abs(e.GetBoundingClientRect().Center.Y - Named(w, "Quick OCR: ").GetBoundingClientRect().Center.Y))!.GetBoundingClientRect().Center);
                Equal("Alt+G ×2", App.Config.HotKey(GlobalAction.Ocr)!.Value.Display);
                // The same keys, once and twice, cannot belong to two actions.
                await Push(w, "Region Screenshot: "); await Stroke(w, PhysicalKey.KeyG, Alt); Equal("Alt+G", App.Config.HotKey(GlobalAction.Capture)!.Value.Display); True(App.Config.HotKey(GlobalAction.Ocr) is null);
                CloseAll();
                w = await Opened(() => SettingsView.Show(SettingsPage.Capture));
                await Push(w, "Pin to desktop: P"); await Stroke(w, PhysicalKey.Semicolon); Equal(';', CanvasKeys.Key(App.Config.CanvasKeyOverrides, CanvasAction.Pin)); await Push(w, "Pin to desktop: ;"); await Stroke(w, PhysicalKey.Backspace); Equal(0, App.Config.CanvasKeyOverrides.Count);
                await Push(w, "Pin to desktop: P"); await Stroke(w, PhysicalKey.KeyC); Equal('c', CanvasKeys.Key(App.Config.CanvasKeyOverrides, CanvasAction.Pin)); await Push(w, "Back to P"); Equal(0, App.Config.CanvasKeyOverrides.Count, "the swapped key goes back as well");
            }
            finally { App.Config.HotKeys.Clear(); App.Config.CanvasKeyOverrides.Clear(); CloseAll(); }
        });
        await TestAsync("ui shell: another set of shortcuts replaces own ones and can be taken back", async () =>
        {
            try
            {
                App.Config.SetHotKey(GlobalAction.Ocr, new KeyCombo(PhysicalKey.KeyG, KeyModifiers.Alt)); App.Config.HotKeysEnabled = true;
                var w = await Opened(() => SettingsView.Show(SettingsPage.Shortcuts));
                var toast = await Opened(() => SettingsView.ChoosePreset(HotKeyPreset.FunctionKeys)); Save(toast, "keys-undo");
                Equal("F6", App.Config.HotKey(GlobalAction.Ocr)!.Value.Display); Equal(0, App.Config.HotKeys.Count);
                await Push(toast, "Undo"); Equal("Alt+G", App.Config.HotKey(GlobalAction.Ocr)!.Value.Display); Equal(HotKeyPreset.AltLetters, App.Config.HotKeyPreset);
            }
            finally { App.Config.HotKeys.Clear(); (App.Config.HotKeyPreset, App.Config.HotKeysEnabled) = (HotKeyPreset.AltLetters, false); App.Controller.RegisterHotKeys(); CloseAll(); }
        });
        await TestAsync("ui shell: a shortcut that is pressed twice starts its function, and the keyboard is watched only then", async () =>
        {
            var run = new List<GlobalAction>();
            var watch = DoubleTapWatcher.Watch; Action<int, bool>? keyboard = null; Action<MouseInput>? mouse = null; int watching = 0;
            DoubleTapWatcher.Watch = (m, k) => { (mouse, keyboard) = (m, k); watching++; return new Ended(() => watching--); };
            AppController.Started = run.Add;
            try
            {
                App.Config.HotKeysEnabled = true; App.Controller.RegisterHotKeys(); Equal(0, watching);
                App.Config.SetHotKey(GlobalAction.Ocr, new KeyCombo(PhysicalKey.ControlLeft, KeyModifiers.None, true)); App.Controller.RegisterHotKeys(); Equal(1, watching);
                keyboard!(0xA2, true); keyboard(0xA2, false); keyboard(0xA2, true); keyboard(0xA2, false); await Frames(); Equal(GlobalAction.Ocr, run.Single()); run.Clear();
                keyboard(0xA2, true); mouse!(new MouseInput(MouseKind.Down, 0, 1, 1, 0)); keyboard(0xA2, false); keyboard(0xA2, true); mouse(new MouseInput(MouseKind.Down, 0, 1, 1, 0)); keyboard(0xA2, false); await Frames(); Equal(0, run.Count, "Ctrl+click twice");
                App.Config.HotKeys.Clear(); App.Controller.RegisterHotKeys(); Equal(0, watching);
            }
            finally { (DoubleTapWatcher.Watch, AppController.Started) = (watch, null); App.Config.HotKeys.Clear(); App.Config.HotKeysEnabled = false; App.Controller.RegisterHotKeys(); }
        });
        await TestAsync("ui shell: commands of another start open the right things, links only when they are allowed", async () =>
        {
            var run = new List<GlobalAction>();
            var key = LinkScheme.Key; LinkScheme.Key = @"Software\OpenMSnip.Tests.Links";
            AppController.Started = run.Add;
            try
            {
                App.Controller.Receive(["--capture"]); Equal(GlobalAction.Capture, run.Single()); run.Clear();
                App.Controller.Receive(["--background"]); App.Controller.Receive(["--delete-everything"]); App.Controller.Receive(["--link", "openmsnip://capture"]); Equal(0, run.Count, "links are off by default"); True(!s_platform.Windows.Any(w => !w.IsClosed));
                var home = await Opened(() => App.Controller.Receive([])); Equal("OpenMSnip Toolbar", home.Options.Title); True(Has(home, "Record the screen")); CloseAll();
                var w = await Opened(() => App.Controller.Receive(["--settings"])); True(Has(w, "General")); SettingsView.Show(SettingsPage.Shortcuts); await Frames(200);
                await Push(w, "Copy"); True((await s_platform.Clipboard.GetTextAsync())!.EndsWith(" --capture"));
                Save(w, "keys-links");
                AwAUI.UI.Element Links() => Tree(w).Last(e => e.Role == AwAUI.UI.Role.Switch);
                for (int i = 0; i < 30 && Links().GetBoundingClientRect().Bottom > w.Framebuffer!.Height; i++) await Turn(w, new Point(w.Framebuffer!.Width * 0.6f, w.Framebuffer.Height * 0.5f), -1);
                async Task Switch(bool on) { await Frames(300); await Click(w, Links().GetBoundingClientRect().Center); await WaitFor(() => LinkScheme.IsEnabled == on, on ? "the entry for links" : "the end of the entry"); }
                await Switch(true);
                App.Controller.Receive(["--link", "openmsnip://capture"]); App.Controller.Receive(["--link", "openmsnip://fullscreen"]); Equal(GlobalAction.Capture, run.Single());
                await Switch(false); True(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(LinkScheme.Key) is null, "nothing is left behind");
            }
            finally { LinkScheme.Set(false); (LinkScheme.Key, AppController.Started) = (key, null); CloseAll(); }
        });
        await TestAsync("ui shell: settings go into a file and back, with a question before and a way back", async () =>
        {
            var storage = s_platform.HeadlessStorageProvider; var folder = Directory.CreateTempSubdirectory("openmsnip-settings").FullName; var before = App.Config;
            try
            {
                var w = await Opened(() => SettingsView.Show(SettingsPage.General));
                await Turn(w, new Point(500, 400), -10); Save(w, "settings-file");
                var path = Path.Combine(folder, "mine.json"); storage.EnqueueSaveFile(HeadlessStorageFile.FromTempPath(path));
                App.Config.HistoryLimit = 44; await Push(w, "Export…"); await WaitFor(() => File.Exists(path) && File.ReadAllText(path).EndsWith('}'), "the file", 5);
                App.Config.HistoryLimit = 15; App.Config.Language = AppLanguage.English;
                storage.EnqueueOpenFile(HeadlessStorageFile.FromTempPath(path)); s_platform.Dialogs.Enqueue(MessageBoxResult.Cancel); await Push(w, "Import…"); await Frames(200); Equal(15, App.Config.HistoryLimit, "asked, and the answer was no");
                storage.EnqueueOpenFile(HeadlessStorageFile.FromTempPath(path)); s_platform.Dialogs.Enqueue(MessageBoxResult.Yes); await Push(w, "Import…"); await WaitFor(() => App.Config.HistoryLimit == 44, "the import", 5);
                await Frames(200); await Push(w, "Undo the import"); Equal(15, App.Config.HistoryLimit); True(!Has(w, "Undo the import"));
                File.WriteAllText(path, "{}"); storage.EnqueueOpenFile(HeadlessStorageFile.FromTempPath(path)); await Push(w, "Import…"); await Frames(200); Equal(15, App.Config.HistoryLimit);
                SettingsView.Show(SettingsPage.About); await Frames(200); await Push(w, "Copy diagnostics"); await WaitFor(() => s_platform.Clipboard.GetTextAsync().Result?.StartsWith("OpenMSnip ") == true, "the report", 5); Save(w, "about-report");
            }
            finally { App.Replace(before); App.Config.HistoryLimit = 15; CloseAll(); Directory.Delete(folder, true); }
        });
        await TestAsync("ui shell: HEIC and AVIF are offered when Windows can write them, and nothing is lost when it cannot", () => WithSaveFolder(async folder =>
        {
            var windows = PictureCodecs.Encoder; bool avif = false;
            // Stands for the extensions from the store. An old one writes HEIC also when AVIF is asked for.
            PictureCodecs.Encoder = (image, format) => !format.Info().NeedsCodec ? windows(image, format) : image.Width > 500 ? throw new System.Runtime.InteropServices.COMException("too large")
                : Task.FromResult(format == ExportFormat.Avif && avif ? "ftypavif av01"u8.ToArray() : "ftypheic hvc1"u8.ToArray());
            PictureCodecs.Forget();
            try
            {
                App.Config.FilenameTemplate = "a"; App.Config.ExportFormat = ExportFormat.Heic;
                using Bitmap small = Desktop(200, 100), large = Desktop(600, 100);
                Equal("a.heic", Path.GetFileName(await ImageActions.QuickSaveAsync(small))); Equal("a.png", Path.GetFileName(await ImageActions.QuickSaveAsync(large))); await CheckSaved(Path.Combine(folder, "a.png"), large, ExportFormat.Png);
                True(PictureCodecs.IsWritable(ExportFormat.Heic) && !PictureCodecs.IsWritable(ExportFormat.Avif)); True(await Refused(() => ImageActions.WriteAsync(small, Path.Combine(folder, "b.avif")))); True(!File.Exists(Path.Combine(folder, "b.avif")));
                avif = true; PictureCodecs.Forget(); await ImageActions.WriteAsync(small, Path.Combine(folder, "b.avif")); True(File.Exists(Path.Combine(folder, "b.avif")));
                PictureCodecs.Encoder = (image, format) => format.Info().NeedsCodec ? throw new System.Runtime.InteropServices.COMException("no codec") : windows(image, format); PictureCodecs.Forget();
                Equal("a-2.png", Path.GetFileName(await ImageActions.QuickSaveAsync(small)));
                var w = await Opened(() => SettingsView.Show(SettingsPage.General)); await Turn(w, new Point(500, 400), -4); Save(w, "settings-format"); True(PictureCodecs.IsWritable(ExportFormat.Png) && !PictureCodecs.IsWritable(ExportFormat.Heic));
            }
            finally { PictureCodecs.Encoder = windows; PictureCodecs.Forget(); }
        }));
    }
}
