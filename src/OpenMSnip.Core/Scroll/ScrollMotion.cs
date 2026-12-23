using System.Numerics;

namespace OpenMSnip.Core;

/// <summary>
/// Compares two frames: how far the page moved, and which parts did not move with it. Every row is judged tile by tile.
/// A tile that changed in place and fits after the shift belongs to the page. One that stayed although the page would
/// have to look different there is fixed: a header, a side column, a floating button.
/// </summary>
sealed class ScrollMotion(int width, int height, int tile, int columns, int matched)
{
    /// <summary>Different pixels in a tile of one row: up to "Same" is equal, above "Other" is certainly not.</summary>
    readonly int _same = tile / 16, _other = tile / 8;
    readonly byte[] _still = new byte[height * columns], _shifted = new byte[height * columns];
    /// <summary>Changed rows of every tile column.</summary>
    readonly int[] _lively = new int[columns];
    readonly int[] _moving = new int[height], _held = new int[height], _unknown = new int[height];
    readonly (int Moving, int Held, int Unknown)[] _columns = new (int, int, int)[columns];
    readonly (int Fits, int Not)[] _blocks = new (int, int)[(height / BlockRows + 1) * (columns / BlockColumns + 1)];

    /// <summary>Tiles that are judged together: about a line of text high and a few words wide.</summary>
    const int BlockRows = 24, BlockColumns = 8;
    int BlocksAcross => columns / BlockColumns + 1;

    /// <summary>
    /// On a page of similar lines a wrong place spoils nearly every line, although most of its pixels fit: "Item 12" and
    /// "Item 17". An animation spoils few lines, or it is so large that nothing at all fits inside of it.
    /// </summary>
    bool Possible(int fits, int not)
    {
        int seen = 0, spoiled = 0;
        for (int r = 0; r < _blocks.Length; r += BlocksAcross)
        {
            int good = 0, mixed = 0, solid = 0;
            foreach (var (f, n) in _blocks.AsSpan(r, BlocksAcross)) { if (n == 0) { if (f > 0) good++; } else if (f * 8 > n) mixed++; else solid++; }
            if (good + mixed + solid > 0) seen++;
            if (mixed > 0 && mixed >= solid) spoiled++;
        }
        return spoiled * 2 <= seen && (fits >= not * 3 || seen >= 6 && fits * 2 >= not);
    }

    /// <summary>The page moved up by this many rows.</summary>
    public int Shift { get; private set; }
    /// <summary>Fixed rows at both ends.</summary>
    public int Top { get; private set; }
    public int Bottom { get; private set; }
    /// <summary>Pixels at the start edge that belong to a fixed side column.</summary>
    public int Left { get; private set; }
    /// <summary>First pixel of a fixed side column at the far edge, or the width.</summary>
    public int Right { get; private set; }
    /// <summary>There was so much to see in the side column that it cannot be an accident.</summary>
    public bool LeftCertain { get; private set; }
    public bool RightCertain { get; private set; }
    /// <summary>First pixel of a scroll bar at the far edge, or the width. Null when the page itself moves there.</summary>
    public int? Bar { get; private set; }
    /// <summary>The covered tiles of every row.</summary>
    public readonly TileSet[] Covered = new TileSet[height];

    /// <summary>First and last row of the newer frame that the older one also shows.</summary>
    int First => Math.Max(0, -Shift);
    int Last => Math.Min(height, height - Shift);

    int At(int y, int c) => y * columns + c;

    /// <summary>True when the tile of the newer frame shows what the older one showed at the shifted place.</summary>
    public bool Fits(int y, int c) => y >= First && y < Last && _shifted[At(y, c)] <= _same;
    /// <summary>True when something changed in place in this row, outside of the fixed parts.</summary>
    public bool Changed(int y)
    {
        for (int c = 0; c < matched; c++) if (_still[At(y, c)] > _other && !Covered[y].Has(c)) return true;
        return false;
    }

