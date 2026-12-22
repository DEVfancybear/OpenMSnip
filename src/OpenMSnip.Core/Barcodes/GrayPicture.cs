using System.Buffers;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>The brightness of a picture in borrowed memory, and which of its pixels are clearly dark or light.</summary>
sealed class GrayPicture : IDisposable
{
    public const byte Middle = 0, Dark = 1, Light = 2;

    readonly byte[] _gray;
    byte[]? _tones;

    public int Width { get; }
    public int Height { get; }
    public ReadOnlySpan<byte> Row(int y) => _gray.AsSpan(y * Width, Width);

    public GrayPicture(Bitmap image)
    {
        (Width, Height) = (image.Width, image.Height);
        _gray = ArrayPool<byte>.Shared.Rent(Width * Height);
        Parallel.For(0, Height, y =>
        {
            var from = image.GetRow(y);
            var to = _gray.AsSpan(y * Width, Width);
            for (int x = 0, i = 0; x < to.Length; x++, i += 4) to[x] = (byte)((from[i] + 2 * from[i + 1] + from[i + 2]) / 4);
        });
    }

    public void Dispose()
    {
        ArrayPool<byte>.Shared.Return(_gray);
        if (_tones is not null) ArrayPool<byte>.Shared.Return(_tones);
        _tones = null;
    }

    /// <summary>The brightness between the pixels. Outside of the picture its border goes on.</summary>
    public float At(float x, float y)
    {
        x = Math.Clamp(x - 0.5f, 0, Width - 1);
        y = Math.Clamp(y - 0.5f, 0, Height - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, Width - 1), top = y0 * Width, bottom = Math.Min(y0 + 1, Height - 1) * Width;
        float fx = x - x0, fy = y - y0;
        float a = _gray[top + x0] + (_gray[top + x1] - _gray[top + x0]) * fx, b = _gray[bottom + x0] + (_gray[bottom + x1] - _gray[bottom + x0]) * fx;
        return a + (b - a) * fy;
    }

    /// <summary>Every pixel as <see cref="Dark"/>, <see cref="Light"/> or <see cref="Middle"/>, compared with the mean of its surroundings.</summary>
    public ReadOnlySpan<byte> Tones => (_tones ??= Compare()).AsSpan(0, Width * Height);

    byte[] Compare()
    {
        int w = Width, h = Height, stride = w + 1, radius = Math.Clamp(Math.Min(w, h) / 10, 12, 60);
        var tones = ArrayPool<byte>.Shared.Rent(w * h);
        // Sums over all pixels above and to the left. They may overflow: the difference of two is right all the same.
        var sums = ArrayPool<uint>.Shared.Rent(stride * (h + 1));
        sums.AsSpan(0, stride).Clear();
        for (int y = 0; y < h; y++)
        {
            var row = Row(y);
            var above = sums.AsSpan(y * stride, stride);
            var here = sums.AsSpan((y + 1) * stride, stride);
            uint sum = here[0] = 0;
            for (int x = 0; x < row.Length; x++) { sum += row[x]; here[x + 1] = above[x + 1] + sum; }
        }
        Parallel.For(0, h, y =>
        {
            int y0 = Math.Max(0, y - radius), y1 = Math.Min(h, y + radius + 1);
            var top = sums.AsSpan(y0 * stride, stride);
            var bottom = sums.AsSpan(y1 * stride, stride);
            var row = Row(y);
            var to = tones.AsSpan(y * w, w);
            for (int x = 0; x < row.Length; x++)
            {
                int x0 = Math.Max(0, x - radius), x1 = Math.Min(w, x + radius + 1);
                int mean = (int)((bottom[x1] - top[x1] - bottom[x0] + top[x0]) / (uint)((x1 - x0) * (y1 - y0)));
                to[x] = row[x] < mean - 8 ? Dark : row[x] > mean + 8 ? Light : Middle;
            }
        });
        ArrayPool<uint>.Shared.Return(sums);
        return tones;
    }
}
