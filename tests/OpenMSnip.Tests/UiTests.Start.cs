using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Recording;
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
                Equal("Last region again, Save the full screen as a file, Translate text, Formula to LaTeX, Join pictures, Open screenshot folder, Quick tips, Quit OpenMSnip", string.Join(", ", more.Select(i => i.Text!.Split('\t')[0])));
                more[0].Click!(); await WaitFor(() => run.Count > 0, "the last region", 3); Equal(GlobalAction.RepeatCapture, run.Single()); run.Clear();
                more[3].Click!(); await Frames(); Equal(GlobalAction.Latex, run.Single());
                foreach (var (index, title) in new[] { (2, "Translate"), (4, "Join pictures"), (6, "Quick tips") })
                {
                    var window = await Opened(more[index].Click!, 300); True(window.Options.Title.Contains(title), window.Options.Title); window.Close(); await Frames();
                }
            }
            finally { AppController.Started = null; DelayedCapture.Cancel(tell: false); }
        }));
        await TestAsync("ui menu: \"More\" opens at its button in the look of the toolbar, and mouse and keys work", () => OnDesk(async () =>
        {
            PopupMenu.Shown = null;
            var run = new List<GlobalAction>();
            AppController.Started = run.Add;
            bool dark = App.Config.DarkTools;
            try
            {
                foreach (bool tone in (bool[])[false, true])
                {
                    App.Config.DarkTools = tone; MainBar.Reload();
                    if (StartBarShown is null) await Opened(AppController.ShowHome);
                    await Frames(200); var bar = StartBar; await Push(bar, "More"); await Frames(200);
                    var menu = Window("OpenMSnip Menu"); Save(menu, tone ? "toolbar-more-dark" : "toolbar-more");
                    Equal("Last region again|Save the full screen as a file|Translate text|Formula to LaTeX|Join pictures|Open screenshot folder|Quick tips|Quit OpenMSnip", Names(menu, Role.MenuItem));
                    var (at, owner, button) = (Place(menu), Place(bar), Named(bar, "More").GetBoundingClientRect());
                    True(at.Bottom - 10 <= owner.Y + 10 && at.Bottom - 10 > owner.Y - 10 && Math.Abs(at.X + 10 - (owner.X + button.X)) <= 1, $"{at} stands on {owner}");
                    foreach (var e in Tree(menu).Where(e => e.Role == Role.MenuItem)) True(e.GetBoundingClientRect() is { Width: > 150, X: >= 10 } r && r.Right <= menu.ClientSize.Width - 10 && r.Width >= TextRendering.Layout(e.AriaLabel!, 12.5f, Color.Black).Width + 42, $"{e.AriaLabel} has room");
                    await Press(menu, PhysicalKey.Escape); True(menu.IsClosed && !PopupMenu.IsOpen, "Esc closes it"); True(!bar.IsClosed, "and nothing else");
                }
                await Push(StartBar, "More"); await Frames(200); await Push(Window("OpenMSnip Menu"), "Last region again"); await WaitFor(() => run.Count > 0, "the command", 3);
                Equal(GlobalAction.RepeatCapture, run.Single()); True(!PopupMenu.IsOpen, "the menu is gone"); run.Clear();
                await Push(StartBar, "More"); await Frames(200); var keys = Window("OpenMSnip Menu");
                foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.End, PhysicalKey.ArrowDown, PhysicalKey.ArrowUp, PhysicalKey.Home, PhysicalKey.ArrowDown, PhysicalKey.ArrowDown, PhysicalKey.ArrowDown, PhysicalKey.Enter }) await Press(keys, key);
                await Frames(150); Equal(GlobalAction.Latex, run.Single()); True(keys.IsClosed);
                await Push(StartBar, "Delayed Screenshot"); await Frames(200); Save(Window("OpenMSnip Menu"), "toolbar-delays"); await Press(Window("OpenMSnip Menu"), PhysicalKey.Escape);
                // A press on the button closes the menu, and the click that comes with it does not open it again.
                var where = Place(StartBar); var spot = Named(StartBar, "More").GetBoundingClientRect().Center; Win32.SimulatedCursor = new POINT { X = where.X + (int)spot.X, Y = where.Y + (int)spot.Y };
                await Push(StartBar, "More"); await Frames(200); var first = Window("OpenMSnip Menu"); first.SendActivated(true); await Frames(50); True(!first.IsClosed); first.SendActivated(false); await Frames(50); True(first.IsClosed, "leaving closes it");
                await Push(StartBar, "More"); await Frames(200); True(!PopupMenu.IsOpen, "it stays closed"); await Push(StartBar, "More"); await Frames(200); True(PopupMenu.IsOpen, "the next click opens it"); await Press(Window("OpenMSnip Menu"), PhysicalKey.Escape);
            }
            finally { AppController.Started = null; App.Config.DarkTools = dark; }
        }));
        await TestAsync("ui menu: submenus, check marks, entries that are off, and more entries than fit on the display", () => OnDesk(async () =>
        {
            PopupMenu.Shown = null;
            var chosen = new List<string>(); int closed = 0;
            var owner = new Window(new WindowOptions { Title = "Owner", Size = new Size(200, 100) }); owner.Show(); await Frames();
            PopupMenu Zoom() { var zoom = new PopupMenu(); foreach (int v in (int[])[50, 100, 200]) zoom.Add($"{v}%", () => chosen.Add($"{v}%"), v == 100); return zoom; }
            PopupMenu Make() => new PopupMenu().Add("Copy\tCtrl+C", () => chosen.Add("copy")).Add("Close others", () => chosen.Add("others"), enabled: false).Separator().Submenu("Zoom", Zoom()).Add("Half transparent", () => chosen.Add("half"), true).Add("Close\tEsc", () => chosen.Add("close"));
            async Task<HeadlessWindow> Show(PopupMenu m) { m.Show(owner, closed: () => closed++); await Frames(200); return Window("OpenMSnip Menu"); }
            void Point(HeadlessWindow w, string name) { var c = Named(w, name).GetBoundingClientRect().Center; Pointer(w, RawPointerEventType.Move, c); }

            Equal("Copy\tCtrl+C|Close others||Zoom|Half transparent|Close\tEsc", string.Join("|", Make().Items.Select(i => i.Text)));
            var menu = await Show(Make()); var at = Place(menu); Equal((950, 691), (at.X, at.Y), "its corner is at the pointer");
            Point(menu, "Copy"); await Frames(60); Point(menu, "Zoom"); await WaitFor(() => Shown("OpenMSnip Submenu") is not null, "the submenu", 3);
            var sub = Window("OpenMSnip Submenu"); Save(menu, "menu"); Save(sub, "menu-sub"); Equal("50%|100%, chosen|200%", Names(sub, Role.MenuItem));
            var beside = Place(sub); True(Math.Abs(beside.X + 10 - (at.Right - 10)) <= 4 && beside.Y > at.Y, $"{beside} is beside {at}");
            // On the way to the submenu the pointer crosses another entry.
            Point(menu, "Half transparent"); await Frames(60); Point(sub, "200%"); await Frames(300); True(!sub.IsClosed, "it stays open"); await Push(sub, "200%"); Equal("200%", string.Join("|", chosen)); True(menu.IsClosed && sub.IsClosed && closed == 1, "all is closed");

            chosen.Clear(); menu = await Show(Make()); await Push(menu, "Close others"); True(!menu.IsClosed && chosen.Count == 0, "an entry that is off does nothing");
            foreach (var key in new[] { PhysicalKey.Home, PhysicalKey.ArrowDown, PhysicalKey.ArrowRight }) await Press(menu, key); sub = Window("OpenMSnip Submenu");
            await Press(menu, PhysicalKey.ArrowLeft); True(sub.IsClosed && !menu.IsClosed, "back to the first menu"); await Press(menu, PhysicalKey.Enter); await Press(menu, PhysicalKey.ArrowDown); await Press(menu, PhysicalKey.Enter); Equal("100%", string.Join("|", chosen)); True(menu.IsClosed && closed == 2);

            var many = new PopupMenu(); for (int i = 1; i <= 60; i++) { int n = i; many.Add($"Entry {n}", () => chosen.Add($"entry {n}")); }
            chosen.Clear(); menu = await Show(many); at = Place(menu); True(at.Y >= -10 && at.Bottom <= 1050, $"{at} is on the display"); await Press(menu, PhysicalKey.End); await Frames(200); Save(menu, "menu-long");
            var last = Named(menu, "Entry 60").GetBoundingClientRect(); True(last.Bottom <= menu.ClientSize.Height - 10, $"the last entry is in sight: {last}"); await Press(menu, PhysicalKey.Enter); Equal("entry 60", chosen.Single());
            // A second menu takes the place of the first one.
            menu = await Show(Make()); var other = await Show(Make()); True(menu.IsClosed && !other.IsClosed && closed == 4, $"{closed}"); await Press(other, PhysicalKey.Escape); owner.Close();
        }));
        Test("ui menu: it opens where there is room", () =>
        {
            foreach (float s in (float[])[1, 1.5f])
            {
                int P(int v) => (int)(v * s);
                var d = new Display(1, "test", new PixelRect(0, 0, P(1920), P(1080)), new PixelRect(0, 0, P(1920), P(1040)), s, true); var size = new PixelSize(P(260), P(300)); int shadow = P(10);
                PixelRect Card(PixelRect anchor, MenuPlace place) { var r = FloatingMenu.Place(anchor, place, size, shadow, d); return new PixelRect(r.X + shadow, r.Y + shadow, r.Width - shadow * 2, r.Height - shadow * 2); }
                var top = new PixelRect(P(500), P(20), P(50), P(58)); var bottom = new PixelRect(P(500), P(960), P(50), P(58));
                True(Card(top, MenuPlace.Bar) is var a && a.X == top.X && a.Y > top.Bottom && a.Y <= top.Bottom + P(6), "below a bar at the top"); True(Card(bottom, MenuPlace.Bar) is var b && b.Bottom < bottom.Y && b.Bottom >= bottom.Y - P(6), "above a bar at the bottom");
                foreach (var place in Enum.GetValues<MenuPlace>())
                    foreach (var (x, y) in new[] { (0, 0), (1919, 0), (0, 1039), (1919, 1039), (960, 500), (1800, 900) })
                    {
                        var r = Card(new PixelRect(P(x), P(y), 1, 1), place);
                        True(r.X >= 0 && r.Y >= 0 && r.Right <= P(1920) && r.Bottom <= P(1040), $"{place} at {x},{y}: {r}");
                    }
                // A submenu goes to the other side at the right edge.
                var row = new PixelRect(P(1600), P(300), P(240), P(30)); True(Card(row, MenuPlace.Beside).Right <= row.X, "to the left"); True(Card(new PixelRect(P(200), P(300), P(240), P(30)), MenuPlace.Beside).X >= P(440), "to the right");
            }
        });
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
        await TestAsync("ui toolbar: whoever controls the computer from afar sees it, and only pictures of the program do not", () => WithRecorder(async _ =>
        {
            var real = Unseen.Set; var outside = new Dictionary<string, bool>(); Unseen.Set = (window, on) => outside[window.Title] = on;
            const string toolbar = MainBar.Title, controls = "OpenMSnip Recording Controls", message = "OpenMSnip";
            try
            {
                App.Config.ToolbarHintSeen = true; MainBar.Open(activate: false); await Frames(150); Toast.Show("Something to read", seconds: 60); await Frames(); True(!outside[toolbar] && !outside[message], "seen at first");
                using (Unseen.ForPicture())
                {
                    True(outside[toolbar] && outside[message], "no part of a picture");
                    Toast.Show("Something else", seconds: 60); True(outside[message], "nor is a message that comes just now");
                    using (Unseen.ForPicture()) { }
                    True(outside[toolbar], "the first picture is not finished yet");
                }
                True(!outside[toolbar] && !outside[message], "seen again");

                var session = await Recorded(clip => clip.Dispose()); Toast.Show("While recording", seconds: 60); True(outside[message], "no part of a recording"); True(!outside[controls], "buttons beside the region can be reached");
                using (Unseen.ForPicture()) True(outside[controls], "a picture during the recording"); True(!outside[controls]);
                session.Finish(RecordingTarget.Edit); await WaitFor(() => !RecordingSession.IsActive, "the end"); True(!outside[message], "after the recording");

                session = new RecordingSession(s_screen, s_screen.Bounds, clip => clip.Dispose()); True(!outside["OpenMSnip Recording Region"], "the options before the start"); session.Start();
                await WaitFor(() => session.State == RecordingState.Recording, "the recording"); True(outside[controls], "buttons inside of the region"); session.Cancel(); await WaitFor(() => !outside[message], "after it was cancelled");
            }
            finally { Unseen.Set = real; MainBar.CloseWindow(); Toast.Close(); }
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
