using AwAUI;
using AwAUI.Controls;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Ocr;

/// <summary>Shows the LaTeX code of a formula next to its picture.</summary>
public sealed class LatexView : Component
{
    static readonly LatexRecognizer s_recognizer = new(Translator.SharedHttp);
    readonly Bitmap _image;
    string _code = "";
    string? _error;
    bool _busy;

    LatexView(Bitmap image) { _image = image; Recognize(); }

    public static Window Show(Bitmap image) => ToolWindow.Show(L.T("Formula to LaTeX"), new LatexView(image), new Size(620, 460), min: new Size(420, 320));

    void Recognize() => Ui.Run("latex", async () =>
    {
        (_busy, _error) = (true, null);
        Invalidate();
        try
        {
            var options = App.Config.Latex;
            var model = App.Config.Translators.FirstOrDefault(t => t.Id == options.ProfileId && t.IsLlm) ?? App.Config.Translators.FirstOrDefault(t => t.IsLlm && t.Enabled);
            var png = await Task.Run(() => PngCodec.Encode(_image));
            _code = await s_recognizer.RecognizeAsync(options, model, SecretStore.Get, png);
            ImageActions.CopyText(_code, L.T("LaTeX copied"));
        }
        catch (Exception e) { Log.Warn("latex", "Formula recognition failed", e); _error = Translator.Explain(e); }
        _busy = false;
        Invalidate();
    });

    protected override Node Build()
    {
        Node Copy(string label, Func<string, string> wrap) => Ui.IconButton("copy", label, _ => ImageActions.CopyText(wrap(_code)), enabled: _code.Length > 0, label: label);
        return new Div
        {
            Class = "col", Style = "width:100%;height:100%;padding:14px;gap:10px", Children =
            [
                new Image { Source = ImageSource.FromBitmap(_image), Style = "flex:1;min-height:0;width:100%;object-fit:contain;background-color:#ffffff;border-radius:8px;padding:8px" },
                _error is not null ? new Text(_error) { Style = "color:var(--aw-danger)" } : _busy ? new Text(L.T("Recognizing…")) { Class = "muted" } : new Text(L.T("You can edit the code before copying")) { Class = "muted" },
                Ui.TextArea(_code, t => _code = t, "height:120px;flex-shrink:0;font-family:Cascadia Mono,Consolas,monospace"),
                Ui.Row(Copy("LaTeX", c => c), Copy("$…$", c => $"${c}$"), Copy("$$…$$", c => $"$$\n{c}\n$$"), Copy("equation", c => $"\\begin{{equation}}\n{c}\n\\end{{equation}}"), new Div { Class = "grow" }, Ui.IconButton("retry", L.T("Try again"), _ => Recognize(), enabled: !_busy)),
            ],
        };
    }
}
