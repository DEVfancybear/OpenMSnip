using System.Net;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Settings;
using OpenMSnip.Translation;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of the translation windows and services.</summary>
public static partial class UiTests
{
    static TranslatorProfile Llm(string id) => new() { Id = id, Kind = TranslatorKind.OpenAiChat, Name = "Model " + id, Endpoint = "http://127.0.0.1:9", Model = "m-" + id };
    static TranslatorProfile Hook(string id) => new() { Id = id, Kind = TranslatorKind.Webhook, Name = "Hook " + id, Endpoint = "http://127.0.0.1:9/" + id };

    /// <summary>The usual answer of a service: the text of the user after its name.</summary>
    static FakeService.Reply Echo(FakeService.Call call) => call.Json["model"] is { } model ? FakeService.Reply.Chat(call, null, model + ": ", call.User) : FakeService.Reply.Json($$"""{"data":"hook: {{call.Json["text"]}}"}""");

    /// <summary>Puts services into the settings that answer inside the test, and gives back fresh settings afterwards.</summary>
    static Task WithServices(string name, TranslatorProfile[] services, Func<FakeService.Call, FakeService.Reply> answer, Func<FakeService, Task> test) => TestAsync("ui translation: " + name, async () =>
    {
        var (translator, before) = (Translator.Shared, new AppConfig());
        Copy(App.Config, before);
        var fake = new FakeService(answer);
        Translator.Shared = new Translator(new HttpClient(fake));
        Copy(new AppConfig { Translators = [.. services], TranslateTo = "vi", TranslateSecond = "en", ShowDictionary = false }, App.Config);
        TranslationHistory.Clear();
        try { await test(fake); }
        finally { CloseAll(); await Frames(20); Translator.Shared = translator; Copy(before, App.Config); }

        // Only the settings of the translation.
        static void Copy(AppConfig from, AppConfig to)
        {
            (to.Translators, to.TranslateFrom, to.TranslateTo, to.TranslateSecond, to.TranslatePlacement, to.BackupTranslator) = (from.Translators, from.TranslateFrom, from.TranslateTo, from.TranslateSecond, from.TranslatePlacement, from.BackupTranslator);
            (to.WindowTranslators, to.TranslateWhileTyping, to.PictureTranslation, to.ReplaceTarget, to.MergeLinesOfSelection, to.ShowDictionary) = (from.WindowTranslators, from.TranslateWhileTyping, from.PictureTranslation, from.ReplaceTarget, from.MergeLinesOfSelection, from.ShowDictionary);
            (to.PolishTone, to.TranslateTextSize, to.KeepTranslateWindow, to.WindowPlaces, to.MainTranslator) = (from.PolishTone, from.TranslateTextSize, from.KeepTranslateWindow, from.WindowPlaces, from.MainTranslator);
        }
    });

    static async Task Type(HeadlessWindow w, string text) { w.TypeText(text); await Frames(); }

    /// <summary>Everything that can be read in the window.</summary>
    static string Words(HeadlessWindow w) => string.Join("\n", Tree(w).Select(e => e is InputElement i ? i.Value : e.IsTextNode || e.ChildCount == 0 ? e.TextContent : ""));
    static string AnswerOf(HeadlessWindow w, string service) => ((InputElement)Named(w, "Answer of " + service)).Value;
    static bool Answered(HeadlessWindow w, string service) => Has(w, "Answer of " + service);

