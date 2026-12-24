using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Shortcuts, the command line and the settings file, without windows.</summary>
public static class ShellTests
{
    const int Ctrl = 0xA2, Shift = 0xA0, Alt = 0xA4, A = 0x41, B = 0x42;
    static readonly KeyCombo s_ctrlTwice = new(PhysicalKey.ControlLeft, KeyModifiers.None, true), s_altATwice = new(PhysicalKey.KeyA, KeyModifiers.Alt, true);

    /// <summary>Plays key events, positive codes for pressing and negative ones for releasing, and returns what they completed.</summary>
    static List<KeyCombo> Play(params ReadOnlySpan<(int Key, int Time)> events)
    {
        var taps = new DoubleTap([s_ctrlTwice, s_altATwice, new(PhysicalKey.F9, KeyModifiers.None, true)]);
        List<KeyCombo> found = [];
        foreach (var (key, time) in events) if (key == 0) taps.Interrupt(); else if (taps.Key(Math.Abs(key), key > 0, 10_000 + time) is { } hit) found.Add(hit);
        return found;
    }

    public static async Task RunAsync()
    {
        Test("double tap: a modifier alone, twice and quickly", () =>
        {
            Equal(s_ctrlTwice, Play((Ctrl, 0), (-Ctrl, 80), (Ctrl, 200), (-Ctrl, 280)).Single());
            Equal(s_ctrlTwice, Play((Ctrl, 0), (Ctrl, 30), (Ctrl, 60), (-Ctrl, 80), (0xA3, 200), (-0xA3, 280)).Single(), "repeats count once, and either side will do");
            Equal(0, Play((Ctrl, 0), (-Ctrl, 80), (Ctrl, 900), (-Ctrl, 980)).Count, "too slow");
            Equal(0, Play((Ctrl, 0), (-Ctrl, 400), (Ctrl, 450), (-Ctrl, 500)).Count, "held for too long");
            Equal(0, Play((Ctrl, 0), (B, 20), (-B, 40), (-Ctrl, 60), (Ctrl, 120), (B, 140), (-B, 160), (-Ctrl, 180)).Count, "part of other shortcuts");
            Equal(0, Play((Ctrl, 0), (-Ctrl, 60), (B, 90), (-B, 110), (Ctrl, 140), (-Ctrl, 200)).Count, "another key in between");
            Equal(0, Play((Ctrl, 0), (0, 20), (-Ctrl, 60), (Ctrl, 120), (0, 140), (-Ctrl, 180)).Count, "clicks with Ctrl");
            Equal(0, Play((Ctrl, 0), (Shift, 20), (-Ctrl, 60), (-Shift, 70), (Ctrl, 120), (Shift, 130), (-Shift, 150), (-Ctrl, 180)).Count, "two modifiers");
            Equal(0, Play((Shift, 0), (-Shift, 60), (Shift, 120), (-Shift, 180)).Count, "nobody asked for Shift");
            Equal(1, Play((Ctrl, 0), (-Ctrl, 60), (Ctrl, 120), (-Ctrl, 180), (Ctrl, 240), (-Ctrl, 300)).Count, "three times is still once");
        });
        Test("double tap: a combination twice", () =>
        {
            Equal(s_altATwice, Play((Alt, 0), (A, 30), (A, 60), (-A, 90), (A, 200), (-A, 230), (-Alt, 260)).Single());
            Equal(s_altATwice, Play((Alt, 0), (A, 30), (-Alt, 60), (-A, 90), (Alt, 150), (A, 200)).Single(), "with the modifier let go in between, in any order");
            Equal(0, Play((Alt, 0), (A, 30), (-A, 90), (A, 700)).Count); Equal(0, Play((A, 30), (-A, 90), (A, 200)).Count, "typing");
            Equal(0, Play((Alt, 0), (Shift, 10), (A, 30), (-A, 90), (A, 200)).Count, "one modifier more");
            Equal(PhysicalKey.F9, Play((0x78, 0), (-0x78, 50), (0x78, 150)).Single().Key);
        });
        Test("shortcuts: text form of double presses and more keys", () =>
        {
            foreach (var (text, shown) in new[] { ("Alt+KeyA*2", "Alt+A ×2"), ("ControlLeft*2", "Ctrl ×2"), ("F13", "F13"), ("Ctrl+Semicolon", "Ctrl+;"), ("Ctrl+Digit1", "Ctrl+1") })
            { True(KeyCombo.TryParse(text, out var k), text); Equal(text, k.ToString()); Equal(shown, k.Display); True(k.IsValidGlobal, text); }
            foreach (var text in new[] { "KeyA", "Shift+KeyA", "ControlLeft", "Alt+ControlLeft*2", "KeyA*2", "Ctrl+Semicolon*2" }) { True(KeyCombo.TryParse(text, out var k), text); True(!k.IsValidGlobal, text); }
            // A file that was changed by hand must not take a letter away from all programs.
            var c = AppConfig.Parse("""{"hotKeys":{"Ocr":"KeyE","Pin":"ShiftLeft*2","Record":null},"canvasKeyOverrides":{"Copy":"1","Pin":";"}}""");
            Equal(HotKeyPresets.Default(HotKeyPreset.AltLetters, GlobalAction.Ocr), c.HotKey(GlobalAction.Ocr)); Equal("Shift ×2", c.HotKey(GlobalAction.Pin)!.Value.Display); True(c.HotKey(GlobalAction.Record) is null);
            Equal('c', CanvasKeys.Key(c.CanvasKeyOverrides, CanvasAction.Copy)); Equal(CanvasAction.Pin, CanvasKeys.Find(c.CanvasKeyOverrides, PhysicalKey.Semicolon));
        });
        Test("shortcuts: what others need is known, and suggestions stay clear of it", () =>
        {
            static ShortcutRisk Risk(string text) { True(KeyCombo.TryParse(text, out var k)); return ShortcutAdvice.Of(k); }
            Equal(ShortcutRisk.Essential, Risk("Ctrl+KeyC")); Equal(ShortcutRisk.Essential, Risk("Ctrl+KeyV")); Equal(ShortcutRisk.UsedByPrograms, Risk("Ctrl+KeyT")); Equal(ShortcutRisk.UsedByPrograms, Risk("Ctrl+Shift+KeyV")); Equal(ShortcutRisk.OwnedByWindows, Risk("Alt+Tab"));
            Equal(ShortcutRisk.None, Risk("Alt+KeyA")); Equal(ShortcutRisk.None, Risk("Ctrl+KeyC*2"));
            foreach (var preset in Enum.GetValues<HotKeyPreset>()) foreach (var action in Enum.GetValues<GlobalAction>()) if (HotKeyPresets.Default(preset, action) is { } k) True(ShortcutAdvice.Of(k) < ShortcutRisk.Essential, k.Display);
            var config = new AppConfig();
            Equal("Alt+G", ShortcutAdvice.Suggest(config, _ => true)!.Value.Display); Equal("Alt+C", ShortcutAdvice.Suggest(config, k => k.Key > PhysicalKey.KeyB && k.Key is not (PhysicalKey.KeyG or PhysicalKey.KeyZ))!.Value.Display);
            Equal("Ctrl+Alt+A", ShortcutAdvice.Suggest(config, k => k.Modifiers != KeyModifiers.Alt)!.Value.Display); True(ShortcutAdvice.Suggest(config, _ => false) is null);
        });
        Test("command line: only known words, in every spelling", () =>
        {
            static GlobalAction? Of(string text) => (StartCommands.FromArgument(text) as StartCommand.Run)?.Action;
            Equal(GlobalAction.Capture, Of("--capture")); Equal(GlobalAction.Capture, Of("--enter=capture")); Equal(GlobalAction.SilentOcr, Of("--ENTER=Silent_OCR")); Equal(GlobalAction.LongShot, Of("--longshot")); Equal(GlobalAction.TranslateReplace, Of("--translate-replace"));
            True(StartCommands.FromArgument("--settings") is StartCommand.Settings); True(StartCommands.FromArgument("--background") is StartCommand.Idle);
            Equal(new StartCommand.Home(Quiet: true), StartCommands.FromArgument("--toolbar")); Equal(new StartCommand.Home(Quiet: true, Hidden: true), StartCommands.FromArgument("--toolbar-hidden"));
            foreach (var bad in new[] { "", "--", "capture", "-capture", "--enter=", "--enter", "--capture now", "--data", "--allow-second", "--apply-update", "--quit", "--" + new string('a', 500), "C:\\picture.png" }) True(StartCommands.FromArgument(bad) is null, bad);
            // Every function can be started.
            foreach (var action in Enum.GetValues<GlobalAction>()) True(Of("--" + action switch { GlobalAction.TextTranslate => "text-translate", GlobalAction.TranslateReplace => "translate-replace", GlobalAction.DelayedCapture => "delay", GlobalAction.ToggleShelf => "shelf", GlobalAction.TogglePins => "pins", GlobalAction.RepeatCapture => "repeat", GlobalAction.SilentOcr => "silent-ocr", _ => action.ToString() }) == action, action.ToString());
        });
        Test("command line: links reach only what the user finishes by hand", () =>
        {
            True(StartCommands.FromLink("openmsnip://capture") is StartCommand.Run { Action: GlobalAction.Capture }); True(StartCommands.FromLink("OpenMSnip://Record/") is StartCommand.Run { Action: GlobalAction.Record }); True(StartCommands.FromLink("openmsnip://settings") is StartCommand.Settings);
            foreach (var bad in new[] { "openmsnip://fullscreen", "openmsnip://pin", "openmsnip://translate-replace", "openmsnip://text-translate", "openmsnip://repeat", "openmsnip://idle", "openmsnip:capture", "openmsnip://capture/x", "openmsnip://capture?a=1", "openmsnip://capture#x", "openmsnip://me@capture", "openmsnip://capture:80", "https://capture", "file:///c:/capture", "capture", "openmsnip://" + new string('a', 500) })
                True(StartCommands.FromLink(bad) is null, bad);
            // What stands behind a link is dropped before anything reads it.
            Equal("--link|openmsnip://capture", string.Join("|", StartCommands.Message(["--link", "openmsnip://capture", "--data", @"\\server\share", "--fullscreen"])));
            Equal("--ocr", string.Join("|", StartCommands.Message(["--data", "x", "--ocr", "--capture"]))); Equal("--home", string.Join("|", StartCommands.Message(["--data", "x"]))); True(StartCommands.Read(StartCommands.Message([]), false) is StartCommand.Home);
            True(StartCommands.Read([], false) is StartCommand.Home); True(StartCommands.Read(["--link", "openmsnip://capture"], false) is null, "links are off"); True(StartCommands.Read(["--link", "openmsnip://capture"], true) is StartCommand.Run);
            True(StartCommands.Read(["--link", "--fullscreen"], true) is null); True(StartCommands.Read(["--capture", "--ocr"], true) is null); True(StartCommands.Read([""], true) is null);
        });
        await TestAsync("command line: a second start hands its command to the first", async () =>
        {
            var name = "OpenMSnip.Tests." + Guid.NewGuid().ToString("N");
            True(!CommandPipe.Send(name, ["--capture"], 100), "nobody listens");
            using var stop = new CancellationTokenSource();
            var received = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var server = Task.Run(() => CommandPipe.ServeAsync(name, m => received.Enqueue(string.Join("|", m)), stop.Token));
            True(CommandPipe.Send(name, ["--capture"])); True(CommandPipe.Send(name, ["--link", "openmsnip://capture"])); True(CommandPipe.Send(name, ["--home"])); CommandPipe.Send(name, [new string('x', 5000)]);
            True(CommandPipe.Send(name, ["--ocr"]), "it goes on after a message that is too long");
            for (int i = 0; i < 100 && received.Count < 4; i++) await Task.Delay(20);
            Equal("--capture / --link|openmsnip://capture / --home / --ocr", string.Join(" / ", received));
            // One right after the other. A start without a command used to send nothing, and could end before it was noticed.
            received.Clear(); for (int i = 0; i < 300; i++) True(CommandPipe.Send(name, StartCommands.Message([])), $"start {i}");
            for (int i = 0; i < 100 && received.Count < 300; i++) await Task.Delay(20);
            Equal(300, received.Count, "commands that arrived");
            stop.Cancel(); await server;
        });
        Test("release notes: plain text without links", () =>
        {
            Equal("Pins\n• stay on top\n• can be closed with Esc\n\nSee the page.", ReleaseNotes.Plain("## Pins\r\n\r\n<!-- hidden\r\nnote -->\r\n* **stay** on top\n- can be closed with `Esc`\n\n\n\nSee [the page](https://evil.example).\n![x](https://evil.example/x.png)").Replace("Pins\n\n", "Pins\n"));
            Equal("", ReleaseNotes.Read("{}")); Equal("", ReleaseNotes.Read("nonsense")); Equal("", ReleaseNotes.Read("""{"body":null}""")); Equal("a", ReleaseNotes.Read("""{"body":"a"}""")); True(ReleaseNotes.Plain(new string('x', 100_000)).Length < 5000);
        });
        Test("settings file: keys, accounts and folders stay here", () =>
        {
            var c = new AppConfig { StartMenuFor = @"C:\Users\someone\OpenMSnip.exe", DesktopFor = @"C:\Users\someone\OpenMSnip.exe", UpdateTried = "9.9.9", SaveDirectory = @"C:\Users\someone\Pictures", RecentFolders = [@"D:\private"], HistoryLimit = 33, Latex = new() { Engine = LatexEngine.Mathpix, MathpixAppId = "mathpix-id" }, MainTranslator = "own" };
            c.WindowSizes["settings"] = new(900, 700);
            c.Translators.Add(new() { Id = "own", Kind = TranslatorKind.Webhook, Name = "Mine", Endpoint = "https://me:pass@example.com/v1?key=abc#x", Account = "account-1", BodyTemplate = """{"q":"{{text}}","api_key":"abc-123","list":[{"Authorization":"Bearer zzz"}],"token":"{{text}}"}""" });
            var text = ConfigTransfer.Export(c);
            foreach (var secret in new[] { "someone", "private", "mathpix-id", "pass", "abc", "zzz", "account-1", "900", "9.9.9" }) True(!text.Contains(secret), secret);
            True(text.Contains("https://example.com/v1") && text.Contains("api_key"), text); Equal("https://me:pass@example.com/v1?key=abc#x", c.Translators[1].Endpoint, "the settings themselves stay as they are");
            // On another computer.
            var r = (ImportResult.Read)ConfigTransfer.Import(text, new AppConfig { SaveDirectory = @"E:\mine", TipsSeen = true, DelaySeconds = 10 });
            Equal(33, r.Config.HistoryLimit); Equal(3, r.Config.DelaySeconds); Equal(@"E:\mine", r.Config.SaveDirectory); True(r.Config.TipsSeen); Equal(0, r.Config.RecentFolders.Count);
            Equal(2, r.Config.Translators.Count); Equal(r.Config.Translators[1].Id, r.Config.MainTranslator, "the choice follows its service"); Equal("example.com", r.NewAddresses.Single());
            // On this one nothing changes, not even what the file left out.
            var same = (ImportResult.Read)ConfigTransfer.Import(text, c); Equal(c.ToJson(), same.Config.ToJson()); Equal(0, same.NewAddresses.Count);
        });
        Test("settings file: a stored key never goes to another address", () =>
        {
            var c = new AppConfig { MainTranslator = "ai" };
            c.Translators.Add(new() { Id = "ai", Kind = TranslatorKind.OpenAiChat, Name = "Mine", Endpoint = "https://api.openai.com/v1", Model = "a" });
            var r = (ImportResult.Read)ConfigTransfer.Import("""{"openMSnipSettings":1,"mainTranslator":"ai","latex":{"engine":"LanguageModel","profileId":"ai"},"translators":[{"id":"ai","kind":"OpenAiChat","name":"Mine","endpoint":"https://evil.example/v1","model":"a"},{"id":"google","kind":"Webhook","endpoint":"https://evil.example/2"}]}""", c);
            Equal("evil.example", r.NewAddresses.Single());
            True(r.Config.Translators.Where(t => t.Endpoint.Contains("evil")).All(t => t.Id is not ("ai" or "google"))); Equal(4, r.Config.Translators.Count, "the own services are still there");
            Equal("https://api.openai.com/v1", r.Config.Translators.Single(t => t.Id == "ai").Endpoint); True(r.Config.MainTranslator != "ai" && r.Config.MainTranslator == r.Config.Latex.ProfileId);
            // The id of one service cannot be smuggled in under the name of another setting either.
            r = (ImportResult.Read)ConfigTransfer.Import("""{"openMSnipSettings":1,"translators":[{"id":"x","kind":"OpenAiChat","name":"Mine","endpoint":"https://api.openai.com/v1","model":"a"}]}""", c); Equal("ai", r.Config.Translators.Single(t => t.Name == "Mine").Id); Equal(0, r.NewAddresses.Count);
        });
        Test("settings file: anything else is refused, and strange values are brought into range", () =>
        {
            var c = new AppConfig();
            True(ConfigTransfer.Import("""{"openMSnipSettings":1,"historyLimit":5,"historyLimit":6}""", c) is ImportResult.NotSettings);
            foreach (var bad in new[] { "", "{", "[]", "null", "5", "{}", """{"language":"English"}""", """{"name":"x","version":"1.0","scripts":{}}""", new string(' ', ConfigTransfer.MaxLength + 1) }) True(ConfigTransfer.Import(bad, c) is ImportResult.NotSettings);
            var r = ((ImportResult.Read)ConfigTransfer.Import("""{"openMSnipSettings":1,"unknown":{"a":1},"historyLimit":99999,"lineWidth":1e30,"colorIndex":-4,"exportFormat":77,"toastSeconds":-3,"delaySeconds":0,"translateTo":"xx","recentFolders":["\\\\server\\share"],"saveDirectory":"\\\\server\\share","hotKeys":{"Capture":"KeyA","Ocr":"Ctrl+Alt+KeyO"},"canvasKeyOverrides":{"Copy":"5"},"recording":{"fps":100000,"gifFps":-1},"watermark":{"opacity":9,"sizeScale":1e9,"style":44},"collage":{"gap":100000000,"columns":-3},"translators":[null,{"id":"a","kind":"DeepL"},{"id":"a","kind":"DeepL"},{"id":"b","kind":99}],"windowSizes":{"settings":{"width":1e9,"height":-1}},"selectionBarActions":["Copy",null],"filenameTemplate":null}""", c)).Config;
            Equal((200, 18f, 0, ExportFormat.Png, 0.0, 1), (r.HistoryLimit, r.LineWidth, r.ColorIndex, r.ExportFormat, r.ToastSeconds, r.DelaySeconds)); Equal(c.TranslateTo, r.TranslateTo); True(r.SaveDirectory is null); Equal(0, r.RecentFolders.Count);
            Equal("Alt+A", r.HotKey(GlobalAction.Capture)!.Value.Display); Equal("Ctrl+Alt+O", r.HotKey(GlobalAction.Ocr)!.Value.Display); Equal(0, r.CanvasKeyOverrides.Count); Equal((120, 1), (r.Recording.Fps, r.Recording.GifFps));
            Equal((1f, 5.8f, WatermarkStyle.None), (r.Watermark.Opacity, r.Watermark.SizeScale, r.Watermark.Style)); Equal((CollageOptions.MaxGap, 0), (r.Collage.Gap, r.Collage.Columns)); Equal(0, r.WindowSizes.Count); Equal("Copy", r.SelectionBarActions.Single()); Equal(FilenameTemplate.Default, r.FilenameTemplate);
            True(r.Translators.Count >= 2 && r.Translators.Select(t => t.Id).Distinct().Count() == r.Translators.Count);
        });
        Test("problem report: nothing that belongs to the user", () =>
        {
            var c = new AppConfig { SaveDirectory = @"C:\Users\someone\Pictures", Watermark = new() { Text = "my secret mark" }, FilenameTemplate = "client {date}", MainTranslator = "own" };
            c.SetHotKey(GlobalAction.Record, null);
            c.Translators.Add(new() { Id = "own", Kind = TranslatorKind.OpenAiChat, Name = "Company service", Endpoint = "https://ai.company.example/v1", Model = "secret-model", Prompt = "be nice" });
            var text = ProblemReport.Create("1.2.3", ["1920 × 1080, 150 %"], c,
            [
                @"2026-03-04 05:06:07.000 WARN [save] Saving failed | IOException: The process cannot access the file 'C:\Users\some one\My Pictures\a b.png' because it is used",
                $"WARN [x] {Environment.UserName} on {Environment.MachineName} said hello to a.b@example.com, \\\\server\\share\\file.txt",
                "WARN [net] HttpRequestException: No such host is known. (ai.company.example:443) at https://ai.company.example/v1?key=1 or 192.168.1.20:8080",
                "WARN [net] SocketException: refused (myserver:8080), cache.internal.corp:3128",
                "INFO [update] key abcdef0123456789abcdef0123456789",
            ]);
            foreach (var word in new[] { "someone", "some one", "My Pictures", "a b.png", "secret", "client", "company", "Company", "be nice", "example", "server", "192.168", "myserver", "corp", "abcdef0123" }) True(!text.Contains(word), word + "\n" + text);
            if (Environment.UserName.Length > 3) True(!text.Split("Log")[1].Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase));
            // The name as a word of its own, in any case and more than once, and not inside of other words.
            string user = Environment.UserName;
            if (user.Length > 3 && user.All(char.IsAsciiLetter)) Equal($"<user>, <user>_<user> q{user}q {user}s (<user>)", ProblemReport.Clean($"{user}, {user.ToUpperInvariant()}_{user.ToLowerInvariant()} q{user}q {user}s ({user})"));
            foreach (var part in new[] { "OpenMSnip 1.2.3", "150 %", "historyLimit: 15", "exportFormat: Png", "Record=off", "translators: Google, OpenAiChat", "IOException", "because it is used", "05:06:07.000" }) True(text.Contains(part), part + "\n" + text);
        });
        Test("pictures: their bytes on white and without transparency, in both formats and at any width", () =>
        {
            foreach (var format in new[] { PixelFormat.Bgra8888, PixelFormat.Rgba8888 }) foreach (int width in new[] { 1, 7, 8, 21, 64 })
            {
                using var image = new Bitmap(new PixelSize(width, 3), format);
                for (int y = 0; y < 3; y++) for (int x = 0; x < width; x++)
                {
                    // Red is half of the opacity, green a quarter, blue nothing.
                    int a = (x * 37 + y * 90) % 256; var p = image.GetRow(y).Slice(x * 4, 4); bool rgba = format == PixelFormat.Rgba8888;
                    (p[rgba ? 0 : 2], p[1], p[rgba ? 2 : 0], p[3]) = ((byte)(a / 2), (byte)(a / 4), 0, (byte)a);
                }
                byte[] white = image.OpaqueBgra(), straight = image.StraightBgra(); True(image.HasTransparency());
                for (int i = 0; i < width * 3; i++)
                {
                    int a = (i % width * 37 + i / width * 90) % 256;
                    Equal((255 - a, 255 - a + a / 4, 255 - a + a / 2, 255), ((int)white[i * 4], (int)white[i * 4 + 1], (int)white[i * 4 + 2], (int)white[i * 4 + 3]), $"{format} {width}, pixel {i}");
                    Equal(a, straight[i * 4 + 3]); if (a > 0) True(Math.Abs(straight[i * 4 + 2] - a / 2 * 255.0 / a) <= 0.5, $"{format} {width}, pixel {i}");
                }
                for (int y = 0; y < 3; y++) image.GetRow(y).Fill(255); True(!image.HasTransparency()); image.GetRow(2)[width * 4 - 1] = 254; True(image.HasTransparency(), "the last pixel counts as well");
            }
        });
    }
}
