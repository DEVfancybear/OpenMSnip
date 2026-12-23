using System.Buffers;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>Draws text and colors as cards that can be pinned or joined with pictures.</summary>
public static class NoteCard
{
    const int MaxLines = 28, MaxCharacters = 2200;
    const float SidePadding = 18, TopPadding = 16, Footer = 26, MaxTextHeight = 560;

    static readonly SearchValues<char> s_symbols = SearchValues.Create("{}[]();=<>`");
    static readonly SearchValues<string> s_codeWords = SearchValues.Create(
        ["func ", "def ", "const ", "import ", "class ", "struct ", "public ", "return ", "using ", "SELECT ", "=>", "->", "http://", "https://", "Error:", "Exception"], StringComparison.Ordinal);

    /// <summary>Program code, commands and logs read better in a font with equal widths.</summary>
    public static bool LooksLikeCode(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        if (text.Length < 2) return false;
        if (text is ['{', .., '}'] or ['[', .., ']'] || text.IndexOfAny(s_codeWords) >= 0) return true;
        int symbols = text.CountAny(s_symbols);
        return symbols >= 6 && symbols >= text.Length * 0.045;
    }

    /// <summary>A note with the beginning of the text and, below it, how much there is.</summary>
    public static Bitmap ForText(string text, float scale)
    {
        text = text.Trim().ReplaceLineEndings("\n");
        var lines = text.Split('\n');
        bool code = LooksLikeCode(text);
        var shown = string.Join('\n', lines.Take(MaxLines));
        if (shown.Length > MaxCharacters) shown = shown[..MaxCharacters] + "…";
        if (lines.Length > MaxLines) shown += "\n" + L.T("… ({0} lines)", lines.Length);

        var body = TextRendering.Layout(shown, code ? 13 : 14, Color.Parse("#f0f2f7"), maxWidth: 520 - SidePadding * 2, monospace: code, breakWords: true);
        var footer = TextRendering.Layout(code ? lines.Length == 1 ? L.T("Code note · {0} characters", text.Length) : L.T("Code note · {0} lines · {1} characters", lines.Length, text.Length)
            : lines.Length == 1 ? L.T("Note · {0} characters", text.Length) : L.T("Note · {0} lines · {1} characters", lines.Length, text.Length), 10.5f, Color.Parse("#949494"));
        float width = Math.Clamp(MathF.Ceiling(MathF.Max(body.Width, footer.Width)) + SidePadding * 2 + 8, 240, 520), height = Math.Clamp(MathF.Ceiling(body.Height), 26, MaxTextHeight);
        var size = new Size(width, TopPadding + height + 14 + Footer);
        return Pixels.Render(new PixelSize((int)MathF.Round(size.Width * scale), (int)MathF.Round(size.Height * scale)), scale, dc =>
        {
            dc.FillRect(new Rect(0, 0, size.Width, 3), Color.Parse("#408ffa"));
            dc.StrokeRect(new Rect(0.5f, 0.5f, size.Width - 1, size.Height - 1), Color.White.WithAlpha(0.11f), new Stroke(1));
            dc.Save();
            dc.ClipRect(new Rect(0, 0, size.Width, TopPadding + height + 4));
            body.Paint(dc, new Point(SidePadding, TopPadding));
            dc.Restore();
            dc.FillRect(new Rect(SidePadding, size.Height - Footer, size.Width - SidePadding * 2, 1), Color.White.WithAlpha(0.08f));
            footer.Paint(dc, new Point(SidePadding, size.Height - Footer + 6));
        }, Color.Parse("#1c1f25"));
    }

    public static Bitmap ForColor(Rgb color, float scale) => Pixels.Render(new PixelSize((int)(190 * scale), (int)(120 * scale)), scale, dc =>
    {
        var ink = color.Luma > 150 ? Color.Parse("#15171c") : Color.White;
        TextRendering.Layout(color.Format(ColorCopyFormat.Hex), 20, ink, bold: true).Paint(dc, new Point(16, 40));
        TextRendering.Layout(color.Format(ColorCopyFormat.Rgb), 12, ink).Paint(dc, new Point(16, 72));
        TextRendering.Layout(color.Format(ColorCopyFormat.Hsl), 12, ink).Paint(dc, new Point(16, 90));
    }, color.ToColor());
}