    static async Task TranslationScenarios()
    {
        await WithServices("typed text is sent with Enter only", [Llm("a")], Echo, async fake =>
        {
            var w = await Opened(() => TranslateView.Show(""));
            await Type(w, "Good morning"); await Press(w, PhysicalKey.Enter, KeyModifiers.Shift); await Type(w, "everybody");
            await Frames(900);
            Equal(0, fake.Calls.Count); True(Words(w).Contains("Press Enter to send"), Words(w));
            Save(w, "translation-typed");
            await Press(w, PhysicalKey.Enter);
            await WaitFor(() => Answered(w, "Model a"), "the answer");
            Equal("Good morning\neverybody", fake.Calls.Single().User); Equal("m-a: Good morning\neverybody", AnswerOf(w, "Model a")); True(fake.Calls[0].System.Contains("Vietnamese"));
            True(Words(w).Contains("✓ · "), "the time"); Save(w, "translation-answer");
            // Editing does not send anything either, and Enter asks again.
            await Type(w, "!"); await Frames(800); Equal(1, fake.Calls.Count);
            await Push(w, "Translate (Enter)"); await WaitFor(() => fake.Calls.Count == 2, "the second request");
            await WaitFor(() => Answered(w, "Model a"), "the second answer");
            await Press(w, PhysicalKey.Enter); await WaitFor(() => fake.Calls.Count == 3, "Enter asks again although the answer is known");
            await WaitFor(() => Answered(w, "Model a"), "the third answer");
            await Press(w, PhysicalKey.Enter, KeyModifiers.Control);
            Equal("m-a: Good morning\neverybody!", await Copied()); True(w.IsClosed, "copying closes a window that is not pinned");
        });
        await WithServices("typing starts the translation when the user wants that", [Llm("a")], Echo, async fake =>
        {
            App.Config.TranslateWhileTyping = true;
            var w = await Opened(() => TranslateView.Show(""));
            await Type(w, "Hello"); await Frames(200); Equal(0, fake.Calls.Count); await Type(w, " there");
            await WaitFor(() => Answered(w, "Model a"), "the answer"); Equal("Hello there", fake.Calls.Single().User);
        });
        await WithServices("a selected text is translated at once and the answer arrives in parts", [Llm("a")], call => FakeService.Reply.Chat(call, i => Task.Delay(i == 0 ? 10 : 250), "Chào ", "buổi ", "sáng"), async fake =>
        {
            var w = await Opened(() => TranslateView.Show("Good morning"));
            await WaitFor(() => Words(w).Contains("Chào"), "the first part"); True(!Answered(w, "Model a"), "not finished yet");
            await Press(w, PhysicalKey.Enter, KeyModifiers.Control); True(!w.IsClosed, "an unfinished answer is not copied");
            await WaitFor(() => Answered(w, "Model a"), "the end"); Equal("Chào buổi sáng", AnswerOf(w, "Model a"));
            // The answer can be corrected before it is copied.
            await Click(w, Named(w, "Answer of Model a").GetBoundingClientRect().Center); await Press(w, PhysicalKey.End); await Type(w, "!");
            await Push(w, "Copy (Ctrl+Enter)"); Equal("Chào buổi sáng!", await Copied());
        });
        await WithServices("closing the window stops the request", [Llm("a")], call => FakeService.Reply.Chat(call, _ => Task.Delay(400), "late"), async fake =>
        {
            var w = await Opened(() => TranslateView.Show("Good morning"));
            await Press(w, PhysicalKey.Escape); True(w.IsClosed); await Frames(700); Equal(0, TranslationHistory.Entries.Count);
        });
        await WithServices("several services are compared in the chosen order", [Llm("a"), Hook("b"), Llm("c")], call => call.Json["model"]?.ToString() == "m-c" ? FakeService.Reply.Error("no more credit", HttpStatusCode.PaymentRequired) : Echo(call), async fake =>
        {
            (App.Config.BackupTranslator, App.Config.KeepTranslateWindow) = ("a", true);
            var w = await Opened(() => TranslateView.Show("Good morning"));
            await WaitFor(() => Answered(w, "Model a"), "the main service"); Equal(1, fake.Calls.Count);
            await Push(w, "Services to use"); Save(w, "translation-services");
            await Push(w, "Compare with Hook b"); await Push(w, "Compare with Model c"); Equal("a b c", string.Join(' ', App.Config.WindowTranslators));
            await Push(w, "Move Model c up"); await Push(w, "Move Hook b down"); Equal("a c b", string.Join(' ', App.Config.WindowTranslators)); True(Named(w, "Move Hook b down").HasClass("off"));
            await Press(w, PhysicalKey.Escape); True(!w.IsClosed, "Esc closes the list first");
            await WaitFor(() => Answered(w, "Hook b") && Words(w).Contains("no more credit"), "all answers");
            Equal("hook: Good morning", AnswerOf(w, "Hook b")); True(!Answered(w, "Model c"), "a compared service is never replaced by the backup service");
            Save(w, "translation-compare");
            await Push(w, "Hide the answer"); True(!Answered(w, "Model a")); await Push(w, "Show the answer"); True(Answered(w, "Model a"));
            await Push(w, "Services to use"); await Push(w, "Use only Model c"); Equal("c", App.Config.WindowTranslators.Single());
            await WaitFor(() => Answered(w, "Model a") && Words(w).Contains("backup service"), "the backup service");
            await Push(w, "Services to use"); await Push(w, "Use only Model a"); Equal(0, App.Config.WindowTranslators.Count);
        });
        await WithServices("languages are searched, described and swapped", [Llm("a")], Echo, async fake =>
        {
            App.Config.KeepTranslateWindow = true;
            var w = await Opened(() => TranslateView.Show("Good morning"));
            await WaitFor(() => Answered(w, "Model a"), "the answer");
            await Push(w, "Translate into"); await Frames(120); await Type(w, "japan"); Save(w, "translation-languages"); await Press(w, PhysicalKey.Enter);
            Equal("ja", App.Config.TranslateTo); await WaitFor(() => fake.Calls.Count == 2 && Answered(w, "Model a"), "Japanese"); True(fake.Calls[1].System.Contains("Japanese"));
            // Languages that were asked before come from memory.
            await Push(w, "Translate into"); await Frames(120); await Type(w, "tieng viet"); await Press(w, PhysicalKey.Enter); await WaitFor(() => Answered(w, "Model a"), "Vietnamese"); Equal(2, fake.Calls.Count);
            await Push(w, "Translate into"); await Frames(120); await Type(w, "Vietnamese for children"); await Press(w, PhysicalKey.Enter);
            await WaitFor(() => fake.Calls.Count == 3 && Answered(w, "Model a"), "own words"); True(fake.Calls[2].System.Contains("into Vietnamese for children"), fake.Calls[2].System);
            await Push(w, "Swap languages"); await WaitFor(() => fake.Calls.Count == 4 && Answered(w, "Model a"), "the way back");
            Equal("m-a: Good morning", fake.Calls[3].User); True(fake.Calls[3].System.Contains("from Vietnamese into English"), fake.Calls[3].System); Equal(Languages.Custom("Vietnamese for children"), App.Config.TranslateTo);
            await Push(w, "Language of the text"); await Frames(120); await Press(w, PhysicalKey.ArrowUp); await Press(w, PhysicalKey.Escape); await Push(w, "Language of the text"); await Frames(120);
            await Turn(w, new Point(120, 160), 30); await Click(w, new Point(120, 120)); True(!Has(w, "Search for a language"), "a click on a row chooses it");
        });
        await WithServices("a text is improved, corrected and explained", [Hook("b"), Llm("a")], call => call.System.Contains("proofreader") ? FakeService.Reply.Chat(call, null, "I have a dream.\n\n- **has** → `have`") : call.System.Contains("editor") ? FakeService.Reply.Chat(call, null, call.System.Contains("concise") ? "short" : "nice") : FakeService.Reply.Chat(call, null, "## Meaning\nA **greeting**."), async fake =>
        {
            App.Config.KeepTranslateWindow = true;
            var w = await Opened(() => TranslateView.Open("I has a dream", TextTask.Polish));
            await WaitFor(() => Answered(w, "Model a"), "the better text"); Equal("nice", AnswerOf(w, "Model a")); Equal("I has a dream", fake.Calls[0].User);
            await Push(w, "Concise"); await WaitFor(() => Answered(w, "Model a") && AnswerOf(w, "Model a") == "short", "the short text"); Equal(PolishTone.Concise, App.Config.PolishTone); Save(w, "translation-improve");
            await Push(w, "Fix grammar"); await WaitFor(() => Words(w).Contains("I have a dream."), "the correction"); Save(w, "translation-grammar");
            await Push(w, "Copy (Ctrl+Enter)"); True((await Copied())!.Contains("• has → have") || (await Copied())!.Contains("- has → have"), await Copied());
            await Push(w, "Explain"); await WaitFor(() => Words(w).Contains("Meaning"), "the explanation"); Save(w, "translation-explain");
        });
        await WithServices("without a language model the window says what is missing", [Hook("b")], Echo, async fake =>
        {
            var w = await Opened(() => TranslateView.Open("Good morning", TextTask.Explain));
            True(Words(w).Contains("needs a language model"), Words(w)); Equal(0, fake.Calls.Count); Save(w, "translation-no-model");
            var settings = await Opened(() => _ = Push(w, "Set up services")); True(Has(settings, "Add a service"), Words(settings));
        });
        await WithServices("a word gets a dictionary entry", [Hook("b"), Llm("a")], call => call.Json["model"] is null ? Echo(call) : FakeService.Reply.Chat(call, null, "/haʊs/\nnoun: a building to live in"), async fake =>
        {
            (App.Config.ShowDictionary, App.Config.KeepTranslateWindow) = (true, true);
            var w = await Opened(() => TranslateView.Show("house"));
            await WaitFor(() => Words(w).Contains("a building to live in"), "the entry"); True(Words(w).Contains("/haʊs/")); Save(w, "translation-dictionary");
            await Push(w, "Hide this entry"); True(!Words(w).Contains("/haʊs/"));
            int before = fake.Calls.Count; App.Config.Translators = [Hook("b")];
            await Push(w, "Clear the text"); await Type(w, "garden"); await Press(w, PhysicalKey.Enter); await WaitFor(() => Answered(w, "Hook b"), "the translation"); Equal(before + 1, fake.Calls.Count);
        });
        await WithServices("earlier translations come back without a new request", [Llm("a")], Echo, async fake =>
        {
            App.Config.KeepTranslateWindow = true;
            var w = await Opened(() => TranslateView.Show("first text")); await WaitFor(() => Answered(w, "Model a"), "the first answer");
            TranslateView.Show("second text"); await WaitFor(() => Answered(w, "Model a") && AnswerOf(w, "Model a").Contains("second"), "the second answer");
            await Push(w, "Last translations"); Save(w, "translation-history"); await Push(w, "first text");
            Equal("m-a: first text", AnswerOf(w, "Model a")); True(Words(w).Contains("History")); Equal(2, fake.Calls.Count);
            await Push(w, "Last translations"); await Push(w, "Clear translation history"); Equal(0, TranslationHistory.Entries.Count); True(Words(w).Contains("no translations yet"));
        });
        await WithServices("tools for the text", [Llm("a")], Echo, async fake =>
        {
            App.Config.KeepTranslateWindow = true;
            var w = await Opened(() => TranslateView.Show("one line\nis broken")); await WaitFor(() => Answered(w, "Model a"), "the answer");
            await Push(w, "Join broken lines"); await WaitFor(() => fake.Calls.Count == 2, "the joined text"); Equal("one line is broken", fake.Calls[1].User);
            await Push(w, "Bring the line breaks back"); await WaitFor(() => Answered(w, "Model a") && AnswerOf(w, "Model a").Contains("line\nis"), "the old text"); Equal(2, fake.Calls.Count);
            await Push(w, "Clear the text"); Equal("", ((InputElement)Named(w, "Text")).Value); True(!Answered(w, "Model a"));
            await Type(w, "maxRetryCount"); await Push(w, "Take names"); Equal("max Retry Count", ((InputElement)Named(w, "Text")).Value); Equal(2, fake.Calls.Count);
            await Press(w, PhysicalKey.Equal, KeyModifiers.Control); await Press(w, PhysicalKey.Equal, KeyModifiers.Control); Equal(16.5f, App.Config.TranslateTextSize); Save(w, "translation-large");
            await Press(w, PhysicalKey.Minus, KeyModifiers.Control); Equal(15f, App.Config.TranslateTextSize); await Press(w, PhysicalKey.Digit0, KeyModifiers.Control); Equal(13.5f, App.Config.TranslateTextSize);
        });
        await WithServices("the window closes with the focus unless it is pinned, and remembers its place", [Llm("a")], Echo, async fake =>
        {
            App.Config.TranslatePlacement = TranslateWindowPlacement.RememberLast;
            var w = await Opened(() => TranslateView.Show("")); float empty = w.ClientSize.Height;
            await Push(w, "Keep this window open"); True(App.Config.KeepTranslateWindow);
            w.SendActivated(false); await Frames(200); True(!w.IsClosed, "pinned"); w.SendActivated(true);
            TranslateView.Show(string.Join("\n", Enumerable.Range(1, 9).Select(i => $"Line {i} of a longer text"))); await WaitFor(() => Answered(w, "Model a"), "the answer"); await Frames(200);
            True(w.ClientSize.Height > empty + 100, $"the window grows with the answer: {empty} to {w.ClientSize.Height}"); Save(w, "translation-high");
            w.SendPositionChanged(new Point(333, 222)); w.SetPosition(new Point(333, 222)); w.Resize(new Size(520, 400), 1); await Frames();
            await Push(w, "Stays open"); w.SendActivated(false); await Frames(200); True(w.IsClosed, "not pinned");
            var place = App.Config.WindowPlaces["translate"]; Equal((333, 222, 520f), (place.X, place.Y, place.Width));
            w = await Opened(() => TranslateView.Show("")); Equal(new Point(333, 222), w.Position); Equal(520f, w.ClientSize.Width);
        });
        await WithServices("the answer goes back to the program, and is offered when that is gone", [Llm("a")], Echo, async fake =>
        {
            var (others, program) = (OtherPrograms.Current, new FakePrograms());
            OtherPrograms.Current = program;
            try
            {
                // The program is asked for its selection first, so the window comes a moment later.
                async Task<HeadlessWindow> Ask() { var before = s_platform.Windows.ToList(); App.Controller.Run(GlobalAction.TextTranslate); HeadlessWindow? w = null; await WaitFor(() => (w = s_platform.Windows.Except(before).FirstOrDefault()) is not null, "the window"); await Frames(400); return w!; }
                Task<HeadlessWindow> Take(string text) { program.Active = program.Active with { Window = 100 }; program.Select(text); return Ask(); }
                var w = await Take("Good morning"); await WaitFor(() => Answered(w, "Model a"), "the answer"); True(Has(w, "Replace the selected text"));
                await Press(w, PhysicalKey.Enter, KeyModifiers.Alt); await WaitFor(() => program.Document == "m-a: Good morning", "the answer in the program"); True(w.IsClosed); await Frames(500);
                // Another window came to the front and stays there: the answer is not lost.
                w = await Take("Good night"); await WaitFor(() => Answered(w, "Model a"), "the answer"); program.Active = program.Active with { Window = 200 }; program.StaysBehind = true;
                await Press(w, PhysicalKey.Enter, KeyModifiers.Alt); await Says("Another window is active now"); Equal("Good night", program.Document);
                await Push(MessageWindow!, "Copy translation"); Equal("m-a: Good night", await Copied()); program.StaysBehind = false;
                // Without a selection the answer is written at the cursor.
                program.Document = "ab"; program.Select(1, 0); program.Active = program.Active with { Window = 100 };
                w = await Ask(); await Type(w, "Hi"); await Press(w, PhysicalKey.Enter); await WaitFor(() => Answered(w, "Model a"), "the answer"); True(Has(w, "Insert at the cursor"));
                await Press(w, PhysicalKey.Enter, KeyModifiers.Alt); await WaitFor(() => program.Document == "am-a: Hib", $"the answer at the cursor: {program.Document}"); await Frames(500);
                // Without a window: into a fixed language, and with the backup service.
                App.Config.ReplaceTarget = "ja"; program.Select("Good evening"); App.Controller.Run(GlobalAction.TranslateReplace);
                await WaitFor(() => program.Document == "m-a: Good evening", "the replaced text"); True(fake.Calls[^1].System.Contains("Japanese")); await Frames(500);
            }
            finally { for (int i = 0; i < 100 && TextReplacement.IsRunning; i++) await Task.Delay(20); SmartClipboard.Forget(); Toast.Close(); OtherPrograms.Current = others; }
        });
        await WithServices("a picture and its translation in one window", [Llm("a")], Numbered(null), async fake =>
        {
            var w = await Opened(() => App.Controller.TranslateImage(Article(), null));
            await WaitFor(() => Answered(w, "Model a"), "the translation"); True(((InputElement)Named(w, "Text")).Value.Contains("Release notes for March")); True(fake.Calls.Single().User.Contains("Release notes for March")); Save(w, "translation-picture");
            // The words of the picture can be selected, and the text can be corrected and translated again.
            await Drag(w, new Point(70, 38), new Point(300, 60)); await Press(w, PhysicalKey.KeyC, KeyModifiers.Control); True((await Copied())!.Length > 0);
            w.SendActivated(false); await Frames(200); True(!w.IsClosed, "it stays open without a pin");
            await Click(w, Named(w, "Text").GetBoundingClientRect().Center); await Press(w, PhysicalKey.KeyA, KeyModifiers.Control); await Type(w, "Hello"); await Press(w, PhysicalKey.Enter); await WaitFor(() => fake.Calls.Count == 2 && Answered(w, "Model a"), "the new translation"); Equal("Hello", fake.Calls[1].User);
            await Press(w, PhysicalKey.Enter, KeyModifiers.Control); Equal("Dịch: Hello", await Copied()); True(!w.IsClosed);
        });
        await RegionScenarios();
        await ServiceSettingsScenarios();
    }

