using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of text recognition, formulas and bar codes.</summary>
public static partial class UiTests
{
    static async Task TextsScenarios()
    {
        await LiveTextScenarios();
        await RoutingScenarios();
        await TextWindowScenarios();
    }

    /// <summary>A page with known places: words of ten points per character in rows of 40 points.</summary>
    static (Bitmap Image, OcrOutput Output) KnownPage(params string[] rows)
    {
        var lines = new List<OcrLine>();
        foreach (var (i, row) in rows.Index())
        {
            var words = new List<OcrWord>();
            int at = 0;
            foreach (var word in row.Split(' ')) { words.Add(new OcrWord(word, new Rect(20 + at * 10, 20 + i * 40, word.Length * 10, 20))); at += word.Length + 1; }
            lines.Add(new OcrLine(words, words.Select(w => w.Bounds).Aggregate(OcrText.Union)));
        }
        var image = Pixels.Render(new PixelSize(400, 300), 1, dc => { foreach (var w in lines.SelectMany(l => l.Words)) TextRendering.Layout(w.Text, 14, Color.Black).Paint(dc, new Point(w.Bounds.X, w.Bounds.Y)); }, Color.White);
        return (image, new OcrOutput(new OcrPage(lines, 400, 300), []));
    }

    static async Task LiveTextScenarios()
    {
        await TestAsync("ui texts: characters, words and rows of a picture are selected like text", async () =>
        {
            var (image, output) = KnownPage("alpha beta gamma", "visit www.example.com now", "last line");
            output.Codes.Add(new QrCode("https://awaui.dev/", new Rect(300, 200, 60, 60))); output.Codes.Add(new QrCode("secret", new Rect(200, 200, 60, 60)));
            LiveTextView view = null!;
            // The picture lies at 8,8 of the window, so a point of the window is one of the picture plus eight.
            var w = await Opened(() => ToolWindow.Show("live", view = new LiveTextView(image), new Size(416, 316)));
            view.SetResult(output); await Frames();
            var origin = view.HasContentAt(new Point(30, 38)) ? new Point(8, 8) : throw new AssertException("the text is somewhere else");
            Point At(float x, float y) => new(origin.X + 20 + x * 10, origin.Y + 30 + y * 40);
            await Drag(w, At(1, 0), At(8, 0)); Equal("lpha be", view.SelectedText, "single characters");
            await Drag(w, At(8, 0), At(1, 0)); Equal("lpha be", view.SelectedText, "from right to left");
            await Drag(w, At(30, 0), At(6, 0)); Equal("beta gamma", view.SelectedText, "a drag may start beside the text");
            Save(w, "live-selection");
            await Click(w, At(2, 0)); Equal("", view.SelectedText, "a click removes the selection");

            await Drag(w, At(6, 0), At(10, 0)); Pointer(w, RawPointerEventType.Down, At(16, 0), PointerButtons.Left, PointerButtons.Left, Shift); Pointer(w, RawPointerEventType.Up, At(16, 0), PointerButtons.Left, PointerButtons.None, Shift); await Frames();
            Equal("beta gamma", view.SelectedText, "Shift+click extends");
            await Task.Delay(700); await Twice(w, At(8, 0)); Equal("beta", view.SelectedText, "a double click takes the word");
            await Click(w, At(8, 0)); Equal("alpha beta gamma", view.SelectedText, "a triple click takes the line");
            await Stroke(w, PhysicalKey.KeyC, Ctrl); Equal("alpha beta gamma", await Copied());
            await Stroke(w, PhysicalKey.Escape); Equal("", view.SelectedText, "Esc removes the selection"); True(!w.IsClosed);
            await Stroke(w, PhysicalKey.KeyA, Ctrl); Equal("alpha beta gamma\nvisit www.example.com now\nlast line", view.SelectedText);
            // After a double click the drag goes on in whole words.
            await Task.Delay(700); await Click(w, At(8, 0)); Pointer(w, RawPointerEventType.Down, At(8, 0), PointerButtons.Left, PointerButtons.Left); Pointer(w, RawPointerEventType.Move, At(13, 0), PointerButtons.None, PointerButtons.Left); Pointer(w, RawPointerEventType.Up, At(13, 0), PointerButtons.Left); await Frames();
            Equal("beta gamma", view.SelectedText, "whole words");
            CloseAll();
        });

        await TestAsync("ui texts: links and codes in a picture open or are copied, and the menu offers it", async () =>
        {
            var (image, output) = KnownPage("alpha beta gamma", "visit www.example.com now");
            output.Codes.Add(new QrCode("https://awaui.dev/", new Rect(300, 200, 60, 60))); output.Codes.Add(new QrCode("secret", new Rect(200, 200, 60, 60)));
            LiveTextView view = null!;
            var w = await Opened(() => ToolWindow.Show("live", view = new LiveTextView(image), new Size(416, 316)));
            view.SetResult(output); await Frames();
            var launcher = s_platform.HeadlessLauncher; launcher.ClearCalls();
            var link = new Point(8 + 20 + 100, 8 + 70);
            Pointer(w, RawPointerEventType.Move, link); await Frames(100); Save(w, "live-link");
            await Click(w, link); Equal(0, launcher.LaunchCount, "a plain click only sets the place"); await Task.Delay(700);
            Pointer(w, RawPointerEventType.Down, link, PointerButtons.Left, PointerButtons.Left, Ctrl); Pointer(w, RawPointerEventType.Up, link, PointerButtons.Left, PointerButtons.None, Ctrl); await Frames(100);
            Equal("https://www.example.com/", launcher.LaunchUriCalls.Single().AbsoluteUri);
            await Click(w, new Point(338, 238)); await Frames(100); Equal("https://awaui.dev/", launcher.LaunchUriCalls[^1].AbsoluteUri, "a click on a code opens its link");
            await Click(w, new Point(238, 238)); Equal("secret", await Copied(), "a code without a link is copied");
            var menu = new PopupMenu(); view.AddMenu(menu, link); Equal("Open link|Copy link||Select all\tCtrl+A", string.Join("|", menu.Items.Select(i => i.Text)));
            menu.Items.First(i => i.Text == "Copy link").Click!(); Equal("www.example.com", await Copied());
            view.SelectAll(); menu = new PopupMenu(); view.AddMenu(menu, new Point(20, 280)); menu.Items.First().Click!(); Equal("alpha beta gamma\nvisit www.example.com now", await Copied());
            CloseAll();
        });

        await TestAsync("ui texts: over a pin the empty places belong to the pin", async () =>
        {
            var (image, output) = KnownPage("alpha beta gamma");
            var view = new LiveTextView(image) { Overlay = true };
            int presses = 0;
            var w = await Opened(() => ToolWindow.Show("live", new Div { Style = "position:relative;width:400px;height:300px", Children = [view], OnPointerDown = _ => presses++ }, new Size(400, 300)));
            view.SetResult(output); await Frames();
            await Drag(w, new Point(20, 30), new Point(70, 30)); Equal("alpha", view.SelectedText); Equal(0, presses, "text");
            await Click(w, new Point(200, 200)); Equal(("", 1), (view.SelectedText, presses), "an empty place");
            CloseAll();
        });
    }

