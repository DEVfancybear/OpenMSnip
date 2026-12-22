using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public enum ScrollStep { Started, Unchanged, Appended, Moved, Lost, LimitReached }

/// <summary>
/// Joins frames of a scrolling area into one long image. It follows the view in both directions from the first
/// frame, keeps fixed headers and footers out of the middle and rejects a frame when no overlap is certain.
/// Horizontal scrolling uses the same code on transposed frames.
/// </summary>
public sealed class ScrollStitcher(bool horizontal = false, int maxLength = 40_000)
{
    const int Bands = 24, Tolerance = 9, MinTexture = 8;

    /// <summary>One frame with a coarse description of each row: mean brightness per column band.</summary>
    sealed class Frame
    {
        public required int Width, Height;
        public required uint[] Pixels;
        public required byte[] Signature;
        public required bool[] Textured;

        public ReadOnlySpan<uint> Row(int y) => Pixels.AsSpan(y * Width, Width);
        public ReadOnlySpan<byte> Sig(int y) => Signature.AsSpan(y * Bands, Bands);
    }

    readonly List<uint[]> _below = [], _above = [];
    readonly Stack<(bool Above, int Count)> _history = new();
    Frame? _last;
    uint[][] _header = [], _footer = [];
    bool _hasMargins;
    int _width, _top, _bottom, _view, _expected;

    public bool Horizontal => horizontal;
    /// <summary>Length of the result along the scroll direction.</summary>
    public int Length => _last is null ? 0 : _header.Length + _above.Count + _below.Count + _footer.Length;
    public int Width => _width;
    public bool CanUndo => _history.Count > 0;
    /// <summary>First row of the current view inside the result.</summary>
    public int ViewStart => _above.Count + _view;
    public int ViewLength => _last?.Height ?? 0;

    static bool Matches(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        for (int i = 0; i < Bands; i++) if (Math.Abs(a[i] - b[i]) > Tolerance) return false;
        return true;
    }

    Frame Read(Bitmap image)
    {
        int w = horizontal ? image.Height : image.Width, h = horizontal ? image.Width : image.Height;
        var pixels = new uint[w * h];
        if (!horizontal)
            for (int y = 0; y < h; y++) MemoryMarshal.Cast<byte, uint>(image.GetRow(y)[..(w * 4)]).CopyTo(pixels.AsSpan(y * w));
        else
            for (int x = 0; x < w; x++) { var row = MemoryMarshal.Cast<byte, uint>(image.GetRow(x)); for (int y = 0; y < h; y++) pixels[y * w + x] = row[y]; }

        // Scroll bars move against the content, so the far edge is not part of the description.
        int used = Math.Max(Bands, w - Math.Clamp(w / 18, 10, 42));
        used = Math.Min(used, w);
        var signature = new byte[h * Bands];
        var textured = new bool[h];
        Parallel.For(0, h, y =>
        {
            var row = pixels.AsSpan(y * w, w);
            int low = 255, high = 0;
            for (int b = 0; b < Bands; b++)
            {
                int x0 = b * used / Bands, x1 = Math.Max(x0 + 1, (b + 1) * used / Bands), sum = 0, n = 0;
                for (int x = x0; x < x1 && x < w; x++, n++)
                {
                    uint p = row[x];
                    int luma = (int)(((p & 255) * 29 + ((p >> 8) & 255) * 150 + ((p >> 16) & 255) * 77) >> 8);
                    sum += luma;
                    low = Math.Min(low, luma); high = Math.Max(high, luma);
                }
                signature[y * Bands + b] = (byte)(sum / Math.Max(1, n));
            }
            textured[y] = high - low >= MinTexture;
        });
        return new Frame { Width = w, Height = h, Pixels = pixels, Signature = signature, Textured = textured };
    }

    /// <summary>Hint in pixels from the wheel, used only to choose between equally good positions.</summary>
    public void Expect(int displacement) => _expected = displacement;