    /// <summary>Compares the frames in place. Returns how many tile rows changed, and whether most of the visible pattern stayed.</summary>
    public (int Changed, bool Resting) Hold(ScrollFrame a, ScrollFrame b)
    {
        int changed = 0, balance = 0;
        ScrollFrame.Rows(height, (from, to) =>
        {
            int c0 = 0, sum = 0;
            for (int y = from; y < to; y++)
            {
                var counts = _still.AsSpan(y * columns, columns);
                ScrollFrame.Differences(a.Row(y), b.Row(y), tile, counts);
                for (int c = 0; c < matched; c++) if (counts[c] > _other) c0++;
                ulong ink = a.Ink[y] | b.Ink[y], alike = ScrollFrame.Alike(a.Bandwise(y), b.Bandwise(y));
                sum += BitOperations.PopCount(ink & alike) - BitOperations.PopCount(ink & ~alike);
            }
            Interlocked.Add(ref changed, c0);
            Interlocked.Add(ref balance, sum);
        });
        return (changed, changed == 0 || balance >= 0);
    }

    /// <summary>Finds the shift among the candidates by looking at real pixels. Needs the comparison in place. Null when none is certain.</summary>
    public int? Choose(ScrollFrame a, ScrollFrame b, List<int> candidates, int changed, int pace)
    {
        // An odd step, because on scaled screens two neighbouring rows are often equal.
        int step = height >= 600 ? 5 : height >= 300 ? 3 : 1;
        // Few tiles that happen to fit must not beat many of which some are animated.
        float doubt = Math.Max(3, changed * 0.03f / step);
        var judged = candidates.Where(d => d != 0 && Math.Abs(d) < height).Select(d => (Shift: d, Judged: Judge(a, b, d, step))).Select(j => (j.Shift, j.Judged.Possible, Score: (j.Judged.Fits - 0.5f * j.Judged.Not) / (j.Judged.Fits + j.Judged.Not + doubt))).Where(j => j.Possible && j.Score > 0.1f).ToList();
        if (judged.Count == 0) return null;
        float best = judged.Max(j => j.Score);
        // A page of equal lines fits at several places. The one that continues the last movement is the most likely.
        int chosen = judged.Where(j => j.Score >= best - 0.015f).MinBy(j => Math.Abs(j.Shift - pace)).Shift;
        Array.Clear(_lively);
        for (int y = 0; y < height; y += step) for (int c = 0; c < matched; c++) if (_still[At(y, c)] > _other) _lively[c]++;
        // Downhill to the exact place. Text has it within a row or two, a soft picture may be further off.
        for (int round = 0, reach = 4; round < 6; round++)
        {
            int center = chosen;
            double least = Cost(a, b, center, step);
            for (int d = Math.Max(center - reach, 1 - height); d <= center + reach && d < height; d++)
                if (d != 0 && d != center && Cost(a, b, d, step) is var cost && cost < least) (least, chosen) = (cost, d);
            if (Math.Abs(chosen - center) < reach) break;
        }
        return chosen;
    }

    /// <summary>Mean difference after the shift. In soft pictures several neighbouring places are within the tolerance, but only one is exact.</summary>
    double Cost(ScrollFrame a, ScrollFrame b, int shift, int step)
    {
        long sum = 0;
        int first = Math.Max(0, -shift), last = Math.Min(height, height - shift), pixels = 0;
        for (int y = first; y < last; y += step)
        {
            Span<uint> now = b.Row(y), there = a.Row(y + shift);
            for (int c = y / step % 4; c < matched; c += 4)
            {
                // Whole columns, not only the tiles that changed: on lines that repeat, those can fit one row off as well.
                if (_lively[c] <= 2) continue;
                // An animation is far off at every place, so it must not weigh more than that.
                for (int x = c * tile, end = x + tile; x < end; x++) sum += Math.Min(24, Distance(now[x], there[x]));
                pixels += tile;
            }
        }
        return sum / (double)Math.Max(1, pixels);
    }

