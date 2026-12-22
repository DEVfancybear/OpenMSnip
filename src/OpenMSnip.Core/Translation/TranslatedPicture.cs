using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Draws translated text over the original text of a picture, in matching colors and sizes.</summary>
public static class TranslatedPicture
{
    /// <param name="FontSize">Size of the original text.</param>
    /// <param name="Descent">How far the letters of the first line reach below its baseline.</param>
    public sealed record Block(IReadOnlyList<Rect> Lines, string Text, float FontSize, float Descent = 0)
    {
        public Block(IReadOnlyList<OcrLine> original, string text) : this([.. original.Select(l => l.Bounds)], text, original.Average(l => ShapeOf(l).Size), ShapeOf(original[0]).Descent) { }
    }

    /// <summary>A recognized box spans only the ink, so its height depends on the letters in it.</summary>
    static (float Size, float Descent) ShapeOf(OcrLine line)
    {
        bool descends = line.Text.Any(c => "gjpqy,;()[]{}|@Q".Contains(c)), rises = line.Text.Any(c => char.IsUpper(c) || char.IsDigit(c) || "bdfhklt()[]{}|".Contains(c)), cjk = line.Text.Any(OcrText.IsCjk);
        float size = line.Bounds.Height / (cjk ? 0.95f : (rises ? 0.72f : 0.52f) + (descends ? 0.2f : 0));
        return (size, cjk ? size * 0.1f : descends ? size * 0.2f : 0);
    }

    public static Bitmap Render(Bitmap image, IReadOnlyList<Block> blocks)
    {
        var areas = blocks.Select(b => b.Lines.Aggregate(OcrText.Union)).ToList();
        var plans = blocks.Select((b, i) => Plan(image, b, areas[i], areas.Where((_, j) => j != i).ToList())).ToList();
        return Pixels.Render(new PixelSize(image.Width, image.Height), 1, dc =>
        {
            dc.DrawImage(image, new Rect(0, 0, image.Width, image.Height), ImageSampling.Nearest);
            foreach (var p in plans) foreach (var line in p.Covers) dc.FillRoundRect(new RoundRect(line, 2), p.Background.ToColor());
            foreach (var p in plans) p.Text.Paint(dc, p.At);
        });
    }

    sealed record Placement(List<Rect> Covers, Rgb Background, AwAUI.Text.TextLayout Text, Point At);

    static Placement Plan(Bitmap image, Block block, Rect area, List<Rect> others)
    {
        var (background, ink) = Colors(image, area);
        float height = block.Lines.Average(l => l.Height), pitch = block.Lines.Count > 1 ? (block.Lines[^1].Y - block.Lines[0].Y) / (block.Lines.Count - 1) : height;
        // Free space to the right and below, up to the next text.
        float right = MathF.Min(image.Width - 2, others.Where(o => o.X >= area.Right - 2 && o.Y < area.Bottom && o.Bottom > area.Y).Select(o => o.X - height * 0.4f).DefaultIfEmpty(float.MaxValue).Min());
        right = MathF.Min(right, Reach(image, area, background) - height * 0.25f);
        float width = MathF.Max(area.Width, MathF.Min(right - area.X, area.Width * (block.Lines.Count == 1 ? 2.2f : 1.05f)));
        float below = others.Where(o => o.Y >= area.Bottom - 2 && o.X < area.X + width && o.Right > area.X).Select(o => o.Y - 1).DefaultIfEmpty(image.Height).Min();
        float room = MathF.Max(area.Height * 1.05f, MathF.Min(below - area.Y, area.Height * 1.35f));
        float size = Math.Clamp(block.Lines.Count > 1 ? MathF.Min(block.FontSize, pitch * 0.85f) : block.FontSize, 8, 96);
        AwAUI.Text.TextLayout layout;
        while (true)
        {
            layout = TextRendering.Layout(block.Text, size, ink.ToColor(), maxWidth: width);
            if (size <= 8 || layout.Height <= MathF.Max(room, size * 1.5f) && layout.Width <= width + 1) break;
            size *= 0.94f;
        }
        // On the same baseline, so that nothing jumps when the user compares the two pictures.
        bool centered = block.Lines.Count == 1 ? layout.LineCount > 1 : layout.Height < area.Height;
        float y = MathF.Max(0, centered ? area.Y + (area.Height - layout.Height) / 2 : block.Lines[0].Bottom - block.Descent - layout.FirstBaseline), top = MathF.Max(y, area.Y - 2);
        var text = new Rect(area.X, top, MathF.Min(width, layout.Width), y + layout.Height - top);
        return new Placement([.. block.Lines.Select(l => l.Inflate(MathF.Max(2, height * 0.14f))), text.Inflate(1)], background, layout, new Point(area.X, y));
    }

    /// <summary>How far the background continues to the right, so that text on a button stays on the button.</summary>
    static float Reach(Bitmap image, Rect area, Rgb background)
    {
        for (int x = Math.Max(0, (int)area.Right + 1); x < image.Width; x++)
            foreach (float at in (float[])[0.05f, 0.5f, 0.95f])
            {
                var c = image.Sample(x, Math.Clamp((int)(area.Y + area.Height * at), 0, image.Height - 1));
                if (Math.Abs(c.R - background.R) + Math.Abs(c.G - background.G) + Math.Abs(c.B - background.B) > 60) return x;
            }
        return image.Width;
    }

    /// <summary>Most frequent color around the text and the color that differs most from it inside.</summary>
    public static (Rgb Background, Rgb Ink) Colors(Bitmap image, Rect area)
    {
        var r = Pixels.ClampTo(new PixelRect((int)area.X - 2, (int)area.Y - 2, (int)area.Width + 4, (int)area.Height + 4), image);
        var counts = new Dictionary<int, (int N, int R, int G, int B)>();
        int step = Math.Max(1, (int)MathF.Sqrt(r.Width * r.Height / 6000f));
        for (int y = r.Y; y < r.Y + r.Height; y += step)
            for (int x = r.X; x < r.X + r.Width; x += step)
            {
                var c = image.Sample(x, y);
                int key = c.R >> 4 << 8 | c.G >> 4 << 4 | c.B >> 4;
                var old = counts.GetValueOrDefault(key);
                counts[key] = (old.N + 1, old.R + c.R, old.G + c.G, old.B + c.B);
            }
        static Rgb Mean((int N, int R, int G, int B) v) => new((byte)(v.R / v.N), (byte)(v.G / v.N), (byte)(v.B / v.N));
        if (counts.Count == 0) return (new Rgb(255, 255, 255), new Rgb(0, 0, 0));
        var background = Mean(counts.Values.MaxBy(v => v.N));
        static int Distance(Rgb a, Rgb b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        int total = counts.Values.Sum(v => v.N), farthest = counts.Values.Where(v => v.N * 200 >= total).Select(v => Distance(Mean(v), background)).DefaultIfEmpty(0).Max();
        if (farthest < 60) return (background, background.Luma > 140 ? new Rgb(24, 26, 32) : new Rgb(240, 242, 246));
        var ink = Mean(counts.Values.Where(v => Distance(Mean(v), background) >= farthest * 0.85f).MaxBy(v => v.N));
        return (background, ink);
    }
}
