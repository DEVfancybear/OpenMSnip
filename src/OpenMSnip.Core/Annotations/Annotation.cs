using System.Collections.Immutable;
using AwAUI;

namespace OpenMSnip.Core;

public enum ToolKind { Text = 0, Rect = 1, Ellipse = 2, Arrow = 3, Line = 4, Pen = 5, Highlighter = 6, Step = 7, Mosaic = 8, Blur = 9, Eraser = 10, Spotlight = 11 }

/// <summary>Annotation style. Sizes are logical points of the captured display.</summary>
public sealed record AnnotationStyle
{
    public static readonly Color[] Presets =
    [
        Color.FromRgb(255, 59, 48), Color.FromRgb(255, 149, 0), Color.FromRgb(255, 204, 0),
        Color.FromRgb(52, 199, 89), Color.FromRgb(0, 122, 255), Color.FromRgb(255, 255, 255),
    ];
    public static readonly float[] StrokePresets = [2, 4, 7];

    public Color Color { get; init; } = Presets[0];
    public float LineWidth { get; init; } = 3;
    public float FontSize { get; init; } = 18;
    public float BlockSize { get; init; } = 10;
    public bool TextCapsule { get; init; }

    public float HighlighterWidth => MathF.Max(14, LineWidth * 4.2f);
    public float StepRadius => MathF.Max(12, 9 + LineWidth * 1.4f);
    public float EraserRadius => MathF.Max(6, 4 + LineWidth * 1.8f);
}

/// <summary>
/// One immutable mark. Box tools use <see cref="Box"/>; arrow and line use <see cref="Start"/>/<see cref="End"/>;
/// pen and highlighter use <see cref="Points"/>; a step uses Start as its center and End as an optional tail.
/// </summary>
public sealed record Annotation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required ToolKind Tool { get; init; }
    public AnnotationStyle Style { get; init; } = new();
    public Rect Box { get; init; }
    public Point Start { get; init; }
    public Point End { get; init; }
    public bool HasTail { get; init; }
    public int Number { get; init; }
    public string Text { get; init; } = "";
    public ImmutableArray<Point> Points { get; init; } = [];

    public bool IsBox => Tool is ToolKind.Rect or ToolKind.Ellipse or ToolKind.Mosaic or ToolKind.Blur or ToolKind.Spotlight;
    public bool IsLine => Tool is ToolKind.Arrow or ToolKind.Line;
    public bool IsStroke => Tool is ToolKind.Pen or ToolKind.Highlighter;

    /// <summary>Editable box: the shape itself, the text frame or the stroke's extent. Null for lines and steps.</summary>
    public Rect? HandleBox
    {
        get
        {
            if (IsBox) return Box;
            if (Tool == ToolKind.Text) return new Rect(Box.X, Box.Y, MathF.Max(20, Box.Width), MathF.Max(20, Box.Height));
            if (!IsStroke || Points.IsEmpty) return null;
            var b = Geometry.Bounds(Points);
            return new Rect(b.X, b.Y, MathF.Max(8, b.Width), MathF.Max(8, b.Height));
        }
    }

    public Rect Bounds
    {
        get
        {
            float pad = Style.LineWidth * 0.5f + 2;
            switch (Tool)
            {
                case ToolKind.Rect or ToolKind.Ellipse: return Box.Inflate(pad);
                case ToolKind.Mosaic or ToolKind.Blur or ToolKind.Spotlight: return Box;
                case ToolKind.Line: return Geometry.Normalized(Start, End).Inflate(pad);
                case ToolKind.Arrow: return Geometry.Normalized(Start, End).Inflate(MathF.Max(pad, MathF.Max(12, Style.LineWidth * 4.2f) * 0.5f));
                case ToolKind.Pen: return Geometry.Bounds(Points, pad);
                case ToolKind.Highlighter: return Geometry.Bounds(Points, Style.HighlighterWidth * 0.5f + 2);
                case ToolKind.Step:
                    float r = Style.StepRadius + 4;
                    var box = new Rect(Start.X - r, Start.Y - r, r * 2, r * 2);
                    return HasTail ? box.Union(new Rect(End.X - 10, End.Y - 10, 20, 20)) : box;
                default: return HandleBox!.Value.Inflate(4, 2);
            }
        }
    }

    /// <summary>Too small to be intended. A step is always valid because one click places it.</summary>
    public bool IsTrivial => Tool switch
    {
        ToolKind.Arrow or ToolKind.Line => Geometry.Distance(Start, End) < 4,
        ToolKind.Pen or ToolKind.Highlighter => Points.Length < 2,
        ToolKind.Step => false,
        ToolKind.Text => string.IsNullOrWhiteSpace(Text),
        _ => Box.Width < 3 || Box.Height < 3,
    };

    public bool HitTest(Point p, float tolerance = 6)
    {
        float half = Style.LineWidth * 0.5f + tolerance;
        switch (Tool)
        {
            case ToolKind.Rect:
                var inner = Box.Inflate(-half);
                return Box.Inflate(half).Contains(p) && (inner.IsEmpty || !inner.Contains(p));
            case ToolKind.Ellipse: return Geometry.HitEllipseOutline(p, Box, half);
            case ToolKind.Mosaic or ToolKind.Blur or ToolKind.Spotlight: return Box.Inflate(tolerance).Contains(p);
            case ToolKind.Line or ToolKind.Arrow: return Geometry.DistanceToSegment(p, Start, End) <= half;
            case ToolKind.Pen: return Geometry.DistanceToPolyline(p, Points) <= half;
            case ToolKind.Highlighter: return Geometry.DistanceToPolyline(p, Points) <= Style.HighlighterWidth * 0.5f + tolerance;
            case ToolKind.Step:
                return Geometry.Distance(p, Start) <= Style.StepRadius + tolerance
                    || (HasTail && Geometry.DistanceToSegment(p, Start, End) <= half);
            default: return Bounds.Contains(p);
        }
    }

    public Annotation Translate(float dx, float dy) => this with
    {
        Box = Box.Offset(dx, dy),
        Start = new Point(Start.X + dx, Start.Y + dy),
        End = new Point(End.X + dx, End.Y + dy),
        Points = Points.IsEmpty ? Points : [.. Points.Select(p => new Point(p.X + dx, p.Y + dy))],
    };

    public bool Equals(Annotation? o) => o is not null && Id == o.Id && Tool == o.Tool && Style == o.Style && Box == o.Box
        && Start == o.Start && End == o.End && HasTail == o.HasTail && Number == o.Number && Text == o.Text
        && Points.AsSpan().SequenceEqual(o.Points.AsSpan());

    public override int GetHashCode() => Id.GetHashCode();
}
