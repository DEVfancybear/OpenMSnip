using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip;

public sealed partial class AppController
{
    Translation.SelectionBar? _selectionBar;

    partial void StartServices() => ApplySettings();

    /// <summary>Starts or stops background features after a settings change.</summary>
    public void ApplySettings()
    {
        if (App.Config.SelectionBarEnabled != _selectionBar is not null)
        {
            if (_selectionBar is null) _selectionBar = new Translation.SelectionBar();
            else { _selectionBar.Dispose(); _selectionBar = null; }
        }
    }

    partial void StopServices()
    {
        _selectionBar?.Dispose();
        LongShot.LongShotSession.CancelCurrent();
        Recording.RecordingSession.CancelCurrent();
    }

    partial void AddToolItems(NativeMenu menu) { }
    public static void ShowSettings() => Settings.SettingsView.Show();

    // ---- recording ----

    static bool StopRecording() => Recording.RecordingSession.Toggle();
    static void StartRecording(Display display, PixelRect region) => _ = new Recording.RecordingSession(display, region, clip => Recording.ClipEditor.Show(clip));

    // ---- scrolling screenshot ----

    void StartLongShot(Display display, PixelRect region) => _ = new LongShot.LongShotSession(display, region, (image, outcome) => OnLongShot(display, image, outcome));

    void OnLongShot(Display display, Bitmap image, LongShot.LongShotOutcome outcome) => Ui.Run("longshot", async () =>
    {
        string? path = null;
        switch (outcome)
        {
            case LongShot.LongShotOutcome.Copy: await ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height)); break;
            case LongShot.LongShotOutcome.Save: path = await ImageActions.QuickSaveAsync(image); break;
            case LongShot.LongShotOutcome.Pin: Pins.Pin(image, display.Scale); break;
            case LongShot.LongShotOutcome.Ocr: Ocr.OcrView.Show(image); return;
        }
        OnImageProduced(image, null, path);
    });

    // ---- text ----

    /// <summary>Small regions are copied at once, larger ones open the window. Alt chooses the other way.</summary>
    public void RecognizeText(Bitmap image, bool alternate)
    {
        bool window = App.Config.OcrPresentation switch
        {
            Core.OcrPresentation.DualPane => true, Core.OcrPresentation.SilentCopy => false, _ => (long)image.Width * image.Height > 420_000 || image.Height > 900,
        };
        if (window != alternate) { Ocr.OcrView.Show(image); return; }
        Ui.Run("ocr", async () =>
        {
            Toast.Show(L.T("Recognizing…"), ToastKind.Busy);
            var output = await Ocr.OcrService.RecognizeAsync(image);
            var text = App.Config.OcrMergeParagraphs ? OcrText.MergeParagraphs(output.Page) : OcrText.PreserveLines(output.Page);
            if (text.Length == 0 && output.Codes.Count > 0) ImageActions.CopyText(string.Join("\n", output.Codes.Select(c => c.Text)), L.T("Copied the content of the code"));
            else if (text.Length == 0) Toast.Show(L.T("No text was found"), ToastKind.Info);
            else ImageActions.CopyText(text, L.T("Copied {0} characters", text.Count(c => !char.IsWhiteSpace(c))));
        });
    }

    public void RecognizeLatex(Bitmap image) => Ocr.LatexView.Show(image);

    /// <summary>With a region the translation covers the original place, otherwise the text opens in the window.</summary>
    public void TranslateImage(Bitmap image, PixelRect? region) =>
        Ui.Run("translate", () => Translation.PictureTranslation.RunAsync(image, Displays.UnderCursor().Scale, region, sideBySide: region is null));

    void TranslateSelection(bool replace) => Ui.Run("translate", async () =>
    {
        var origin = Win32.GetForegroundWindow();
        var selection = await Translation.SelectionReader.ReadAsync(allowClipboard: true);
        if (!replace) { Translation.TranslateView.Show(selection?.Text ?? "", selection?.Bounds, selection is null ? 0 : origin); return; }
        if (selection is null) { Toast.Show(L.T("Select some text first"), ToastKind.Info); return; }
        if (App.Config.DefaultTranslator is not { } profile) { Toast.Show(L.T("No translation service is enabled. Add one in the settings"), ToastKind.Error); return; }
        Toast.Show(L.T("Translating with {0}…", profile.DisplayName), ToastKind.Busy);
        try
        {
            var text = selection.Value.Text;
            var target = Languages.ResolveTarget(text, App.Config.TranslateFrom, App.Config.TranslateTo, App.Config.TranslateSecond);
            var translated = await Translator.Shared.TranslateAsync(profile, SecretStore.Get(profile.Id), text, App.Config.TranslateFrom, target);
            Toast.Close();
            // Never paste into a window that the user switched to in the meantime.
            if (Win32.GetForegroundWindow() == origin) await Translation.SelectionReader.ReplaceAsync(translated);
            else ImageActions.CopyText(translated, L.T("The window changed, so the translation was copied instead"));
        }
        catch (Exception e) when (e is ServiceException or HttpRequestException or OperationCanceledException) { Toast.Show(L.T("Translation failed: {0}", Translator.Explain(e)), ToastKind.Error, seconds: 4); }
    });
    // ---- shelf and history ----

    void ToggleShelf() { }
    public void AddToShelf(Bitmap image) { }
    public void AddTextToShelf(string text) { }
    void OnImageProduced(Bitmap image, CaptureResult? result, string? path) { }
}
