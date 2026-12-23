using System.Collections.Frozen;
using System.Text;

namespace OpenMSnip.Core;

/// <summary>What a sign is in a formula. It decides about the space around it.</summary>
enum MathClass { Ordinary, Operator, Binary, Relation, Open, Close, Punctuation, Inner }

enum MathAlphabet { Normal, Roman, Bold, Italic, BoldItalic, Blackboard, Script, Fraktur, Sans, Mono }

/// <summary>The commands that stand for one sign, and the letters of the mathematical alphabets.</summary>
static class MathSymbols
{
    static FrozenDictionary<string, int> Table(string pairs)
    {
        var parts = pairs.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        var table = new Dictionary<string, int>();
        for (int i = 0; i + 1 < parts.Length; i += 2) table[parts[i]] = Rune.GetRuneAt(parts[i + 1], 0).Value;
        return table.ToFrozenDictionary();
    }

    static readonly FrozenDictionary<string, int> s_ordinary = Table("""
        alpha α beta β gamma γ delta δ epsilon ϵ varepsilon ε zeta ζ eta η theta θ vartheta ϑ iota ι kappa κ varkappa ϰ lambda λ mu μ nu ν xi ξ omicron ο pi π varpi ϖ rho ρ varrho ϱ sigma σ varsigma ς tau τ upsilon υ phi ϕ varphi φ chi χ psi ψ omega ω
        Gamma Γ Delta Δ Theta Θ Lambda Λ Xi Ξ Pi Π Sigma Σ Upsilon Υ Phi Φ Psi Ψ Omega Ω digamma ϝ
        infty ∞ partial ∂ nabla ∇ hbar ℏ hslash ℏ ell ℓ imath ı jmath ȷ wp ℘ Re ℜ Im ℑ aleph ℵ beth ℶ gimel ℷ daleth ℸ forall ∀ exists ∃ nexists ∄ emptyset ∅ varnothing ∅ neg ¬ lnot ¬ top ⊤ bot ⊥ angle ∠ measuredangle ∡ sphericalangle ∢ triangle △ square □ Box □ blacksquare ■ Diamond ◊ lozenge ◊
        clubsuit ♣ diamondsuit ♢ heartsuit ♡ spadesuit ♠ flat ♭ natural ♮ sharp ♯ prime ′ backprime ‵ degree ° checkmark ✓ dagger † ddagger ‡ S § P ¶ copyright © pounds £ euro € yen ¥ complement ∁ eth ð mho ℧ maltese ✠ bigstar ★ surd √ backslash \
        cdots ⋯ ldots … dots … dotsc … dotsb ⋯ dotsm ⋯ dotsi ⋯ vdots ⋮ ddots ⋱ iddots ⋰ $ $ % % # # & & _ _ AA Å aa å ae æ AE Æ oe œ OE Œ ss ß o ø O Ø
        """);

    static readonly FrozenDictionary<string, int> s_binary = Table("""
        pm ± mp ∓ times × div ÷ cdot ⋅ ast ∗ star ⋆ circ ∘ bullet ∙ cap ∩ cup ∪ uplus ⊎ sqcap ⊓ sqcup ⊔ vee ∨ lor ∨ wedge ∧ land ∧ setminus ∖ smallsetminus ∖ wr ≀ amalg ⨿ oplus ⊕ ominus ⊖ otimes ⊗ oslash ⊘ odot ⊙ diamond ⋄ bigtriangleup △ bigtriangledown ▽ triangleleft ◁ triangleright ▷ bigcirc ◯
        dotplus ∔ ltimes ⋉ rtimes ⋊ barwedge ⊼ veebar ⊻ curlywedge ⋏ curlyvee ⋎ Cap ⋒ Cup ⋓ boxplus ⊞ boxminus ⊟ boxtimes ⊠ boxdot ⊡ intercal ⊺ divideontimes ⋇ centerdot ⋅
        """);

