using System.Collections.Immutable;
using AwAUI;

namespace OpenMSnip.Core;

public enum ToolKind { Text = 0, Rect = 1, Ellipse = 2, Arrow = 3, Line = 4, Pen = 5, Highlighter = 6, Step = 7, Mosaic = 8, Blur = 9, Eraser = 10, Spotlight = 11 }

/// <summary>What an arrow looks like. The numbers are stored in the settings.</summary>
public enum ArrowStyle { Classic = 0, Tapered = 1, Open = 2, Double = 3 }

/// <summary>How a rectangle or an ellipse is drawn.</summary>
public enum ShapeStyle { Outline = 0, Dashed = 1, Filled = 2 }

/// <summary>Annotation style. Sizes are logical points of the captured display.</summary>
public sealed record AnnotationStyle
{
    public static readonly Color[] Presets =
    [
        Color.FromRgb(255, 59, 48), Color.FromRgb(255, 149, 0), Color.FromRgb(255, 204, 0),
        Color.FromRgb(52, 199, 89), Color.FromRgb(0, 122, 255), Color.FromRgb(255, 255, 255),
    ];

    public Color Color { get; init; } = Presets[0];
    public float LineWidth { get; init; } = 3;
    public float FontSize { get; init; } = 18;
    public float BlockSize { get; init; } = 10;
    public bool TextCapsule { get; init; }
    public ArrowStyle Arrow { get; init; }
    public ShapeStyle Shape { get; init; }
    /// <summary>Lines and arrows.</summary>
    public bool Dashed { get; init; }

    public float HighlighterWidth => MathF.Max(14, LineWidth * 4.2f);
    public float StepRadius => MathF.Max(12, 9 + LineWidth * 1.4f);
    public float EraserRadius => MathF.Max(6, 4 + LineWidth * 1.8f);
}