    public ScrollStep Add(Bitmap image)
    {
        var frame = Read(image);
        if (_last is null)
        {
            _last = frame;
            _width = frame.Width;
            for (int y = 0; y < frame.Height; y++) _below.Add(frame.Row(y).ToArray());
            return ScrollStep.Started;
        }
        if (frame.Width != _last.Width || frame.Height != _last.Height) return ScrollStep.Lost;
        if (FindDisplacement(_last, frame) is not { } dy) return ScrollStep.Lost;
        if (dy == 0) return ScrollStep.Unchanged;
        if (!_hasMargins) SetMargins(_last, frame, dy);

        int body = frame.Height - _top - _bottom, view = _view + dy, step = 0;
        var result = ScrollStep.Moved;
        if (view + body > _below.Count)
        {
            step = view + body - _below.Count;
            if (Length + step > maxLength) return ScrollStep.LimitReached;
            for (int y = body - step; y < body; y++) _below.Add(frame.Row(_top + y).ToArray());
            _history.Push((false, step));
            result = ScrollStep.Appended;
        }
        else if (-view > _above.Count)
        {
            step = -view - _above.Count;
            if (Length + step > maxLength) return ScrollStep.LimitReached;
            for (int y = step - 1; y >= 0; y--) _above.Add(frame.Row(_top + y).ToArray());
            _history.Push((true, step));
            result = ScrollStep.Appended;
        }
        // The footer always shows the newest state, for example a page number.
        if (result == ScrollStep.Appended && _bottom > 0) _footer = [.. Enumerable.Range(frame.Height - _bottom, _bottom).Select(y => frame.Row(y).ToArray())];
        (_last, _view, _expected) = (frame, view, dy);
        return result;
    }

    /// <summary>Rows that stayed in place although the page moved are a fixed header or footer.</summary>
    void SetMargins(Frame a, Frame b, int dy)
    {
        _hasMargins = true;
        int h = a.Height, limit = h * 2 / 5;
        bool Still(int y) => Matches(a.Sig(y), b.Sig(y));
        bool Moved(int y) => y + dy >= 0 && y + dy < h && Matches(a.Sig(y + dy), b.Sig(y));
        for (int y = 0; y < limit && Still(y); y++) if (!Moved(y)) _top = y + 1;
        for (int y = 0; y < limit && Still(h - 1 - y); y++) if (!Moved(h - 1 - y)) _bottom = y + 1;
        // A thin run is more likely a blank line of the page than a toolbar.
        if (_top < 6) _top = 0;
        if (_bottom < 6) _bottom = 0;
        _header = [.. _below.Take(_top)];
        _footer = [.. _below.Skip(h - _bottom)];
        _below.RemoveRange(h - _bottom, _bottom);
        _below.RemoveRange(0, _top);
    }

    /// <summary>Rows the page moved between two frames, positive when scrolling forward. Null when it is not certain.</summary>
    int? FindDisplacement(Frame a, Frame b)
    {
        int h = a.Height, top = _hasMargins ? _top : 0, bottom = _hasMargins ? h - _bottom : h;
        if (a.Pixels.AsSpan().SequenceEqual(b.Pixels)) return 0;
        var rows = Enumerable.Range(top, bottom - top).Where(y => b.Textured[y]).ToArray();
        if (rows.Length < 6) return Similar(a, b, 0, top, bottom) < 3 ? 0 : null;
        // Text has many near-identical rows, so probes are spread over the whole view.
        var probes = rows.Length <= 160 ? rows : [.. Enumerable.Range(0, 160).Select(i => rows[i * rows.Length / 160])];
        int minOverlap = Math.Max(24, (bottom - top) / 12), reach = bottom - top - minOverlap;
        var scores = new (int Dy, float Score)[reach * 2 + 1];
        Parallel.For(0, scores.Length, i =>
        {
            int dy = i - reach, hit = 0, n = 0;
            foreach (int y in probes)
            {
                int from = y + dy;
                if (from < top || from >= bottom) continue;
                n++;
                if (Matches(a.Sig(from), b.Sig(y))) hit++;
            }
            scores[i] = (dy, n < Math.Min(12, probes.Length / 2) ? 0 : (float)hit / n);
        });
        var best = scores.Where(s => s.Score >= 0.62f).OrderByDescending(s => s.Score).ThenBy(s => Math.Abs(s.Dy - _expected)).Take(12).ToList();
        if (best.Count == 0) return null;
        // The coarse description cannot tell similar lines apart; compare real pixels for the finalists.
        var exact = best.Select(s => (s.Dy, s.Score, Difference: Similar(a, b, s.Dy, top, bottom))).OrderBy(s => s.Difference).ToList();
        float lowest = exact[0].Difference;
        var winner = exact.Where(s => s.Difference <= lowest + 0.35f).OrderBy(s => Math.Abs(s.Dy - _expected)).ThenBy(s => Math.Abs(s.Dy)).First();
        return winner.Difference <= 14 ? winner.Dy : null;
    }

