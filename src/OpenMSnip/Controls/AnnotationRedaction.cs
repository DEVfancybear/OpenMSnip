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
    /// <param name="tool">Blur when the user works with it, mosaic otherwise.</param>
    public static async Task<List<Annotation>> CoverAsync(Bitmap picture, Point origin, float scale, AnnotationStyle style, ToolKind? tool)
    {
        Toast.Show(L.T("Looking for private data…"), ToastKind.Busy);
        List<Rect> places;
        try { places = SensitiveText.Boxes((await Ocr.OcrService.RecognizeAsync(picture, codes: false)).Page); }
        catch { Toast.Close(); throw; }
        List<Annotation> marks = [.. places.Select(b => new Annotation
        {
            Tool = tool == ToolKind.Blur ? ToolKind.Blur : ToolKind.Mosaic, Style = style with { BlockSize = MathF.Max(14, style.BlockSize) },
            Box = new Rect(origin.X + b.X / scale, origin.Y + b.Y / scale, b.Width / scale, b.Height / scale),
        })];
        if (marks.Count == 0) Toast.Show(L.T("No private data was found. Please check the picture yourself"), ToastKind.Info, seconds: 3);
        else Toast.Show(L.T("Covered {0} places. Please check the picture yourself", marks.Count), seconds: 3);
        return marks;
    }
}
