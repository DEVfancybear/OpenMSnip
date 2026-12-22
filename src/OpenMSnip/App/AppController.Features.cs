using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using OpenMSnip.Capture;
using OpenMSnip.Native;

namespace OpenMSnip;

public sealed partial class AppController
{
    partial void AddToolItems(NativeMenu menu) { }
    public void ShowSettings() { }
    bool StopRecording() => false;
    void StartRecording(Display display, PixelRect region) { }
    void StartLongShot(Display display, PixelRect region) { }
    public void RecognizeText(Bitmap image, bool alternate) { }
    public void RecognizeLatex(Bitmap image) { }
    public void TranslateImage(Bitmap image, PixelRect? region) { }
    void TranslateSelection(bool replace) { }
    void ToggleShelf() { }
    public void AddToShelf(Bitmap image) { }
    void OnImageProduced(Bitmap image, CaptureResult result, string? path) { }
}
