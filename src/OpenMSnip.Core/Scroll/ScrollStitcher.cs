using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public enum ScrollStep { Started, Unchanged, Appended, Moved, Lost, LimitReached }

/// <summary>
/// Joins frames of a scrolling area into one long image. It follows the view in both directions from the first frame.
/// Fixed headers, footers, side columns and floating buttons appear once instead of in every part. When the page jumps
/// further than one view, a new piece starts after a thin line, and the line disappears when the gap is seen.
/// Horizontal scrolling uses the same code on turned frames.
/// </summary>
/// <param name="before">Rows at the start of every frame that only help to find the place and are not part of the picture.</param>
/// <param name="after">The same at the end.</param>
public sealed partial class ScrollStitcher(bool horizontal = false, int maxLength = 40_000, long maxPixels = 96_000_000, int before = 0, int after = 0)
{
    /// <summary>Rows of the line between two pieces.</summary>
    const int Gap = 2;
    const uint GapColor = 0xFF9CA3AF;

    /// <summary>New content after a jump. It becomes a piece of the picture once it has been followed for a while.</summary>
    sealed class Chain(ScrollFrame first) { public readonly ScrollStrip Strip = new(); public ScrollFrame Last = first; public int View, Steps; public bool Familiar; }

    /// <summary>A side column at one edge. A weak sign may be an accident, so it has to be seen twice.</summary>
    struct Side
    {
        int _width, _seen;
        public readonly int Width => _seen >= 2 ? _width : 0;

        public void Learn(int width, bool certain, bool moves)
        {
            if (moves) (_width, _seen) = (0, 0);
            else if (width > 0) (_width, _seen) = (Math.Max(_width, width), _seen + (certain ? 2 : 1));
        }
    }

    readonly List<ScrollStrip> _strips = [];
    readonly List<(ScrollStrip Strip, int Start, int End)[]> _history = [];
    readonly Stack<ScrollFrame> _spare = new();
    ScrollMotion? _motion;
    ScrollStrip? _current;
    ScrollFrame? _last, _resting;
    Chain? _chain;
    int _view, _direction, _grown, _pace;
    int _top, _bottom, _left, _right, _bar, _barSeen;
    bool _moved, _openStart, _openEnd;
    Side _near, _far;
    byte[] _signatures = [];

    public bool Horizontal => horizontal;
    /// <summary>True as soon as the page was followed for the first time.</summary>
    public bool HasMoved => _moved;
    public int Width => _last?.Width ?? 0;
    int Height => _last?.Height ?? 0;
    /// <summary>Length of the result along the scroll direction.</summary>
    public int Length => Pieces() is [.., var last] ? last.At + last.To - last.From : 0;
    public bool CanUndo => _history.Count > 0;
    /// <summary>Lines in the result that stand for content which was never seen.</summary>
    public int Gaps => Math.Max(0, _strips.Count - 1);
    /// <summary>True when a side column was left out of the repeated part.</summary>
    public bool HasSideColumn => _left > 0 || _right < Width;
    /// <summary>Rows the page moved with the last accepted frame, positive when scrolling forward. Zero after a jump.</summary>
    public int LastMove { get; private set; }
    /// <summary>First row of the current view inside the result.</summary>
    public int ViewStart => Pieces().Find(p => p.Strip == _current) is { Strip: not null } p ? Math.Clamp(p.At + _view + before - p.From, 0, Math.Max(0, Length - ViewLength)) : 0;
    public int ViewLength => Math.Max(0, Height - before - after);
    /// <summary>Length of the part that really scrolls.</summary>
    public int BodyLength => Math.Max(1, Height - _top - _bottom);

    public ScrollStep Add(Bitmap image, bool active = true, bool part = true)
    {
        ScrollStep step;
        // SAFETY: a picture has this many bytes and lives until KeepAlive.
        unsafe { step = Add(new ReadOnlySpan<byte>((void*)image.Address, image.RowBytes * image.Height), image.Width, image.Height, image.RowBytes, active, part); }
        // The memory belongs to the picture, which must not be collected while it is read.
        GC.KeepAlive(image);
        return step;
    }

