using System.Buffers;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>The brightness of a picture in borrowed memory, and which of its pixels are clearly dark or light.</summary>
sealed class GrayPicture : IDisposable
{
    public const byte Middle = 0, Dark = 1, Light = 2;

    readonly byte[] _gray;
    byte[]? _tones, _plain;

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

    GrayPicture(int width, int height) => (Width, Height, _gray) = (width, height, ArrayPool<byte>.Shared.Rent(width * height));

    /// <summary>The picture in half of its size.</summary>
    public GrayPicture Half()
    {
        var half = new GrayPicture(Width / 2, Height / 2);
        for (int y = 0; y < half.Height; y++)
        {
            ReadOnlySpan<byte> above = Row(2 * y), below = Row(2 * y + 1);
            var to = half._gray.AsSpan(y * half.Width, half.Width);
            for (int x = 0; x < to.Length; x++) to[x] = (byte)((above[2 * x] + above[2 * x + 1] + below[2 * x] + below[2 * x + 1] + 2) / 4);
        }
        return half;
    }

    public void Dispose()
    {
        ArrayPool<byte>.Shared.Return(_gray);
        if (_tones is not null) ArrayPool<byte>.Shared.Return(_tones);
        if (_plain is not null) ArrayPool<byte>.Shared.Return(_plain);
        (_tones, _plain) = (null, null);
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
        var tones = ArrayPool<byte>.Shared.Rent(Width * Height);
        // Every part of the picture has its own sums, so the parts can be read at the same time.
        int parts = Math.Clamp(Height / 64, 1, Environment.ProcessorCount);
        Parallel.For(0, parts, part => Compare(tones, Height * part / parts, Height * (part + 1) / parts));
        return tones;
    }

    /// <summary>The sums of the columns move down with the rows, and the sum of the square moves along the row.</summary>
    void Compare(byte[] tones, int from, int to)
    {
        int radius = Math.Clamp(Math.Min(Width, Height) / 10, 12, 60);
        var memory = ArrayPool<int>.Shared.Rent(Width);
        var columns = memory.AsSpan(0, Width);
        columns.Clear();
        for (int y = Math.Max(0, from - radius); y < Math.Min(Height, from + radius); y++) Add(columns, Row(y), 1);
        for (int y = from; y < to; y++)
        {
            if (y + radius < Height) Add(columns, Row(y + radius), 1);
            if (y - radius > 0 && y > from) Add(columns, Row(y - radius - 1), -1);
            int rows = Math.Min(Height, y + radius + 1) - Math.Max(0, y - radius), sum = 0;
            var row = Row(y);
            var tone = tones.AsSpan(y * Width, Width);
            foreach (int c in columns[..Math.Min(Width, radius)]) sum += c;
            for (int x = 0; x < row.Length; x++)
            {
                if (x + radius < columns.Length) sum += columns[x + radius];
                if (x > radius) sum -= columns[x - radius - 1];
                // Eight steps darker or lighter than the mean, without a division.
                int area = rows * (Math.Min(Width, x + radius + 1) - Math.Max(0, x - radius));
                tone[x] = (row[x] + 9) * area <= sum ? Dark : (row[x] - 8) * area > sum ? Light : Middle;
            }
        }
        ArrayPool<int>.Shared.Return(memory);
    }

    static void Add(Span<int> columns, ReadOnlySpan<byte> row, int sign)
    {
        for (int x = 0; x < columns.Length; x++) columns[x] += row[x] * sign;
    }

    /// <summary>Every pixel as <see cref="Dark"/> or <see cref="Light"/>, compared with the level that divides the whole picture best (Otsu).</summary>
    public ReadOnlySpan<byte> PlainTones => (_plain ??= Divide()).AsSpan(0, Width * Height);

    byte[] Divide()
    {
        var gray = _gray.AsSpan(0, Width * Height);
        Span<int> counts = stackalloc int[256];
        counts.Clear();
        foreach (byte g in gray) counts[g]++;
        long sum = 0, below = 0, count = 0;
        for (int i = 0; i < 256; i++) sum += (long)i * counts[i];
        double best = -1;
        int level = 128;
        for (int i = 0; i < 256; i++)
        {
            count += counts[i];
            if (count == 0 || count == gray.Length) continue;
            below += (long)i * counts[i];
            double difference = below / (double)count - (sum - below) / (double)(gray.Length - count), between = (double)count * (gray.Length - count) * difference * difference;
            if (between > best) (best, level) = (between, i);
        }
        var tones = ArrayPool<byte>.Shared.Rent(gray.Length);
        for (int i = 0; i < gray.Length; i++) tones[i] = gray[i] <= level ? Dark : Light;
        return tones;
    }
}
