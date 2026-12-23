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

    partial void StartServices()
    {
        _shelf = new Shelf.ShelfWindow();
        ApplySettings();
        Recording.RecordingRecovery.Search(RebuildMenu);
    }

    /// <summary>Starts or stops background features after a settings change.</summary>
    public void ApplySettings()
    {
        // Takes effect with the next picture: a number that is still being typed must not delete anything.
        Shelf.Library.History.Limit = App.Config.HistoryLimit;
        _shelf?.Apply();
        if (App.Config.SelectionBarEnabled != _selectionBar is not null)
        {
            if (_selectionBar is null) _selectionBar = new Translation.SelectionBar();
            else { _selectionBar.Dispose(); _selectionBar = null; }
        }
    }

    partial void StopServices()
    {
        _selectionBar?.Dispose();
        _shelf?.Dispose();
        Shelf.QuickCard.Close();
        LongShot.LongShotSession.CancelCurrent();
        Recording.RecordingSession.Leave();
        Recording.ClipEditor.LeaveAll();
        Recording.RecordingRecovery.Leave();
    }

    public static void ShowSettings() => Settings.SettingsView.Show();
    /// <summary>The window with a button for every function.</summary>
    public static void ShowHome() => Settings.SettingsView.Show(Settings.SettingsPage.Home);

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
            case LongShot.LongShotOutcome.SaveAs: path = await ImageActions.SaveAsAsync(image); break;
            case LongShot.LongShotOutcome.Annotate: Pictures.PictureEditor.Show(image, display.Scale); return;
            case LongShot.LongShotOutcome.Ocr: RecognizeText(image, alternate: false); return;
            case LongShot.LongShotOutcome.Translate: TranslateImage(image, null); return;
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
        CopyRecognized(image);
    }

    /// <summary>Copies the text without opening a window.</summary>
    static void CopyRecognized(Bitmap image) => Ui.Run("ocr", async () =>
    {
        Toast.Show(L.T("Recognizing…"), ToastKind.Busy);
        var output = await Ocr.OcrService.RecognizeAsync(image);
        var text = App.Config.OcrMergeParagraphs ? OcrText.MergeParagraphs(output.Page) : OcrText.PreserveLines(output.Page);
        if (text.Length == 0 && output.Codes.Count > 0) ImageActions.CopyText(string.Join("\n", output.Codes.Select(c => c.Text)), L.T("Copied the content of the code"));
        else if (text.Length == 0) Toast.Show(L.T("No text was found"), ToastKind.Info);
        else ImageActions.CopyText(text, L.T("Copied {0} characters", text.Count(c => !char.IsWhiteSpace(c))));
    });

    public void RecognizeLatex(Bitmap image) => Ocr.LatexView.Show(image);

    /// <summary>With a region the translation covers the original place, otherwise the text opens in the window.</summary>
    public void TranslateImage(Bitmap image, PixelRect? region) =>
        Ui.Run("translate", () => Translation.PictureTranslation.RunAsync(image, Displays.UnderCursor().Scale, region, sideBySide: region is null));

    void TranslateSelection(bool replace)
    {
        if (replace) Translation.TextReplacement.Start();
        else Ui.Run("translate", async () =>
        {
            nint origin = OtherPrograms.Current.Active.Window;
            Translation.SelectionReader.Show(origin, await Translation.SelectionReader.ReadAsync(allowClipboard: true));
        });
    }

    // ---- shelf and history ----

    Shelf.ShelfWindow? _shelf;

    void ToggleShelf() => _shelf?.Toggle();
    public void AddToShelf(Bitmap image) => Ui.Run("shelf", async () => { await Shelf.Library.KeepAsync(image); _shelf?.Arrived(); });
    public void AddTextToShelf(string text) { Shelf.Library.Shelf.AddText(text); Shelf.Library.SayAdded(); _shelf?.Arrived(); }

    /// <summary>A finished recording is on the shelf by itself, as a screenshot is.</summary>
    public void RecordingSaved(string path)
    {
        if (!App.Config.AutoAddToShelf) return;
        Shelf.Library.Shelf.AddFile(path, keep: false);
        _shelf?.Arrived();
    }

    /// <summary>Keeps every finished picture in the history and offers the next step.</summary>
    void OnImageProduced(Bitmap image, CaptureResult? result, string? path, bool unseen = false) => Ui.Run("history", async () =>
    {
        bool copied = result?.Action is null or CaptureAction.Copy, saved = path is not null;
        // A region that was chosen a moment ago needs no preview, a whole screen does.
        unseen |= result is { Action: CaptureAction.Copy } r && r.Region == r.Display.Bounds;
        if (App.Config.QuickAccess switch { QuickAccessMode.SaveAndCapture => copied || saved, QuickAccessMode.SaveOnly => saved || unseen, _ => false })
            Shelf.QuickCard.Show(image, (result?.Display ?? Displays.UnderCursor()).Scale, path);
        if (App.Config.AutoAddToShelf && result?.Action != CaptureAction.Shelf && await Shelf.Library.AddPictureAsync(Shelf.Library.Shelf, image)) _shelf?.Arrived();
        if (App.Config.HistoryLimit > 0) await Shelf.Library.AddPictureAsync(Shelf.Library.History, image);
    });
}
