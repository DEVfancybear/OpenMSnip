using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>The bar next to text that was selected with the mouse.</summary>
public static partial class UiTests
{
    static HeadlessWindow? Floating(string title) => s_platform.Windows.LastOrDefault(w => !w.IsClosed && w.Options.Title == title);
    static HeadlessWindow? Bar => Floating("OpenMSnip Selection");
    static string Names(HeadlessWindow w, Role role = Role.Button) => string.Join("|", Tree(w).Where(e => e.Role == role).Select(e => e.AriaLabel));

    /// <summary>Runs with the bar on, a program of our own, and a list of what would have been opened.</summary>
    static Task WithBar(Func<FakePrograms, List<string>, Task> body) => WithProgram(async (program, _) =>
    {
        var config = App.Config;
        var before = (config.SelectionBarActions, config.SelectionBarCopies, config.SelectionBarEnabled);
        var opened = new List<string>();
        void Turn(bool on) { config.SelectionBarEnabled = on; App.Controller.ApplySettings(); }
        Turn(false);
        (config.SelectionBarActions, config.SelectionBarCopies) = (new AppConfig().SelectionBarActions, true);
        Turn(true);
        Opener.Opened = (way, target) => opened.Add($"{way} {target}");
        try { await body(program, opened); }
        finally { Turn(false); Opener.Opened = null; (config.SelectionBarActions, config.SelectionBarCopies, config.SelectionBarEnabled) = before; }
    });

    /// <summary>Selects a text like a person: press, move, release.</summary>
    static async Task SelectWithMouse(FakePrograms program, Action select, int x = 300, int y = 200)
    {
        program.Mouse(MouseKind.Down, 100, y);
        await Task.Delay(60);
        select();
        program.Mouse(MouseKind.Up, x, y);
    }

    static async Task<HeadlessWindow> BarFor(FakePrograms program, string text)
    {
        await SelectWithMouse(program, () => program.Select(text));
        await WaitFor(() => Bar is not null, "the bar for " + text);
        await Frames(120);
        return Bar!;
    }

    static async Task NoBar(string why, int ms = 450) { await Frames(ms); True(Bar is null, "a bar " + why); }