    /// <summary>Takes the next frame, 4 bytes for each pixel.</summary>
    /// <param name="active">False while the user does nothing: what changes then is an advertisement or a new message, not a scrolled page.</param>
    /// <param name="part">True when a new part begins, which is what "undo" takes back.</param>
    public ScrollStep Add(ReadOnlySpan<byte> pixels, int width, int height, int rowBytes, bool active = true, bool part = true)
    {
        var frame = _spare.TryPop(out var used) ? used : new ScrollFrame(width, height, horizontal);
        if (_last is not null && (horizontal ? (height, width) : (width, height)) != (_last.Width, _last.Height)) { _spare.Push(frame); return ScrollStep.Lost; }
        frame.Read(pixels, rowBytes);
        LastMove = 0;
        if (_last is null) { Begin(frame); return ScrollStep.Started; }
        if (!active)
        {
            // The page may have changed before the user started. Then the picture begins with what is there now.
            Release(_resting);
            _resting = null;
            if (_moved || frame.Pixels.AsSpan().SequenceEqual(_last.Pixels)) _spare.Push(frame); else _resting = frame;
            return ScrollStep.Unchanged;
        }
        if (_resting is { } resting)
        {
            _resting = null;
            if (Follow(resting, frame) is not { } way) _spare.Push(resting);
            else if (way == 0) { _spare.Push(resting); _resting = frame; return ScrollStep.Unchanged; }
            else { _spare.Push(_last); Begin(resting); return Advance(frame, Follow(resting, frame) ?? way, part); }
        }
        if (_current is not null && Follow(_last, frame) is { } shift)
        {
            DropChain();
            return Advance(frame, shift, part);
        }
        return Search(frame, part);
    }

    void Release(ScrollFrame? frame) { if (frame is not null) _spare.Push(frame); }
    void Replace(ScrollFrame frame) { Release(_last); _last = frame; }
    void DropChain() { Release(_chain?.Last); _chain = null; }

    void Begin(ScrollFrame frame)
    {
        _last = frame;
        _motion = new ScrollMotion(frame.Width, frame.Height, frame.Tile, frame.Columns, frame.Matched);
        (_left, _right, _bar, _near, _far) = (0, frame.Width, frame.Width, default, default);
        _strips.Clear();
        _strips.Add(_current = new ScrollStrip());
        _view = 0;
        _motion.Assume(0, 0, 0, frame.Width);
        Write(_current, 0, frame, true, true);
    }

    /// <summary>How far the page moved between two frames. Zero when it rests, null when it is not certain.</summary>
    int? Follow(ScrollFrame a, ScrollFrame b)
    {
        if (a.Pixels.AsSpan().SequenceEqual(b.Pixels)) return 0;
        var (changed, resting) = _motion!.Hold(a, b);
        if (changed == 0) return 0;
        int height = a.Height;
        var known = (_top, _bottom, _left, _right);
        var places = b.Places(a.Signature, height, 0, height, Math.Clamp(height / 12, Math.Min(12, height), 120), ulong.MaxValue, 360);
        if (_motion.Choose(a, b, places, changed, _pace) is { } shift && _motion.Measure(a, b, shift, known)) return shift;
        if (_motion.Choose(a, b, b.SoftPlaces(a, _top, height - _bottom, Bands(a.Width)), changed, _pace) is { } soft && _motion.Measure(a, b, soft, known)) return soft;
        if (resting) return 0;
        if (_motion.ChooseLoosely(a, b, places) is not { } about) return null;
        _motion.Assume(_top, _bottom, _left, _right);
        return about;
    }

    ScrollStep Advance(ScrollFrame frame, int shift, bool part)
    {
        // The first step decides about headers and side columns, but a very small one shows too little of them. The next frame shows more.
        if (!_moved && shift != 0 && Math.Abs(shift) < Math.Min(8, frame.Height / 16)) { _spare.Push(frame); return ScrollStep.Unchanged; }
        LastMove = shift;
        if (shift == 0) { Replace(frame); return ScrollStep.Unchanged; }
        (_moved, _pace) = (true, shift);
        Learn(_last!);
        Cover(_current!, _view, _last!);
        _view += shift;
        _direction = Math.Sign(shift);
        var result = ScrollStep.Moved;
        bool ahead = _view > _current!.End, behind = _view + frame.Height < _current.Start;
        if (ahead || behind)
        {
            // Only after several undos: the view is somewhere beyond the end. Going on there leaves a gap, going back does not.
            if (ahead == shift > 0) result = Open(new ScrollStrip(), 0, frame, ahead);
        }
        else if (Room(_current, _view, frame.Height, shift < 0, shift > 0) is var room && room < 0) result = ScrollStep.LimitReached;
        else
        {
            if (room > 0 && (part || _history.Count == 0 || _grown != _direction)) Remember();
            Write(_current, _view, frame, shift < 0, shift > 0);
            if (room > 0)
            {
                (_grown, result) = (_direction, ScrollStep.Appended);
                // The page went on after its supposed end, as a list does that loads more.
                if (shift > 0) _openEnd = false; else _openStart = false;
            }
        }
        Replace(frame);
        if (result == ScrollStep.Appended && _strips.Count > 1) Connect(frame);
        return result;
    }

