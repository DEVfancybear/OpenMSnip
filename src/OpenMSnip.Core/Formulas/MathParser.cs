using System.Globalization;
using System.Text;

namespace OpenMSnip.Core;

/// <summary>Reads LaTeX math. It never fails: what it does not know becomes a <see cref="MathSource"/>.</summary>
sealed class MathParser(string code)
{
    /// <summary>Deeper nesting is no formula any more and would only exhaust the stack.</summary>
    const int MaxDepth = 80;
    int _at, _depth;
    MathAlphabet _alphabet;

    public static MathNode Parse(string code)
    {
        var parser = new MathParser(code);
        // Text with formulas in it: everything outside the dollar signs is text.
        if (Dollar(code, 0) >= 0) return parser.Mixed();
        var table = parser.Rows(null, "rl", 0, MathStyle.Display);
        return table.Rows is [[var only]] ? only : table.Rows.All(r => r.Count == 1) ? table with { Columns = "c" } : table;
    }

    /// <summary>The next dollar sign that is not inside of braces, where it belongs to a \text.</summary>
    static int Dollar(string s, int from)
    {
        for (int i = from, depth = 0; i < s.Length; i++)
        {
            if (s[i] == '\\') i++;
            else if (s[i] == '{') depth++;
            else if (s[i] == '}') depth--;
            else if (s[i] == '$' && depth <= 0) return i;
        }
        return -1;
    }

    MathNode Mixed()
    {
        var items = new List<MathNode>();
        for (int at = 0; at < code.Length;)
        {
            int open = Dollar(code, at), close = open < 0 ? -1 : Dollar(code, open + (open + 1 < code.Length && code[open + 1] == '$' ? 2 : 1));
            if (close < 0) { items.Add(new MathWords(Plain(code[at..]))); break; }
            if (open > at) items.Add(new MathWords(Plain(code[at..open])));
            items.Add(new MathStyled(MathStyle.Text, Parse(code[open..close].Trim('$'))));
            at = close + (close + 1 < code.Length && code[close + 1] == '$' && code[open + 1] == '$' ? 2 : 1);
        }
        return new MathRow(items);
    }

    // ---- characters ----

    bool End => _at >= code.Length;
    char Current => code[_at];

    void SkipSpace()
    {
        while (!End)
        {
            if (char.IsWhiteSpace(Current)) _at++;
            else if (Current == '%') { while (!End && Current != '\n') _at++; }
            else break;
        }
    }

    bool Take(string text)
    {
        if (string.CompareOrdinal(code, _at, text, 0, text.Length) != 0) return false;
        _at += text.Length;
        return true;
    }

    /// <summary>The name of a command after its backslash: letters, or one other sign.</summary>
    string Name()
    {
        _at++;
        if (End) return "";
        int from = _at;
        while (!End && char.IsAsciiLetter(Current)) _at++;
        if (_at == from) _at++;
        return code[from.._at];
    }

    string PeekName() { int at = _at; var name = Name(); _at = at; return name; }

    /// <summary>The text of a group as it is written, for \text, \begin and lengths.</summary>
    string Raw()
    {
        SkipSpace();
        if (End) return "";
        if (Current != '{') return Current == '\\' ? "\\" + Name() : code[_at++].ToString();
        int from = ++_at, depth = 1;
        for (; !End; _at++)
        {
            if (Current == '\\') { _at++; continue; }
            if (Current == '{') depth++;
            else if (Current == '}' && --depth == 0) return code[from.._at++];
        }
        _at = code.Length;
        return code[from..];
    }

    string? Optional()
    {
        SkipSpace();
        if (End || Current != '[') return null;
        int from = ++_at, depth = 0;
        for (; !End; _at++)
        {
            if (Current == '\\') _at++;
            else if (Current == '{') depth++;
            else if (Current == '}') depth--;
            else if (Current == ']' && depth <= 0) return code[from.._at++];
        }
        _at = code.Length;
        return code[from..];
    }

    // ---- lists ----

