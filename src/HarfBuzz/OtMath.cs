// Port of hb-ot-math.h / hb-ot-math.cc: the public MATH table API.
using HarfBuzz.OT.Layout;

namespace HarfBuzz;

/// <summary>The MATH table constants (<c>hb_ot_math_constant_t</c>).</summary>
public enum MathConstant
{
    ScriptPercentScaleDown = 0,
    ScriptScriptPercentScaleDown = 1,
    DelimitedSubFormulaMinHeight = 2,
    DisplayOperatorMinHeight = 3,
    MathLeading = 4,
    AxisHeight = 5,
    AccentBaseHeight = 6,
    FlattenedAccentBaseHeight = 7,
    SubscriptShiftDown = 8,
    SubscriptTopMax = 9,
    SubscriptBaselineDropMin = 10,
    SuperscriptShiftUp = 11,
    SuperscriptShiftUpCramped = 12,
    SuperscriptBottomMin = 13,
    SuperscriptBaselineDropMax = 14,
    SubSuperscriptGapMin = 15,
    SuperscriptBottomMaxWithSubscript = 16,
    SpaceAfterScript = 17,
    UpperLimitGapMin = 18,
    UpperLimitBaselineRiseMin = 19,
    LowerLimitGapMin = 20,
    LowerLimitBaselineDropMin = 21,
    StackTopShiftUp = 22,
    StackTopDisplayStyleShiftUp = 23,
    StackBottomShiftDown = 24,
    StackBottomDisplayStyleShiftDown = 25,
    StackGapMin = 26,
    StackDisplayStyleGapMin = 27,
    StretchStackTopShiftUp = 28,
    StretchStackBottomShiftDown = 29,
    StretchStackGapAboveMin = 30,
    StretchStackGapBelowMin = 31,
    FractionNumeratorShiftUp = 32,
    FractionNumeratorDisplayStyleShiftUp = 33,
    FractionDenominatorShiftDown = 34,
    FractionDenominatorDisplayStyleShiftDown = 35,
    FractionNumeratorGapMin = 36,
    FractionNumDisplayStyleGapMin = 37,
    FractionRuleThickness = 38,
    FractionDenominatorGapMin = 39,
    FractionDenomDisplayStyleGapMin = 40,
    SkewedFractionHorizontalGap = 41,
    SkewedFractionVerticalGap = 42,
    OverbarVerticalGap = 43,
    OverbarRuleThickness = 44,
    OverbarExtraAscender = 45,
    UnderbarVerticalGap = 46,
    UnderbarRuleThickness = 47,
    UnderbarExtraDescender = 48,
    RadicalVerticalGap = 49,
    RadicalDisplayStyleVerticalGap = 50,
    RadicalRuleThickness = 51,
    RadicalExtraAscender = 52,
    RadicalKernBeforeDegree = 53,
    RadicalKernAfterDegree = 54,
    RadicalDegreeBottomRaisePercent = 55,
}

/// <summary>The corner of a glyph a math kerning applies to (<c>hb_ot_math_kern_t</c>).</summary>
public enum MathKern
{
    TopRight = 0,
    TopLeft = 1,
    BottomRight = 2,
    BottomLeft = 3,
}

/// <summary>A math kerning entry (<c>hb_ot_math_kern_entry_t</c>).</summary>
public readonly record struct MathKernEntry(int MaxCorrectionHeight, int KernValue);

/// <summary>A size variant of a math glyph (<c>hb_ot_math_glyph_variant_t</c>).</summary>
public readonly record struct MathGlyphVariant(uint Glyph, int Advance);

/// <summary>Flags of a glyph assembly part (<c>hb_ot_math_glyph_part_flags_t</c>).</summary>
[Flags]
public enum MathGlyphPartFlags : uint
{
    None = 0,
    /// <summary>The part can be skipped or repeated.</summary>
    Extender = 1,
}

/// <summary>A part of a math glyph assembly (<c>hb_ot_math_glyph_part_t</c>).</summary>
public readonly record struct MathGlyphPart(uint Glyph, int StartConnectorLength, int EndConnectorLength, int FullAdvance, MathGlyphPartFlags Flags);

/// <summary>The OpenType MATH table API (<c>hb_ot_math_*</c>).</summary>
public static class OtMath
{
    /// <summary><c>hb_ot_math_has_data</c>.</summary>
    public static bool HasData(Face face) => MathTable.Get(face).HasData;

    /// <summary><c>hb_ot_math_get_constant</c>: scaled by the font, except the percentages.</summary>
    public static int GetConstant(Font font, MathConstant constant)
    {
        MathTable math = MathTable.Get(font.Face);
        // Cambria Math swaps displayOperatorMinHeight and delimitedSubFormulaMinHeight
        // (harfbuzz#4653); do as Microsoft's implementation does.
        if (constant is MathConstant.DisplayOperatorMinHeight or MathConstant.DelimitedSubFormulaMinHeight && math.IsBadCambria())
        {
            constant = constant == MathConstant.DisplayOperatorMinHeight
                ? MathConstant.DelimitedSubFormulaMinHeight
                : MathConstant.DisplayOperatorMinHeight;
        }
        return math.GetConstant(constant, font);
    }

    /// <summary><c>hb_ot_math_get_glyph_italics_correction</c> (0 if none).</summary>
    public static int GetGlyphItalicsCorrection(Font font, uint glyph) => MathTable.Get(font.Face).GetItalicsCorrection(glyph, font);

    /// <summary><c>hb_ot_math_get_glyph_top_accent_attachment</c> (half the advance if none).</summary>
    public static int GetGlyphTopAccentAttachment(Font font, uint glyph) => MathTable.Get(font.Face).GetTopAccentAttachment(glyph, font);

    /// <summary><c>hb_ot_math_is_glyph_extended_shape</c>.</summary>
    public static bool IsGlyphExtendedShape(Face face, uint glyph) => MathTable.Get(face).IsExtendedShape(glyph);

    /// <summary><c>hb_ot_math_get_glyph_kerning</c>.</summary>
    public static int GetGlyphKerning(Font font, uint glyph, MathKern kern, int correctionHeight) =>
        MathTable.Get(font.Face).GetKerning(glyph, kern, correctionHeight, font);

    /// <summary><c>hb_ot_math_get_glyph_kernings</c>: fills <paramref name="entries"/> from
    /// <paramref name="start"/>; returns the total number of entries.</summary>
    public static int GetGlyphKernings(Font font, uint glyph, MathKern kern, int start, Span<MathKernEntry> entries, out int count) =>
        MathTable.Get(font.Face).GetKernings(glyph, kern, start, entries, out count, font);

    /// <summary><c>hb_ot_math_get_glyph_variants</c>: returns the total number of variants.</summary>
    public static int GetGlyphVariants(Font font, uint glyph, Direction direction, int start, Span<MathGlyphVariant> variants, out int count) =>
        MathTable.Get(font.Face).GetVariants(glyph, direction, font, start, variants, out count);

    /// <summary><c>hb_ot_math_get_min_connector_overlap</c>.</summary>
    public static int GetMinConnectorOverlap(Font font, Direction direction) =>
        MathTable.Get(font.Face).GetMinConnectorOverlap(direction, font);

    /// <summary><c>hb_ot_math_get_glyph_assembly</c>: returns the total number of parts.</summary>
    public static int GetGlyphAssembly(Font font, uint glyph, Direction direction, int start, Span<MathGlyphPart> parts, out int count, out int italicsCorrection) =>
        MathTable.Get(font.Face).GetParts(glyph, direction, font, start, parts, out count, out italicsCorrection);
}
