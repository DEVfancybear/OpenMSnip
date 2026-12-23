using System.Buffers;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>
/// Lossless frames of a recording in a temporary file. Only the changed rectangle of a frame is stored, so a
/// still screen costs nothing and the user can trim and export in any format afterwards. The file describes itself, so
/// that a recording can be opened again after the program ended unexpectedly.
/// </summary>
public sealed class FrameSpool : IDisposable
{
    const int Bands = 8, KeyInterval = 90, HeaderSize = 64, SettledAt = 32;
    const ulong Magic = 0x31434552_50494E53; // "SNIPREC1"
    const long StillInterval = 1000;

    readonly record struct Entry(long Time, long Offset, PixelRect Area, bool Key, int Bands, BandSizes Sizes);

    /// <summary>Kept inside of the entry: an hour of video has a hundred thousand of them.</summary>
    [InlineArray(Bands)]
    struct BandSizes { int _first; }

    /// <summary>Start of the file. "Settled" recordings were saved or thrown away and are not offered again.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public ulong Magic; public int Width, Height; public float Scale; public int Reserved; public long Started; public int Settled; }

    /// <summary>Before the bands of each frame. Without bands it only says that nothing changed until this time.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Record { public long Time; public int X, Y, Width, Height, Key, Bands; }

    readonly FileStream _file;
    readonly List<Entry> _entries = [];
    readonly Lock _lock = new();
    readonly uint[] _last, _view;
    readonly Band[] _bands = [.. Enumerable.Range(0, Bands).Select(_ => new Band())];
    byte[] _packed = [];
    int _viewIndex = -1, _sinceKey;
    long _end, _told;

    public int Width { get; }
    public int Height { get; }
    /// <summary>Scale of the display it was recorded on.</summary>
    public float Scale { get; }
    public DateTime Started { get; }
    public string FilePath => _file.Name;
    /// <summary>Bytes on the disk.</summary>
    public long Bytes => _end;
    public int Count { get { lock (_lock) return _entries.Count; } }
    /// <summary>Recorded time without pauses, in milliseconds.</summary>
    public long Duration { get; private set; }

    /// <summary>Where recordings live until they are exported. Tests use a folder of their own.</summary>
    public static string Folder { get; set; } = Path.Combine(Path.GetTempPath(), "OpenMSnip");

    public FrameSpool(int width, int height, float scale = 1)
    {
        (Width, Height, Scale, Started) = (width, height, scale, DateTime.Now);
        Directory.CreateDirectory(Folder);
        _file = new FileStream(Path.Combine(Folder, $"recording-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16);
        var header = new byte[HeaderSize];
        MemoryMarshal.Write(header, new Header { Magic = Magic, Width = width, Height = height, Scale = scale, Started = Started.Ticks });
        _file.Write(header);
        _file.Flush();
        _end = HeaderSize;
        _last = new uint[width * height];
        _view = new uint[width * height];
    }

    /// <summary>Opens the file of an earlier run. A frame that was not written completely ends the recording.</summary>
    FrameSpool(FileStream file, Header header)
    {
        (_file, Width, Height, Scale, Started) = (file, header.Width, header.Height, header.Scale, new DateTime(header.Started));
        _last = [];
        _view = new uint[Width * Height];
        long at = HeaderSize, length = file.Length;
        Span<byte> head = stackalloc byte[Unsafe.SizeOf<Record>()];
        while (at + head.Length <= length)
        {
            file.Position = at;
            file.ReadExactly(head);
            var r = MemoryMarshal.Read<Record>(head);
            var area = new PixelRect(r.X, r.Y, r.Width, r.Height);
            at += head.Length;
            if (r.Bands is < 0 or > Bands || at + r.Bands * sizeof(int) > length || r.Time < Duration) break;
            if (r.Bands > 0)
            {
                if (r.X < 0 || r.Y < 0 || r.Width <= 0 || r.Height <= 0 || r.X > Width - r.Width || r.Y > Height - r.Height || _entries.Count == 0 && r.Key == 0) break;
                BandSizes sizes = default;
                file.ReadExactly(MemoryMarshal.AsBytes(sizes[..r.Bands]));
                at += r.Bands * sizeof(int);
                if (sizes[..r.Bands].ContainsAnyInRange(int.MinValue, -1) || at + Total(sizes) > length) break;
                _entries.Add(new Entry(r.Time, at, area, r.Key != 0, r.Bands, sizes));
                at += Total(sizes);
            }
            Duration = r.Time;
            _end = at;
        }
    }

    /// <summary>
    /// Recordings that an earlier run left behind: it crashed, was closed, or the computer went off. Files that are still in
    /// use belong to another running program. What was settled, is empty or is older than a week is deleted.
    /// </summary>
    public static List<FrameSpool> Unfinished()
    {
        var found = new List<FrameSpool>();
        if (!Directory.Exists(Folder)) return found;
        foreach (var path in Directory.GetFiles(Folder, "recording-*.tmp"))
        {
            FileStream file;
            try { file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1 << 16); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var bytes = new byte[HeaderSize];
            var header = file.ReadAtLeast(bytes, HeaderSize, throwOnEndOfStream: false) == HeaderSize ? MemoryMarshal.Read<Header>(bytes) : default;
            bool usable = header is { Magic: Magic, Settled: 0, Width: > 0 and < 32_768, Height: > 0 and < 32_768 } && File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-7);
            if (usable && new FrameSpool(file, header) is { Count: > 0 } spool) { found.Add(spool); continue; }
            file.Dispose();
            foreach (var part in (string[])[path, .. SoundFiles(path)]) Delete(part);
        }
        return [.. found.OrderByDescending(s => s.Started)];
    }

    /// <summary>Files with the sound of the computer and of the microphone.</summary>
    public static string[] SoundFiles(string path) => [path + ".system", path + ".microphone"];

    internal static void Delete(string path)
    {
        try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("record", "Deleting a temporary file failed", e); }
    }

