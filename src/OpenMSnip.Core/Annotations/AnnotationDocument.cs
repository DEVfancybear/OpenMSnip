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

    public int NextStepNumber() => Items.Where(a => a.Tool == ToolKind.Step).Select(a => a.Number).DefaultIfEmpty(0).Max() + 1;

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
        var copy = (source with { Id = Guid.NewGuid(), Number = source.Tool == ToolKind.Step ? NextStepNumber() : source.Number }).Translate(dx, dy);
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
        int steps = Math.Max(1, (int)MathF.Ceiling(Geometry.Distance(a, b) / MathF.Max(3, r * 0.5f)));
        var probes = Enumerable.Range(0, steps + 1).Select(i => new Point(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps)).ToArray();
        var next = ImmutableList.CreateBuilder<Annotation>();
        bool changed = false;
        foreach (var item in Items)
        {
            if (item.IsStroke)
            {
                float width = item.Tool == ToolKind.Pen ? item.Style.LineWidth : item.Style.HighlighterWidth;
                var parts = Split(item.Points, a, b, r + width * 0.5f);
                if (parts is null) { next.Add(item); continue; }
                changed = true;
                for (int i = 0; i < parts.Count; i++)
                    next.Add(item with { Id = i == 0 ? item.Id : Guid.NewGuid(), Points = parts[i] });
            }
            else if (item.Bounds.Inflate(r + 2).Intersects(Geometry.Normalized(a, b).Inflate(0.5f)) && probes.Any(p => item.HitTest(p, r))) changed = true;
            else next.Add(item);
        }
        if (!changed) return false;
        if (_pending is null) Push(Items);
        Items = next.ToImmutable();
        return true;
    }

    /// <summary>Remaining pieces, or null when the eraser does not touch the stroke.</summary>
    static List<ImmutableArray<Point>>? Split(ImmutableArray<Point> pts, Point a, Point b, float radius)
    {
        if (pts.Length < 2 || !Geometry.Bounds(pts, radius).Intersects(Geometry.Normalized(a, b).Inflate(0.5f))) return null;
        var parts = new List<ImmutableArray<Point>>();
        var current = ImmutableArray.CreateBuilder<Point>();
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
