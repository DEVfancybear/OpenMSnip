using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>A small picture of the part around the current view. Positions are pixels of the picture along the scroll direction.</summary>
/// <param name="First">Where the shown part starts in the whole result, from 0 to 1.</param>
/// <param name="Shown">How much of the whole result is shown, from 0 to 1.</param>
public sealed record ScrollPreview(Bitmap Image, bool Horizontal, float ViewStart, float ViewLength, float First, float Shown) : IDisposable
{
    public void Dispose() => Image.Dispose();
}

public sealed partial class ScrollStitcher
{
    /// <summary>Rows of a strip that are visible in the result, and where they start in it.</summary>
    readonly record struct Piece(ScrollStrip Strip, int From, int To, int At);

    /// <summary>The first view of the parts at the edges that do not scroll, and the plain color below them.</summary>
    uint[] _sides = [], _ground = [];

    List<Piece> Pieces()
    {
        List<Piece> pieces = [];
        for (int i = 0, at = 0; i < _strips.Count; i++)
        {
            var strip = _strips[i];
            int from = strip.Start, to = strip.End;
            if (i == 0) from = _openStart ? Outer(strip, Math.Min(to, from + before), -1) : Math.Min(to, from + before);
            else while (from < to && strip[from].Fixed) from++;
            if (i == _strips.Count - 1) to = _openEnd ? Outer(strip, Math.Max(from, to - after), 1) : Math.Max(from, to - after);
            else while (to > from && strip[to - 1].Fixed) to--;
            pieces.Add(new Piece(strip, from, to, at));
            at += to - from + Gap;
        }
        return pieces;
    }

    /// <summary>At the end of the page the rows beyond the selection belong to the picture too, as far as they were seen moving.</summary>
    int Outer(ScrollStrip strip, int from, int way)
    {
        int edge = from, y = way > 0 ? from : from - 1;
        for (int empty = 0; strip.Contains(y) && !strip[y].Fixed; y += way)
        {
            if (strip[y].Moved) (edge, empty) = (way > 0 ? y + 1 : y, 0);
            else if (!strip[y].Pixels.AsSpan().SequenceEqual(strip[y - way].Pixels) && ++empty > Math.Max(8, Height / 32)) return edge;
        }
        // Only the empty margin of the page was left.
        return way > 0 ? y : y + 1;
    }

    /// <summary>The page has ended in this direction, so everything up to its edge is shown. Returns false when there was nothing more.</summary>
    public bool ReachEdge(bool atEnd)
    {
        if (!_moved || _strips.Count == 0) return false;
        int length = Length;
        if (atEnd) _openEnd = true; else _openStart = true;
        return Length > length;
    }

    void KeepSides(ScrollFrame frame)
    {
        int width = frame.Width, first = Math.Min(_right, _bar);
        _sides = new uint[(_left + width - first) * frame.Height];
        _ground = new uint[_left + width - first];
        var column = new uint[Math.Max(1, frame.Height - _top - _bottom)];
        for (int i = 0; i < _ground.Length; i++)
        {
            int x = i < _left ? i : first + i - _left;
            for (int y = 0; y < frame.Height; y++) _sides[y * _ground.Length + i] = frame.Pixels[y * width + x];
            for (int y = 0; y < column.Length; y++) column[y] = frame.Pixels[Math.Min(frame.Height - 1, _top + y) * width + x];
            _ground[i] = MostFrequent(column);
        }
    }

    static uint MostFrequent(uint[] values)
    {
        Array.Sort(values);
        uint best = values[0];
        for (int i = 0, longest = 0; i < values.Length;)
        {
            int end = i + 1;
            while (end < values.Length && values[end] == values[i]) end++;
            if (end - i > longest) (best, longest) = (values[i], end - i);
            i = end;
        }
        return best;
    }

    /// <summary>One row of the result. Fixed columns show their content once, next to the first view, and their plain color after that.</summary>
    ReadOnlySpan<uint> Output(Piece piece, int y, uint[] buffer)
    {
        var row = piece.Strip[y];
        int bar = _barSeen >= 2 && !row.Fixed ? _bar : Width, left = row.Fixed ? 0 : Math.Min(row.Left, _left), right = row.Fixed || row.Right == 0 ? Width : Math.Max(Width - row.Right, _right);
        if (left == 0 && right >= Width && bar >= Width) return row.Pixels;
        row.Pixels.CopyTo(buffer, 0);
        int line = y - piece.Strip.Start, stride = _ground.Length, first = Math.Min(_right, _bar);
        bool shown = piece.At == 0 && line < Height - _bottom;
        var source = shown ? _sides.AsSpan(line * stride, stride) : _ground;
        // A column that began to stay in place later was already copied while it moved.
        var beside = piece.Strip[Math.Min(piece.Strip.End - 1, piece.Strip.Start + _top)];
        if (left > 0) (beside.Left > 0 ? source : _ground)[..left].CopyTo(buffer);
        if (right < Width) (beside.Right > 0 ? source : _ground)[(_left + right - first)..].CopyTo(buffer.AsSpan(right));
        else if (bar < Width) source[(_left + bar - first)..].CopyTo(buffer.AsSpan(bar));
        return buffer.AsSpan(0, Width);
    }

