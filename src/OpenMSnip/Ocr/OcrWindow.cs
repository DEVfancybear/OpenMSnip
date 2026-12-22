using AwAUI;
using AwAUI.Controls;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Ocr;

/// <summary>Picture and recognized text side by side.</summary>
public sealed class OcrView : Component
{
    enum Layout { Paragraphs, Lines, Table }

    readonly LiveTextView _picture;
    OcrOutput? _output;
    Layout _layout = App.Config.OcrMergeParagraphs ? Layout.Paragraphs : Layout.Lines;
    string _text = "";
    string? _error;

    OcrView(Bitmap image, OcrOutput? known)
    {
        _picture = new LiveTextView(image);
        _picture.CodeClicked += code => { ImageActions.CopyText(code, L.T("Copied the content of the code")); };
        if (known is not null) SetOutput(known);
        else Ui.Run("ocr", async () =>
        {
            try { SetOutput(await OcrService.RecognizeAsync(image)); }
            catch (Exception e) { Log.Warn("ocr", "Recognition failed", e); _error = e.Message; }
            Invalidate();
        });
    }

    public static Window Show(Bitmap image, OcrOutput? known = null)
    {
        var size = new Size(Math.Clamp(image.Width, 380, 720) + 460, Math.Clamp(image.Height + 40, 420, 760));
        return ToolWindow.Show(L.T("Recognized text"), new OcrView(image, known), size, min: new Size(620, 320));
    }

    void SetOutput(OcrOutput output)
    {
        _output = output;
        _picture.SetResult(output);
        if (OcrText.Table(output.Page) is not null && output.Page.Lines.Count >= 6) _layout = Layout.Table;
        Format();
    }

    void Format()
    {
        if (_output is not { } o) return;
        _text = _layout switch
        {
            Layout.Table when OcrText.Table(o.Page) is { } table => OcrText.ToTsv(table), Layout.Paragraphs => OcrText.MergeParagraphs(o.Page), _ => OcrText.PreserveLines(o.Page),
        };
        if (_text.Length == 0 && o.Codes.Count > 0) _text = string.Join("\n", o.Codes.Select(c => c.Text));
        Invalidate();
    }

    void Choose(Layout layout) { _layout = layout; if (layout != Layout.Table) { App.Config.OcrMergeParagraphs = layout == Layout.Paragraphs; App.SaveConfig(); } Format(); }

    protected override string GlobalStyleSheet => """
        .ocr { width: 100%; height: 100%; display: flex; flex-direction: row; gap: 12px; padding: 12px; }
        .ocr-picture { position: relative; flex: 1; min-width: 0; min-height: 0; background-color: var(--aw-surface); border: 1px solid var(--aw-border); border-radius: 8px; padding: 8px; }
        .ocr-side { width: 420px; min-height: 0; display: flex; flex-direction: column; gap: 8px; }
        .ocr-code { border: 1px solid var(--aw-border); border-radius: 8px; padding: 8px 10px; }
        .bar { display: flex; flex-direction: row; align-items: center; gap: 4px; flex-wrap: wrap; }
        """;

    protected override Node Build()
    {
        bool ready = _output is not null;
        var side = new NodeList
        {
            Ui.Box("bar",
                Ui.IconButton("text", L.T("Join lines into paragraphs"), _ => Choose(Layout.Paragraphs), _layout == Layout.Paragraphs, ready, label: L.T("Paragraphs")),
                Ui.IconButton("grip", L.T("Keep every line"), _ => Choose(Layout.Lines), _layout == Layout.Lines, ready, label: L.T("Lines")),
                ready && OcrText.Table(_output!.Page) is not null ? Ui.IconButton("mosaic", L.T("Table for spreadsheets"), _ => Choose(Layout.Table), _layout == Layout.Table, label: L.T("Table")) : null,
                _layout == Layout.Table && ready ? Ui.IconButton("copy", L.T("Copy as Markdown"), _ => ImageActions.CopyText(OcrText.ToMarkdown(OcrText.Table(_output!.Page)!)), label: "Markdown") : null),
        };
        foreach (var code in _output?.Codes ?? [])
            side.Add(new Div { Class = "ocr-code row", Children = [Icons.Get("qr"), new Text(code.Text) { Class = "grow", Style = "overflow:hidden;text-overflow:ellipsis;white-space:nowrap" },
                Ui.IconButton("copy", L.T("Copy"), _ => ImageActions.CopyText(code.Text)),
                .. code.Text.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? [Ui.IconButton("external", L.T("Open link"), _ => ImageActions.OpenLink(code.Text))] : Array.Empty<Node>()] });
        side.Add(_error is not null ? new Text(_error) { Class = "muted" }
            : !ready ? new Text(L.T("Recognizing…")) { Class = "muted" }
            : Ui.TextArea(_text, t => _text = t, "flex:1", L.T("No text was found")));
        bool any = _text.Length > 0;
        side.Add(Ui.Box("bar",
            Ui.IconButton("copy", L.T("Copy all"), _ => ImageActions.CopyText(_text), enabled: any, css: "primary", label: L.T("Copy all")),
            Ui.IconButton("translate", L.T("Translate"), _ => Translation.TranslateView.Show(_text), enabled: any),
            Ui.IconButton("search", L.T("Search the web"), _ => WebSearch.Open(_text), enabled: any),
            Ui.IconButton("speaker", L.T("Read aloud"), _ => Speech.Toggle(_text), enabled: any),
            Ui.IconButton("pin", L.T("Pin to desktop"), _ => App.Controller.Pins.PinText(_text), enabled: any),
            new Text(ready ? L.T("{0} characters", _text.Count(c => !char.IsWhiteSpace(c))) : "") { Class = "muted" }));
        return new Div { Class = "ocr", Children = [new Div { Class = "ocr-picture", Children = [_picture] }, new Div { Class = "ocr-side", Children = side }] };
    }
}

public static class WebSearch
{
    public static void Open(string text)
    {
        var q = Uri.EscapeDataString(OcrText.SingleLine(text) is { Length: > 1200 } t ? t[..1200] : OcrText.SingleLine(text));
        ImageActions.OpenLink(App.Config.SearchEngine switch { SearchEngine.Google => "https://www.google.com/search?q=" + q, SearchEngine.Baidu => "https://www.baidu.com/s?wd=" + q, _ => "https://www.bing.com/search?q=" + q });
    }
}
