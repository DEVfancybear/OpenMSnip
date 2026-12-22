using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using OpenMSnip.Services;
using OpenMSnip.Ocr;

namespace OpenMSnip.Translation;

/// <summary>Recognizes the text of a picture and lays the translation over it.</summary>
public static class PictureTranslation
{
    public static async Task RunAsync(Bitmap image, float scale, PixelRect? region, bool sideBySide)
    {
        Toast.Show(L.T("Recognizing…"), ToastKind.Busy);
        var output = await OcrService.RecognizeAsync(image, codes: false);
        if (output.Page.IsEmpty) { Toast.Show(L.T("No text was found"), ToastKind.Info); return; }
        if (sideBySide) { Toast.Close(); TranslateView.Show(OcrText.MergeParagraphs(output.Page), region); return; }
        if (App.Config.DefaultTranslator is not { } profile) { Toast.Show(L.T("No translation service is enabled. Add one in the settings"), ToastKind.Error); return; }
        Toast.Show(L.T("Translating with {0}…", profile.DisplayName), ToastKind.Busy);
        try
        {
            var paragraphs = OcrText.Paragraphs(output.Page);
            var texts = paragraphs.Select(p => OcrText.Join(p.Select(l => l.Text))).ToList();
            var target = Languages.ResolveTarget(string.Join("\n", texts), App.Config.TranslateFrom, App.Config.TranslateTo, App.Config.TranslateSecond);
            var translated = await Translator.Shared.TranslateLinesAsync(profile, SecretStore.Get(profile.Id), texts, App.Config.TranslateFrom, target);
            var blocks = paragraphs.Select((p, i) => new TranslatedPicture.Block([.. p.Select(l => l.Bounds)], translated[i], p.Average(TranslatedPicture.FontSizeOf))).Where((b, i) => b.Text.Trim().Length > 0 && b.Text != texts[i]).ToList();
            var result = await Task.Run(() => TranslatedPicture.Render(image, blocks));
            Toast.Close();
            App.Controller.Pins.Pin(result, scale, region, string.Join("\n", translated), original: image);
        }
        catch (Exception e) when (e is ServiceException or HttpRequestException or OperationCanceledException)
        {
            Log.Warn("translate", "Translating a picture failed", e);
            Toast.Show(L.T("Translation failed: {0}", Translator.Explain(e)), ToastKind.Error, seconds: 4);
        }
    }
}