    static readonly FrozenDictionary<string, int> s_relations = Table("""
        le ≤ leq ≤ ge ≥ geq ≥ ne ≠ neq ≠ ll ≪ gg ≫ lll ⋘ ggg ⋙ approx ≈ approxeq ≊ equiv ≡ sim ∼ simeq ≃ cong ≅ propto ∝ varpropto ∝ prec ≺ succ ≻ preceq ⪯ succeq ⪰ leqq ≦ geqq ≧ leqslant ⩽ geqslant ⩾ lesssim ≲ gtrsim ≳ lessgtr ≶ gtrless ≷ nless ≮ ngtr ≯ nleq ≰ ngeq ≱
        in ∈ notin ∉ ni ∋ owns ∋ subset ⊂ supset ⊃ subseteq ⊆ supseteq ⊇ nsubseteq ⊈ nsupseteq ⊉ subsetneq ⊊ supsetneq ⊋ sqsubset ⊏ sqsupset ⊐ sqsubseteq ⊑ sqsupseteq ⊒ mid ∣ nmid ∤ parallel ∥ nparallel ∦ perp ⟂ vdash ⊢ dashv ⊣ models ⊨ vDash ⊨ Vdash ⊩ asymp ≍ doteq ≐ triangleq ≜ coloneqq ≔ eqqcolon ≕ bowtie ⋈ smile ⌣ frown ⌢ therefore ∴ because ∵ between ≬ trianglelefteq ⊴ trianglerighteq ⊵ vartriangleleft ⊲ vartriangleright ⊳ backsim ∽ circeq ≗ risingdotseq ≓ fallingdotseq ≒ nsim ≁ ncong ≇
        to → rightarrow → leftarrow ← gets ← leftrightarrow ↔ uparrow ↑ downarrow ↓ updownarrow ↕ Rightarrow ⇒ Leftarrow ⇐ Leftrightarrow ⇔ Uparrow ⇑ Downarrow ⇓ Updownarrow ⇕ implies ⟹ impliedby ⟸ iff ⟺ longrightarrow ⟶ longleftarrow ⟵ longleftrightarrow ⟷ Longrightarrow ⟹ Longleftarrow ⟸ Longleftrightarrow ⟺
        mapsto ↦ longmapsto ⟼ hookrightarrow ↪ hookleftarrow ↩ rightharpoonup ⇀ rightharpoondown ⇁ leftharpoonup ↼ leftharpoondown ↽ rightleftharpoons ⇌ leftrightharpoons ⇋ nearrow ↗ searrow ↘ swarrow ↙ nwarrow ↖ rightleftarrows ⇄ leftrightarrows ⇆ rightrightarrows ⇉ leftleftarrows ⇇ nrightarrow ↛ nleftarrow ↚ nRightarrow ⇏ nLeftarrow ⇍ leadsto ⇝ rightsquigarrow ⇝ twoheadrightarrow ↠ rightarrowtail ↣ circlearrowright ↻ circlearrowleft ↺ curvearrowright ↷ curvearrowleft ↶ upharpoonright ↾ downharpoonright ⇂ restriction ↾ colon :
        """);

    /// <summary>Signs that grow in a displayed formula. The integrals keep their limits at the side.</summary>
    static readonly FrozenDictionary<string, int> s_large = Table("""
        sum ∑ prod ∏ coprod ∐ bigcup ⋃ bigcap ⋂ bigvee ⋁ bigwedge ⋀ bigoplus ⨁ bigotimes ⨂ bigodot ⨀ biguplus ⨄ bigsqcup ⨆ int ∫ iint ∬ iiint ∭ iiiint ⨌ oint ∮ oiint ∯ oiiint ∰
        """);

    static readonly FrozenDictionary<string, int> s_open = Table("( ( [ [ { { lbrace { lbrack [ langle ⟨ lceil ⌈ lfloor ⌊ lvert | lVert ‖ lgroup ⟮ llbracket ⟦ ulcorner ⌜ llcorner ⌞");
    static readonly FrozenDictionary<string, int> s_close = Table(") ) ] ] } } rbrace } rbrack ] rangle ⟩ rceil ⌉ rfloor ⌋ rvert | rVert ‖ rgroup ⟯ rrbracket ⟧ urcorner ⌝ lrcorner ⌟");
    static readonly FrozenDictionary<string, int> s_bars = Table("| ‖ vert | Vert ‖ / / backslash \\ uparrow ↑ downarrow ↓ updownarrow ↕ Uparrow ⇑ Downarrow ⇓ Updownarrow ⇕");

