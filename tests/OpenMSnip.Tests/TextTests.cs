using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Minimal QR encoder (byte mode), used only to produce pictures for the decoder.</summary>
static class QrEncoder
{
    public static bool[,] Encode(string text, int level = 1, int mask = 3)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        int version = Enumerable.Range(1, 40).First(v => Capacity(v, level) * 8 >= 4 + (v < 10 ? 8 : 16) + bytes.Length * 8);
        var bits = new List<bool>();
        void Put(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }
        Put(4, 4); Put(bytes.Length, version < 10 ? 8 : 16);
        foreach (byte b in bytes) Put(b, 8);
        int capacity = Capacity(version, level) * 8;
        Put(0, Math.Min(4, capacity - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var data = new byte[capacity / 8];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i >> 3] |= (byte)(0x80 >> (i & 7));

        int total = QrTables.TotalCodewords(version), blocks = QrTables.Blocks(version, level), ec = QrTables.EcLength(version, level), length = total / blocks, shortBlocks = blocks - total % blocks;
        var parts = new List<(byte[] Data, byte[] Ec)>();
        for (int i = 0, at = 0; i < blocks; i++) { int n = length - ec + (i < shortBlocks ? 0 : 1); var d = data[at..(at + n)]; at += n; parts.Add((d, ReedSolomon.Remainder(d, ec))); }
        var stream = new List<byte>();
        for (int i = 0; i <= length - ec; i++) foreach (var p in parts) if (i < p.Data.Length) stream.Add(p.Data[i]);
        for (int i = 0; i < ec; i++) foreach (var p in parts) stream.Add(p.Ec[i]);

        int size = QrTables.Size(version);
        var m = new bool[size, size];
        void Finder(int cx, int cy) { for (int y = -4; y <= 4; y++) for (int x = -4; x <= 4; x++) if (cx + x >= 0 && cy + y >= 0 && cx + x < size && cy + y < size) m[cx + x, cy + y] = Math.Max(Math.Abs(x), Math.Abs(y)) is not 2 and not 4; }
        for (int i = 0; i < size; i++) m[6, i] = m[i, 6] = i % 2 == 0;
        Finder(3, 3); Finder(size - 4, 3); Finder(3, size - 4);
        var a = QrTables.AlignmentPositions(version);
        for (int i = 0; i < a.Length; i++) for (int j = 0; j < a.Length; j++)
            if (!(i == 0 && j == 0 || i == 0 && j == a.Length - 1 || i == a.Length - 1 && j == 0))
                for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++) m[a[i] + x, a[j] + y] = Math.Max(Math.Abs(x), Math.Abs(y)) != 1;
        int bit = 0;
        foreach (var (x, y) in QrTables.DataPath(version))
        {
            bool value = bit < stream.Count * 8 && (stream[bit >> 3] >> (7 - (bit & 7)) & 1) != 0;
            m[x, y] = value != QrTables.Mask(mask, x, y);
            bit++;
        }
        int f = QrTables.FormatWord(QrTables.BitsFromLevel(level) << 3 | mask);
        bool Bit(int i) => (f >> i & 1) != 0;
        for (int i = 0; i <= 5; i++) m[8, i] = Bit(i);
        m[8, 7] = Bit(6); m[8, 8] = Bit(7); m[7, 8] = Bit(8);
        for (int i = 9; i < 15; i++) m[14 - i, 8] = Bit(i);
        for (int i = 0; i < 8; i++) m[size - 1 - i, 8] = Bit(i);
        for (int i = 8; i < 15; i++) m[8, size - 15 + i] = Bit(i);
        m[8, size - 8] = true;
        return m;
    }

    static int Capacity(int v, int level) => QrTables.TotalCodewords(v) - QrTables.Blocks(v, level) * QrTables.EcLength(v, level);

    /// <summary>Draws the code rotated around the centre of a picture.</summary>
    public static Bitmap Draw(bool[,] m, float module, float degrees = 0, bool inverted = false, int margin = 40)
    {
        int n = m.GetLength(0), size = (int)(n * module * (degrees == 0 ? 1 : 1.42f)) + margin * 2;
        var image = new Bitmap(new PixelSize(size, size), PixelFormat.Bgra8888);
        float cos = MathF.Cos(degrees * MathF.PI / 180), sin = MathF.Sin(degrees * MathF.PI / 180);
        for (int y = 0; y < size; y++)
        {
            var row = image.GetRow(y);
            for (int x = 0; x < size; x++)
            {
                int dark = 0;
                foreach (var (ox, oy) in ((float, float)[])[(0.25f, 0.25f), (0.75f, 0.25f), (0.25f, 0.75f), (0.75f, 0.75f)])
                {
                    float dx = x + ox - size / 2f, dy = y + oy - size / 2f;
                    int i = (int)MathF.Floor((dx * cos + dy * sin) / module + n / 2f), j = (int)MathF.Floor((-dx * sin + dy * cos) / module + n / 2f);
                    if (i >= 0 && j >= 0 && i < n && j < n && m[i, j]) dark++;
                }
                byte v = (byte)(255 - dark * 60);
                if (inverted) v = (byte)(255 - v);
                row[x * 4] = row[x * 4 + 1] = row[x * 4 + 2] = v; row[x * 4 + 3] = 255;
            }
        }
        return image;
    }
}

