using System.IO.Compression;
using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>
/// Lossless frames of a recording in a temporary file. Only the changed rectangle of a frame is stored, so a
/// still screen costs nothing and the user can trim and export in any format afterwards.
/// </summary>
public sealed class FrameSpool : IDisposable
{
    const int Bands = 8, KeyInterval = 90;

    readonly record struct Entry(long Time, long Offset, PixelRect Area, bool Key, int[] Sizes);

    readonly FileStream _file;
    readonly List<Entry> _entries = [];
    readonly Lock _lock = new();
    readonly uint[] _last, _view;
    int _viewIndex = -1, _sinceKey;
    long _end;

    public int Width { get; }
    public int Height { get; }
    public int Count { get { lock (_lock) return _entries.Count; } }
    /// <summary>Recorded time without pauses, in milliseconds.</summary>
    public long Duration { get; private set; }

    public FrameSpool(int width, int height, string? folder = null)
    {
        (Width, Height) = (width, height);
        folder ??= Path.Combine(Path.GetTempPath(), "OpenMSnip");
        Directory.CreateDirectory(folder);
        _file = new FileStream(Path.Combine(folder, $"recording-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
        _last = new uint[width * height];
        _view = new uint[width * height];
    }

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
            if (area.Width == 0) return false;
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
            _file.Position = _end;
            foreach (var p in parts) _file.Write(p);
            _entries.Add(new Entry(time, _end, area, key, [.. parts.Select(p => p.Length)]));
            _end = _file.Position;
            return true;
        }
    }

    /// <summary>Marks the end, so that a last still scene keeps its length.</summary>
    public void Finish(long time) { lock (_lock) Duration = Math.Max(Duration, time); }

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

    public void Dispose() => _file.Dispose();
}