    /// <summary>The recording was saved or thrown away, so a later start does not offer it.</summary>
    public void Settle(bool done = true)
    {
        lock (_lock)
        {
            _file.Position = SettledAt;
            _file.Write([done ? (byte)1 : (byte)0, 0, 0, 0]);
            _file.Flush();
        }
    }

    /// <summary>Closes the file and leaves it for the next start.</summary>
    public void Leave() => Close();

    public long TimeOf(int index) { lock (_lock) return _entries[index].Time; }

    /// <summary>Index of the frame that is visible at a time.</summary>
    public int IndexAt(long time)
    {
        lock (_lock)
        {
            int low = 0, high = _entries.Count - 1;
            while (low < high) { int mid = (low + high + 1) / 2; if (_entries[mid].Time <= time) low = mid; else high = mid - 1; }
            return low;
        }
    }

    /// <summary>Adds a frame of opaque BGRA pixels. Returns false when nothing changed.</summary>
    public bool Add(ReadOnlySpan<uint> pixels, long time)
    {
        lock (_lock)
        {
            Duration = Math.Max(Duration, time);
            bool key = _entries.Count == 0;
            var area = key ? new PixelRect(0, 0, Width, Height) : Changed(_last, pixels, Width, Height);
            if (area.Width == 0) { Stay(time); return false; }
            if (++_sinceKey >= KeyInterval) { key = true; area = new PixelRect(0, 0, Width, Height); }
            if (key) _sinceKey = 0;
            pixels.CopyTo(_last);
            int bands = Math.Min(Bands, area.Height);
            Parallel.For(0, bands, b => _bands[b].Compress(_last, Width, Strip(area, b, bands)));
            Write(time, area, key, _bands.AsSpan(0, bands));
            return true;
        }
    }

    /// <summary>The screen still shows the last frame.</summary>
    public void Still(long time)
    {
        lock (_lock)
        {
            Duration = Math.Max(Duration, time);
            Stay(time);
        }
    }

    void Stay(long time) { if (time - _told >= StillInterval) Write(time, default, false, []); }

    /// <summary>The rows of an area that one band compresses.</summary>
    static PixelRect Strip(PixelRect area, int band, int bands)
    {
        int top = band * area.Height / bands;
        return new PixelRect(area.X, area.Y + top, area.Width, (band + 1) * area.Height / bands - top);
    }

    static long Total(ReadOnlySpan<int> sizes) { long sum = 0; foreach (int s in sizes) sum += s; return sum; }