sealed class FakeHttp(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Sent { get; } = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel);
        Sent.Add((request, body));
        return answer(request, body);
    }
    public static HttpResponseMessage Json(string text, HttpStatusCode code = HttpStatusCode.OK, string type = "application/json") => new(code) { Content = new StringContent(text, Encoding.UTF8, type) };
}

public static class TextTests
{
    internal static OcrLine Line(string text, float x, float y, float height = 16)
    {
        // Eight units per character, a wide gap for each double space.
        var words = new List<OcrWord>();
        float at = x;
        foreach (var part in text.Split(' '))
        {
            if (part.Length > 0) words.Add(new OcrWord(part, new Rect(at, y, part.Length * 8, height)));
            at += (part.Length + 1) * 8;
        }
        return new OcrLine(words, words.Select(w => w.Bounds).Aggregate(OcrText.Union));
    }

    static string Run(Func<Task<string>> f) => f().GetAwaiter().GetResult();

    public static void Run()
    {
        Test("text: every interface string has a Vietnamese text with the same placeholders", () =>
        {
            foreach (var (english, vietnamese) in L.Vietnamese)
            {
                static string Marks(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{+\w+\}+").Select(m => m.Value).Order());
                True(vietnamese.Trim().Length > 0, english); Equal(Marks(english), Marks(vietnamese), english);
            }
            // The sources are next to the tests in a checkout.
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "OpenMSnip"))) root = root.Parent;
            if (root is null) return;
            var missing = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\"))
                .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\\b(?:L\\.T|Tip)\\(\"((?:[^\"\\\\]|\\\\.)*)\"").Select(m => System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value)))
                .Concat(Enum.GetValues<GlobalAction>().Select(a => { L.SetLanguage(AppLanguage.English); return a.Title(); })).Concat(Enum.GetValues<CanvasAction>().Select(a => a.Title()))
                .Distinct().Where(s => !L.Vietnamese.ContainsKey(s)).ToList();
            True(missing.Count == 0, "missing: " + string.Join(" | ", missing));
            // Texts that nobody shows any more, and texts in two files, are removed.
            var sources = string.Join('\n', Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\")).Select(File.ReadAllText));
            var known = Directory.EnumerateFiles(Path.Combine(root.FullName, "src", "OpenMSnip.Core", "Resources"), "vi*.json").SelectMany(f => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))!.AsObject().Select(p => p.Key)).ToList();
            var unused = known.Where(s => !sources.Contains('"' + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + '"')).ToList();
            True(unused.Count == 0, "unused: " + string.Join(" | ", unused)); Equal("", string.Join(" | ", known.CountBy(s => s).Where(p => p.Value > 1).Select(p => p.Key)), "in two files");
            L.SetLanguage(AppLanguage.Vietnamese); Equal("Đã lưu: a.png", L.T("Saved: {0}", "a.png")); L.SetLanguage(AppLanguage.English); Equal("Undo", L.T("Undo"));
        });
        Test("qr: code words and check words of the standard's example", () =>
        {
            // ISO/IEC 18004 Annex I, "01234567" as version 1-M.
            byte[] data = [0x10, 0x20, 0x0C, 0x56, 0x61, 0x80, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11, 0xEC, 0x11];
            Equal("A524D4C1ED36C7872C55", Convert.ToHexString(ReedSolomon.Remainder(data, 10)));
            byte[] block = [.. data, 0xA5, 0x24, 0xD4, 0xC1, 0xED, 0x36, 0xC7, 0x87, 0x2C, 0x55];
            block[0] ^= 0x5A; block[7] ^= 0xFF; block[20] ^= 1; block[25] ^= 0x80; block[12] ^= 3;
            True(ReedSolomon.Correct(block, 10));
            Equal(Convert.ToHexString(data), Convert.ToHexString(block.AsSpan(0, 16)));
        });
        Test("qr: published data capacities", () =>
        {
            foreach (var (v, l, expected) in ((int, int, int)[])[(1, 0, 19), (1, 3, 9), (5, 2, 62), (7, 3, 66), (10, 0, 274), (10, 1, 216), (10, 2, 154), (10, 3, 122), (40, 0, 2956), (40, 1, 2334), (40, 2, 1666), (40, 3, 1276), (25, 1, 1000), (32, 2, 1115)])
                Equal(expected, QrTables.TotalCodewords(v) - QrTables.Blocks(v, l) * QrTables.EcLength(v, l), $"version {v} level {l}");
            for (int v = 1; v <= 40; v++) Equal(QrTables.TotalCodewords(v), QrTables.DataPath(v).Count() / 8, $"version {v}");
            Equal("6 30 58 86 114 142 170", string.Join(' ', QrTables.AlignmentPositions(40)));
        });
        Test("qr: sizes, masks, levels", () =>
        {
            foreach (int length in (int[])[5, 60, 180, 420, 900])
                for (int k = 0; k < 4; k++)
                {
                    var text = "https://example.com/" + new string('a', length) + k;
                    var found = QrDecoder.Decode(QrEncoder.Draw(QrEncoder.Encode(text, k, k * 2 + 1), 4));
                    Equal(1, found.Count, $"length {length} level {k}");
                    Equal(text, found[0].Text);
                }
        });
        Test("qr: rotated, inverted, small and unicode", () =>
        {
            var m = QrEncoder.Encode("Xin chào, 你好 https://example.org/?q=1");
            foreach (float angle in (float[])[7, 33, 45, 90, 180, 251]) Equal("Xin chào, 你好 https://example.org/?q=1", QrDecoder.Decode(QrEncoder.Draw(m, 5, angle)).SingleOrDefault()?.Text, $"angle {angle}");
            Equal(1, QrDecoder.Decode(QrEncoder.Draw(m, 5, inverted: true)).Count);
            Equal(1, QrDecoder.Decode(QrEncoder.Draw(m, 2, margin: 8)).Count);
            Equal(1, QrDecoder.Decode(QrEncoder.Draw(m, 3.3f, 3)).Count);
        });
        Test("qr: two codes on one picture, none on text", () =>
        {
            var a = QrEncoder.Draw(QrEncoder.Encode("first"), 5); var b = QrEncoder.Draw(QrEncoder.Encode("second code"), 6);
            var both = Pixels.Render(new PixelSize(a.Width + b.Width + 30, 420), 1, dc => { dc.DrawImage(a, new Rect(0, 60, a.Width, a.Height)); dc.DrawImage(b, new Rect(a.Width + 30, 10, b.Width, b.Height)); }, Color.White);
            Equal("first|second code", string.Join('|', QrDecoder.Decode(both).Select(c => c.Text).Order()));
            var plain = Pixels.Render(new PixelSize(600, 400), 1, dc => { for (int y = 0; y < 14; y++) TextRendering.Layout("The quick brown fox 口日田回 jumps " + y, 18, Color.Black).Paint(dc, new Point(10, 10 + y * 27)); }, Color.White);
            Equal(0, QrDecoder.Decode(plain).Count);
        });

        Test("ocr text: spaces between words but not between CJK characters", () =>
        {
            Equal("你好世界 hello world", OcrText.Join(["你", "好", "世", "界", "hello", "world"]));
            Equal("价格：25元", OcrText.Join(["价", "格", "：", "25元"]));
        });
        Test("ocr text: paragraphs, lists and indentation", () =>
        {
            var page = new OcrPage([Line("The first line of a paragraph that is long", 0, 0), Line("and it continues here until the very last", 0, 20), Line("word ends.", 0, 40), Line("A new paragraph starts after a larger gap", 0, 90), Line("- item one", 0, 130), Line("- item two", 0, 150)], 400, 200);
            Equal("The first line of a paragraph that is long and it continues here until the very last word ends.\nA new paragraph starts after a larger gap\n- item one\n- item two", OcrText.MergeParagraphs(page));
            var code = new OcrPage([Line("if (x)", 0, 0), Line("return 1;", 32, 20), Line("else", 0, 40)], 200, 60);
            Equal("if (x)\n    return 1;\nelse", OcrText.PreserveLines(code));
        });
        Test("ocr text: two columns are read one after the other", () =>
        {
            var lines = new List<OcrLine>();
            for (int i = 0; i < 5; i++) { lines.Add(Line($"left column line number {i}", 0, i * 22)); lines.Add(Line($"right column line number {i}", 300, i * 22)); }
            var text = OcrText.PreserveLines(new OcrPage(lines, 520, 120));
            True(text.IndexOf("left column line number 4") < text.IndexOf("right column line number 0"));
        });
        Test("ocr text: table", () =>
        {
            var page = new OcrPage([Line("Name     Count     Price", 0, 0), Line("Apple    12        3.50", 0, 24), Line("Pear     7         2.10", 0, 48)], 220, 70);
            var table = OcrText.Table(page)!;
            Equal("Name\tCount\tPrice\r\nApple\t12\t3.50\r\nPear\t7\t2.10", OcrText.ToTsv(table));
            True(OcrText.ToMarkdown(table).StartsWith("| Name | Count | Price |\n| --- | --- | --- |\n"));
            True(OcrText.Table(new OcrPage([Line("just some words", 0, 0), Line("and more words", 0, 24)], 200, 50)) is null);
        });
        Test("private data: found and located", () =>
        {
            string Kinds(string s) => string.Join(',', SensitiveText.Find(s).Select(f => f.Kind + "=" + s[f.Range]));
            Equal("Email=me@example.com", Kinds("mail me@example.com now"));
            Equal("Phone=13812345678", Kinds("tel 13812345678"));
            Equal("Phone=0912 345 678", Kinds("gọi 0912 345 678"));
            Equal("IpAddress=192.168.1.20", Kinds("host 192.168.1.20 ok"));
            Equal("BankCard=4111 1111 1111 1111", Kinds("card 4111 1111 1111 1111"));
            Equal("", Kinds("order 4111 1111 1112 version 1.2.3 at 12:30, 2026-12-22"));
            Equal("ApiKey=" + "sk-" + "abcdefghijklmnop1234", Kinds("key " + "sk-" + "abcdefghijklmnop1234"));
            var boxes = SensitiveText.Boxes(new OcrPage([Line("mail me@example.com now", 0, 0)], 200, 20));
            Equal(1, boxes.Count); True(boxes[0].X is > 35 and < 41 && boxes[0].Right is > 150 and < 160);
        });

        Test("languages: detection and target", () =>
        {
            foreach (var (code, text) in ((string, string)[])[("en", "The quick brown fox is here"), ("vi", "Xin chào, tôi là người Việt Nam"), ("zh-Hans", "你好，这是一个测试"), ("zh-Hant", "你好，這是一個測試"), ("ja", "これはテストです"), ("ko", "안녕하세요 세계"), ("ru", "Привет, как дела"), ("fr", "Bonjour, je suis dans la maison avec vous"), ("de", "Ich bin nicht hier und das ist gut"), ("th", "สวัสดี"), ("auto", "12345 !!")])
                Equal(code, Languages.Detect(text), text);
            Equal("vi", Languages.ResolveTarget("Hello there, this is a test", "auto", "vi", "en"));
            Equal("en", Languages.ResolveTarget("Xin chào, tôi là người Việt", "auto", "vi", "en"));
        });

        Test("translate: Google request and answer", () =>
        {
            var http = new FakeHttp((_, _) => FakeHttp.Json("""{"sentences":[{"trans":"Xin chào\n"},{"trans":"Thế giới"}]}"""));
            var t = new Translator(new HttpClient(http));
            Equal("Xin chào\n\nThế giới", Run(() => t.TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.Google }, "", "Hello\n\nWorld", "auto", "vi")));
            True(http.Sent[0].Body.Contains("tl=vi") && http.Sent[0].Body.EndsWith("q=Hello%0AWorld") && http.Sent[0].Request.RequestUri!.Query == "");
        });
        Test("translate: letters and accents that come apart are put together", () =>
        {
            // As Google sends them: a and a grave accent, an o with a circumflex and a hook above.
            string Answer(string body) => Run(() => new Translator(new HttpClient(new FakeHttp((_, _) => FakeHttp.Json(body)))).TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.Google }, "", "Good morning", "auto", "vi"));
            Equal("Ch\u00E0o bu\u1ED5i s\u00E1ng", Answer("""{"sentences":[{"trans":"Cha\u0300o bu\u00F4\u0309i sa\u0301ng"}]}"""));
        });
        Test("translate: DeepL, Microsoft, Tencent, webhook", () =>
        {
            var http = new FakeHttp((r, _) => r.RequestUri!.Host switch
            {
                "api-free.deepl.com" => FakeHttp.Json("""{"translations":[{"text":"A"},{"text":"B"}]}"""),
                "api.cognitive.microsofttranslator.com" => FakeHttp.Json("""[{"translations":[{"text":"M"}]}]"""),
                "tmt.tencentcloudapi.com" => FakeHttp.Json("""{"Response":{"TargetTextList":["T1","T2"]}}"""),
                _ => FakeHttp.Json("""{"data":{"items":[{"text":"W \"q\""}]}}"""),
            });
            var t = new Translator(new HttpClient(http));
            Equal("A\nB", Run(() => t.TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.DeepL }, "abc:fx", "a\nb", "auto", "zh-Hans")));
            True(http.Sent[^1].Body.Contains("\"ZH-HANS\"") && http.Sent[^1].Request.Headers.Authorization!.ToString() == "DeepL-Auth-Key abc:fx");
            Equal("M", Run(() => t.TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.Microsoft, Account = "eastasia" }, "k", "x", "en", "vi")));
            True(http.Sent[^1].Request.RequestUri!.Query == "?api-version=3.0&to=vi&from=en" && http.Sent[^1].Request.Headers.GetValues("Ocp-Apim-Subscription-Region").Single() == "eastasia");
            Equal("T1\nT2", Run(() => t.TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.Tencent, Account = "id" }, "k", "x\ny", "auto", "en")));
            Equal("W \"q\"", Run(() => t.TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.Webhook, Endpoint = "http://127.0.0.1:9/x", ResponsePath = "data.items[0].text" }, "", "say \"hi\" \\ there", "auto", "en")));
            Equal("say \"hi\" \\ there", JsonNode.Parse(http.Sent[^1].Body)!["text"]!.ToString());
        });
        Test("translate: language model streaming, numbered lines and retry", () =>
        {
            const string stream = "data: {\"choices\":[{\"delta\":{\"content\":\"<think>hm</think>Xin \"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"chào\"}}]}\n\ndata: [DONE]\n\n";
            var http = new FakeHttp((_, body) => body.Contains("temperature") ? FakeHttp.Json("""{"error":{"message":"temperature is not supported"}}""", HttpStatusCode.BadRequest) : FakeHttp.Json(stream, type: "text/event-stream"));
            var parts = new List<string>();
            var profile = new TranslatorProfile { Kind = TranslatorKind.OpenAiChat, Endpoint = "http://127.0.0.1:11434", Model = "m" };
            Equal("Xin chào", Run(() => new Translator(new HttpClient(http)).TranslateAsync(profile, "", "Hello", "auto", "vi", parts.Add)));
            Equal(2, http.Sent.Count); Equal("/v1/chat/completions", http.Sent[0].Request.RequestUri!.AbsolutePath); Equal("Xin ", parts[0]);
            Equal("Một|b|Ba", string.Join('|', Translator.Unpack("[[1]] Một\n[[3]] Ba", ["a", "b", "c"])));
        });
        Test("translate: Anthropic and Gemini formats", () =>
        {
            var http = new FakeHttp((r, _) => r.RequestUri!.Host.Contains("anthropic") ? FakeHttp.Json("""{"content":[{"type":"text","text":"C"}]}""") : FakeHttp.Json("""{"candidates":[{"content":{"parts":[{"text":"G"}]}}]}"""));
            var llm = new LlmClient(new HttpClient(http));
            Equal("C", Run(() => llm.AskAsync(new TranslatorProfile { Kind = TranslatorKind.Anthropic }, "key", "s", "u", [1, 2, 3])));
            var body = JsonNode.Parse(http.Sent[0].Body)!;
            True(http.Sent[0].Request.Headers.GetValues("x-api-key").Single() == "key" && body["messages"]![0]!["content"]![0]!["source"]!["data"]!.ToString() == "AQID" && body["temperature"] is null);
            Equal("G", Run(() => llm.AskAsync(new TranslatorProfile { Kind = TranslatorKind.Gemini, Model = "gemini-2.5-flash" }, "key", "s", "u")));
            True(http.Sent[1].Request.RequestUri!.AbsoluteUri == "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent");
        });
        Test("translate: errors are readable and keys are required", () =>
        {
            var t = new Translator(new HttpClient(new FakeHttp((_, _) => FakeHttp.Json("no", HttpStatusCode.Unauthorized))));
            try { Run(() => t.TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.DeepL }, "", "a", "auto", "en")); True(false); } catch (ServiceException) { }
            try { Run(() => t.TranslateAsync(new TranslatorProfile { Kind = TranslatorKind.DeepL }, "k", "a", "auto", "en")); True(false); } catch (ServiceException e) { Equal(401, e.Status); }
        });
        Test("latex: answers are cleaned", () =>
        {
            Equal("x^2", LatexRecognizer.Clean("```latex\n$$x^2$$\n```")); Equal(@"\frac{a}{b}", LatexRecognizer.Clean(@"\[ \frac{a}{b} \]")); Equal("$a$ and $b$", LatexRecognizer.Clean("$a$ and $b$"));
        });
        Test("secrets: encrypted on disk", () =>
        {
            var before = AppConfig.Directory;
            AppConfig.Directory = Path.Combine(Path.GetTempPath(), "openmsnip-secrets-" + Guid.NewGuid().ToString("N"));
            try
            {
                SecretStore.Reload(); SecretStore.Set("a", "top secret value"); SecretStore.Reload();
                Equal("top secret value", SecretStore.Get("a")); Equal("", SecretStore.Get("missing"));
                True(!File.ReadAllText(Path.Combine(AppConfig.Directory, "secrets.json")).Contains("secret value"));
                SecretStore.Set("a", ""); SecretStore.Reload(); Equal("", SecretStore.Get("a"));
            }
            finally { Directory.Delete(AppConfig.Directory, true); AppConfig.Directory = before; SecretStore.Reload(); }
        });
    }
}
