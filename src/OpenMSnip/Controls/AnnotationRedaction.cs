using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Controls;

/// <summary>Covers private text in a picture. The text is read by the recognition of Windows, so nothing leaves this machine.</summary>
public static class AnnotationRedaction
{
    /// <summary>Marks for every place that holds private data, and a message that tells how many there are.</summary>
    /// <param name="origin">Where the picture starts, in the coordinates of the marks.</param>
    /// <param name="ink">Gets the covers in one step: blurred when the user works with that tool, a mosaic otherwise.</param>
    /// <param name="isOpen">False when the drawing has ended while the text was read.</param>
    public static async Task CoverAsync(Bitmap picture, Point origin, float scale, AnnotationInteractor ink, Func<bool> isOpen)
    {
        Toast.Show(L.T("Looking for private data…"), ToastKind.Busy);
        List<Rect> places;
        try { places = SensitiveText.Boxes((await Ocr.OcrService.RecognizeAsync(picture, codes: false)).Page); }
        catch { Toast.Close(); throw; }
        if (!isOpen()) { Toast.Close(); return; }
        var style = ink.Style with { BlockSize = MathF.Max(14, ink.Style.BlockSize) };
        var kind = ink.Tool == ToolKind.Blur ? ToolKind.Blur : ToolKind.Mosaic;
        List<Annotation> marks = [with(capacity: places.Count), .. places.Select(b => new Annotation.Shape(kind, new Rect(origin.X + b.X / scale, origin.Y + b.Y / scale, b.Width / scale, b.Height / scale)) { Style = style })];
        ink.Doc.AddRange(marks);
        if (marks.Count == 0) Toast.Show(L.T("No private data was found. Please check the picture yourself"), ToastKind.Info, seconds: 3);
        else Toast.Show(L.T("Covered {0} places. Please check the picture yourself", marks.Count), seconds: 3);
    }
}