    /// <summary>Rows that writing the view would add, or -1 when the picture is full.</summary>
    int Room(ScrollStrip strip, int view, int height, bool up, bool down)
    {
        int added = (up ? Math.Max(0, strip.Start - view) : 0) + (down ? Math.Max(0, view + height - strip.End) : 0);
        return added > 0 && Length + added > Limit ? -1 : added;
    }

    int Limit => (int)Math.Min(maxLength, maxPixels / Math.Max(1, Width));

    /// <summary>Notes what the last step showed about the parts that do not scroll.</summary>
    void Learn(ScrollFrame older)
    {
        (_top, _bottom) = (_motion!.Top, _motion.Bottom);
        _near.Learn(_motion.Left, _motion.LeftCertain, _motion.Moves(0, _left));
        _far.Learn(older.Width - _motion.Right, _motion.RightCertain, _motion.Moves(_right, older.Width));
        if ((_left, _right) != (_near.Width, older.Width - _far.Width))
        {
            (_left, _right) = (_near.Width, older.Width - _far.Width);
            KeepSides(older);
        }
        if (_motion.Bar is not { } bar) _barSeen = int.MinValue / 2;
        else if (bar < older.Width)
        {
            if (_barSeen++ == 0 || bar < _bar) { _bar = Math.Min(_bar, bar); KeepSides(older); }
        }
    }

    // ---- writing ----

    /// <summary>What the older frame showed at fixed places was never the page, so those places wait for better content.</summary>
    void Cover(ScrollStrip strip, int view, ScrollFrame older)
    {
        var motion = _motion!;
        ScrollFrame.Rows(older.Height, (from, to) =>
        {
            Span<byte> counts = stackalloc byte[older.Columns];
            for (int y = from; y < to; y++)
            {
                if (motion.Covered[y].IsEmpty() || !strip.Contains(view + y)) continue;
                var row = strip[view + y];
                ScrollFrame.Differences(row.Pixels, older.Row(y), older.Tile, counts);
                bool all = true;
                for (int c = 0; c < counts.Length; c++)
                {
                    if (motion.Covered[y].Has(c) && counts[c] <= older.Tile / 16) row.Covered.Set(c);
                    all &= row.Covered.Has(c);
                }
                row.Fixed = all && (y < motion.Top || y >= older.Height - motion.Bottom);
                if (motion.Left > 0 && Same(counts, older.Tile, 0, motion.Left)) row.Left = motion.Left;
                if (motion.Right < older.Width && Same(counts, older.Tile, motion.Right + older.Tile - 1, older.Width)) row.Right = older.Width - motion.Right;
            }
        });
    }

    static bool Same(ReadOnlySpan<byte> counts, int tile, int from, int to) => counts[(from / tile)..(to / tile)].IndexOfAnyInRange((byte)(tile / 16 + 1), byte.MaxValue) < 0;

    /// <summary>Puts the frame into the strip. "up" and "down" allow it to grow at that end.</summary>
    void Write(ScrollStrip strip, int view, ScrollFrame frame, bool up, bool down)
    {
        var motion = _motion!;
        int from = strip.Start, to = strip.End, height = frame.Height;
        if (strip.Count == 0) from = to = view;
        int start = up ? Math.Min(view, from) : from, end = down ? Math.Max(view + height, to) : to;
        // Whoever goes furthest shows the header and footer that the picture ends with.
        bool first = up && view <= from, last = down && view + height >= to;
        strip.Extend(start, end);
        ScrollFrame.Rows(height, (y0, y1) =>
        {
            Span<byte> counts = stackalloc byte[frame.Columns];
            for (int y = y0; y < y1; y++)
            {
                int at = view + y;
                if (at < start || at >= end) continue;
                if (at >= from && at < to) { Improve(strip[at], frame, y, y < motion.Top ? first : y >= height - motion.Bottom ? last : first || last, counts); continue; }
                var row = new ScrollRow(frame.Row(y).ToArray())
                {
                    Covered = motion.Covered[y], Fixed = y < motion.Top || y >= height - motion.Bottom, Left = motion.Left, Right = frame.Width - motion.Right,
                    Moved = motion.Changed(y),
                };
                frame.Bandwise(y).CopyTo(row.Signature);
                strip.Set(at, row);
            }
        });
    }

