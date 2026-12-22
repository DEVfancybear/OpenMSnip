using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public enum CollageLayout { Horizontal, Vertical, Grid }
public enum CollageFit { Uniform, Center, Start }
public enum CollageBackground { LightGray, White, Dark, Gradient, Transparent }
public enum CollageBadge { None, Numbers, Letters }

/// <summary>How several pictures are joined. Sizes are pixels of the result.</summary>
public sealed record CollageOptions
{
    public CollageLayout Layout { get; init; } = CollageLayout.Horizontal;
    public CollageFit Fit { get; init; } = CollageFit.Uniform;
    public CollageBackground Background { get; init; } = CollageBackground.LightGray;
    public BackdropStyle Gradient { get; init; } = BackdropStyle.OceanAurora;
    public BackdropAspect Aspect { get; init; } = BackdropAspect.Auto;
    public CollageBadge Badge { get; init; }
    public int Gap { get; init; } = 16;
    public int Padding { get; init; } = 24;
    public int Corner { get; init; } = 10;
    /// <summary>0 chooses a nearly square grid.</summary>
    public int Columns { get; init; }
    public WatermarkConfig Watermark { get; init; } = new();
}

public static class Collage
{
    const int MaxSide = 16_000;
    const long MaxPixels = 120_000_000;

    /// <summary>Cells in result pixels and the size of the canvas.</summary>
    public static (List<Rect> Cells, Size Canvas) Arrange(IReadOnlyList<PixelSize> sizes, CollageOptions o)
    {
        var cells = new List<Rect>();
        if (sizes.Count == 0) return (cells, default);
        float pad = o.Padding, gap = o.Gap;
        if (o.Layout == CollageLayout.Grid)
        {
            int columns = Math.Clamp(o.Columns > 0 ? o.Columns : (int)Math.Ceiling(Math.Sqrt(sizes.Count)), 1, sizes.Count), rows = (sizes.Count + columns - 1) / columns;
            // The median keeps one huge or tiny picture from deciding the size of all cells.
            float w = Median(sizes.Select(s => s.Width)), h = Median(sizes.Select(s => s.Height));
            for (int i = 0; i < sizes.Count; i++)
            {
                var cell = new Rect(pad + i % columns * (w + gap), pad + i / columns * (h + gap), w, h);
                float scale = MathF.Min(w / sizes[i].Width, h / sizes[i].Height);
                if (o.Fit != CollageFit.Uniform) scale = MathF.Min(1, scale);
                cells.Add(Inside(cell, sizes[i].Width * scale, sizes[i].Height * scale, o.Fit == CollageFit.Start));
            }
            return (cells, new Size(pad * 2 + columns * w + (columns - 1) * gap, pad * 2 + rows * h + (rows - 1) * gap));
        }
        bool across = o.Layout == CollageLayout.Horizontal;
        float side = sizes.Max(s => across ? s.Height : s.Width), at = pad;
        foreach (var s in sizes)
        {
            float scale = o.Fit == CollageFit.Uniform ? side / (across ? s.Height : s.Width) : 1, w = s.Width * scale, h = s.Height * scale;
            float offset = o.Fit == CollageFit.Center ? (side - (across ? h : w)) / 2 : 0;
            cells.Add(across ? new Rect(at, pad + offset, w, h) : new Rect(pad + offset, at, w, h));
            at += (across ? w : h) + gap;
        }
        float length = at - gap + pad;
        return (cells, across ? new Size(length, side + pad * 2) : new Size(side + pad * 2, length));
    }

    static float Median(IEnumerable<int> values) { var list = values.Order().ToList(); return list[list.Count / 2]; }
    static Rect Inside(Rect cell, float w, float h, bool start) => start ? new Rect(cell.X, cell.Y, w, h) : new Rect(cell.X + (cell.Width - w) / 2, cell.Y + (cell.Height - h) / 2, w, h);

    /// <param name="limit">Longest side of the result, used for the preview.</param>
    public static Bitmap Render(IReadOnlyList<Bitmap> images, CollageOptions o, int limit = MaxSide)
    {
        if (images.Count == 0) throw new ArgumentException("No pictures.", nameof(images));
        var (cells, canvas) = Arrange([.. images.Select(i => new PixelSize(i.Width, i.Height))], o);
        var size = canvas;
        if (o.Aspect.Ratio() is { } ratio) size = size.Width / size.Height < ratio ? new Size(size.Height * ratio, size.Height) : new Size(size.Width, size.Width / ratio);
        float dx = (size.Width - canvas.Width) / 2, dy = (size.Height - canvas.Height) / 2;
        float scale = MathF.Min(1, MathF.Min(limit / MathF.Max(size.Width, size.Height), MathF.Sqrt(MaxPixels / (size.Width * size.Height))));
        var pixels = new PixelSize(Math.Max(1, (int)MathF.Round(size.Width * scale)), Math.Max(1, (int)MathF.Round(size.Height * scale)));
        // Shrinking with an average first keeps small text readable in the preview.
        var sources = images.Select((image, i) =>
        {
            int w = Math.Max(1, (int)(cells[i].Width * scale)), h = Math.Max(1, (int)(cells[i].Height * scale));
            return w * 2 <= image.Width ? image.Resize(w, h) : image;
        }).ToList();
        var result = Pixels.Render(pixels, scale, dc =>
        {
            var area = new Rect(0, 0, size.Width, size.Height);
            switch (o.Background)
            {
                case CollageBackground.LightGray: dc.FillRect(area, Color.Parse("#f4f6fa")); break;
                case CollageBackground.White: dc.FillRect(area, Color.White); break;
                case CollageBackground.Dark: dc.FillRect(area, Color.Parse("#181a20")); break;
                case CollageBackground.Gradient:
                    var stops = (o.Gradient == BackdropStyle.None ? BackdropStyle.OceanAurora : o.Gradient).Stops();
                    dc.FillRect(area, new LinearGradientBrush(new Point(0, 0), new Point(size.Width, size.Height), [.. stops.Select((c, i) => new GradientStop(i / MathF.Max(1, stops.Length - 1), c))]));
                    break;
            }
            for (int i = 0; i < images.Count; i++)
            {
                var cell = new Rect(cells[i].X + dx, cells[i].Y + dy, cells[i].Width, cells[i].Height);
                float corner = MathF.Min(o.Corner, MathF.Min(cell.Width, cell.Height) / 2);
                dc.Save();
                if (corner > 0) dc.ClipRoundRect(new RoundRect(cell, corner)); else dc.ClipRect(cell);
                dc.DrawImage(sources[i], cell, ImageSampling.Linear);
                dc.Restore();
                if (o.Badge != CollageBadge.None) DrawBadge(dc, cell, o.Badge == CollageBadge.Numbers ? (i + 1).ToString() : Letters(i));
            }
            AnnotationRenderer.DrawWatermark(dc, o.Watermark, area, o.Background is CollageBackground.Dark or CollageBackground.Gradient);
        });
        return result;
    }

    public static string Letters(int index) { var s = ""; for (index++; index > 0; index = (index - 1) / 26) s = (char)('A' + (index - 1) % 26) + s; return s; }

    static void DrawBadge(DrawingContext dc, Rect cell, string text)
    {
        float r = Math.Clamp(MathF.Min(cell.Width, cell.Height) * 0.05f, 12, 34), inset = r * 0.5f;
        var center = new Point(cell.X + inset + r, cell.Y + inset + r);
        dc.FillCircle(center, r, Color.Parse("#111318d0"));
        var label = TextRendering.Layout(text, r * 1.05f, Color.White, bold: true);
        label.Paint(dc, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
    }
}
