using System.Buffers;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Text;

namespace OpenMSnip.Core;

/// <summary>
/// Draws translated text over the original text of a picture, in matching colors and sizes. The surroundings of the paragraphs
/// are measured only once, because the picture is drawn again for every part of an answer that arrives.
/// </summary>
public sealed class TranslatedPicture(Bitmap picture, IReadOnlyList<IReadOnlyList<OcrLine>> paragraphs)
{
    /// <summary>What is known about a paragraph before its translation.</summary>
    /// <param name="Baseline">Of the first line.</param>
    /// <param name="Width">Free space up to the next text, or to the edge of a button.</param>
    /// <param name="Room">Height that the translation may take.</param>
    sealed record Place(Rect[] Covers, Rect Area, float Baseline, float Width, float Room, float FontSize, Rgb Background, Color Ink);

    readonly record struct Placed(Place Place, TextLayout Text, Point At, Rect Cover);

    readonly Lazy<Place[]> _places = new(() => Measure(picture, paragraphs));

    /// <param name="texts">One for each paragraph. A paragraph without a text keeps its original pixels.</param>
    public Bitmap Render(IReadOnlyList<string?> texts)
    {
        var places = _places.Value;
        List<Placed> placed = [with(capacity: places.Length)];
        for (int i = 0; i < places.Length; i++) if (texts[i] is { } text) placed.Add(Fit(places[i], text));
        return Pixels.Render(new PixelSize(picture.Width, picture.Height), 1, dc =>
        {
            dc.DrawImage(picture, new Rect(0, 0, picture.Width, picture.Height), ImageSampling.Nearest);
            foreach (var p in placed)
            {
                var background = p.Place.Background.ToColor();
                foreach (var line in p.Place.Covers) dc.FillRoundRect(new RoundRect(line, 2), background);
                dc.FillRoundRect(new RoundRect(p.Cover, 2), background);
            }
            foreach (var p in placed) p.Text.Paint(dc, p.At);
        });
    }

    /// <summary>Makes the text smaller until it fits.</summary>
    static Placed Fit(Place p, string text)
    {
        float size = p.FontSize;
        var layout = TextRendering.Layout(text, size, p.Ink, maxWidth: p.Width);
        while (size > 8 && (layout.Height > MathF.Max(p.Room, size * 1.5f) || layout.Width > p.Width + 1))
            layout = TextRendering.Layout(text, size *= 0.94f, p.Ink, maxWidth: p.Width);
        // On the same baseline, so that nothing jumps when the user compares the two pictures.
        bool centered = p.Covers.Length == 1 ? layout.LineCount > 1 : layout.Height < p.Area.Height;
        float y = MathF.Max(0, centered ? p.Area.Y + (p.Area.Height - layout.Height) / 2 : p.Baseline - layout.FirstBaseline), top = MathF.Max(y, p.Area.Y - 2);
        return new Placed(p, layout, new Point(p.Area.X, y), new Rect(p.Area.X, top, MathF.Min(p.Width, layout.Width), y + layout.Height - top).Inflate(1));
    }

    static Place[] Measure(Bitmap picture, IReadOnlyList<IReadOnlyList<OcrLine>> paragraphs)
    {
        var areas = new Rect[paragraphs.Count];
        for (int i = 0; i < areas.Length; i++) areas[i] = paragraphs[i].Select(l => l.Bounds).Aggregate(OcrText.Union);
        var places = new Place[areas.Length];
        for (int i = 0; i < places.Length; i++)
        {
            var (lines, area) = (paragraphs[i], areas[i]);
            var (background, ink) = Colors(picture, area);
            float height = lines.Average(l => l.Bounds.Height), size = lines.Average(l => ShapeOf(l).Size);
            if (lines.Count > 1) size = MathF.Min(size, (lines[^1].Bounds.Y - lines[0].Bounds.Y) / (lines.Count - 1) * 0.85f);
            // Free space to the right and below, up to the next text.
            float right = MathF.Min(picture.Width - 2, Reach(picture, area, background) - height * 0.25f);
            for (int j = 0; j < areas.Length; j++)
                if (j != i && areas[j] is var o && o.X >= area.Right - 2 && o.Y < area.Bottom && o.Bottom > area.Y) right = MathF.Min(right, o.X - height * 0.4f);
            float width = MathF.Max(area.Width, MathF.Min(right - area.X, area.Width * (lines.Count == 1 ? 2.2f : 1.05f))), below = picture.Height;
            for (int j = 0; j < areas.Length; j++)
                if (j != i && areas[j] is var o && o.Y >= area.Bottom - 2 && o.X < area.X + width && o.Right > area.X) below = MathF.Min(below, o.Y - 1);
            places[i] = new Place([.. lines.Select(l => l.Bounds.Inflate(MathF.Max(2, height * 0.14f)))], area, lines[0].Bounds.Bottom - ShapeOf(lines[0]).Descent, width,
                MathF.Max(area.Height * 1.05f, MathF.Min(below - area.Y, area.Height * 1.35f)), Math.Clamp(size, 8, 96), background, ink.ToColor());
        }
        return places;
    }

