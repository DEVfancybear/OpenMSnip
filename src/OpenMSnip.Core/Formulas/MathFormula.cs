using System.Numerics;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Graphics.Text;

namespace OpenMSnip.Core;

/// <summary>A drawing of LaTeX math. What cannot be drawn appears as its source text.</summary>
public sealed class MathFormula
{
    /// <summary>A longer text is no formula, and laying it out would hold up the window.</summary>
    const int MaxLength = 12_000;

    readonly VectorPath _ink, _source;
    readonly float _baseline;

    public Size Size { get; }
    /// <summary>False when a part is shown as source text.</summary>
    public bool IsComplete { get; }

    public MathFormula(string code, float size)
    {
        var node = code.Length > MaxLength ? new MathSource(code[..200] + "…") : MathParser.Parse(code);
        var box = new MathLayout(MathFont.Shared, size).Set(node, MathStyle.Display);
        PathBuilder ink = new(), source = new();
        Draw(box, 0, 0);
        (_ink, _source) = (ink.ToPath(), source.ToPath());
        (_baseline, IsComplete) = (MathF.Max(0, box.Ascent), source.WrittenVerbs.IsEmpty);
        Size = new Size(MathF.Max(0, box.Width), _baseline + MathF.Max(0, box.Descent));

        void Draw(MathBox b, float x, float y)
        {
            if (b.Sign is var (face, glyph, scaleX, scaleY)) face.GetOutline(glyph, FontVariation.Default, b.Foreign ? source : ink, Matrix3x2.CreateScale(scaleX, scaleY) * Matrix3x2.CreateTranslation(x, y));
            if (b.Rule is { } r) ink.AddRect(new Rect(x + r.X, y + r.Y, r.Width, r.Height));
            if (b.Line is var (from, to, width))
            {
                float dx = to.X - from.X, dy = to.Y - from.Y, half = width / 2 / MathF.Max(0.001f, MathF.Sqrt(dx * dx + dy * dy));
                var side = new Vector2(-dy * half, dx * half);
                ink.MoveTo(x + from.X + side.X, y + from.Y + side.Y).LineTo(x + to.X + side.X, y + to.Y + side.Y).LineTo(x + to.X - side.X, y + to.Y - side.Y).LineTo(x + from.X - side.X, y + from.Y - side.Y).Close();
            }
            foreach (var (child, cx, cy) in b.Children) Draw(child, x + cx, y + cy);
        }
    }

    /// <summary>Draws the formula with its upper left corner at <paramref name="at"/>.</summary>
    public void Paint(DrawingContext dc, Point at, float zoom, Color color, Color source)
    {
        dc.Save();
        dc.Translate(at.X, at.Y);
        dc.Transform(Matrix3x2.CreateScale(zoom));
        dc.Translate(0, _baseline);
        dc.FillPath(_ink, color);
        dc.FillPath(_source, source);
        dc.Restore();
    }
}