    /// <summary>The page "Translation" of the settings.</summary>
    static async Task ServiceSettingsScenarios()
    {
        async Task<HeadlessWindow> Page() { SettingsView.Show(SettingsPage.Translation); await Frames(300); return Newest; }
        /// Clicks into the text box of a row and replaces its text.
        async Task Enter(HeadlessWindow w, string row, string text)
        {
            var title = Tree(w).First(e => e.HasClass("st-row") && e.TextContent.StartsWith(row, StringComparison.Ordinal));
            for (int i = 0; i < 40 && title.GetBoundingClientRect().Bottom > w.Framebuffer!.Height - 10; i++) await Turn(w, new Point(500, 400), -1);
            var box = All(title).OfType<InputElement>().First(); await Click(w, box.GetBoundingClientRect().Center); await Press(w, PhysicalKey.KeyA, KeyModifiers.Control); await Type(w, text); await Frames(80);
        }
        await WithServices("languages, window and order of the services in the settings", [Llm("a"), Hook("b")], Echo, async fake =>
        {
            var w = await Page(); Save(w, "settings-services");
            await Push(w, "Translate into"); await Frames(150); await Type(w, "korean"); Save(w, "settings-languages"); await Press(w, PhysicalKey.Enter); Equal("ko", App.Config.TranslateTo); True(!Has(w, "Search, or describe"), "the list closes");
            await Push(w, "Move Hook b up"); Equal("b a", string.Join(' ', App.Config.Translators.Select(t => t.Id)));
            await Push(w, "Move Hook b down"); Equal("a b", string.Join(' ', App.Config.Translators.Select(t => t.Id)));
        });
        await WithServices("an own service gets address, protocol, model, key and headers", [], call => call.Path.EndsWith("/models") ? FakeService.Reply.Json("""{"data":[{"id":"small-1"},{"id":"large-2"},{"id":"large-3"}]}""") : Echo(call), async fake =>
        {
            var w = await Page(); await Push(w, "Add a service"); Save(w, "settings-add");
            // Below the pointer a button keeps its colour: the blue one stays blue.
            Color Below(Element button) { var r = button.GetBoundingClientRect(); Pointer(w, RawPointerEventType.Move, r.Center); s_platform.RunFrame(); return w.Framebuffer!.GetPixel((int)((r.Left + 5) * s_platform.DefaultScale), (int)(r.Center.Y * s_platform.DefaultScale)); }
            var blue = Below(Named(w, "Add a service")); True(blue.B > 0.9f && blue.R < 0.5f, blue.ToString());
            await Push(w, "Own address and protocol"); var id = App.Config.Translators.Single().Id;
            TranslatorProfile Now() => App.Config.Translators.Single();
            True(Words(w).Contains("the key is missing"), "says what is missing");
            await Enter(w, "Address", "http://127.0.0.1:9/v1"); Equal("http://127.0.0.1:9/v1", Now().Endpoint); True(!Words(w).Contains("the key is missing"), "a server on this computer needs no key"); True(!Words(w).Contains("not encrypted"));
            await Push(w, "Choose from the list"); await WaitFor(() => Has(w, "large-2"), "the models"); await Type(w, "large"); True(!Has(w, "small-1")); Save(w, "settings-models"); await Push(w, "large-3"); Equal("large-3", Now().Model);
            await Enter(w, "API key", "secret-1"); await Enter(w, "Extra headers", """{"X-Team":"red"}"""); await Frames(800);
            Equal("secret-1", SecretStore.Get(id)); Equal("""{"X-Team":"red"}""", SecretStore.Get(TranslatorProfile.HeadersSecret(id)));
            True(!System.Text.Json.JsonSerializer.Serialize(App.Config, CoreJson.Default.AppConfig).Contains("X-Team"), "headers are not part of the settings file");
            await s_platform.Clipboard.SetTextAsync(" secret-2\n"); await Push(w, "Paste from the clipboard"); await Frames(800); Equal("secret-2", SecretStore.Get(id));
            await Push(w, "Test"); await WaitFor(() => Words(w).Contains("Hello, world → large-3: Hello, world"), "the test"); Equal("Bearer secret-2", fake.Calls[^1].Header("Authorization")); Equal("red", fake.Calls[^1].Header("X-Team")); Save(w, "settings-service");
        });
        await WithServices("removing a service forgets its key and its places", [Hook("b"), Llm("a")], Echo, async fake =>
        {
            SecretStore.Set("a.headers", "{}"); (App.Config.BackupTranslator, App.Config.MainTranslator, App.Config.WindowTranslators) = ("a", "a", ["b", "a"]);
            var w = await Page();
            var trash = Tree(w).Where(e => e.AriaLabel == "Remove").Last(); for (int i = 0; i < 20 && trash.GetBoundingClientRect().Bottom > w.Framebuffer!.Height - 10; i++) await Turn(w, new Point(500, 400), -1);
            await Click(w, trash.GetBoundingClientRect().Center); await Frames(200);
            Equal("b", App.Config.Translators.Single().Id); Equal(("", ""), (App.Config.BackupTranslator, App.Config.MainTranslator)); Equal("b", App.Config.WindowTranslators.Single()); Equal("", SecretStore.Get("a.headers"));
        });
    }

