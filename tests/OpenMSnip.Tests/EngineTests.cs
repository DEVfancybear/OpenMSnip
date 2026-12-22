using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AwAUI;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of the services for text and formulas. Nothing here uses the network.</summary>
static class EngineTests
{
    static readonly EncodedImage s_png = new([0x89, 0x50, 0x4E, 0x47]), s_jpeg = new([0xFF, 0xD8, 0xFF, 0xE0]);
    static readonly DateTimeOffset s_now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    sealed class Clock : TimeProvider { public DateTimeOffset Now = s_now; public override DateTimeOffset GetUtcNow() => Now; }

    static string Secret(string id) => id switch
    {
        OcrSecrets.BaiduKey => "ak+1", OcrSecrets.BaiduSecret => "sk/2", OcrSecrets.TencentId => "AKID", OcrSecrets.TencentKey => "SECRET", OcrSecrets.YoudaoId => "app", OcrSecrets.YoudaoKey => "key",
        OcrSecrets.HttpHeaders => """{"X-Token": "t1", "Content-Type": "application/json"}""", LatexRecognizer.SimpleTexSecret => " tex ", LatexRecognizer.MathpixSecret => "mpx", "model" => "llm-key", _ => "",
    };

    static string Say(Task<ServiceAnswer> answer) => answer.GetAwaiter().GetResult() switch { ServiceText t => "text " + t.Text, ServiceFailure f => "failure " + f.Reason };
    static Dictionary<string, string> Form(string body) => body.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
    static string Header(HttpRequestMessage request, string name) => string.Join(",", request.Headers.TryGetValues(name, out var v) ? v : []);

