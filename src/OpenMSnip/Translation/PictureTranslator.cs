using AwAUI.Graphics;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Ocr;

namespace OpenMSnip.Translation;

/// <summary>Reads the text of a picture once and draws translations of it over the original.</summary>
public sealed class PictureTranslator(Bitmap picture)
{
    /// <param name="Done">Number of paragraphs that are complete.</param>
    public sealed record Preview(Bitmap Picture, int Done);

    /// <param name="Texts">One translation for each paragraph.</param>
    public sealed record Result(Bitmap Picture, IReadOnlyList<string> Texts, TextRequest Request, TextAnswer Answer)
    {
        public string Text => string.Join("\n", Texts);
    }

    List<List<OcrLine>> _paragraphs = [];
    string[] _texts = [];

    public Bitmap Original => picture;
    public OcrOutput? Output { get; private set; }
    public int Count => _texts.Length;
    public string SourceText => string.Join("\n", _texts);

    /// <summary>Recognizes the text on this computer. False when there is none.</summary>
    public async Task<bool> ReadAsync()
    {
        Output ??= await OcrService.RecognizeAsync(picture, codes: false);
        _paragraphs = OcrText.Paragraphs(Output.Page);
        _texts = [.. _paragraphs.Select(p => OcrText.Join(p.Select(l => l.Text)))];
        return _texts.Length > 0;
    }

    /// <summary>The target language by the settings. The language of a picture is always detected.</summary>
    public string DefaultTarget => Languages.ResolveTarget(SourceText, Languages.Auto, App.Config.TranslateTo, App.Config.TranslateSecond);

    /// <param name="preview">Gets the picture with the paragraphs that have arrived, on the UI thread.</param>
    public async Task<Result> TranslateAsync(TranslatorProfile service, string target, Action<Preview>? preview = null, CancellationToken cancel = default)
    {
        var previews = preview is null ? null : new Previews(Render, preview, cancel);
        var (texts, answer) = await TranslationServices.Dispatcher.AskLinesAsync(_texts, Languages.Auto, target, service, previews is null ? null : previews.Push, cancel);
        var result = await Task.Run(() => Render(texts), cancel);
        cancel.ThrowIfCancellationRequested();
        previews?.Stop();
        var request = new TextRequest(TextTask.Translate, SourceText, Languages.Auto, target, PolishTone.Natural);
        answer = answer with { Text = string.Join("\n", texts) };
        TranslationHistory.Add(request, target, answer);
        return new Result(result, texts, request, answer);
    }

    /// <summary>A paragraph without a translation, or with an unchanged one, keeps its original pixels.</summary>
    Bitmap Render(IReadOnlyList<string?> texts)
    {
        List<TranslatedPicture.Block> blocks = [with(capacity: _texts.Length)];
        for (int i = 0; i < _texts.Length; i++)
            if (texts[i] is { } text && !string.IsNullOrWhiteSpace(text) && text != _texts[i])
                blocks.Add(new(_paragraphs[i], text));
        return TranslatedPicture.Render(picture, blocks);
    }

    /// <summary>
    /// Draws at most one unfinished picture at a time. A completed paragraph appears at once, and growing text every 150 ms.
    /// </summary>
    sealed class Previews(Func<IReadOnlyList<string?>, Bitmap> render, Action<Preview> show, CancellationToken cancel)
    {
        const int Pause = 150;
        readonly Lock _lock = new();
        Translator.PartialLines? _next;
        int _done;
        long _last;
        bool _busy, _stopped;

        /// <summary>A preview that is still being drawn must not cover the finished picture. Called on the UI thread.</summary>
        public void Stop() => _stopped = true;

        public void Push(Translator.PartialLines part)
        {
            lock (_lock)
            {
                long now = Environment.TickCount64;
                if (part.Done <= _done && now - _last < Pause) return;
                (_next, _done, _last) = (part, part.Done, now);
                if (_busy) return;
                _busy = true;
            }
            _ = Task.Run(Draw);
        }

        void Draw()
        {
            while (Take() is { } part)
                Ui.Guard("translate", () =>
                {
                    var picture = render(part.Texts);
                    Ui.Post(() => { if (_stopped || cancel.IsCancellationRequested) picture.Dispose(); else show(new Preview(picture, part.Done)); });
                });
        }

        Translator.PartialLines? Take()
        {
            lock (_lock)
            {
                var part = cancel.IsCancellationRequested ? null : _next;
                _next = null;
                _busy = part is not null;
                return part;
            }
        }
    }
}
