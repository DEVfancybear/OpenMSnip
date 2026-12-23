namespace OpenMSnip.Core;

enum MathStyle { Display, Text, Script, ScriptScript }

/// <summary>A part of a formula as it was written.</summary>
closed record MathNode;

/// <summary>One sign. <paramref name="Character"/> is the plain letter; the alphabet is applied when it is drawn.</summary>
sealed record MathSymbol(int Character, MathClass Class) : MathNode
{
    public MathAlphabet Alphabet { get; init; }
    /// <summary>Scripts of this sign stand above and below it in a displayed formula.</summary>
    public bool Limits { get; init; }
}
sealed record MathRow(List<MathNode> Items) : MathNode;
/// <summary>Upright words: \text, or the name of a function.</summary>
sealed record MathWords(string Text, bool Bold = false, bool Italic = false, bool Sans = false, bool Mono = false, bool Function = false, bool Limits = false) : MathNode;
sealed record MathFraction(MathNode Top, MathNode Bottom, bool Rule = true, MathStyle? Style = null, int Left = 0, int Right = 0) : MathNode;
sealed record MathRoot(MathNode Body, MathNode? Degree) : MathNode;
/// <summary><paramref name="Limits"/> is null when the base decides about it.</summary>
sealed record MathScripts(MathNode Base, MathNode? Sub, MathNode? Sup, bool? Limits) : MathNode;
/// <summary>Brackets that grow with their content. A zero is an empty bracket.</summary>
sealed record MathFence(int Left, MathNode Body, int Right) : MathNode;
/// <summary>A bracket of a fixed size, from \big to \Bigg, or a \middle one with the size zero.</summary>
sealed record MathBracket(int Character, float Size, MathClass Class) : MathNode;
sealed record MathAccent(MathNode Body, int Mark, bool Wide) : MathNode;
enum MathLine { Over, Under, OverBrace, UnderBrace, Box, Cancel }
sealed record MathDecoration(MathNode Body, MathLine Line) : MathNode;
/// <summary>Something small above or below: \overset, \underset, or an arrow with a text.</summary>
sealed record MathStack(MathNode Body, MathNode? Above, MathNode? Below, MathClass Class, bool Stretch = false) : MathNode;
sealed record MathTable(List<List<MathNode>> Rows, string Columns, float Gap, float RowGap, MathStyle Style, int Left = 0, int Right = 0) : MathNode
{
    /// <summary>Lines above these rows; the number of rows stands for the line below the last one.</summary>
    public HashSet<int> Lines { get; init; } = [];
}
sealed record MathSpace(float Width) : MathNode;
/// <summary>\displaystyle and its relatives, for the rest of the group.</summary>
sealed record MathStyled(MathStyle Style, MathNode Body) : MathNode;
/// <summary>Overrides what the content is, as \mathbin and \mathop do.</summary>
sealed record MathTyped(MathNode Body, MathClass Class, bool Limits = false) : MathNode;
sealed record MathPhantom(MathNode Body, bool Width, bool Height) : MathNode;
/// <summary>Code that cannot be drawn. It is shown as it was written.</summary>
sealed record MathSource(string Code) : MathNode;
