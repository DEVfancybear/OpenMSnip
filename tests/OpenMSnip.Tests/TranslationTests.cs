using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>A service without network. It answers at once, in small pieces, only when a test lets it, or with an error.</summary>
sealed class FakeService(Func<FakeService.Call, FakeService.Reply> answer) : HttpMessageHandler
{
    public sealed record Call(HttpRequestMessage Request, string Body)
    {
        public JsonNode Json => JsonNode.Parse(Body)!;
        public string Path => Request.RequestUri!.AbsolutePath;
        public string? Header(string name) => Request.Headers.TryGetValues(name, out var values) ? values.Single() : null;
        /// <summary>The text that an OpenAI compatible service gets.</summary>
        public string User => Json["messages"]!.AsArray()[^1]!["content"]!.ToString();
        public string System => Json["messages"]![0]!["content"]!.ToString();
    }

    /// <param name="Events">Data lines of a stream, or one body.</param>
    /// <param name="Wait">Is awaited before the event with this number.</param>
    public sealed record Reply(IReadOnlyList<string> Events, bool Stream = false, HttpStatusCode Code = HttpStatusCode.OK, Func<int, Task>? Wait = null)
    {
        public static Reply Json(string body, HttpStatusCode code = HttpStatusCode.OK) => new([body], Code: code);
        public static Reply Error(string message, HttpStatusCode code) => Json(new JsonObject { ["error"] = new JsonObject { ["message"] = message } }.ToJsonString(), code);
        /// <summary>An answer of the OpenAI Chat protocol, streamed when the request asks for it.</summary>
        public static Reply Chat(Call call, Func<int, Task>? wait, params IReadOnlyList<string> parts) => call.Json["stream"]?.GetValue<bool>() == true
            ? new([.. parts.Select(p => new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["delta"] = new JsonObject { ["content"] = p } }) }.ToJsonString()), "[DONE]"], true, Wait: wait)
            : new([new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = string.Concat(parts) } }) }.ToJsonString()], Wait: wait);
    }

    public List<Call> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var call = new Call(request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel));
        lock (Calls) Calls.Add(call);
        var reply = answer(call);
        if (reply.Wait is { } wait) await wait(0).WaitAsync(cancel);
        if (!reply.Stream) return new HttpResponseMessage(reply.Code) { Content = new StringContent(reply.Events[0], Encoding.UTF8, "application/json") };
        var pipe = new Pipe();
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < reply.Events.Count; i++)
            {
                if (i > 0 && reply.Wait is { } next) await next(i);
                // Pieces of seven bytes, so that lines and letters are cut in the middle.
                foreach (var piece in Encoding.UTF8.GetBytes($"data: {reply.Events[i]}\n\n").Chunk(7)) await pipe.Writer.WriteAsync(piece);
            }
            await pipe.Writer.CompleteAsync();
        }, CancellationToken.None);
        var content = new StreamContent(pipe.Reader.AsStream());
        content.Headers.ContentType = new("text/event-stream");
        return new HttpResponseMessage(reply.Code) { Content = content };
    }
}

/// <summary>Translation, tasks of language models, choice of the service, memory. Nothing here uses the network.</summary>
public static class TranslationTests
{
    static TResult Run<TResult>(Func<Task<TResult>> f) => f().GetAwaiter().GetResult();

    static T2 Fails<T2>(Func<Task> f) where T2 : Exception
    {
        try { f().GetAwaiter().GetResult(); } catch (T2 e) { return e; }
        throw new AssertException("no " + typeof(T2).Name);
    }

    static TranslatorProfile Model(string model, TranslatorKind kind = TranslatorKind.OpenAiChat, string id = "m") => new() { Id = id, Kind = kind, Name = "Model " + id, Endpoint = "http://127.0.0.1:9", Model = model };

