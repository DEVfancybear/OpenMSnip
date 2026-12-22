using System.Collections.Immutable;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>A piece of the recording that is kept. Times are milliseconds of the recording.</summary>
public readonly record struct ClipPart(long Start, long End)
{
    public long Length => End - Start;
}

/// <summary>Everything the clip editor can change and undo. The crop is relative to the picture (0 to 1).</summary>
public sealed record ClipState(ImmutableArray<ClipPart> Parts, int Selected, double Speed = 1, bool Sound = true, Rect? Crop = null)
{
    /// <summary>Kept time before the speed is applied.</summary>
    public long Length => Parts.Sum(p => p.Length);

    /// <summary>Start of a part on the time line of the result.</summary>
    public long Offset(int part) { long at = 0; for (int i = 0; i < part; i++) at += Parts[i].Length; return at; }

    /// <summary>The part at a position of the time line. A cut belongs to the part after it.</summary>
    public int PartAt(long position)
    {
        int i = 0;
        for (long at = 0; i < Parts.Length - 1 && position >= at + Parts[i].Length; i++) at += Parts[i].Length;
        return i;
    }

    public long SourceAt(long position)
    {
        int i = PartAt(position);
        return Math.Clamp(Parts[i].Start + position - Offset(i), Parts[i].Start, Parts[i].End);
    }

    public bool Equals(ClipState? o) => o is not null && Selected == o.Selected && Speed == o.Speed && Sound == o.Sound && Crop == o.Crop && Parts.AsSpan().SequenceEqual(o.Parts.AsSpan());
    public override int GetHashCode() => HashCode.Combine(Parts.Length, Selected, Speed, Sound, Crop);
}

/// <summary>The changes to a clip with undo. One drag is one step.</summary>
public sealed class ClipEdit
{
    public const int LeastPart = 120, MaxHistory = 60;
    /// <summary>Smallest side of the crop, as a part of the picture.</summary>
    public const float LeastCrop = 0.08f;

    readonly long _length;
    readonly ClipState _first;
    readonly List<ClipState> _undo = [], _redo = [];
    ClipState? _before;

    public ClipEdit(long length)
    {
        _length = Math.Max(1, length);
        State = _first = new ClipState([new ClipPart(0, _length)], 0);
    }

    public ClipState State { get; private set; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool IsChanged => !Same(State, _first);

    /// <summary>Changes until <see cref="Commit"/> become one undo step.</summary>
    public void Begin() => _before ??= State;

    public void Commit()
    {
        if (_before is not { } before) return;
        _before = null;
        if (!Same(before, State)) Push(before);
    }

    /// <summary>Which part is chosen is no change of the clip.</summary>
    static bool Same(ClipState a, ClipState b) => (a with { Selected = b.Selected }).Equals(b);

    void Push(ClipState before)
    {
        _undo.Add(before);
        if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
        _redo.Clear();
    }

    void Change(ClipState next)
    {
        if (_before is null && !Same(next, State)) Push(State);
        State = next;
    }

    public void Undo() => Move(_undo, _redo);
    public void Redo() => Move(_redo, _undo);

    void Move(List<ClipState> from, List<ClipState> to)
    {
        Commit();
        if (from.Count == 0) return;
        to.Add(State);
        State = from[^1];
        from.RemoveAt(from.Count - 1);
    }

    /// <summary>Back to the whole recording. This too can be undone.</summary>
    public void Reset() => Change(_first);

    public void SetSpeed(double speed) => Change(State with { Speed = speed });
    public void SetSound(bool on) => Change(State with { Sound = on });

    /// <summary>A crop of nearly the whole picture is none.</summary>
    public void SetCrop(Rect? crop) => Change(State with { Crop = crop is { } c ? Limit(c) : null });

    public static Rect? Limit(Rect c)
    {
        float w = Math.Clamp(c.Width, LeastCrop, 1), h = Math.Clamp(c.Height, LeastCrop, 1);
        return w > 0.995f && h > 0.995f ? null : new Rect(Math.Clamp(c.X, 0, 1 - w), Math.Clamp(c.Y, 0, 1 - h), w, h);
    }

    /// <summary>Choosing a part is not an undo step.</summary>
    public void Select(int part) => State = State with { Selected = Math.Clamp(part, 0, State.Parts.Length - 1) };

    /// <summary>Cuts at a position of the time line and selects the part after the cut. False when a piece would get too short.</summary>
    public bool Split(long position)
    {
        int i = State.PartAt(position);
        var part = State.Parts[i];
        long at = State.SourceAt(position);
        if (at - part.Start < LeastPart || part.End - at < LeastPart) return false;
        Change(State with { Parts = State.Parts.SetItem(i, part with { End = at }).Insert(i + 1, part with { Start = at }), Selected = i + 1 });
        return true;
    }

    /// <summary>Removes the selected part. False when it is the only one.</summary>
    public bool Delete()
    {
        if (State.Parts.Length < 2) return false;
        var parts = State.Parts.RemoveAt(State.Selected);
        Change(State with { Parts = parts, Selected = Math.Min(State.Selected, parts.Length - 1) });
        return true;
    }

    /// <summary>Moves one end of a part. What was cut away can be pulled back, up to the neighbour.</summary>
    public void Trim(int part, bool start, long time)
    {
        var parts = State.Parts;
        var p = parts[part];
        long least = Math.Min(LeastPart, p.Length);
        p = start
            ? p with { Start = Math.Clamp(time, part == 0 ? 0 : parts[part - 1].End, p.End - least) }
            : p with { End = Math.Clamp(time, p.Start + least, part == parts.Length - 1 ? _length : parts[part + 1].Start) };
        Change(State with { Parts = parts.SetItem(part, p), Selected = part });
    }
}