    /// <summary>One argument: a group, a command with its own arguments, or a single sign.</summary>
    MathNode Argument()
    {
        SkipSpace();
        if (End) return new MathRow([]);
        if (Current is '}' or '&') return new MathRow([]);
        if (++_depth > MaxDepth) { _depth--; return Rest(); }
        var node = Atom(argument: true) ?? new MathRow([]);
        _depth--;
        return node;
    }

    MathSource Rest() { var rest = new MathSource(code[_at..]); _at = code.Length; return rest; }

    MathNode Group()
    {
        _at++;
        var alphabet = _alphabet;
        var list = List(() => Current == '}');
        _alphabet = alphabet;
        if (!End) _at++;
        return list;
    }

    MathNode With(MathAlphabet alphabet)
    {
        var before = _alphabet;
        _alphabet = alphabet;
        var body = Argument();
        _alphabet = before;
        return body;
    }

    /// <summary>Reads atoms with their scripts until <paramref name="stop"/> or the end.</summary>
    MathNode List(Func<bool> stop)
    {
        var items = new List<MathNode>();
        if (++_depth > MaxDepth) { _depth--; return Rest(); }
        while (true)
        {
            SkipSpace();
            if (End || stop()) break;
            if (Current == '\\' && PeekName() is "over" or "choose" or "atop" or "displaystyle" or "textstyle" or "scriptstyle" or "scriptscriptstyle")
            {
                var name = Name();
                // Everything before is the numerator, everything after belongs to the rest of the group.
                var rest = List(stop);
                items = name switch
                {
                    "over" => [new MathFraction(new MathRow(items), rest)],
                    "choose" => [new MathFraction(new MathRow(items), rest, false, null, '(', ')')],
                    "atop" => [new MathFraction(new MathRow(items), rest, false)],
                    "textstyle" => [.. items, new MathStyled(MathStyle.Text, rest)],
                    "scriptstyle" => [.. items, new MathStyled(MathStyle.Script, rest)],
                    "scriptscriptstyle" => [.. items, new MathStyled(MathStyle.ScriptScript, rest)],
                    _ => [.. items, new MathStyled(MathStyle.Display, rest)],
                };
                break;
            }
            if (Atom(argument: false) is { } atom) items.Add(Scripts(atom));
        }
        _depth--;
        return items is [var only] ? only : new MathRow(items);
    }

    MathNode Scripts(MathNode body)
    {
        MathNode? sub = null, sup = null;
        bool? limits = null;
        while (true)
        {
            SkipSpace();
            if (End) break;
            if (Current == '\\' && PeekName() is "limits" or "nolimits") { limits = Name() == "limits"; continue; }
            if (Current == '^' && sup is null) { _at++; sup = Argument(); }
            else if (Current == '_' && sub is null) { _at++; sub = Argument(); }
            else if (Current == '\'')
            {
                var primes = new List<MathNode>();
                while (!End && Current == '\'') { _at++; primes.Add(new MathSymbol('′', MathClass.Ordinary)); }
                if (!End && Current == '^' && sup is null) { _at++; primes.Add(Argument()); }
                sup = sup is null ? new MathRow(primes) : new MathRow([sup, .. primes]);
            }
            else break;
        }
        return sub is null && sup is null ? body : new MathScripts(body, sub, sup, limits);
    }

    MathNode? Atom(bool argument)
    {
        char c = Current;
        switch (c)
        {
            // A sign in braces loses the space around it: 1{,}000.
            case '{': return Group() is var group && !argument && group is MathSymbol { Class: not MathClass.Ordinary } ? new MathTyped(group, MathClass.Ordinary) : group;
            case '}': _at++; return null;
            case '\\': return Command();
            case '~': _at++; return new MathSpace(0.25f);
            // Scripts without a base, as in {}^{14}C.
            case '^' or '_' or '\'' when !argument: return new MathRow([]);
            case '&': _at++; return new MathSpace(0);
        }
        Rune.DecodeFromUtf16(code.AsSpan(_at), out var rune, out int length);
        _at += length;
        var sign = MathSymbols.Character(rune);
        return Rune.IsLetterOrDigit(rune) && sign.Class == MathClass.Ordinary ? sign with { Alphabet = _alphabet } : sign;
    }

