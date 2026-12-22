using AwAUI;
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
            await s_platform.Clipboard.SetTextAsync("before"); App.Controller.DeliverFullScreen(shot with { Action = CaptureAction.QuickSave }, FullScreenOutput.Save); await WaitFor(() => Files().Length == 1, "the file"); Equal("before", await s_platform.Clipboard.GetTextAsync());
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
            Equal(GlobalAction.Capture, (await Tray(TrayClick.Capture)).Single(), "a double click counts once");
            Equal(GlobalAction.ToggleShelf, (await Tray(TrayClick.Shelf)).Single()); Equal(GlobalAction.ToggleShelf, (await Tray(TrayClick.Capture, KeyModifiers.Alt)).Single());
            Equal(TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu, s_tray.ClickBehavior); App.Config.TrayClick = TrayClick.Menu; App.Controller.RebuildMenu(); Equal(TrayIconClickBehavior.ClickOpensMenu, s_tray.ClickBehavior);
            var before = s_platform.Windows.ToList(); await Tray(TrayClick.Window); True(s_platform.Windows.Except(before).Any(w => Has(w, "Record the screen")), "the window opens");
            var tips = await Opened(() => Entry("Quick tips")!.RaiseClick(), wait: 500); Save(tips, "tips"); await Push(tips, "Got it"); True(tips.IsClosed && App.Config.TipsSeen);
            App.Config.TrayClick = TrayClick.Capture;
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
                SettingsView.Show(SettingsPage.General); await Frames(300); Equal((1, UpdateState.Current), (asked, Updater.State)); CloseAll();
                SettingsView.Show(SettingsPage.General); await Frames(200); Updater.LookQuietly(); await Frames(); Equal(1, asked, "the answer is still fresh"); CloseAll();
                True(!Entry("Open OpenMSnip")!.Text.Contains("Update") && Entry("Update to version") is null);
                Updater.Reset(); answer = UpdateTests.Json("v9.1.0", extra: ""","body":"## News\r\n- **Pins** can be [grouped](https://evil.example)\r\n- `Esc` works"  """);
                SettingsView.Show(SettingsPage.About); await Frames(400);
                Equal("Update to version 9.1.0…", Label(s_tray.Menu!.Items[0])); var w = s_platform.Windows.Last(x => Has(x, "Check now") || Has(x, "Open")); Save(w, "update-notes");
                Equal("News\n• Pins can be grouped\n• Esc works", Updater.Notes); True(Has(w, "New in version 9.1.0")); CloseAll();
                // Without an answer everything stays as it was.
                Updater.Reset(); Updater.Http = new HttpClient(new UpdateTests.Server(_ => throw new HttpRequestException("offline"))); Updater.LookQuietly(); await Frames(200); Equal((UpdateState.Idle, null), (Updater.State, Updater.Error));
            }
            finally { App.Config.LookForUpdates = false; Updater.Http = http; Updater.Reset(); }
        }));
    }
}
