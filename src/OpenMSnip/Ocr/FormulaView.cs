using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Ocr;

/// <summary>Draws a formula as large as its place allows.</summary>
public sealed class FormulaView : Component
{
    const float LetterSize = 26;
    readonly Ref<Element> _surface = new();
    MathFormula? _formula;

    /// <summary>False when a part of the formula is shown as its source text.</summary>
    public bool IsComplete => _formula?.IsComplete != false;

    public void SetCode(string code)
    {
        _formula = string.IsNullOrWhiteSpace(code) ? null : new MathFormula(code, LetterSize);
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    protected override Node Build() => new DrawingSurface(Paint) { Ref = _surface, Role = Role.Image, AriaLabel = L.T("Preview of the formula"), Style = "position:absolute;left:0;top:0;width:100%;height:100%" };

    void Paint(DrawingSurfacePaintContext c)
    {
        if (_formula is not { } formula || formula.Size.Width < 1) return;
        var box = c.ContentBox.Inflate(-14);
        float zoom = MathF.Min(1.25f, MathF.Min(box.Width / formula.Size.Width, box.Height / MathF.Max(1, formula.Size.Height)));
        if (zoom <= 0) return;
        var at = new Point(box.X + (box.Width - formula.Size.Width * zoom) / 2, box.Y + (box.Height - formula.Size.Height * zoom) / 2);
        formula.Paint(c.DrawingContext, at, zoom, Theme.IsDark ? Color.Parse("#eef1f7") : Color.Parse("#14171d"), Theme.IsDark ? Color.Parse("#fca5a5") : Color.Parse("#b91c1c"));
    }
}