    (int Fits, int Not, bool Possible) Judge(ScrollFrame a, ScrollFrame b, int shift, int step)
    {
        int first = Math.Max(0, -shift), last = Math.Min(height, height - shift), fits = 0, not = 0;
        Array.Clear(_blocks);
        // Divided at the borders of the blocks, so that no two threads count in the same one.
        ScrollFrame.Rows(height / BlockRows + 1, 2, (from, to) =>
        {
            int f = 0, n = 0;
            Span<byte> counts = stackalloc byte[matched];
            for (int y = first + (Math.Max(0, from * BlockRows - first) + step - 1) / step * step, end = Math.Min(last, to * BlockRows); y < end; y += step)
            {
                var still = _still.AsSpan(y * columns, matched);
                if (still.IndexOfAnyInRange((byte)(_other + 1), byte.MaxValue) < 0) continue;
                ScrollFrame.Differences(a.Row(y + shift), b.Row(y), tile, counts);
                var blocks = _blocks.AsSpan(y / BlockRows * BlocksAcross, BlocksAcross);
                for (int c = 0; c < matched; c++)
                {
                    if (still[c] <= _other) continue;
                    if (counts[c] <= _same) { f++; blocks[c / BlockColumns].Fits++; } else if (counts[c] > _other) { n++; blocks[c / BlockColumns].Not++; }
                }
            }
            Interlocked.Add(ref fits, f); Interlocked.Add(ref not, n);
        });
        return (fits, not, Possible(fits, not));
    }

    /// <summary>
    /// For programs that move their content by parts of a pixel: no pixel is equal then, but the shift still explains
    /// most of the difference.
    /// </summary>
    public int? ChooseLoosely(ScrollFrame a, ScrollFrame b, List<int> candidates)
    {
        (int Shift, float Share) best = (0, 0.45f), second = best;
        foreach (int d in candidates.SelectMany(d => (int[])[d - 1, d, d + 1]).Distinct().Where(d => d != 0 && Math.Abs(d) < height * 3 / 4))
        {
            long shifted = 0, still = 0;
            for (int y = Math.Max(0, -d), end = Math.Min(height, height - d); y < end; y += 3)
            {
                Span<uint> now = b.Row(y), before = a.Row(y), there = a.Row(y + d);
                for (int x = y % 4, used = matched * tile; x < used && x < width; x += 4) { shifted += Distance(now[x], there[x]); still += Distance(now[x], before[x]); }
            }
            if (still < height * 24L) continue;
            float share = (float)shifted / still;
            if (share < best.Share) (best, second) = ((d, share), best); else if (share < second.Share) second = (d, share);
        }
        return best.Shift != 0 && (Math.Abs(second.Shift - best.Shift) <= 2 || best.Share < second.Share * 0.7f) ? best.Shift : null;
    }

    /// <summary>
    /// Compares a sample of rows with a place in a strip, only where there is a pattern to compare. Returns the tiles
    /// that fit and the others, and whether the place may be right.
    /// </summary>
    public (int Fits, int Not, bool Possible) Check(ScrollStrip strip, int view, ScrollFrame frame, int top, int bottom, int left, int right)
    {
        int from = (left + tile - 1) / tile, to = Math.Max(from, Math.Min(matched, right / tile)), fits = 0, not = 0, inked = 0;
        int first = Math.Max(Math.Max(top, 1), strip.Start - view), last = Math.Min(bottom, strip.End - view);
        for (int y = first; y < last; y++) if (frame.Ink[y] != 0) inked++;
        Array.Clear(_blocks);
        Span<byte> ink = stackalloc byte[columns], counts = stackalloc byte[columns];
        int step = Math.Max(1, inked / 240);
        for (int y = first, i = 0; y < last; y++)
        {
            if (frame.Ink[y] == 0 || i++ % step != 0 || strip[view + y] is { Fixed: true }) continue;
            var row = strip[view + y];
            ScrollFrame.Differences(frame.Row(y), frame.Row(y - 1), tile, ink);
            ScrollFrame.Differences(frame.Row(y), row.Pixels, tile, counts);
            var blocks = _blocks.AsSpan(y / BlockRows * BlocksAcross, BlocksAcross);
            for (int c = from; c < to; c++)
            {
                if (ink[c] <= _other && counts[c] <= _other || row.Covered.Has(c)) continue;
                if (counts[c] <= _same) { fits++; blocks[c / BlockColumns].Fits++; } else if (counts[c] > _other) { not++; blocks[c / BlockColumns].Not++; }
            }
        }
        return (fits, not, fits >= 24 && fits >= not * 4 && Possible(fits, not));
    }