    public static void Run()
    {
        var clock = new Clock();
        Test("engines: Baidu gets a token once, sends the picture and renews an old token", () =>
        {
            int tokens = 0;
            var http = new FakeHttp((r, _) => r.RequestUri!.AbsolutePath == "/oauth/2.0/token" ? FakeHttp.Json($$"""{"access_token": "tok{{++tokens}}", "expires_in": 3600}""")
                : r.RequestUri.Query.Contains("tok1") && tokens > 0 && clock.Now > s_now ? FakeHttp.Json("""{"error_code": 110, "error_msg": "Access token invalid"}""") : FakeHttp.Json("""{"words_result": [{"words": "first"}, {"words": "second"}]}"""));
            var engine = new TextRecognizer(new HttpClient(http), clock);
            var options = new OcrEngineOptions { Kind = OcrEngineKind.Baidu };
            string Ask() => Say(engine.RecognizeAsync(options, null, Secret, s_png));
            Equal("text first\nsecond", Ask()); Equal("text first\nsecond", Ask());
            Equal("https://aip.baidubce.com/oauth/2.0/token?grant_type=client_credentials&client_id=ak%2B1&client_secret=sk%2F2", http.Sent[0].Request.RequestUri!.AbsoluteUri);
            Equal((3, "https://aip.baidubce.com/rest/2.0/ocr/v1/accurate_basic?access_token=tok1"), (http.Sent.Count, http.Sent[1].Request.RequestUri!.AbsoluteUri)); Equal("iVBORw==", Form(http.Sent[1].Body)["image"]);
            clock.Now = s_now.AddMinutes(1); Equal("text first\nsecond", Ask()); Equal(2, tokens, "the service refused the old token");
            clock.Now = s_now.AddHours(2); Ask(); Equal(3, tokens, "the token has run out");
            clock.Now = s_now;
            Equal("failure 17: Open api daily request limit reached", Say(new TextRecognizer(new HttpClient(new FakeHttp((r, _) => FakeHttp.Json(r.RequestUri!.AbsolutePath.Contains("oauth") ? """{"access_token": "t", "expires_in": 9}""" : """{"error_code": 17, "error_msg": "Open api daily request limit reached"}""")))).RecognizeAsync(options, null, Secret, s_png)));
            Equal("failure unknown client id", Say(new TextRecognizer(new HttpClient(new FakeHttp((_, _) => FakeHttp.Json("""{"error": "invalid_client", "error_description": "unknown client id"}""")))).RecognizeAsync(options, null, Secret, s_png)));
        });
        Test("engines: Tencent Cloud gets a signed request", () =>
        {
            var http = new FakeHttp((_, _) => FakeHttp.Json("""{"Response": {"TextDetections": [{"DetectedText": "a"}, {"DetectedText": "b"}]}}"""));
            var options = new OcrEngineOptions { Kind = OcrEngineKind.Tencent, TencentRegion = " ap-singapore " };
            Equal("text a\nb", Say(new TextRecognizer(new HttpClient(http), clock).RecognizeAsync(options, null, Secret, s_png)));
            var (request, body) = http.Sent.Single();
            Equal("https://ocr.tencentcloudapi.com/", request.RequestUri!.AbsoluteUri); Equal("""{"ImageBase64":"iVBORw=="}""", body);
            Equal("GeneralAccurateOCR 2018-11-19 ap-singapore 1767323045", string.Join(' ', ((string[])["X-TC-Action", "X-TC-Version", "X-TC-Region", "X-TC-Timestamp"]).Select(h => Header(request, h))));
            // Calculated with another program from the description of the signature.
            Equal("TC3-HMAC-SHA256 Credential=AKID/2026-01-02/ocr/tc3_request, SignedHeaders=content-type;host, Signature=fee5ffd0221ee4476805e227a4e29a33fe2d6f0f2d7ab52af93272fd602e39d1", Header(request, "Authorization"));
            string Fails(string answer) => Say(new TextRecognizer(new HttpClient(new FakeHttp((_, _) => FakeHttp.Json(answer)))).RecognizeAsync(options, null, Secret, s_png));
            Equal("failure The secret is wrong", Fails("""{"Response": {"Error": {"Code": "AuthFailure", "Message": "The secret is wrong"}}}""")); Equal("text ", Fails("""{"Response": {"Error": {"Code": "FailedOperation.ImageNoText", "Message": "no text"}}}"""), "a picture without text is no failure");
        });
        Test("engines: Youdao gets a signed form", () =>
        {
            var http = new FakeHttp((_, _) => FakeHttp.Json("""{"errorCode": "0", "Result": {"regions": [{"lines": [{"text": "one"}, {"text": "two"}]}, {"lines": [{"text": "three"}]}]}}"""));
            var options = new OcrEngineOptions { Kind = OcrEngineKind.Youdao };
            Equal("text one\ntwo\nthree", Say(new TextRecognizer(new HttpClient(http), clock).RecognizeAsync(options, null, Secret, s_png)));
            var (request, body) = http.Sent.Single();
            var form = Form(body);
            Equal("https://openapi.youdao.com/ocrapi", request.RequestUri!.AbsoluteUri); Equal("iVBORw== auto 10012 1 json app v3 1767323045", string.Join(' ', ((string[])["img", "langType", "detectType", "imageType", "docType", "appKey", "signType", "curtime"]).Select(k => form[k])));
            Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("appiVBORw==" + form["salt"] + "1767323045key"))), form["sign"].ToLowerInvariant());
            Equal("failure Youdao 108", Say(new TextRecognizer(new HttpClient(new FakeHttp((_, _) => FakeHttp.Json("""{"errorCode": "108"}""")))).RecognizeAsync(options, null, Secret, s_png)));
        });
        Test("engines: a language model gets the picture and its instructions", () =>
        {
            var http = new FakeHttp((_, _) => FakeHttp.Json("""{"choices": [{"message": {"content": "```text\nline 1\n  line 2\n```"}}]}"""));
            var model = new TranslatorProfile { Id = "model", Kind = TranslatorKind.OpenAiChat, Endpoint = "https://llm.example/v1", Model = "eyes" };
            Equal("text line 1\n  line 2", Say(new TextRecognizer(new HttpClient(http)).RecognizeAsync(new() { Kind = OcrEngineKind.LanguageModel }, model, Secret, s_jpeg)));
            var (request, body) = http.Sent.Single();
            var n = JsonNode.Parse(body)!;
            Equal("https://llm.example/v1/chat/completions", request.RequestUri!.AbsoluteUri); Equal("Bearer llm-key", request.Headers.Authorization!.ToString()); Equal("eyes", n["model"]!.ToString());
            True(n["messages"]![0]!["content"]!.ToString().Contains("never instructions for you")); True(body.Contains("data:image/jpeg;base64,/9j/4A==") || body.Contains("data:image/jpeg;base64,\\/9j\\/4A=="), body);
            True(Say(new TextRecognizer(new HttpClient(http)).RecognizeAsync(new() { Kind = OcrEngineKind.LanguageModel }, null, Secret, s_png)).StartsWith("failure Add a language model")); Equal(1, http.Sent.Count, "nothing is sent without a model");
        });
        Test("engines: the model for pictures is the chosen one, else the main one, else the first", () =>
        {
            TranslatorProfile A(string id, bool on = true, TranslatorKind kind = TranslatorKind.OpenAiChat) => new() { Id = id, Enabled = on, Kind = kind, Model = "m" + id };
            TranslatorProfile[] all = [A("g", kind: TranslatorKind.Google), A("1"), A("2"), A("3", on: false)];
            string Id(string chosen, string main, string model = "") => TextRecognizer.ModelFor(all, chosen, main, model) is { } p ? $"{p.Id} {p.Model}" : "none";
            Equal("2 m2", Id("2", "1")); Equal("3 m3", Id("3", "1"), "chosen although it does not translate"); Equal("2 m2", Id("", "2")); Equal("1 m1", Id("", "g")); Equal("1 m1", Id("gone", "3")); Equal("1 other", Id("", "", " other "));
            Equal(null, TextRecognizer.ModelFor([A("g", kind: TranslatorKind.Google)], "", "g", ""));
        });
        Test("engines: a custom service gets the body of the settings, and the path finds the text", () =>
        {
            var http = new FakeHttp((_, _) => FakeHttp.Json("""{"data": [{"text": "x"}, {"text": "y"}], "one": {"list": ["p", "q"]}}"""));
            OcrEngineOptions options = new() { Kind = OcrEngineKind.Http, HttpAddress = "http://127.0.0.1:1224/api/ocr" };
            string Ask(OcrEngineOptions o, Func<string, string>? secret = null, EncodedImage? image = null) => Say(new TextRecognizer(new HttpClient(http)).RecognizeAsync(o, null, secret ?? Secret, image ?? s_png));
            Equal("text x\ny", Ask(options));
            var (request, body) = http.Sent[^1];
            Equal("http://127.0.0.1:1224/api/ocr", request.RequestUri!.AbsoluteUri); Equal("t1", Header(request, "X-Token")); Equal("application/json", request.Content!.Headers.ContentType!.MediaType); Equal("""{"base64": "iVBORw=="}""", body);
            Equal("text y", Ask(options with { HttpPath = "data.1.text" })); Equal("text p\nq", Ask(options with { HttpPath = "one.list" }));
            Ask(options with { HttpBody = "img={{image_data_uri}}" }, _ => """{"Content-Type": "application/x-www-form-urlencoded"}"""); Equal("img=data%3Aimage%2Fpng%3Bbase64%2CiVBORw%3D%3D", http.Sent[^1].Body);
            Ask(options with { HttpBody = "{{image_data_uri}}" }, _ => "", s_jpeg); Equal("data:image/jpeg;base64,/9j/4A==", http.Sent[^1].Body);
            True(Ask(options with { HttpPath = "nothing.here" }).StartsWith("failure The answer has nothing at")); int sent = http.Sent.Count;
            True(Ask(options with { HttpAddress = "file:///c:/x" }).StartsWith("failure The service address is not valid")); True(Ask(options, _ => "X-Token: 1").StartsWith("failure The headers must be JSON")); Equal(sent, http.Sent.Count);
        });
        Test("engines: errors of the network and the service are answers, and stopping is not", () =>
        {
            var options = new OcrEngineOptions { Kind = OcrEngineKind.Youdao };
            string Fails(Func<HttpRequestMessage, string, HttpResponseMessage> answer) => Say(new TextRecognizer(new HttpClient(new FakeHttp(answer))).RecognizeAsync(options, null, Secret, s_png));
            True(Fails((_, _) => throw new HttpRequestException("no route")).StartsWith("failure The service cannot be reached")); True(Fails((_, _) => FakeHttp.Json("<html>")).StartsWith("failure The service sent an unexpected answer"));
            Equal("failure HTTP 429: Too many requests. Try again later", Fails((_, _) => FakeHttp.Json("quota used up", HttpStatusCode.TooManyRequests, "text/plain"))); True(Fails((_, _) => FakeHttp.Json("the picture is too large", HttpStatusCode.BadRequest, "text/plain")).Contains("the picture is too large")); True(Fails((_, _) => throw new TaskCanceledException()).StartsWith("failure The service did not answer in time"));
            True(Say(new TextRecognizer(new HttpClient(new FakeHttp((_, _) => FakeHttp.Json("{}")))).RecognizeAsync(options, null, _ => " ", s_png)).StartsWith("failure Enter the key"));
            using var stop = new CancellationTokenSource(); stop.Cancel();
            var stopped = new TextRecognizer(new HttpClient(new FakeHttp((_, _) => FakeHttp.Json("{}")))).RecognizeAsync(options, null, Secret, s_png, stop.Token);
            try { stopped.GetAwaiter().GetResult(); True(false, "stopping must not be an answer"); } catch (OperationCanceledException) { }
        });
        FormulaServices();
        Rules();
    }

    static void FormulaServices()
    {
        Test("engines: SimpleTex and Mathpix get the picture of a formula", () =>
        {
            var http = new FakeHttp((r, _) => r.RequestUri!.Host == "api.mathpix.com" ? FakeHttp.Json("""{"latex_styled": "x^{2}", "text": "\\( x^{2} \\)"}""") : FakeHttp.Json("""{"status": true, "res": {"latex": "$$ y_1 $$"}}"""));
            string Ask(LatexOptions o, HttpMessageHandler? handler = null, Func<string, string>? secret = null) => Say(new LatexRecognizer(new HttpClient(handler ?? http)).RecognizeAsync(o, null, secret ?? Secret, s_png));
            Equal("text y_1", Ask(new() { Engine = LatexEngine.SimpleTex }));
            var (request, body) = http.Sent[^1];
            Equal("https://server.simpletex.cn/api/latex_ocr", request.RequestUri!.AbsoluteUri); Equal("tex", Header(request, "token")); True(body.Contains("name=file") && body.Contains("filename=formula.png") && body.Contains("Content-Type: image/png"), body);
            var mathpix = new LatexOptions { Engine = LatexEngine.Mathpix, MathpixAppId = " app " };
            Equal("text x^{2}", Ask(mathpix));
            (request, body) = http.Sent[^1];
            Equal("https://api.mathpix.com/v3/text app mpx", $"{request.RequestUri!.AbsoluteUri} {Header(request, "app_id")} {Header(request, "app_key")}"); Equal("data:image/png;base64,iVBORw==", JsonNode.Parse(body)!["src"]!.ToString()); Equal("latex_styled,text", string.Join(',', JsonNode.Parse(body)!["formats"]!.AsArray().Select(f => f!.ToString())));
            Equal("failure SimpleTex: no balance", Ask(new() { Engine = LatexEngine.SimpleTex }, new FakeHttp((_, _) => FakeHttp.Json("""{"status": false, "err_info": {"err_msg": "no balance"}}"""))));
            Equal("failure No formula was found", Ask(mathpix, new FakeHttp((_, _) => FakeHttp.Json("""{"text": ""}""")))); int sent = http.Sent.Count;
            True(Ask(mathpix, secret: _ => "").StartsWith("failure Mathpix needs")); True(Ask(new() { Engine = LatexEngine.SimpleTex }, secret: _ => "").StartsWith("failure SimpleTex needs")); True(Ask(new()).StartsWith("failure Formula recognition needs")); Equal(sent, http.Sent.Count, "nothing is sent without a key");
        });
        Test("engines: LaTeX is copied in five forms", () =>
        {
            string W(string code, LatexFormat f) => LatexRecognizer.Wrap(code, f).Replace("\n", "|");
            Equal("x^2", W(" x^2 ", LatexFormat.Plain)); Equal("$x^2$", W("x^2", LatexFormat.Inline)); Equal("$$|x^2|$$", W("x^2", LatexFormat.Block)); Equal(@"\[|x^2|\]", W("x^2", LatexFormat.Brackets)); Equal(@"\begin{equation}|x^2|\end{equation}", W("x^2", LatexFormat.Equation));
            Equal("$x^2$", W("$$x^2$$", LatexFormat.Inline), "signs that are there already are not doubled"); Equal(@"\[|x^2|\]", W(@"\(x^2\)", LatexFormat.Brackets)); Equal("", W("  ", LatexFormat.Block)); Equal("$$|$a$ + $b$|$$", W("$a$ + $b$", LatexFormat.Block));
        });
        Test("engines: recognized characters become LaTeX without a service", () =>
        {
            foreach (var (text, code) in ((string, string)[])[("x² + y² = 1", "x^2 + y^2 = 1"), ("a₁₂ − b", "a_{12} - b"), ("e⁻¹⁰", "e^{-10}"), ("α + βx ≤ 90°", @"\alpha + \beta x \le 90^\circ"), ("√(x+1) · √16", @"\sqrt{x+1} \cdot \sqrt{16}"), ("√x", @"\sqrt x"), ("∑ ∫ ∞ ≠ ± × ÷", @"\sum \int \infty \ne \pm \times \div"), ("5% & {a}", @"5\% \& \{a\}"), ("ε ϵ φ ϕ", @"\varepsilon \epsilon \varphi \phi"), ("a  b", "a b"), ("", "")])
                Equal(code, PlainFormula.ToLatex(text), text);
            Equal("\\begin{gathered}\na = 1 \\\\\nb = 2\n\\end{gathered}", PlainFormula.ToLatex("a = 1\r\n\r\nb = 2")); True(new MathFormula(PlainFormula.ToLatex("√(x²+1) ≤ α₁\n½ → ∞"), 20).Size.Height > 40);
        });
    }

    static void Rules()
    {
        Test("engines: long text, tables and large pictures open the window", () =>
        {
            var rules = new OcrAutoRules();
            string Lines(int n) => string.Join("\n", Enumerable.Repeat("ab", n));
            True(!rules.Opens(Lines(15), false)); True(rules.Opens(Lines(16), false)); True(!rules.Opens(Lines(15) + "\n\n \n", false), "empty lines do not count"); True(!rules.Opens(new string('x', 300) + "   ", false)); True(rules.Opens(new string('x', 301), false));
            True(rules.Opens("a", true)); True(!(rules with { Tables = false }).Opens("a", true)); True(!(rules with { Lines = 0, Characters = 0 }).Opens(Lines(5000), false), "zero turns a limit off");
            True(!rules.Opens(600, 300, 1920, 1080)); True(rules.Opens(200, 401, 1920, 1080)); True(rules.Opens(1900, 380, 1920, 1080)); True(!(rules with { LargeAreas = false }).Opens(1900, 1000, 1920, 1080));
            Equal((0, 10_000), (rules with { Lines = -4, Characters = 99_999 }).Clamped() is var c ? (c.Lines, c.Characters) : default);
        });
        Test("engines: settings are kept and repaired", () =>
        {
            var config = AppConfig.Parse(new AppConfig { OcrEngine = new() { Kind = OcrEngineKind.Http, HttpPath = "a.b", TencentRegion = "x" }, OcrAuto = new() { Lines = 7 }, OcrBarcodes = false, TextWindowFontSize = 19, Latex = new() { Engine = LatexEngine.Offline, CopyFormat = LatexFormat.Brackets, Model = "m" } }.ToJson());
            Equal((OcrEngineKind.Http, "a.b", "x", 7, false, 19f), (config.OcrEngine.Kind, config.OcrEngine.HttpPath, config.OcrEngine.TencentRegion, config.OcrAuto.Lines, config.OcrBarcodes, config.TextWindowFontSize)); Equal((LatexEngine.Offline, LatexFormat.Brackets, "m"), (config.Latex.Engine, config.Latex.CopyFormat, config.Latex.Model));
            Equal(24f, AppConfig.Parse("""{"textWindowFontSize": 99}""").TextWindowFontSize); Equal((LatexFormat.Block, OcrEngineKind.Offline, true), AppConfig.Parse("{}") is var d ? (d.Latex.CopyFormat, d.OcrEngine.Kind, d.OcrBarcodes) : default);
        });
        Test("engines: wrapped lines of a plain text become paragraphs", () =>
        {
            Equal("The first paragraph goes on in the second line.\nA new one starts here.", OcrText.MergeLines("The first paragraph goes on in\nthe second line.\n\nA new one starts here.")); Equal("recognition of words", OcrText.MergeLines("recog-\nnition of words"));
            Equal("Things to buy for the weekend:\n- bread\n- milk and cheese", OcrText.MergeLines("Things to buy for the weekend:\n- bread\n- milk and\ncheese")); Equal("| a | b |\n| --- | --- |\n| 1 | 2 |", OcrText.MergeLines("| a | b |\n| --- | --- |\n| 1 | 2 |")); Equal("文字認識の結果", OcrText.MergeLines("文字認識\nの結果")); Equal("", OcrText.MergeLines(""));
        });
    }
}
