using System.Buffers.Binary;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>
/// Animated GIF writer for screen content: every frame has its own palette and stores only what changed.
/// Frames are compressed in parallel and written in order.
/// </summary>
public sealed class GifEncoder : IDisposable
{
    readonly Stream _output;
    readonly int _width, _height;
    readonly Queue<Task<byte[]>> _pending = new();
    uint[]? _previous;

    public GifEncoder(Stream output, int width, int height, bool loop = true)
    {
        (_output, _width, _height) = (output, width, height);
        Span<byte> head = stackalloc byte[13];
        "GIF89a"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt16LittleEndian(head[6..], (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(head[8..], (ushort)height);
        output.Write(head);
        if (loop) output.Write([0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0]);
    }

    /// <summary>Adds a frame that stays for a number of hundredths of a second. The pixels are kept, not copied.</summary>
    public void Add(uint[] pixels, int hundredths)
    {
        var before = _previous;
        _previous = pixels;
        _pending.Enqueue(Task.Run(() => Encode(before, pixels, hundredths)));
        while (_pending.Count > Environment.ProcessorCount) Write();
    }

    void Write() => _output.Write(_pending.Dequeue().GetAwaiter().GetResult());

    public void Finish()
    {
        while (_pending.Count > 0) Write();
        _output.WriteByte(0x3B);
        _output.Flush();
    }

    public void Dispose() { while (_pending.Count > 0) _pending.Dequeue().ContinueWith(_ => { }); }

    byte[] Encode(uint[]? before, uint[] pixels, int hundredths)
    {
        var area = before is null ? new PixelRect(0, 0, _width, _height) : FrameSpool.Changed(before, pixels, _width, _height);
        if (area.Width == 0) area = new PixelRect(0, 0, 1, 1);
        var (palette, indexes) = Quantize(before, pixels, area);
        var result = new MemoryStream();
        // Graphic control: keep the picture, one transparent index for unchanged pixels, delay.
        result.Write([0x21, 0xF9, 4, 0x05, (byte)hundredths, (byte)(hundredths >> 8), 255, 0]);
        Span<byte> d = stackalloc byte[10];
        d[0] = 0x2C;
        BinaryPrimitives.WriteUInt16LittleEndian(d[1..], (ushort)area.X); BinaryPrimitives.WriteUInt16LittleEndian(d[3..], (ushort)area.Y);
        BinaryPrimitives.WriteUInt16LittleEndian(d[5..], (ushort)area.Width); BinaryPrimitives.WriteUInt16LittleEndian(d[7..], (ushort)area.Height);
        d[9] = 0x87;
        result.Write(d);
        result.Write(palette);
        Lzw(result, indexes);
        return result.ToArray();
    }

    static int Bucket(uint p) => (int)((p >> 9 & 0x7C00) | (p >> 6 & 0x3E0) | (p >> 3 & 0x1F));

    (byte[] Palette, byte[] Indexes) Quantize(uint[]? before, uint[] pixels, PixelRect area)
    {
        var indexes = new byte[area.Width * area.Height];
        var palette = new byte[768];
        // Screens often have few colors; then the result is exact.
        var exact = new Dictionary<uint, byte>();
        bool few = true;
        for (int y = 0, i = 0; y < area.Height && few; y++)
            for (int x = 0, at = (y + area.Y) * _width + area.X; x < area.Width; x++, at++, i++)
            {
                uint p = pixels[at] | 0xFF000000;
                if (before is not null && (before[at] | 0xFF000000) == p) { indexes[i] = 255; continue; }
                if (!exact.TryGetValue(p, out byte index))
                {
                    if (exact.Count == 255) { few = false; break; }
                    exact[p] = index = (byte)exact.Count;
                }
                indexes[i] = index;
            }
        if (few)
        {
            foreach (var (c, i) in exact) { palette[i * 3] = (byte)(c >> 16); palette[i * 3 + 1] = (byte)(c >> 8); palette[i * 3 + 2] = (byte)c; }
            return (palette, indexes);
        }

        var count = new int[32768];
        var (sumR, sumG, sumB) = (new long[32768], new long[32768], new long[32768]);
        for (int y = area.Y; y < area.Y + area.Height; y++)
            for (int at = y * _width + area.X, end = at + area.Width; at < end; at++)
            {
                uint p = pixels[at];
                if (before is not null && ((before[at] ^ p) & 0xFFFFFF) == 0) continue;
                int b = Bucket(p);
                count[b]++; sumR[b] += p >> 16 & 255; sumG[b] += p >> 8 & 255; sumB[b] += p & 255;
            }
        var used = new List<int>();
        for (int b = 0; b < count.Length; b++) if (count[b] > 0) used.Add(b);
        var boxes = MedianCut(used, count, 255);
        var lookup = new byte[32768];
        for (int k = 0; k < boxes.Count; k++)
        {
            long n = 0, r = 0, g = 0, b = 0;
            foreach (int c in boxes[k]) { n += count[c]; r += sumR[c]; g += sumG[c]; b += sumB[c]; }
            palette[k * 3] = (byte)(r / n); palette[k * 3 + 1] = (byte)(g / n); palette[k * 3 + 2] = (byte)(b / n);
        }
        // The nearest entry is often in a neighbouring box.
        foreach (int c in used)
        {
            int r = (int)(sumR[c] / count[c]), g = (int)(sumG[c] / count[c]), b = (int)(sumB[c] / count[c]), best = int.MaxValue;
            for (int k = 0; k < boxes.Count; k++)
            {
                int dr = palette[k * 3] - r, dg = palette[k * 3 + 1] - g, db = palette[k * 3 + 2] - b, distance = dr * dr * 3 + dg * dg * 6 + db * db;
                if (distance < best) (best, lookup[c]) = (distance, (byte)k);
            }
        }
        for (int y = 0, i = 0; y < area.Height; y++)
            for (int x = 0, at = (y + area.Y) * _width + area.X; x < area.Width; x++, at++, i++)
                indexes[i] = before is not null && ((before[at] ^ pixels[at]) & 0xFFFFFF) == 0 ? (byte)255 : lookup[Bucket(pixels[at])];
        return (palette, indexes);
    }

    static List<List<int>> MedianCut(List<int> colors, int[] count, int limit)
    {
        static int Channel(int c, int axis) => c >> (10 - axis * 5) & 31;
        var boxes = new List<List<int>> { colors };
        var priority = new PriorityQueue<int, double>();
        void Queue(int box)
        {
            var list = boxes[box];
            if (list.Count < 2) return;
            int span = Enumerable.Range(0, 3).Max(a => list.Max(c => Channel(c, a)) - list.Min(c => Channel(c, a)));
            priority.Enqueue(box, -span * Math.Sqrt(list.Sum(c => (double)count[c])));
        }
        Queue(0);
        while (boxes.Count < limit && priority.TryDequeue(out int box, out _))
        {
            var list = boxes[box];
            int axis = Enumerable.Range(0, 3).MaxBy(a => list.Max(c => Channel(c, a)) - list.Min(c => Channel(c, a)));
            list.Sort((a, b) => Channel(a, axis).CompareTo(Channel(b, axis)));
            long total = list.Sum(c => (long)count[c]), half = 0;
            int cut = 0;
            while (cut < list.Count - 1 && (half += count[list[cut]]) < total / 2) cut++;
            cut = Math.Clamp(cut, 1, list.Count - 1);
            boxes[box] = list[..cut];
            boxes.Add(list[cut..]);
            Queue(box);
            Queue(boxes.Count - 1);
        }
        return boxes;
    }

    /// <summary>GIF's variable-width LZW with 8-bit symbols, in blocks of at most 255 bytes.</summary>
    static void Lzw(Stream output, byte[] data)
    {
        const int clear = 256, end = 257;
        output.WriteByte(8);
        Span<byte> block = stackalloc byte[256];
        int filled = 0, bits = 0, held = 0, width = 9, next = 258;
        var table = new int[1 << 13];
        var keys = new int[1 << 13];
        Array.Fill(keys, -1);

        void Emit(int code, Span<byte> block)
        {
            held |= code << bits;
            bits += width;
            while (bits >= 8)
            {
                block[++filled] = (byte)held;
                held >>= 8; bits -= 8;
                if (filled == 255) { block[0] = 255; output.Write(block); filled = 0; }
            }
        }

        Emit(clear, block);
        int prefix = data[0];
        for (int i = 1; i < data.Length; i++)
        {
            int symbol = data[i], key = prefix << 8 | symbol, slot = (int)((uint)key * 0x9E3779B1u >> 19);
            while (keys[slot] != -1 && keys[slot] != key) slot = slot + 1 & 0x1FFF;
            if (keys[slot] == key) { prefix = table[slot]; continue; }
            Emit(prefix, block);
            if (next < 4096)
            {
                (keys[slot], table[slot]) = (key, next);
                if (next == 1 << width && width < 12) width++;
                next++;
            }
            else { Emit(clear, block); Array.Fill(keys, -1); (width, next) = (9, 258); }
            prefix = symbol;
        }
        Emit(prefix, block);
        if (next == 1 << width && width < 12) width++;
        Emit(end, block);
        if (bits > 0) block[++filled] = (byte)held;
        if (filled > 0) { block[0] = (byte)filled; output.Write(block[..(filled + 1)]); }
        output.WriteByte(0);
    }
}
