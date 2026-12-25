using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Ocr;
using OpenMSnip.Recording;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using OpenMSnip.Translation;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class UiTests
{
    /// <summary>A language model on this computer that "translates" by adding a prefix. No test uses the internet.</summary>
    sealed class LocalModel : IDisposable
    {
        readonly HttpListener _listener;
        public string Address { get; }
        public List<string> Requests { get; } = [];
        /// <summary>The answer comes after this.</summary>
        public Task Ready { get; set; } = Task.CompletedTask;

        public LocalModel()
        {
            (_listener, Address) = Listen();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext c;
                    try { c = await _listener.GetContextAsync(); } catch (Exception) { return; }
                    var body = JsonNode.Parse(await new StreamReader(c.Request.InputStream).ReadToEndAsync())!;
                    var content = body["messages"]![1]!["content"]!;
                    var user = content is JsonArray ? "image" : content.ToString();
                    lock (Requests) Requests.Add(user);
                    await Ready;
                    var answer = user == "image" ? "```latex\nE = mc^2\n```" : string.Join("\n", user.Split('\n').Select(l => l.StartsWith("[[") ? l.Insert(l.IndexOf("]]") + 3, "Dịch: ") : "Dịch: " + l));
                    var bytes = Encoding.UTF8.GetBytes(new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = answer } }) }.ToJsonString());
                    c.Response.ContentType = "application/json";
                    await c.Response.OutputStream.WriteAsync(bytes);
                    c.Response.Close();
                }
            });
        }

        /// <summary>Another program can own the port, so several are tried.</summary>
        static (HttpListener, string) Listen()
        {
            for (int left = 20; ; left--)
            {
                var (listener, address) = (new HttpListener(), $"http://localhost:{Random.Shared.Next(20000, 50000)}/");
                listener.Prefixes.Add(address);
                try { listener.Start(); return (listener, address); }
                catch (HttpListenerException) when (left > 0) { listener.Close(); }
            }
        }

        public void Dispose() => _listener.Stop();
    }

    static async Task WaitFor(Func<bool> condition, string what, int seconds = 8)
    {
        for (int i = 0; i < seconds * 25; i++) { if (condition()) { await Frames(120); return; } await Task.Delay(40); }
        throw new AssertException("timed out waiting for " + what);
    }

    /// <summary>Waits for the text in the window, which can take a while on a busy computer.</summary>
    static Task Recognized(HeadlessWindow w) => WaitFor(() => Tree(w).Any(e => e.TextContent is { } t && t.Contains("Characters: ") && !t.EndsWith("Characters: 0")), "the recognized text", 20);

    static Bitmap Article() => Pixels.Render(new PixelSize(620, 300), 1, dc =>
    {
        TextRendering.Layout("Release notes for March", 22, Color.Parse("#1d4ed8"), bold: true).Paint(dc, new Point(24, 18));
        TextRendering.Layout("The new version starts faster and uses less memory on small computers. It also fixes several problems that were reported by users during the last month.", 16, Color.Parse("#1b1f27"), maxWidth: 560).Paint(dc, new Point(24, 64));
        dc.FillRoundRect(new RoundRect(new Rect(24, 200, 160, 44), 8), Color.Parse("#16a34a"));
        TextRendering.Layout("Download now", 16, Color.White, bold: true).Paint(dc, new Point(48, 211));
    }, Color.White);


    static void CloseAll() { foreach (var w in Application.Current!.WindowManager!.Windows.ToList()) w.Close(); }

    private static async partial Task FeatureScenarios()
    {
        using var model = new LocalModel();
        App.Config.Translators = [new TranslatorProfile { Id = "test", Kind = TranslatorKind.OpenAiChat, Name = "Local model", Endpoint = model.Address, Model = "m" }];
        (App.Config.TranslateTo, App.Config.TranslateSecond) = ("vi", "en");

        await TestAsync("ui ocr: Windows reads screen text and the window shows it", async () =>
        {
            var output = await OcrService.RecognizeAsync(Article());
            var text = OcrText.MergeParagraphs(output.Page);
            True(text.Contains("Release notes for March"), text); True(text.Contains("uses less memory on small computers. It also fixes several problems"), text); True(text.Contains("Download now"), text);
            OcrView.Show(Article());
            var w = Newest;
            await Recognized(w);
            Save(w, "ocr-window");
            await Drag(w, new Point(70, 138), new Point(300, 160));
            Save(w, "ocr-selection");
            CloseAll();
        });
        await TestAsync("ui ocr: a QR code is offered as a link", async () =>
        {
            OcrView.Show(QrEncoder.Draw(QrEncoder.Encode("https://example.org/hello"), 6));
            var w = Newest;
            await WaitFor(() => Words(w).Contains("example.org/hello"), "the code", 20); True(Has(w, "Open link"));
            Save(w, "ocr-code");
            CloseAll();
        });
        await TestAsync("ui translate: window", async () =>
        {
            TranslateView.Show("Good morning");
            var w = Newest;
            await WaitFor(() => model.Requests.Contains("Good morning"), "the request");
            await Frames(200);
            Save(w, "translate-window");
            CloseAll();
        });
        await TestAsync("ui translate: a picture is translated in place", async () =>
        {
            await PictureTranslation.RunAsync(Article(), 1, new PixelRect(100, 100, 620, 300), sideBySide: false);
            await Frames(200);
            Equal(1, App.Controller.Pins.Count);
            Save(Newest, "translate-picture");
            App.Controller.Pins.CloseAll();
        });
        await TestAsync("ui latex: window", async () =>
        {
            LatexView.Show(Article());
            var w = Newest;
            await WaitFor(() => model.Requests.Contains("image"), "the request");
            await Frames(300);
            Save(w, "latex-window");
            CloseAll();
        });
        await TestAsync("ui record: controls and clip editor", async () =>
        {
            App.Config.RecordingFormat = RecordingFormat.Mp4;
            var display = new OpenMSnip.Native.Display(1, "test", new PixelRect(0, 0, 1280, 720), new PixelRect(0, 0, 1280, 680), 1, true);
            _ = new RecordingSession(display, new PixelRect(100, 100, 640, 360), _ => { });
            await Frames(150);
            Save(Newest, "record-bar");
            RecordingSession.CancelCurrent();

            using var picture = Desktop(640, 360);
            var scene = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(ImageActions.OpaqueBgra(picture)).ToArray();
            var spool = new FrameSpool(640, 360);
            for (int i = 0; i < 60; i++)
            {
                uint[] p = [.. scene];
                for (int y = 150; y < 200; y++) p.AsSpan(y * 640 + i * 9, 50).Fill(0xFFE02020);
                spool.Add(p, i * 50);
            }
            spool.Finish(3000);
            ClipEditor.Show(new Clip(spool, []));
            var w = Newest;
            await Frames(500);
            Save(w, "record-editor");
            await Press(w, PhysicalKey.Space);
            await Drag(w, At(w, 0), At(w, 0.25f)); await Drag(w, At(w, 1), At(w, 0.8f));
            await Frames(200);
            Save(w, "record-trimmed");
            long pressed = Environment.TickCount64;
            await Press(w, PhysicalKey.KeyS, KeyModifiers.Control);
            True(Environment.TickCount64 - pressed < 700, $"saving blocked the window for {Environment.TickCount64 - pressed} ms");
            await WaitFor(() => Directory.Exists(App.Config.SaveDirectory) && Directory.GetFiles(App.Config.SaveDirectory!, "*.mp4").Length == 1, "the saved video", 20);
            await Frames(300);
            CloseAll();
        });
        await TestAsync("ui vietnamese: pages in Vietnamese", async () =>
        {
            L.SetLanguage(AppLanguage.Vietnamese);
            App.Config.HotKeysEnabled = true;
            foreach (var page in Enum.GetValues<SettingsPage>()) { SettingsView.Show(page); await Frames(200); Save(Newest, "vi-" + page.ToString().ToLowerInvariant()); }
            App.Config.HotKeysEnabled = false;
            CloseAll();
            var (w, _) = await OpenCapture();
            await Drag(w, new Point(200, 150), new Point(900, 450));
            Save(w, "vi-capture");
            await Press(w, PhysicalKey.Escape); await Press(w, PhysicalKey.Escape);
            L.SetLanguage(AppLanguage.English);
        });
        await TestAsync("ui settings: every page opens, and keys can be recorded", async () =>
        {
            App.Config.Translators.Add(new TranslatorProfile { Id = "claude", Kind = TranslatorKind.Anthropic, Name = "Claude", Endpoint = "https://api.anthropic.com/v1", Model = "claude-haiku-5-5" });
            foreach (var page in Enum.GetValues<SettingsPage>())
            {
                SettingsView.Show(page);
                await Frames(250);
                Save(Newest, "settings-" + page.ToString().ToLowerInvariant());
            }
            SettingsView.Show(SettingsPage.Shortcuts);
            var w = Newest;
            await Frames(200);
            var before = App.Config.HotKey(GlobalAction.Capture);
            await Push(w, "Region Screenshot: ");
            await Frames(200);
            Save(w, "settings-recording-key");
            await Press(w, PhysicalKey.KeyD, KeyModifiers.Alt);
            Save(w, "settings-key-moved");
            Equal(new KeyCombo(PhysicalKey.KeyD, KeyModifiers.Alt), App.Config.HotKey(GlobalAction.Capture)!.Value); True(App.Config.HotKey(GlobalAction.Translate) is null, "the previous owner lost the key"); True(before is not null);
            App.Config.HotKeys.Clear();
            CloseAll();
        });
        await TestAsync("ui update: from the check to the installer", async () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-update").FullName;
            var saved = (Updater.Http, Updater.Target, Updater.Install, Updater.Busy, UpdateInstaller.Folder, Updater.Replaceable);
            string answer = UpdateTests.Json("v0.0.1"), installed = "";
            bool busy = true, damaged = false;
            var zip = UpdateTests.Package("9.1.0", ("LICENSE", "x"));
            try
            {
                UpdateInstaller.Folder = Path.Combine(root, "update"); Updater.Replaceable = false;
                (Updater.Target, Updater.Busy, Updater.Install) = (Directory.CreateDirectory(Path.Combine(root, "app")).FullName, () => busy, (p, _) => installed = p);
                Updater.Http = new HttpClient(new UpdateTests.Server(u => u.AbsoluteUri == UpdateFeed.LatestRelease ? System.Text.Encoding.UTF8.GetBytes(answer) : damaged ? [.. zip.Reverse()] : zip));
                SettingsView.Show(SettingsPage.About); await Frames(200); Save(Newest, "update-idle");
                await Updater.CheckAsync(); True(Updater.State is UpdateState.Current);
                answer = UpdateTests.Json("v9.1.0", digest: "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(zip)), size: zip.Length);
                await Updater.CheckAsync(); True(Updater.State is UpdateState.Available { Offer.Version: "9.1.0" }); True(!Updater.CanInstall, "a copy built from source");
                await Frames(200); Save(Newest, "update-source");
                File.WriteAllText(Path.Combine(Updater.Target, "OpenMSnip.exe"), ""); File.WriteAllText(Path.Combine(Updater.Target, UpdateInstaller.Manifest), "OpenMSnip.exe");
                True(!Updater.CanInstall, "a development build"); Updater.Replaceable = true; True(Updater.CanInstall); damaged = true;
                await Updater.DownloadAsync(); True(Updater.State is UpdateState.Failed { Message.Length: > 0, Offer.Version: "9.1.0" }); Equal("", installed);
                await Frames(200); Save(Newest, "update-failed"); damaged = false;
                await Updater.CheckAsync(); await Frames(200); Save(Newest, "update-available");
                await Updater.DownloadAsync(); True(Updater.State is UpdateState.Ready { Offer.Version: "9.1.0" }); Equal("", installed, "waits for the recording");
                await Frames(200); Save(Newest, "update-ready");
                Updater.Restart(); Equal("", installed); busy = false; Updater.Restart(); True(File.Exists(Path.Combine(installed, "OpenMSnip.exe")));
            }
            finally
            {
                CloseAll(); Updater.Reset();
                (Updater.Http, Updater.Target, Updater.Install, Updater.Busy, UpdateInstaller.Folder, Updater.Replaceable) = saved;
                Directory.Delete(root, true);
            }
        });
        await TestAsync("ui update: a new release installs itself while nobody uses the computer", async () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-update").FullName;
            var saved = (Updater.Http, Updater.Target, Updater.Install, Updater.Busy, UpdateInstaller.Folder, Updater.Replaceable);
            var savedAuto = (AutoUpdate.SinceInput, AutoUpdate.Alone, AutoUpdate.Metered, AutoUpdate.FullScreen);
            var zip = UpdateTests.Package("9.1.0", ("LICENSE", "x"));
            string answer = UpdateTests.Json("v9.1.0", digest: "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(zip)), size: zip.Length);
            bool busy = false, alone = true, metered = true, damaged = false, film = false; var idle = TimeSpan.FromHours(1); int packages = 0;
            List<string> installed = [];
            async Task Step() { await AutoUpdate.StepAsync(); await Frames(100); }
            try
            {
                UpdateInstaller.Folder = Path.Combine(root, "update");
                (Updater.Target, Updater.Replaceable, Updater.Busy) = (Directory.CreateDirectory(Path.Combine(root, "app")).FullName, true, () => busy);
                File.WriteAllText(Path.Combine(Updater.Target, "OpenMSnip.exe"), ""); File.WriteAllText(Path.Combine(Updater.Target, UpdateInstaller.Manifest), "OpenMSnip.exe");
                Updater.Install = (_, arguments) => installed.Add(string.Join(' ', arguments));
                Updater.Http = new HttpClient(new UpdateTests.Server(u =>
                {
                    if (u.AbsoluteUri == UpdateFeed.LatestRelease) return System.Text.Encoding.UTF8.GetBytes(answer);
                    packages++; return damaged ? [.. zip.Reverse()] : zip;
                }));
                (AutoUpdate.SinceInput, AutoUpdate.Alone, AutoUpdate.Metered, AutoUpdate.FullScreen) = (() => idle, () => alone, () => metered, () => film);
                Updater.Reset(); Toast.Close(); App.Config.UpdateTried = "";
                Toast.Show("Of something before", seconds: 60); CloseAll(); True(Toast.Current == 0, "a message whose window is gone does not count");
                // Either switch keeps it from doing anything.
                (App.Config.LookForUpdates, App.Config.InstallUpdates) = (false, true); await Step(); True(Updater.State is UpdateState.Idle);
                (App.Config.LookForUpdates, App.Config.InstallUpdates) = (true, false); await Step(); True(Updater.State is UpdateState.Idle);
                App.Config.InstallUpdates = true;
                await Step(); True(Updater.State is UpdateState.Available, "it looks without a window");
                await Step(); Equal(0, packages, "not over a connection that costs money");
                Updater.Reset(); (metered, damaged) = (false, true);
                await Step(); await Step(); True(Updater.State is UpdateState.Available, "a failed download is not worth a message"); Equal(1, packages);
                await Step(); Equal(1, packages, "and is not repeated at once");
                Updater.Reset(); damaged = false;
                await Step(); await Step(); True(Updater.State is UpdateState.Ready); Equal(0, installed.Count);
                busy = true; await Step(); Equal(0, installed.Count, "a recording"); busy = false;
                True(Toast.Current == 0, "nobody is there to read a message");
                // Whoever works without a break learns of it once, and not in the middle of something else.
                idle = TimeSpan.FromSeconds(20); film = true; await Step(); True(Toast.Current == 0, "a film"); film = false; busy = true; await Step(); True(Toast.Current == 0, "a recording"); busy = false;
                Toast.Show("Something else", seconds: 60); await Step(); Equal("Something else", Message(), "another message stays"); Toast.Close();
                foreach (var language in (AppLanguage[])[AppLanguage.Vietnamese, AppLanguage.English])
                {
                    L.SetLanguage(language); AutoUpdate.Reset(); await Step(); Save(Window("OpenMSnip"), "update-message-" + language); Toast.Close();
                }
                AutoUpdate.Reset(); await Step(); True(Message().Contains("Version 9.1.0 is ready"), Message()); Equal(0, installed.Count, "somebody works");
                await Push(Window("OpenMSnip"), "Close"); await Step(); True(Toast.Current == 0, "it is said once");
                AutoUpdate.Reset(); MainBar.OpenHidden(); await Step(); await Push(Window("OpenMSnip"), "Restart and install"); Equal("--toolbar-hidden", installed.Single()); Equal("", App.Config.UpdateTried); installed.Clear(); CloseAll(); await Frames();
                idle = TimeSpan.FromHours(1);
                alone = false; await Step(); Equal(0, installed.Count, "an open picture");
                SettingsView.Show(SettingsPage.About); await Frames(200); Save(Newest, "update-automatic"); CloseAll();
                alone = true; await Step(); Equal("--background", installed.Single()); Equal("9.1.0", App.Config.UpdateTried);
                await Step(); Equal(1, installed.Count, "a release that does not install is tried once");
                // The toolbar comes back as it was.
                foreach (var (open, expected) in new (Action, string)[] { (() => MainBar.Open(activate: false), "--toolbar"), (MainBar.OpenHidden, "--toolbar-hidden") })
                {
                    open(); await Frames(); App.Config.UpdateTried = ""; await Step(); Equal(expected, installed[^1]); CloseAll(); await Frames();
                }
                bool told = false; AutoUpdate.Tell(() => told = true); await Frames(2300); True(!told, "nobody is there to read it");
                idle = TimeSpan.Zero; await WaitFor(() => told, "the message", 4);
            }
            finally
            {
                (App.Config.LookForUpdates, App.Config.UpdateTried) = (false, ""); CloseAll(); Updater.Reset();
                (Updater.Http, Updater.Target, Updater.Install, Updater.Busy, UpdateInstaller.Folder, Updater.Replaceable) = saved;
                (AutoUpdate.SinceInput, AutoUpdate.Alone, AutoUpdate.Metered, AutoUpdate.FullScreen) = savedAuto;
                Directory.Delete(root, true);
            }
        });
        Test("ui program place: out of the temporary folder of a browser", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-place").FullName;
            var saved = (ProgramPlace.Folder, ProgramPlace.Program, ProgramPlace.Launch, Shortcut.StartMenu.Folder, Shortcut.Desktop.Folder, Autostart.Key, LinkScheme.Key);
            string download = Path.Combine(root, "download", "OpenMSnip.exe"), home = Path.Combine(root, "programs", "OpenMSnip.exe"), shortcut = Path.Combine(root, "OpenMSnip.lnk"), icon = Path.Combine(root, "desktop", "OpenMSnip.lnk");
            string windows = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
            List<string> started = [];
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(download)!); File.WriteAllText(download, "one"); File.WriteAllText(download + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
                (ProgramPlace.Folder, ProgramPlace.Launch, Shortcut.StartMenu.Folder, Shortcut.Desktop.Folder) = (Path.GetDirectoryName(home)!, (program, args) => started.Add($"{program} {string.Join(' ', args)}"), root, Path.GetDirectoryName(icon)!);
                (Autostart.Key, LinkScheme.Key) = (@"Software\OpenMSnip.Tests\Run", @"Software\OpenMSnip.Tests\Scheme");
                ProgramPlace.Program = windows; True(!ProgramPlace.MoveIn([]) && !Directory.Exists(ProgramPlace.Folder), "a program that somebody has put somewhere stays there");
                ProgramPlace.Program = download; True(!ProgramPlace.MoveIn(["--data", "x"]) && !ProgramPlace.MoveIn(["--allow-second"]) && !File.Exists(home), "copies for tests");
                using (var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Autostart.Key)) run.SetValue("OpenMSnip", $"\"{download}\" --background");
                using (var link = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(LinkScheme.Key + @"\shell\open\command")) link.SetValue(null, $"\"{download}\" --link \"%1\"");
                True(ProgramPlace.MoveIn(["--capture"])); Equal($"{home} --capture", started.Single()); Equal("one", File.ReadAllText(home)); True(File.Exists(shortcut) && File.Exists(icon)); True(!File.Exists(home + ":Zone.Identifier"));
                using (var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Autostart.Key)!) Equal($"\"{home}\" --background", run.GetValue("OpenMSnip"));
                using (var link = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(LinkScheme.Key + @"\shell\open\command")!) Equal($"\"{home}\" --link \"%1\"", link.GetValue(null));
                ProgramPlace.Program = home; True(!ProgramPlace.MoveIn([]), "it has arrived");
                // The next download replaces an older copy, and leaves the shortcuts that somebody has removed alone.
                ProgramPlace.Program = download; File.WriteAllText(download, "two"); File.Delete(shortcut); File.Delete(icon);
                True(ProgramPlace.MoveIn([])); Equal("two", File.ReadAllText(home)); True(!File.Exists(shortcut) && !File.Exists(icon));
                File.WriteAllText(download, "three"); using (File.Open(home, FileMode.Open, FileAccess.Read, FileShare.Read)) True(ProgramPlace.MoveIn([]), "the running copy gets the command"); Equal("two", File.ReadAllText(home));
                File.Copy(windows, home, true); long length = new FileInfo(home).Length; True(ProgramPlace.MoveIn([])); Equal(length, new FileInfo(home).Length, "a newer copy stays");
                Equal(1, Directory.GetFiles(ProgramPlace.Folder).Length, "nothing is left over"); Equal(4, started.Count);
                ProgramPlace.Folder = Path.Combine(download, "impossible"); True(!ProgramPlace.MoveIn([]), "it runs where it is"); Equal(4, started.Count);
            }
            finally
            {
                (ProgramPlace.Folder, ProgramPlace.Program, ProgramPlace.Launch, Shortcut.StartMenu.Folder, Shortcut.Desktop.Folder, Autostart.Key, LinkScheme.Key) = saved;
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\OpenMSnip.Tests", false); Directory.Delete(root, true);
            }
        });
        Test("ui program place: a newer copy takes over the start with Windows and the links of an older one", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-newer").FullName;
            var saved = (ProgramPlace.Program, Autostart.Key, LinkScheme.Key);
            string windows = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");
            string old = Path.Combine(root, "old", "OpenMSnip.exe"), newer = Path.Combine(root, "newer", "OpenMSnip.exe"), gone = Path.Combine(root, "gone", "OpenMSnip.exe"), here = Path.Combine(Path.GetPathRoot(root)!, "Tools", "OpenMSnip.exe");
            try
            {
                foreach (var file in (string[])[old, newer]) Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                // A file without a version counts as an old one, and Windows is newer than this program.
                File.WriteAllText(old, "old"); File.Copy(windows, newer);
                (Autostart.Key, LinkScheme.Key) = (@"Software\OpenMSnip.Tests\Run", @"Software\OpenMSnip.Tests\Scheme");
                ProgramPlace.Program = here;
                ProgramPlace.TakeOver(); True(Entries() is (null, null), "what is off stays off");
                Write(old); ProgramPlace.TakeOver(); Equal(($"\"{here}\" --background", $"\"{here}\" --link \"%1\""), Entries());
                Write(gone); ProgramPlace.TakeOver(); Equal(($"\"{here}\" --background", $"\"{here}\" --link \"%1\""), Entries());
                Write(newer); ProgramPlace.TakeOver(); Equal(($"\"{newer}\" --background", $"\"{newer}\" --link \"%1\""), Entries());
                ProgramPlace.Program = Path.Combine(root, "OpenMSnip.exe"); Write(old); ProgramPlace.TakeOver(); Equal(($"\"{old}\" --background", $"\"{old}\" --link \"%1\""), Entries());
            }
            finally
            {
                (ProgramPlace.Program, Autostart.Key, LinkScheme.Key) = saved;
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\OpenMSnip.Tests", false); Directory.Delete(root, true);
            }

            static void Write(string program)
            {
                using var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Autostart.Key); run.SetValue("OpenMSnip", $"\"{program}\" --background");
                using var link = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(LinkScheme.Key + @"\shell\open\command"); link.SetValue(null, $"\"{program}\" --link \"%1\"");
            }
            static (string? Run, string? Link) Entries()
            {
                using var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Autostart.Key);
                using var link = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(LinkScheme.Key + @"\shell\open\command");
                return (run?.GetValue("OpenMSnip") as string, link?.GetValue(null) as string);
            }
        });
        Test("ui start menu and desktop: shortcuts are written once, follow the program, and stay away when removed", () =>
        {
            var root = Directory.CreateTempSubdirectory("openmsnip-shortcuts").FullName;
            Shortcut menu = Shortcut.StartMenu, desktop = Shortcut.Desktop;
            var saved = (menu.Folder, desktop.Folder, Shortcut.Program, App.Config.StartMenuFor, App.Config.DesktopFor);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows), first = Path.Combine(windows, "notepad.exe"), second = Path.Combine(windows, "explorer.exe");
            static bool Leads(Shortcut shortcut, string program) => File.ReadAllBytes(Path.Combine(shortcut.Folder, "OpenMSnip.lnk")) is var bytes && new[] { System.Text.Encoding.Unicode, System.Text.Encoding.ASCII }.Any(e => bytes.AsSpan().IndexOf(e.GetBytes(Path.GetFileName(program))) >= 0);
            try
            {
                (menu.Folder, desktop.Folder, Shortcut.Program, App.Config.StartMenuFor, App.Config.DesktopFor) = (Path.Combine(root, "menu"), Path.Combine(root, "desktop"), Path.Combine(Path.GetTempPath(), "OpenMSnip.exe"), "", "");
                Shortcut.Refresh(); True(!menu.IsThere && !desktop.IsThere, "a copy in the temporary folder");
                Shortcut.Program = first; Shortcut.Refresh(); True(Leads(menu, first) && Leads(desktop, first)); Equal(first, App.Config.StartMenuFor); Equal(first, App.Config.DesktopFor);
                Shortcut.Program = second; Shortcut.Refresh(); True(Leads(menu, second) && Leads(desktop, second), "the program was moved");
                // Each has a switch of its own.
                menu.Set(false); Shortcut.Refresh(); True(!menu.IsThere && desktop.IsThere);
                Shortcut.Program = first; Shortcut.Refresh(); True(!menu.IsThere, "removed is removed, also after a move"); True(Leads(desktop, first));
                menu.Set(true); desktop.Set(false); Shortcut.Refresh(); True(Leads(menu, first) && !desktop.IsThere);
                // Somebody who has 0.2.1 has the entry in the Start menu, but was never given the icon.
                App.Config.DesktopFor = ""; menu.Set(false); Shortcut.Refresh(); True(!menu.IsThere && Leads(desktop, first));
                // A folder that cannot be written to is no reason to stop.
                File.WriteAllText(Path.Combine(root, "file"), ""); (desktop.Folder, App.Config.DesktopFor) = (Path.Combine(root, "file"), ""); Shortcut.Refresh(); True(!desktop.IsThere); Equal("", App.Config.DesktopFor);
            }
            finally { (menu.Folder, desktop.Folder, Shortcut.Program, App.Config.StartMenuFor, App.Config.DesktopFor) = saved; Directory.Delete(root, true); }
        });
        await TestAsync("ui shelf: shelf, history, preview card and collage", async () =>
        {
            s_platform.DefaultScale = 1;
            await OpenMSnip.Shelf.Library.AddPictureAsync(OpenMSnip.Shelf.Library.Shelf, Article());
            await OpenMSnip.Shelf.Library.AddPictureAsync(OpenMSnip.Shelf.Library.Shelf, Desktop(1280, 720));
            App.Controller.AddTextToShelf("A note that was selected in another program");
            for (int i = 0; i < 4; i++) await OpenMSnip.Shelf.Library.AddPictureAsync(OpenMSnip.Shelf.Library.History, i % 2 == 0 ? Article() : Desktop(1280, 720));
            using var shelf = new OpenMSnip.Shelf.ShelfWindow();
            shelf.Toggle(); shelf.ToggleKept();
            var w = Newest;
            await Frames(600);
            await Click(w, new Point(240, 100));
            Save(w, "shelf");
            shelf.Toggle(); True(!shelf.IsOpen);
            OpenMSnip.Shelf.HistoryView.Show();
            w = Newest;
            await Frames(600);
            Pointer(w, RawPointerEventType.Move, new Point(100, 100));
            await Frames(150);
            Save(w, "history");
            OpenMSnip.Shelf.QuickCard.Show(Article(), 1, null);
            await Frames(200);
            Save(Newest, "quick-card");
            OpenMSnip.Shelf.QuickCard.Close();
            OpenMSnip.Shelf.CollageView.Show([Article(), Desktop(1280, 720), Article()]);
            w = Newest;
            await Frames(1200);
            Save(w, "collage");
            CloseAll();
        });
        await TestAsync("ui redact: private data is covered in one step", async () =>
        {
            s_platform.DefaultScale = 1;
            var shot = Pixels.Render(new PixelSize(1280, 720), 1, dc =>
            {
                TextRendering.Layout("Contact: maria.example@example.com", 20, Color.Black).Paint(dc, new Point(220, 160));
                TextRendering.Layout("Nothing private in this line", 20, Color.Black).Paint(dc, new Point(220, 210));
            }, Color.White);
            CaptureResult? result = null;
            var display = new OpenMSnip.Native.Display(1, "test", new PixelRect(0, 0, 1280, 720), new PixelRect(0, 0, 1280, 680), 1, true);
            CaptureSession.Start(null, r => result = r, [(display, shot)], []);
            await Frames(150);
            var w = Newest;
            await Drag(w, new Point(200, 130), new Point(980, 300));
            Save(w, "redact-before");
            await Press(w, PhysicalKey.KeyM);
            await Push(w, "Covers e-mail addresses");
            await Frames(1500);
            Save(w, "redact-after");
            await Press(w, PhysicalKey.Enter);
            Equal(1, result!.Items.Count); var cover = (Annotation.Shape)result.Items[0]; True(cover.Kind == ToolKind.Mosaic && cover.Box.X > 280 && cover.Box.Y < 170, cover.Box.ToString());
        });
        await TestAsync("ui selection: links and paths are recognized", () =>
        {
            Equal("https://www.example.com/a", SelectedText.LinkIn(" www.example.com/a ")); True(SelectedText.LinkIn("not a link") is null); True(SelectedText.LinkIn("javascript:alert(1)") is null);
            var file = Path.Combine(AppConfig.Directory, "x.txt"); Directory.CreateDirectory(AppConfig.Directory); File.WriteAllText(file, "");
            Equal(new SelectedThing.Document(file, null), SelectedText.PathIn($"\"{file}\"")); True(SelectedText.PathIn(@"\\server\share\x") is null);
            return Task.CompletedTask;
        });
    }
}
