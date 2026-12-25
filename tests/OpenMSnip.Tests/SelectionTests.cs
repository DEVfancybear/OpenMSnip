using AwAUI;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>What a selected text means, and which programs may be asked for it.</summary>
static class SelectionTests
{
    public static void Run()
    {
        Test("selection: links are found inside brackets and punctuation, also without a protocol", () =>
        {
            foreach (var (text, link) in new (string, string?)[]
            {
                ("https://example.com/a?b=1#c", "https://example.com/a?b=1#c"), (" (https://example.com/a). ", "https://example.com/a"), ("<http://localhost:3000>", "http://localhost:3000"), ("«example.com/docs»,", "https://example.com/docs"),
                ("www.example.com", "https://www.example.com"), ("github.com", "https://github.com"), ("api.example.io:8080/v1", "https://api.example.io:8080/v1"), ("https://vi.wikipedia.org/wiki/Hà_Nội", "https://vi.wikipedia.org/wiki/Hà_Nội"),
                ("Program.cs", null), ("report.pdf", null), ("e.g", null), ("www.example", null), ("two words.com", null), ("javascript:alert(1)", null), ("file:///c:/x", null), ("vscode://file/x", null), ("3.14", null), ("", null),
            })
                Equal(link, SelectedText.LinkIn(text), text);
        });
        Test("selection: paths are found in every way in which people and programs write them", () => WithFiles(folder =>
        {
            var file = Path.Combine(folder, "my notes.txt"); File.WriteAllText(file, "");
            var code = Path.Combine(folder, "Main.cs"); File.WriteAllText(code, "");
            var picture = Path.Combine(folder, "a.PNG"); File.WriteAllText(picture, "");
            var program = Path.Combine(folder, "setup.EXE"); File.WriteAllText(program, "");
            var bare = Path.Combine(folder, "LICENSE"); File.WriteAllText(bare, "");
            var slashes = file.Replace('\\', '/');
            foreach (var text in new[] { file, $"\"{file}\"", $"'{slashes}'", $"See {file} for more", $"(see \"{file}\")", $"{file},", $"/{char.ToLowerInvariant(file[0])}{slashes[2..]}", new Uri(file).AbsoluteUri, $"Saved to <{file}>." })
                Equal(new SelectedThing.Document(file, null), SelectedText.PathIn(text), text);
            Equal(new SelectedThing.Folder(folder), SelectedText.PathIn(folder)); Equal(new SelectedThing.Picture(picture), SelectedText.PathIn(picture));
            Equal(new SelectedThing.Program(program, null), SelectedText.PathIn(program)); Equal(new SelectedThing.Program(bare, null), SelectedText.PathIn(bare), "nothing tells what Windows does with it");
            foreach (var (end, place) in new (string, SourcePlace?)[] { (":12", new(12)), (":12:5", new(12, 5)), (":10-20", new(10)), ("#L4", new(4)), ("#L4-L35", new(4)), ("(7,3)", new(7, 3)), (":0", null) })
                Equal(place is null ? null : new SelectedThing.Document(code, place), SelectedText.PathIn(code + end), end);
            Equal(new SelectedThing.Document(code, new(12, 5)), SelectedText.PathIn($"   at Main() in {code}:12:5"));
            Environment.SetEnvironmentVariable("OPENMSNIP_TEST", folder);
            Equal(new SelectedThing.Document(code, null), SelectedText.PathIn(@"%OPENMSNIP_TEST%\Main.cs"));
            True(SelectedText.PathIn("~/AppData") is SelectedThing.Folder);
            foreach (var text in new[] { code, $" \"{code}\" ", $"`{code}`", new Uri(code).AbsoluteUri, code.Replace('\\', '/') }) Equal(code, SelectedText.AddressIn(text), text);
            foreach (var text in new[] { code + ":12", "see " + code, code + "\n" + code, folder + @"\missing.txt", @"\\server\share\x.txt", "notes", "" }) True(SelectedText.AddressIn(text) is null, text);
            foreach (var text in new[] { folder + @"\missing.txt", @"\\server\share\x.txt", "//server/share", "Main.cs", "notes", file + "\n" + file, "file://server/share/x.txt", "C:" }) True(SelectedText.PathIn(text) is null, text);
        }));
        Test("selection: a color, a link or a path, but only one of them", () => WithFiles(folder =>
        {
            Equal(new SelectedThing.Color(new Rgb(12, 110, 243)), SelectedText.Find("#0C6EF3")[0]); True(SelectedText.Find("rgb(1, 2, 3)")[0] is SelectedThing.Color);
            True(SelectedText.Find("https://example.com")[0] is SelectedThing.Link); True(SelectedText.Find(folder)[0] is SelectedThing.Folder); Equal(0, SelectedText.Find("Just some words").Count);
            foreach (var (text, useful) in new[] { ("a", true), ("  ", false), ("-----", false), ("…!?", false), ("你好", true), (new string('x', 4000), true), (new string('x', 16001), false) }) Equal(useful, SelectedText.IsUseful(text), text[..Math.Min(9, text.Length)]);
        }));
        Test("selection: spaces and line breaks around a text stay around its translation", () =>
        {
            Equal("  b\r\n", SelectedText.WithSpacesOf("  a\r\n", " b ")); Equal("b", SelectedText.WithSpacesOf("a", "b\n")); Equal("\tb c", SelectedText.WithSpacesOf("\ta a", "b c"));
        });
        Test("selection: a path is one word on every command line", () =>
        {
            foreach (var (path, quoted) in new[]
            {
                (@"C:\shots\a_1-2.png", @"C:\shots\a_1-2.png"), (@"C:\ảnh\截图.png", @"C:\ảnh\截图.png"), (@"C:\my shots\a.png", "\"C:\\my shots\\a.png\""), (@"C:\R&D\a.png", "\"C:\\R&D\\a.png\""),
                (@"C:\a(1);b.png", "\"C:\\a(1);b.png\""), (@"C:\it's.png", "\"C:\\it's.png\""), (@"C:\$home\a.png", @"'C:\$home\a.png'"), (@"C:\$it's.png", @"'C:\$it''s.png'"),
            }) Equal(quoted, ShellPath.Quote(path));
            Equal("\"C:\\$home\\a.png\"", ShellPath.Quote(@"C:\$home\a.png", commandPrompt: true), "the command prompt knows no single quotes");
            Equal("a\r\nb\n\n c", SelectedText.WithoutLineEnds("a  \r\nb\t \n  \n c   "));
        });
        Test("selection: editors get an address of their own kind", () =>
        {
            Equal("vscode://file/C:/my%20code/%C3%A1%23.cs:12:5", EditorLinks.For("Code", @"C:\my code\á#.cs", new(12, 5))); Equal("cursor://file/C:/a.cs:3:1", EditorLinks.For("cursor", @"C:\a.cs", new(3)));
            Equal("rider://open?file=C:/a%26b.cs&line=12&column=5", EditorLinks.For("rider64", @"C:\a&b.cs", new(12, 5))); True(EditorLinks.For("notepad", @"C:\a.cs", new(1)) is null);
            True(EditorLinks.IsEditorAddress("vscode://file/C:/a.cs:1:1")); True(!EditorLinks.IsEditorAddress("https://example.com")); True(!EditorLinks.IsEditorAddress("ms-settings:display"));
        });
        Test("selection: Ctrl+C is only pressed where it can only copy", () =>
        {
            foreach (var name in new[] { "chrome", "EXCEL", "notepad", "Code", "slack" }) True(ProgramKinds.MayCopy(name), name);
            foreach (var name in new[] { "WindowsTerminal", "PWSH", "putty", "mstsc", "vmware", "VirtualBoxVM", "KeePassXC", "1Password", "Photoshop" }) True(!ProgramKinds.MayCopy(name), name);
            True(!ProgramKinds.MayCopy("python", "ConsoleWindowClass")); True(ProgramKinds.IsTerminal("anything", "CASCADIA_HOSTING_WINDOW_CLASS"));
            True(ProgramKinds.MayReplaceAll("slack")); foreach (var name in new[] { "Code", "WINWORD", "EXCEL", "mstsc" }) True(!ProgramKinds.MayReplaceAll(name), name);
        });
        Test("selection: settings from version 0.1.0 keep the buttons and the card that were chosen", () =>
        {
            var old = AppConfig.Parse("""{"selectionBarEnabled":false,"selectionBarActions":["Translate","Search","Copy"],"quickAccess":"SaveAndCapture","toastSeconds":2}""");
            True(!old.SelectionBarEnabled); Equal("Translate|Search|Copy", string.Join('|', old.SelectionBarActions)); Equal(QuickAccessMode.SaveAndCapture, old.QuickAccess);
            // What did not exist then has its usual value.
            True(old.SelectionBarCopies && old.SmartPaste); Equal(QuickAccessMode.SaveOnly, AppConfig.Parse("{}").QuickAccess);
        });
        Test("letters: commands reach the window in front before other programs, everything else goes its way", () =>
        {
            const int A = 0x41, W = 0x57, Ctrl = 0x11, Alt = 0x12, Win = 0x5B;
            List<string> posted = []; HashSet<int> down = []; nint front = 7; bool typing = false; long now = 0;
            var keys = new OpenMSnip.Native.LetterKeys(w => w is 7 or 8 && !typing) { IsDown = down.Contains, Now = () => now, Front = () => front, Post = (w, m, k, d) => posted.Add($"{w} {(m == 0x100 ? "down" : "up")} {(char)k} {(uint)d:x8}") };
            string Do(int key, bool up = false) { posted.Clear(); bool taken = keys.Takes(key, 0x1E, false, up); return (taken ? "taken" : "passed") + string.Concat(posted.Select(p => ", " + p)); }
            Equal("taken, 7 down A 001e0001", Do(A)); Equal("taken, 7 down A 401e0001", Do(A), "held"); Equal("taken, 7 up A c01e0001", Do(A, up: true)); Equal("passed", Do(A, up: true), "not twice");
            // Telex and VNI also use digits and brackets.
            foreach (int key in new[] { 0x30, 0x39, 0xDB, 0xDD, 0xBA }) { True(Do(key).StartsWith("taken", StringComparison.Ordinal), $"{key:x}"); Do(key, up: true); }
            foreach (int key in new[] { 0x08, 0x0D, 0x1B, 0x20, 0x25, 0x10, 0x70, 0xE7, 0x60 }) { Equal("passed", Do(key), $"{key:x}"); Equal("passed", Do(key, up: true)); }
            foreach (int held in new[] { Ctrl, Alt, Win }) { down.Add(held); Equal("passed", Do(W)); Equal("passed", Do(W, up: true)); down.Clear(); }
            typing = true; Equal("passed", Do(W)); Equal("passed", Do(W, up: true)); typing = false;
            front = 9; Equal("passed", Do(W), "another program"); Equal("passed", Do(W, up: true)); front = 7;
            // The key of the shortcut that opened the capture is still down: whoever got its beginning gets its end.
            down.Add(W); Equal("passed", Do(W)); down.Clear(); Equal("passed", Do(W, up: true));
            // The other way round nobody sees the rest of a key that was handed over.
            Do(A); typing = true; Equal("taken", Do(A)); Equal("taken, 7 up A c01e0001", Do(A, up: true)); typing = false;
            Do(A); front = 9; Equal("taken", Do(A)); Equal("taken, 7 up A c01e0001", Do(A, up: true)); front = 8; Equal("taken, 8 down A 001e0001", Do(A)); Do(A, up: true);
            // A key that opened another window does nothing there while it is held. Without its end it counts again after a while.
            front = 7; Do(A); front = 8; now += 1000; Equal("taken", Do(A)); now += 1000; Equal("taken", Do(A)); now += 2000; Equal("taken, 8 down A 001e0001", Do(A)); Do(A, up: true);
        });
        Test("speech: the voice chosen in Windows reads its own language", () =>
        {
            (string Id, string Language)[] voices = [("david", "en-US"), ("zira", "en-US"), ("huihui", "zh-CN"), ("hanhan", "zh-TW"), ("an", "vi-VN")];
            string? Voice(string language, string? preferred = null) => OpenMSnip.Services.Speech.Choose(voices, preferred, language);
            Equal("david", Voice("en")); Equal("zira", Voice("en", "zira")); Equal("an", Voice("vi", "zira")); Equal(null, Voice("fr", "zira")); Equal(null, Voice("fil"));
            Equal("huihui", Voice("zh-Hans", "hanhan")); Equal("hanhan", Voice("zh-Hant", "huihui")); voices = [("hanhan", "zh-TW")]; Equal("hanhan", Voice("zh-Hans"), "better than none");
        });
        Test("selection: files are listed on the clipboard as Explorer does it", () =>
        {
            var data = ClipboardBytes.Files(@"C:\á.png", @"D:\b.png");
            Equal(20, BitConverter.ToInt32(data, 0)); Equal(1, BitConverter.ToInt32(data, 16)); Equal("C:\\á.png\0D:\\b.png\0\0", System.Text.Encoding.Unicode.GetString(data.AsSpan(20)));
        });
        Test("selection: the bar is close to the text and never on it", () =>
        {
            var area = new PixelRect(0, 0, 1920, 1040);
            var line = new PixelRect(500, 400, 300, 20);
            var bar = BarPlacement.Place(800, 410, line, 300, 36, area, 1);
            True(bar.Y + bar.Height <= line.Y && line.Y - bar.Y - bar.Height <= 10 && bar.X <= 800 && bar.X + bar.Width >= 800, bar.ToString());
            // At the end of a paragraph it goes below, and at the top of the screen as well.
            True(BarPlacement.Place(700, 590, new(400, 300, 500, 300), 300, 36, area, 1).Y >= 600); True(BarPlacement.Place(800, 12, new(500, 5, 300, 20), 300, 36, area, 1).Y >= 25);
            // A text as high as the screen has room only beside it.
            var beside = BarPlacement.Place(900, 500, new(400, 0, 600, 1040), 300, 36, area, 1); True(beside.X >= 1000, beside.ToString());
            foreach (var (x, y) in new[] { (0, 0), (1919, 0), (0, 1039), (1919, 1039) })
            {
                var corner = BarPlacement.Place(x, y, null, 450, 54, area, 1.5f);
                True(corner.X >= 0 && corner.Y >= 0 && corner.X + corner.Width <= 1920 && corner.Y + corner.Height <= 1040 && !(x >= corner.X && x < corner.X + 450 && y >= corner.Y && y < corner.Y + 54), $"{x}, {y}: {corner}");
            }
            // Below when that is wanted, but above where the screen ends.
            Equal(426, BarPlacement.Place(800, 410, line, 300, 36, area, 1, BarPosition.Below).Y); True(BarPlacement.Place(800, 1020, new(500, 1010, 300, 20), 300, 36, area, 1, BarPosition.Below).Y + 36 <= 1010);
            Equal(720, BarPlacement.Place(800, 700, null, 300, 36, area, 1, BarPosition.Below).Y); True(BarPlacement.Place(800, 1030, null, 300, 36, area, 1, BarPosition.Below).Y + 36 <= 1030);
            Equal(new PixelRect(137, 105, 26, 26), BarPlacement.Icon(new PixelRect(0, 100, 300, 36), 26));
            // The place of a text far away from the pointer is not the right one.
            Equal(BarPlacement.Place(800, 700, null, 300, 36, area, 1), BarPlacement.Place(800, 700, line, 300, 36, area, 1));
        });
    }

    static void WithFiles(Action<string> body)
    {
        var folder = Directory.CreateTempSubdirectory("openmsnip-paths").FullName;
        try { body(folder); } finally { Directory.Delete(folder, true); }
    }
}
