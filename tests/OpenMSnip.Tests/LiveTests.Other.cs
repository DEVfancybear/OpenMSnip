using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Recording;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using OpenMSnip.Shelf;
using OpenMSnip.Translation;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class LiveTests
{
    /// <summary>Another program: a Windows Forms window with a text box, a drop area and something to drag. It reports through its output.</summary>
    sealed class OtherProgram : IDisposable
    {
        const string Script = """
            param([int]$x, [int]$y, [string]$file, [int]$owner)
            Add-Type -ReferencedAssemblies System.Windows.Forms, System.Drawing, WindowsFormsIntegration, PresentationCore, PresentationFramework, WindowsBase, System.Xaml -TypeDefinition @'
            using System; using System.Drawing; using System.Windows.Forms;
            public class Partner : Form {
                static void Say(string s) { Console.Out.WriteLine(s.Replace("\n", " ")); Console.Out.Flush(); }
                protected override bool ShowWithoutActivation { get { return true; } }
                public Partner(int x, int y, string file, int owner) {
                    var watch = new Timer { Interval = 500, Enabled = true };
                    watch.Tick += delegate { try { System.Diagnostics.Process.GetProcessById(owner).Dispose(); } catch (ArgumentException) { Close(); } };
                    Text = "OpenMSnip test partner"; StartPosition = FormStartPosition.Manual; Location = new Point(x, y); ClientSize = new Size(420, 300); TopMost = true; ShowInTaskbar = false;
                    // The text box of WPF offers its selection to other programs, as most current programs do.
                    var text = new System.Windows.Controls.TextBox { FontSize = 20, Text = "Selected words in a program", IsInactiveSelectionHighlightEnabled = true };
                    var host = new System.Windows.Forms.Integration.ElementHost { Location = new Point(10, 10), Size = new Size(400, 60), Child = text };
                    var drop = new Label { Location = new Point(10, 90), Size = new Size(190, 190), BackColor = Color.LightBlue, Text = "drop here", AllowDrop = true };
                    var drag = new Label { Location = new Point(220, 90), Size = new Size(190, 190), BackColor = Color.LightGreen, Text = "drag me" };
                    Controls.AddRange(new Control[] { host, drop, drag });
                    text.TextChanged += delegate { Say("text|" + text.Text); };
                    drop.DragEnter += delegate(object s, DragEventArgs e) { e.Effect = DragDropEffects.Copy; };
                    drop.DragDrop += delegate(object s, DragEventArgs e) { Say("drop|" + string.Join(",", (string[])e.Data.GetData(DataFormats.FileDrop))); };
                    drag.MouseDown += delegate { drag.DoDragDrop(new DataObject(DataFormats.FileDrop, new[] { file }), DragDropEffects.Copy); };
                    Shown += delegate { host.Focus(); text.Focus(); text.SelectAll(); Say("ready|" + Handle); };
                }
            }
            '@
            [Windows.Forms.Application]::Run((New-Object Partner $x, $y, $file, $owner))
            """;

        readonly Process _process;
        readonly BlockingCollection<string> _lines = [];
        public nint Window { get; private set; }
        public PixelRect Client { get; private set; }

        OtherProgram(string file, int x, int y)
        {
            var script = Path.Combine(Home, "partner.ps1");
            File.WriteAllText(script, Script);
            var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in (string[])["-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-File", script, x.ToString(), y.ToString(), file, Environment.ProcessId.ToString()]) start.ArgumentList.Add(a);
            _process = Process.Start(start)!;
            _process.OutputDataReceived += (_, e) => { if (e.Data is { } line) _lines.Add(line); };
            _process.BeginOutputReadLine();
        }

        public static async Task<OtherProgram> StartAsync(string file, int x, int y)
        {
            var p = new OtherProgram(file, x, y);
            p.Window = nint.Parse(await p.Says("ready", 15_000));
            var origin = new POINT();
            ClientToScreen(p.Window, ref origin);
            p.Client = new PixelRect(origin.X, origin.Y, 420, 300);
            await Task.Delay(300);
            return p;
        }

        /// <summary>The next line of this kind.</summary>
        public Task<string> Says(string kind, int milliseconds = 5000) => Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
                if (_lines.TryTake(out var line, 100) && line.StartsWith(kind + "|")) return line[(kind.Length + 1)..];
            throw new AssertException("the other program did not report: " + kind);
        });

        public async Task Focus()
        {
            // Pressing an unassigned key lets this process hand over the keyboard focus.
            PressUnassignedKey();
            Win32.SetForegroundWindow(Window);
            await Until("the focus of the other program", () => Win32.GetForegroundWindow() == Window);
            await Task.Delay(100);
        }

        public static unsafe void PressUnassignedKey()
        {
            var i = new Win32.INPUT { type = 1 };
            i.u.ki.wVk = 0xE8;
            Win32.SendInput(1, &i, sizeof(Win32.INPUT));
            i.u.ki.dwFlags = 2;
            Win32.SendInput(1, &i, sizeof(Win32.INPUT));
        }

        public (int, int) At(int x, int y) => (Client.X + x, Client.Y + y);
        public void Dispose() { try { _process.Kill(); } catch (InvalidOperationException) { } _process.Dispose(); }
    }

    static async Task OtherTests()
    {
        var region = Target.Region(20, 12, 620, 400);

        await Live("live: the microphone ends up in the video", async () =>
        {
            await Target.Set();
            // Nothing of the recording is kept, and only its level is looked at.
            using var recorder = new ScreenRecorder(Target.Region(20, 12, 320, 240), 15, cursor: false, systemAudio: false, microphone: true);
            await Task.Delay(1800);
            Equal(0, recorder.Warnings.Count, string.Join(" ", recorder.Warnings));
            using var clip = recorder.Stop() ?? throw new AssertException("nothing was recorded");
            Equal(1, clip.Audio.Count, "tracks");
            var samples = new int[AudioTrack.Rate * 3];
            clip.Audio[0].MixInto(samples, 0);
            int peak = samples.Max(Math.Abs), last = Array.FindLastIndex(samples, s => s != 0) / 2;
            Console.WriteLine($"     microphone level {peak / 327.67:0.0} %, sound until {last * 1000 / AudioTrack.Rate} ms{(peak == 0 ? " (muted?)" : "")}");
            if (peak > 0) True(last > AudioTrack.Rate * 1.2, "sound over the whole length");
            var path = Path.Combine(Home, "microphone.mp4");
            await ClipExporter.ExportAsync(clip, new ClipPlan(0, clip.Frames.Duration, 1, 15), RecordingFormat.Mp4, true, path, null, default);
            var profile = await global::Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromFileAsync(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path));
            True(profile.Audio is { SampleRate: AudioTrack.Rate, ChannelCount: 2 }, "the video has a sound track");
            File.Delete(path);
        });
        await Live("live mouse: a recording shows exactly the region, and marks a click", async () =>
        {
            await Target.Set();
            var display = Displays.At(region.X, region.Y);
            using var before = ScreenCapture.Capture(region);
            App.Config.Recording = App.Config.Recording with { Countdown = false, ShowCursor = false };
            (App.Config.RecordingFormat, App.Config.RecordInteractionHud) = (RecordingFormat.Gif, true);
            Clip? result = null;
            var session = new RecordingSession(display, region, c => result = c);
            session.Start();
            await Until("the recording", () => session.State == RecordingState.Recording);
            await Task.Delay(500);
            await Target.Set(offset: 90);
            using var after = ScreenCapture.Capture(region);
            await Task.Delay(400);
            // The click brings the recorded window, which also stays on top, to the front.
            Win32.SetForegroundWindow(GetShellWindow());
            s_movedMouse = true; s_placed = null;
            var (x, y) = (region.X + 480, region.Y + 200);
            MoveTo(x, y); await Task.Delay(100); MoveTo(x, y);
            Mouse(2); await Task.Delay(120); Mouse(4);
            await Task.Delay(1200);
            session.Finish(RecordingTarget.Edit);
            using var clip = await Until("the clip", () => result);
            Equal((region.Width, region.Height), (clip.Frames.Width, clip.Frames.Height));
            var pixels = new uint[region.Width * region.Height];
            double Share(int frame, Bitmap picture, Func<int, int, bool> where)
            {
                clip.Frames.Read(frame, pixels);
                int different = 0, all = 0;
                for (int py = 0; py < region.Height; py++) for (int px = 0; px < region.Width; px++)
                {
                    if (!where(px, py)) continue;
                    all++;
                    var c = picture.Sample(px, py); uint p = pixels[py * region.Width + px];
                    if (Math.Abs((int)(p >> 16 & 255) - c.R) + Math.Abs((int)(p >> 8 & 255) - c.G) + Math.Abs((int)(p & 255) - c.B) > 6) different++;
                }
                return (double)different / all;
            }
            string Where(int frame, Bitmap picture)
            {
                clip.Frames.Read(frame, pixels);
                int x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0;
                for (int py = 0; py < region.Height; py++) for (int px = 0; px < region.Width; px++)
                    if (picture.Sample(px, py) is var c && Math.Abs((int)(pixels[py * region.Width + px] & 255) - c.B) > 6) (x0, y0, x1, y1) = (Math.Min(x0, px), Math.Min(y0, py), Math.Max(x1, px), Math.Max(y1, py));
                return $"different from {x0}, {y0} to {x1}, {y1} in picture {frame} of {clip.Frames.Count}";
            }
            bool AtClick(int px, int py) => Math.Abs(px - 480) < 30 && Math.Abs(py - 200) < 30;
            Equal(0.0, Share(0, before, (_, _) => true), "the first picture is what was on the screen");
            Equal(0.0, Share(clip.Frames.Count - 1, after, (px, py) => !AtClick(px, py)), "the last picture is what was on the screen, " + Where(clip.Frames.Count - 1, after));
            True(Enumerable.Range(0, clip.Frames.Count).Any(i => clip.Frames.TimeOf(i) > 700 && Share(i, after, AtClick) > 0.05), "the click is marked");
            True(clip.Frames.Duration is > 1800 and < 6000, $"{clip.Frames.Duration} ms");
        });
        await Live("live net: Google translates text and a picture in place", async () =>
        {
            await Target.Set();
            (App.Config.TranslateFrom, App.Config.TranslateTo) = ("auto", "vi");
            var google = App.Config.Translators.First(t => t.Kind == TranslatorKind.Google);
            var text = await Translator.Shared.TranslateAsync(google, "", "Good morning, how are you?", "en", "vi");
            Console.WriteLine("     " + text);
            True(text.Any(c => c > 0x7F) && !text.Contains("morning"), text);
            // It appears inside the open capture. The frame around the region is not compared.
            var inner = new PixelRect(region.X + 16, region.Y + 16, region.Width - 32, region.Height - 32);
            using var original = ScreenCapture.Capture(inner);
            nint overlay = await Select(GlobalAction.Translate, region);
            await Until("the translated picture", () => { using var now = ScreenCapture.Capture(inner); return Difference(original, now) > 0.02; }, 20_000);
            await Task.Delay(600);
            uint before = Win32.GetClipboardSequenceNumber();
            await PostKey(overlay, 13);
            using var translated = await ClipboardImage(before);
            Keep(translated, "translated");
            using var whole = ScreenCapture.Capture(region);
            True(Difference(whole, translated) > 0.02, "the picture on the clipboard is translated");
            await Until("the end", () => !CaptureSession.IsActive);
        });
        await Live("live: the tray icon starts a capture and opens its menu", async () =>
        {
            nint window = await Until("the window of the tray icon", TrayWindow);
            uint id = TrayIcon(window) ?? throw new Exception("Windows does not show the icon");
            const uint tray = 0x8000 + 3;
            var click = App.Config.TrayClick; App.Config.TrayClick = TrayClick.Capture;
            PostMessageW(window, tray, (nint)id, 0x202);
            nint overlay = await Until("the overlay", () => Overlay());
            await PostKey(overlay, 27);
            await Until("the end", () => !CaptureSession.IsActive); App.Config.TrayClick = click;
            PostMessageW(window, tray, (nint)id, 0x205);
            nint menu = await Until("the menu", () => OwnWindow("OpenMSnip Menu"));
            await Until("the keyboard", () => Win32.GetForegroundWindow() == menu); True(PopupWindow() == 0, "Windows shows no menu of its own");
            await PostKey(menu, 27);
            await Until("the end of the menu", () => !PopupMenu.IsOpen);
            // The first entry opens the toolbar, which has to come to the front.
            PostMessageW(window, tray, (nint)id, 0x205);
            menu = await Until("the menu again", () => OwnWindow("OpenMSnip Menu"));
            await Until("the keyboard again", () => Win32.GetForegroundWindow() == menu);
            await PostKey(menu, 40); await PostKey(menu, 13);
            try { await Until("the toolbar in front", () => OwnWindow(MainBar.Title) is not 0 and var bar && Win32.GetForegroundWindow() == bar); } finally { MainBar.CloseWindow(); }
        });
        await Live("live: no icon stays next to the clock at the end, also after the scaling was changed", async () =>
        {
            // What Windows sends to every program then. Only this one gets it here.
            const string message = "TaskbarCreated";
            for (int round = 0; round < 2; round++)
            {
                nint window = await Until("the window of the tray icon", TrayWindow);
                True(TrayIcon(window) is not null, "the icon is there");
                SendMessageW(window, RegisterWindowMessageW(message), 0, 0); SendMessageW(window, RegisterWindowMessageW(message), 0, 0);
                True(TrayIcon(window) is not null, "the icon is still there");
                App.Controller.RemoveTray(); var left = TrayIcon(window);
                App.Controller.CreateTray(); True(left is null, "icon " + left + " stays behind");
            }
        });
        await Live("live: the toolbar and the bar of a pin leave no trace in captures, also after they were away", async () =>
        {
            await Target.Set();
            var region = Target.Region(20, 200, 860, 100);
            using var expected = ScreenCapture.Capture(region);
            void Clean(string when)
            {
                using (var afar = ScreenCapture.Capture(region)) True(Difference(expected, afar) > 0.01, $"{when}: seen from afar");
                using var unseen = Unseen.ForPicture();
                using var seen = ScreenCapture.Capture(region);
                int wrong = 0;
                for (int y = 0; y < seen.Height; y += 2) for (int x = 0; x < seen.Width; x += 2) if (seen.Sample(x, y) != expected.Sample(x, y)) wrong++;
                True(wrong == 0, $"{when}: {wrong} of {seen.Width * seen.Height / 4} points");
            }
            nint Bar() => OwnWindow(MainBar.Title);
            App.Config.ToolbarHintSeen = true;
            App.Config.WindowPlaces["toolbar"] = new WindowPlace(region.X + 5, region.Y + 10, 849, 78);
            try
            {
                MainBar.Open(activate: false); await Until("the toolbar", Bar); await Task.Delay(300); Clean("open");
                for (int i = 0; i < 2; i++)
                {
                    DelayedCapture.Toggle(30, () => { }); await Until("room for the countdown", () => Bar() == 0);
                    DelayedCapture.Cancel(tell: false); await Until("the toolbar again", Bar); await Task.Delay(300); Clean("after it made room");
                }
                Win32.SetForegroundWindow(Bar()); PostMessageW(Bar(), 0x112, 0xF020, 0); await Until("the taskbar", () => MainBar.IsHidden); MainBar.Open(activate: false); await Task.Delay(500); Clean("after it was hidden in the taskbar");
                MainBar.CloseWindow(); await Until("the end", () => !MainBar.IsOpen); MainBar.OpenHidden(); await Task.Delay(200); MainBar.Open(activate: false); await Task.Delay(500); Clean("started in the taskbar");
                MainBar.CloseWindow();

                using var picture = new Bitmap(new PixelSize(400, 120), PixelFormat.Bgra8888);
                var pins = App.Controller.Pins; var pin = pins.Pin(picture, 1, new PixelRect(region.X + 200, region.Bottom + 6, 400, 120));
                for (int i = 0; i < 3; i++)
                {
                    pins.Bar.Enter(pin); await Until("the bar of the pin", () => OwnWindow("OpenMSnip Pin Bar")); await Task.Delay(300);
                    using (Unseen.ForPicture())
                    using (var seen = ScreenCapture.Capture(region))
                    {
                        int black = 0; for (int y = 0; y < seen.Height; y += 2) for (int x = 0; x < seen.Width; x += 2) if (seen.Sample(x, y) == new Rgb(0, 0, 0) && expected.Sample(x, y) != new Rgb(0, 0, 0)) black++;
                        True(black == 0, $"the bar of a pin, time {i + 1}: {black} black points");
                    }
                    pins.Bar.Hide(); await Until("no bar", () => OwnWindow("OpenMSnip Pin Bar") == 0);
                }
            }
            finally { MainBar.CloseWindow(); App.Controller.Pins.CloseAll(); App.Config.WindowPlaces.Remove("toolbar"); }
        });
        await Live("live: a pin that is as large as the screen leaves the toolbar in reach", async () =>
        {
            await Target.Set();
            App.Config.ToolbarHintSeen = true;
            var place = Target.Region(20, 200, 860, 100); App.Config.WindowPlaces["toolbar"] = new WindowPlace(place.X + 5, place.Y + 10, 849, 78);
            try
            {
                MainBar.Open(activate: false); nint bar = await Until("the toolbar", () => OwnWindow(MainBar.Title));
                bool Above(nint one, nint other) { nint at = 0; while ((at = FindWindowExW(0, at, null, null)) != 0) if (at == one || at == other) return at == one; return false; }
                using var picture = new Bitmap(new PixelSize(700, 300), PixelFormat.Bgra8888); picture.Clear(Color.Parse("#3b82f6"));
                var pins = App.Controller.Pins; pins.Pin(picture, 1, Target.Region(60, 100, 700, 300));
                nint pin = await Until("the pin", () => OwnWindow("OpenMSnip Pin")); await Task.Delay(200); True(Above(bar, pin), "a new pin");
                Win32.SetForegroundWindow(pin); await Task.Delay(200); True(Above(bar, pin), "a pin that was clicked");
                var at = pins.All[0].ImageBounds; pins.All[0].MoveTo(at.X + 12, at.Y - 7); pins.All[0].SetZoom(1.1f); await Task.Delay(200); True(Above(bar, pin), "a pin that was moved and made larger");
                Win32.GetWindowRect(pin, out var now); True(now.ToPixelRect() is { } r && r.X < pins.All[0].ImageBounds.X && r.Width > pins.All[0].ImageBounds.Width && pins.All[0].ImageBounds.Width == 770, now.ToPixelRect().ToString());
                pins.ToggleAll(); await Until("no pin", () => OwnWindow("OpenMSnip Pin") == 0); pins.ToggleAll(); await Until("the pin again", () => OwnWindow("OpenMSnip Pin")); await Task.Delay(200); True(Above(bar, pin), "a pin that was hidden");
            }
            finally { MainBar.CloseWindow(); App.Controller.Pins.CloseAll(); Toast.Close(); App.Config.WindowPlaces.Remove("toolbar"); }
        });
        await Live("live: starting with Windows is written and removed", () =>
        {
            var real = Autostart.Key;
            Autostart.Key = @"Software\OpenMSnip.Tests";
            try { True(!Autostart.IsEnabled); Autostart.Set(true); True(Autostart.IsEnabled); Autostart.Set(false); True(!Autostart.IsEnabled); Autostart.Set(false); }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Autostart.Key, false); Autostart.Key = real; }
            return Task.CompletedTask;
        });
        await Live("live: Windows lists the program in the Start menu, where its search looks", async () =>
        {
            var saved = (Shortcut.StartMenu.Folder, App.Config.StartMenuFor);
            Shortcut.StartMenu.Folder = Path.Combine(Shortcut.StartMenu.Folder, "OpenMSnip.Tests");
            try
            {
                Shortcut.StartMenu.Set(true); True(Shortcut.StartMenu.IsThere);
                // An app from the Store, such as the terminal of an assistant, keeps what its programs write in %APPDATA% to itself.
                var place = PlaceOnDisk(Directory.GetFiles(Shortcut.StartMenu.Folder).Single());
                if (!place.StartsWith(Shortcut.StartMenu.Folder, StringComparison.OrdinalIgnoreCase)) throw new SkipException($"Windows cannot see the shortcut, because it was put into {Path.GetDirectoryName(place)}. Start the tests from an ordinary terminal.");
                bool listed = false;
                for (var clock = System.Diagnostics.Stopwatch.StartNew(); !listed && clock.Elapsed.TotalSeconds < 40;)
                {
                    var ask = new System.Diagnostics.ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                    foreach (var a in new[] { "-NoProfile", "-Command", "Get-StartApps -Name OpenMSnip | ForEach-Object AppID" }) ask.ArgumentList.Add(a);
                    using var windows = System.Diagnostics.Process.Start(ask)!;
                    listed = (await windows.StandardOutput.ReadToEndAsync()).Contains(Shortcut.Program, StringComparison.OrdinalIgnoreCase);
                }
                True(listed, "Windows does not list it");
            }
            finally { if (Directory.Exists(Shortcut.StartMenu.Folder)) Directory.Delete(Shortcut.StartMenu.Folder, true); (Shortcut.StartMenu.Folder, App.Config.StartMenuFor) = saved; }
        });
        await Live("live: every window draws its content", async () =>
        {
            await Target.Set();
            using var picture = ScreenCapture.Capture(region);
            await Library.AddPictureAsync(Library.History, picture);
            async Task Check(string title, string name)
            {
                nint window = await Until(title, () => OwnWindow(title));
                await Task.Delay(500);
                Win32.SetWindowPos(window, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOMOVE | Win32.SWP_NOACTIVATE);
                await Task.Delay(150);
                var bounds = Win32.ExtendedFrame(window)!.Value;
                using var image = ScreenCapture.Capture(bounds);
                Keep(image, "window-" + name);
                var colors = new HashSet<Rgb>();
                for (int y = 40; y < image.Height; y += 2) for (int x = 0; x < image.Width; x += 2) colors.Add(image.Sample(x, y));
                True(colors.Count > 30, $"{title}: {colors.Count} colors");
                PostMessageW(window, 0x10, 0, 0);
                await Until("closing " + title, () => Win32.GetWindowRect(window, out _) == 0);
            }
            SettingsView.Show(SettingsPage.Capture); await Check("OpenMSnip", "settings");
            HistoryView.Show(); await Check("Screenshot history", "history");
            CollageView.Show([picture, picture]); await Check("Join pictures", "collage");
            Ocr.OcrView.Show(picture); await Check("Recognized text", "ocr");
            Ocr.LatexView.Show(picture); await Check("Formula to LaTeX", "latex");
            TranslateView.Show(""); await Check("Translate", "translate");
        });
        if (Wants("live mouse: with another program")) await WithOtherProgram();
    }

    static async Task WithOtherProgram()
    {
        var file = Path.Combine(Home, "from the other program.txt");
        File.WriteAllText(file, "x");
        var area = Displays.At(Target.Bounds.X, Target.Bounds.Y).WorkArea;
        OtherProgram? other = null;
        try
        {
            await Live("live mouse: with another program, its selected text is read and replaced", async () =>
            {
                other = await OtherProgram.StartAsync(file, area.X + area.Width - 640, area.Y + area.Height - 420);
                await other.Focus();
                var selection = await SelectionReader.ReadAsync(allowClipboard: true);
                Equal("Selected words in a program", selection?.Text.Trim()); 
                await other.Focus();
                await Application.Current!.Platform.Clipboard.SetTextAsync("kept");
                Equal(null, await TextReplacement.PutAsync(other.Window, selection!, "Replaced words"));
                for (int i = 0; i < 3 && await other.Says("text") != "Replaced words"; i++) if (i == 2) throw new AssertException("the text was not replaced");
                Equal("kept", await Application.Current!.Platform.Clipboard.GetTextAsync(), "the clipboard is put back");
            });
            if (other is null) return;
            await Live("live mouse: with another program, the bar appears above text selected by mouse", async () =>
            {
                s_movedMouse = true;
                using var bar = new SelectionBar();
                await other.Focus();
                await RealDrag(other.At(13, 28), other.At(300, 28), w => w == other.Window);
                nint window = await Until("the bar", () => OwnWindow("OpenMSnip Selection"));
                await Task.Delay(300);
                Win32.GetWindowRect(window, out var r);
                float s = Displays.At(r.Left, r.Top).Scale;
                uint before = Win32.GetClipboardSequenceNumber();
                // Translate, read aloud, search, copy …
                Win32.SetCursorPos(r.Left + (int)((14 + 30 * 3 + 14) * s), (r.Top + r.Bottom) / 2); await Task.Delay(150);
                Mouse(2); await Task.Delay(40); Mouse(4);
                await Until("a copy", () => Win32.GetClipboardSequenceNumber() != before);
                await Task.Delay(100);
                Equal("Replaced words", (await Application.Current!.Platform.Clipboard.GetTextAsync())?.Trim());
            });
            await Live("live mouse: with another program, the bar begins as an icon below the text and opens", async () =>
            {
                s_movedMouse = true;
                (App.Config.SelectionBarPosition, App.Config.SelectionBarCompact) = (BarPosition.Below, true);
                try
                {
                    PixelRect Bounds(nint w) => Win32.GetWindowRect(w, out var r) != 0 ? r.ToPixelRect() : default;
                    foreach (bool keyboard in new[] { false, true })
                    {
                        using var bar = new SelectionBar();
                        await other.Focus();
                        // A drag on text that is selected already would move it. The click ends that, and is not the first one of two.
                        s_placed = null; var (cx, cy) = other.At(13, 28); MoveTo(cx, cy); await Task.Delay(100); Mouse(2); await Task.Delay(40); Mouse(4); await Task.Delay(800);
                        await RealDrag(other.At(13, 28), other.At(300, 28), w => w == other.Window);
                        nint window = await Until("the icon", () => OwnWindow("OpenMSnip Selection"));
                        await Task.Delay(300);
                        var icon = Bounds(window); float s = Displays.At(icon.X, icon.Y).Scale;
                        True(icon.Width == icon.Height && icon.Width < 60 * s && icon.Y > other.At(13, 28).Item2, $"{icon}");
                        if (keyboard) { await Press(Ctrl); await Press(Ctrl); await Until("the keyboard for the bar", () => Win32.GetForegroundWindow() == window); }
                        else Win32.SetCursorPos(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
                        await Task.Delay(300);
                        var full = Bounds(window);
                        True(full.Width > icon.Width * 3 && Math.Abs(full.X + full.Width / 2 - icon.X - icon.Width / 2) <= 2 && Math.Abs(full.Y + full.Height / 2 - icon.Y - icon.Height / 2) <= 2, $"{icon} {full}");
                        using (var picture = ScreenCapture.Capture(full)) Keep(picture, keyboard ? "bar-keyboard" : "bar-hover");
                    }
                }
                finally { (App.Config.SelectionBarPosition, App.Config.SelectionBarCompact) = (BarPosition.Above, false); }
            });
            await Live("live mouse: with another program, files are dragged from the shelf and onto it", async () =>
            {
                s_movedMouse = true;
                foreach (var i in Library.Shelf.Items.ToList()) Library.Shelf.Remove([i.Id]);
                using var picture = Pixels.Render(new PixelSize(200, 100), 1, _ => { }, Color.Parse("#00aa00"));
                await Library.AddPictureAsync(Library.Shelf, picture);
                // Always shown, because the pointer leaves the shelf with every drag.
                App.Config.ShelfTrigger = ShelfTrigger.AlwaysShown; App.Controller.ApplySettings();
                try
                {
                    nint shelf = await Until("the shelf", () => OwnWindow("OpenMSnip Shelf"));
                    await Task.Delay(500);
                    Win32.GetWindowRect(shelf, out var r);
                    float s = Displays.At(r.Left, r.Top).Scale;
                    await RealDrag((r.Left + (int)(80 * s), r.Top + (int)(80 * s)), other.At(100, 200), w => w == other.Window);
                    var dropped = await other.Says("drop");
                    Equal(Library.Shelf.Items[0].Path, dropped); True(File.Exists(dropped));
                    await Task.Delay(300);
                    await RealDrag(other.At(300, 200), ((r.Left + r.Right) / 2, r.Top + (int)(110 * s)), w => w == shelf);
                    await Until("the file on the shelf", () => Library.Shelf.Items.Any(i => i.Path == file));
                    Equal(2, Library.Shelf.Items.Count);
                }
                finally { App.Config.ShelfTrigger = ShelfTrigger.ManualOnly; App.Controller.ApplySettings(); }
                // The small preview after a capture can be dragged as well.
                using var fresh = Pixels.Render(new PixelSize(300, 200), 1, _ => { }, Color.Parse("#aa0000"));
                QuickCard.Show(fresh, 1, null);
                try
                {
                    nint card = await Until("the preview", () => OwnWindow("OpenMSnip Preview"));
                    await Task.Delay(500);
                    Win32.GetWindowRect(card, out var r);
                    await RealDrag(((r.Left + r.Right) / 2, r.Top + (r.Bottom - r.Top) / 3), other.At(100, 200), w => w == other.Window);
                    var dropped = await other.Says("drop");
                    using (var image = AwAUI.Imaging.ImageDecoder.Decode(File.ReadAllBytes(dropped))) Equal((300, 200), (image.Width, image.Height));
                    File.Delete(dropped);
                }
                finally { QuickCard.Close(); }
            });
        }
        finally { other?.Dispose(); }
        await Live("live mouse: the shelf opens at the top edge and closes again", async () =>
        {
            s_movedMouse = true;
            Library.Shelf.AddText("An empty shelf stays closed");
            App.Config.ShelfTrigger = ShelfTrigger.TopEdgeHover;
            try
            {
                var d = Displays.At(Target.Bounds.X, Target.Bounds.Y).Bounds;
                Win32.SetCursorPos(d.X + d.Width / 2, d.Y);
                await Until("the shelf", () => OwnWindow("OpenMSnip Shelf"), 3000);
                Win32.SetCursorPos(d.X + d.Width / 2, d.Y + d.Height / 2);
                await Until("the shelf to close", () => OwnWindow("OpenMSnip Shelf") == 0, 3000);
            }
            finally { App.Config.ShelfTrigger = ShelfTrigger.ManualOnly; }
        });
    }

    /// <summary>Where a file really is.</summary>
    static unsafe string PlaceOnDisk(string file)
    {
        using var handle = File.OpenHandle(file);
        var path = stackalloc char[1024];
        uint length = GetFinalPathNameByHandleW(handle.DangerousGetHandle(), path, 1024, 0);
        True(length is > 4 and < 1024, "the place of the file");
        return new string(path, 4, (int)length - 4); // without the "\\?\" in front
    }

    [LibraryImport("kernel32.dll")] private static unsafe partial uint GetFinalPathNameByHandleW(nint file, char* path, uint length, uint flags);

    static uint? TrayIcon(nint window)
    {
        for (uint i = 0; i < 8; i++)
        {
            var icon = new NOTIFYICONIDENTIFIER { cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(), hWnd = window, uID = i };
            if (Shell_NotifyIconGetRect(ref icon, out _) >= 0) return i;
        }
        return null;
    }

    static nint TrayWindow()
    {
        nint found = 0;
        while ((found = FindWindowExW(0, found, "AwAUIMessageWindow", null)) != 0)
            if (Win32.GetWindowThreadProcessId(found, out uint pid) != 0 && pid == Environment.ProcessId) return found;
        return 0;
    }

    static nint PopupWindow()
    {
        nint found = 0;
        while ((found = FindWindowExW(0, found, "#32768", null)) != 0)
            if (Win32.GetWindowThreadProcessId(found, out uint pid) != 0 && pid == Environment.ProcessId && Win32.IsWindowVisible(found) != 0) return found;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] struct NOTIFYICONIDENTIFIER { public uint cbSize; public nint hWnd; public uint uID; public Guid guidItem; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out RECT rect);
    [DllImport("user32.dll")] static extern nint SendMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint window, ref POINT p);
}
