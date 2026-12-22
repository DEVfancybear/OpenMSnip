using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Ocr;
using OpenMSnip.Services;
using OpenMSnip.Translation;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static partial class UiTests
{
    /// <summary>A language model on this computer that "translates" by adding a prefix. No test uses the internet.</summary>
    sealed class LocalModel : IDisposable
    {
        readonly HttpListener _listener = new();
        public string Address { get; }
        public List<string> Requests { get; } = [];

        public LocalModel()
        {
            Address = $"http://localhost:{Random.Shared.Next(20000, 50000)}/";
            _listener.Prefixes.Add(Address);
            _listener.Start();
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
                    var answer = user == "image" ? "```latex\nE = mc^2\n```" : string.Join("\n", user.Split('\n').Select(l => l.StartsWith("[[") ? l.Insert(l.IndexOf("]]") + 3, "Dịch: ") : "Dịch: " + l));
                    var bytes = Encoding.UTF8.GetBytes(new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = answer } }) }.ToJsonString());
                    c.Response.ContentType = "application/json";
                    await c.Response.OutputStream.WriteAsync(bytes);
                    c.Response.Close();
                }
            });
        }

        public void Dispose() => _listener.Stop();
    }

    static async Task WaitFor(Func<bool> condition, string what, int seconds = 8)
    {
        for (int i = 0; i < seconds * 25; i++) { if (condition()) { await Frames(120); return; } await Task.Delay(40); }
        throw new AssertException("timed out waiting for " + what);
    }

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
            await Frames(1200);
            Save(w, "ocr-window");
            await Drag(w, new Point(70, 138), new Point(300, 160));
            Save(w, "ocr-selection");
            CloseAll();
        });
        await TestAsync("ui ocr: a QR code is offered as a link", async () =>
        {
            OcrView.Show(QrEncoder.Draw(QrEncoder.Encode("https://example.org/hello"), 6));
            var w = Newest;
            await Frames(1200);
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
        await TestAsync("ui selection: links and paths are recognized", () =>
        {
            Equal("https://www.example.com/a", SelectionBar.LinkIn(" www.example.com/a ")); True(SelectionBar.LinkIn("not a link") is null); True(SelectionBar.LinkIn("javascript:alert(1)") is null);
            var file = Path.Combine(AppConfig.Directory, "x.txt"); Directory.CreateDirectory(AppConfig.Directory); File.WriteAllText(file, "");
            Equal(file, SelectionBar.PathIn($"\"{file}\"")); True(SelectionBar.PathIn(@"\\server\share\x") is null);
            return Task.CompletedTask;
        });
    }
}