/// <summary>One immutable mark. Each kind has only the values that it needs.</summary>
public closed record Annotation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public AnnotationStyle Style { get; init; } = new();

    /// <summary>Rectangle, ellipse, mosaic, blur and spotlight.</summary>
    public sealed record Shape(ToolKind Kind, Rect Box) : Annotation;

    /// <summary>Arrow and line. It bends through its anchors, when it has some.</summary>
    public sealed record Line(ToolKind Kind, Point Start, Point End) : Annotation
    {
        public ImmutableArray<Point> Anchors { get; init; } = [];
        public bool Equals(Line? o) => base.Equals(o) && Kind == o.Kind && Start == o.Start && End == o.End && Anchors.AsSpan().SequenceEqual(o.Anchors.AsSpan());
        public override int GetHashCode() => Id.GetHashCode();
    }

    /// <summary>Pen and highlighter.</summary>
    public sealed record Freehand(ToolKind Kind, ImmutableArray<Point> Points) : Annotation
    {
        // An immutable array compares its reference, but undo has to know whether a drag changed anything.
        public bool Equals(Freehand? o) => base.Equals(o) && Kind == o.Kind && Points.AsSpan().SequenceEqual(o.Points.AsSpan());
        public override int GetHashCode() => Id.GetHashCode();
    }

    /// <summary>A numbered badge, which points somewhere when it has a tail.</summary>
    public sealed record Step(int Number, Point Center, Point? Tail = null) : Annotation;

    /// <summary>Text and the frame that it needs. A line leads to its tail, when it has one.</summary>
    public sealed record Label(string Text, Rect Box, Point? Tail = null) : Annotation;

    /// <summary>What a press with a tool begins to draw. Text has its own editor, and the eraser leaves no mark.</summary>
    public static Annotation? Begin(ToolKind tool, AnnotationStyle style, Point at, int number) => tool switch
    {
        ToolKind.Rect or ToolKind.Ellipse or ToolKind.Mosaic or ToolKind.Blur or ToolKind.Spotlight => new Shape(tool, new Rect(at.X, at.Y, 0, 0)) { Style = style },
        ToolKind.Arrow or ToolKind.Line => new Line(tool, at, at) { Style = style },
        ToolKind.Pen or ToolKind.Highlighter => new Freehand(tool, [at]) { Style = style },
        ToolKind.Step => new Step(number, at) { Style = style },
        _ => null,
    };

    public ToolKind Tool => this switch { Shape s => s.Kind, Line l => l.Kind, Freehand f => f.Kind, Step => ToolKind.Step, Label => ToolKind.Text };

    /// <summary>Editable box: the shape itself, the text frame or the stroke's extent. Null for lines and steps.</summary>
    public Rect? HandleBox => this switch
    {
        Shape s => s.Box,
        Label l => new Rect(l.Box.X, l.Box.Y, MathF.Max(20, l.Box.Width), MathF.Max(20, l.Box.Height)),
        Freehand { Points: [_, ..] points } when Geometry.Bounds(points.AsSpan()) is var b => new Rect(b.X, b.Y, MathF.Max(8, b.Width), MathF.Max(8, b.Height)),
        Freehand or Line or Step => null,
    };

    public Rect Bounds
    {
        get
        {
            static Rect Around(Point p, float r) => new(p.X - r, p.Y - r, r * 2, r * 2);
            float pad = Style.LineWidth * 0.5f + 2;
            return this switch
            {
                Shape { Kind: ToolKind.Rect or ToolKind.Ellipse } s => s.Box.Inflate(pad),
                Shape s => s.Box,
                Line l => Geometry.Bounds(Curve.Path(l), l.Kind == ToolKind.Arrow ? MathF.Max(pad, MathF.Max(12, Style.LineWidth * 4.2f) * (Style.Arrow == ArrowStyle.Open ? 0.65f : 0.5f)) : pad),
                Freehand f => Geometry.Bounds(f.Points.AsSpan(), f.Kind == ToolKind.Highlighter ? Style.HighlighterWidth * 0.5f + 2 : pad),
                Step { Tail: { } tail } s => Around(s.Center, Style.StepRadius + 4).Union(Around(tail, 10)),
                Step s => Around(s.Center, Style.StepRadius + 4),
                Label { Tail: { } tail } => HandleBox!.Value.Inflate(4, 2).Union(Around(tail, 12)),
                Label => HandleBox!.Value.Inflate(4, 2),
            };
        }
    }

    /// <summary>Too small to be intended. A step is always valid because one click places it.</summary>
    public bool IsTrivial => this switch
    {
        Shape s => s.Box.Width < 3 || s.Box.Height < 3,
        Line l => Geometry.Distance(l.Start, l.End) < 4,
        Freehand f => f.Points.Length < 2,
        Step => false,
        Label l => string.IsNullOrWhiteSpace(l.Text),
    };

    public bool HitTest(Point p, float tolerance = 6)
    {
        float half = Style.LineWidth * 0.5f + tolerance;
        return this switch
        {
            Shape { Kind: ToolKind.Rect } s => s.Box.Inflate(half).Contains(p) && !(s.Box.Inflate(-half) is { IsEmpty: false } inner && inner.Contains(p)),
            Shape { Kind: ToolKind.Ellipse } s => Geometry.HitEllipseOutline(p, s.Box, half),
            Shape s => s.Box.Inflate(tolerance).Contains(p),
            Line l => Geometry.DistanceToPolyline(p, Curve.Path(l)) <= half,
            Freehand f => Geometry.DistanceToPolyline(p, f.Points.AsSpan()) <= (f.Kind == ToolKind.Highlighter ? Style.HighlighterWidth * 0.5f + tolerance : half),
            Step s => Geometry.Distance(p, s.Center) <= Style.StepRadius + tolerance || s.Tail is { } tail && Geometry.DistanceToSegment(p, s.Center, tail) <= half,
            Label l => HandleBox!.Value.Inflate(4, 2).Contains(p) || l.Tail is { } tail && Leader.Hit(p, HandleBox!.Value, tail, tolerance),
        };
    }

    public Annotation Translate(float dx, float dy)
    {
        Point Move(Point p) => new(p.X + dx, p.Y + dy);
        return this switch
        {
            Shape s => s with { Box = s.Box.Offset(dx, dy) },
            Line l => l with { Start = Move(l.Start), End = Move(l.End), Anchors = Geometry.Map(l.Anchors, Move) },
            Freehand f => f with { Points = Geometry.Map(f.Points, Move) },
            Step s => s with { Center = Move(s.Center), Tail = s.Tail is { } tail ? Move(tail) : null },
            Label l => l with { Box = l.Box.Offset(dx, dy), Tail = l.Tail is { } tail ? Move(tail) : null },
        };
    }
}
