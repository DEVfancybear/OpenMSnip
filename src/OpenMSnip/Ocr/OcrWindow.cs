using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Ocr;

/// <summary>Picture and recognized text side by side.</summary>
public sealed class OcrView : Component
{
    enum Layout { Paragraphs, Lines, Table }

    closed record State;
    sealed record Reading(string Engine) : State;
    sealed record Ready(OcrOutput Output, List<string[]>? Table) : State;
    sealed record Failed(string Reason) : State;

    readonly Bitmap _image;
    readonly LiveTextView _picture;
    readonly Ref<Element> _root = new(), _box = new();
    State _state = new Reading("");
    OcrEngineKind _engine;
    Layout _layout = App.Config.OcrMergeParagraphs ? Layout.Paragraphs : Layout.Lines;
    string _text = "";
    CancellationTokenSource? _work;

    OcrView(Bitmap image, Task<OcrOutput>? known)
    {
        (_image, _picture) = (image, new LiveTextView(image));
        Read(App.Config.OcrEngine.Kind, known);
    }

    /// <summary>Shows a picture and reads it, or waits for the reading that is under way.</summary>
    public static Window Show(Bitmap image, Task<OcrOutput>? known = null)
    {
        var size = new Size(Math.Clamp(image.Width, 380, 720) + 480, Math.Clamp(image.Height + 40, 460, 760));
        return ToolWindow.Show(L.T("Recognized text"), new OcrView(image, known), size, min: new Size(660, 360));
    }

    protected override void OnMount() => Ui.FocusWhenReady(_root);
    protected override void OnUnmount() => _work?.Cancel();

    void Read(OcrEngineKind engine, Task<OcrOutput>? known = null) => Ui.Run("ocr", async () =>
    {
        _work?.Cancel();
        var work = _work = new CancellationTokenSource();
        (_engine, _state) = (engine, new Reading(OcrService.EngineName(engine)));
        Invalidate();
        State state;
        try
        {
            var output = await (known ?? OcrService.ReadAsync(_image, engine, work.Token));
            state = new Ready(output, OcrText.Table(output.Page));
        }
        catch (InvalidOperationException e) { state = new Failed(e.Message); }
        if (work.IsCancellationRequested) return;
        _state = state;
        if (state is Ready ready)
        {
            _picture.SetResult(ready.Output);
            if (ready is { Table: not null, Output: { ServiceText: null, Page.Lines.Count: >= 6 } }) _layout = Layout.Table; else if (_layout == Layout.Table && ready.Table is null) _layout = Layout.Paragraphs;
        }
        Format();
    });

    void Format()
    {
        _text = _state is not Ready ready ? "" : _layout == Layout.Table && ready.Table is { } table ? OcrText.ToTsv(table) : ready.Output.Text(_layout == Layout.Paragraphs);
        if (_text.Length == 0 && _state is Ready { Output.Codes: { Count: > 0 } codes }) _text = string.Join("\n", codes.Select(c => c.Text));
        Invalidate();
    }

    void Choose(Layout layout) { _layout = layout; if (layout != Layout.Table) { App.Config.OcrMergeParagraphs = layout == Layout.Paragraphs; App.SaveConfig(); } Format(); }

    /// <summary>The marked words of the picture, else the marked part of the text box, else everything.</summary>
    string Chosen => _picture.HasSelection ? _picture.SelectedText : (_box.Current as InputElement)?.SelectedText is { Length: > 0 } part ? part : _text;

    void Copy() { if (Chosen is { Length: > 0 } text) ImageActions.CopyText(text, L.T("Copied {0} characters", OcrText.Characters(text))); }

    void KeyFirst(KeyEvent e)
    {
        if (TextWindow.SizeKey(e, Invalidate) || !TextWindow.IsEnter(e)) return;
        e.PreventDefault();
        e.StopPropagation();
        Copy();
    }

    /// <summary>Esc removes the marking first and closes the window after that.</summary>
    void KeyLast(KeyEvent e)
    {
        if (e.PhysicalKey != PhysicalKey.Escape || e.DefaultPrevented) return;
        e.PreventDefault();
        if (_picture.HasSelection) _picture.ClearSelection();
        else if (_box.Current is InputElement { SelectedText.Length: > 0 } box) box.SetSelectionRange(box.SelectionEnd, box.SelectionEnd);
        else HostWindow?.Close();
    }

    protected override string GlobalStyleSheet => TextWindow.Css + """
        .ocr { width: 100%; height: 100%; display: flex; flex-direction: row; gap: 12px; padding: 12px; outline: none; }
        .ocr-picture { position: relative; flex: 1; min-width: 0; min-height: 0; background-color: var(--aw-surface); border: 1px solid var(--aw-border); border-radius: 8px; padding: 8px; }
        .ocr-side { width: 440px; min-height: 0; display: flex; flex-direction: column; gap: 8px; }
        .ocr-code { border: 1px solid var(--aw-border); border-radius: 8px; padding: 6px 10px; flex-shrink: 0; }
        .ocr-code-text { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        """;

