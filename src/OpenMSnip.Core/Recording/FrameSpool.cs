using System.IO.Compression;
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

    readonly record struct Entry(long Time, long Offset, PixelRect Area, bool Key, int[] Sizes);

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
        Span<byte> head = stackalloc byte[System.Runtime.CompilerServices.Unsafe.SizeOf<Record>()];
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
                var sizes = new int[r.Bands];
                file.ReadExactly(MemoryMarshal.AsBytes(sizes.AsSpan()));
                at += sizes.Length * sizeof(int);
                if (sizes.Any(s => s < 0) || at + sizes.Sum(s => (long)s) > length) break;
                _entries.Add(new Entry(r.Time, at, area, r.Key != 0, sizes));
                at += sizes.Sum(s => (long)s);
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
    public void Leave() => _file.Dispose();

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
            if (area.Width == 0)
            {
                if (time - _told >= StillInterval) Write(time, default, false, []);
                return false;
            }
            if (++_sinceKey >= KeyInterval) { key = true; area = new PixelRect(0, 0, Width, Height); }
            if (key) _sinceKey = 0;
            pixels.CopyTo(_last);
            int bands = Math.Min(Bands, area.Height);
            var parts = new byte[bands][];
            Parallel.For(0, bands, b =>
            {
                using var output = new MemoryStream();
                using (var z = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
                    for (int y = area.Y + b * area.Height / bands, end = area.Y + (b + 1) * area.Height / bands; y < end; y++)
                        z.Write(MemoryMarshal.AsBytes(_last.AsSpan(y * Width + area.X, area.Width)));
                parts[b] = output.ToArray();
            });
            Write(time, area, key, parts);
            return true;
        }
    }

    void Write(long time, PixelRect area, bool key, byte[][] bands)
    {
        _file.Position = _end;
        int[] sizes = [.. bands.Select(b => b.Length)];
        var record = new Record { Time = time, X = area.X, Y = area.Y, Width = area.Width, Height = area.Height, Key = key ? 1 : 0, Bands = bands.Length };
        _file.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<Record>(in record)));
        _file.Write(MemoryMarshal.AsBytes(sizes.AsSpan()));
        long offset = _file.Position;
        foreach (var b in bands) _file.Write(b);
        // What Windows has got survives the end of this program.
        _file.Flush();
        // Only now, because the disk may be full.
        if (bands.Length > 0) _entries.Add(new Entry(time, offset, area, key, sizes));
        (_end, _told) = (_file.Position, time);
    }

    /// <summary>Marks the end, so that a last still scene keeps its length.</summary>
    public void Finish(long time)
    {
        lock (_lock)
        {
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
        var data = new byte[e.Sizes.Sum()];
        _file.Position = e.Offset;
        _file.ReadExactly(data);
        int bands = e.Sizes.Length;
        Parallel.For(0, bands, b =>
        {
            using var z = new DeflateStream(new MemoryStream(data, e.Sizes[..b].Sum(), e.Sizes[b]), CompressionMode.Decompress);
            for (int y = e.Area.Y + b * e.Area.Height / bands, end = e.Area.Y + (b + 1) * e.Area.Height / bands; y < end; y++)
                z.ReadExactly(MemoryMarshal.AsBytes(_view.AsSpan(y * Width + e.Area.X, e.Area.Width)));
        });
    }

    /// <summary>Deletes the recording.</summary>
    public void Dispose()
    {
        _file.Dispose();
        Delete(_file.Name);
    }
}
