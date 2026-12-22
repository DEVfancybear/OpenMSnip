using System.Collections.Immutable;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Which parts of a recording are exported, how fast they play, how large they are and what is cropped away.</summary>
public sealed record ClipPlan(ImmutableArray<ClipPart> Parts, double Speed, int Fps, float Scale = 1, Rect? Crop = null)
{
    /// <summary>A GIF of a minute already has hundreds of frames; longer ones do not open in many programs.</summary>
    public const int LongestGif = 60_000;

    public ClipPlan(long start, long end, double speed, int fps, float scale = 1) : this([new ClipPart(start, end)], speed, fps, scale) { }

    /// <summary>Kept time of the recording, before the speed.</summary>
    public long Kept => Parts.Sum(p => Math.Max(0, p.Length));
    public double Milliseconds => Kept / Speed;
    public int FrameCount => Math.Max(1, (int)Math.Round(Milliseconds * Fps / 1000));

    /// <summary>Recording time shown by an output frame.</summary>
    public long SourceTime(int frame)
    {
        long left = (long)(frame * 1000.0 / Fps * Speed);
        foreach (var p in Parts)
        {
            if (left < p.Length) return p.Start + left;
            left -= p.Length;
        }
        return Parts[^1].End;
    }

    /// <summary>The scale that keeps the longer side within a limit. No limit is 0.</summary>
    public static float ScaleFor(PixelRect region, int limit) => limit <= 0 ? 1 : Math.Min(1, limit / (float)Math.Max(region.Width, region.Height));

    /// <summary>The cropped part in pixels of the recording. Video needs even numbers.</summary>
    public static PixelRect Region(Rect? crop, int width, int height, bool even)
    {
        if (crop is not { } c) return new PixelRect(0, 0, width, height);
        int step = even ? 2 : 1;
        int w = Math.Clamp((int)MathF.Round(c.Width * width) / step * step, Math.Min(16, width), width), h = Math.Clamp((int)MathF.Round(c.Height * height) / step * step, Math.Min(16, height), height);
        return new PixelRect(Math.Clamp((int)MathF.Round(c.X * width), 0, width - w), Math.Clamp((int)MathF.Round(c.Y * height), 0, height - h), w, h);
    }

    public PixelSize Size(int width, int height, bool even)
    {
        var region = Region(Crop, width, height, even);
        int w = Math.Max(1, (int)MathF.Round(region.Width * Scale)), h = Math.Max(1, (int)MathF.Round(region.Height * Scale));
        return even ? new PixelSize(Math.Max(64, w & ~1), Math.Max(64, h & ~1)) : new PixelSize(w, h);
    }

    /// <summary>One frame of the recording as it is exported.</summary>
    public uint[] Picture(uint[] source, int width, int height, bool even)
    {
        var region = Region(Crop, width, height, even);
        if (region.Width != width || region.Height != height) source = VideoFrames.Crop(source, width, region);
        return VideoFrames.Scale(source, region.Width, region.Height, Size(width, height, even), Scale);
    }

    /// <summary>Spool frames with their delay in hundredths of a second. Equal neighbours become one long frame.</summary>
    public List<(int Index, int Hundredths)> GifFrames(FrameSpool spool)
    {
        var frames = new List<(int Index, double Until)>();
        for (int i = 0; i < FrameCount; i++)
        {
            int index = spool.IndexAt(SourceTime(i));
            double until = Math.Min(Milliseconds, (i + 1) * 1000.0 / Fps);
            if (frames.Count > 0 && frames[^1].Index == index) frames[^1] = (index, until); else frames.Add((index, until));
        }
        var result = new List<(int, int)>();
        int at = 0;
        foreach (var (index, until) in frames)
        {
            // Viewers slow delays below 2/100 s down, so they are never written.
            int end = Math.Max(at + 2, (int)Math.Round(until / 10));
            for (int left = end - at; left > 0; left -= 60_000) result.Add((index, Math.Min(left, 60_000)));
            at = end;
        }
        return result;
    }
}