    /// <summary>A row of the result by its number, which may be a line between two pieces.</summary>
    ReadOnlySpan<uint> Output(List<Piece> pieces, int at, uint[] buffer)
    {
        foreach (var p in pieces)
        {
            if (at < p.At + p.To - p.From) { if (at >= p.At) return Output(p, p.From + at - p.At, buffer); break; }
        }
        buffer.AsSpan(0, Width).Fill(GapColor);
        return buffer.AsSpan(0, Width);
    }

    public Bitmap Compose()
    {
        Settle();
        var pieces = Pieces();
        int length = Length, width = Width;
        var result = new Bitmap(horizontal ? new PixelSize(length, width) : new PixelSize(width, length), PixelFormat.Bgra8888);
        ScrollFrame.Rows(length, (from, to) =>
        {
            var buffer = new uint[width];
            if (!horizontal) { for (int y = from; y < to; y++) Output(pieces, y, buffer).CopyTo(MemoryMarshal.Cast<byte, uint>(result.GetRow(y))); return; }
            // Turned back in blocks, because writing a picture down its columns is slow.
            const int block = 16;
            var rows = new uint[block * width];
            for (int x = from; x < to; x += block)
            {
                int n = Math.Min(block, to - x);
                for (int i = 0; i < n; i++) Output(pieces, x + i, buffer).CopyTo(rows.AsSpan(i * width));
                for (int y = 0; y < width; y++)
                {
                    var row = MemoryMarshal.Cast<byte, uint>(result.GetRow(y));
                    for (int i = 0; i < n; i++) row[x + i] = rows[i * width + y];
                }
            }
        });
        return result;
    }

    /// <summary>A scaled part of the result around the current view.</summary>
    /// <param name="across">Room across the scroll direction.</param>
    /// <param name="along">Room along the scroll direction.</param>
    public ScrollPreview? Preview(int across, int along)
    {
        if (_last is null || Length is not (> 0 and var length) || across <= 0 || along <= 0) return null;
        var pieces = Pieces();
        int width = Width, start = ViewStart, view = Math.Min(length, ViewLength);
        float scale = MathF.Min(1, across / (float)width);
        int shown = Math.Min(length, (int)(along / scale)), first = Math.Clamp(start + view / 2 - shown / 2, 0, length - shown);
        int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(shown * scale)), taps = Math.Clamp((int)MathF.Ceiling(1 / scale), 1, 4);
        var image = new Bitmap(horizontal ? new PixelSize(h, w) : new PixelSize(w, h), PixelFormat.Bgra8888);
        var columns = new int[w * taps];
        for (int i = 0; i < columns.Length; i++) columns[i] = Math.Min(width - 1, (int)((i + 0.5f) / (scale * taps)));
        ScrollFrame.Rows(h, (from, to) =>
        {
            var buffer = new uint[width];
            var sums = new int[w * 3];
            for (int y = from; y < to; y++)
            {
                Array.Clear(sums);
                for (int t = 0; t < taps; t++)
                {
                    var row = Output(pieces, Math.Min(length - 1, first + (int)((y + (t + 0.5f) / taps) / scale)), buffer);
                    for (int i = 0; i < columns.Length; i++)
                    {
                        uint p = row[columns[i]];
                        int s = i / taps * 3;
                        sums[s] += (int)(p & 255); sums[s + 1] += (int)((p >> 8) & 255); sums[s + 2] += (int)((p >> 16) & 255);
                    }
                }
                int n = taps * taps;
                for (int x = 0; x < w; x++)
                {
                    uint p = 0xFF000000 | (uint)(sums[x * 3 + 2] / n) << 16 | (uint)(sums[x * 3 + 1] / n) << 8 | (uint)(sums[x * 3] / n);
                    if (horizontal) MemoryMarshal.Cast<byte, uint>(image.GetRow(x))[y] = p; else MemoryMarshal.Cast<byte, uint>(image.GetRow(y))[x] = p;
                }
            }
        });
        return new ScrollPreview(image, horizontal, (start - first) * scale, view * scale, first / (float)length, shown / (float)length);
    }
}
