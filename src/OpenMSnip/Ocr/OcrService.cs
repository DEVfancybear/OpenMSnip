using System.Diagnostics;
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

/// <summary>The places of the words and the codes, which always come from this computer, and the text of a service when one was chosen.</summary>
public sealed record OcrOutput(OcrPage Page, List<QrCode> Codes)
{
    public string? ServiceText { get; init; }
    /// <summary>Who read the text, how long it took, and why it was not the chosen service.</summary>
    public string Engine { get; init; } = "";
    public TimeSpan Elapsed { get; init; }
    public string? Notice { get; init; }

    public string Text(bool paragraphs) => ServiceText is { } text ? paragraphs ? OcrText.MergeLines(text) : text : paragraphs ? OcrText.MergeParagraphs(Page) : OcrText.PreserveLines(Page);
}

/// <summary>Text recognition with the engine that ships with Windows, or with the service from the settings, plus the built-in reader for codes.</summary>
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
        var found = codes ? CodesAsync(image) : Task.FromResult(new List<QrCode>());
        // The engine reads small screen text much better when it is enlarged.
        float zoom = Math.Max(image.Width, Math.Min(image.Height, 2400)) <= 2000 ? 2 : 1;
        const int tile = 2400, overlap = 160;
        List<OcrLine> lines = [];
        for (int y = 0; ; y += tile - overlap)
        {
            int h = Math.Min(tile, image.Height - y);
            using var part = image.Height <= tile ? null : image.Crop(new PixelRect(0, y, image.Width, h));
            foreach (var line in await RecognizeTile(engine, part ?? image, zoom))
            {
                var moved = new OcrLine([.. line.Words.Select(w => w with { Bounds = w.Bounds.Offset(0, y) })], line.Bounds.Offset(0, y));
                // Lines cut by a tile edge are read completely in the neighbouring tile.
                if (y > 0 && line.Bounds.Y < 3 || y + h < image.Height && line.Bounds.Bottom > h - 3) continue;
                if (y > 0 && lines.Any(l => MathF.Abs(l.Bounds.Center.Y - moved.Bounds.Center.Y) < l.Bounds.Height / 2 && l.Bounds.X < moved.Bounds.Right && l.Bounds.Right > moved.Bounds.X)) continue;
                lines.Add(moved);
            }
            if (y + h >= image.Height) break;
        }
        // A single small line is sometimes only read when it is larger.
        if (lines.Count == 0 && zoom > 1 && image.Height < 300) lines = await RecognizeTile(engine, image, 4);
        await ReadEmptyCells(engine, image, lines);
        return new OcrOutput(new OcrPage(lines, image.Width, image.Height), await found);
    }

    /// <summary>QR codes, and the other kinds unless the settings leave them out.</summary>
    public static Task<List<QrCode>> CodesAsync(Bitmap image)
    {
        bool bars = App.Config.OcrBarcodes;
        return Task.Run(() => bars ? BarcodeReader.Decode(image) : QrDecoder.Decode(image));
    }

    /// <summary>The engine often skips single characters in a table. Alone and enlarged it reads them, so the empty cells with ink are read again.</summary>
    static async Task ReadEmptyCells(OcrEngine engine, Bitmap image, List<OcrLine> lines)
    {
        if (OcrTable.Find(new OcrPage(lines, image.Width, image.Height)) is not { } table) return;
        foreach (var cell in table.Empty)
        {
            int x = Math.Max(0, (int)cell.X), y = Math.Max(0, (int)cell.Y);
            var place = new PixelRect(x, y, Math.Min(image.Width, (int)cell.Right) - x, Math.Min(image.Height, (int)cell.Bottom) - y);
            if (place.Width < 4 || place.Height < 4 || !OcrTable.HasInk(image, place)) continue;
            using var part = image.Crop(place);
            foreach (var line in await RecognizeTile(engine, part, 3))
                lines.Add(new OcrLine([.. line.Words.Select(w => w with { Bounds = w.Bounds.Offset(x, y) })], line.Bounds.Offset(x, y)));
        }
    }

    /// <summary>"Claude · claude-haiku-5-5", for the messages.</summary>
    public static string EngineName(OcrEngineKind kind) => kind == OcrEngineKind.LanguageModel && Model is { } m ? m.Model.Length > 0 ? $"{m.DisplayName} · {m.Model}" : m.DisplayName : TextRecognizer.Name(kind);

    static TranslatorProfile? Model => TextRecognizer.ModelFor(App.Config.Translators, App.Config.OcrEngine.ProfileId, App.Config.MainTranslator, App.Config.OcrEngine.Model);

    /// <summary>Asks one engine, without a replacement when it fails.</summary>
    public static async Task<ServiceAnswer> AskAsync(OcrEngineKind kind, Bitmap image, CancellationToken cancel = default)
    {
        if (kind == OcrEngineKind.Offline)
        {
            try { return new ServiceText(OcrText.PreserveLines((await RecognizeAsync(image, codes: false)).Page)); }
            catch (InvalidOperationException e) { return new ServiceFailure(e.Message); }
        }
        var picture = await ServicePicture.EncodeAsync(image, TextRecognizer.Limits(kind));
        return await TextRecognizer.Shared.RecognizeAsync(App.Config.OcrEngine with { Kind = kind }, Model, SecretStore.Get, picture, cancel);
    }

    /// <summary>Reads a picture with the given engine. When a service fails, the text of the engine of Windows takes its place.</summary>
    public static async Task<OcrOutput> ReadAsync(Bitmap image, OcrEngineKind kind, CancellationToken cancel = default)
    {
        long start = Stopwatch.GetTimestamp();
        if (kind == OcrEngineKind.Offline) return await RecognizeAsync(image) with { Engine = EngineName(kind), Elapsed = Stopwatch.GetElapsedTime(start) };
        // The service tells no places of words, so the engine of Windows reads at the same time.
        var local = LocalAsync(image);
        var answer = await AskAsync(kind, image, cancel);
        var elapsed = Stopwatch.GetElapsedTime(start);
        cancel.ThrowIfCancellationRequested();
        var output = await local;
        return answer switch
        {
            ServiceText text => output with { ServiceText = text.Text, Engine = EngineName(kind), Elapsed = elapsed },
            ServiceFailure failure => Failed(failure.Reason),
        };

        OcrOutput Failed(string reason)
        {
            // The reason may quote the answer, and with it text of the user, so it is not logged.
            Log.Warn("ocr", $"The engine {kind} failed");
            return output with { Engine = EngineName(OcrEngineKind.Offline), Elapsed = Stopwatch.GetElapsedTime(start), Notice = L.T("{0} failed, so Windows read the text: {1}", EngineName(kind), reason) };
        }
    }

    /// <summary>A computer without a recognition language still has the codes and the text of the service.</summary>
    static async Task<OcrOutput> LocalAsync(Bitmap image)
    {
        try { return await RecognizeAsync(image); }
        catch (InvalidOperationException) { return new OcrOutput(new OcrPage([], image.Width, image.Height), await CodesAsync(image)); }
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
            using var enlarged = Pixels.Render(new PixelSize(w + border * 2, h + border * 2), 1, dc => dc.DrawImage(image, new Rect(border, border, w, h), ImageSampling.Linear), corner.ToColor());
            return ImageActions.OpaqueBgra(enlarged);
        });
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(prepared.AsBuffer(), BitmapPixelFormat.Bgra8, w + border * 2, h + border * 2, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(bitmap);
        List<OcrLine> lines = [with(capacity: result.Lines.Count)];
        foreach (var line in result.Lines)
        {
            List<OcrWord> words = [with(capacity: line.Words.Count)];
            foreach (var word in line.Words)
            {
                var box = word.BoundingRect;
                words.Add(new OcrWord(word.Text, new Rect(((float)box.X - border) / zoom, ((float)box.Y - border) / zoom, (float)box.Width / zoom, (float)box.Height / zoom)));
            }
            if (words.Count > 0) lines.Add(new OcrLine(words, words.Select(x => x.Bounds).Aggregate(OcrText.Union)));
        }
        return lines;
    }
}