    /// <summary>Runs a test with its own settings for text, and puts the old ones back.</summary>
    static async Task WithTextSettings(Func<Task> test)
    {
        var c = App.Config;
        var saved = (c.OcrEngine, c.OcrAuto, c.OcrBarcodes, c.OcrPresentation, c.OcrMergeParagraphs, c.TextWindowFontSize, c.Latex, c.Appearance, c.Translators);
        (c.OcrEngine, c.OcrAuto, c.OcrBarcodes, c.OcrPresentation, c.OcrMergeParagraphs, c.TextWindowFontSize, c.Latex) = (new(), new(), true, OcrPresentation.Auto, true, AppConfig.DefaultTextWindowFontSize, new());
        try { await test(); }
        finally
        {
            CloseAll();
            (c.OcrEngine, c.OcrAuto, c.OcrBarcodes, c.OcrPresentation, c.OcrMergeParagraphs, c.TextWindowFontSize, c.Latex, c.Appearance, c.Translators) = saved;
            ToolWindow.Retheme();
        }
    }

    /// <summary>The open window with a button of this name.</summary>
    static HeadlessWindow? WindowWith(string name) => ((DesktopApplicationLifetime)Application.Current!.Lifetime!).Windows.Select(x => x.Host?.Window).OfType<HeadlessWindow>().LastOrDefault(w => !w.IsClosed && Has(w, name));

