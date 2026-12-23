using System.Buffers.Binary;
using AwAUI;
using AwAUI.Graphics.Text;
using AwAUI.Text;

namespace OpenMSnip.Core;

/// <summary>Distances of the OpenType MATH table, in its order.</summary>
enum MathConstant
{
    Leading, AxisHeight, AccentBaseHeight, FlattenedAccentBaseHeight, SubscriptShiftDown, SubscriptTopMax, SubscriptBaselineDropMin, SuperscriptShiftUp, SuperscriptShiftUpCramped, SuperscriptBottomMin,
    SuperscriptBaselineDropMax, SubSuperscriptGapMin, SuperscriptBottomMaxWithSubscript, SpaceAfterScript, UpperLimitGapMin, UpperLimitBaselineRiseMin, LowerLimitGapMin, LowerLimitBaselineDropMin,
    StackTopShiftUp, StackTopDisplayShiftUp, StackBottomShiftDown, StackBottomDisplayShiftDown, StackGapMin, StackDisplayGapMin, StretchStackTopShiftUp, StretchStackBottomShiftDown, StretchStackGapAboveMin, StretchStackGapBelowMin,
    FractionNumeratorShiftUp, FractionNumeratorDisplayShiftUp, FractionDenominatorShiftDown, FractionDenominatorDisplayShiftDown, FractionNumeratorGapMin, FractionNumeratorDisplayGapMin, FractionRuleThickness, FractionDenominatorGapMin,
    FractionDenominatorDisplayGapMin, SkewedFractionHorizontalGap, SkewedFractionVerticalGap, OverbarVerticalGap, OverbarRuleThickness, OverbarExtraAscender, UnderbarVerticalGap, UnderbarRuleThickness, UnderbarExtraDescender,
    RadicalVerticalGap, RadicalDisplayVerticalGap, RadicalRuleThickness, RadicalExtraAscender, RadicalKernBeforeDegree, RadicalKernAfterDegree,
}

/// <summary>One piece of a bracket that is put together from several glyphs.</summary>
readonly record struct GlyphPart(ushort Glyph, float StartOverlap, float EndOverlap, float Length, bool Repeats);

/// <summary>Cambria Math, which every Windows has, with the table that tells how formulas are built. Without that font the letters come from other fonts and brackets are stretched.</summary>
sealed class MathFont
{
    static readonly Lazy<MathFont> s_shared = new(() => new MathFont());
    public static MathFont Shared => s_shared.Value;

    readonly FontManager _fonts = TextRendering.Engine.Fonts;
    readonly ReadOnlyMemory<byte> _table;
    readonly Dictionary<int, FontFace?> _fallbacks = [];
    readonly Lock _lock = new();
    readonly float _em;

    public FontFace Face { get; }
    /// <summary>Font for the parts of the source that cannot be drawn.</summary>
    public FontFace Code { get; }

    MathFont()
    {
        Face = _fonts.Match(new FontQuery(["Cambria Math", "Cambria", "Segoe UI Symbol", "Segoe UI"])) ?? throw new InvalidOperationException("Windows has no usable font");
        Code = _fonts.Match(new FontQuery(["Cascadia Mono", "Consolas", "Courier New"])) ?? Face;
        _em = Face.Metrics.UnitsPerEm;
        // 'MATH'
        _table = Face.GetTable(0x4D415448);
    }

    int U16(int at) => at >= 0 && at + 2 <= _table.Length ? BinaryPrimitives.ReadUInt16BigEndian(_table.Span[at..]) : 0;
    int I16(int at) => (short)U16(at);

    bool HasTable => _table.Length > 10;

    /// <summary>A distance in units of the letter size.</summary>
    public float this[MathConstant c] => HasTable ? I16(U16(4) + 8 + (int)c * 4) / _em : c switch
    {
        // The proportions of Computer Modern, for a computer without Cambria Math.
        MathConstant.AxisHeight => 0.25f, MathConstant.AccentBaseHeight => 0.45f, MathConstant.SubscriptShiftDown => 0.2f, MathConstant.SubscriptTopMax => 0.36f, MathConstant.SubscriptBaselineDropMin => 0.1f,
        MathConstant.SuperscriptShiftUp => 0.38f, MathConstant.SuperscriptShiftUpCramped => 0.29f, MathConstant.SuperscriptBottomMin => 0.12f, MathConstant.SuperscriptBaselineDropMax => 0.3f, MathConstant.SubSuperscriptGapMin => 0.16f,
        MathConstant.SuperscriptBottomMaxWithSubscript => 0.36f, MathConstant.UpperLimitGapMin or MathConstant.LowerLimitGapMin => 0.12f, MathConstant.UpperLimitBaselineRiseMin => 0.2f, MathConstant.LowerLimitBaselineDropMin => 0.6f,
        MathConstant.StackTopShiftUp => 0.44f, MathConstant.StackTopDisplayShiftUp => 0.68f, MathConstant.StackBottomShiftDown => 0.35f, MathConstant.StackBottomDisplayShiftDown => 0.69f, MathConstant.StackGapMin => 0.12f, MathConstant.StackDisplayGapMin => 0.28f,
        MathConstant.FractionNumeratorShiftUp => 0.39f, MathConstant.FractionNumeratorDisplayShiftUp => 0.68f, MathConstant.FractionDenominatorShiftDown => 0.35f, MathConstant.FractionDenominatorDisplayShiftDown => 0.69f,
        MathConstant.FractionNumeratorDisplayGapMin or MathConstant.FractionDenominatorDisplayGapMin or MathConstant.OverbarVerticalGap or MathConstant.UnderbarVerticalGap => 0.12f, MathConstant.RadicalDisplayVerticalGap => 0.15f,
        MathConstant.RadicalKernBeforeDegree => 0.28f, MathConstant.RadicalKernAfterDegree => -0.55f, MathConstant.Leading => 0.15f, _ => 0.045f,
    };