    /// <summary>Median-like mean difference per pixel over the overlap; the worst quarter (animations, sticky parts) is left out.</summary>
    float Similar(Frame a, Frame b, int dy, int top, int bottom)
    {
        int y0 = Math.Max(top, top - dy), y1 = Math.Min(bottom, bottom - dy), count = 0;
        if (y1 - y0 < 8) return float.MaxValue;
        int stepY = Math.Max(1, (y1 - y0) / 220), stepX = Math.Max(1, _width / 260), used = _width - Math.Clamp(_width / 18, 10, 42);
        var rows = new float[(y1 - y0 + stepY - 1) / stepY];
        for (int y = y0; y < y1; y += stepY)
        {
            var ra = a.Row(y + dy); var rb = b.Row(y);
            int sum = 0, n = 0;
            for (int x = 0; x < used; x += stepX, n++)
            {
                uint p = ra[x], q = rb[x];
                sum += Math.Abs((int)(p & 255) - (int)(q & 255)) + Math.Abs((int)((p >> 8) & 255) - (int)((q >> 8) & 255)) + Math.Abs((int)((p >> 16) & 255) - (int)((q >> 16) & 255));
            }
            rows[count++] = sum / (3f * Math.Max(1, n));
        }
        var used2 = rows.AsSpan(0, count);
        used2.Sort();
        int keep = Math.Max(1, count * 3 / 4);
        float total = 0;
        for (int i = 0; i < keep; i++) total += used2[i];
        return total / keep;
    }

    /// <summary>Removes the segment added last. Scrolling over that part again adds it anew.</summary>
    public bool Undo()
    {
        if (!_history.TryPop(out var step)) return false;
        var list = step.Above ? _above : _below;
        list.RemoveRange(list.Count - step.Count, step.Count);
        return true;
    }

    uint[] ResultRow(int y)
    {
        if (y < _header.Length) return _header[y];
        y -= _header.Length;
        if (y < _above.Count) return _above[_above.Count - 1 - y];
        y -= _above.Count;
        return y < _below.Count ? _below[y] : _footer[y - _below.Count];
    }

    public Bitmap Compose()
    {
        int length = Length;
        var result = new Bitmap(horizontal ? new PixelSize(length, _width) : new PixelSize(_width, length), PixelFormat.Bgra8888);
        if (!horizontal)
        {
            for (int y = 0; y < length; y++) ResultRow(y).CopyTo(MemoryMarshal.Cast<byte, uint>(result.GetRow(y)));
            return result;
        }
        var columns = new uint[length][];
        for (int i = 0; i < length; i++) columns[i] = ResultRow(i);
        for (int y = 0; y < _width; y++)
        {
            var row = MemoryMarshal.Cast<byte, uint>(result.GetRow(y));
            for (int x = 0; x < length; x++) row[x] = columns[x][y];
        }
        return result;
    }

    /// <summary>A scaled part of the result around the current view, in scroll direction top to bottom.</summary>
    public (Bitmap Image, float ViewTop, float ViewHeight)? Preview(int width, int height)
    {
        if (_last is null) return null;
        float scale = width / (float)_width;
        int rows = Math.Min(Length, (int)(height / scale)), center = ViewStart + ViewLength / 2;
        int first = Math.Clamp(center - rows / 2, 0, Length - rows), h = Math.Max(1, (int)(rows * scale));
        var image = new Bitmap(new PixelSize(width, h), PixelFormat.Bgra8888);
        for (int y = 0; y < h; y++)
        {
            var row = MemoryMarshal.Cast<byte, uint>(image.GetRow(y));
            int s0 = first + (int)(y / scale), s1 = Math.Min(Length - 1, first + (int)((y + 0.5f) / scale));
            var a = ResultRow(Math.Min(s0, Length - 1)); var b = ResultRow(s1);
            for (int x = 0; x < width; x++)
            {
                int x0 = (int)(x / scale), x1 = Math.Min(_width - 1, (int)((x + 0.5f) / scale));
                row[x] = Average(Average(a[x0], a[x1]), Average(b[x0], b[x1]));
            }
        }
        return (image, (ViewStart - first) * scale, ViewLength * scale);
    }

    static uint Average(uint a, uint b) => (a & b) + (((a ^ b) & 0xFEFEFEFE) >> 1);
}