    static int Distance(uint a, uint b) => Math.Abs((int)((a >> 8) & 255) - (int)((b >> 8) & 255));

    /// <summary>Looks at every pixel for one shift and sorts all tiles. False when the shift does not explain what is seen.</summary>
    /// <param name="known">The fixed parts found so far. After a tiny step hardly anything can be told about them, so they stay until the page is seen moving there.</param>
    public bool Measure(ScrollFrame a, ScrollFrame b, int shift, (int Top, int Bottom, int Left, int Right) known)
    {
        (Shift, Top, Bottom) = (shift, 0, 0);
        ScrollFrame.Rows(Last - First, (from, to) =>
        {
            for (int y = First + from; y < First + to; y++) ScrollFrame.Differences(a.Row(y + shift), b.Row(y), tile, _shifted.AsSpan(y * columns, columns));
        });
        FindBars(a, b, 0, matched, 0, 0);
        CountColumns();
        FindSides(a, b);
        if (known.Left > Left && !Moves(0, known.Left)) Left = known.Left;
        if (known.Right < Right && !Moves(known.Right, width)) Right = known.Right;
        if (Left > 0 || Right < width || known.Top > Top || known.Bottom > Bottom) FindBars(a, b, Left / tile, Math.Max(Left / tile + 1, Math.Min(matched, (Right + tile - 1) / tile)), known.Top, known.Bottom);
        FindScrollBar(a, b);
        MarkCovered();

        int fits = 0, not = 0;
        foreach (var (moving, _, unknown) in _columns.AsSpan(0, matched)) { fits += moving; not += unknown; }
        return fits >= Math.Max(6, Math.Min(24, matched * 2)) && fits * 2 >= not && MovingWidth() * 4 >= matched;
    }

    /// <summary>
    /// What a row says in one tile: 1 moves with the page, 2 stays in place, 3 neither, 0 nothing to tell. Both ways are
    /// asked: where the new content came from, and where the old content went. Next to a bar only one of them has an answer.
    /// </summary>
    int State(int y, int c)
    {
        int still = _still[At(y, c)], gone = y - Shift;
        if (still > _same && still <= _other) return 0;
        // A bar is no answer: it hides what was there.
        bool known = false, body = InBody(y);
        if (y >= First && y < Last && !(body && !InBody(y + Shift)))
        {
            int moved = _shifted[At(y, c)];
            if (moved <= _other) return still > _same && moved <= _same ? 1 : 0;
            known = true;
        }
        if (gone >= First && gone < Last && !(body && !InBody(gone)))
        {
            int moved = _shifted[At(gone, c)];
            if (moved <= _other) return still > _same && moved <= _same ? 1 : 0;
            known = true;
        }
        return !known ? 0 : still <= _same ? 2 : 3;
    }

    bool InBody(int y) => y >= Top && y < height - Bottom;

    void CountColumns()
    {
        Array.Clear(_columns);
        for (int y = Top; y < height - Bottom; y++)
            for (int c = 0; c < matched; c++)
                switch (State(y, c))
                {
                    case 1: _columns[c].Moving++; break;
                    case 2: _columns[c].Held++; break;
                    case 3: _columns[c].Unknown++; break;
                }
    }

