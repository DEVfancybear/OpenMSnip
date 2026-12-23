using System.Buffers.Binary;
using System.Runtime.InteropServices;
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
    readonly Queue<Task<Frame>> _pending = new();
    // Used again for later frames. Only the thread that adds frames touches these two.
    readonly Stack<Frame> _idle = new();
    readonly Stack<uint[]> _canvases = new();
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

    /// <summary>An array for the pixels of the next frame, with any content. It may have carried an earlier frame.</summary>
    public uint[] Canvas() => _canvases.TryPop(out var canvas) ? canvas : new uint[_width * _height];

    /// <summary>Adds a frame that stays for a number of hundredths of a second. The encoder keeps the array and may hand it out again.</summary>
    public void Add(uint[] pixels, int hundredths)
    {
        var frame = _idle.TryPop(out var idle) ? idle : new Frame(_width, _height);
        var before = _previous;
        _previous = pixels;
        _pending.Enqueue(Task.Run(() => { frame.Encode(before, pixels, hundredths); return frame; }));
        while (_pending.Count > Environment.ProcessorCount) Write();
    }

    void Write()
    {
        var frame = _pending.Dequeue().GetAwaiter().GetResult();
        _output.Write(frame.Written);
        if (frame.Release() is { } canvas) _canvases.Push(canvas);
        _idle.Push(frame);
    }

    public void Finish()
    {
        while (_pending.Count > 0) Write();
        _output.WriteByte(0x3B);
        _output.Flush();
    }

    public void Dispose() { while (_pending.Count > 0) _pending.Dequeue().ContinueWith(_ => { }); }

    /// <summary>Compresses one frame at a time. Its tables serve many frames.</summary>
    sealed class Frame(int width, int height)
    {
        const int Colors = 255, Unchanged = 255;
        /// <summary>So many equal pixels side by side are an area. At most so many areas keep their exact color.</summary>
        const int AreaRun = 8, Areas = 96;

        /// <summary>The pixels that share their upper five bits of each channel.</summary>
        struct Bucket { public long R, G, B; public int Count; }

        /// <summary>A range of the used buckets that becomes one color.</summary>
        readonly record struct Box(int Start, int Length, int Axis, long Pixels);

        static readonly Comparison<int>[] s_byChannel = [(a, b) => Channel(a, 0).CompareTo(Channel(b, 0)), (a, b) => Channel(a, 1).CompareTo(Channel(b, 1)), (a, b) => Channel(a, 2).CompareTo(Channel(b, 2))];

        readonly MemoryStream _written = new();
        readonly byte[] _palette = new byte[768];
        readonly uint[] _codes = new uint[1 << 13];
        readonly Dictionary<uint, byte> _exact = new(Colors);
        byte[] _indexes = [];
        uint[]? _before;
        // Only pictures with many colors need these.
        Bucket[]? _buckets;
        int[]? _used;
        byte[]? _nearest;
        Dictionary<uint, int>? _areas;
        List<Box>? _boxes;
        PriorityQueue<int, double>? _next;

        public ReadOnlySpan<byte> Written => _written.GetBuffer().AsSpan(0, (int)_written.Length);

        /// <summary>The picture before this one, which nobody reads any more after this frame was written.</summary>
        public uint[]? Release() { var before = _before; _before = null; return before; }

        public void Encode(uint[]? before, uint[] pixels, int hundredths)
        {
            _before = before;
            var area = before is null ? new PixelRect(0, 0, width, height) : FrameSpool.Changed(before, pixels, width, height);
            if (area.Width == 0) area = new PixelRect(0, 0, 1, 1);
            int count = area.Width * area.Height;
            if (_indexes.Length < count) _indexes = new byte[Math.Min(width * height, Math.Max(count, _indexes.Length * 2))];
            var indexes = _indexes.AsSpan(0, count);
            Array.Clear(_palette);
            if (!Exact(before, pixels, area, indexes)) Reduce(before, pixels, area, indexes);

            _written.SetLength(0);
            // Graphic control: keep the picture, one transparent index for unchanged pixels, delay.
            _written.Write([0x21, 0xF9, 4, 0x05, (byte)hundredths, (byte)(hundredths >> 8), Unchanged, 0]);
            Span<byte> d = stackalloc byte[10];
            d[0] = 0x2C;
            BinaryPrimitives.WriteUInt16LittleEndian(d[1..], (ushort)area.X); BinaryPrimitives.WriteUInt16LittleEndian(d[3..], (ushort)area.Y);
            BinaryPrimitives.WriteUInt16LittleEndian(d[5..], (ushort)area.Width); BinaryPrimitives.WriteUInt16LittleEndian(d[7..], (ushort)area.Height);
            d[9] = 0x87;
            _written.Write(d);
            _written.Write(_palette);
            Lzw(_written, indexes, _codes);
        }

        /// <summary>Screens often have few colors; then the result is exact. False when there are too many.</summary>
        bool Exact(uint[]? before, uint[] pixels, PixelRect area, Span<byte> indexes)
        {
            _exact.Clear();
            // Neighbours mostly have the same color. No opaque pixel is 0.
            uint last = 0;
            byte index = 0;
            for (int y = 0, i = 0; y < area.Height; y++)
                for (int x = 0, at = (y + area.Y) * width + area.X; x < area.Width; x++, at++, i++)
                {
                    uint p = pixels[at] | 0xFF000000;
                    if (before is not null && (before[at] | 0xFF000000) == p) { indexes[i] = Unchanged; continue; }
                    if (p != last)
                    {
                        if (!_exact.TryGetValue(p, out index))
                        {
                            if (_exact.Count == Colors) return false;
                            _exact[p] = index = (byte)_exact.Count;
                        }
                        last = p;
                    }
                    indexes[i] = index;
                }
            foreach (var (c, i) in _exact) SetColor(i, c >> 16, c >> 8, c);
            return true;
        }

        void SetColor(int index, long r, long g, long b) => (_palette[index * 3], _palette[index * 3 + 1], _palette[index * 3 + 2]) = ((byte)r, (byte)g, (byte)b);

        static int BucketOf(uint p) => (int)((p >> 9 & 0x7C00) | (p >> 6 & 0x3E0) | (p >> 3 & 0x1F));
        static int Channel(int bucket, int axis) => bucket >> (10 - axis * 5) & 31;

        /// <summary>
        /// Gives the colors of backgrounds and other areas an entry of their own. A frame replaces only what changed, so a
        /// background that is a little different in each frame would show where windows and menus were before.
        /// </summary>
        int KeepAreas(uint[]? before, uint[] pixels, PixelRect area)
        {
            _areas ??= [];
            _areas.Clear();
            _exact.Clear();
            int changed = 0;
            for (int y = area.Y; y < area.Y + area.Height; y++)
                for (int at = y * width + area.X, end = at + area.Width; at < end;)
                {
                    uint p = pixels[at] | 0xFF000000;
                    int from = at;
                    while (at < end && (pixels[at] | 0xFF000000) == p && (before is null || (before[at] | 0xFF000000) != p)) at++;
                    if (at == from) { at++; continue; }
                    changed += at - from;
                    if (at - from >= AreaRun) CollectionsMarshal.GetValueRefOrAddDefault(_areas, p, out _) += at - from;
                }
            int least = Math.Max(AreaRun * 4, changed / 4096);
            foreach (var (color, _) in _areas.Where(a => a.Value >= least).OrderByDescending(a => a.Value).Take(Areas))
            {
                SetColor(_exact.Count, color >> 16, color >> 8, color);
                _exact[color] = (byte)_exact.Count;
            }
            return _exact.Count;
        }

        /// <summary>Finds the colors that fit best (median cut) and takes the nearest one for each pixel.</summary>
        void Reduce(uint[]? before, uint[] pixels, PixelRect area, Span<byte> indexes)
        {
            _buckets ??= new Bucket[1 << 15]; _used ??= new int[1 << 15]; _nearest ??= new byte[1 << 15]; _boxes ??= new(Colors); _next ??= new(Colors);
            int kept = KeepAreas(before, pixels, area);
            Array.Clear(_buckets);
            // Neighbours mostly have the same color. No opaque pixel is 0.
            uint last = 0;
            bool isKept = false;
            for (int y = area.Y; y < area.Y + area.Height; y++)
                for (int at = y * width + area.X, end = at + area.Width; at < end; at++)
                {
                    uint p = pixels[at] | 0xFF000000;
                    if (before is not null && (before[at] | 0xFF000000) == p) continue;
                    if (p != last) (last, isKept) = (p, _exact.ContainsKey(p));
                    if (isKept) continue;
                    ref var bucket = ref _buckets[BucketOf(p)];
                    bucket.Count++; bucket.R += p >> 16 & 255; bucket.G += p >> 8 & 255; bucket.B += p & 255;
                }
            int count = 0;
            for (int b = 0; b < _buckets.Length; b++) if (_buckets[b].Count > 0) _used[count++] = b;
            var used = _used.AsSpan(0, count);
            Cut(used, _buckets, _boxes, _next, Colors - kept);
            for (int k = 0; k < _boxes.Count; k++)
            {
                long r = 0, g = 0, b = 0;
                foreach (int c in used.Slice(_boxes[k].Start, _boxes[k].Length)) { r += _buckets[c].R; g += _buckets[c].G; b += _buckets[c].B; }
                SetColor(kept + k, r / _boxes[k].Pixels, g / _boxes[k].Pixels, b / _boxes[k].Pixels);
            }
            // The nearest entry is often in a neighbouring box.
            var colors = _palette.AsSpan(0, (kept + _boxes.Count) * 3);
            foreach (int c in used)
            {
                ref readonly var bucket = ref _buckets[c];
                int r = (int)(bucket.R / bucket.Count), g = (int)(bucket.G / bucket.Count), b = (int)(bucket.B / bucket.Count), best = int.MaxValue;
                for (int k = 0; k < colors.Length; k += 3)
                {
                    int dr = colors[k] - r, dg = colors[k + 1] - g, db = colors[k + 2] - b, distance = dr * dr * 3 + dg * dg * 6 + db * db;
                    if (distance < best) (best, _nearest[c]) = (distance, (byte)(k / 3));
                }
            }
            last = 0;
            byte index = 0;
            for (int y = 0, i = 0; y < area.Height; y++)
                for (int x = 0, at = (y + area.Y) * width + area.X; x < area.Width; x++, at++, i++)
                {
                    uint p = pixels[at] | 0xFF000000;
                    if (before is not null && (before[at] | 0xFF000000) == p) { indexes[i] = Unchanged; continue; }
                    if (p != last) { last = p; if (!_exact.TryGetValue(p, out index)) index = _nearest[BucketOf(p)]; }
                    indexes[i] = index;
                }
        }

        /// <summary>Splits the box with the widest range and the most pixels until there are as many as colors.</summary>
        static void Cut(Span<int> used, Bucket[] buckets, List<Box> boxes, PriorityQueue<int, double> next, int colors)
        {
            boxes.Clear();
            next.Clear();
            if (used.IsEmpty) return;
            Measure(used, 0, used.Length, 0);
            while (boxes.Count < colors && next.TryDequeue(out int at, out _))
            {
                var box = boxes[at];
                var list = used.Slice(box.Start, box.Length);
                list.Sort(s_byChannel[box.Axis]);
                long half = 0;
                int cut = 0;
                while (cut < list.Length - 1 && (half += buckets[list[cut]].Count) < box.Pixels / 2) cut++;
                cut = Math.Clamp(cut, 1, list.Length - 1);
                Measure(used, box.Start, cut, at);
                Measure(used, box.Start + cut, box.Length - cut, boxes.Count);
            }

            void Measure(ReadOnlySpan<int> used, int start, int length, int at)
            {
                Span<int> least = [31, 31, 31], most = [0, 0, 0];
                long pixels = 0;
                foreach (int c in used.Slice(start, length))
                {
                    pixels += buckets[c].Count;
                    for (int a = 0; a < 3; a++) { int v = Channel(c, a); least[a] = Math.Min(least[a], v); most[a] = Math.Max(most[a], v); }
                }
                int axis = 0;
                for (int a = 1; a < 3; a++) if (most[a] - least[a] > most[axis] - least[axis]) axis = a;
                var box = new Box(start, length, axis, pixels);
                if (at == boxes.Count) boxes.Add(box); else boxes[at] = box;
                if (length > 1) next.Enqueue(at, -(most[axis] - least[axis]) * Math.Sqrt(pixels));
            }
        }

        /// <summary>GIF's variable-width LZW with 8-bit symbols, in blocks of at most 255 bytes.</summary>
        static void Lzw(Stream output, ReadOnlySpan<byte> data, uint[] codes)
        {
            // A slot holds the prefix (12 bits), the symbol (8) and their code (12). No entry has all bits set, because 4095 is the last code.
            const uint free = uint.MaxValue;
            const int clear = 256, end = 257;
            output.WriteByte(8);
            Span<byte> block = stackalloc byte[256];
            int filled = 0, bits = 0, held = 0, width = 9, next = 258;
            Array.Fill(codes, free);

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
            foreach (byte symbol in data[1..])
            {
                uint key = (uint)(prefix << 8 | symbol), slot = key * 0x9E3779B1u >> 19;
                while (codes[slot] != free && codes[slot] >> 12 != key) slot = slot + 1 & 0x1FFF;
                if (codes[slot] != free) { prefix = (int)(codes[slot] & 0xFFF); continue; }
                Emit(prefix, block);
                if (next < 4096)
                {
                    codes[slot] = key << 12 | (uint)next;
                    if (next == 1 << width && width < 12) width++;
                    next++;
                }
                else { Emit(clear, block); Array.Fill(codes, free); (width, next) = (9, 258); }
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
}
