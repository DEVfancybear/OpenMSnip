using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of the toolbar that opens with the program.</summary>
public static partial class UiTests
{
    static HeadlessWindow StartBar => Window("OpenMSnip Toolbar");
    static HeadlessWindow? StartBarShown => Shown("OpenMSnip Toolbar");

    static async Task StartBarScenarios()
    {
        await TestAsync("ui toolbar: the program opens with it, and every button does what it says", () => OnDesk(async () =>
        {
            var run = new List<GlobalAction>();
            AppController.Started = run.Add;
            try
            {
                var bar = await Opened(() => App.Controller.Execute(new StartCommand.Home()));
                Equal("OpenMSnip Toolbar", bar.Options.Title); Equal(1, s_platform.Windows.Count(w => !w.IsClosed), "nothing else opens, above all no settings");
                True(bar.Options is { Topmost: true, ShowInTaskbar: true }, "it can be found again in the task bar");
                Save(bar, "toolbar");
                var place = Place(bar);
                True(Math.Abs(place.X + place.Width / 2 - 960) <= 1 && place.Bottom is > 960 and <= 1040, $"at the bottom, in the middle: {place}");
                foreach (var e in Tree(bar).Where(e => e.Role == Role.Button))
                {
                    var r = e.GetBoundingClientRect();
                    True(r.Width >= 28 && r.X >= 10 && r.Right <= bar.ClientSize.Width - 10, $"{e.AriaLabel} is inside the bar: {r}");
                }
                foreach (var (name, action) in new[]
                {
                    ("Capture a region", GlobalAction.Capture), ("Capture the whole screen", GlobalAction.FullScreen), ("Scrolling screenshot", GlobalAction.LongShot), ("Record the screen", GlobalAction.Record),
                    ("Recognize text", GlobalAction.Ocr), ("Translate a region", GlobalAction.Translate), ("Pin the clipboard", GlobalAction.Pin), ("Shelf", GlobalAction.ToggleShelf),
                })
                {
                    run.Clear(); await Push(bar, name); await WaitFor(() => run.Count > 0, name, 3); Equal(action, run.Single());
                }
                foreach (var (name, title) in new[] { ("Screenshot history", "Screenshot history"), ("Settings", "OpenMSnip") })
                {
                    var window = await Opened(() => _ = Push(bar, name), 300); Equal(title, window.Options.Title); window.Close(); await Frames();
                }
                True(!bar.IsClosed, "it stays until it is closed");
            }
            finally { AppController.Started = null; }
        }));
        await TestAsync("ui toolbar: the menus have the waiting times and the other functions", () => OnDesk(async () =>
        {
            var run = new List<GlobalAction>();
            AppController.Started = run.Add;
            try
            {
                var bar = await Opened(AppController.ShowHome);
                async Task<List<(string? Text, Action? Click)>> Menu(string button) { s_menu = null; await Push(bar, button); await WaitFor(() => s_menu is not null, "the menu", 3); return [.. s_menu!.Items.Where(i => i.Text is not null)]; }
                var delays = await Menu("Delayed Screenshot");
                Equal("After 3 seconds, After 5 seconds, After 10 seconds", string.Join(", ", delays.Select(i => i.Text)));
                delays[1].Click!(); await Frames(200); True(DelayedCapture.IsRunning && StartBarShown is null, "it makes room for the countdown");
                DelayedCapture.Cancel(tell: false); await WaitFor(() => StartBarShown is not null, "the bar", 3);
                var more = await Menu("More");
                Equal("Last region again, Save the full screen as a file, Translate text, Formula to LaTeX, Join pictures, Open screenshot folder, Quick tips, Quit OpenMSnip", string.Join(", ", more.Select(i => i.Text)));
                more[0].Click!(); await WaitFor(() => run.Count > 0, "the last region", 3); Equal(GlobalAction.RepeatCapture, run.Single()); run.Clear();
                more[3].Click!(); await Frames(); Equal(GlobalAction.Latex, run.Single());
                foreach (var (index, title) in new[] { (2, "Translate"), (4, "Join pictures"), (6, "Quick tips") })
                {
                    var window = await Opened(more[index].Click!, 300); True(window.Options.Title.Contains(title), window.Options.Title); window.Close(); await Frames();
                }
            }
            finally { AppController.Started = null; DelayedCapture.Cancel(tell: false); }
        }));
        await TestAsync("ui toolbar: it is moved, remembers its place, and comes back once when it is opened twice", () => OnDesk(async () =>
        {
            App.Config.WindowPlaces.Remove("toolbar");
            var bar = await Opened(AppController.ShowHome); var first = Place(bar);
            AppController.ShowHome(); await Frames(100); Equal(1, s_platform.Windows.Count(w => !w.IsClosed), "one bar only");
            Reach(bar, RawPointerEventType.Down, first.X + 20, first.Y + 40, PointerButtons.Left, PointerButtons.Left); Reach(bar, RawPointerEventType.Up, first.X + 20, first.Y + 40, PointerButtons.Left); await Frames();
            True(!App.Config.WindowPlaces.ContainsKey("toolbar"), "a click moves nothing");
            Reach(bar, RawPointerEventType.Down, first.X + 20, first.Y + 40, PointerButtons.Left, PointerButtons.Left); Reach(bar, RawPointerEventType.Move, first.X - 80, first.Y - 460, PointerButtons.None, PointerButtons.Left);
            Reach(bar, RawPointerEventType.Up, first.X - 80, first.Y - 460, PointerButtons.Left); await Frames();
            var moved = new PixelRect(first.X - 100, first.Y - 500, first.Width, first.Height);
            Equal((moved.X, moved.Y), (Place(bar).X, Place(bar).Y)); CloseAll(); await Frames();
            bar = await Opened(AppController.ShowHome); Equal((moved.X, moved.Y), (Place(bar).X, Place(bar).Y), "the same place"); CloseAll();
            // The display that it stood on is gone.
            App.Config.WindowPlaces["toolbar"] = new WindowPlace(-3000, 5000, 700, 78); bar = await Opened(AppController.ShowHome); var r = Place(bar);
            True(r.X >= 0 && r.Right <= 1920 && r.Y >= 0 && r.Bottom <= 1040, $"always on a display: {r}"); App.Config.WindowPlaces.Remove("toolbar");
        }));
        Test("ui icon: sharp in the small sizes, and a recording shows in the tray", () =>
        {
            foreach (int size in (ReadOnlySpan<int>)[16, 20, 24, 28])
            {
                using var icon = AppIcon.Bitmap(size);
                Equal((size, size), (icon.Width, icon.Height)); True(icon.Sample(0, 0) != icon.Sample(size / 2, 0), "round corners");
                int near = (int)MathF.Round(0.13f * size);
                Equal(new Rgb(255, 255, 255), icon.Sample(near, near), $"{size}: the corner fills its pixel"); True(icon.Sample(near - 1, near).R < 128, $"{size}: and nothing of the next");
            }
            foreach (int size in (ReadOnlySpan<int>)[16, 24, 32])
            {
                using Bitmap still = AppIcon.Tray(size, recording: false), recording = AppIcon.Tray(size, recording: true);
                int at = size * 22 / 32; var dot = recording.Sample(at, at);
                True(dot.R > 200 && dot.G < 110 && still.Sample(at, at) != dot, $"{size}: {dot}");
            }
        });
        await TestAsync("ui toolbar: closing it tells once where the program is, and the keyboard works too", () => OnDesk(async () =>
        {
            var run = new List<GlobalAction>();
            AppController.Started = run.Add; App.Config.ToolbarHintSeen = false;
            try
            {
                var bar = await Opened(AppController.ShowHome);
                await Stroke(bar, PhysicalKey.Enter); await Frames(200); Equal(0, run.Count, "nothing is chosen yet");
                await Stroke(bar, PhysicalKey.Tab); await Stroke(bar, PhysicalKey.ArrowRight); await Stroke(bar, PhysicalKey.ArrowRight); await Stroke(bar, PhysicalKey.ArrowLeft); Save(bar, "toolbar-keys");
                await Stroke(bar, PhysicalKey.Enter); await WaitFor(() => run.Count > 0, "the second button", 3); Equal(GlobalAction.FullScreen, run.Single());
                await Stroke(bar, PhysicalKey.Escape); await Frames(200); True(bar.IsClosed && Message().Contains("next to the clock"), Message()); CloseAll();
                bar = await Opened(AppController.ShowHome); await Push(bar, "Close"); await Frames(200); True(bar.IsClosed && Shown("OpenMSnip") is null, "the message comes once");
            }
            finally { AppController.Started = null; }
        }));
        await TestAsync("ui toolbar: it hides in the taskbar and stays there until somebody wants it back", () => OnDesk(async () =>
        {
            static bool Hidden() => StartBar.WindowState == WindowState.Minimized;
            try
            {
                var bar = await Opened(AppController.ShowHome); var place = Place(bar);
                var close = Named(bar, "Close").GetBoundingClientRect(); var hide = Named(bar, "Hide in the taskbar").GetBoundingClientRect();
                True(hide.Right <= close.X && close.X - hide.Right < 8, $"beside each other: {hide} {close}"); True(!MainBar.IsHidden);
                await Push(bar, "Hide in the taskbar"); await Frames(200);
                True(!bar.IsClosed && Hidden() && MainBar.IsHidden && MainBar.IsOpen); True(Shown("OpenMSnip") is null, "it needs no message");
                // Whatever else happens leaves it there.
                App.Controller.StartDelayed(30); await Frames(200); True(DelayedCapture.IsRunning); DelayedCapture.Cancel(tell: false); await Frames(700); True(Hidden(), "after a countdown");
                L.SetLanguage(AppLanguage.Vietnamese); MainBar.Reload(); await Frames(200); L.SetLanguage(AppLanguage.English); MainBar.Reload(); await Frames(200); True(Hidden(), "after another language");
                App.Controller.Execute(new StartCommand.Home(Quiet: true, Hidden: true)); await Frames(200); True(Hidden()); Equal(1, s_platform.Windows.Count(w => !w.IsClosed), "one bar only");
                AppController.ShowHome(); await Frames(200); True(!Hidden() && !MainBar.IsHidden); Equal(place, Place(StartBar), "the same place"); CloseAll(); await Frames();
                // After an update it starts hidden. The click in the taskbar comes from Windows.
                App.Controller.Execute(new StartCommand.Home(Quiet: true, Hidden: true)); await Frames(200); True(Hidden());
                StartBar.SetWindowState(WindowState.Normal); await Frames(200); True(!MainBar.IsHidden); Equal(place, Place(StartBar));
                await Push(StartBar, "Hide in the taskbar"); await Frames(200); True(Hidden(), "and can be hidden again");
            }
            finally { L.SetLanguage(AppLanguage.English); DelayedCapture.Cancel(tell: false); }
        }));
        await TestAsync("ui toolbar: it follows the language and the dark toolbars, and fits a small display", () => OnDesk(async () =>
        {
            try
            {
                await Opened(AppController.ShowHome);
                await Frames(200); Save(StartBar, "toolbar-large");
                L.SetLanguage(AppLanguage.Vietnamese); App.Config.DarkTools = true; await Opened(MainBar.Reload); Save(StartBar, "toolbar-vietnamese");
                True(Has(StartBar, "Chụp một vùng") && HasText(StartBar, "Hẹn giờ")); True(StartBar.ClientSize.Width < 1000, StartBar.ClientSize.ToString());
                Equal(1, s_platform.Windows.Count(w => !w.IsClosed));
            }
            finally { L.SetLanguage(AppLanguage.English); App.Config.DarkTools = false; }
        }, 1.5f));
    }
}