    static readonly FrozenDictionary<string, int> s_accents = Table("hat \u0302 widehat \u0302 check \u030C widecheck \u030C tilde \u0303 widetilde \u0303 acute \u0301 grave \u0300 dot \u0307 ddot \u0308 dddot \u20DB ddddot \u20DC breve \u0306 bar \u0304 vec \u20D7 mathring \u030A overrightarrow → overleftarrow ← overleftrightarrow ↔");

    /// <summary>Names that are set upright. Those of the second set carry their limits below.</summary>
    static readonly FrozenSet<string> s_functions = "sin cos tan cot sec csc sinh cosh tanh coth arcsin arccos arctan arccot arg deg dim exp hom ker lg ln log sgn".Split(' ').ToFrozenSet();
    static readonly FrozenSet<string> s_limits = "lim max min sup inf limsup liminf det gcd Pr argmax argmin injlim projlim".Split(' ').ToFrozenSet();

    static readonly FrozenDictionary<string, float> s_spaces = new Dictionary<string, float>
    {
        [","] = 3 / 18f, ["thinspace"] = 3 / 18f, [":"] = 4 / 18f, [">"] = 4 / 18f, ["medspace"] = 4 / 18f, [";"] = 5 / 18f, ["thickspace"] = 5 / 18f, ["!"] = -3 / 18f, ["negthinspace"] = -3 / 18f, ["negmedspace"] = -4 / 18f, ["negthickspace"] = -5 / 18f,
        [" "] = 0.25f, ["space"] = 0.25f, ["enspace"] = 0.5f, ["enskip"] = 0.5f, ["quad"] = 1, ["qquad"] = 2, ["nobreakspace"] = 0.25f,
    }.ToFrozenDictionary();

    public static bool Accent(string name, out int mark) => s_accents.TryGetValue(name, out mark);
    public static bool Space(string name, out float width) => s_spaces.TryGetValue(name, out width);
    public static bool Function(string name, out bool limits) { limits = s_limits.Contains(name); return limits || s_functions.Contains(name); }

    /// <summary>The sign for a command, without its backslash.</summary>
    public static MathSymbol? Command(string name)
    {
        if (s_ordinary.TryGetValue(name, out int c)) return new(c, name is "cdots" or "ldots" or "dots" or "dotsc" or "dotsb" or "dotsm" or "dotsi" ? MathClass.Inner : MathClass.Ordinary);
        if (s_binary.TryGetValue(name, out c)) return new(c, MathClass.Binary);
        if (s_relations.TryGetValue(name, out c)) return new(c, name == "colon" ? MathClass.Punctuation : MathClass.Relation);
        if (s_large.TryGetValue(name, out c)) return new(c, MathClass.Operator) { Limits = !name.EndsWith("int", StringComparison.Ordinal) };
        if (name == "|") return new('‖', MathClass.Ordinary);
        if (s_open.TryGetValue(name, out c)) return new(c, MathClass.Open);
        return s_close.TryGetValue(name, out c) ? new(c, MathClass.Close) : null;
    }

    /// <summary>The bracket for a command or a single sign after \left, \right or \big. Zero stands for an empty one.</summary>
    public static int? Delimiter(string name) => name switch
    {
        "." => 0, "<" => '⟨', ">" => '⟩', "|" => '|', "\\|" => '‖',
        _ when name.TrimStart('\\') is { Length: > 0 } n && (s_open.TryGetValue(n, out int c) || s_close.TryGetValue(n, out c) || s_bars.TryGetValue(n, out c)) => c,
        _ => null,
    };