    static Bitmap Words(params string[] rows) => Pixels.Render(new PixelSize(420, 40 + rows.Length * 34), 1, dc => { foreach (var (i, row) in rows.Index()) TextRendering.Layout(row, 18, Color.Black).Paint(dc, new Point(24, 18 + i * 34)); }, Color.White);

    static async Task RoutingScenarios()
    {
        await TestAsync("ui texts: short text is copied, and the message opens the window with it", () => WithTextSettings(async () =>
        {
            App.Controller.RecognizeText(Words("Hello from the screen"), alternate: false);
            await WaitFor(() => WindowWith("Side by side") is not null, "the message");
            Equal("Hello from the screen", await Copied()); Save(WindowWith("Side by side")!, "text-message");
            await Push(WindowWith("Side by side")!, "Side by side"); await Frames(300);
            var w = WindowWith("Keep every line")!; await Stroke(w, PhysicalKey.Enter, Ctrl); Equal("Hello from the screen", await Copied());
        }));
        await TestAsync("ui texts: long text, tables and large pictures open the window too", () => WithTextSettings(async () =>
        {
            App.Config.OcrAuto = new OcrAutoRules { Lines = 2 };
            App.Controller.RecognizeText(Words("The first line", "The second line", "The third line"), alternate: false);
            await WaitFor(() => WindowWith("Keep every line") is not null, "the window"); True((await Copied())!.Contains("second line"), "the text is copied as well"); CloseAll();
            // Alt means only copying here, however long the text is.
            App.Controller.RecognizeText(Words("The first line", "The second line", "The third line"), alternate: true);
            await Frames(200); True(WindowWith("Keep every line") is not null, "Alt opens the window when copying is usual"); CloseAll();
            var tall = Pixels.Render(new PixelSize(200, 3000), 1, dc => TextRendering.Layout("Tall", 20, Color.Black).Paint(dc, new Point(20, 20)), Color.White);
            App.Controller.RecognizeText(tall, alternate: false); await Frames(200); True(WindowWith("Keep every line") is not null, "a tall picture"); CloseAll();
            await s_platform.Clipboard.SetTextAsync("old"); App.Controller.RecognizeText(tall, alternate: true); await WaitFor(() => WindowWith("Side by side") is not null, "the message"); Equal("Tall", await Copied()); True(WindowWith("Keep every line") is null);
        }));
        await TestAsync("ui texts: always copy and always a window are kept, and Alt turns them around", () => WithTextSettings(async () =>
        {
            App.Config.OcrPresentation = OcrPresentation.DualPane;
            App.Controller.RecognizeText(Words("One"), alternate: false); await Frames(200); True(WindowWith("Keep every line") is not null); CloseAll();
            App.Controller.RecognizeText(Words("Another text"), alternate: true); await WaitFor(() => WindowWith("Side by side") is not null, "the message"); Equal("Another text", await Copied()); CloseAll();
            (App.Config.OcrPresentation, App.Config.OcrAuto) = (OcrPresentation.SilentCopy, new OcrAutoRules { Lines = 1 });
            App.Controller.RecognizeText(Words("First row", "Second row"), alternate: false); await WaitFor(() => WindowWith("Side by side") is not null, "the message"); True(WindowWith("Keep every line") is null);
        }));
        await TestAsync("ui texts: a code is copied, and its link opens from the message", () => WithTextSettings(async () =>
        {
            s_platform.HeadlessLauncher.ClearCalls();
            App.Controller.RecognizeText(QrEncoder.Draw(QrEncoder.Encode("https://example.org/hello"), 5), alternate: false);
            await WaitFor(() => WindowWith("Open link") is not null, "the message"); Equal("https://example.org/hello", await Copied());
            await Push(WindowWith("Open link")!, "Open link"); Equal("https://example.org/hello", s_platform.HeadlessLauncher.LaunchUriCalls.Single().AbsoluteUri);
            var bars = BarcodeEncoder.Draw(BarcodeEncoder.DataMatrix("only a matrix"), 6);
            App.Controller.RecognizeText(bars, alternate: false); await WaitFor(() => WindowWith("Side by side") is not null, "the message"); Equal("only a matrix", await Copied()); CloseAll();
            // Bar codes can be turned off; QR codes are always read.
            App.Config.OcrBarcodes = false; Equal(0, (await OcrService.RecognizeAsync(bars)).Codes.Count); Equal(1, (await OcrService.RecognizeAsync(QrEncoder.Draw(QrEncoder.Encode("x"), 5))).Codes.Count);
        }));
        await TestAsync("ui texts: the engine of the settings reads, and Windows helps when it fails", () => WithTextSettings(async () =>
        {
            using var model = new LocalModel();
            App.Config.Translators = [new TranslatorProfile { Id = "eyes", Kind = TranslatorKind.OpenAiChat, Name = "Local model", Endpoint = model.Address, Model = "m" }];
            App.Config.OcrEngine = new OcrEngineOptions { Kind = OcrEngineKind.LanguageModel };
            App.Controller.RecognizeText(Words("Hello from the screen"), alternate: false);
            await WaitFor(() => WindowWith("Side by side") is not null, "the message"); Equal("E = mc^2", await Copied(), "the answer of the service"); CloseAll();
            model.Dispose();
            App.Controller.RecognizeText(Words("Hello from the screen"), alternate: false);
            await WaitFor(() => WindowWith("Side by side") is not null, "the message", 20); Equal("Hello from the screen", await Copied(), "the text of Windows"); Save(WindowWith("Side by side")!, "text-fallback");
            await Push(WindowWith("Side by side")!, "Side by side"); await Frames(300); Save(WindowWith("Keep every line")!, "text-window-fallback");
        }));
        await TestAsync("ui texts: a slow service can be watched in the window", () => WithTextSettings(async () =>
        {
            using var service = new SlowService();
            App.Config.OcrEngine = new OcrEngineOptions { Kind = OcrEngineKind.Http, HttpAddress = service.Address };
            App.Controller.RecognizeText(Words("Hello"), alternate: false);
            await WaitFor(() => WindowWith("Switch to window") is not null, "the message"); await Frames(2600); Save(WindowWith("Switch to window")!, "text-waiting");
            await Push(WindowWith("Switch to window")!, "Switch to window"); await Frames(200); var w = WindowWith("Keep every line")!; True(WindowWith("Switch to window") is null);
            service.Answer("slow text"); await Frames(700); await Stroke(w, PhysicalKey.Enter, Ctrl); Equal("slow text", await Copied()); Equal(1, service.Count, "the picture was sent once");
        }));
    }

