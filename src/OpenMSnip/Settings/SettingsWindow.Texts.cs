using System.Diagnostics;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Ocr;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    /// <summary>The test of a service: still running, or what came out.</summary>
    sealed record Trial(bool Running, string Result);
    Trial? _textTrial, _formulaTrial;

    IEnumerable<Node> Text()
    {
        var auto = C.OcrAuto;
        bool automatic = C.OcrPresentation == OcrPresentation.Auto;
        return
        [
            Card(
            [
                Choice(L.T("Recognition engine"), C.OcrEngine.Kind == OcrEngineKind.Offline ? L.T("Pictures stay on this computer.") : L.T("Your pictures are sent to this service. Windows reads the text when it fails."), [.. Enum.GetValues<OcrEngineKind>().Select(k => (k, TextRecognizer.Name(k)))], C.OcrEngine.Kind, v => { C.OcrEngine = C.OcrEngine with { Kind = v }; _textTrial = null; }),
                .. EngineRows(C.OcrEngine),
                Choice(L.T("Recognition language"), L.T("Windows provides the languages. Add more under Windows Settings > Time & language > Language."), [("", L.T("Same as Windows")), .. OcrService.Languages], C.OcrLanguage, v => C.OcrLanguage = v),
                Switch(L.T("Read bar codes"), L.T("EAN, UPC, Code 128, Code 39, Data Matrix, Aztec and PDF417. QR codes are always read."), C.OcrBarcodes, v => C.OcrBarcodes = v),
            ]),
            Group(L.T("Result")),
            Card(
                Choice(L.T("Show the result"), L.T("Automatic copies short text and opens a window for long text."), [(OcrPresentation.Auto, L.T("Automatic")), (OcrPresentation.SilentCopy, L.T("Always copy")), (OcrPresentation.DualPane, L.T("Always open a window"))], C.OcrPresentation, v => C.OcrPresentation = v),
                automatic ? Number(L.T("Window for more lines than"), L.T("0 turns this rule off."), auto.Lines, 0, 200, 1, v => C.OcrAuto = C.OcrAuto with { Lines = (int)v }) : null,
                automatic ? Number(L.T("Window for more characters than"), L.T("0 turns this rule off."), auto.Characters, 0, 10_000, 50, v => C.OcrAuto = C.OcrAuto with { Characters = (int)v }) : null,
                automatic ? Switch(L.T("Window for tables"), null, auto.Tables, v => C.OcrAuto = C.OcrAuto with { Tables = v }) : null,
                automatic ? Switch(L.T("Window for large regions and long screenshots"), null, auto.LargeAreas, v => C.OcrAuto = C.OcrAuto with { LargeAreas = v }) : null,
                Switch(L.T("Join lines into paragraphs"), null, C.OcrMergeParagraphs, v => C.OcrMergeParagraphs = v),
                Choice(L.T("Search engine"), null, [.. Enum.GetValues<SearchEngine>().Select(e => (e, e.ToString()))], C.SearchEngine, v => C.SearchEngine = v)),
            Group(L.T("Formulas to LaTeX")),
            Card(
            [
                Choice(L.T("Service"), C.Latex.Engine == LatexEngine.Offline ? L.T("Pictures stay on this computer.") : L.T("The picture of the formula is sent to this service."), [.. Enum.GetValues<LatexEngine>().Select(e => (e, LatexRecognizer.Name(e)))], C.Latex.Engine, v => { C.Latex = C.Latex with { Engine = v }; _formulaTrial = null; }),
                .. EngineRows(C.Latex),
                Choice(L.T("Copy formulas as"), L.T("The window for formulas remembers the last choice."), [(LatexFormat.Plain, "LaTeX"), (LatexFormat.Inline, "$…$"), (LatexFormat.Block, "$$…$$"), (LatexFormat.Brackets, @"\[…\]"), (LatexFormat.Equation, "equation")], C.Latex.CopyFormat, v => C.Latex = C.Latex with { CopyFormat = v }),
            ]),
        ];
    }

    /// <summary>The fields of the chosen engine only.</summary>
    IEnumerable<Node> EngineRows(OcrEngineOptions o)
    {
        void Change(Func<OcrEngineOptions, OcrEngineOptions> change) => C.OcrEngine = change(C.OcrEngine);
        IEnumerable<Node> rows = o.Kind switch
        {
            OcrEngineKind.LanguageModel => ModelRows(o.ProfileId, o.Model, v => Change(x => x with { ProfileId = v }), v => Change(x => x with { Model = v })),
            OcrEngineKind.Baidu => [Secret(L.T("API key"), OcrSecrets.BaiduKey), Secret(L.T("Secret key"), OcrSecrets.BaiduSecret)],
            OcrEngineKind.Tencent => [Secret("SecretId", OcrSecrets.TencentId), Secret("SecretKey", OcrSecrets.TencentKey), Field(L.T("Region"), null, o.TencentRegion, v => Change(x => x with { TencentRegion = v.Trim() }), "ap-guangzhou")],
            OcrEngineKind.Youdao => [Secret("App ID", OcrSecrets.YoudaoId), Secret("App key", OcrSecrets.YoudaoKey)],
            OcrEngineKind.Http =>
            [
                Field(L.T("Address"), Uri.TryCreate(o.HttpAddress, UriKind.Absolute, out var uri) && uri.Scheme == "http" && !uri.IsLoopback ? L.T("This address is not encrypted.") : L.T("For example a program on this computer, such as Umi-OCR."), o.HttpAddress, v => Change(x => x with { HttpAddress = v.Trim() }), "https://"),
                Secret(L.T("Headers"), OcrSecrets.HttpHeaders),
                Field(L.T("Request body"), L.T("JSON with {0} or {1}.", "{{image_base64}}", "{{image_data_uri}}"), o.HttpBody, v => Change(x => x with { HttpBody = v })),
                Field(L.T("Path of the result"), L.T("For example data.*.text, where * stands for every line."), o.HttpPath, v => Change(x => x with { HttpPath = v.Trim() })),
            ],
            _ => [],
        };
        return [.. rows, TrialRow(_textTrial, TextRecognizer.KeyPage(o.Kind), L.T("Test the recognition"), TestText)];
    }

    IEnumerable<Node> EngineRows(LatexOptions o)
    {
        IEnumerable<Node> rows = o.Engine switch
        {
            LatexEngine.LanguageModel => ModelRows(o.ProfileId, o.Model, v => C.Latex = C.Latex with { ProfileId = v }, v => C.Latex = C.Latex with { Model = v }),
            LatexEngine.SimpleTex => [Secret(L.T("Access token"), LatexRecognizer.SimpleTexSecret)],
            LatexEngine.Mathpix => [Field("App ID", null, o.MathpixAppId, v => C.Latex = C.Latex with { MathpixAppId = v }), Secret("App key", LatexRecognizer.MathpixSecret)],
            _ => [],
        };
        return [.. rows, TrialRow(_formulaTrial, LatexRecognizer.KeyPage(o.Engine), L.T("Test the formulas"), TestFormula)];
    }

    IEnumerable<Node> ModelRows(string profile, string model, Action<string> setProfile, Action<string> setModel)
    {
        List<(string, string)> models = [("", L.T("The one for translation")), .. C.Translators.Where(t => t.IsLlm).Select(t => (t.Id, t.DisplayName))];
        return
        [
            Choice(L.T("Language model"), models.Count == 1 ? L.T("Add a language model on the Translation page first.") : L.T("It must be able to read pictures."), models, profile, setProfile),
            Field(L.T("Another model"), L.T("Optional. Used for pictures instead of the model of the service."), model, v => setModel(v.Trim())),
        ];
    }

    static Div TrialRow(Trial? trial, string? keyPage, string name, Action run) =>
        Row("", trial?.Result ?? L.T("Sends or reads a small picture with a known text."), keyPage is null ? null : Action("external", L.T("Get a key"), () => ImageActions.OpenLink(keyPage)), Ui.IconButton("play", name, _ => run(), label: trial is { Running: true } ? L.T("Testing…") : L.T("Test"), enabled: trial is not { Running: true }));

    void TestText() => Try(t => _textTrial = t, Sample(dc => TextRendering.Layout("MSnip OCR 123", 28, Color.Black, bold: true).Paint(dc, new Point(20, 20))), image => OcrService.AskAsync(C.OcrEngine.Kind, image));

    void TestFormula() => Try(t => _formulaTrial = t, Sample(dc => new MathFormula("x^2 + y^2 = 1", 28).Paint(dc, new Point(40, 24), 1, Color.Black, Color.Black)), image => LatexView.AskAsync(C.Latex.Engine, image));

    static Bitmap Sample(Action<DrawingContext> paint) => Pixels.Render(new PixelSize(280, 80), 1, paint, Color.White);

    /// <summary>Asks the engine alone, so that the text of a replacement does not hide a wrong key.</summary>
    void Try(Action<Trial> show, Bitmap sample, Func<Bitmap, Task<ServiceAnswer>> ask) => Ui.Run("settings", async () =>
    {
        SavePendingSecrets();
        show(new Trial(true, ""));
        Invalidate();
        long start = Stopwatch.GetTimestamp();
        var answer = await ask(sample);
        show(new Trial(false, answer switch
        {
            ServiceText { Text: "" } => L.T("No text was found"),
            ServiceText text => L.T("{0} ms: {1}", (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds, OcrText.SingleLine(text.Text) is { Length: > 28 } line ? line[..28] + "…" : OcrText.SingleLine(text.Text)),
            ServiceFailure failure => failure.Reason,
        }));
        Invalidate();
    });

    void SavePendingSecrets()
    {
        foreach (var (id, value) in _pendingSecrets) SecretStore.Set(id, value);
        _pendingSecrets.Clear();
    }
}
