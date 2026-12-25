using System.Collections.Immutable;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>Ordered marks with 100 steps of snapshot undo. Snapshots share unchanged marks.</summary>
public sealed class AnnotationDocument
{
    public const int MaxHistory = 100;

    readonly List<ImmutableList<Annotation>> _undo = [];
    readonly List<ImmutableList<Annotation>> _redo = [];
    ImmutableList<Annotation>? _pending;

    public ImmutableList<Annotation> Items { get; private set; } = [];
    public bool IsEmpty => Items.IsEmpty;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The marks together with their history, for a picture that can be edited again later.</summary>
    public sealed record State(ImmutableList<Annotation> Items, ImmutableArray<ImmutableList<Annotation>> Undo, ImmutableArray<ImmutableList<Annotation>> Redo);

    public State Save() => new(Items, [.. _undo], [.. _redo]);

    public void Restore(State state)
    {
        (_pending, Items) = (null, state.Items);
        _undo.Clear(); _undo.AddRange(state.Undo);
        _redo.Clear(); _redo.AddRange(state.Redo);
    }

    public int NextStepNumber()
    {
        int last = 0;
        foreach (var item in Items) if (item is Annotation.Step step) last = Math.Max(last, step.Number);
        return last + 1;
    }

    /// <summary>Groups every change until commit into one undo step (one drag = one undo).</summary>
    public void Begin() => _pending = Items;

    public void Commit()
    {
        if (_pending is not { } before) return;
        _pending = null;
        if (!before.SequenceEqual(Items)) Push(before);
    }

    public void Rollback()
    {
        if (_pending is not { } before) return;
        _pending = null;
        Items = before;
    }

    public void Add(Annotation a)
    {
        if (a.IsTrivial) return;
        Push(Items);
        Items = Items.Add(a);
    }

    /// <summary>Replaces a mark. Recorded as one step unless a transaction is open.</summary>
    public void Replace(int index, Annotation a)
    {
        if (index < 0 || index >= Items.Count || Items[index].Equals(a)) return;
        if (_pending is null) Push(Items);
        Items = Items.SetItem(index, a);
    }

    public void AddRange(IEnumerable<Annotation> marks)
    {
        var list = marks.Where(a => !a.IsTrivial).ToList();
        if (list.Count == 0) return;
        Push(Items);
        Items = Items.AddRange(list);
    }

    public void RemoveAt(int index)
    {
        if (index < 0 || index >= Items.Count) return;
        Push(Items);
        Items = Items.RemoveAt(index);
    }

    /// <summary>Moves a mark one place up or down in the pile, or to its end. Returns where it is now.</summary>
    public int Reorder(int index, bool forward, bool toEnd = false)
    {
        int to = Math.Clamp(toEnd ? forward ? Items.Count - 1 : 0 : index + (forward ? 1 : -1), 0, Math.Max(0, Items.Count - 1));
        if (index < 0 || index >= Items.Count || to == index) return index;
        Push(Items);
        Items = Items.RemoveAt(index).Insert(to, Items[index]);
        return to;
    }

    public void Clear()
    {
        if (Items.IsEmpty) return;
        Push(Items);
        Items = [];
    }

    /// <summary>Moves every mark with the region below it. The history moves too, so that undo puts marks back where they belong now.</summary>
    public void MoveAll(float dx, float dy)
    {
        if (dx == 0 && dy == 0) return;
        // Snapshots share marks, so each one is moved once.
        var moved = new Dictionary<Annotation, Annotation>(ReferenceEqualityComparer.Instance);
        Annotation One(Annotation a) => moved.TryGetValue(a, out var m) ? m : moved[a] = a.Translate(dx, dy);
        ImmutableList<Annotation> Move(ImmutableList<Annotation> marks) => marks.IsEmpty ? marks : [.. marks.Select(One)];
        Items = Move(Items);
        _pending = _pending is { } before ? Move(before) : null;
        for (int i = 0; i < _undo.Count; i++) _undo[i] = Move(_undo[i]);
        for (int i = 0; i < _redo.Count; i++) _redo[i] = Move(_redo[i]);
    }

    /// <summary>Adds an offset copy kept inside the bounds. A copied step gets the next number.</summary>
    public int? PasteCopy(Annotation source, Rect? within = null, float dx = 16, float dy = 16)
    {
        if (source.IsTrivial) return null;
        var copy = ((source is Annotation.Step step ? step with { Number = NextStepNumber() } : source) with { Id = Guid.NewGuid() }).Translate(dx, dy);
        if (within is { Width: >= 8, Height: >= 8 } limit)
        {
            var b = copy.Bounds;
            float fx = b.Right > limit.Right ? limit.Right - b.Right : 0, fy = b.Bottom > limit.Bottom ? limit.Bottom - b.Bottom : 0;
            if (b.X + fx < limit.X) fx = limit.X - b.X;
            if (b.Y + fy < limit.Y) fy = limit.Y - b.Y;
            copy = copy.Translate(fx, fy);
        }
        Push(Items);
        Items = Items.Add(copy);
        return Items.Count - 1;
    }