    /// <summary>Replaces covered places as soon as the page is seen there, and the page itself where it has changed, such as a picture that was still loading.</summary>
    void Improve(ScrollRow row, ScrollFrame frame, int y, bool outermost, Span<byte> counts)
    {
        var motion = _motion!;
        bool changed = false;
        int tile = frame.Tile;
        ref var covered = ref motion.Covered[y];
        ScrollFrame.Differences(row.Pixels, frame.Row(y), tile, counts);
        for (int c = 0; c < counts.Length; c++)
        {
            bool now = covered.Has(c);
            if (row.Covered.Has(c))
            {
                if (now && !outermost) continue;
                if (!now) row.Covered.Clear(c);
            }
            else if (now || counts[c] == 0 || !motion.Fits(y, c)) continue;
            CopyTile(frame.Row(y), row.Pixels, c, tile);
            changed = true;
        }
        if (row.Fixed && y >= motion.Top && y < frame.Height - motion.Bottom) row.Fixed = false;
        if (row.Left > 0 && !row.Covered.Has(0) && !row.Covered.Has(row.Left / tile / 2)) row.Left = 0;
        if (row.Right > 0 && !row.Covered.Has(frame.Columns - 1) && !row.Covered.Has((frame.Width - row.Right / 2) / tile)) row.Right = 0;
        row.Moved |= motion.Changed(y);
        if (changed) row.Describe();
    }

    static void CopyTile(ReadOnlySpan<uint> from, Span<uint> to, int column, int tile)
    {
        int x = column * tile, n = Math.Min(tile, to.Length - x);
        from.Slice(x, n).CopyTo(to[x..]);
    }

    /// <summary>The picture ends with what the screen shows now, for example images that have loaded since the last step.</summary>
    void Settle()
    {
        if (_current is not { } strip || _last is not { } frame || !_moved && _motion is null) return;
        Span<byte> counts = stackalloc byte[frame.Columns];
        for (int y = 0; y < frame.Height; y++)
        {
            if (!strip.Contains(_view + y)) continue;
            var row = strip[_view + y];
            ScrollFrame.Differences(row.Pixels, frame.Row(y), frame.Tile, counts);
            for (int c = 0; c < counts.Length; c++) if (counts[c] > 0 && !_motion!.Covered[y].Has(c)) CopyTile(frame.Row(y), row.Pixels, c, frame.Tile);
        }
    }

    // ---- after a jump ----

    ScrollStep Search(ScrollFrame frame, bool part)
    {
        if (Recall(frame, _strips, out bool familiar) is { } known)
        {
            DropChain();
            _moved = true;
            (_current, _view) = known;
            _motion!.Assume(_top, _bottom, _left, _right);
            int room = Room(_current, _view, frame.Height, true, true);
            if (room > 0) Remember();
            Write(_current, _view, frame, room > 0, room > 0);
            Replace(frame);
            if (room > 0 && _strips.Count > 1) Connect(frame);
            return room > 0 ? ScrollStep.Appended : ScrollStep.Moved;
        }
        if (_chain is null || Follow(_chain.Last, frame) is not { } shift)
        {
            DropChain();
            _chain = new Chain(frame) { Familiar = familiar };
            _motion!.Assume(_top, _bottom, _left, _right);
            Write(_chain.Strip, 0, frame, true, true);
            return ScrollStep.Lost;
        }
        var chain = _chain;
        if (shift != 0)
        {
            Cover(chain.Strip, chain.View, chain.Last);
            chain.View += shift;
            chain.Steps++;
            chain.Familiar |= familiar;
            Write(chain.Strip, chain.View, frame, shift < 0, shift > 0);
        }
        Release(chain.Last);
        chain.Last = frame;
        int way = Math.Abs(chain.View);
        // One strange frame may be a menu or a window in front. Two steps in one direction are a page.
        if (chain.Steps < 2 || way * 3 < frame.Height || chain.Familiar && way < frame.Height) return ScrollStep.Lost;
        _chain = null;
        _moved = true;
        Learn(frame);
        // The jump went on in the direction in which the picture was growing, unless the view was not at that end.
        bool after = _current is { } old && _direction != 0 && (_direction > 0 ? _view + frame.Height >= old.End : _view <= old.Start) ? _direction > 0 : chain.View > 0;
        var result = Open(chain.Strip, chain.View, frame, after);
        Replace(frame);
        return result;
    }

    /// <summary>Starts a new piece next to the current one.</summary>
    ScrollStep Open(ScrollStrip strip, int view, ScrollFrame frame, bool after)
    {
        if (Length + Gap + Math.Max(strip.Count, frame.Height) > Limit) return ScrollStep.LimitReached;
        Remember();
        if (strip.Count == 0) Write(strip, view, frame, true, true);
        int at = _current is null ? after ? _strips.Count - 1 : 0 : _strips.IndexOf(_current);
        _strips.Insert(after ? at + 1 : Math.Max(0, at), strip);
        (_current, _view) = (strip, view);
        _direction = after ? 1 : -1;
        _grown = 0;
        return ScrollStep.Appended;
    }

