using System.Diagnostics;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Services;

namespace OpenMSnip;

/// <summary>Text recognition: whether the text is only copied or shown next to its picture.</summary>
public sealed partial class AppController
{
    /// <summary>A new picture replaces the one that is still being read.</summary>
    CancellationTokenSource? _reading;

    public void RecognizeLatex(Bitmap image) => LatexView.Show(image);

    public void RecognizeText(Bitmap image, bool alternate) { var d = Displays.UnderCursor(); RecognizeText(image, alternate, new Size(d.Bounds.Width, d.Bounds.Height), d.Scale); }

    /// <summary>Follows the settings: only copy, always the window, or by the size and the content of the picture. Alt turns the choice around.</summary>
    void RecognizeText(Bitmap image, bool alternate, Size screen, float scale = 1, bool isLong = false)
    {
        var rules = App.Config.OcrAuto;
        bool window = App.Config.OcrPresentation switch
        {
            OcrPresentation.DualPane => true, OcrPresentation.SilentCopy => false,
            _ => isLong && rules.LargeAreas || rules.Opens(image.Width / scale, image.Height / scale, screen.Width / scale, screen.Height / scale),
        };
        if (window != alternate) { OcrView.Show(image); return; }
        // With Alt the user has decided, so the content does not open the window any more.
        Ui.Run("ocr", () => CopyRecognizedAsync(image, App.Config.OcrPresentation == OcrPresentation.Auto && !alternate ? rules : null));
    }

    /// <summary>Copies the text and opens no window, whatever the settings say.</summary>
    void CopyRecognized(Bitmap image) => Ui.Run("ocr", () => CopyRecognizedAsync(image, null));

    async Task CopyRecognizedAsync(Bitmap image, OcrAutoRules? rules)
    {
        _reading?.Cancel();
        using var reading = _reading = new CancellationTokenSource();
        var kind = App.Config.OcrEngine.Kind;
        var work = OcrService.ReadAsync(image, kind, reading.Token);
        var name = kind == OcrEngineKind.Offline ? L.T("Recognizing…") : L.T("Recognizing with {0}…", OcrService.EngineName(kind));
        long start = Stopwatch.GetTimestamp();
        bool moved = false;
        int message = Toast.Show(name, ToastKind.Busy, actions: new ToastAction(L.T("Switch to window"), () =>
        {
            // The window waits for the text now, so the next picture must not stop it.
            (moved, _reading) = (true, null);
            OcrView.Show(image, work);
        }));
        try
        {
            // Services can take a while. The clock shows that the program has not forgotten the picture.
            while (await Task.WhenAny(work, Task.Delay(1000)) != work)
                if (Stopwatch.GetElapsedTime(start).TotalSeconds >= 2 && !moved && !reading.IsCancellationRequested) Toast.Update(message, $"{name} {L.T("{0} s", (int)Stopwatch.GetElapsedTime(start).TotalSeconds)}");
            var output = await work;
            if (!moved && !reading.IsCancellationRequested) Deliver(image, output, rules);
        }
        catch (InvalidOperationException e) { if (!moved) Toast.Show(e.Message, ToastKind.Error, seconds: 5); }
        finally { if (_reading == reading) _reading = null; }
    }

    static void Deliver(Bitmap image, OcrOutput output, OcrAutoRules? rules)
    {
        var text = output.Text(App.Config.OcrMergeParagraphs);
        var side = new ToastAction(L.T("Side by side"), () => OcrView.Show(image, Task.FromResult(output)));
        if (text.Length == 0)
        {
            if (output.Codes.Count == 0) { Toast.Show(L.T("No text was found"), ToastKind.Info, detail: output.Notice, actions: side); return; }
            var link = output.Codes is [var only] && LiveText.WebAddress(only.Text) is { } address ? new ToastAction(L.T("Open link"), () => ImageActions.OpenLink(address)) : null;
            ImageActions.CopyText(string.Join("\n", output.Codes.Select(c => c.Text)), output.Codes.Count == 1 ? L.T("Copied the content of the code") : L.T("Copied the content of {0} codes", output.Codes.Count), actions: link is null ? [side] : [link]);
            return;
        }
        if (rules?.Opens(text, OcrText.Table(output.Page) is not null) == true)
        {
            ImageActions.CopyText(text, L.T("Copied. There is a lot of text, so the window opened too"));
            OcrView.Show(image, Task.FromResult(output));
            return;
        }
        ImageActions.CopyText(text, L.T("Copied {0} characters", OcrText.Characters(text)), detail: output.Notice, actions: side);
    }
}