    /// <summary>A recognition service on this computer that answers when the test says so.</summary>
    sealed class SlowService : IDisposable
    {
        readonly System.Net.HttpListener _listener = new();
        readonly TaskCompletionSource<string> _answer = new();
        public string Address { get; } = $"http://localhost:{Random.Shared.Next(20000, 50000)}/";
        public int Count { get; private set; }

        public SlowService()
        {
            _listener.Prefixes.Add(Address);
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    System.Net.HttpListenerContext c;
                    try { c = await _listener.GetContextAsync(); } catch (Exception) { return; }
                    Count++;
                    var bytes = System.Text.Encoding.UTF8.GetBytes($$"""{"data": [{"text": "{{await _answer.Task}}"}]}""");
                    c.Response.ContentType = "application/json";
                    await c.Response.OutputStream.WriteAsync(bytes);
                    c.Response.Close();
                }
            });
        }

        public void Answer(string text) => _answer.SetResult(text);
        public void Dispose() => _listener.Stop();
    }

    static Bitmap TablePicture() => Pixels.Render(new PixelSize(560, 330), 1, dc =>
    {
        void Say(string text, float x, float y) => TextRendering.Layout(text, 16, Color.Black).Paint(dc, new Point(x, y));
        Say("The prices of this week are in the table below, as always.", 24, 16);
        foreach (var (i, row) in (((string, string, string)[])[("Product", "Count", "Price"), ("Apple", "120", "3.50"), ("Orange", "7", "12.10"), ("Banana", "45", "2.80"), ("Cherry", "8", "9.90")]).Index()) { Say(row.Item1, 24, 70 + i * 36); Say(row.Item2, 230, 70 + i * 36); Say(row.Item3, 400, 70 + i * 36); }
        Say("All prices are for one kilogram of fruit.", 24, 280);
    }, Color.White);

    static async Task TextWindowScenarios()
    {
        await TestAsync("ui texts: a table between other text is found, with its short cells", () => WithTextSettings(async () =>
        {
            var output = await OcrService.RecognizeAsync(TablePicture());
            Equal("Product\tCount\tPrice\r\nApple\t120\t3.50\r\nOrange\t7\t12.10\r\nBanana\t45\t2.80\r\nCherry\t8\t9.90", OcrText.ToTsv(OcrText.Table(output.Page)!));
            OcrView.Show(TablePicture()); await WaitFor(() => WindowWith("Table for spreadsheets") is not null, "the table"); var w = WindowWith("Table for spreadsheets")!; Save(w, "text-table");
            await Stroke(w, PhysicalKey.Enter, Ctrl); True((await Copied())!.StartsWith("Product\tCount\tPrice")); await Push(w, "Copy as Markdown"); True((await Copied())!.StartsWith("| Product | Count | Price |"));
        }));
        await TestAsync("ui texts: the window copies what is marked, and changes its letters and colors", () => WithTextSettings(async () =>
        {
            OcrView.Show(Article()); await WaitFor(() => WindowWith("Copy the marked text") is { } x && !Tree(x).Any(e => e.TextContent == "Recognizing…"), "the text"); var w = WindowWith("Copy the marked text")!; await Frames(900);
            await Push(w, "Copy the marked text"); var all = await Copied(); True(all!.Contains("uses less memory on small computers. It also"), all);
            await Push(w, "Keep every line"); await Stroke(w, PhysicalKey.Enter, Ctrl); True((await Copied())!.Split('\n').Length > 3); True(!App.Config.OcrMergeParagraphs);
            await Push(w, "Larger text"); await Stroke(w, PhysicalKey.Equal, Ctrl); Equal(15.5f, App.Config.TextWindowFontSize); await Stroke(w, PhysicalKey.Minus, Ctrl); await Push(w, "Smaller text"); Equal(13.5f, App.Config.TextWindowFontSize);
            for (int i = 0; i < 14; i++) await Stroke(w, PhysicalKey.Equal, Ctrl); Equal(24f, App.Config.TextWindowFontSize); Save(w, "text-window-large"); await Stroke(w, PhysicalKey.Digit0, Ctrl); Equal(13.5f, App.Config.TextWindowFontSize);
            bool dark = Theme.IsDark; await Push(w, "Light or dark windows"); Equal(!dark, Theme.IsDark); await Frames(200); Save(w, "text-window-other"); await Push(w, "Light or dark windows"); Equal(dark, Theme.IsDark);
            await Stroke(w, PhysicalKey.Escape); True(w.IsClosed, "Esc closes the window");
        }));
        await TestAsync("ui texts: another engine reads this picture again", () => WithTextSettings(async () =>
        {
            using var service = new SlowService(); service.Answer("from the service");
            App.Config.OcrEngine = new OcrEngineOptions { HttpAddress = service.Address };
            OcrView.Show(Words("From Windows")); await WaitFor(() => WindowWith("Recognition engine") is not null, "the window"); var w = WindowWith("Recognition engine")!; await Frames(900);
            await Choose(w, "Recognition engine", TextRecognizer.Name(OcrEngineKind.Http)); await Frames(900);
            await Stroke(w, PhysicalKey.Enter, Ctrl); Equal("from the service", await Copied()); Equal(OcrEngineKind.Offline, App.Config.OcrEngine.Kind, "the settings stay"); Save(w, "text-window-service");
        }));
        await TestAsync("ui texts: a formula is shown, changed and copied in every form", () => WithTextSettings(async () =>
        {
            using var model = new LocalModel();
            App.Config.Translators = [new TranslatorProfile { Id = "eyes", Kind = TranslatorKind.OpenAiChat, Name = "Local model", Endpoint = model.Address, Model = "m" }];
            foreach (var (button, text, format) in ((string, string, LatexFormat)[])[("Copy the code alone", "E = mc^2", LatexFormat.Plain), ("Copy for a line of text", "$E = mc^2$", LatexFormat.Inline), ("Copy as a block with brackets", "\\[\nE = mc^2\n\\]", LatexFormat.Brackets), ("Copy as a numbered equation", "\\begin{equation}\nE = mc^2\n\\end{equation}", LatexFormat.Equation)])
            {
                var w = LatexView.Show(Words("E = mc2")).Host!.Window is HeadlessWindow h ? h : throw new AssertException("no window");
                await Frames(700); if (format == LatexFormat.Plain) Save(w, "formula-window");
                await Push(w, button); Equal(text, (await Copied())!.ReplaceLineEndings("\n")); Equal(format, App.Config.Latex.CopyFormat); True(w.IsClosed, "copying closes the window");
            }
            var again = (HeadlessWindow)LatexView.Show(Words("E = mc2")).Host!.Window; await Frames(700); await Stroke(again, PhysicalKey.Enter, Ctrl); Equal("\\begin{equation}\nE = mc^2\n\\end{equation}", (await Copied())!.ReplaceLineEndings("\n"), "Ctrl+Enter copies the form of the last time");
            var last = (HeadlessWindow)LatexView.Show(Words("E = mc2")).Host!.Window; await Frames(500); await Stroke(last, PhysicalKey.Escape); True(last.IsClosed, "Esc closes the window");
        }));
        await TestAsync("ui texts: without a service this computer reads the formula and says so", () => WithTextSettings(async () =>
        {
            App.Config.Translators = [];
            var w = (HeadlessWindow)LatexView.Show(Words("2a + 3b = 15")).Host!.Window; await WaitFor(() => Has(w, "Go to settings"), "the notice"); await Frames(900); Save(w, "formula-offline");
            await Stroke(w, PhysicalKey.Enter, Ctrl); Equal("$$\n2a + 3b = 15\n$$", (await Copied())!.ReplaceLineEndings("\n"));
        }));
        await TestAsync("ui texts: the settings show the fields of the engine and test it", () => WithTextSettings(async () =>
        {
            SettingsView.Show(SettingsPage.Text); await Frames(300); var w = Newest; Save(w, "settings-text-offline");
            await Push(w, "Test the recognition"); await WaitFor(() => Says(w, " ms: MSnip OCR 123"), "the result of Windows");
            foreach (var kind in Enum.GetValues<OcrEngineKind>()) { App.Config.OcrEngine = App.Config.OcrEngine with { Kind = kind }; SettingsView.Show(SettingsPage.Text); await Frames(250); Save(Newest, "settings-text-" + kind.ToString().ToLowerInvariant()); }
            using var service = new SlowService(); service.Answer("MSnip OCR 123 with many more characters");
            App.Config.OcrEngine = new OcrEngineOptions { Kind = OcrEngineKind.Http, HttpAddress = service.Address }; SettingsView.Show(SettingsPage.Text); await Frames(250); w = Newest;
            await Push(w, "Test the recognition"); await WaitFor(() => Says(w, "MSnip OCR 123 with many more…"), "the result of the service");
            App.Config.OcrEngine = new OcrEngineOptions { Kind = OcrEngineKind.Youdao }; SettingsView.Show(SettingsPage.Text); await Frames(250); w = Newest;
            await Push(w, "Test the recognition"); await WaitFor(() => Says(w, "Enter the key"), "the reason");
        }));
    }

    static bool Says(HeadlessWindow w, string text) => Tree(w).Any(e => e.TextContent.Contains(text, StringComparison.Ordinal));

    /// <summary>Opens a list and takes one of its entries with the mouse.</summary>
    static async Task Choose(HeadlessWindow w, string list, string entry)
    {
        await Push(w, list); await Frames(200);
        var item = Tree(w).Last(e => e.TextContent == entry && e.GetBoundingClientRect().Width > 0);
        await Click(w, item.GetBoundingClientRect().Center); await Frames(100);
    }
}
