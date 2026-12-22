using AwAUI;
using AwAUI.Graphics;
using AwAUI.Graphics.Text;
using AwAUI.Text;

namespace OpenMSnip.Core;

/// <summary>Text for exported images. Uses the same engine and fonts as the interface.</summary>
public static class TextRendering
{
    static readonly Lazy<TextEngine> s_engine = new(() => new DefaultTextEngine(SystemFonts.CreateCollection()));
    static readonly string[] s_families = ["Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI"], s_monospace = ["Cascadia Mono", "Consolas", "Segoe UI", "Microsoft YaHei UI"];

    public static TextEngine Engine => s_engine.Value;

    public static TextLayout Layout(string text, float size, Color color, bool bold = false, float maxWidth = float.PositiveInfinity, bool shadow = false, TextAlign align = TextAlign.Left, bool monospace = false, bool breakWords = false)
    {
        var style = new TextStyle
        {
            FontFamilies = monospace ? s_monospace : s_families, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Color = color,
            Shadows = shadow ? [new TextShadow(0, 1, 2, Color.Black.WithAlpha(0.55f))] : null,
        };
        var layout = Engine.CreateLayout(text, new ParagraphStyle { TextStyle = style, WhiteSpace = WhiteSpace.PreWrap, OverflowWrap = breakWords ? OverflowWrap.Anywhere : OverflowWrap.Normal, TextAlign = align }, maxWidth);
        return layout;
    }

    public static Size MeasureAnnotation(string text, AnnotationStyle style)
    {
        var l = Layout(text, style.FontSize, Color.White, bold: true, maxWidth: 2000);
        if (!style.TextCapsule) return new Size(MathF.Ceiling(MathF.Max(12, l.Width + 4)), MathF.Ceiling(MathF.Max(style.FontSize * 1.25f, l.Height + 2)));
        float padX = MathF.Max(9, MathF.Round(style.FontSize * 0.52f)), padY = MathF.Max(5, MathF.Round(style.FontSize * 0.28f));
        return new Size(MathF.Ceiling(MathF.Max(24, l.Width + padX * 2)), MathF.Ceiling(MathF.Max(style.FontSize * 1.5f, l.Height + padY * 2)));
    }
}