    public float ScriptScale => HasTable ? I16(U16(4)) / 100f : 0.7f;
    public float ScriptScriptScale => HasTable ? I16(U16(4) + 2) / 100f : 0.5f;
    public float RadicalDegreeRaise => HasTable ? I16(U16(4) + 212) / 100f : 0.6f;
    /// <summary>Height from which a symbol such as ∑ counts as the large one, in units of the letter size.</summary>
    public float LargeOperatorHeight => HasTable ? U16(U16(4) + 6) / _em : 1.4f;

    /// <summary>The font that has a character, and its glyph.</summary>
    public (FontFace Face, ushort Glyph)? Find(int codePoint, FontFace? preferred = null)
    {
        if (preferred is not null && preferred.TryGetGlyph(codePoint, out var glyph)) return (preferred, glyph);
        if (Face.TryGetGlyph(codePoint, out glyph)) return (Face, glyph);
        FontFace? face;
        lock (_lock) if (!_fallbacks.TryGetValue(codePoint, out face)) _fallbacks[codePoint] = face = _fonts.Fallback(codePoint, new FontQuery("Segoe UI Symbol"), null);
        return face is not null && face.TryGetGlyph(codePoint, out glyph) ? (face, glyph) : null;
    }

    public FontFace TextFace(bool bold, bool italic, bool sans, bool mono) =>
        mono ? Code : _fonts.Match(new FontQuery([sans ? "Segoe UI" : "Cambria", "Segoe UI"], bold ? FontWeight.Bold : FontWeight.Normal, italic ? FontStyle.Italic : FontStyle.Normal)) ?? Face;

    // ---- the table ----

    int CoverageIndex(int at, int glyph)
    {
        int count = U16(at + 2);
        if (U16(at) == 1)
        {
            int low = 0, high = count - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2, g = U16(at + 4 + middle * 2);
                if (g == glyph) return middle;
                if (g < glyph) low = middle + 1; else high = middle - 1;
            }
            return -1;
        }
        for (int i = 0; i < count; i++)
        {
            int range = at + 4 + i * 6;
            if (glyph >= U16(range) && glyph <= U16(range + 2)) return U16(range + 4) + glyph - U16(range);
        }
        return -1;
    }

    float? GlyphInfo(int which, FontFace face, ushort glyph)
    {
        if (!HasTable || face != Face || U16(6) is not (> 0 and var info) || U16(info + which) is not (> 0 and var offset)) return null;
        int table = info + offset, index = CoverageIndex(table + U16(table), glyph);
        return index >= 0 && index < U16(table + 2) ? I16(table + 4 + index * 4) / _em : null;
    }

    /// <summary>How far a slanted glyph reaches over its width, for the place of a superscript.</summary>
    public float ItalicCorrection(FontFace face, ushort glyph) => GlyphInfo(0, face, glyph) ?? 0;
    /// <summary>The place above a glyph where an accent belongs.</summary>
    public float? AccentPlace(FontFace face, ushort glyph) => GlyphInfo(2, face, glyph);

    int Construction(ushort glyph, bool vertical)
    {
        if (!HasTable || U16(8) is not (> 0 and var variants)) return 0;
        int coverage = U16(variants + (vertical ? 2 : 4));
        if (coverage == 0) return 0;
        int index = CoverageIndex(variants + coverage, glyph), verticalCount = U16(variants + 6);
        return index < 0 || index >= U16(variants + (vertical ? 6 : 8)) ? 0 : variants + U16(variants + 10 + (index + (vertical ? 0 : verticalCount)) * 2);
    }

    /// <summary>Larger forms of a glyph with their size, from small to large.</summary>
    public IEnumerable<(ushort Glyph, float Size)> Variants(ushort glyph, bool vertical)
    {
        if (Construction(glyph, vertical) is not (> 0 and var at)) yield break;
        for (int i = 0; i < U16(at + 2); i++) yield return ((ushort)U16(at + 4 + i * 4), U16(at + 6 + i * 4) / _em);
    }

    /// <summary>The pieces that build a glyph of any size, from the bottom to the top or from left to right.</summary>
    public List<GlyphPart> Parts(ushort glyph, bool vertical)
    {
        var parts = new List<GlyphPart>();
        if (Construction(glyph, vertical) is not (> 0 and var at) || U16(at) is not (> 0 and var offset)) return parts;
        int assembly = at + offset;
        for (int i = 0; i < U16(assembly + 4); i++)
        {
            int p = assembly + 6 + i * 10;
            parts.Add(new GlyphPart((ushort)U16(p), U16(p + 2) / _em, U16(p + 4) / _em, U16(p + 6) / _em, (U16(p + 8) & 1) != 0));
        }
        return parts;
    }

    public float MinimumOverlap => HasTable && U16(8) is > 0 and var variants ? U16(variants) / _em : 0;
}
