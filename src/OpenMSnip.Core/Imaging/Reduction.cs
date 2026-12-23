using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Makes pictures smaller so that text in them stays sharp.</summary>
public static class Reduction
{
    /// <summary>A smaller copy in the format of the source.</summary>
    public static Bitmap Reduce(this Bitmap b, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, b.Width);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, b.Height);
        return Reduce(b, new Kernel(b.Width, width, (float)width / b.Width), new Kernel(b.Height, height, (float)height / b.Height), width, height);
    }

    /// <summary>A part of the copy at a scale, for a view into a large picture. The part is in pixels of the copy.</summary>
    public static Bitmap Reduce(this Bitmap b, float scale, PixelRect part) =>
        Reduce(b, new Kernel(b.Width, part.Width, scale, part.X), new Kernel(b.Height, part.Height, scale, part.Y), part.Width, part.Height);

    static Bitmap Reduce(Bitmap b, Kernel across, Kernel down, int width, int height)
    {
        var result = new Bitmap(new PixelSize(width, height), b.Format);
        Parallel.For(0, height, () => new float[b.Width * 4], (y, _, line) =>
        {
            Array.Clear(line);
            var rows = down.Weights(y);
            for (int j = 0; j < rows.Length; j++) AddRow(b.GetRow(down.Start(y) + j)[..line.Length], rows[j], line);
            var target = MemoryMarshal.Cast<byte, uint>(result.GetRow(y))[..width];
            for (int x = 0; x < target.Length; x++)
            {
                var p = Pixel(line, across, x);
                // The colors are multiplied with the opacity, so none of them can be larger. The kernel overshoots at edges.
                p = Vector4.Min(p, new Vector4(p.W));
                target[x] = (uint)p.W << 24 | (uint)p.Z << 16 | (uint)p.Y << 8 | (uint)p.X;
            }
            return line;
        }, static _ => { });
        return result;
    }

    /// <summary>Adds a row of bytes with a weight.</summary>
    internal static void AddRow(ReadOnlySpan<byte> row, float weight, Span<float> line)
    {
        int i = 0, n = Vector<float>.Count;
        for (; i <= row.Length - Vector<byte>.Count; i += Vector<byte>.Count)
        {
            Vector.Widen(new Vector<byte>(row[i..]), out var low, out var high);
            Vector.Widen(low, out var a, out var b);
            Vector.Widen(high, out var c, out var d);
            Add(a, weight, line[i..]); Add(b, weight, line[(i + n)..]); Add(c, weight, line[(i + n * 2)..]); Add(d, weight, line[(i + n * 3)..]);
        }
        for (; i < row.Length; i++) line[i] += row[i] * weight;

        static void Add(Vector<uint> values, float weight, Span<float> line) => (new Vector<float>(line) + Vector.ConvertToSingle(Vector.AsVectorInt32(values)) * weight).CopyTo(line);
    }

    /// <summary>One pixel of the result out of the added rows, with four channels between 0 and 255 that only have to be cut off.</summary>
    internal static Vector4 Pixel(ReadOnlySpan<float> line, Kernel across, int x)
    {
        var sum = Vector4.Zero;
        var weights = across.Weights(x);
        var covered = MemoryMarshal.Cast<float, Vector4>(line).Slice(across.Start(x), weights.Length);
        for (int i = 0; i < covered.Length; i++) sum += covered[i] * weights[i];
        return Vector4.Clamp(sum + new Vector4(0.5f), Vector4.Zero, new Vector4(255));
    }

    /// <summary>
    /// How much each source pixel counts for a pixel of a smaller picture (Catmull-Rom). An average of the covered pixels would
    /// make small text soft, and uneven when the sizes do not divide.
    /// </summary>
    internal sealed class Kernel
    {
        readonly int _taps;
        readonly int[] _starts;
        readonly float[] _weights;

        /// <param name="first">The first pixel that is wanted, when the result is only a part of the smaller picture.</param>
        public Kernel(int from, int to, float scale, int first = 0)
        {
            _taps = Math.Min(from, (int)MathF.Ceiling(4 / scale) + 1);
            (_starts, _weights) = (new int[to], new float[to * _taps]);
            for (int i = 0; i < to; i++)
            {
                float center = (first + i + 0.5f) / scale - 0.5f, sum = 0;
                int start = _starts[i] = Math.Clamp((int)MathF.Ceiling(center - 2 / scale), 0, from - _taps);
                var weights = _weights.AsSpan(i * _taps, _taps);
                for (int k = 0; k < _taps; k++) sum += weights[k] = Cubic(MathF.Abs(start + k - center) * scale);
                // One color stays exactly the same color.
                foreach (ref float w in weights) w /= sum;
            }
        }

        public int Start(int i) => _starts[i];
        public ReadOnlySpan<float> Weights(int i) => _weights.AsSpan(i * _taps, _taps);

        static float Cubic(float x) => x < 1 ? (1.5f * x - 2.5f) * x * x + 1 : x < 2 ? ((-0.5f * x + 2.5f) * x - 4) * x + 2 : 0;
    }
}
