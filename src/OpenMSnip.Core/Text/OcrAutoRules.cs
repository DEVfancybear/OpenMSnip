namespace OpenMSnip.Core;

/// <summary>When "Automatic" opens the window instead of only copying the text. Zero switches a limit off.</summary>
public sealed record OcrAutoRules
{
    public int Lines { get; init; } = 15;
    public int Characters { get; init; } = 300;
    public bool Tables { get; init; } = true;
    public bool LargeAreas { get; init; } = true;

    public OcrAutoRules Clamped() => this with { Lines = Math.Clamp(Lines, 0, 200), Characters = Math.Clamp(Characters, 0, 10_000) };

    /// <summary>Is so much text recognized that it should be looked at?</summary>
    public bool Opens(string text, bool table) =>
        Lines > 0 && OcrText.LineCount(text) > Lines
        || Characters > 0 && OcrText.Characters(text) > Characters
        || Tables && table;

    /// <summary>A large picture opens the window at once. The sizes are in logical units, so that every scale of the display behaves the same.</summary>
    public bool Opens(float width, float height, float screenWidth, float screenHeight) => LargeAreas && (height > 400 || width * height > screenWidth * screenHeight / 3);
}