    protected override Node Build()
    {
        var ready = _state as Ready;
        var side = new NodeList
        {
            Ui.Box("bar", [TextWindow.Engines(Enum.GetValues<OcrEngineKind>(), TextRecognizer.Name, _engine, k => Read(k)), Ui.IconButton("retry", L.T("Read again"), _ => Read(_engine), enabled: _state is not Reading), .. TextWindow.Tools(Invalidate)]),
            Ui.Box("bar",
                Ui.IconButton("text", L.T("Join lines into paragraphs"), _ => Choose(Layout.Paragraphs), _layout == Layout.Paragraphs, ready is not null, label: L.T("Paragraphs")),
                Ui.IconButton("grip", L.T("Keep every line"), _ => Choose(Layout.Lines), _layout == Layout.Lines, ready is not null, label: L.T("Lines")),
                ready?.Table is not null ? Ui.IconButton("mosaic", L.T("Table for spreadsheets"), _ => Choose(Layout.Table), _layout == Layout.Table, label: L.T("Table")) : null,
                ready?.Table is { } table && _layout == Layout.Table ? Ui.IconButton("copy", L.T("Copy as Markdown"), _ => ImageActions.CopyText(OcrText.ToMarkdown(table)), label: "Markdown") : null),
        };
        if (ready?.Output.Notice is { } notice) side.Add(new Text(notice) { Class = "tw-note" });
        foreach (var (i, code) in (ready?.Output.Codes ?? []).Index())
            side.Add(new Div { Key = "code" + i, Class = "ocr-code row", Children = [Icons.Get("qr"), new Text(OcrText.SingleLine(code.Text)) { Class = "ocr-code-text" },
                Ui.IconButton("copy", L.T("Copy"), _ => ImageActions.CopyText(code.Text)),
                .. LiveText.WebAddress(code.Text) is { } address ? [Ui.IconButton("external", L.T("Open link"), _ => ImageActions.OpenLink(address))] : Array.Empty<Node>()] });
        side.Add(_state switch
        {
            Reading reading => new Text(L.T("Recognizing with {0}…", reading.Engine)) { Class = "muted" },
            Failed failed => new Text(failed.Reason) { Class = "tw-error" },
            Ready => Box(),
        });
        bool any = _text.Length > 0;
        side.Add(Ui.Box("bar",
            Ui.IconButton("copy", L.T("Copy the marked text, or everything") + "  (Ctrl+Enter)", _ => Copy(), enabled: any, css: "primary", label: L.T("Copy")),
            Ui.IconButton("translate", L.T("Translate"), _ => Translation.TranslateView.Show(Chosen), enabled: any),
            Ui.IconButton("search", L.T("Search the web"), _ => WebSearch.Open(Chosen), enabled: any),
            Ui.IconButton("speaker", L.T("Read aloud"), _ => Speech.Toggle(Chosen), enabled: any),
            Ui.IconButton("pin", L.T("Pin the text to the desktop"), _ => App.Controller.Pins.PinText(Chosen), enabled: any, label: L.T("Text")),
            Ui.IconButton("pin", L.T("Pin the picture to the desktop"), _ => App.Controller.Pins.Pin(_image, Displays.UnderCursor().Scale), label: L.T("Picture")),
            Ui.IconButton("formula", L.T("Read the picture as a formula"), _ => LatexView.Show(_image), label: "LaTeX")));
        side.Add(new Text(ready is null ? "" : Status(ready.Output)) { Class = "muted" });
        return new Div
        {
            Ref = _root, TabIndex = 0, Class = "ocr", OnKeyDownCapture = KeyFirst, OnKeyDown = KeyLast,
            Children = [new Div { Class = "ocr-picture", Children = [_picture] }, new Div { Class = "ocr-side", Children = side }],
        };
    }

    Node Box()
    {
        var box = Ui.TextArea(_text, t => { _text = t; Invalidate(); }, "flex:1;" + TextWindow.LetterSize, L.T("No text was found"));
        box.Ref = _box;
        return box;
    }

    string Status(OcrOutput output) => string.Join(" · ", output.Engine, L.T("{0} s", output.Elapsed.TotalSeconds.ToString("0.0")), L.T("Lines: {0}", OcrText.LineCount(_text)), L.T("Characters: {0}", OcrText.Characters(_text)));
}

public static class WebSearch
{
    public static void Open(string text)
    {
        var q = Uri.EscapeDataString(OcrText.SingleLine(text) is { Length: > 1200 } t ? t[..1200] : OcrText.SingleLine(text));
        ImageActions.OpenLink(App.Config.SearchEngine switch { SearchEngine.Google => "https://www.google.com/search?q=" + q, SearchEngine.Baidu => "https://www.baidu.com/s?wd=" + q, _ => "https://www.bing.com/search?q=" + q });
    }
}