    // ---- commands ----

    MathNode? Command()
    {
        int from = _at;
        var name = Name();
        if (name is "" or "(" or ")" or "[" or "]") return null;
        if (char.IsWhiteSpace(name[0])) return new MathSpace(0.25f);
        if (MathSymbols.Space(name, out float space)) return new MathSpace(space);
        if (MathSymbols.Function(name, out bool limits)) return new MathWords(name switch { "limsup" => "lim sup", "liminf" => "lim inf", "argmax" => "arg max", "argmin" => "arg min", "injlim" => "inj lim", "projlim" => "proj lim", _ => name }, Function: true, Limits: limits);
        if (MathSymbols.Accent(name, out int mark)) return new MathAccent(Argument(), mark, name.StartsWith("wide", StringComparison.Ordinal) || name.StartsWith("over", StringComparison.Ordinal));
        if (MathSymbols.Command(name) is { } symbol) return symbol.Class == MathClass.Ordinary ? symbol with { Alphabet = _alphabet } : symbol;
        switch (name)
        {
            case "\\": return new MathSpace(0);
            case "frac": return new MathFraction(Argument(), Argument());
            case "dfrac" or "cfrac": if (name == "cfrac") Optional(); return new MathFraction(Argument(), Argument(), Style: MathStyle.Display);
            case "tfrac": return new MathFraction(Argument(), Argument(), Style: MathStyle.Text);
            case "binom": return new MathFraction(Argument(), Argument(), false, null, '(', ')');
            case "dbinom": return new MathFraction(Argument(), Argument(), false, MathStyle.Display, '(', ')');
            case "tbinom": return new MathFraction(Argument(), Argument(), false, MathStyle.Text, '(', ')');
            case "sqrt": var degree = Optional(); return new MathRoot(Argument(), degree is null ? null : new MathParser(degree) { _depth = _depth + 1 }.List(() => false));

            case "mathrm" or "rm" or "mathnormal" or "mathit" or "mathbf" or "mathbb" or "Bbb" or "mathcal" or "mathscr" or "mathfrak" or "mathsf" or "mathtt" or "boldsymbol" or "bm" or "pmb" or "bold":
                return With(name switch
                {
                    "mathrm" or "rm" => MathAlphabet.Roman, "mathit" => MathAlphabet.Italic, "mathbf" or "bold" => MathAlphabet.Bold, "mathbb" or "Bbb" => MathAlphabet.Blackboard, "mathcal" or "mathscr" => MathAlphabet.Script,
                    "mathfrak" => MathAlphabet.Fraktur, "mathsf" => MathAlphabet.Sans, "mathtt" => MathAlphabet.Mono, "boldsymbol" or "bm" or "pmb" => MathAlphabet.BoldItalic, _ => MathAlphabet.Normal,
                });
            case "bf": _alphabet = MathAlphabet.Bold; return null;
            case "it": _alphabet = MathAlphabet.Italic; return null;

            case "text" or "textrm" or "textnormal" or "mbox" or "hbox": var words = Raw(); return Dollar(words, 0) >= 0 ? new MathParser(words).Mixed() : new MathWords(Plain(words));
            case "textbf": return new MathWords(Plain(Raw()), Bold: true);
            case "textit" or "emph": return new MathWords(Plain(Raw()), Italic: true);
            case "textsf": return new MathWords(Plain(Raw()), Sans: true);
            case "texttt": return new MathWords(Plain(Raw()), Mono: true);
            case "operatorname": bool star = Take("*"); return new MathWords(Plain(Raw()), Function: true, Limits: star);
            case "bmod": return new MathTyped(new MathWords("mod"), MathClass.Binary);
            case "pmod" or "pod": return new MathRow([new MathSpace(1), new MathSymbol('(', MathClass.Open), .. name == "pmod" ? [new MathWords("mod"), new MathSpace(6 / 18f)] : Array.Empty<MathNode>(), Argument(), new MathSymbol(')', MathClass.Close)]);

            case "overline": return new MathDecoration(Argument(), MathLine.Over);
            case "underline": return new MathDecoration(Argument(), MathLine.Under);
            case "overbrace": return new MathTyped(new MathDecoration(Argument(), MathLine.OverBrace), MathClass.Operator, true);
            case "underbrace": return new MathTyped(new MathDecoration(Argument(), MathLine.UnderBrace), MathClass.Operator, true);
            case "boxed" or "fbox": return new MathDecoration(name == "fbox" ? new MathWords(Plain(Raw())) : Argument(), MathLine.Box);
            case "cancel" or "bcancel" or "xcancel": return new MathDecoration(Argument(), MathLine.Cancel);
            case "overset" or "stackrel": { var above = Argument(); return new MathStack(Argument(), above, null, MathClass.Relation); }
            case "underset": { var below = Argument(); return new MathStack(Argument(), null, below, MathClass.Relation); }
            case "xrightarrow" or "xleftarrow" or "xRightarrow" or "xLeftarrow" or "xleftrightarrow" or "xmapsto":
            {
                var below = Optional();
                int arrow = name switch { "xleftarrow" => '←', "xRightarrow" => '⇒', "xLeftarrow" => '⇐', "xleftrightarrow" => '↔', "xmapsto" => '↦', _ => '→' };
                return new MathStack(new MathSymbol(arrow, MathClass.Relation), Argument(), below is null ? null : new MathParser(below) { _depth = _depth + 1 }.List(() => false), MathClass.Relation, Stretch: true);
            }
            case "substack": SkipSpace(); if (End || Current != '{') return Argument(); _at++; return Rows("}", "c", 0, MathStyle.Script);

            case "not": { var body = Argument(); return body is MathSymbol s && Negated(s.Character) != s.Character ? s with { Character = Negated(s.Character) } : new MathDecoration(body, MathLine.Cancel); }
            case "mathop" or "mathbin" or "mathrel" or "mathord" or "mathopen" or "mathclose" or "mathpunct" or "mathinner":
                return new MathTyped(Argument(), name switch { "mathop" => MathClass.Operator, "mathbin" => MathClass.Binary, "mathrel" => MathClass.Relation, "mathopen" => MathClass.Open, "mathclose" => MathClass.Close, "mathpunct" => MathClass.Punctuation, "mathinner" => MathClass.Inner, _ => MathClass.Ordinary }, name == "mathop");
            case "phantom": return new MathPhantom(Argument(), true, true);
            case "hphantom": return new MathPhantom(Argument(), true, false);
            case "vphantom": return new MathPhantom(Argument(), false, true);
            case "hspace" or "mspace" or "kern" or "hskip" or "mkern" or "mskip": Take("*"); return new MathSpace(Length(name is "hspace" or "mspace" ? Raw() : Dimension()));
            // Colors are left out: the preview has the color of the window.
            case "color": Raw(); return null;
            case "textcolor" or "colorbox": Raw(); return Argument();
            case "tag": Take("*"); return new MathRow([new MathSpace(2), new MathWords("(" + Plain(Raw()) + ")")]);
            case "label" or "ref" or "eqref": Raw(); return null;
            case "nonumber" or "notag" or "allowbreak" or "nobreak" or "relax" or "protect" or "noindent" or "limits" or "nolimits" or "hfill": return null;

            case "left": return Fence();
            case "right" or "middle": return Bracket(from, 0, MathClass.Relation);
            case "big" or "Big" or "bigg" or "Bigg" or "bigl" or "Bigl" or "biggl" or "Biggl" or "bigr" or "Bigr" or "biggr" or "Biggr" or "bigm" or "Bigm" or "biggm" or "Biggm":
            {
                char side = name[^1];
                float size = name.TrimEnd('l', 'r', 'm') switch { "big" => 1.2f, "Big" => 1.8f, "bigg" => 2.4f, _ => 3 };
                return Bracket(from, size, side switch { 'l' => MathClass.Open, 'r' => MathClass.Close, 'm' => MathClass.Relation, _ => MathClass.Ordinary });
            }
            case "begin": return Environment(from);
            case "end": Raw(); return null;
            default: return new MathSource("\\" + name);
        }
    }

