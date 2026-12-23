using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Joins several pictures into one.</summary>
public static class Collage
{
    const int MaxSide = 16_384, MaxReference = 2400;
    const long MaxPixels = 120_000_000;

    /// <summary>Where the pictures go in pixels of the result at 100 %, and the size of the canvas.</summary>
    public static (List<Rect> Cells, Size Canvas) Arrange(IReadOnlyList<PixelSize> sizes, CollageOptions o)
    {
        List<Rect> cells = [with(capacity: sizes.Count)];
        if (sizes.Count == 0) return (cells, default);
        float pad = o.Padding, gap = o.Gap;
        // The median keeps one huge or tiny picture from deciding the size of all others.
        if (o.Layout == CollageLayout.Grid)
        {
            int columns = Math.Clamp(o.Columns > 0 ? o.Columns : (int)Math.Ceiling(Math.Sqrt(sizes.Count)), 1, sizes.Count), rows = (sizes.Count + columns - 1) / columns;
            float w = Math.Clamp(Median(sizes, static s => s.Width), 120, MaxReference), h = MathF.Max(80, MathF.Round(w * Math.Clamp(Median(sizes, static s => (float)s.Height / s.Width), 0.45f, 1.8f)));
            for (int i = 0; i < sizes.Count; i++)
            {
                var cell = new Rect(pad + i % columns * (w + gap), pad + i / columns * (h + gap), w, h);
                if (o.Fit != CollageFit.Uniform)
                {
                    float scale = MathF.Min(w / sizes[i].Width, h / sizes[i].Height), fw = sizes[i].Width * scale, fh = sizes[i].Height * scale;
                    cell = new Rect(cell.X + (w - fw) / 2, o.Fit == CollageFit.Center ? cell.Y + (h - fh) / 2 : cell.Y, fw, fh);
                }
                cells.Add(cell);
            }
            return (cells, new Size(pad * 2 + columns * w + (columns - 1) * gap, pad * 2 + rows * h + (rows - 1) * gap));
        }
        bool across = o.Layout == CollageLayout.Horizontal, uniform = o.Fit == CollageFit.Uniform;
        float side = 0, at = pad;
        if (uniform) side = Math.Clamp(Median(sizes, across ? static s => s.Height : static s => s.Width), 64, MaxReference);
        else foreach (var s in sizes) side = MathF.Max(side, across ? s.Height : s.Width);
        foreach (var s in sizes)
        {
            float scale = uniform ? side / (across ? s.Height : s.Width) : 1, w = s.Width * scale, h = s.Height * scale;
            float offset = o.Fit == CollageFit.Center ? (side - (across ? h : w)) / 2 : 0;
            cells.Add(across ? new Rect(at, pad + offset, w, h) : new Rect(pad + offset, at, w, h));
            at += (across ? w : h) + gap;
        }
        float length = at - gap + pad;
        return (cells, across ? new Size(length, side + pad * 2) : new Size(side + pad * 2, length));
    }

    static float Median(IReadOnlyList<PixelSize> sizes, Func<PixelSize, float> value)
    {
        var values = new float[sizes.Count];
        for (int i = 0; i < values.Length; i++) values[i] = value(sizes[i]);
        Array.Sort(values);
        return values[values.Length / 2];
    }

    /// <summary>The canvas with the chosen shape around the pictures.</summary>
    static Size Shaped(Size canvas, CollageOptions o) => o.Aspect.Ratio() is not { } ratio ? canvas
        : canvas.Width / canvas.Height < ratio ? new Size(canvas.Height * ratio, canvas.Height) : new Size(canvas.Width, canvas.Width / ratio);

    static float Scale(Size canvas, float wanted, int limit) => MathF.Min(wanted, MathF.Min(limit / MathF.Max(canvas.Width, canvas.Height), MathF.Sqrt(MaxPixels / (canvas.Width * canvas.Height))));
    static PixelSize Scaled(Size canvas, float scale) => new(Rounded(canvas.Width * scale), Rounded(canvas.Height * scale));
    static int Rounded(float side) => Math.Max(1, (int)MathF.Round(side, MidpointRounding.AwayFromZero));

    /// <summary>The size of the finished picture, without drawing it.</summary>
    public static PixelSize OutputSize(IReadOnlyList<PixelSize> sizes, CollageOptions o)
    {
        if (sizes.Count == 0) return default;
        var canvas = Shaped(Arrange(sizes, o).Canvas, o);
        return Scaled(canvas, Scale(canvas, o.Percent / 100f, MaxSide));
    }

    /// <summary>The size of a picture that was drawn on after joining.</summary>
    public static PixelSize OutputSize(PixelSize joined, int percent) { var size = new Size(joined.Width, joined.Height); return Scaled(size, Scale(size, percent / 100f, MaxSide)); }

    /// <summary>The same picture in that size.</summary>
    public static Bitmap Resized(Bitmap joined, int percent)
    {
        var size = OutputSize(joined.Size, percent);
        if (size == joined.Size) return joined;
        return size.Width < joined.Width ? joined.Resize(size.Width, size.Height) : Pixels.Render(size, 1, dc => dc.DrawImage(joined, new Rect(0, 0, size.Width, size.Height), ImageSampling.Linear));
    }