public static class VideoFrames
{
    public static uint[] Crop(uint[] source, int width, PixelRect region)
    {
        var result = new uint[region.Width * region.Height];
        for (int y = 0; y < region.Height; y++) source.AsSpan((region.Y + y) * width + region.X, region.Width).CopyTo(result.AsSpan(y * region.Width));
        return result;
    }

    /// <summary>Scales opaque BGRA pixels; the same size is a plain copy, a larger target gets a black border.</summary>
    public static uint[] Scale(uint[] source, int width, int height, PixelSize size, float scale)
    {
        if (size.Width == width && size.Height == height) return [.. source];
        var result = new uint[size.Width * size.Height];
        Array.Fill(result, 0xFF000000);
        if (scale == 1)
        {
            for (int y = 0; y < Math.Min(height, size.Height); y++) source.AsSpan(y * width, Math.Min(width, size.Width)).CopyTo(result.AsSpan(y * size.Width));
            return result;
        }
        // Average of the covered source pixels, which keeps small text readable.
        Parallel.For(0, Math.Min(size.Height, Math.Max(1, (int)MathF.Round(height * scale))), y =>
        {
            int y0 = Math.Min(height - 1, (int)(y / scale)), y1 = Math.Clamp((int)MathF.Ceiling((y + 1) / scale), y0 + 1, height);
            for (int x = 0; x < Math.Min(size.Width, Math.Max(1, (int)MathF.Round(width * scale))); x++)
            {
                int x0 = Math.Min(width - 1, (int)(x / scale)), x1 = Math.Clamp((int)MathF.Ceiling((x + 1) / scale), x0 + 1, width), n = (x1 - x0) * (y1 - y0);
                uint r = 0, g = 0, b = 0;
                for (int j = y0; j < y1; j++) for (int i = x0; i < x1; i++) { uint p = source[j * width + i]; r += p >> 16 & 255; g += p >> 8 & 255; b += p & 255; }
                result[y * size.Width + x] = 0xFF000000 | r / (uint)n << 16 | g / (uint)n << 8 | b / (uint)n;
            }
        });
        return result;
    }

    /// <summary>BGRA to NV12 with BT.709 limited range. Width and height are even.</summary>
    public static byte[] ToNv12(uint[] p, int width, int height)
    {
        var result = new byte[width * height * 3 / 2];
        Parallel.For(0, height / 2, half =>
        {
            for (int k = 0; k < 2; k++)
            {
                int y = half * 2 + k;
                for (int x = 0; x < width; x++)
                {
                    uint c = p[y * width + x];
                    result[y * width + x] = (byte)(16 + ((int)(c >> 16 & 255) * 11966 + (int)(c >> 8 & 255) * 40254 + (int)(c & 255) * 4064 + 32768 >> 16));
                }
            }
            int uv = width * height + half * width;
            for (int x = 0; x < width; x += 2)
            {
                uint a = p[half * 2 * width + x], b = p[half * 2 * width + x + 1], c = p[(half * 2 + 1) * width + x], d = p[(half * 2 + 1) * width + x + 1];
                int R = (int)((a >> 16 & 255) + (b >> 16 & 255) + (c >> 16 & 255) + (d >> 16 & 255)), G = (int)((a >> 8 & 255) + (b >> 8 & 255) + (c >> 8 & 255) + (d >> 8 & 255)), B = (int)((a & 255) + (b & 255) + (c & 255) + (d & 255));
                result[uv + x] = (byte)(128 + (-6596 * R - 22189 * G + 28784 * B + 131072 >> 18));
                result[uv + x + 1] = (byte)(128 + (28784 * R - 26145 * G - 2639 * B + 131072 >> 18));
            }
        });
        return result;
    }

    public static Bitmap ToBitmap(uint[] pixels, int width, int height)
    {
        var b = new Bitmap(new PixelSize(width, height), PixelFormat.Bgra8888);
        for (int y = 0; y < height; y++) pixels.AsSpan(y * width, width).CopyTo(MemoryMarshal.Cast<byte, uint>(b.GetRow(y)));
        return b;
    }
}