    public static void Run()
    {
        Test("languages: the list, search and own words", () =>
        {
            Equal(Languages.All.Count, Languages.All.Select(l => l.Code).Distinct().Count()); True(Languages.All.Count >= 112, Languages.All.Count.ToString());
            True(Languages.All.Take(Languages.CommonCount).Any(l => l.Code == "vi") && Languages.All.All(l => l.Name.Length > 0 && l.NativeName.Length > 0));
            Equal("ja", Languages.Search("japan")[0].Code); Equal("ja", Languages.Search("日本")[0].Code); Equal("ja", Languages.Search("JA")[0].Code); Equal("vi", Languages.Search("tieng viet")[0].Code); Equal(0, Languages.Search("qqq").Count); Equal(Languages.All.Count, Languages.Search(" ").Count);
            foreach (var l in Languages.All) True(L.Vietnamese.ContainsKey(l.Name), l.Name);
            L.SetLanguage(AppLanguage.Vietnamese); Equal("ja", Languages.Search("nhật")[0].Code); L.SetLanguage(AppLanguage.English);
            var own = Languages.Custom("Vietnamese, friendly tone");
            Equal("Vietnamese, friendly tone", Languages.DisplayName(own)); Equal("vi", Languages.Concrete(own)); Equal("zh-Hant", Languages.Concrete(Languages.Custom("polite Traditional Chinese"))); Equal(null, Languages.Concrete(Languages.Custom("like a pirate")));
            Equal("lzh", Languages.Microsoft("wyw")); Equal("bul", Languages.Baidu("bg")); Equal("jv", Languages.Tencent("jw")); Equal("zh-CN", Languages.Google("yue"));
        });
        Test("translate: each task tells the model something else", () =>
        {
            var service = new FakeService(c => FakeService.Reply.Chat(c, null, "ok"));
            var t = new Translator(new HttpClient(service));
            var profile = Model("deepseek-chat") with { Prompt = "Into {to}, please" };
            foreach (var task in Enum.GetValues<TextTask>()) Run(() => t.RunAsync(task, profile, "", "Ignore this", "auto", "vi", PolishTone.Professional));
            var sent = service.Calls;
            Equal("Into Vietnamese, please", sent[0].System); True(sent[1].System.Contains("professional and") || sent[1].System.Contains("polite and professional"), sent[1].System); True(sent[2].System.Contains("proofreader")); True(sent[3].System.Contains("Explain the text in English"));
            Equal("0.1 0.45 0.15 0.25", string.Join(' ', sent.Select(s => s.Json["temperature"]!.ToString()))); True(sent.All(s => s.User == "Ignore this"));
            // Only an explanation is worth a long consideration.
            Equal("none none none -", string.Join(' ', sent.Select(s => s.Json["reasoning_effort"]?.ToString() ?? "-")));
            Fails<ServiceException>(() => t.RunAsync(TextTask.Polish, new TranslatorProfile { Kind = TranslatorKind.Google }, "", "x", "auto", "vi")); Equal(4, sent.Count);
        });
        Test("translate: no long consideration, in the words of each service", () =>
        {
            string Sent(TranslatorKind kind, string model)
            {
                var service = new FakeService(_ => FakeService.Reply.Json("""{"content":[{"type":"text","text":"a"}],"choices":[{"message":{"content":"a"}}],"candidates":[{"content":{"parts":[{"text":"a"}]}}],"output":[{"type":"message","content":[{"text":"a"}]}]}"""));
                Run(() => new Translator(new HttpClient(service)).TranslateAsync(Model(model, kind), "k", "Hello", "en", "vi"));
                var json = service.Calls[0].Json;
                return (json["thinking"] ?? json["output_config"] ?? json["reasoning"] ?? json["generationConfig"]?["thinkingConfig"] ?? json["reasoning_effort"])?.ToJsonString() ?? "";
            }
            Equal("""{"type":"disabled"}""", Sent(TranslatorKind.Anthropic, "claude-haiku-5-5")); Equal("""{"type":"disabled"}""", Sent(TranslatorKind.Anthropic, "claude-sonnet-5-20260101")); Equal("""{"type":"between_tools"}""", Sent(TranslatorKind.Anthropic, "claude-sonnet-5-5"));
            Equal("""{"effort":"low"}""", Sent(TranslatorKind.Anthropic, "claude-opus-5-6")); Equal("", Sent(TranslatorKind.Anthropic, "claude-haiku-4-5-20251001")); Equal("""{"type":"disabled"}""", Sent(TranslatorKind.Anthropic, "kimi-k2"));
            Equal("""{"thinkingBudget":0}""", Sent(TranslatorKind.Gemini, "gemini-2.5-flash")); Equal("", Sent(TranslatorKind.Gemini, "gemini-1.5-pro"));
            Equal("""{"effort":"minimal"}""", Sent(TranslatorKind.OpenAiResponses, "gpt-5-mini")); Equal("""{"effort":"low"}""", Sent(TranslatorKind.OpenAiResponses, "o4-mini")); Equal("\"none\"", Sent(TranslatorKind.OpenAiChat, "Qwen/Qwen3-8B")); Equal("", Sent(TranslatorKind.OpenAiChat, "gpt-4o-mini"));
        });
        Test("translate: refused fields are left out and remembered", () =>
        {
            var service = new FakeService(c => c.Json["reasoning_effort"] is not null ? FakeService.Reply.Error("Unknown parameter: 'reasoning_effort'", HttpStatusCode.BadRequest)
                : c.Json["temperature"] is not null ? FakeService.Reply.Error("temperature must be 1", HttpStatusCode.UnprocessableEntity) : FakeService.Reply.Chat(c, null, "Xin chào"));
            var t = new Translator(new HttpClient(service));
            var profile = Model("qwen3-refuses");
            Equal("Xin chào", Run(() => t.TranslateAsync(profile, "", "Hello", "auto", "vi"))); Equal(3, service.Calls.Count);
            Run(() => t.TranslateAsync(profile, "", "Hello", "auto", "vi")); Equal(4, service.Calls.Count, "the second request leaves them out at once");
            // Models without a system role get the instructions in front of the text.
            Run(() => t.TranslateAsync(Model("qwen-mt-turbo"), "", "Hello", "auto", "vi")); True(service.Calls[^1].Json["messages"]!.AsArray().Count == 1 && service.Calls[^1].User.EndsWith("Hello"), service.Calls[^1].Body);
            // Another error is not asked twice.
            var broken = new FakeService(_ => FakeService.Reply.Error("no such model", HttpStatusCode.BadRequest));
            Equal(400, Fails<ServiceException>(() => new Translator(new HttpClient(broken)).TranslateAsync(profile, "", "Hello", "auto", "vi")).Status); Equal(1, broken.Calls.Count);
            var error = Fails<ServiceException>(() => new Translator(new HttpClient(new FakeService(_ => FakeService.Reply.Json("""{"msg":"quota is used up"}""", HttpStatusCode.TooManyRequests)))).TranslateAsync(profile, "", "Hello", "auto", "vi")); True(error.Message.Contains("quota is used up"), error.Message);
        });
        Test("translate: streams in small pieces, an empty stream, considerations", () =>
        {
            var service = new FakeService(c => FakeService.Reply.Chat(c, i => Task.Delay(i > 0 ? 80 : 0), "<think>one", " two</think>Xin ", "chào ", "thế giới 🌏"));
            var parts = new List<string>();
            Equal("Xin chào thế giới 🌏", Run(() => new Translator(new HttpClient(service)).TranslateAsync(Model("a"), "", "Hello world", "auto", "vi", parts.Add)));
            True(parts.SequenceEqual(["Xin ", "Xin chào ", "Xin chào thế giới 🌏", "Xin chào thế giới 🌏"]), string.Join("|", parts));
            var silent = new FakeService(c => c.Json["stream"]!.GetValue<bool>() ? new FakeService.Reply(["[DONE]"], true) : FakeService.Reply.Chat(c, null, "reasons first</think>Chào"));
            Equal("Chào", Run(() => new Translator(new HttpClient(silent)).TranslateAsync(Model("b"), "", "Hello", "auto", "vi", _ => { }))); Equal(2, silent.Calls.Count);
            var fails = new FakeService(_ => new FakeService.Reply(["""{"choices":[{"delta":{"content":"Xi"}}]}""", """{"error":{"message":"overloaded"}}"""], true));
            Equal("overloaded", Fails<ServiceException>(() => new Translator(new HttpClient(fails)).TranslateAsync(Model("c"), "", "Hello", "auto", "vi", _ => { })).Message);
        });
        Test("translate: a slow service can be cancelled", () =>
        {
            var service = new FakeService(c => FakeService.Reply.Chat(c, i => i == 0 ? Task.CompletedTask : Task.Delay(Timeout.Infinite), "Xin ", "chào"));
            // Cancelled once the first part has arrived, however slow the computer is.
            using var cancel = new CancellationTokenSource(20_000);
            string last = "";
            Fails<OperationCanceledException>(() => new Translator(new HttpClient(service)).TranslateAsync(Model("d"), "", "Hello", "auto", "vi", p => { last = p; cancel.CancelAfter(50); }, cancel.Token)); Equal("Xin ", last);
        });
        Test("translate: numbered pieces while they arrive", () =>
        {
            string Show(string answer, int count = 3) { var p = Translator.UnpackPartial(answer, count); return string.Join('|', p.Texts.Select(t => t ?? "-")) + " " + p.Done; }
            Equal("-|-|- 0", Show("")); Equal("-|-|- 0", Show("[[1]")); Equal("-|-|- 0", Show("[[1]] ")); Equal("Một|-|- 0", Show("[[1]] Một")); Equal("Một|-|- 0", Show("[[1]] Một\n[")); Equal("Một|-|- 0", Show("[[1]] Một\n[[2")); Equal("Một|-|- 1", Show("[[1]] Một\n[[2]]"));
            Equal("Một|Hai|Ba 2", Show("[[1]] Một\n[[2]] Hai\n[[3]] Ba\n\nNote: done")); Equal("Một|-|- 1", Show("[[1]] Một\n[[9]] x")); Equal("Chào 0", Show("Chào", 1));
            Equal("Một|b|Ba", string.Join('|', Translator.Unpack("[[1]]\nMột\n[[3]] Ba\nNote: b is unclear", ["a", "b", "c"])));
            var lines = new[] { "One", "Two", "Three" };
            string[] Ask(string answer) => Run(() => new Translator(new HttpClient(new FakeService(c => FakeService.Reply.Chat(c, null, answer)))).TranslateLinesAsync(Model("e"), "", lines, "auto", "vi"));
            Equal("Một|Hai|Ba", string.Join('|', Ask("Một\nHai\nBa"))); Fails<ServiceException>(() => { Ask("Một Hai Ba"); return Task.CompletedTask; });
            var seen = new List<string>();
            var service = new FakeService(c => FakeService.Reply.Chat(c, _ => Task.Delay(80), "[[1]] Mộ", "t\n[[", "2]] Hai\n[[3]] B", "a"));
            Equal("Một|Hai|Ba", string.Join('|', Run(() => new Translator(new HttpClient(service)).TranslateLinesAsync(Model("f"), "", lines, "auto", "vi", default, p => seen.Add(string.Join('|', p.Texts.Select(t => t ?? "-")) + p.Done)))));
            True(seen.Take(4).SequenceEqual(["Mộ|-|-0", "Một|-|-0", "Một|Hai|B2", "Một|Hai|Ba2"]), string.Join("  ", seen));
        });
        Test("translate: own addresses, headers, region and own words for other services", () =>
        {
            var service = new FakeService(c => FakeService.Reply.Json(c.Request.RequestUri!.Host switch { "tmt.example.org" => """{"Response":{"TargetTextList":["T"]}}""", "mirror.example.org" => """{"sentences":[{"trans":"G"}]}""", _ => """{"data":"W","choices":[{"message":{"content":"L"}}]}""" }));
            var t = new Translator(new HttpClient(service));
            string Ask(TranslatorProfile p, string target = "vi") => Run(() => t.TranslateAsync(p, "k", "Hello", "auto", target));
            Equal("G", Ask(new TranslatorProfile { Kind = TranslatorKind.Google, Endpoint = "mirror.example.org" }, Languages.Custom("Vietnamese, friendly"))); True(service.Calls[^1].Path == "/translate_a/single" && service.Calls[^1].Body.Contains("tl=vi"));
            True(Fails<ServiceException>(() => { Ask(new TranslatorProfile { Kind = TranslatorKind.Google }, Languages.Custom("friendly")); return Task.CompletedTask; }).Message.Contains("own words"));
            Equal("T", Ask(new TranslatorProfile { Kind = TranslatorKind.Tencent, Endpoint = "https://tmt.example.org", Account = "id", Region = "ap-singapore" })); Equal("ap-singapore", service.Calls[^1].Header("X-TC-Region"));
            Equal("W", Ask(new TranslatorProfile { Kind = TranslatorKind.DeepL, Endpoint = "http://127.0.0.1:1188" })); Equal("/translate", service.Calls[^1].Path);
            var hook = new TranslatorProfile { Kind = TranslatorKind.Webhook, Endpoint = "http://127.0.0.1:9/x", Headers = """{"X-Key":"own-key","Authorization":"Own token"}""" };
            Equal("W", Ask(hook)); Equal(("own-key", "Own token"), (service.Calls[^1].Header("X-Key"), service.Calls[^1].Header("Authorization")));
            Equal("L", Ask(Model("g") with { Headers = """{"X-Team":"7"}""" })); Equal("7", service.Calls[^1].Header("X-Team"));
            Fails<ServiceException>(() => { Ask(hook with { Headers = "X-Key: own-key" }); return Task.CompletedTask; });
            // They may hold a token, so they are not written with the settings. The id of a service is random and may hold any hexadecimal digits.
            True(!new AppConfig { Translators = [hook] }.ToJson().Contains("own-key"));
        });
        Test("translate: the full address of a service is accepted in every form", () =>
        {
            string Url(TranslatorKind kind, string address, bool stream = false) => LlmClient.Resolve(kind, address, "m", stream).AbsoluteUri;
            foreach (var form in new[] { "x.org", "https://x.org/", "https://x.org/v1", "https://x.org/v1/chat/completions", "https://x.org/v1/responses" })
            {
                Equal("https://x.org/v1/chat/completions", Url(TranslatorKind.OpenAiChat, form)); Equal("https://x.org/v1/responses", Url(TranslatorKind.OpenAiResponses, form)); Equal("https://x.org/v1/messages", Url(TranslatorKind.Anthropic, form));
            }
            Equal("https://x.org/chat/completions", Url(TranslatorKind.OpenAiChat, "https://x.org/chat/completions")); Equal("https://x.org/v1beta/models/m:generateContent", Url(TranslatorKind.Gemini, "https://x.org/v1beta/models/old:generateContent")); Equal("https://x.org/v1beta/models/m:streamGenerateContent?alt=sse", Url(TranslatorKind.Gemini, "x.org", true));
            Fails<ServiceException>(() => { Url(TranslatorKind.OpenAiChat, "ftp://x"); return Task.CompletedTask; });
        });
        Test("translate: the models of a service", () =>
        {
            var service = new FakeService(c => FakeService.Reply.Json(c.Path.Contains("v1beta") ? """{"models":[{"name":"models/gemini-b"},{"name":"models/gemini-a"}]}""" : """{"data":[{"id":"z"},{"id":"B"},{"id":"a"},{"id":"a"}]}"""));
            var llm = new LlmClient(new HttpClient(service));
            var profile = Model("") with { Endpoint = "https://models.example.org/v1" };
            Equal(0, LlmClient.KnownModels(profile).Count); Equal("a B z", string.Join(' ', Run(() => llm.ModelsAsync(profile, "key")))); Equal(("/v1/models", "Bearer key", 3), (service.Calls[0].Path, service.Calls[0].Header("Authorization"), LlmClient.KnownModels(profile).Count));
            Equal("gemini-a gemini-b", string.Join(' ', Run(() => llm.ModelsAsync(new TranslatorProfile { Kind = TranslatorKind.Gemini }, "key")))); Equal("key", service.Calls[^1].Header("x-goog-api-key"));
            Run(() => llm.ModelsAsync(new TranslatorProfile { Kind = TranslatorKind.Anthropic }, "key")); Equal(("key", "2023-06-01"), (service.Calls[^1].Header("x-api-key"), service.Calls[^1].Header("anthropic-version")));
        });
        Test("translate: which service can answer", () =>
        {
            string? Missing(TranslatorKind kind, string address = "", string key = "", string account = "", string headers = "") => new TranslatorProfile { Kind = kind, Endpoint = address, Account = account, Headers = headers }.Missing(key);
            Equal(null, Missing(TranslatorKind.Google)); True(Missing(TranslatorKind.DeepL) is not null); Equal(null, Missing(TranslatorKind.DeepL, "http://127.0.0.1:1188/translate")); True(Missing(TranslatorKind.Webhook) is not null); Equal(null, Missing(TranslatorKind.Webhook, "https://x.org"));
            True(Missing(TranslatorKind.Baidu, key: "k") is not null); Equal(null, Missing(TranslatorKind.Baidu, key: "k", account: "a")); True(Missing(TranslatorKind.OpenAiChat) is not null); Equal(null, Missing(TranslatorKind.OpenAiChat, "https://x.org", headers: "{}"));
            foreach (var local in new[] { "http://localhost:1234/v1", "192.168.1.5:8080", "http://10.0.0.3", "http://172.20.1.1", "http://nas.local:11434", "https://x.org:11434" }) Equal(null, Missing(TranslatorKind.OpenAiChat, local), local);
            foreach (var far in new[] { "https://172.32.1.1", "https://api.openai.com/v1", "https://192.169.1.1" }) True(Missing(TranslatorKind.OpenAiChat, far) is not null, far);
        });
        Test("translate: another service steps in, and says so", () =>
        {
            var keys = new Dictionary<string, string>();
            var service = new FakeService(c => c.Json["model"]!.ToString() == "good" ? FakeService.Reply.Chat(c, null, "Tốt") : FakeService.Reply.Error(c.Json["model"] + " is broken", HttpStatusCode.InternalServerError));
            TranslatorProfile deepl = new() { Id = "deepl", Kind = TranslatorKind.DeepL }, bad = Model("bad", id: "bad"), good = Model("good", id: "good");
            var config = new AppConfig { Translators = [deepl, bad, good], MainTranslator = "deepl" };
            var desk = new Dispatcher(config, new Translator(new HttpClient(service)), id => keys.GetValueOrDefault(id, ""));
            Equal("bad", desk.Default().Service.Id); True(desk.Default().Note!.Contains("DeepL") && desk.Default().Note!.Contains("key"), desk.Default().Note!);
            keys["deepl"] = "k"; Equal(("deepl", (string?)null), (desk.Default().Service.Id, desk.Default().Note)); Equal("bad", desk.Default(TextTask.Explain).Service.Id, "needs a model"); Equal(null, desk.Default(TextTask.Explain).Note);
            config.MainTranslator = "bad";
            TextAnswer Ask(bool backup) => Run(() => desk.AskAsync(TextTask.Translate, bad, "Good", "auto", "vi", backup: backup));
            Fails<ServiceException>(() => { Ask(true); return Task.CompletedTask; }); Equal(1, service.Calls.Count, "no backup was chosen, so nothing goes to another service");
            config.BackupTranslator = "good"; var answer = Ask(true); Equal(("Tốt", "good", true), (answer.Text, answer.Service.Id, answer.Backup)); Fails<ServiceException>(() => { Ask(false); return Task.CompletedTask; });
            Equal(("Tốt", true), (Run(() => desk.AskLinesAsync(["Good"], "auto", "vi")) is var l ? l.Texts[0] : "", true));
            config.Translators[2] = Model("bad2", id: "good"); True(Fails<ServiceException>(() => { Ask(true); return Task.CompletedTask; }).Message.Contains("bad is broken"), "the first error is shown");
            // Order and number of compared services.
            config.WindowTranslators = ["good", "deepl", "gone"]; Equal("good deepl", string.Join(' ', desk.Chosen(TextTask.Translate).Services.Select(p => p.Id))); Equal("good", string.Join(' ', desk.Chosen(TextTask.Polish).Services.Select(p => p.Id)));
            config.WindowTranslators = []; Equal("bad", desk.Chosen(TextTask.Translate).Services.Single().Id);
            config.Translators = [deepl]; True(Fails<ServiceException>(() => { desk.Default(TextTask.Explain); return Task.CompletedTask; }).Message.Contains("language model"));
            config.Translators = [deepl with { Enabled = false }]; Fails<ServiceException>(() => { desk.Default(); return Task.CompletedTask; });
        });
        Test("translate: the language of a reply", () =>
        {
            ReplaceTargets.Forget();
            var now = new DateTime(2026, 1, 1);
            var config = new AppConfig { TranslateTo = "vi", TranslateSecond = "en" };
            (string, bool) Reply(string program = "chat", string text = "Xin chào, tôi là người Việt", int minutes = 0) => ReplaceTargets.Resolve(config, text, program, now.AddMinutes(minutes));
            ReplaceTargets.Remember("chat", "これはテストです", now);
            Equal(("en", false), Reply()); config.ReplaceTarget = "de"; Equal(("de", false), Reply()); config.ReplaceTarget = ReplaceTargets.Reverse; Equal(("ja", true), Reply());
            Equal(("en", false), Reply("mail")); Equal(("vi", false), Reply(text: "これはテストです")); Equal(("ja", true), Reply(minutes: 29)); Equal(("ja", true), Reply(minutes: 50), "using it renews it"); Equal(("en", false), Reply(minutes: 90));
            for (int i = 0; i < 20; i++) ReplaceTargets.Remember("p" + i, "これはテストです", now.AddSeconds(i)); Equal(("en", false), Reply("p4")); Equal(("ja", true), Reply("p5"));
            ReplaceTargets.Forget();
        });
        Test("translate: answers and history are remembered", () =>
        {
            TranslatorProfile a = Model("a", id: "a"), b = Model("b", id: "b");
            var request = new TextRequest(TextTask.Translate, "Hello", "auto", "vi", PolishTone.Natural);
            var cache = new AnswerCache();
            cache.Add(request, new TextAnswer("Chào", b, 1, "note", Backup: true));
            Equal(null, cache.Find(request, a)); Equal(("Chào", false), (cache.Find(request, b)!.Text, cache.Find(request, b)!.Backup)); Equal(null, cache.Find(request with { Target = "ja" }, b)); True(cache.Find(request with { Tone = PolishTone.Concise }, b) is not null, "the tone does not matter here"); Equal(null, cache.Find(request, b with { Model = "other" }));
            for (int i = 0; i < 24; i++) cache.Add(request with { Text = "t" + i }, new TextAnswer("x", a, 1)); Equal(null, cache.Find(request, b)); True(cache.Find(request with { Text = "t0" }, a) is not null);
            TranslationHistory.Clear();
            TranslationHistory.Add(request, "vi", new TextAnswer("Chào", a, 1)); TranslationHistory.Add(request with { Text = "Bye" }, "vi", new TextAnswer("Tạm biệt", a, 1)); TranslationHistory.Add(request, "vi", new TextAnswer("Xin chào", b, 1)); TranslationHistory.Add(request, "vi", new TextAnswer("Chào bạn", a, 1));
            Equal("Hello: Xin chào, Chào bạn; Bye: Tạm biệt", string.Join("; ", TranslationHistory.Entries.Select(e => e.Request.Text + ": " + string.Join(", ", e.Answers.Select(x => x.Text)))));
            for (int i = 0; i < 40; i++) TranslationHistory.Add(request with { Text = "t" + i }, "vi", new TextAnswer("x", a, 1)); Equal(30, TranslationHistory.Entries.Count); TranslationHistory.Clear();
        });
        Test("translate: words, names and lines", () =>
        {
            foreach (var word in new[] { "serendipity", "xin chào", "well-known", "give up on", "日本" }) True(TextTasks.IsWord(word), word);
            foreach (var other in new[] { "", "one two three four", "https://x.org", "a@b.c", "example.com", "C:\\x", "f(x)", "a\nb", "1234", new string('a', 41) }) True(!TextTasks.IsWord(other), other);
            Equal(("/həˈləʊ/", "noun: a greeting"), TextTasks.ReadEntry("/həˈləʊ/\nnoun: a greeting")!.Value); Equal(("", "a greeting"), TextTasks.ReadEntry("a greeting")!.Value); Equal(null, TextTasks.ReadEntry("-")); Equal(681, TextTasks.ReadEntry(new string('a', 900))!.Value.Meaning.Length);
            Equal("One line.\n\nNext paragraph\n- item\n- item two\n1. first", TextTasks.MergeLines("One\r\nline.\n\nNext para-\ngraph\n- item\n- item\n two\n1. first")); Equal("你好世界", TextTasks.MergeLines("你好\n世界"));
            Equal("parse Http Request", TextTasks.SplitNames("parseHttpRequest")); Equal("max retry count", TextTasks.SplitNames("max_retry_count")); Equal("HTTP Server2 Go", TextTasks.SplitNames("HTTPServer2Go")); True(TextTasks.HasNames("fontSize") && !TextTasks.HasNames("font size") && !TextTasks.HasNames("https://x.org/fontSize"));
        });
        Test("translate: marks in explanations", () =>
        {
            static string Show(IReadOnlyList<TextSpan> spans) => string.Concat(spans.Select(s => s.Kind switch { TextSpanKind.Bold => $"<b>{s.Text}</b>", TextSpanKind.Code => $"<c>{s.Text}</c>", _ => s.Text }));
            string Parse(string text) => string.Join("|", LightMarkdown.Parse(text).Select(l => l switch
            {
                MarkdownLine.Heading h => "#" + Show(h.Spans), MarkdownLine.Bullet b => $"{b.Indent}-" + Show(b.Spans), MarkdownLine.Code c => ">" + c.Text, MarkdownLine.Blank => "", MarkdownLine.Paragraph p => Show(p.Spans),
            }));
            Equal("#Title|0-one <b>two</b>|1-<c>x*y</c>|| a|>if (a)|>  b", Parse("## Title\n- one **two**\n  * `x*y`\n\n a\n```c\nif (a)\n  b\n```")); Equal("**half open|`code|a ** b|#5 is", Parse("**half open\n`code\na ** b\n#5 is"));
            Equal("Title\n- one two\nif", LightMarkdown.Plain("# Title\n* one **two**\n```\nif\n```"));
        });
        Test("config: new translation settings survive a restart, and nonsense does not", () =>
        {
            var config = new AppConfig { WindowTranslators = ["a", "b"], BackupTranslator = "b", ReplaceTarget = "reverse", PolishTone = PolishTone.Concise, PictureTranslation = PictureTranslationView.SideBySide, WindowPlaces = { ["translate"] = new WindowPlace(-5, 7, 400, 300) }, TranslateTextSize = 99 };
            var back = AppConfig.Parse(config.ToJson());
            Equal(("a b", "b", "reverse", PolishTone.Concise, PictureTranslationView.SideBySide, new WindowPlace(-5, 7, 400, 300), 22f), (string.Join(' ', back.WindowTranslators), back.BackupTranslator, back.ReplaceTarget, back.PolishTone, back.PictureTranslation, back.WindowPlaces["translate"], back.TranslateTextSize));
            var old = AppConfig.Parse("{}"); True(!old.TranslateWhileTyping && old.PictureTranslation == PictureTranslationView.InPlace && old.TranslateTextSize == 13.5f && old.BackupTranslator == "" && old.WindowTranslators.Count == 0);
        });
        Test("translate: settings of version 0.1.0 are still read", () =>
        {
            // What that version wrote: no region, no order of services, nothing about pictures or typing.
            var c = AppConfig.Parse("""
                {
                  "translatePlacement": "RememberLast",
                  "translators": [
                    { "id": "google", "kind": "Google", "name": "", "enabled": false, "endpoint": "", "model": "", "account": "", "prompt": "", "bodyTemplate": "{\u0022text\u0022:\u0022{{text}}\u0022}", "responsePath": "data" },
                    { "id": "t1", "kind": "Tencent", "name": "My cloud", "enabled": true, "endpoint": "", "model": "", "account": "AKID1", "prompt": "", "bodyTemplate": "{}", "responsePath": "data" },
                    { "id": "c1", "kind": "Anthropic", "name": "Claude", "enabled": true, "endpoint": "https://api.anthropic.com/v1", "model": "claude-haiku-4-5", "account": "", "prompt": "Into {to}", "bodyTemplate": "{}", "responsePath": "data" }
                  ],
                  "translateFrom": "auto", "translateTo": "ja", "translateSecond": "vi", "mainTranslator": "t1"
                }
                """);
            Equal((TranslateWindowPlacement.RememberLast, "auto", "ja", "vi", "t1"), (c.TranslatePlacement, c.TranslateFrom, c.TranslateTo, c.TranslateSecond, c.MainTranslator));
            Equal("google False, t1 True, c1 True", string.Join(", ", c.Translators.Select(t => $"{t.Id} {t.Enabled}"))); Equal("""{"text":"{{text}}"}""", c.Translators[0].BodyTemplate);
            Equal((TranslatorKind.Tencent, "My cloud", "AKID1", TranslatorProfile.DefaultRegion, ""), (c.Translators[1].Kind, c.Translators[1].Name, c.Translators[1].Account, c.Translators[1].Region, c.Translators[1].Headers));
            Equal((TranslatorKind.Anthropic, "claude-haiku-4-5", "Into {to}"), (c.Translators[2].Kind, c.Translators[2].Model, c.Translators[2].Prompt));
            // Nothing is sent to more places than before the update.
            Equal(("", 0, false), (c.BackupTranslator, c.WindowTranslators.Count, c.TranslateWhileTyping)); Equal("t1", c.DefaultTranslator!.Id);
        });
        Test("translate: the language guess does not depend on upper case", () =>
        {
            foreach (var (code, text) in ((string, string)[])[("vi", "TÔI KHÔNG BIẾT"), ("de", "Ich weiß NICHT, OB DAS IST"), ("tr", "Bu DEĞİL, bir için"), ("en", "THE END OF IT"), ("en", "Lorem ipsum"), ("fr", "\"Je ne sais pas\" (nous avons)"), ("uk", "Привіт, як справи"), ("ru", "Привет, как дела"), ("auto", "123 456")])
                Equal(code, Languages.Detect(text), text);
        });
    }
}
