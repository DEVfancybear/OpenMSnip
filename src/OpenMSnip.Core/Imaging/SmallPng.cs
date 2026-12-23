using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>
/// Reads a PNG file as a small picture. Each row goes into the small picture as soon as it is unpacked, so the whole one is never
/// in memory: for a screenshot of a full screen that would be 8 MB, and as much again for its unpacked rows.
/// </summary>
public static class SmallPng
{
    /// <param name="longest">The longer side of the small picture.</param>
    /// <returns>Null when the file has to be read in the usual way: small pictures, rare kinds of PNG, other formats and damaged files.</returns>
    public static (Bitmap Picture, PixelSize Whole)? Read(string path, int longest)
    {
        Bitmap? result = null;
        try
        {
            using var file = PngReader.Open(path);
            using var rows = PngRows.Open(file);
            if (rows is null || Math.Max(rows.Size.Width, rows.Size.Height) is var side && side <= longest) return null;
            float scale = (float)longest / side;
            result = new Bitmap(new PixelSize(Math.Max(1, (int)(rows.Size.Width * scale)), Math.Max(1, (int)(rows.Size.Height * scale))), PixelFormat.Bgra8888);
            Fill(result, rows);
            return (result, rows.Size);
        }
        catch (Exception e) when (PngReader.IsUnreadable(e)) { result?.Dispose(); return null; }
    }

    /// <summary>The same picture as <see cref="Reduction.Reduce(Bitmap, int, int)"/> makes, but first across and then down, because only one row is there at a time.</summary>
    static void Fill(Bitmap result, PngRows rows)
    {
        var whole = rows.Size;
        int width = result.Width, height = result.Height;
        var across = new Reduction.Kernel(whole.Width, width, (float)width / whole.Width);
        var down = new Reduction.Kernel(whole.Height, height, (float)height / whole.Height);
        // So many rows of the result take something from the same row of the file. They take turns in this memory.
        int open = 1, taps = down.Weights(0).Length;
        for (int y = 0; y < height; y++) while (y + open < height && down.Start(y + open) < down.Start(y) + taps) open++;
        var sums = new Vector4[open * width];
        Vector4[] wide = new Vector4[whole.Width], thin = new Vector4[width];

        for (int r = 0, first = 0; first < height; r++)
        {
            Widen(rows.Next(), wide, rows.Channels);
            for (int x = 0; x < thin.Length; x++)
            {
                var weights = across.Weights(x);
                var covered = wide.AsSpan(across.Start(x), weights.Length);
                var sum = Vector4.Zero;
                for (int i = 0; i < covered.Length; i++) sum += covered[i] * weights[i];
                thin[x] = sum;
            }
            for (int y = first; y < height && down.Start(y) <= r; y++)
            {
                float weight = down.Weights(y)[r - down.Start(y)];
                var line = sums.AsSpan(y % open * width, width);
                for (int x = 0; x < line.Length; x++) line[x] += thin[x] * weight;
            }
            for (; first < height && down.Start(first) + taps - 1 <= r; first++)
            {
                var line = sums.AsSpan(first % open * width, width);
                var target = MemoryMarshal.Cast<byte, uint>(result.GetRow(first))[..width];
                for (int x = 0; x < target.Length; x++)
                {
                    var p = Vector4.Clamp(line[x] + new Vector4(0.5f), Vector4.Zero, new Vector4(255));
                    // The colors are multiplied with the opacity, so none of them can be larger. The kernel overshoots at edges.
                    p = Vector4.Min(p, new Vector4(p.W));
                    target[x] = (uint)p.W << 24 | (uint)p.X << 16 | (uint)p.Y << 8 | (uint)p.Z;
                }
                line.Clear();
            }
        }
    }

    /// <summary>Red, green, blue and opacity as numbers. The colors are multiplied with the opacity, as in all bitmaps.</summary>
    static void Widen(ReadOnlySpan<byte> row, Span<Vector4> wide, int channels)
    {
        if (channels == 3) { for (int x = 0, i = 0; x < wide.Length; x++, i += 3) wide[x] = new Vector4(row[i], row[i + 1], row[i + 2], 255); return; }
        for (int x = 0, i = 0; x < wide.Length; x++, i += 4)
        {
            float opacity = row[i + 3];
            wide[x] = opacity == 255 ? new Vector4(row[i], row[i + 1], row[i + 2], 255) : new Vector4(new Vector3(row[i], row[i + 1], row[i + 2]) * (opacity / 255), opacity);
        }
    }
}
