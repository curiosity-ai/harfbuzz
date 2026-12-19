// Port of hb-ot-shape-fallback.cc: fallback mark positioning and space widths.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

internal static class CombiningClass
{
    public const uint NotReordered = 0, AttachedBelowLeft = 200, AttachedBelow = 202, AttachedAbove = 214,
        AttachedAboveRight = 216, BelowLeft = 218, Below = 220, BelowRight = 222, Left = 224, Right = 226,
        AboveLeft = 228, Above = 230, AboveRight = 232, DoubleBelow = 233, DoubleAbove = 234;
}

internal static class Fallback
{
    private static uint RecategorizeCombiningClass(uint u, uint klass)
    {
        if (klass >= 200)
        {
            return klass;
        }
        if ((u & ~0xFFu) == 0x0E00u)
        {
            if (klass == 0)
            {
                switch (u)
                {
                    case 0x0E31u or 0x0E34u or 0x0E35u or 0x0E36u or 0x0E37u or 0x0E47u or 0x0E4Cu or 0x0E4Du or 0x0E4Eu:
                        klass = CombiningClass.AboveRight;
                        break;
                    case 0x0EB1u or 0x0EB4u or 0x0EB5u or 0x0EB6u or 0x0EB7u or 0x0EBBu or 0x0ECCu or 0x0ECDu:
                        klass = CombiningClass.Above;
                        break;
                    case 0x0EBCu:
                        klass = CombiningClass.Below;
                        break;
                }
            }
            else if (u == 0x0E3Au)
            {
                klass = CombiningClass.BelowRight;
            }
        }
        return klass switch
        {
            // Hebrew: sheva, hataf segol/patah/qamats, hiriq, tsere, segol, patah, qamats, qubuts, meteg.
            22 or 15 or 16 or 17 or 23 or 18 or 19 or 20 or 21 or 24 or 25 => CombiningClass.Below,
            13 => CombiningClass.AttachedAbove, // rafe
            10 => CombiningClass.AboveRight, // shin dot
            11 or 14 => CombiningClass.AboveLeft, // sin dot, holam
            26 => CombiningClass.Above, // point varika
            12 => klass, // dagesh
            // Arabic and Syriac.
            28 or 29 or 31 or 32 or 27 or 34 or 35 or 36 => CombiningClass.Above,
            30 or 33 => CombiningClass.Below,
            // Thai.
            3 => CombiningClass.BelowRight,
            107 => CombiningClass.AboveRight,
            // Lao.
            118 => CombiningClass.Below,
            122 => CombiningClass.Above,
            // Tibetan.
            129 => CombiningClass.Below,
            132 => CombiningClass.Above,
            131 => CombiningClass.Below,
            _ => klass,
        };
    }