    public static MathSymbol Character(Rune c) => c.Value switch
    {
        '+' => new(c.Value, MathClass.Binary), '-' => new('−', MathClass.Binary), '*' => new('∗', MathClass.Binary),
        '=' or '<' or '>' or ':' => new(c.Value, MathClass.Relation), ',' or ';' => new(c.Value, MathClass.Punctuation),
        '(' or '[' => new(c.Value, MathClass.Open), ')' or ']' or '!' or '?' => new(c.Value, MathClass.Close),
        _ => s_byCharacter.Value.TryGetValue(c.Value, out var name) && Command(name) is { } known ? known : new(c.Value, MathClass.Ordinary),
    };

    /// <summary>Commands by the sign that they draw.</summary>
    static readonly Lazy<FrozenDictionary<int, string>> s_byCharacter = new(() =>
        s_ordinary.Concat(s_binary).Concat(s_relations).Concat(s_large).Where(p => p.Value > 127).DistinctBy(p => p.Value).ToFrozenDictionary(p => p.Value, p => p.Key));

    public static string? CommandFor(int character) => character == '·' ? "cdot" : s_byCharacter.Value.GetValueOrDefault(character);

    // ---- alphabets ----

    /// <summary>The letter of an alphabet. A letter that the alphabet does not have stays as it is.</summary>
    public static int Styled(int c, MathAlphabet alphabet)
    {
        if (c is >= '0' and <= '9') return alphabet switch { MathAlphabet.Bold or MathAlphabet.BoldItalic => 0x1D7CE, MathAlphabet.Blackboard => 0x1D7D8, MathAlphabet.Sans => 0x1D7E2, MathAlphabet.Mono => 0x1D7F6, _ => '0' } + c - '0';
        if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
        {
            int start = alphabet switch
            {
                MathAlphabet.Bold => 0x1D400, MathAlphabet.Normal or MathAlphabet.Italic => 0x1D434, MathAlphabet.BoldItalic => 0x1D468, MathAlphabet.Script => 0x1D49C, MathAlphabet.Fraktur => 0x1D504,
                MathAlphabet.Blackboard => 0x1D538, MathAlphabet.Sans => 0x1D5A0, MathAlphabet.Mono => 0x1D670, _ => 0,
            };
            if (start == 0) return c;
            // Some letters had a place in Unicode before the alphabets were added.
            return (start, c) switch
            {
                (0x1D434, 'h') => 'ℎ', (0x1D49C, 'B') => 'ℬ', (0x1D49C, 'E') => 'ℰ', (0x1D49C, 'F') => 'ℱ', (0x1D49C, 'H') => 'ℋ', (0x1D49C, 'I') => 'ℐ', (0x1D49C, 'L') => 'ℒ', (0x1D49C, 'M') => 'ℳ', (0x1D49C, 'R') => 'ℛ',
                (0x1D49C, 'e') => 'ℯ', (0x1D49C, 'g') => 'ℊ', (0x1D49C, 'o') => 'ℴ', (0x1D504, 'C') => 'ℭ', (0x1D504, 'H') => 'ℌ', (0x1D504, 'I') => 'ℑ', (0x1D504, 'R') => 'ℜ', (0x1D504, 'Z') => 'ℨ',
                (0x1D538, 'C') => 'ℂ', (0x1D538, 'H') => 'ℍ', (0x1D538, 'N') => 'ℕ', (0x1D538, 'P') => 'ℙ', (0x1D538, 'Q') => 'ℚ', (0x1D538, 'R') => 'ℝ', (0x1D538, 'Z') => 'ℤ',
                _ => start + (c >= 'a' ? c - 'a' + 26 : c - 'A'),
            };
        }
        int greek = alphabet switch { MathAlphabet.Bold => 0x1D6A8, MathAlphabet.Italic => 0x1D6E2, MathAlphabet.BoldItalic => 0x1D71C, MathAlphabet.Normal when c is >= 'α' and <= 'ω' || "∂ϵϑϰϕϱϖ".Contains((char)c) => 0x1D6E2, _ => 0 };
        if (greek == 0) return c;
        return c switch { >= 'Α' and <= 'Ω' => greek + c - 'Α', >= 'α' and <= 'ω' => greek + 26 + c - 'α', _ => "∂ϵϑϰϕϱϖ".IndexOf((char)c) is >= 0 and var i ? greek + 51 + i : c };
    }
}
