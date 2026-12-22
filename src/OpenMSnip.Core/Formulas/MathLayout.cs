using System.Text;
using AwAUI;
using AwAUI.Graphics.Text;

namespace OpenMSnip.Core;

/// <summary>A measured part of a formula. Zero is the start of its base line, y grows downwards.</summary>
sealed class MathBox
{
    public float Width, Ascent, Descent;
    /// <summary>How far the end of a slanted sign leans over its width.</summary>
    public float Italic;
    /// <summary>The place for an accent, when it is not the middle.</summary>
    public float? AccentPlace;
    /// <summary>A single sign: the font knows the places of its scripts.</summary>
    public bool Single;
    public List<(MathBox Box, float X, float Y)> Children = [];
    public (FontFace Face, ushort Glyph, float ScaleX, float ScaleY)? Sign;
    public Rect? Rule;
    public (Point From, Point To, float Width)? Line;
    /// <summary>Source text of something that cannot be drawn.</summary>
    public bool Foreign;

    public float Height => Ascent + Descent;

    public MathBox Add(MathBox box, float x, float y)
    {
        Children.Add((box, x, y));
        Ascent = MathF.Max(Ascent, box.Ascent - y);
        Descent = MathF.Max(Descent, box.Descent + y);
        Width = MathF.Max(Width, x + box.Width);
        return this;
    }

    public MathBox AddRule(Rect r) => Add(new MathBox { Rule = r, Ascent = -r.Y, Descent = r.Bottom, Width = r.Right }, 0, 0);
}

/// <summary>Places the parts of a formula by the rules of TeX, with the distances of the font.</summary>
sealed class MathLayout(MathFont font, float size)
{
    /// <summary>Space between two signs in eighteenths of the letter size; small letters mean that it is left out in scripts.</summary>
    static readonly string[] s_spacing = ["03bc0003", "33bc0003", "bb00b00b", "cc00c00c", "00000000", "03bc0003", "tt0ttttt", "t3bct0tt"];

    /// <summary>Height of the brackets around a \middle sign.</summary>
    float _fence;

    float Size(MathStyle style) => size * style switch { MathStyle.Script => font.ScriptScale, MathStyle.ScriptScript => font.ScriptScriptScale, _ => 1 };
    static MathStyle Smaller(MathStyle style) => style is MathStyle.Display or MathStyle.Text ? MathStyle.Script : MathStyle.ScriptScript;
    float C(MathConstant c, MathStyle style) => font[c] * Size(style);
    float Axis(MathStyle style) => C(MathConstant.AxisHeight, style);