    /// <summary>Closes the gap to another piece when the frame shows a part of it too.</summary>
    void Connect(ScrollFrame frame)
    {
        foreach (var other in _strips.Where(s => s != _current).ToArray())
        {
            if (Recall(frame, [other], out _) is not var (strip, view)) continue;
            int i = _strips.IndexOf(_current!), k = _strips.IndexOf(strip);
            var joined = Join(_current!, strip, view - _view);
            _strips[Math.Min(i, k)] = joined;
            _strips.RemoveAt(Math.Max(i, k));
            _current = joined;
            Write(joined, _view, frame, false, false);
        }
    }

    /// <summary>One strip out of two. Row y of the first is row y + offset of the second.</summary>
    static ScrollStrip Join(ScrollStrip a, ScrollStrip b, int offset)
    {
        var joined = new ScrollStrip();
        joined.Extend(Math.Min(a.Start, b.Start - offset), Math.Max(a.End, b.End - offset));
        for (int y = joined.Start; y < joined.End; y++)
        {
            ScrollRow? p = a.Contains(y) ? a[y] : null, q = b.Contains(y + offset) ? b[y + offset] : null;
            joined.Set(y, (p is null || p.Fixed && q is { Fixed: false } ? q : p)!);
        }
        return joined;
    }

    /// <summary>Finds the frame anywhere in the pieces. "familiar" tells that parts of it were seen before although no place is certain.</summary>
    (ScrollStrip Strip, int View)? Recall(ScrollFrame frame, IReadOnlyList<ScrollStrip> strips, out bool familiar)
    {
        familiar = false;
        ulong bands = Bands(frame.Width);
        int height = frame.Height, bottom = Math.Max(_top + 1, height - _bottom), overlap = Math.Clamp((bottom - _top) / 6, Math.Min(12, height), 240);
        List<(ScrollStrip Strip, int View, float Score)> found = [];
        foreach (var strip in strips)
        {
            int size = strip.Count * ScrollFrame.Bands;
            if (_signatures.Length < size) _signatures = new byte[size * 3 / 2];
            for (int y = strip.Start; y < strip.End; y++) ((ReadOnlySpan<byte>)strip[y].Signature).CopyTo(_signatures.AsSpan((y - strip.Start) * ScrollFrame.Bands));
            foreach (int place in frame.Places(_signatures, strip.Count, _top, bottom, Math.Min(overlap, strip.Count), bands, 160))
            {
                var (fits, not, possible) = _motion!.Check(strip, strip.Start + place, frame, _top, bottom, _left, _right);
                familiar |= fits >= 24 && fits * 3 > not;
                if (possible) found.Add((strip, strip.Start + place, (fits - 3f * not) / (fits + not + 12)));
            }
        }
        if (found.Count == 0) return null;
        var best = found.MaxBy(f => f.Score);
        // The same passage twice on a page: better no place than a wrong one.
        return found.Exists(f => (f.Strip != best.Strip || Math.Abs(f.View - best.View) > 1) && f.Score > best.Score - 0.06f) ? null : (best.Strip, best.View);
    }

    /// <summary>The bands outside of the side columns.</summary>
    ulong Bands(int width)
    {
        ulong bands = 0;
        int used = Math.Max(1, width - ScrollFrame.BarZone(width));
        for (int b = 0; b < ScrollFrame.Bands; b++) if (b * used / ScrollFrame.Bands >= _left && (b + 1) * used / ScrollFrame.Bands <= _right) bands |= 1UL << b;
        return bands;
    }

    // ---- undo ----

    void Remember()
    {
        _history.Add([.. _strips.Select(s => (s, s.Start, s.End))]);
        if (_history.Count > 400) _history.RemoveAt(0);
    }

    /// <summary>Removes the part added last. Scrolling over it again adds it anew.</summary>
    public bool Undo()
    {
        if (_history is not [.., var state]) return false;
        _history.RemoveAt(_history.Count - 1);
        _strips.Clear();
        foreach (var (strip, start, end) in state) { strip.Trim(start, end); _strips.Add(strip); }
        DropChain();
        _grown = 0;
        (_openStart, _openEnd) = (false, false);
        if (_current is null || !_strips.Contains(_current))
        {
            _current = null;
            if (Recall(_last!, _strips, out _) is { } place) (_current, _view) = place;
        }
        return true;
    }
}