    /// <summary>Fixed rows at both ends, looking only at the given tile columns.</summary>
    void FindBars(ScrollFrame a, ScrollFrame b, int from, int to, int knownTop, int knownBottom)
    {
        ScrollFrame.Rows(height, (y0, y1) =>
        {
            for (int y = y0; y < y1; y++)
            {
                int m = 0, h = 0, u = 0;
                for (int c = from; c < to; c++) switch (State(y, c)) { case 1: m++; break; case 2: h++; break; case 3: u++; break; }
                (_moving[y], _held[y], _unknown[y]) = (m, h, u);
            }
        });
        int Run(bool top, int known)
        {
            int fixedRows = 0, still = 0, moved = 0, empty = 0, few = (to - from) / 40;
            for (int i = 0, limit = height * 2 / 5; i < limit; i++)
            {
                int y = top ? i : height - 1 - i;
                if (still == i && _moving[y] <= few && _unknown[y] <= Math.Max(few, _held[y])) still++;
                bool frosted = _unknown[y] > (to - from) / 4 && Frosted(a, b, y);
                if (_moving[y] > few || !frosted && _unknown[y] > Math.Max(few, _held[y]))
                {
                    // Behind frosted glass the page moves too, but only as a shadow.
                    if (Pale(a, b, y)) { if (++empty > 48 && i >= known) break; } else if (++moved >= 3) break;
                }
                else if (_held[y] > 0 || frosted) (fixedRows, empty) = (i + 1, 0);
                else if (++empty > 48 && i >= known) break;
            }
            return still >= known ? Math.Max(known, fixedRows) : fixedRows;
        }
        (Top, Bottom) = (Run(top: true, knownTop), Run(top: false, knownBottom));
    }

    /// <summary>True when the row changed only a little.</summary>
    static bool Pale(ScrollFrame a, ScrollFrame b, int y)
    {
        Span<uint> now = b.Row(y), before = a.Row(y);
        for (int x = 0; x < now.Length; x++) if (Distance(now[x], before[x]) > 72) return false;
        return true;
    }

    /// <summary>A half transparent bar: what is behind it shines through, but its own content stays.</summary>
    bool Frosted(ScrollFrame a, ScrollFrame b, int y)
    {
        bool came = y >= First && y < Last;
        if (!came && (y - Shift < First || y - Shift >= Last)) return false;
        Span<uint> now = b.Row(y), before = a.Row(y), content = came ? now : before, there = came ? a.Row(y + Shift) : b.Row(y - Shift);
        long still = 0, shifted = 0;
        for (int x = 0, used = Math.Min(width, matched * tile); x < used; x += 2) { still += Distance(now[x], before[x]); shifted += Distance(content[x], there[x]); }
        return still * 4 < shifted;
    }

    int Noise => Math.Max(1, (height - Top - Bottom) / 100);

    /// <summary>Columns at both edges in which nothing moves with the page although there is something to see.</summary>
    void FindSides(ScrollFrame a, ScrollFrame b)
    {
        (Left, Right, LeftCertain, RightCertain) = (0, width, false, false);
        (int Tiles, bool Certain) Edge(bool left)
        {
            int last = 0, evidence = 0;
            for (int i = 0; i < matched; i++)
            {
                var (moving, held, unknown) = _columns[left ? i : matched - 1 - i];
                if (moving > Noise || unknown > Math.Max(Noise, held)) return evidence >= 12 ? (last, evidence >= 100) : default;
                if (held >= 3 && held >= unknown * 4) (last, evidence) = (i + 1, evidence + held);
            }
            return default;
        }
        var (near, far) = (Edge(left: true), Edge(left: false));
        int start = near.Tiles * tile, end = far.Tiles == 0 ? width : (matched - far.Tiles) * tile;
        if (start > 0) while (start < width && Stays(a, b, start)) start++;
        if (end < width) while (end > 0 && Stays(a, b, end - 1)) end--;
        // The rest must be wide enough to be a page of its own.
        if (end - start < width / 4) return;
        (Left, Right, LeftCertain, RightCertain) = (start, end, near.Certain, far.Certain);
    }

    /// <summary>True when the page moves in one of the tile columns that lie completely between the two places.</summary>
    public bool Moves(int from, int to)
    {
        for (int c = (from + tile - 1) / tile; c < Math.Min(matched, to / tile); c++) if (_columns[c].Moving > Noise) return true;
        return false;
    }

    /// <summary>True when a single pixel column is part of a fixed side column.</summary>
    bool Stays(ScrollFrame a, ScrollFrame b, int x)
    {
        int other = 0, evidence = 0;
        for (int y = Math.Max(First, Top), end = Math.Min(Last, height - Bottom); y < end; y++)
        {
            if (!InBody(y + Shift)) continue;
            uint now = b.Pixels[y * width + x];
            if (!ScrollFrame.Close(now, a.Pixels[y * width + x])) { if (++other > 2) return false; }
            else if (!ScrollFrame.Close(now, a.Pixels[(y + Shift) * width + x])) evidence++;
        }
        return evidence > 2;
    }

