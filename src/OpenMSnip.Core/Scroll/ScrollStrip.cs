namespace OpenMSnip.Core;

/// <summary>One finished row of the page.</summary>
sealed class ScrollRow(uint[] pixels)
{
    public readonly uint[] Pixels = pixels;
    public RowSignature Signature;
    /// <summary>Tiles in which something that does not scroll hides the page. They are replaced as soon as the page is seen there.</summary>
    public TileSet Covered;
    /// <summary>The whole row belongs to a fixed header or footer.</summary>
    public bool Fixed;
    /// <summary>Width of the side columns that stay in place, as far as this row shows them.</summary>
    public int Left, Right;
    /// <summary>The row was seen moving, so it certainly belongs to the page.</summary>
    public bool Moved;

    public void Describe() => ScrollFrame.Describe(Pixels, Signature);
}

/// <summary>Rows without a gap. They are numbered from any number on and are added at both ends only.</summary>
sealed class ScrollStrip
{
    ScrollRow[] _rows = new ScrollRow[2048];
    int _zero = 1024;

    public int Start { get; private set; }
    public int End { get; private set; }
    public int Count => End - Start;

    public ScrollRow this[int y] => _rows[_zero + y];
    public bool Contains(int y) => y >= Start && y < End;

    /// <summary>Makes room for the rows. The caller fills all new places.</summary>
    public Span<ScrollRow> Extend(int start, int end)
    {
        if (Count == 0) (Start, End, _zero) = (start, start, _rows.Length / 2 - start);
        int from = Math.Min(start, Start), to = Math.Max(end, End);
        if (_zero + from < 0 || _zero + to > _rows.Length)
        {
            var larger = new ScrollRow[Math.Max(2048, (to - from) * 2)];
            int zero = (larger.Length - (to - from)) / 2 - from;
            Array.Copy(_rows, _zero + Start, larger, zero + Start, Count);
            (_rows, _zero) = (larger, zero);
        }
        (Start, End) = (from, to);
        return _rows.AsSpan(_zero + from, to - from);
    }

    public void Set(int y, ScrollRow row) => _rows[_zero + y] = row;

    public void Trim(int start, int end)
    {
        if (start > Start) Array.Clear(_rows, _zero + Start, start - Start);
        if (end < End) Array.Clear(_rows, _zero + end, End - end);
        (Start, End) = (start, end);
    }
}