    /// <summary>The finished picture. More than 100 % draws from the pixels of the sources instead of enlarging the result.</summary>
    public static Bitmap Render(IReadOnlyList<Bitmap> images, CollageOptions o) => Render(images, o, o.Percent / 100f, MaxSide);

    /// <param name="limit">Longest side of a preview, which has nothing to do with the size of the result.</param>
    public static Bitmap Render(IReadOnlyList<Bitmap> images, CollageOptions o, int limit) => Render(images, o, 1, limit);

    static Bitmap Render(IReadOnlyList<Bitmap> images, CollageOptions o, float wanted, int limit)
    {
        if (images.Count == 0) throw new ArgumentException("No pictures.", nameof(images));
        var (cells, canvas) = Arrange([.. images.Select(i => i.Size)], o);
        var size = Shaped(canvas, o);
        float dx = (size.Width - canvas.Width) / 2, dy = (size.Height - canvas.Height) / 2, scale = Scale(size, wanted, limit);
        // In a grid of equal cells a picture of another shape is cut at two sides.
        var places = cells.ConvertAll(c => new Rect(c.X + dx, c.Y + dy, c.Width, c.Height));
        var drawn = places.Select((c, i) =>
        {
            float fill = MathF.Max(c.Width / images[i].Width, c.Height / images[i].Height), w = images[i].Width * fill, h = images[i].Height * fill;
            return new Rect(c.X + (c.Width - w) / 2, c.Y + (c.Height - h) / 2, w, h);
        }).ToArray();
        // Shrinking with an average first keeps small text readable in the preview.
        Bitmap[] sources = [.. images.Select((image, i) => drawn[i].Width * scale * 2 <= image.Width ? image.Resize(Math.Max(1, (int)(drawn[i].Width * scale)), Math.Max(1, (int)(drawn[i].Height * scale))) : image)];
        bool dark = o.Background.IsDark;
        return Pixels.Render(Scaled(size, scale), scale, dc =>
        {
            var area = new Rect(0, 0, size.Width, size.Height);
            switch (o.Background)
            {
                case CollageBackground.Solid s: dc.FillRect(area, s.Color.ToColor()); break;
                case CollageBackground.Gradient g: dc.FillRect(area, new LinearGradientBrush(new Point(0, 0), new Point(size.Width, size.Height), CollageBackground.Stops(g.Colors))); break;
                case CollageBackground.Transparent: break;
            }
            for (int i = 0; i < images.Count; i++)
            {
                var card = new RoundRect(places[i], MathF.Min(o.Corner, MathF.Min(places[i].Width, places[i].Height) / 4));
                if (o.Shadow && o.Background is not CollageBackground.Transparent) dc.DrawBoxShadow(card, new BoxShadow(0, 5, 16, 0, Color.Black.WithAlpha(dark ? 0.36f : 0.14f)));
                dc.Save();
                dc.ClipRoundRect(card);
                dc.DrawImage(sources[i], drawn[i], ImageSampling.Linear);
                dc.Restore();
                dc.StrokeRoundRect(card, (dark ? Color.White : Color.Black).WithAlpha(dark ? 0.16f : 0.08f), new Stroke(1));
                DrawBadge(dc, places[i], o.Badge, i, images.Count);
            }
            AnnotationRenderer.DrawWatermark(dc, o.Watermark, area, dark);
        });
    }

    public static string Letters(int index) { var s = ""; for (index++; index > 0; index = (index - 1) / 26) s = (char)('A' + (index - 1) % 26) + s; return s; }

    /// <summary>The writing on a picture, or null.</summary>
    public static string? Label(CollageBadge badge, int index, int count) => badge switch
    {
        CollageBadge.Numbers => $"{index + 1}",
        CollageBadge.Letters => Letters(index),
        CollageBadge.Compare => index == 0 ? L.T("Before") : index == count - 1 ? L.T("After") : $"{index + 1}",
        _ => null,
    };

    static void DrawBadge(DrawingContext dc, Rect card, CollageBadge badge, int index, int count)
    {
        if (Label(badge, index, count) is not { } text) return;
        float side = MathF.Min(card.Width, card.Height), font = Math.Clamp(side * 0.055f, 10, 22), margin = MathF.Max(8, side * 0.032f);
        var label = TextRendering.Layout(text, font, Color.White, bold: true);
        float height = font * 1.75f, width = MathF.Max(height, label.Width + font * 1.1f);
        // When two states are compared, only the result has the strong color.
        bool strong = badge != CollageBadge.Compare || index > 0 && index == count - 1;
        dc.FillRoundRect(new RoundRect(new Rect(card.X + margin, card.Y + margin, width, height), height / 2), strong ? new Color(.08f, .46f, .96f, .9f) : new Color(.08f, .10f, .14f, .8f));
        label.Paint(dc, new Point(card.X + margin + (width - label.Width) / 2, card.Y + margin + (height - label.Height) / 2));
    }
}