    /// <summary>A scroll bar moves against the page, so none of its pixels ever fits after the shift.</summary>
    void FindScrollBar(ScrollFrame a, ScrollFrame b)
    {
        Bar = width;
        for (int x = width - 1, low = width - ScrollFrame.BarZone(width); x >= low; x--)
        {
            int moving = 0, evidence = 0;
            for (int y = Math.Max(First, Top), end = Math.Min(Last, height - Bottom); y < end; y++)
            {
                if (!InBody(y + Shift)) continue;
                uint now = b.Pixels[y * width + x];
                if (!ScrollFrame.Close(now, a.Pixels[(y + Shift) * width + x])) evidence++;
                else if (!ScrollFrame.Close(now, a.Pixels[y * width + x])) moving++;
            }
            // The empty track fits everywhere, so a few rows fit in a scroll bar too.
            if (moving > 2 && moving > evidence * 2) { if (x == width - 1) Bar = null; return; }
            if (evidence > 3) Bar = x;
        }
    }

    /// <summary>What the rows of every tile say, for <see cref="MarkCovered"/>.</summary>
    readonly (int Moving, int Held, int Unknown)[] _kinds = new (int, int, int)[(height + tile - 1) / tile * columns];

    void MarkCovered()
    {
        Array.Clear(Covered);
        int rows = (height + tile - 1) / tile;
        var kinds = _kinds;
        Array.Clear(kinds);
        for (int y = Top; y < height - Bottom; y++)
            for (int c = 0; c < columns; c++)
            {
                ref var k = ref kinds[y / tile * columns + c];
                switch (State(y, c)) { case 1: k.Moving++; break; case 2: k.Held++; break; case 3: k.Unknown++; break; }
            }
        bool Fixed(int r, int c) => r >= 0 && c >= 0 && r < rows && c < columns && kinds[r * columns + c] is var k && k.Held >= Math.Max(2, tile / 5) && k.Moving * 4 <= k.Held && k.Unknown <= k.Held;
        for (int r = 0; r < rows; r++)
        {
            TileSet set = default;
            for (int c = 0; c < columns; c++)
            {
                bool covered = false;
                // The rim of a button and its shadow mix with the page behind them, so the tiles around it are not trusted either.
                for (int i = 0; i < 9 && !covered; i++) covered = Fixed(r + i / 3 - 1, c + i % 3 - 1);
                if (covered || c < Left / tile || c * tile >= Right) set.Set(c);
            }
            for (int y = r * tile, end = Math.Min(height, y + tile); y < end; y++) Covered[y] = set;
        }
        TileSet all = default;
        for (int c = 0; c < columns; c++) all.Set(c);
        Covered.AsSpan(0, Top).Fill(all);
        Covered.AsSpan(height - Bottom, Bottom).Fill(all);
    }

    /// <summary>Width of the moving part in tile columns, with the empty columns around it.</summary>
    int MovingWidth()
    {
        int first = Array.FindIndex(_columns, 0, matched, c => c.Moving > 1), last = Array.FindLastIndex(_columns, matched - 1, matched, c => c.Moving > 1);
        if (first < 0) return 0;
        while (first > 0 && _columns[first - 1].Held < 3) first--;
        while (last < matched - 1 && _columns[last + 1].Held < 3) last++;
        return last - first + 1;
    }

    /// <summary>For a frame whose place was found without the frame before it: only what is known about the layout is fixed.</summary>
    public void Assume(int top, int bottom, int left, int right)
    {
        (Shift, Top, Bottom, Left, Right, Bar) = (height, top, bottom, left, right, width);
        Array.Clear(Covered);
        TileSet sides = default, all = default;
        for (int c = 0; c < columns; c++) { all.Set(c); if (c < left / tile || c * tile >= right) sides.Set(c); }
        for (int y = 0; y < height; y++) Covered[y] = y < top || y >= height - bottom ? all : sides;
    }
}
