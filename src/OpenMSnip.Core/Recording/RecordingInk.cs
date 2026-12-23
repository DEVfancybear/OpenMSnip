using System.Collections.Immutable;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>A mark drawn over a running recording. "Changed" is when it was finished; from then on a fading mark gets old.</summary>
public sealed record InkMark(Annotation Shape, bool Fades, long Changed);

/// <summary>The marks of a recording with undo. Marks that have faded away are gone for good and are not brought back by undo.</summary>
public sealed class RecordingInk
{
    public const int FadeMilliseconds = 2600, FadeTail = 850, MaxMarks = 80, MaxHistory = 40;
    public const float LeastWidth = 2, MostWidth = 12;
    public static readonly float[] Widths = [2.5f, 4, 6.5f];
    /// <summary>In the order of the keys 1 to 8.</summary>
    public static readonly ToolKind[] Tools = [ToolKind.Pen, ToolKind.Highlighter, ToolKind.Arrow, ToolKind.Rect, ToolKind.Ellipse, ToolKind.Step, ToolKind.Text, ToolKind.Spotlight];

    readonly List<ImmutableList<InkMark>> _undo = [], _redo = [];

    public ImmutableList<InkMark> Marks { get; private set; } = [];
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int NextStep => Marks.Select(m => m.Shape).OfType<Annotation.Step>().Select(s => s.Number).DefaultIfEmpty(0).Max() + 1;

    static bool Alive(InkMark m, long now) => !m.Fades || now - m.Changed <= FadeMilliseconds;

    public static float Opacity(InkMark m, long now) =>
        !m.Fades ? 1 : Math.Clamp((FadeMilliseconds - (now - m.Changed)) / (float)FadeTail, 0, 1);

    /// <summary>Too small to be meant, like the trace of a click.</summary>
    static bool Accidental(Annotation a) => a switch
    {
        Annotation.Step => false, Annotation.Label l => string.IsNullOrWhiteSpace(l.Text), Annotation.Freehand f => f.Points.Length < 2,
        Annotation.Line l => Geometry.Distance(l.Start, l.End) < 6, Annotation.Shape s => s.Box.Width < 6 || s.Box.Height < 6,
    };

    public bool Add(Annotation shape, bool fades, long now)
    {
        if (Accidental(shape)) return false;
        Prune(now);
        Remember();
        Marks = Marks.Add(new InkMark(shape, fades, now));
        if (Marks.Count > MaxMarks) Marks = Marks.RemoveAt(0);
        return true;
    }

    public void Clear(long now)
    {
        Prune(now);
        if (Marks.IsEmpty) return;
        Remember();
        Marks = [];
    }

    void Remember()
    {
        _undo.Add(Marks);
        if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
        _redo.Clear();
    }

    public void Undo(long now)
    {
        Prune(now);
        if (!CanUndo) return;
        _redo.Add(Marks);
        Marks = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
    }

    /// <summary>A fading mark that comes back starts to fade anew.</summary>
    public void Redo(long now)
    {
        Prune(now);
        if (!CanRedo) return;
        _undo.Add(Marks);
        Marks = [.. _redo[^1].Select(m => Alive(m, now) ? m : m with { Changed = now })];
        _redo.RemoveAt(_redo.Count - 1);
    }

    /// <summary>Drops faded marks, also from the undo steps. Steps that then change nothing are dropped too.</summary>
    public void Prune(long now)
    {
        if (!Marks.Any(m => m.Fades) && !_undo.Any(step => step.Any(m => m.Fades))) return;
        Marks = Marks.RemoveAll(m => !Alive(m, now));
        for (int i = 0; i < _undo.Count; i++) _undo[i] = _undo[i].RemoveAll(m => !Alive(m, now));
        for (int i = _undo.Count - 1; i >= 0; i--)
        {
            var next = i == _undo.Count - 1 ? Marks : _undo[i + 1];
            if (_undo[i].Select(m => m.Shape.Id).SequenceEqual(next.Select(m => m.Shape.Id))) _undo.RemoveAt(i);
        }
    }

    public bool IsFading => Marks.Any(m => m.Fades);
}
