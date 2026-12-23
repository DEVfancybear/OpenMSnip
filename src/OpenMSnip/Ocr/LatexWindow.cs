using AwAUI;
using AwAUI.Controls;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Settings;

namespace OpenMSnip.Ocr;

/// <summary>Shows the LaTeX code of a formula next to its picture, and how the code looks.</summary>
public sealed class LatexView : Component
{
    readonly Bitmap _image;
    readonly FormulaView _preview = new();
    readonly Ref<Element> _root = new();
    string _code = "";
    string? _error, _notice;
    bool _busy;
    int _version;
    CancellationTokenSource? _work;

    LatexView(Bitmap image) { _image = image; Recognize(); }

    public static Window Show(Bitmap image) => ToolWindow.Show(L.T("Formula to LaTeX"), new LatexView(image), new Size(680, 640), min: new Size(560, 480));

    protected override void OnMount() => Ui.FocusWhenReady(_root);
    protected override void OnUnmount() { _version++; _work?.Cancel(); }

    static TranslatorProfile? Model => TextRecognizer.ModelFor(App.Config.Translators, App.Config.Latex.ProfileId, App.Config.MainTranslator, App.Config.Latex.Model);

    /// <summary>Asks the chosen service. Without a key the simple engine of this computer is used instead.</summary>
    public static async Task<ServiceAnswer> AskAsync(LatexEngine engine, Bitmap image, CancellationToken cancel = default)
    {
        if (engine != LatexEngine.Offline) return await LatexRecognizer.Shared.RecognizeAsync(App.Config.Latex with { Engine = engine }, Model, SecretStore.Get, await ServicePicture.EncodeAsync(image, LatexRecognizer.Limits), cancel);
        try { return PlainFormula.ToLatex(OcrText.PreserveLines((await OcrService.RecognizeAsync(image, codes: false)).Page)) is { Length: > 0 } code ? new ServiceText(code) : new ServiceFailure(L.T("No formula was found")); }
        catch (InvalidOperationException e) { return new ServiceFailure(e.Message); }
    }

    void Recognize() => Ui.Run("latex", async () =>
    {
        _work?.Cancel();
        var work = _work = new CancellationTokenSource();
        var options = App.Config.Latex;
        _notice = LatexRecognizer.Missing(options, Model, SecretStore.Get);
        (_busy, _error) = (true, null);
        Invalidate();
        var answer = await AskAsync(_notice is null ? options.Engine : LatexEngine.Offline, _image, work.Token);
        if (work.IsCancellationRequested) return;
        switch (answer)
        {
            case ServiceText text: _code = text.Text; _preview.SetCode(_code); break;
            case ServiceFailure failure: _error = failure.Reason; break;
        }
        _busy = false;
        Invalidate();
    });

    /// <summary>Draws the formula again when the typing pauses.</summary>
    void Edit(string code)
    {
        _code = code;
        int version = ++_version;
        Ui.After(180, () => { if (version != _version) return; _preview.SetCode(code); Invalidate(); });
    }

    void Copy(LatexFormat format)
    {
        if (LatexRecognizer.Wrap(_code, format) is not { Length: > 0 } text) return;
        App.Config.Latex = App.Config.Latex with { CopyFormat = format };
        App.SaveConfig();
        ImageActions.CopyText(text, L.T("LaTeX copied"));
        HostWindow?.Close();
    }

    void KeyFirst(KeyEvent e)
    {
        if (TextWindow.SizeKey(e, Invalidate) || !TextWindow.IsEnter(e)) return;
        e.PreventDefault();
        e.StopPropagation();
        Copy(App.Config.Latex.CopyFormat);
    }

    void KeyLast(KeyEvent e)
    {
        if (e.PhysicalKey != PhysicalKey.Escape || e.DefaultPrevented) return;
        e.PreventDefault();
        HostWindow?.Close();
    }

    protected override string GlobalStyleSheet => TextWindow.Css + """
        .latex { width: 100%; height: 100%; display: flex; flex-direction: column; gap: 10px; padding: 14px; outline: none; }
        .latex-picture { flex: 1; min-height: 0; width: 100%; object-fit: contain; background-color: #ffffff; border-radius: 8px; padding: 8px; }
        .latex-preview { position: relative; flex: 1; min-height: 0; width: 100%; background-color: var(--aw-surface); border: 1px solid var(--aw-border); border-radius: 8px; overflow: hidden; }
        .latex-note-text { flex: 1; min-width: 0; }
        """;

    protected override Node Build()
    {
        bool any = !string.IsNullOrWhiteSpace(_code);
        Node Format(LatexFormat format, string label, string tip) =>
            Ui.IconButton("copy", format == App.Config.Latex.CopyFormat ? tip + "  (Ctrl+Enter)" : tip, _ => Copy(format), enabled: any, css: format == App.Config.Latex.CopyFormat ? "primary" : "", label: label);
        var children = new NodeList
        {
            Ui.Box("bar",
            [
                TextWindow.Engines(Enum.GetValues<LatexEngine>(), LatexRecognizer.Name, App.Config.Latex.Engine, e => { App.Config.Latex = App.Config.Latex with { Engine = e }; App.SaveConfig(); Recognize(); }),
                Ui.IconButton("retry", L.T("Try again"), _ => Recognize(), enabled: !_busy),
                Ui.IconButton("pin", L.T("Pin the picture to the desktop"), _ => App.Controller.Pins.Pin(_image, Displays.UnderCursor().Scale)),
                .. TextWindow.Tools(Invalidate),
            ]),
        };
        if (_notice is not null)
            children.Add(new Div { Key = "notice", Class = "tw-note row", Children = [new Text(L.T("{0}. Until then this computer reads simple formulas.", _notice)) { Class = "latex-note-text" },
                Ui.IconButton("settings", L.T("Go to settings"), _ => SettingsView.Show(App.Config.Latex.Engine == LatexEngine.LanguageModel && Model is null ? SettingsPage.Translation : SettingsPage.Text), label: L.T("Go to settings"))] });
        children.Add(new Image { Key = "picture", Source = ImageSource.FromBitmap(_image), Class = "latex-picture" });
        children.Add(new Div { Key = "preview", Class = "latex-preview", Children = [_preview] });
        children.Add(_error is not null ? new Text(_error) { Key = "state", Class = "tw-error" } : new Text(_busy ? L.T("Recognizing…") : _preview.IsComplete ? L.T("You can edit the code before copying") : L.T("The red parts cannot be drawn here. They are copied as they are.")) { Key = "state", Class = "muted" });
        var box = Ui.TextArea(_code, Edit, "height:110px;flex-shrink:0;font-family:Cascadia Mono,Consolas,monospace;" + TextWindow.LetterSize);
        box.Key = "code";
        children.Add(box);
        children.Add(Ui.Box("bar",
            Format(LatexFormat.Plain, "LaTeX", L.T("Copy the code alone")), Format(LatexFormat.Inline, "$…$", L.T("Copy for a line of text")), Format(LatexFormat.Block, "$$…$$", L.T("Copy as a block")),
            Format(LatexFormat.Brackets, @"\[…\]", L.T("Copy as a block with brackets")), Format(LatexFormat.Equation, "equation", L.T("Copy as a numbered equation"))));
        return new Div { Ref = _root, TabIndex = 0, Class = "latex", OnKeyDownCapture = KeyFirst, OnKeyDown = KeyLast, Children = children };
    }
}