    static readonly SearchValues<char> s_descending = SearchValues.Create("gjpqy,;()[]{}|@Q"), s_rising = SearchValues.Create("bdfhklt()[]{}|");

    /// <summary>Size of the letters and how far they reach below the baseline. A recognized box spans only the ink, so its height depends on the letters in it.</summary>
    static (float Size, float Descent) ShapeOf(OcrLine line)
    {
        var text = line.Text.AsSpan();
        bool descends = text.ContainsAny(s_descending), rises = text.ContainsAny(s_rising), cjk = false;
        foreach (char c in text) { rises |= char.IsUpper(c) || char.IsDigit(c); cjk |= OcrText.IsCjk(c); }
        float size = line.Bounds.Height / (cjk ? 0.95f : (rises ? 0.72f : 0.52f) + (descends ? 0.2f : 0));
        return (size, cjk ? size * 0.1f : descends ? size * 0.2f : 0);
    }

    static int Distance(Rgb a, Rgb b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    /// <summary>How far the background continues to the right, so that text on a button stays on the button.</summary>
    static float Reach(Bitmap picture, Rect area, Rgb background)
    {
        ReadOnlySpan<float> heights = [0.05f, 0.5f, 0.95f];
        for (int x = Math.Max(0, (int)area.Right + 1); x < picture.Width; x++)
            foreach (float at in heights)
                if (Distance(picture.Sample(x, (int)(area.Y + area.Height * at)), background) > 60) return x;
        return picture.Width;
    }

    /// <summary>Most frequent color around the text and the color that differs most from it inside.</summary>
    static (Rgb Background, Rgb Ink) Colors(Bitmap picture, Rect area)
    {
        // One place for each color with four bits per channel.
        const int count = 4096;
        var shared = ArrayPool<(int N, int R, int G, int B)>.Shared.Rent(count);
        var colors = shared.AsSpan(0, count);
        colors.Clear();
        var r = Pixels.ClampTo(new PixelRect((int)area.X - 2, (int)area.Y - 2, (int)area.Width + 4, (int)area.Height + 4), picture);
        int step = Math.Max(1, (int)MathF.Sqrt(r.Width * r.Height / 6000f)), total = 0;
        for (int y = r.Y; y < r.Y + r.Height; y += step)
            for (int x = r.X; x < r.X + r.Width; x += step, total++)
            {
                var c = picture.Sample(x, y);
                ref var color = ref colors[c.R >> 4 << 8 | c.G >> 4 << 4 | c.B >> 4];
                color = (color.N + 1, color.R + c.R, color.G + c.G, color.B + c.B);
            }
        var result = Choose(colors, total);
        ArrayPool<(int, int, int, int)>.Shared.Return(shared);
        return result;

        static Rgb Mean((int N, int R, int G, int B) v) => new((byte)(v.R / v.N), (byte)(v.G / v.N), (byte)(v.B / v.N));

        static (Rgb, Rgb) Choose(ReadOnlySpan<(int N, int R, int G, int B)> colors, int total)
        {
            if (total == 0) return (new Rgb(255, 255, 255), new Rgb(0, 0, 0));
            var most = colors[0];
            foreach (var c in colors) if (c.N > most.N) most = c;
            var background = Mean(most);
            int farthest = 0;
            foreach (var c in colors) if (c.N > 0 && c.N * 200 >= total) farthest = Math.Max(farthest, Distance(Mean(c), background));
            if (farthest < 60) return (background, background.Luma > 140 ? new Rgb(24, 26, 32) : new Rgb(240, 242, 246));
            var ink = (N: 0, R: 0, G: 0, B: 0);
            foreach (var c in colors) if (c.N > ink.N && Distance(Mean(c), background) >= farthest * 0.85f) ink = c;
            return (background, Mean(ink));
        }
    }
}