    static async Task SelectionBarScenarios()
    {
        await TestAsync("ui selection: the bar appears after a drag, and each button does its work", () => WithBar(async (program, opened) =>
        {
            var w = await BarFor(program, "  Good morning ");
            Equal("Translate|Read aloud|Search the web|Copy|Other ways to copy|Pin to desktop|Add to shelf|More", Names(w));
            Save(w, "selection-bar");
            await Push(w, "Copy"); True(Bar is null, "the bar is gone after a click"); Equal("  Good morning ", await Copied()); await Says("Copied the selected text");
            await Push(await BarFor(program, "Bún bò & trà"), "Search the web"); Equal("Link https://www.bing.com/search?q=B%C3%BAn%20b%C3%B2%20%26%20tr%C3%A0", opened[^1]);
            await Push(await BarFor(program, new string('a', 299) + "\U0001F600 and more"), "Search the web"); True(opened[^1].EndsWith("q=" + new string('a', 299), StringComparison.Ordinal), "300 characters at most");
            int pins = App.Controller.Pins.Count;
            await Push(await BarFor(program, "A note"), "Pin to desktop"); Equal(pins + 1, App.Controller.Pins.Count);
            await Push(await BarFor(program, "For later"), "Add to shelf"); Equal("For later", OpenMSnip.Shelf.Library.Shelf.Items[0].Text);
            App.Controller.Pins.CloseAll();
        }));
        await TestAsync("ui selection: the bar can stand below the text, and begin as an icon", () => WithBar(async (program, _) =>
        {
            var config = App.Config;
            try
            {
                var above = Place(await BarFor(program, "Good morning"));
                await Push(Bar!, "More"); await Frames(100); await Push(Newest, "Below the text"); True(config.SelectionBarPosition == BarPosition.Below); await Says("The bar appears below the text now");
                var below = Place(await BarFor(program, "Good morning")); True(below.Y > above.Y + 40, $"{above} {below}");
                await Push(Bar!, "More"); await Frames(100); await Push(Newest, "Only an icon at first"); True(config.SelectionBarCompact);
                var w = await BarFor(program, "Good morning"); Equal("Show the buttons", Names(w)); Save(w, "selection-icon"); var icon = Place(w);
                True(icon.Width < 60 && icon.X > below.X && icon.X + icon.Width < below.X + below.Width && icon.Y > below.Y && icon.Y + icon.Height < below.Y + below.Height, $"{icon} in {below}");
                Pointer(w, RawPointerEventType.Move, new Point(icon.Width / 2, icon.Height / 2)); await Frames(120);
                Equal(below, Place(w)); True(Names(w).StartsWith("Translate|Read aloud|", StringComparison.Ordinal)); Save(w, "selection-icon-open"); await Push(w, "Copy"); Equal("Good morning", await Copied());
                // Ctrl twice opens it for the keyboard.
                w = await BarFor(program, "Good night"); program.Type(0xA2); program.Type(0xA2); await Frames(150); Equal(below, Place(w)); await Stroke(w, PhysicalKey.Escape); True(Bar is null);
                // A click beside the icon closes it, where the open bar would be as well.
                w = await BarFor(program, "Good night"); program.Mouse(MouseKind.Down, below.X + 12, below.Y + 20); await Frames(80); True(Bar is null, "the closed bar takes no clicks");
                config.SelectionBarActions = ["Copy"]; Equal("Copy|Other ways to copy|More", Names(await BarFor(program, "Good night")), "one button needs no icon");
            }
            finally { (config.SelectionBarPosition, config.SelectionBarCompact) = (BarPosition.Above, false); }
        }));
        await TestAsync("ui selection: a translation started from the bar can replace the text", () => WithProgram(async (program, model) =>
        {
            using var bar = new OpenMSnip.Translation.SelectionBar();
            await Push(await BarFor(program, "Good evening"), "Translate");
            await WaitFor(() => model.Requests.Contains("Good evening"), "the request"); await Frames(300);
            await Push(Newest, "Replace the selected text");
            await WaitFor(() => program.Document == "Dịch: Good evening", "the translation in the program"); await Frames(450);
        }));
        await TestAsync("ui selection: reading aloud can be stopped", () => WithBar(async (program, _) =>
        {
            string? spoken = null; bool stopped = false;
            var speak = Speech.Speak;
            Speech.Speak = async (text, cancel) => { spoken = text; try { await Task.Delay(-1, cancel); } finally { stopped = true; } };
            try
            {
                await Push(await BarFor(program, "Good morning"), "Read aloud");
                Equal("Good morning", spoken); await Says("Reading the selected text aloud"); Save(MessageWindow!, "message-reading");
                await Push(MessageWindow!, "Stop"); await Frames(); True(stopped && Speech.Current is null); Equal("", Message());
                Speech.Speak = (text, _) => { spoken = text; return Task.CompletedTask; };
                await Push(await BarFor(program, "Good night"), "Read aloud"); Equal("Good night", spoken); Equal("", Message(), "the message goes with the end of the text");
            }
            finally { Speech.Stop(); Speech.Speak = speak; }
        }));
        await TestAsync("ui selection: buttons say their name when the pointer rests on them", () => WithBar(async (program, _) =>
        {
            var w = await BarFor(program, "Good morning");
            Pointer(w, RawPointerEventType.Move, Named(w, "Search the web").GetBoundingClientRect().Center);
            await WaitFor(() => Floating("OpenMSnip Tip") is not null, "the name"); await Frames(100);
            var tip = Floating("OpenMSnip Tip")!; Save(tip, "selection-tip");
            True(Tree(tip).OfType<TextElement>().Any(t => t.TextContent == "Search the web"));
            Pointer(w, RawPointerEventType.Move, Named(w, "Add to shelf").GetBoundingClientRect().Center); await Frames(30); True(tip.IsClosed, "the old name stays");
            program.Mouse(MouseKind.Down, 900, 600); await Frames(300); True(Bar is null && Floating("OpenMSnip Tip") is null);
        }));
        await TestAsync("ui selection: links, files, folders, pictures and colors get buttons of their own", () => WithBar(async (program, opened) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(AppConfig.Directory, "things")).FullName;
            string At(string name) { var path = Path.Combine(folder, name); if (!File.Exists(path)) File.WriteAllText(path, ""); return path; }
            async Task Expect(string text, string buttons, string push, string result, KeyModifiers m = KeyModifiers.None)
            {
                var w = await BarFor(program, text);
                True(Names(w).StartsWith(buttons + "|Translate|", StringComparison.Ordinal), $"{text}: {Names(w)}");
                await ClickWith(w, push, m);
                Equal(result, opened[^1]);
            }
            await Expect("(example.com/docs).", "Open https://example.com/docs", "Open https", "Link https://example.com/docs");
            await Expect(folder, "Open folder", "Open folder", $"Folder {folder}"); await Expect(folder, "Open folder", "Open folder", $"Reveal {folder}", Alt);
            await Expect($"see {At("notes.txt")}", "Open file|Show in folder", "Open file", $"File {At("notes.txt")}"); await Expect(At("notes.txt"), "Open file|Show in folder", "Open file", $"Reveal {At("notes.txt")}", Alt);
            await Expect(At("notes.txt"), "Open file|Show in folder", "Show in folder", $"Reveal {At("notes.txt")}");
            // Programs, scripts, files without a kind, and what Windows calls dangerous are only shown.
            foreach (var name in new[] { "setup.exe", "run.ps1", "a.bat", "page.js", "tool.py", "x.lnk", "LICENSE", "file.risky" }) await Expect(At(name), "Show in folder", "Show in folder", $"Reveal {At(name)}");
            program.Editor = "Code";
            await Expect($"{At("Main.cs")}:12:5", "Open at line 12|Show in folder", "Open at line 12", $"Editor vscode://file/{At("Main.cs").Replace('\\', '/')}:12:5");
            await Expect($"{At("run.ps1")}:3", "Open at line 3|Show in folder", "Open at line 3", $"Editor vscode://file/{At("run.ps1").Replace('\\', '/')}:3:1");
            program.Editor = "notepad";
            await Expect($"{At("Main.cs")}:12:5", "Open file|Show in folder", "Open file", $"File {At("Main.cs")}");

            int count = opened.Count; var picture = Path.Combine(folder, "a.png");
            using (var article = Article()) PngCodec.Save(article, picture);
            var w = await BarFor(program, picture); True(Names(w).StartsWith("Open file|Show in folder|Pin the picture|", StringComparison.Ordinal), Names(w)); Save(w, "selection-bar-picture");
            await Push(w, "Pin the picture"); await WaitFor(() => App.Controller.Pins.Count == 1, "the pin"); App.Controller.Pins.CloseAll();
            w = await BarFor(program, "#0c6ef3"); Save(w, "selection-bar-color"); await Push(w, "Pin as a color card"); Equal(1, App.Controller.Pins.Count); App.Controller.Pins.CloseAll();
            Equal(count, opened.Count);
            // Without these actions the text is only text.
            App.Config.SelectionBarActions = ["Copy"];
            foreach (var text in new[] { "https://example.com", At("notes.txt") }) Equal("Copy|Other ways to copy|More", Names(await BarFor(program, text)));
        }));
        await TestAsync("ui selection: text can be added to the clipboard or copied as one line", () => WithBar(async (program, _) =>
        {
            await s_platform.Clipboard.SetTextAsync("first\r\n");
            await ClickWith(await BarFor(program, "second"), "Copy", Alt); Equal("first\nsecond", (await Copied())!.ReplaceLineEndings("\n")); await Says("Added to the text on the clipboard");
            await ClickWith(await BarFor(program, "two\r\n  lines"), "Copy", Shift); Equal("two lines", await Copied());
            // The same from the arrow next to the button.
            var w = await BarFor(program, "third"); await Push(w, "Other ways to copy"); await Frames(100);
            var menu = Floating("OpenMSnip Menu")!; Save(menu, "selection-copy-menu"); Equal("Copy|Add to the clipboard|Copy as one line", Names(menu, Role.MenuItem));
            await Push(menu, "Add to the clipboard"); Equal("two lines\nthird", (await Copied())!.ReplaceLineEndings("\n")); True(Bar is null && Floating("OpenMSnip Menu") is null);
            await s_platform.Clipboard.ClearAsync();
            await ClickWith(await BarFor(program, "x"), "Copy", Alt); await Says("There is no text on the clipboard"); True(string.IsNullOrEmpty(await Copied()));
        }));
        await TestAsync("ui selection: the menu has the other actions and turns the bar off", () => WithBar(async (program, _) =>
        {
            App.Config.SelectionBarActions = ["Translate", "Copy"];
            var w = await BarFor(program, "Good morning");
            await Click(w, Named(w, "Copy").GetBoundingClientRect().Center, PointerButtons.Right); await Frames(100);
            var menu = Floating("OpenMSnip Menu")!; Save(menu, "selection-menu");
            Equal("Read aloud|Search the web|Pin to desktop|Add to shelf|Improve the text|Explain the text|Below the text|Only an icon at first|Customize this bar…|Turn off this bar", Names(menu, Role.MenuItem));
            await Push(menu, "Add to shelf"); Equal("Good morning", OpenMSnip.Shelf.Library.Shelf.Items[0].Text);
            await Push(await BarFor(program, "Good night"), "More"); await Frames(100); await Push(Floating("OpenMSnip Menu")!, "Customize this bar"); await Frames(200);
            True(Has(Newest, "Move Copy forward"), "the page about the bar"); CloseAll();
            await Push(await BarFor(program, "Good day"), "More"); await Frames(100); await Push(Floating("OpenMSnip Menu")!, "Turn off this bar");
            True(!App.Config.SelectionBarEnabled); await Says("The bar"); await Push(MessageWindow!, "Settings"); await Frames(200); True(Has(Newest, "Move Copy forward")); CloseAll();
            Equal(0, program.Watching); await SelectWithMouse(program, () => program.Select("Nothing")); await NoBar("although it is off");
        }));
        await TestAsync("ui selection: improving and explaining need a language model", () => WithBar(async (program, _) =>
        {
            App.Config.SelectionBarActions = ["Polish", "Explain"];
            var translators = App.Config.Translators; App.Config.Translators = [new TranslatorProfile { Id = "g", Kind = TranslatorKind.Google }];
            await Push(await BarFor(program, "Good morning"), "Improve the text"); await Says("needs a language model"); await Push(MessageWindow!, "Settings"); await Frames(150); True(!Newest.IsClosed && Floating("Translate") is null); CloseAll();
            App.Config.Translators = translators;
            await Push(await BarFor(program, "Good morning"), "Explain the text"); await WaitFor(() => Floating("Translate") is { } w && Has(w, "Copy") && w.ClientSize.Height > 0, "the explanation"); True(!Has(Floating("Translate")!, "Replace the selected text"), "an explanation is only for reading"); CloseAll();
            await Push(await BarFor(program, "Good morning"), "Improve the text"); await WaitFor(() => Has(Newest, "Replace the selected text"), "the improved text");
        }));
        await TestAsync("ui selection: programs that report nothing get the bar through a copy without a trace", () => WithBar(async (program, _) =>
        {
            uint html = program.Raw.Format("HTML Format");
            program.Raw.Write(50, (FakeClipboard.Text, FakeClipboard.Bytes("mine")), (html, [1, 2, 3]));
            program.Reports = false;
            await Push(await BarFor(program, "From a program without a voice"), "Copy"); Equal("C", program.Keys); Equal("From a program without a voice", await Copied());
            True(program.Raw.Text0 == "mine" && program.Raw[html] is [1, 2, 3] && program.Raw.Has("ExcludeClipboardContentFromMonitorProcessing"), "the clipboard is as before");

            uint version = program.Raw.Version; program.Keys = "";
            async Task Nothing(string why, Action set, Action undo) { set(); await SelectWithMouse(program, () => program.Select("words " + why)); await NoBar(why); undo(); Equal("", program.Keys, why); }
            await Nothing("although this is turned off", () => App.Config.SelectionBarCopies = false, () => App.Config.SelectionBarCopies = true);
            await Nothing("although the pointer was not on text", () => program.TextPointer = false, () => program.TextPointer = true);
            var notes = program.Active;
            foreach (var name in new[] { "mstsc", "KeePassXC", "WindowsTerminal", "Photoshop" }) await Nothing("in " + name, () => program.Active = notes with { Name = name }, () => program.Active = notes);
            Equal(version, program.Raw.Version);
            // An editor copies its line when nothing is selected.
            program.Active = notes with { Name = "Code" }; await SelectWithMouse(program, () => { program.Select("int x = 1;\r\n"); program.Reports = true; program.Length = 0; program.Pressed = _ => program.Length = program.Document.Length; }); await NoBar("for a line that is not selected");
        }));
        await TestAsync("ui selection: in a terminal, text that it copied by itself is enough", () => WithBar(async (program, _) =>
        {
            program.Reports = false; program.Active = program.Active with { Name = "WindowsTerminal" };
            await SelectWithMouse(program, () => program.Raw.Write(program.Active.Process, (FakeClipboard.Text, FakeClipboard.Bytes("git status"))));
            await WaitFor(() => Bar is not null, "the bar"); await Push(Bar!, "Add to shelf");
            Equal("git status", OpenMSnip.Shelf.Library.Shelf.Items[0].Text); Equal("", program.Keys); Equal("git status", program.Raw.Text0);
            // A program in the terminal shows its own selection: the terminal knows of none, and a helper that has ended wrote the text.
            program.Reports = true; program.Length = 0;
            await SelectWithMouse(program, () => Ui.After(200, () => program.Raw.Write(0, (FakeClipboard.Text, FakeClipboard.Bytes("in tmux   \r\nsecond line  "))))); await WaitFor(() => Bar is not null, "the bar"); await Push(Bar!, "Add to shelf");
            Equal("in tmux\r\nsecond line", OpenMSnip.Shelf.Library.Shelf.Items[0].Text);
            await Push(await BarFor(program, "PS> dir      \r\nnotes.txt     "), "Copy"); Equal("PS> dir\r\nnotes.txt", await Copied(), "the spaces that fill the lines");
            await Push(await BarFor(program, string.Concat(Enumerable.Repeat("a long log line\n", 900))), "Copy"); program.Length = 0;
            await SelectWithMouse(program, () => program.Raw.Write(99, (FakeClipboard.Text, FakeClipboard.Bytes("from another program")))); await NoBar("for a copy of another program");
        }));
        await TestAsync("ui selection: no bar when nothing new was selected", () => WithBar(async (program, _) =>
        {
            async Task Nothing(string why, Func<Task> act) { await act(); await NoBar(why, 300); }
            program.Select("Good morning"); program.Bounds = new PixelRect(100, 190, 200, 20);
            await Nothing("after a click", () => { program.Mouse(MouseKind.Down, 100, 200); program.Mouse(MouseKind.Up, 101, 200); return Task.CompletedTask; });
            program.Modifiers = Ctrl; await Nothing("while Ctrl is held", () => SelectWithMouse(program, () => { })); program.Modifiers = KeyModifiers.None;
            await Nothing("after the window was moved", () => SelectWithMouse(program, () => program.WindowBounds = new PixelRect(50, 50, 1000, 700)));
            foreach (var text in new[] { "-----", new string('x', 16001) }) await Nothing("for " + text[..5], () => SelectWithMouse(program, () => program.Select(text)));
            program.Secret = true; await Nothing("in a password box", () => SelectWithMouse(program, () => { })); program.Secret = false;
            var notes = program.Active; program.Active = notes with { Process = Environment.ProcessId }; await Nothing("in a window of the app", () => SelectWithMouse(program, () => program.Select("own"))); program.Active = notes;
            // A drag of the scroll bar leaves the selection as it was.
            await BarFor(program, "Good morning"); program.Mouse(MouseKind.Wheel, 700, 400); await Frames(); True(Bar is null, "the wheel closes the bar");
            await Nothing("for the old selection", () => SelectWithMouse(program, () => { }, x: 990, y: 600));
            // The same words once more, with the pointer on them.
            await SelectWithMouse(program, () => { }); await WaitFor(() => Bar is not null, "the bar");
        }));
        await TestAsync("ui selection: two and three clicks select as well", () => WithBar(async (program, _) =>
        {
            program.Select("");
            foreach (var text in new[] { "", "word", "a whole line" })
            {
                program.Mouse(MouseKind.Down, 200, 200); program.Select(text); program.Mouse(MouseKind.Up, 200, 200); await Task.Delay(120);
            }
            await WaitFor(() => Bar is not null, "the bar"); await Push(Bar!, "Copy"); Equal("a whole line", await Copied());
        }));
        await TestAsync("ui selection: the bar goes away when the user goes on", () => WithBar(async (program, _) =>
        {
            foreach (var (what, act) in new (string, Action)[]
            {
                ("typing", () => program.Type('A')), ("a click elsewhere", () => program.Mouse(MouseKind.Down, 900, 600)), ("the right button", () => program.Mouse(MouseKind.Down, 900, 600, 1)), ("the wheel", () => program.Mouse(MouseKind.Wheel, 900, 600)),
                ("another program", () => program.SwitchTo(new(200, 8, "chrome", "Chrome_WidgetWin_1"))),
            })
            {
                await BarFor(program, "Text before " + what);
                program.Type(0xA0); await Frames(); True(Bar is not null, "Shift alone closes it");
                act(); await Frames(); True(Bar is null, "the bar stays after " + what);
                program.Active = new(100, 7, "notes", "Notes"); await Frames();
                Equal(1, program.Watching, "only the mouse is watched without a bar");
            }
            var w = await BarFor(program, "Good morning");
            Pointer(w, RawPointerEventType.Move, new Point(30, 20)); await Frames(4700); True(!w.IsClosed, "it closes under the pointer");
            Pointer(w, RawPointerEventType.Leave, new Point(30, 90)); await Frames(1500); True(!w.IsClosed, "too early"); await Frames(600); True(w.IsClosed, "it stays after the pointer left");
            w = await BarFor(program, "Good night"); await Frames(3900); True(!w.IsClosed, "too early"); await Frames(900); True(w.IsClosed, "it stays without the pointer");
        }));
        await TestAsync("ui selection: Ctrl twice gives the bar to the keyboard", () => WithBar(async (program, _) =>
        {
            async Task<HeadlessWindow> Focused(string text) { var w = await BarFor(program, text); program.Type(0xA2); program.Type(0xA2); await Frames(150); return w; }
            var w = await Focused("Good morning"); Save(w, "selection-bar-keys");
            foreach (var key in new[] { PhysicalKey.ArrowRight, PhysicalKey.Tab, PhysicalKey.Tab, PhysicalKey.ArrowLeft, PhysicalKey.ArrowRight }) await Press(w, key);
            await Press(w, PhysicalKey.Enter); Equal("Good morning", await Copied()); True(w.IsClosed);
            // The keyboard goes back to the program.
            program.Activated = 0; w = await Focused("Good night"); await Press(w, PhysicalKey.Escape); True(w.IsClosed); Equal(program.Active.Window, program.Activated);
            w = await Focused("two\r\nlines"); foreach (var key in new[] { PhysicalKey.ArrowRight, PhysicalKey.ArrowRight, PhysicalKey.ArrowRight, PhysicalKey.ArrowDown }) await Press(w, key);
            await Frames(150); var menu = Floating("OpenMSnip Menu")!; foreach (var key in new[] { PhysicalKey.ArrowUp, PhysicalKey.Enter }) await Press(menu, key); Equal("two lines", await Copied());
            // One Ctrl, or a shortcut, is something else.
            w = await BarFor(program, "Good day"); program.Type(0xA2); await Frames(500); program.Type(0xA2); await Frames(100); True(!w.IsClosed); program.Activated = 0; program.Type('C'); await Frames(); True(w.IsClosed); Equal((nint)0, program.Activated);
        }));
        await TestAsync("ui selection: the settings choose and order the buttons", () => WithBar(async (program, _) =>
        {
            SettingsView.Show(SettingsPage.Selection); var w = Newest; await Frames(250); Save(w, "settings-selection");
            await Push(w, "Move Copy forward"); await Push(w, "Move Copy forward"); Equal("OpenLink,OpenPath,Translate,Copy,Speak,Search,Pin,Shelf", string.Join(",", App.Config.SelectionBarActions));
            await Push(w, "Move Translate back"); Equal("OpenLink,OpenPath,Copy,Translate,Speak,Search,Pin,Shelf", string.Join(",", App.Config.SelectionBarActions));
            Equal("Copy|Other ways to copy|Translate|Read aloud|Search the web|Pin to desktop|Add to shelf|More", Names(await BarFor(program, "Good morning")));
            CloseAll();
        }));
    }

    static async Task ClickWith(HeadlessWindow w, string name, KeyModifiers m)
    {
        var at = Named(w, name).GetBoundingClientRect().Center;
        s_time += TimeSpan.FromSeconds(1);
        Pointer(w, RawPointerEventType.Move, at, m: m); Pointer(w, RawPointerEventType.Down, at, PointerButtons.Left, PointerButtons.Left, m); Pointer(w, RawPointerEventType.Up, at, PointerButtons.Left, m: m);
        await Frames();
    }
}