    public static void RecategorizeMarks(Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (GlyphInfoProps.GeneralCategory(info[i]) == Unicode.GeneralCategory.NonSpacingMark)
            {
                uint cc = GlyphInfoProps.GetModifiedCombiningClass(info[i]);
                cc = RecategorizeCombiningClass(info[i].Codepoint, cc);
                GlyphInfoProps.SetModifiedCombiningClass(ref info[i], cc);
            }
        }
    }

    private static void ZeroMarkAdvances(Buffer buffer, int start, int end, bool adjustOffsetsWhenZeroing)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = start; i < end; i++)
        {
            if (GlyphInfoProps.GeneralCategory(info[i]) == Unicode.GeneralCategory.NonSpacingMark)
            {
                if (adjustOffsetsWhenZeroing)
                {
                    buffer.Pos[i].XOffset = Buffer.SaturateSub(buffer.Pos[i].XOffset, buffer.Pos[i].XAdvance);
                    buffer.Pos[i].YOffset = Buffer.SaturateSub(buffer.Pos[i].YOffset, buffer.Pos[i].YAdvance);
                }
                buffer.Pos[i].XAdvance = 0;
                buffer.Pos[i].YAdvance = 0;
            }
        }
    }

    private static int Clamp(long v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);

    private static void PositionMark(Font font, Buffer buffer, ref GlyphExtents baseExtents, int i, uint combiningClass)
    {
        if (!font.TryGetGlyphExtents(buffer.Info[i].Codepoint, out GlyphExtents markExtents))
        {
            return;
        }
        int yGap = font.YScale / 16;
        ref GlyphPosition pos = ref buffer.Pos[i];
        pos.XOffset = pos.YOffset = 0;

        bool centered = false;
        switch (combiningClass)
        {
            case CombiningClass.DoubleBelow or CombiningClass.DoubleAbove:
                if (buffer.Direction == Direction.LeftToRight)
                {
                    pos.XOffset = Clamp((long)baseExtents.XBearing + baseExtents.Width - (markExtents.Width / 2) - markExtents.XBearing);
                }
                else if (buffer.Direction == Direction.RightToLeft)
                {
                    pos.XOffset = Clamp((long)baseExtents.XBearing - (markExtents.Width / 2) - markExtents.XBearing);
                }
                else
                {
                    centered = true;
                }
                break;
            case CombiningClass.AttachedBelowLeft or CombiningClass.BelowLeft or CombiningClass.AboveLeft:
                pos.XOffset = Buffer.SaturateSub(baseExtents.XBearing, markExtents.XBearing);
                break;
            case CombiningClass.AttachedAboveRight or CombiningClass.BelowRight or CombiningClass.AboveRight:
                pos.XOffset = Clamp((long)baseExtents.XBearing + baseExtents.Width - markExtents.Width - markExtents.XBearing);
                break;
            default:
                centered = true;
                break;
        }
        if (centered)
        {
            pos.XOffset = Clamp((long)baseExtents.XBearing + (((long)baseExtents.Width - markExtents.Width) / 2) - markExtents.XBearing);
        }

        switch (combiningClass)
        {
            case CombiningClass.DoubleBelow or CombiningClass.BelowLeft or CombiningClass.Below or CombiningClass.BelowRight
                or CombiningClass.AttachedBelowLeft or CombiningClass.AttachedBelow:
                if (combiningClass is not (CombiningClass.AttachedBelowLeft or CombiningClass.AttachedBelow))
                {
                    baseExtents.Height = Buffer.SaturateSub(baseExtents.Height, yGap);
                }
                pos.YOffset = Clamp((long)baseExtents.YBearing + baseExtents.Height - markExtents.YBearing);
                if ((yGap > 0) == (pos.YOffset > 0))
                {
                    baseExtents.Height = Buffer.SaturateSub(baseExtents.Height, pos.YOffset);
                    pos.YOffset = 0;
                }
                baseExtents.Height = Buffer.SaturateAdd(baseExtents.Height, markExtents.Height);
                break;
            case CombiningClass.DoubleAbove or CombiningClass.AboveLeft or CombiningClass.Above or CombiningClass.AboveRight
                or CombiningClass.AttachedAbove or CombiningClass.AttachedAboveRight:
                if (combiningClass is not (CombiningClass.AttachedAbove or CombiningClass.AttachedAboveRight))
                {
                    baseExtents.YBearing = Buffer.SaturateAdd(baseExtents.YBearing, yGap);
                    baseExtents.Height = Buffer.SaturateSub(baseExtents.Height, yGap);
                }
                pos.YOffset = Clamp((long)baseExtents.YBearing - markExtents.YBearing - markExtents.Height);
                if ((yGap > 0) != (pos.YOffset > 0))
                {
                    int correction = -(pos.YOffset / 2);
                    baseExtents.YBearing = Buffer.SaturateAdd(baseExtents.YBearing, correction);
                    baseExtents.Height = Buffer.SaturateSub(baseExtents.Height, correction);
                    pos.YOffset = Buffer.SaturateAdd(pos.YOffset, correction);
                }
                baseExtents.YBearing = Buffer.SaturateSub(baseExtents.YBearing, markExtents.Height);
                baseExtents.Height = Buffer.SaturateAdd(baseExtents.Height, markExtents.Height);
                break;
        }
    }

    private static int SaturateNeg(int v) => v == int.MinValue ? int.MaxValue : -v;

    private static void PositionAroundBase(ShapePlan plan, Font font, Buffer buffer, int @base, int end, bool adjustOffsetsWhenZeroing)
    {
        Direction horizDir = Direction.Invalid;
        buffer.UnsafeToBreak(@base, end);
        if (!font.TryGetGlyphExtents(buffer.Info[@base].Codepoint, out GlyphExtents baseExtents))
        {
            ZeroMarkAdvances(buffer, @base + 1, end, adjustOffsetsWhenZeroing);
            return;
        }
        baseExtents.YBearing = Buffer.SaturateAdd(baseExtents.YBearing, buffer.Pos[@base].YOffset);
        baseExtents.XBearing = buffer.Pos[@base].XOffset;
        baseExtents.Width = font.GetGlyphHAdvance(buffer.Info[@base].Codepoint);

        uint ligId = GlyphInfoProps.GetLigId(buffer.Info[@base]);
        int numLigComponents = (int)GlyphInfoProps.GetLigNumComps(buffer.Info[@base]);
        int xOffset = 0, yOffset = 0;
        if (buffer.Direction.IsForward())
        {
            xOffset = SaturateNeg(buffer.Pos[@base].XAdvance);
            yOffset = SaturateNeg(buffer.Pos[@base].YAdvance);
        }
        GlyphExtents componentExtents = baseExtents;
        int lastLigComponent = -1;
        uint lastCombiningClass = 255;
        GlyphExtents clusterExtents = baseExtents;
        GlyphInfo[] info = buffer.Info;
        for (int i = @base + 1; i < end; i++)
        {
            if (GlyphInfoProps.GetModifiedCombiningClass(info[i]) != 0)
            {
                if (numLigComponents > 1)
                {
                    uint thisLigId = GlyphInfoProps.GetLigId(info[i]);
                    int thisLigComponent = (int)GlyphInfoProps.GetLigComp(info[i]) - 1;
                    if (ligId == 0 || ligId != thisLigId || thisLigComponent >= numLigComponents)
                    {
                        thisLigComponent = numLigComponents - 1;
                    }
                    if (lastLigComponent != thisLigComponent)
                    {
                        lastLigComponent = thisLigComponent;
                        lastCombiningClass = 255;
                        componentExtents = baseExtents;
                        if (horizDir == Direction.Invalid)
                        {
                            horizDir = plan.Props.Direction.IsHorizontal() ? plan.Props.Direction : plan.Props.Script.HorizontalDirection;
                        }
                        componentExtents.XBearing = horizDir == Direction.LeftToRight
                            ? Clamp(componentExtents.XBearing + ((long)thisLigComponent * componentExtents.Width / numLigComponents))
                            : Clamp(componentExtents.XBearing + ((long)(numLigComponents - 1 - thisLigComponent) * componentExtents.Width / numLigComponents));
                        componentExtents.Width /= numLigComponents;
                    }
                }
                uint thisCombiningClass = GlyphInfoProps.GetModifiedCombiningClass(info[i]);
                if (lastCombiningClass != thisCombiningClass)
                {
                    lastCombiningClass = thisCombiningClass;
                    clusterExtents = componentExtents;
                }
                PositionMark(font, buffer, ref clusterExtents, i, thisCombiningClass);
                buffer.Pos[i].XAdvance = 0;
                buffer.Pos[i].YAdvance = 0;
                buffer.Pos[i].XOffset = Buffer.SaturateAdd(buffer.Pos[i].XOffset, xOffset);
                buffer.Pos[i].YOffset = Buffer.SaturateAdd(buffer.Pos[i].YOffset, yOffset);
            }
            else if (buffer.Direction.IsForward())
            {
                xOffset = Buffer.SaturateSub(xOffset, buffer.Pos[i].XAdvance);
                yOffset = Buffer.SaturateSub(yOffset, buffer.Pos[i].YAdvance);
            }
            else
            {
                xOffset = Buffer.SaturateAdd(xOffset, buffer.Pos[i].XAdvance);
                yOffset = Buffer.SaturateAdd(yOffset, buffer.Pos[i].YAdvance);
            }
        }
    }

    private static void PositionCluster(ShapePlan plan, Font font, Buffer buffer, int start, int end, bool adjustOffsetsWhenZeroing)
    {
        if (end - start < 2)
        {
            return;
        }
        GlyphInfo[] info = buffer.Info;
        for (int i = start; i < end; i++)
        {
            if (!GlyphInfoProps.IsUnicodeMark(info[i]))
            {
                int j;
                for (j = i + 1; j < end; j++)
                {
                    if (GlyphInfoProps.IsHidden(info[j]) || GlyphInfoProps.IsDefaultIgnorable(info[j]))
                    {
                        continue;
                    }
                    if (!GlyphInfoProps.IsUnicodeMark(info[j]))
                    {
                        break;
                    }
                }
                PositionAroundBase(plan, font, buffer, i, j, adjustOffsetsWhenZeroing);
                i = j - 1;
            }
        }
    }

    public static void MarkPosition(ShapePlan plan, Font font, Buffer buffer, bool adjustOffsetsWhenZeroing)
    {
        int start = 0;
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 1; i < count; i++)
        {
            if (!GlyphInfoProps.IsUnicodeMark(info[i]) && !GlyphInfoProps.IsHidden(info[i]) && !GlyphInfoProps.IsDefaultIgnorable(info[i]))
            {
                PositionCluster(plan, font, buffer, start, i, adjustOffsetsWhenZeroing);
                start = i;
            }
        }
        PositionCluster(plan, font, buffer, start, count, adjustOffsetsWhenZeroing);
    }

    public static void Spaces(Font font, Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        bool horizontal = buffer.Direction.IsHorizontal();
        for (int i = 0; i < buffer.Len; i++)
        {
            if (!GlyphInfoProps.IsUnicodeSpace(info[i]) || GlyphInfoProps.Ligated(info[i]))
            {
                continue;
            }
            if (buffer.InvisibleGlyph != 0 && info[i].Codepoint == buffer.InvisibleGlyph)
            {
                if (horizontal)
                {
                    pos[i].XAdvance = +font.XScale / 4;
                }
                else
                {
                    pos[i].YAdvance = (int)(-(long)font.YScale / 4);
                }
            }
            UnicodeFuncs.Space spaceType = GlyphInfoProps.GetUnicodeSpaceFallbackType(info[i]);
            uint glyph;
            switch (spaceType)
            {
                case UnicodeFuncs.Space.NotSpace or UnicodeFuncs.Space.Regular:
                    break;
                case UnicodeFuncs.Space.Em or UnicodeFuncs.Space.Em2 or UnicodeFuncs.Space.Em3 or UnicodeFuncs.Space.Em4
                    or UnicodeFuncs.Space.Em5 or UnicodeFuncs.Space.Em6 or UnicodeFuncs.Space.Em16:
                {
                    int n = (int)spaceType;
                    if (horizontal)
                    {
                        pos[i].XAdvance = (int)(((long)font.XScale + (n / 2)) / n);
                    }
                    else
                    {
                        pos[i].YAdvance = (int)(-(((long)font.YScale + (n / 2)) / n));
                    }
                    break;
                }
                case UnicodeFuncs.Space.FourEm18:
                    if (horizontal)
                    {
                        pos[i].XAdvance = (int)((long)font.XScale * 4 / 18);
                    }
                    else
                    {
                        pos[i].YAdvance = (int)(-(long)font.YScale * 4 / 18);
                    }
                    break;
                case UnicodeFuncs.Space.Figure:
                    for (uint u = '0'; u <= '9'; u++)
                    {
                        if (font.TryGetNominalGlyph(u, out glyph))
                        {
                            if (horizontal)
                            {
                                pos[i].XAdvance = font.GetGlyphHAdvance(glyph);
                            }
                            else
                            {
                                pos[i].YAdvance = font.GetGlyphVAdvance(glyph);
                            }
                            break;
                        }
                    }
                    break;
                case UnicodeFuncs.Space.Punctuation:
                    if (font.TryGetNominalGlyph('.', out glyph) || font.TryGetNominalGlyph(',', out glyph))
                    {
                        if (horizontal)
                        {
                            pos[i].XAdvance = font.GetGlyphHAdvance(glyph);
                        }
                        else
                        {
                            pos[i].YAdvance = font.GetGlyphVAdvance(glyph);
                        }
                    }
                    break;
                case UnicodeFuncs.Space.Narrow:
                    if (horizontal)
                    {
                        pos[i].XAdvance /= 2;
                    }
                    else
                    {
                        pos[i].YAdvance /= 2;
                    }
                    break;
            }
        }
    }
}