    static int Negated(int c) => c switch { '=' => '≠', '∈' => '∉', '∋' => '∌', '<' => '≮', '>' => '≯', '≤' => '≰', '≥' => '≱', '⊂' => '⊄', '⊃' => '⊅', '⊆' => '⊈', '⊇' => '⊉', '≡' => '≢', '∼' => '≁', '≈' => '≉', '≅' => '≇', '∣' => '∤', '∥' => '∦', '∃' => '∄', '→' => '↛', '←' => '↚', '⇒' => '⇏', '⊢' => '⊬', _ => c };

    /// <summary>Text mode knows only a few commands.</summary>
    static string Plain(string raw)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '\\' && i + 1 < raw.Length)
            {
                if (!char.IsAsciiLetter(raw[i + 1])) { sb.Append(raw[++i] is ',' or ';' or ':' or ' ' or '\\' ? ' ' : raw[i]); continue; }
                int from = ++i;
                while (i < raw.Length && char.IsAsciiLetter(raw[i])) i++;
                if (MathSymbols.Command(raw[from..i]) is { } sign) sb.Append(new Rune(sign.Character)); else if (MathSymbols.Space(raw[from..i], out _)) sb.Append(' ');
                i--;
            }
            else if (c is '~') sb.Append('\u00A0');
            else if (c is not ('{' or '}' or '$')) sb.Append(char.IsWhiteSpace(c) ? ' ' : c);
        }
        return sb.ToString();
    }

    /// <summary>A length without braces, such as "3mu".</summary>
    string Dimension()
    {
        SkipSpace();
        int from = _at;
        while (!End && (char.IsAsciiDigit(Current) || Current is '-' or '.' or '+' or ' ')) _at++;
        while (!End && char.IsAsciiLetter(Current) && _at - from < 12 && !(_at >= 2 && code[(_at - 2).._at] is "em" or "ex" or "pt" or "mu" or "cm" or "mm" or "in")) _at++;
        return code[from.._at];
    }

    /// <summary>A length in units of the letter size, which counts as ten points.</summary>
    static float Length(string text)
    {
        var t = text.Trim();
        int digits = 0;
        while (digits < t.Length && (char.IsAsciiDigit(t[digits]) || t[digits] is '-' or '.' or '+')) digits++;
        if (!float.TryParse(t.AsSpan(0, digits), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return 0;
        return Math.Clamp(v * t[digits..].Trim() switch { "em" => 1, "ex" => 0.45f, "mu" => 1 / 18f, "cm" => 2.85f, "mm" => 0.285f, "in" => 7.2f, _ => 0.1f }, -5, 40);
    }

    string? BracketName()
    {
        SkipSpace();
        return End ? null : Current == '\\' ? "\\" + Name() : code[_at++].ToString();
    }

    MathNode Bracket(int from, float size, MathClass kind) => BracketName() is { } name && MathSymbols.Delimiter(name) is { } c ? new MathBracket(c, size, kind) : new MathSource(code[from.._at]);

    MathNode Fence()
    {
        int from = _at;
        int left = BracketName() is { } name && MathSymbols.Delimiter(name) is { } l ? l : -1;
        if (left < 0) { _at = from; return new MathSource("\\left"); }
        var body = List(() => Current == '\\' && PeekName() == "right" || Current is '}' or '&');
        int right = 0;
        if (!End && Current == '\\' && PeekName() == "right") { Name(); right = BracketName() is { } r ? MathSymbols.Delimiter(r) ?? 0 : 0; }
        return new MathFence(left, body, right);
    }

    // ---- tables ----

    MathNode? Environment(int from)
    {
        var name = Raw().Trim();
        var kind = name.TrimEnd('*');
        string end = "\\end{" + name + "}";
        MathTable Matrix(int left, int right) { if (name.EndsWith('*')) Optional(); return Rows(end, "c", 1, MathStyle.Text) with { Left = left, Right = right }; }
        switch (kind)
        {
            case "matrix": return Matrix(0, 0);
            case "pmatrix": return Matrix('(', ')');
            case "bmatrix": return Matrix('[', ']');
            case "Bmatrix": return Matrix('{', '}');
            case "vmatrix": return Matrix('|', '|');
            case "Vmatrix": return Matrix('‖', '‖');
            case "smallmatrix": return Rows(end, "c", 0.5f, MathStyle.Script);
            case "cases": return Rows(end, "l", 1, MathStyle.Text) with { Left = '{' };
            case "dcases": return Rows(end, "l", 1, MathStyle.Display) with { Left = '{' };
            case "rcases": return Rows(end, "l", 1, MathStyle.Text) with { Right = '}' };
            case "aligned" or "align" or "alignat" or "alignedat" or "split" or "eqnarray" or "flalign": Optional(); if (kind is "alignat" or "alignedat") Raw(); return Rows(end, kind == "eqnarray" ? "rcl" : "rl", 0, MathStyle.Display);
            case "gather" or "gathered" or "multline": Optional(); return Rows(end, "c", 0, MathStyle.Display);
            case "equation" or "displaymath" or "math": return Rows(end, "c", 0, MathStyle.Display) is { Rows: [[var only]] } ? only : null;
            case "array" or "subarray" or "tabular": Optional(); var columns = Columns(Raw()); return Rows(end, columns, 1, MathStyle.Text);
            default:
                int close = code.IndexOf(end, _at, StringComparison.Ordinal);
                _at = close < 0 ? code.Length : close + end.Length;
                return new MathSource(code[from.._at]);
        }
    }

    /// <summary>Keeps the alignment of the columns and the lines between them.</summary>
    static string Columns(string raw)
    {
        var sb = new StringBuilder();
        for (int i = 0, depth = 0; i < raw.Length; i++)
        {
            if (raw[i] == '{') depth++; else if (raw[i] == '}') depth--;
            else if (depth == 0 && raw[i] is 'l' or 'c' or 'r' or '|') sb.Append(raw[i]);
        }
        return sb.Length > 0 ? sb.ToString() : "c";
    }

    /// <summary>Reads cells until the end of the table. Without an <paramref name="end"/> these are the lines of the whole formula.</summary>
    MathTable Rows(string? end, string columns, float gap, MathStyle style)
    {
        var rows = new List<List<MathNode>>();
        var lines = new HashSet<int>();
        var row = new List<MathNode>();
        bool Ends() => end is not null && string.CompareOrdinal(code, _at, end, 0, end.Length) == 0 || end is not null && end != "}" && Current == '\\' && string.CompareOrdinal(code, _at, "\\end{", 0, 5) == 0;
        bool RowEnds() => Current == '\\' && PeekName() is "\\" or "cr" or "newline";
        while (true)
        {
            SkipSpace();
            while (!End && Current == '\\' && PeekName() is "hline" or "toprule" or "midrule" or "bottomrule" or "cline") { if (Name() == "cline") Raw(); lines.Add(rows.Count); SkipSpace(); }
            row.Add(List(() => Ends() || RowEnds() || Current == '&'));
            if (End) break;
            // Another \end than the one of this table still ends it.
            if (Ends()) { if (!Take(end!)) { Name(); Raw(); } break; }
            if (Current == '&') { _at++; continue; }
            Name();
            Optional();
            rows.Add(row);
            row = [];
        }
        // A line break after the last row makes no new row.
        if (row.Count > 1 || row[0] is not MathRow { Items: [] } || rows.Count == 0) rows.Add(row);
        return new MathTable(rows, columns, gap, 0.2f, style) { Lines = lines };
    }
}
