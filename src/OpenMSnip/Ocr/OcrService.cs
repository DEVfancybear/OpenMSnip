using System.Runtime.InteropServices.WindowsRuntime;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using OpenMSnip.Services;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using OcrLine = OpenMSnip.Core.OcrLine;
using OcrWord = OpenMSnip.Core.OcrWord;

namespace OpenMSnip.Ocr;

public sealed record OcrOutput(OcrPage Page, List<QrCode> Codes);

/// <summary>Offline text recognition with the engine that ships with Windows, plus the built-in QR reader.</summary>
public static class OcrService
{
    public static IReadOnlyList<(string Tag, string Name)> Languages => [.. OcrEngine.AvailableRecognizerLanguages.Select(l => (l.LanguageTag, l.NativeName))];

    static OcrEngine? CreateEngine()
    {
        var wanted = App.Config.OcrLanguage;
        if (wanted.Length > 0 && OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l => l.LanguageTag == wanted) is { } language) return OcrEngine.TryCreateFromLanguage(language);
        return OcrEngine.TryCreateFromUserProfileLanguages() ?? (OcrEngine.AvailableRecognizerLanguages.FirstOrDefault() is { } any ? OcrEngine.TryCreateFromLanguage(any) : null);
    }

    public static async Task<OcrOutput> RecognizeAsync(Bitmap image, bool codes = true)
    {
        var engine = CreateEngine() ?? throw new InvalidOperationException(L.T("Windows has no text recognition language installed. Add one under Settings > Time and language > Language"));
        var qr = codes ? Task.Run(() => QrDecoder.Decode(image)) : Task.FromResult(new List<QrCode>());
        // The engine reads small screen text much better when it is enlarged.
        float zoom = Math.Max(image.Width, Math.Min(image.Height, 2400)) <= 2000 ? 2 : 1;
        const int tile = 2400, overlap = 160;
        var lines = new List<OcrLine>();
        for (int y = 0; ; y += tile - overlap)
        {
            int h = Math.Min(tile, image.Height - y);
            var part = image.Height <= tile ? image : image.Crop(new PixelRect(0, y, image.Width, h));
            foreach (var line in await RecognizeTile(engine, part, zoom))
            {
                var moved = new OcrLine([.. line.Words.Select(w => w with { Bounds = w.Bounds.Offset(0, y) })], line.Bounds.Offset(0, y));
                // Lines cut by a tile edge are read completely in the neighbouring tile.
                if (y > 0 && line.Bounds.Y < 3 || y + h < image.Height && line.Bounds.Bottom > h - 3) continue;
                if (y > 0 && lines.Any(l => MathF.Abs(l.Bounds.Center.Y - moved.Bounds.Center.Y) < l.Bounds.Height / 2 && l.Bounds.X < moved.Bounds.Right && l.Bounds.Right > moved.Bounds.X)) continue;
                lines.Add(moved);
            }
            if (y + h >= image.Height) break;
        }
        return new OcrOutput(new OcrPage(lines, image.Width, image.Height), await qr);
    }

    static async Task<List<OcrLine>> RecognizeTile(OcrEngine engine, Bitmap image, float zoom)
    {
        zoom = MathF.Min(zoom, (OcrEngine.MaxImageDimension - 100) / (float)Math.Max(image.Width, image.Height));
        // The engine refuses pictures below 40 pixels, so narrow strips get a border.
        int border = image.Height * zoom < 80 || image.Width * zoom < 80 ? 40 : 8;
        int w = Math.Max(1, (int)(image.Width * zoom)), h = Math.Max(1, (int)(image.Height * zoom));
        var prepared = await Task.Run(() =>
        {
            var corner = image.Sample(1, 1);
            return ImageActions.OpaqueBgra(Pixels.Render(new PixelSize(w + border * 2, h + border * 2), 1, dc => dc.DrawImage(image, new Rect(border, border, w, h), ImageSampling.Linear), corner.ToColor()));
        });
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(prepared.AsBuffer(), BitmapPixelFormat.Bgra8, w + border * 2, h + border * 2, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(bitmap);
        var lines = new List<OcrLine>();
        foreach (var line in result.Lines)
        {
            var words = line.Words.Select(word => new OcrWord(word.Text, new Rect(((float)word.BoundingRect.X - border) / zoom, ((float)word.BoundingRect.Y - border) / zoom, (float)word.BoundingRect.Width / zoom, (float)word.BoundingRect.Height / zoom))).ToList();
            if (words.Count > 0) lines.Add(new OcrLine(words, words.Select(x => x.Bounds).Aggregate(OcrText.Union)));
        }
        return lines;
    }
}