    /// <summary>Translates each numbered line of a picture. A wait is awaited before every line.</summary>
    static Func<FakeService.Call, FakeService.Reply> Numbered(Func<int, Task>? wait) => call =>
        FakeService.Reply.Chat(call, wait, [.. call.User.Split('\n').Select(l => (l.StartsWith("[[") ? l.Insert(l.IndexOf("]]") + 2, " Dịch:") : "Dịch: " + l) + "\n")]);

    static readonly Point s_text1 = new(110, 122), s_text2 = new(700, 320);

    /// <summary>The colors of the region, to see whether the translation covers it.</summary>
    static int Differences(uint[] a, uint[] b) => a.Zip(b).Count(p => p.First != p.Second);

    /// <summary>Translation inside the capture screen.</summary>
    static async Task RegionScenarios()
    {
        var hold = new TaskCompletionSource();
        await WithServices("a region is translated in place, paragraph by paragraph", [Llm("a")], call => Numbered(i => i >= 2 ? hold.Task : Task.CompletedTask)(call), async fake =>
        {
            var (w, result) = await OpenCapture();
            await Drag(w, s_text1, s_text2); await Frames(); var before = Picture(w);
            await Press(w, PhysicalKey.KeyY);
            await WaitFor(() => Words(w).Contains("Translating with Model a") && Differences(before, Picture(w)) > 3000, "the first paragraph");
            Save(w, "translation-region-part"); True(CaptureSession.IsActive);
            await Press(w, PhysicalKey.Enter); True(CaptureSession.IsActive, "an unfinished picture is not copied");
            hold.SetResult(); await WaitFor(() => Words(w).Contains("Translated into"), "the end"); Save(w, "translation-region"); var after = Picture(w);
            // The original is visible while the button is held.
            Pointer(w, RawPointerEventType.Move, new Point(300, 200)); Pointer(w, RawPointerEventType.Down, new Point(300, 200), PointerButtons.Left, PointerButtons.Left); await Frames(100);
            True(Words(w).Contains("Original"), Words(w)); var held = Picture(w); Save(w, "translation-region-held"); Pointer(w, RawPointerEventType.Up, new Point(300, 200), PointerButtons.Left); await Frames(100);
            True(Differences(held, after) > 3000, "the original while the button is held"); Equal(0, Differences(after, Picture(w)), "the translation after that");
            // Enter copies the picture with the translation.
            await Press(w, PhysicalKey.Enter); var r = result()!; Equal(CaptureAction.Copy, r.Action); True(!CaptureSession.IsActive);
            var picture = r.Render(); Equal((590, 198), (picture.Width, picture.Height));
        });
        await WithServices("ways back and out of a translated region", [Llm("a")], Numbered(null), async fake =>
        {
            async Task<(HeadlessWindow, Func<CaptureResult?>)> Translated()
            {
                var (w, result) = await OpenCapture(); await Drag(w, s_text1, s_text2); await Press(w, PhysicalKey.KeyY); await WaitFor(() => Words(w).Contains("Translated into"), "the translation"); return (w, result);
            }
            var (w, result) = await Translated(); await Press(w, PhysicalKey.Escape); True(CaptureSession.IsActive); True(Has(w, "Copy to clipboard"), "the tools are back");
            await Press(w, PhysicalKey.KeyY); await WaitFor(() => Words(w).Contains("Translated into"), "the second translation"); await Press(w, PhysicalKey.KeyY); True(Has(w, "Copy to clipboard"), "the same key goes back"); CaptureSession.CancelCurrent(); await Frames();
            (w, _) = await Translated(); await Press(w, PhysicalKey.Enter, KeyModifiers.Shift); True(!CaptureSession.IsActive); True((await Copied())!.StartsWith("Dịch: "), await Copied());
            (w, _) = await Translated(); await Press(w, PhysicalKey.KeyP); True(!CaptureSession.IsActive); Equal(1, App.Controller.Pins.Count); App.Controller.Pins.CloseAll();
            (w, result) = await Translated(); await Push(w, "Save ("); Equal(CaptureAction.QuickSave, result()!.Action);
            (w, _) = await Translated(); int calls = fake.Calls.Count; var beside = await Opened(() => _ = Push(w, "Picture and translation side by side")); await WaitFor(() => Answered(beside, "Model a"), "the window"); True(!CaptureSession.IsActive); Equal(calls, fake.Calls.Count, "the translation is used again");
        });
        await WithServices("the right button changes the language of a region", [Llm("a")], Numbered(null), async fake =>
        {
            var (w, _) = await OpenCapture(); await Drag(w, s_text1, s_text2); await Push(w, "Translate ("); await WaitFor(() => Words(w).Contains("Translated into Tiếng Việt"), "Vietnamese");
            await Click(w, new Point(300, 200), PointerButtons.Right); Save(w, "translation-region-menu"); await Push(w, "日本語"); await WaitFor(() => Words(w).Contains("Translated into 日本語"), "Japanese"); Equal("ja", App.Config.TranslateTo); True(fake.Calls[^1].System.Contains("Japanese"));
            await Click(w, new Point(300, 200), PointerButtons.Right); await Press(w, PhysicalKey.Escape); True(!Has(w, "More languages")); True(Words(w).Contains("Translated into"));
            await Push(w, "Another language"); await Push(w, "More languages"); await Frames(100); await Type(w, "polish"); Save(w, "translation-region-languages"); await Press(w, PhysicalKey.Enter); await WaitFor(() => Words(w).Contains("Translated into Polski"), "Polish"); Equal("pl", App.Config.TranslateTo);
            CaptureSession.CancelCurrent();
        });
        await WithServices("covered text of a region is not sent", [Llm("a")], Numbered(null), async fake =>
        {
            var (w, _) = await OpenCapture(); await Drag(w, s_text1, s_text2);
            await Press(w, PhysicalKey.Digit8);
            await Drag(w, new Point(119, 131), new Point(690, 212)); await Press(w, PhysicalKey.KeyY); await WaitFor(() => Words(w).Contains("Translated into"), "the translation"); Save(w, "translation-region-covered");
            var sent = fake.Calls[^1].User; True(!sent.Contains("Line 1") && !sent.Contains("Line 2"), sent); True(sent.Contains("Line 5"), sent); CaptureSession.CancelCurrent();
        });
        await WithServices("problems with a region", [Llm("a")], call => FakeService.Reply.Error("no more credit", HttpStatusCode.PaymentRequired), async fake =>
        {
            var (w, _) = await OpenCapture(); await Drag(w, s_text1, s_text2); await Press(w, PhysicalKey.KeyY); await WaitFor(() => Has(w, "Copy to clipboard") && fake.Calls.Count > 0, "the way back"); True(Words(Newest).Contains("no more credit"), Words(Newest));
            True(!File.ReadAllText(Log.FilePath).Contains("no more credit"), "an answer of a server is not written to the log, because it may repeat the text");
            True(Has(Newest, "Set up services")); Toast.Close();
            await Press(w, PhysicalKey.Escape); await Drag(w, new Point(900, 300), new Point(1100, 380)); await Press(w, PhysicalKey.KeyY); await WaitFor(() => Has(w, "Copy to clipboard"), "nothing to translate"); True(Words(Newest).Contains("No text was found"), Words(Newest)); Toast.Close(); CaptureSession.CancelCurrent();
        });
        await WithServices("the window beside the picture is the other view of a region", [Llm("a")], Numbered(null), async fake =>
        {
            Equal(CaptureAction.Translate, (await After(w => Press(w, PhysicalKey.KeyY, KeyModifiers.Alt)))!.Action);
            App.Config.PictureTranslation = PictureTranslationView.SideBySide; Equal(CaptureAction.Translate, (await After(w => Press(w, PhysicalKey.KeyY)))!.Action);
            // Chosen from the start, the drag is enough. Going back lets the user choose another region.
            App.Config.PictureTranslation = PictureTranslationView.InPlace; var (w, _) = await OpenCapture(CaptureAction.Translate); await Drag(w, s_text1, s_text2); await WaitFor(() => Words(w).Contains("Translated into"), "the translation");
            await Press(w, PhysicalKey.Escape); True(CaptureSession.IsActive); await Press(w, PhysicalKey.Escape); True(!CaptureSession.IsActive);
        });
    }
}
