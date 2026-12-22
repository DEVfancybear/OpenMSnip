using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>Translates a picture outside of the capture screen.</summary>
public static class PictureTranslation
{
    /// <param name="region">Place of the picture on the desktop. The translation is pinned there.</param>
    /// <param name="sideBySide">Opens a window with the picture and its translation instead.</param>
    public static async Task RunAsync(Bitmap image, float scale, PixelRect? region, bool sideBySide)
    {
        if (sideBySide) { TranslateView.OpenPicture(image); return; }
        Toast.Show(L.T("Recognizing…"), ToastKind.Busy);
        var translator = new PictureTranslator(image);
        if (!await translator.ReadAsync()) { Toast.Show(L.T("No text was found"), ToastKind.Info); return; }
        try
        {
            var (service, note) = TranslationServices.Dispatcher.Default();
            Toast.Show(L.T("Translating with {0}…", service.DisplayName), ToastKind.Busy, detail: note);
            var result = await translator.TranslateAsync(service, translator.DefaultTarget);
            Toast.Close();
            App.Controller.Pins.Pin(result.Picture, scale, region, result.Text, original: image);
        }
        catch (Exception e) when (TranslationServices.IsServiceError(e)) { TranslationServices.Failed(e); }
    }
}
