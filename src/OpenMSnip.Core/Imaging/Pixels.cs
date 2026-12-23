using System.Buffers;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public Color ToColor() => Color.FromRgb(R, G, B);
    public double Luma => 0.299 * R + 0.587 * G + 0.114 * B;
}

/// <summary>Pixel helpers. Screen captures are opaque BGRA; every helper keeps the source format.</summary>
public static class Pixels
{
    public static PixelRect Full(this Bitmap b) => new(0, 0, b.Width, b.Height);

    public static Rgb Sample(this Bitmap b, int x, int y)
    {
        x = Math.Clamp(x, 0, b.Width - 1);
        y = Math.Clamp(y, 0, b.Height - 1);
        var p = b.GetRow(y).Slice(x * 4, 4);
        return b.Format == PixelFormat.Bgra8888 ? new Rgb(p[2], p[1], p[0]) : new Rgb(p[0], p[1], p[2]);
    }

    public static PixelRect ClampTo(PixelRect r, Bitmap b)
    {
        int x0 = Math.Clamp(r.X, 0, b.Width), y0 = Math.Clamp(r.Y, 0, b.Height);
        int x1 = Math.Clamp(r.X + r.Width, x0, b.Width), y1 = Math.Clamp(r.Y + r.Height, y0, b.Height);
        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Copies a region into its own bitmap, so the full-screen capture can be released.</summary>
    public static Bitmap Crop(this Bitmap b, PixelRect region)
    {
        var r = ClampTo(region, b);
        if (r.Width <= 0 || r.Height <= 0) throw new ArgumentException("The region is outside the bitmap.", nameof(region));
        var result = new Bitmap(new PixelSize(r.Width, r.Height), b.Format);
        for (int y = 0; y < r.Height; y++) b.GetRow(r.Y + y).Slice(r.X * 4, r.Width * 4).CopyTo(result.GetRow(y));
        return result;
    }

    public static Bitmap Clone(this Bitmap b) => b.Crop(b.Full());

    static Span<uint> Row(Bitmap b, int y) => MemoryMarshal.Cast<byte, uint>(b.GetRow(y))[..b.Width];

    public static Bitmap RotateClockwise(this Bitmap b) => Rotate(b, clockwise: true);
    public static Bitmap RotateCounterClockwise(this Bitmap b) => Rotate(b, clockwise: false);

    /// <summary>Works in small squares, because walking down whole columns would miss the processor cache at every pixel.</summary>
    static unsafe Bitmap Rotate(Bitmap b, bool clockwise)
    {
        const int tile = 32;
        int w = b.Width, h = b.Height;
        var result = new Bitmap(new PixelSize(h, w), b.Format);
        byte* target = (byte*)result.Address;
        long stride = result.RowBytes;
        for (int ty = 0; ty < h; ty += tile)
            for (int tx = 0; tx < w; tx += tile)
                for (int y = ty; y < Math.Min(h, ty + tile); y++)
                {
                    var source = Row(b, y);
                    int column = clockwise ? h - 1 - y : y;
                    // SAFETY: x < w is a row of the result, and the column is less than its width h.
                    for (int x = tx; x < Math.Min(w, tx + tile); x++) ((uint*)(target + (clockwise ? x : w - 1 - x) * stride))[column] = source[x];
                }
        return result;
    }

    public static Bitmap FlipHorizontal(this Bitmap b)
    {
        var result = b.Clone();
        for (int y = 0; y < b.Height; y++) Row(result, y).Reverse();
        return result;
    }

    /// <summary>A copy in another size. The renderer enlarges well, but leaves out strokes of small text when it reduces.</summary>
    public static Bitmap Resize(this Bitmap b, int width, int height)
    {
        (width, height) = (Math.Max(1, width), Math.Max(1, height));
        return width <= b.Width && height <= b.Height ? b.Reduce(width, height)
            : Render(new PixelSize(width, height), 1, dc => dc.DrawImage(b, new Rect(0, 0, width, height), ImageSampling.Linear));
    }

    /// <summary>Draws into a new RGBA bitmap. The callback works in logical units of the given scale.</summary>
    public static Bitmap Render(PixelSize size, double scale, Action<DrawingContext> draw, Color? background = null)
    {
        using var backend = new AwAUI.Render.SoftwareRenderBackend();
        using var target = backend.CreateOffscreenTarget(size, scale);
        using var dc = new DrawingContext();
        draw(dc);
        target.Render(dc.Finish(), new RenderOptions(background ?? Color.Transparent));
        var result = new Bitmap(size, PixelFormat.Rgba8888);
        // SAFETY: a bitmap that owns its memory has rows without padding. A copy in between would be 8 MB for a whole screen.
        unsafe { target.ReadPixels(new PixelRect(0, 0, size.Width, size.Height), new Span<byte>((void*)result.Address, checked(result.RowBytes * size.Height)), PixelFormat.Rgba8888); }
        return result;
    }

    /// <summary>Average luminance test on a coarse grid; picks readable overlay colors.</summary>
    public static bool IsDark(this Bitmap b, PixelRect region)
    {
        var r = ClampTo(region, b);
        if (r.Width <= 0 || r.Height <= 0) return false;
        const int grid = 6;
        double sum = 0;
        for (int gy = 0; gy < grid; gy++)
            for (int gx = 0; gx < grid; gx++)
            {
                var c = b.Sample(r.X + r.Width * (2 * gx + 1) / (2 * grid), r.Y + r.Height * (2 * gy + 1) / (2 * grid));
                sum += (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
            }
        return sum / (grid * grid) < 0.52;
    }

    /// <summary>One averaged color per block; drawn back with nearest sampling.</summary>
    public static Bitmap Mosaic(this Bitmap b, PixelRect region, int block)
    {
        var r = ClampTo(region, b);
        int cols = Math.Max(1, (r.Width + block - 1) / block), rows = Math.Max(1, (r.Height + block - 1) / block);
        var result = new Bitmap(new PixelSize(cols, rows), b.Format);
        Parallel.For(0, rows, y =>
        {
            var dst = result.GetRow(y);
            int y0 = r.Y + y * block, y1 = Math.Min(r.Y + r.Height, y0 + block);
            for (int x = 0; x < cols; x++)
            {
                int x0 = r.X + x * block, x1 = Math.Min(r.X + r.Width, x0 + block);
                int s0 = 0, s1 = 0, s2 = 0, n = 0;
                for (int py = y0; py < y1; py++)
                {
                    var src = b.GetRow(py);
                    for (int px = x0; px < x1; px++, n++) { s0 += src[px * 4]; s1 += src[px * 4 + 1]; s2 += src[px * 4 + 2]; }
                }
                if (n == 0) n = 1;
                dst[x * 4] = (byte)(s0 / n); dst[x * 4 + 1] = (byte)(s1 / n); dst[x * 4 + 2] = (byte)(s2 / n); dst[x * 4 + 3] = 255;
            }
        });
        return result;
    }

    /// <summary>
    /// Three box passes on a reduced copy approximate a Gaussian. The result has lost the detail of the source,
    /// so an exported blur cannot be reversed by sharpening.
    /// </summary>
    public static Bitmap Blurred(this Bitmap b, PixelRect region, float radiusPx)
    {
        var r = ClampTo(region, b);
        int reduce = Math.Clamp((int)(radiusPx / 5), 1, 4);
        reduce = Math.Max(1, Math.Min(reduce, Math.Min(r.Width, r.Height) / 4));
        var small = b.Mosaic(r, reduce);
        int span = Math.Max(1, (int)MathF.Round(radiusPx / reduce));
        for (int i = 0; i < 3; i++) { BoxPass(small, span, true); BoxPass(small, span, false); }
        return small;
    }

    static void BoxPass(Bitmap b, int radius, bool horizontal)
    {
        int lines = horizontal ? b.Height : b.Width, length = horizontal ? b.Width : b.Height;
        int stride = b.RowBytes;
        nint address = b.Address;
        Parallel.For(0, lines, line =>
        {
            var rented = ArrayPool<byte>.Shared.Rent(length * 3);
            // SAFETY: every thread writes to a row or column of its own, and the bitmap is not freed before the loop has ended.
            unsafe { BoxLine((byte*)address + (horizontal ? (long)line * stride : line * 4L), horizontal ? 4 : stride, rented.AsSpan(0, length * 3), radius); }
            ArrayPool<byte>.Shared.Return(rented);
        });
    }

    static unsafe void BoxLine(byte* p, long step, Span<byte> copy, int radius)
    {
        int length = copy.Length / 3, window = radius * 2 + 1;
        for (int i = 0; i < length; i++) for (int c = 0; c < 3; c++) copy[i * 3 + c] = p[i * step + c];
        for (int c = 0; c < 3; c++)
        {
            int sum = 0;
            for (int k = -radius; k <= radius; k++) sum += copy[Math.Clamp(k, 0, length - 1) * 3 + c];
            for (int i = 0; i < length; i++)
            {
                p[i * step + c] = (byte)(sum / window);
                sum += copy[Math.Min(length - 1, i + radius + 1) * 3 + c] - copy[Math.Max(0, i - radius) * 3 + c];
            }
        }
    }
}

/// <summary>Distances from a pixel to the first color edge in four directions.</summary>
public readonly record struct Caliper(int X, int Y, int Left, int Right, int Top, int Bottom)
{
    public int WidthPx => Right - Left + 1;
    public int HeightPx => Bottom - Top + 1;

    public static Caliper Measure(Bitmap b, int px, int py, int originThreshold = 26, int stepThreshold = 22)
    {
        int cx = Math.Clamp(px, 0, b.Width - 1), cy = Math.Clamp(py, 0, b.Height - 1);
        var origin = b.Sample(cx, cy);
        static int Diff(Rgb a, Rgb c) => Math.Abs(a.R - c.R) + Math.Abs(a.G - c.G) + Math.Abs(a.B - c.B);
        int Cast(int dx, int dy)
        {
            int x = cx, y = cy;
            var previous = origin;
            while (true)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= b.Width || ny >= b.Height) return dx != 0 ? x : y;
                var c = b.Sample(nx, ny);
                if (Diff(c, origin) >= originThreshold || Diff(c, previous) >= stepThreshold) return dx != 0 ? x : y;
                (x, y, previous) = (nx, ny, c);
            }
        }
        return new Caliper(cx, cy, Cast(-1, 0), Cast(1, 0), Cast(0, -1), Cast(0, 1));
    }
}