    /// <summary>Topmost mark that can be moved; the selected mark wins anywhere inside its box.</summary>
    public int? HitMoveIndex(Point p, int? selected, ToolKind? tool, bool ctrl, float tolerance = 7)
    {
        if (selected is { } s && s < Items.Count && Items[s].CanGrab(tool, true, ctrl) && Items[s].HitMoveTarget(p, true, tolerance)) return s;
        for (int i = Items.Count - 1; i >= 0; i--)
            if (Items[i].CanGrab(tool, i == selected, ctrl) && Items[i].HitMoveTarget(p, i == selected, tolerance)) return i;
        return null;
    }

    public bool Undo() => Step(_undo, _redo);
    public bool Redo() => Step(_redo, _undo);

    bool Step(List<ImmutableList<Annotation>> from, List<ImmutableList<Annotation>> to)
    {
        if (from.Count == 0) return false;
        to.Add(Items);
        Items = from[^1];
        from.RemoveAt(from.Count - 1);
        return true;
    }

    void Push(ImmutableList<Annotation> snapshot)
    {
        _undo.Add(snapshot);
        if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>
    /// Erases along a segment. Pen and highlighter strokes are cut where the eraser passes; other marks are removed whole.
    /// Wrap a drag in Begin/Commit so it undoes as one step.
    /// </summary>
    public bool Erase(Point a, Point b, float radius)
    {
        float r = MathF.Max(4, radius);
        var swept = Geometry.Normalized(a, b).Inflate(0.5f);
        // The eraser runs with every move of the pointer and mostly touches nothing, so the list is only built when it does.
        ImmutableList<Annotation>.Builder? next = null;
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            List<ImmutableArray<Point>>? parts = null;
            bool hit = item is Annotation.Freehand stroke
                ? (parts = Split(stroke.Points.AsSpan(), a, b, r + 0.5f * (stroke.Kind == ToolKind.Pen ? item.Style.LineWidth : item.Style.HighlighterWidth))) is not null
                : item.Bounds.Inflate(r + 2).Intersects(swept) && Touches(item, a, b, r);
            if (!hit) { next?.Add(item); continue; }
            if (next is null) { next = ImmutableList.CreateBuilder<Annotation>(); next.AddRange(Items.GetRange(0, i)); }
            for (int n = 0; n < (parts?.Count ?? 0); n++) next.Add(((Annotation.Freehand)item) with { Id = n == 0 ? item.Id : Guid.NewGuid(), Points = parts![n] });
        }
        if (next is null) return false;
        if (_pending is null) Push(Items);
        Items = next.ToImmutable();
        return true;
    }

    /// <summary>A quick move of the pointer jumps over small marks, so the way in between is probed as well.</summary>
    static bool Touches(Annotation item, Point a, Point b, float radius)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Geometry.Distance(a, b) / MathF.Max(3, radius * 0.5f)));
        for (int i = 0; i <= steps; i++) if (item.HitTest(new Point(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps), radius)) return true;
        return false;
    }

    /// <summary>Remaining pieces, or null when the eraser does not touch the stroke.</summary>
    static List<ImmutableArray<Point>>? Split(ReadOnlySpan<Point> pts, Point a, Point b, float radius)
    {
        if (pts.Length < 2 || !Geometry.Bounds(pts, radius).Intersects(Geometry.Normalized(a, b).Inflate(0.5f))) return null;
        var parts = new List<ImmutableArray<Point>>();
        var current = ImmutableArray.CreateBuilder<Point>(pts.Length);
        bool erased = false;
        void Visit(Point p)
        {
            if (Geometry.DistanceToSegment(p, a, b) > radius) { current.Add(p); return; }
            erased = true;
            if (current.Count >= 2) parts.Add(current.ToImmutable());
            current.Clear();
        }
        Visit(pts[0]);
        for (int i = 0; i + 1 < pts.Length; i++)
        {
            // Long segments are subdivided so a fast stroke can be cut in the middle.
            int sub = Math.Max(1, (int)MathF.Ceiling(Geometry.Distance(pts[i], pts[i + 1]) / 4));
            for (int s = 1; s <= sub; s++)
                Visit(new Point(pts[i].X + (pts[i + 1].X - pts[i].X) * s / sub, pts[i].Y + (pts[i + 1].Y - pts[i].Y) * s / sub));
        }
        if (current.Count >= 2) parts.Add(current.ToImmutable());
        return erased ? parts : null;
    }
}