    public MathBox Set(MathNode node, MathStyle style, bool cramped = false) => node switch
    {
        MathSymbol s => Symbol(s, style),
        MathRow or MathStyled => Row(node, style, cramped),
        MathWords w => Words(w, style),
        MathFraction f => Fraction(f, style),
        MathRoot r => Root(r, style),
        MathScripts s => Scripts(s, style, cramped),
        MathFence f => Fence(f, style, cramped),
        MathBracket b => Tall(b.Character, b.Size > 0 ? b.Size * Size(style) : _fence, style),
        MathAccent a => Accent(a, style),
        MathDecoration d => Decoration(d, style, cramped),
        MathStack s => Stack(s, style, cramped),
        MathTable t => Table(t, style),
        MathSpace s => new MathBox { Width = s.Width * Size(style) },
        MathTyped t => Set(t.Body, style, cramped),
        MathPhantom p => Set(p.Body, style, cramped) is var b ? new MathBox { Width = p.Width ? b.Width : 0, Ascent = p.Height ? b.Ascent : 0, Descent = p.Height ? b.Descent : 0 } : new MathBox(),
        MathSource s => Letters(string.Join(' ', s.Code.Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)), font.Code, Size(style) * 0.85f, foreign: true),
    };

    // ---- rows ----

    static MathClass Kind(MathNode node) => node switch
    {
        MathSymbol s => s.Class, MathWords { Function: true } => MathClass.Operator, MathFraction or MathFence => MathClass.Inner, MathScripts s => Kind(s.Base), MathBracket b => b.Class,
        MathStack { Stretch: false } s => Kind(s.Body), MathStack s => s.Class, MathTyped t => t.Class, MathPhantom p => Kind(p.Body), MathTable { Left: > 0 } or MathTable { Right: > 0 } => MathClass.Inner, _ => MathClass.Ordinary,
    };

    void Collect(MathNode node, MathStyle style, bool cramped, List<(MathBox Box, MathClass? Kind, MathStyle Style)> into)
    {
        if (node is MathStyled styled) { Collect(styled.Body, styled.Style, cramped, into); return; }
        if (node is MathRow row) { foreach (var item in row.Items) if (item is MathStyled) Collect(item, style, cramped, into); else into.Add((Set(item, style, cramped), item is MathSpace ? null : Kind(item), style)); return; }
        into.Add((Set(node, style, cramped), Kind(node), style));
    }

    /// <summary>Puts signs side by side. <paramref name="after"/> is what stands before the row, for the cells of an equation.</summary>
    MathBox Row(MathNode node, MathStyle style, bool cramped, MathClass? after = null)
    {
        var atoms = new List<(MathBox Box, MathClass? Kind, MathStyle Style)>();
        Collect(node, style, cramped, atoms);
        if (atoms is [var only] && after is null) return only.Box;
        // A plus or minus without something on both sides is a sign, not an operation.
        int previous = -1;
        for (int i = 0; i < atoms.Count; i++)
        {
            if (atoms[i].Kind is not { } kind) continue;
            var before = previous < 0 ? after : atoms[previous].Kind;
            if (kind == MathClass.Binary && before is null or MathClass.Operator or MathClass.Binary or MathClass.Relation or MathClass.Open or MathClass.Punctuation) atoms[i] = atoms[i] with { Kind = MathClass.Ordinary };
            if (kind is MathClass.Relation or MathClass.Close or MathClass.Punctuation && before == MathClass.Binary && previous >= 0) atoms[previous] = atoms[previous] with { Kind = MathClass.Ordinary };
            previous = i;
        }
        if (previous >= 0 && atoms[previous].Kind == MathClass.Binary) atoms[previous] = atoms[previous] with { Kind = MathClass.Ordinary };

        var box = new MathBox();
        float x = 0;
        foreach (var (part, kind, at) in atoms)
        {
            if (kind is { } k)
            {
                if (after is { } a) x += Space(a, k, at);
                after = k;
            }
            box.Add(part, x, 0);
            x += part.Width + part.Italic * (part.Single ? 1 : 0);
        }
        box.Width = x;
        return box;
    }

    float Space(MathClass left, MathClass right, MathStyle style)
    {
        bool small = style is MathStyle.Script or MathStyle.ScriptScript;
        return s_spacing[(int)left][(int)right] switch { '3' => 3, 't' when !small => 3, 'b' when !small => 4, 'c' when !small => 5, _ => 0 } / 18f * Size(style);
    }

    // ---- signs ----

    static MathBox Glyph(FontFace face, ushort glyph, float scaleX, float scaleY)
    {
        face.TryGetGlyphBounds(glyph, out var b);
        return new MathBox { Sign = (face, glyph, scaleX, scaleY), Width = face.GetAdvance(glyph) * scaleX, Ascent = -b.Y * scaleY, Descent = b.Bottom * scaleY, Single = true };
    }

    MathBox Glyph(FontFace face, ushort glyph, float letter)
    {
        float scale = letter / face.Metrics.UnitsPerEm;
        var box = Glyph(face, glyph, scale, scale);
        box.Italic = font.ItalicCorrection(face, glyph) * letter;
        if (font.AccentPlace(face, glyph) is { } place) box.AccentPlace = place * letter;
        return box;
    }

    MathBox Symbol(MathSymbol s, MathStyle style)
    {
        float letter = Size(style);
        if ((font.Find(MathSymbols.Styled(s.Character, s.Alphabet)) ?? font.Find(s.Character)) is not var (face, glyph)) return Letters(new Rune(s.Character).ToString(), font.Code, letter, foreign: true);
        if (s.Class != MathClass.Operator) return Glyph(face, glyph, letter);
        if (style == MathStyle.Display)
        {
            // An integral is tall already, so it needs a larger step than a sum.
            float height = font.LargeOperatorHeight * (s.Limits ? 1 : 1.6f);
            var larger = face == font.Face ? font.Variants(glyph, vertical: true).FirstOrDefault(v => v.Size >= height).Glyph : (ushort)0;
            if (larger != 0) glyph = larger; else letter *= 1.4f;
        }
        var sign = Glyph(face, glyph, letter);
        // Large signs stand in the middle of the line, where the fraction bars are.
        var box = new MathBox { Single = true, Italic = sign.Italic };
        return box.Add(sign, 0, (sign.Ascent - sign.Descent) / 2 - Axis(style));
    }

    MathBox Words(MathWords w, MathStyle style) => Letters(w.Text, font.TextFace(w.Bold, w.Italic, w.Sans, w.Mono), Size(style), false);

    MathBox Letters(string text, FontFace preferred, float letter, bool foreign)
    {
        var box = new MathBox();
        float x = 0;
        (FontFace Face, ushort Glyph)? before = null;
        foreach (var rune in text.EnumerateRunes())
        {
            if (font.Find(rune.Value, preferred) is not var (face, glyph)) continue;
            if (before is var (f, g) && f == face) x += face.GetKerning(g, glyph) * letter / face.Metrics.UnitsPerEm;
            var part = Glyph(face, glyph, letter);
            part.Foreign = foreign;
            box.Add(part, x, 0);
            x += part.Width;
            before = (face, glyph);
        }
        box.Width = x;
        return box;
    }

    // ---- signs that grow ----

    /// <summary>A bracket of at least the given height, in the middle of the line.</summary>
    MathBox Tall(int character, float height, MathStyle style)
    {
        if (character == 0) return new MathBox { Width = 0.12f * Size(style) };
        if (font.Find(character) is not var (face, glyph)) return new MathBox();
        float letter = Size(style);
        var sign = Glyph(face, glyph, letter);
        if (sign.Height < height) sign = face == font.Face && Grow(glyph, height, letter, vertical: true) is { } grown ? grown : Glyph(face, glyph, letter / face.Metrics.UnitsPerEm, letter / face.Metrics.UnitsPerEm * height / sign.Height);
        return new MathBox().Add(sign, 0, (sign.Ascent - sign.Descent) / 2 - Axis(style));
    }

    /// <summary>A sign of at least the given width on the base line.</summary>
    MathBox Wide(int character, float width, float letter)
    {
        if (font.Find(character) is not var (face, glyph)) return new MathBox();
        var sign = Glyph(face, glyph, letter);
        if (sign.Width >= width) return sign;
        return face == font.Face && Grow(glyph, width, letter, vertical: false) is { } grown ? grown : Glyph(face, glyph, letter / face.Metrics.UnitsPerEm * width / MathF.Max(1, sign.Width), letter / face.Metrics.UnitsPerEm);
    }

    /// <summary>Looks for a larger form in the font, or puts one together from pieces.</summary>
    MathBox? Grow(ushort glyph, float length, float letter, bool vertical)
    {
        ushort largest = 0;
        foreach (var (g, l) in font.Variants(glyph, vertical)) { largest = g; if (l * letter >= length) return Glyph(font.Face, g, letter); }
        var parts = font.Parts(glyph, vertical);
        if (parts.Count == 0) return largest == 0 || !vertical ? null : Stretched(largest);

        float overlap = font.MinimumOverlap, fixedLength = parts.Where(p => !p.Repeats).Sum(p => p.Length), repeated = parts.Where(p => p.Repeats).Sum(p => p.Length);
        int fixedCount = parts.Count(p => !p.Repeats), repeats = 0, count;
        float reach;
        do
        {
            count = fixedCount + repeats * (parts.Count - fixedCount);
            reach = fixedLength + repeats * repeated - Math.Max(0, count - 1) * overlap;
        }
        while (reach * letter < length && repeated > 0 && ++repeats < 400);
        // Larger overlaps take away what is too long, as far as the pieces allow it.
        float extra = count > 1 ? MathF.Max(0, reach - length / letter) / (count - 1) : 0;
        var box = new MathBox();
        float at = 0;
        GlyphPart? last = null;
        foreach (var part in parts.SelectMany(p => Enumerable.Repeat(p, p.Repeats ? repeats : 1)))
        {
            if (last is { } l) at -= MathF.Min(overlap + extra, MathF.Max(overlap, MathF.Min(l.EndOverlap, part.StartOverlap))) * letter;
            var sign = Glyph(font.Face, part.Glyph, letter);
            if (vertical) box.Add(sign, 0, -at - sign.Descent); else box.Add(sign, at, 0);
            at += part.Length * letter;
            last = part;
        }
        if (vertical) (box.Ascent, box.Descent) = (at, 0); else box.Width = at;
        return box;

        MathBox Stretched(ushort g) { float s = letter / font.Face.Metrics.UnitsPerEm; return Glyph(font.Face, g, s, s * length / Glyph(font.Face, g, letter).Height); }
    }

    MathBox Fence(MathFence f, MathStyle style, bool cramped)
    {
        float before = _fence;
        _fence = 0;
        var body = Row(f.Body, style, cramped);
        float axis = Axis(style), reach = 2 * MathF.Max(body.Ascent - axis, body.Descent + axis);
        // A bracket may be a little shorter than its content.
        _fence = MathF.Max(reach * 0.901f, reach - 0.5f * Size(style));
        if (HasMiddle(f.Body)) body = Row(f.Body, style, cramped);
        var box = Enclose(Tall(f.Left, _fence, style), body, Tall(f.Right, _fence, style));
        _fence = before;
        return box;
    }

    static bool HasMiddle(MathNode node) => node is MathBracket { Size: 0 } || node is MathRow row && row.Items.Exists(HasMiddle) || node is MathStyled s && HasMiddle(s.Body);

    static MathBox Enclose(MathBox left, MathBox body, MathBox right) => new MathBox().Add(left, 0, 0).Add(body, left.Width, 0).Add(right, left.Width + body.Width, 0);

    // ---- fractions and roots ----

    MathBox Fraction(MathFraction f, MathStyle outer)
    {
        var style = f.Style ?? outer;
        bool display = style == MathStyle.Display;
        var inner = display ? MathStyle.Text : Smaller(style);
        MathBox top = Set(f.Top, inner), bottom = Set(f.Bottom, inner, cramped: true);
        float axis = Axis(style), rule = f.Rule ? C(MathConstant.FractionRuleThickness, style) : 0, up, down;
        if (f.Rule)
        {
            float gapTop = C(display ? MathConstant.FractionNumeratorDisplayGapMin : MathConstant.FractionNumeratorGapMin, style), gapBottom = C(display ? MathConstant.FractionDenominatorDisplayGapMin : MathConstant.FractionDenominatorGapMin, style);
            up = MathF.Max(C(display ? MathConstant.FractionNumeratorDisplayShiftUp : MathConstant.FractionNumeratorShiftUp, style), axis + rule / 2 + gapTop + top.Descent);
            down = MathF.Max(C(display ? MathConstant.FractionDenominatorDisplayShiftDown : MathConstant.FractionDenominatorShiftDown, style), rule / 2 + gapBottom + bottom.Ascent - axis);
        }
        else
        {
            up = C(display ? MathConstant.StackTopDisplayShiftUp : MathConstant.StackTopShiftUp, style);
            down = C(display ? MathConstant.StackBottomDisplayShiftDown : MathConstant.StackBottomShiftDown, style);
            float missing = C(display ? MathConstant.StackDisplayGapMin : MathConstant.StackGapMin, style) - (up - top.Descent + down - bottom.Ascent);
            if (missing > 0) { up += missing / 2; down += missing / 2; }
        }
        float side = f.Left == 0 ? 0.12f * Size(style) : 0, width = MathF.Max(top.Width, bottom.Width);
        var box = new MathBox().Add(top, side + (width - top.Width) / 2, -up).Add(bottom, side + (width - bottom.Width) / 2, down);
        if (f.Rule) box.AddRule(new Rect(side, -axis - rule / 2, width, rule));
        box.Width = width + 2 * side;
        if (f.Left == 0) return box;
        float height = 2 * MathF.Max(box.Ascent - axis, box.Descent + axis);
        return Enclose(Tall(f.Left, height, style), box, Tall(f.Right, height, style));
    }

    MathBox Root(MathRoot r, MathStyle style)
    {
        var body = Set(r.Body, style, cramped: true);
        float rule = C(MathConstant.RadicalRuleThickness, style), gap = C(style == MathStyle.Display ? MathConstant.RadicalDisplayVerticalGap : MathConstant.RadicalVerticalGap, style), letter = Size(style);
        float ascent = MathF.Max(body.Ascent, 0.45f * letter), descent = MathF.Max(body.Descent, 0), height = ascent + descent + gap + rule;
        MathBox sign;
        if (font.Find('√') is not var (face, glyph)) sign = new MathBox();
        else
        {
            sign = Glyph(face, glyph, letter);
            if (sign.Height < height) sign = face == font.Face && Grow(glyph, height, letter, vertical: true) is { } grown ? grown : Glyph(face, glyph, letter / face.Metrics.UnitsPerEm, letter / face.Metrics.UnitsPerEm * height / sign.Height);
        }
        // The sign has steps of size. What is too much goes above and below the content.
        gap += MathF.Max(0, sign.Height - height) / 2;
        float top = -(ascent + gap + rule), x = 0;
        var box = new MathBox();
        if (r.Degree is not null)
        {
            var degree = Set(r.Degree, MathStyle.ScriptScript);
            x = MathF.Max(0, C(MathConstant.RadicalKernBeforeDegree, style) + degree.Width + C(MathConstant.RadicalKernAfterDegree, style));
            box.Add(degree, MathF.Max(0, x - C(MathConstant.RadicalKernAfterDegree, style) - degree.Width), top + sign.Height - font.RadicalDegreeRaise * sign.Height);
        }
        box.Add(sign, x, top + sign.Ascent).Add(body, x + sign.Width, 0).AddRule(new Rect(x + sign.Width, top, body.Width, rule));
        box.Ascent += C(MathConstant.RadicalExtraAscender, style);
        return box;
    }

    // ---- scripts ----

    static bool? TakesLimits(MathNode node) => node switch { MathSymbol s => s.Limits, MathWords w => w.Limits, MathTyped { Limits: true } t => t.Body is MathDecoration ? null : true, _ => false };

    MathBox Scripts(MathScripts s, MathStyle style, bool cramped)
    {
        var body = Set(s.Base, style, cramped);
        var small = Smaller(style);
        MathBox? sub = s.Sub is null ? null : Set(s.Sub, small, true), sup = s.Sup is null ? null : Set(s.Sup, small, cramped);
        // A brace has its text above or below in every style, a sum only in a displayed formula.
        if (s.Limits ?? (TakesLimits(s.Base) is not { } takes || takes && style == MathStyle.Display)) return Limits(body, sub, sup, style);

        float up = 0, down = 0;
        if (sup is not null)
            up = MathF.Max(MathF.Max(C(cramped ? MathConstant.SuperscriptShiftUpCramped : MathConstant.SuperscriptShiftUp, style), body.Single && body.Sign is not null ? 0 : body.Ascent - C(MathConstant.SuperscriptBaselineDropMax, style)), sup.Descent + C(MathConstant.SuperscriptBottomMin, style));
        if (sub is not null)
            down = MathF.Max(MathF.Max(C(MathConstant.SubscriptShiftDown, style), body.Single && body.Sign is not null ? 0 : body.Descent + C(MathConstant.SubscriptBaselineDropMin, style)), sub.Ascent - C(MathConstant.SubscriptTopMax, style));
        if (sub is not null && sup is not null)
        {
            float missing = C(MathConstant.SubSuperscriptGapMin, style) - (up - sup.Descent - (sub.Ascent - down));
            if (missing > 0)
            {
                down += missing;
                float raise = C(MathConstant.SuperscriptBottomMaxWithSubscript, style) - (up - sup.Descent);
                if (raise > 0) { up += raise; down -= raise; }
            }
        }
        var box = new MathBox().Add(body, 0, 0);
        // The upper script of a slanted sign moves to the right. An integral moves the lower one to the left instead.
        bool integral = body.Single && body.Sign is null;
        if (sup is not null) box.Add(sup, body.Width + (integral ? 0 : body.Italic), -up);
        if (sub is not null) box.Add(sub, body.Width - (integral ? body.Italic : 0), down);
        box.Width += C(MathConstant.SpaceAfterScript, style);
        return box;
    }

    MathBox Limits(MathBox body, MathBox? sub, MathBox? sup, MathStyle style)
    {
        float width = MathF.Max(body.Width, MathF.Max(sub?.Width ?? 0, sup?.Width ?? 0)), lean = body.Italic / 2;
        var box = new MathBox().Add(body, (width - body.Width) / 2, 0);
        if (sup is not null) box.Add(sup, (width - sup.Width) / 2 + lean, -(body.Ascent + MathF.Max(C(MathConstant.UpperLimitGapMin, style) + sup.Descent, C(MathConstant.UpperLimitBaselineRiseMin, style))));
        if (sub is not null) box.Add(sub, (width - sub.Width) / 2 - lean, body.Descent + MathF.Max(C(MathConstant.LowerLimitGapMin, style) + sub.Ascent, C(MathConstant.LowerLimitBaselineDropMin, style)));
        return box;
    }

    // ---- above and below ----

    MathBox Accent(MathAccent a, MathStyle style)
    {
        var body = Set(a.Body, style, cramped: true);
        float letter = Size(style);
        if (a.Mark is '→' or '←' or '↔') return Over(body, Wide(a.Mark, MathF.Max(body.Width, 0.6f * letter), letter * 0.8f), 0.05f * letter);
        if (font.Find(a.Mark) is not var (face, glyph)) return body;
        if (a.Wide && face == font.Face) glyph = font.Variants(glyph, vertical: false).LastOrDefault(v => v.Size * letter <= body.Width * 1.05f) is { Glyph: > 0 } wide ? wide.Glyph : glyph;
        var mark = Glyph(face, glyph, letter);
        face.TryGetGlyphBounds(glyph, out var bounds);
        float middle = (bounds.X + bounds.Width / 2) * letter / face.Metrics.UnitsPerEm;
        float x = (body.AccentPlace ?? body.Width / 2) - (mark.AccentPlace ?? middle), raise = MathF.Max(0, body.Ascent - C(MathConstant.AccentBaseHeight, style));
        mark.Width = 0;
        var box = new MathBox { Italic = body.Italic, Single = body.Single, AccentPlace = body.AccentPlace }.Add(body, 0, 0).Add(mark, x, -raise);
        box.Width = body.Width;
        return box;
    }

    static MathBox Over(MathBox body, MathBox above, float gap)
    {
        float width = MathF.Max(body.Width, above.Width);
        return new MathBox().Add(body, (width - body.Width) / 2, 0).Add(above, (width - above.Width) / 2, -(body.Ascent + gap + above.Descent));
    }

    static MathBox Under(MathBox body, MathBox below, float gap)
    {
        float width = MathF.Max(body.Width, below.Width);
        return new MathBox().Add(body, (width - body.Width) / 2, 0).Add(below, (width - below.Width) / 2, body.Descent + gap + below.Ascent);
    }

    MathBox Decoration(MathDecoration d, MathStyle style, bool cramped)
    {
        var body = Set(d.Body, style, cramped || d.Line == MathLine.Over);
        float letter = Size(style), rule = C(MathConstant.OverbarRuleThickness, style);
        switch (d.Line)
        {
            case MathLine.OverBrace: return Over(body, Wide('⏞', body.Width, letter), 0.06f * letter);
            case MathLine.UnderBrace: return Under(body, Wide('⏟', body.Width, letter), 0.06f * letter);
            case MathLine.Over: { var box = new MathBox().Add(body, 0, 0).AddRule(new Rect(0, -(body.Ascent + C(MathConstant.OverbarVerticalGap, style) + rule), body.Width, rule)); box.Ascent += C(MathConstant.OverbarExtraAscender, style); return box; }
            case MathLine.Under: return new MathBox().Add(body, 0, 0).AddRule(new Rect(0, MathF.Max(0, body.Descent) + C(MathConstant.UnderbarVerticalGap, style), body.Width, rule));
            case MathLine.Cancel:
            {
                var box = new MathBox().Add(body, 0, 0);
                box.Children.Add((new MathBox { Line = (new Point(0, body.Descent), new Point(body.Width, -body.Ascent), rule) }, 0, 0));
                return box;
            }
            default:
            {
                float pad = 0.3f * letter, top = -(body.Ascent + pad), height = body.Height + 2 * pad, width = body.Width + 2 * pad;
                return new MathBox().Add(body, pad, 0).AddRule(new Rect(0, top, width, rule)).AddRule(new Rect(0, top + height - rule, width, rule)).AddRule(new Rect(0, top, rule, height)).AddRule(new Rect(width - rule, top, rule, height));
            }
        }
    }

    MathBox Stack(MathStack s, MathStyle style, bool cramped)
    {
        var small = Smaller(style);
        MathBox? above = s.Above is null ? null : Set(s.Above, small, cramped), below = s.Below is null ? null : Set(s.Below, small, true);
        float letter = Size(style), gap = 0.12f * letter;
        var body = s.Stretch && s.Body is MathSymbol arrow ? Wide(arrow.Character, MathF.Max(1.4f * letter, MathF.Max(above?.Width ?? 0, below?.Width ?? 0) + 0.7f * letter), letter) : Set(s.Body, style, cramped);
        if (above is not null) body = Over(body, above, gap);
        return below is null ? body : Under(body, below, gap);
    }

    // ---- tables ----

    MathBox Table(MathTable t, MathStyle outer)
    {
        var style = t.Style == MathStyle.Script && outer != MathStyle.Display && outer != MathStyle.Text ? MathStyle.ScriptScript : t.Style is MathStyle.Text or MathStyle.Display && outer is MathStyle.Script or MathStyle.ScriptScript ? outer : t.Style;
        float letter = Size(style), axis = Axis(outer), thin = 0.045f * letter;
        int columns = t.Rows.Max(r => r.Count);
        var aligned = t.Columns.Replace("|", "");
        char Align(int column) => aligned[column % aligned.Length];
        bool equations = t.Gap == 0 && aligned.Length > 1;
        float Before(int column) => letter * (column == 0 ? 0 : t.Gap > 0 ? t.Gap : aligned == "rcl" ? 0.28f : Align(column) == 'r' ? 2 : 0);

        var cells = t.Rows.Select(r => r.Select((c, i) => Row(c, style, false, equations && Align(i) != 'r' ? MathClass.Ordinary : null)).ToList()).ToList();
        var widths = Enumerable.Range(0, columns).Select(i => cells.Max(r => i < r.Count ? r[i].Width : 0)).ToArray();

        // Lines between columns, by the column that follows them.
        var bars = new List<int>();
        for (int i = 0, column = 0; i < t.Columns.Length; i++) if (t.Columns[i] == '|') bars.Add(column); else column++;
        float pad = bars.Count > 0 || t.Lines.Count > 0 ? letter * 0.4f : 0, gapY = letter * (t.Style == MathStyle.Display ? 0.35f : 0.1f);

        var body = new MathBox();
        var starts = new float[columns + 1];
        float x = pad, y = 0;
        for (int i = 0; i < columns; i++) { x += Before(i); starts[i] = x; x += widths[i]; }
        float width = starts[columns] = x + pad;
        var tops = new List<float> { 0 };
        foreach (var row in cells)
        {
            float ascent = MathF.Max(0.75f * letter, row.Max(c => c.Ascent)), descent = MathF.Max(0.3f * letter, row.Max(c => c.Descent));
            y += ascent;
            foreach (var (i, cell) in row.Index()) body.Children.Add((cell, starts[i] + (widths[i] - cell.Width) * (Align(i) switch { 'l' => 0, 'r' => 1, _ => 0.5f }), y));
            y += descent;
            tops.Add(y);
            y += gapY;
        }
        float height = tops[^1];
        foreach (int line in t.Lines.Where(l => l < tops.Count)) body.AddRule(new Rect(0, tops[line] + (line > 0 && line < tops.Count - 1 ? gapY / 2 : 0) - thin / 2, width, thin));
        foreach (int bar in bars) body.AddRule(new Rect(bar == 0 ? 0 : bar >= columns ? width - thin : (starts[bar] + starts[bar - 1] + widths[bar - 1]) / 2, 0, thin, height));
        (body.Width, body.Ascent, body.Descent) = (width, 0, height);

        // The middle of the table stands where the fraction bars are.
        var box = new MathBox().Add(body, 0, -height / 2 - axis);
        return t.Left == 0 && t.Right == 0 ? box : Enclose(Tall(t.Left, height, outer), box, Tall(t.Right, height, outer));
    }
}