    void Write(long time, PixelRect area, bool key, ReadOnlySpan<Band> bands)
    {
        _file.Position = _end;
        BandSizes sizes = default;
        for (int b = 0; b < bands.Length; b++) sizes[b] = bands[b].Packed.Length;
        var record = new Record { Time = time, X = area.X, Y = area.Y, Width = area.Width, Height = area.Height, Key = key ? 1 : 0, Bands = bands.Length };
        _file.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<Record>(in record)));
        _file.Write(MemoryMarshal.AsBytes(sizes[..bands.Length]));
        long offset = _file.Position;
        foreach (var b in bands) _file.Write(b.Packed);
        // What Windows has got survives the end of this program.
        _file.Flush();
        // Only now, because the disk may be full.
        if (bands.Length > 0) _entries.Add(new Entry(time, offset, area, key, bands.Length, sizes));
        (_end, _told) = (_file.Position, time);
    }

    /// <summary>Marks the end, so that a last still scene keeps its length.</summary>
    public void Finish(long time)
    {
        lock (_lock)
        {
            // Reading creates only what it needs.
            foreach (var b in _bands) b.Dispose();
            Duration = Math.Max(Duration, time);
            if (Duration <= _told) return;
            // The mark is needed only after a crash, so a full disk does not matter here.
            try { Write(Duration, default, false, []); } catch (IOException e) { Log.Warn("record", "Writing the end mark failed", e); }
        }
    }

    public static PixelRect Changed(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, int width, int height)
    {
        int top = 0, bottom = height - 1;
        while (top < height && a.Slice(top * width, width).SequenceEqual(b.Slice(top * width, width))) top++;
        if (top == height) return default;
        while (a.Slice(bottom * width, width).SequenceEqual(b.Slice(bottom * width, width))) bottom--;
        int left = width, right = 0;
        for (int y = top; y <= bottom; y++)
        {
            var ra = a.Slice(y * width, width); var rb = b.Slice(y * width, width);
            int first = ra[..left].CommonPrefixLength(rb[..left]);
            if (first < left) left = first;
            int x = width - 1;
            while (x > right && ra[x] == rb[x]) x--;
            if (x > right) right = x;
        }
        right = Math.Max(right, left);
        return new PixelRect(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>Copies a frame. Reading forwards is fast; jumping starts at the nearest complete frame.</summary>
    public void Read(int index, Span<uint> target)
    {
        lock (_lock)
        {
            if (index != _viewIndex)
            {
                int from = index;
                while (!_entries[from].Key) from--;
                if (_viewIndex >= from && _viewIndex < index) from = _viewIndex + 1;
                for (int i = from; i <= index; i++) Apply(_entries[i]);
                _viewIndex = index;
            }
            _view.CopyTo(target);
        }
    }

    void Apply(Entry e)
    {
        BandSizes sizes = e.Sizes, starts = default;
        int length = 0;
        for (int b = 0; b < e.Bands; b++) { starts[b] = length; length += sizes[b]; }
        if (_packed.Length < length) _packed = new byte[Math.Max(length, _packed.Length * 2)];
        _file.Position = e.Offset;
        _file.ReadExactly(_packed, 0, length);
        Parallel.For(0, e.Bands, b => _bands[b].Expand(_packed.AsSpan(starts[b], sizes[b]), _view, Width, Strip(e.Area, b, e.Bands)));
    }

    void Close()
    {
        lock (_lock)
        {
            _file.Dispose();
            foreach (var b in _bands) b.Dispose();
        }
    }

    /// <summary>One of the strips that are packed side by side. The codecs and the buffer serve every frame.</summary>
    sealed class Band : IDisposable
    {
        DeflateEncoder? _encoder;
        DeflateDecoder? _decoder;
        byte[] _buffer = [];
        int _length;

        public ReadOnlySpan<byte> Packed => _buffer.AsSpan(0, _length);

        public void Compress(ReadOnlySpan<uint> frame, int width, PixelRect strip)
        {
            if (_encoder is null) _encoder = new DeflateEncoder(1); else _encoder.Reset();
            if (_buffer.Length == 0) _buffer = new byte[1 << 14];
            _length = 0;
            for (int y = 0; y < strip.Height; y++)
            {
                var row = MemoryMarshal.AsBytes(frame.Slice((strip.Y + y) * width + strip.X, strip.Width));
                bool last = y == strip.Height - 1;
                while (true)
                {
                    var status = _encoder.Compress(row, _buffer.AsSpan(_length), out int read, out int written, last);
                    row = row[read..];
                    _length += written;
                    if (status != OperationStatus.DestinationTooSmall) break;
                    Array.Resize(ref _buffer, _buffer.Length * 2);
                }
            }
        }

        public void Expand(ReadOnlySpan<byte> packed, Span<uint> frame, int width, PixelRect strip)
        {
            if (_decoder is null) _decoder = new DeflateDecoder(); else _decoder.Reset();
            for (int y = strip.Y; y < strip.Y + strip.Height; y++)
                for (var row = MemoryMarshal.AsBytes(frame.Slice(y * width + strip.X, strip.Width)); row.Length > 0;)
                {
                    _decoder.Decompress(packed, row, out int read, out int written);
                    if (read == 0 && written == 0) throw new InvalidDataException("A frame of the recording is damaged");
                    packed = packed[read..];
                    row = row[written..];
                }
        }

        public void Dispose()
        {
            _encoder?.Dispose();
            _decoder?.Dispose();
            (_encoder, _decoder, _buffer, _length) = (null, null, [], 0);
        }
    }

    /// <summary>Deletes the recording.</summary>
    public void Dispose()
    {
        Close();
        Delete(_file.Name);
    }
}
