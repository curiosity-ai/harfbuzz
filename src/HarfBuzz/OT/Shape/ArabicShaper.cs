// Port of hb-ot-shaper-arabic.cc and hb-ot-shaper-arabic-joining-list.hh.
using HarfBuzz.OT.Layout;
using HarfBuzz.Unicode;

namespace HarfBuzz.OT.Shape;

/// <summary><c>arabic_shape_plan_t</c>.</summary>
internal sealed class ArabicShapePlan
{
    public readonly uint[] MaskArray = new uint[ArabicShaper.NumFeatures + 1];
    public ArabicFallbackPlan? FallbackPlan;
    public bool HasStch;
}

internal sealed class ArabicShaper : OtShaper
{
    // hb_arabic_joining_type_t
    public const uint JoiningTypeU = 0, JoiningTypeL = 1, JoiningTypeR = 2, JoiningTypeD = 3, JoiningGroupAlaph = 4,
        JoiningGroupDalathRish = 5, JoiningTypeT = 6, JoiningTypeX = 7;

    // arabic_action_t
    public const byte Isol = 0, Fina = 1, Fin2 = 2, Fin3 = 3, Medi = 4, Med2 = 5, Init = 6, None = 7, NumFeatures = 7,
        StchFixed = 8, StchRepeating = 9;

    private const ScratchFlags HasStchFlag = ScratchFlags.Shaper0;

    internal static readonly uint[] Features =
    [
        OtTags.T("isol"), OtTags.T("fina"), OtTags.T("fin2"), OtTags.T("fin3"), OtTags.T("medi"), OtTags.T("med2"), OtTags.T("init"),
    ];

    private readonly record struct Entry(byte PrevAction, byte CurrAction, ushort NextState);

    private static readonly Entry[,] StateTable =
    {
        // jt_U, jt_L, jt_R, jt_D, jg_ALAPH, jg_DALATH_RISH
        { new(None, None, 0), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 6) },
        { new(None, None, 0), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 2), new(None, Fin2, 5), new(None, Isol, 6) },
        { new(None, None, 0), new(None, Isol, 2), new(Init, Fina, 1), new(Init, Fina, 3), new(Init, Fina, 4), new(Init, Fina, 6) },
        { new(None, None, 0), new(None, Isol, 2), new(Medi, Fina, 1), new(Medi, Fina, 3), new(Medi, Fina, 4), new(Medi, Fina, 6) },
        { new(None, None, 0), new(None, Isol, 2), new(Med2, Isol, 1), new(Med2, Isol, 2), new(Med2, Fin2, 5), new(Med2, Isol, 6) },
        { new(None, None, 0), new(None, Isol, 2), new(Isol, Isol, 1), new(Isol, Isol, 2), new(Isol, Fin2, 5), new(Isol, Isol, 6) },
        { new(None, None, 0), new(None, Isol, 2), new(None, Isol, 1), new(None, Isol, 2), new(None, Fin3, 5), new(None, Isol, 6) },
    };

    public static uint GetJoiningType(uint u, GeneralCategory genCat)
    {
        uint jType = ShaperTables.JoiningType(u);
        if (jType != JoiningTypeX)
        {
            return jType;
        }
        return genCat is GeneralCategory.NonSpacingMark or GeneralCategory.EnclosingMark or GeneralCategory.Format ? JoiningTypeT : JoiningTypeU;
    }

    private static bool FeatureIsSyriac(uint tag) => (byte)tag is (byte)'2' or (byte)'3';

    public static bool HasArabicJoining(Script script) => ScriptTag.ToString(script.Tag) switch
    {
        "Adlm" or "Arab" or "Chrs" or "Rohg" or "Mand" or "Mani" or "Mong" or "Nkoo" or "Ougr" or "Phag" or "Phlp" or "Sogd" or "Syrc" => true,
        _ => false,
    };

    public override bool HasCollectFeatures => true;

    public override void CollectFeatures(ShapePlanner planner)
    {
        MapBuilder map = planner.Map;
        map.EnableFeature("stch");
        map.AddGsubPause(RecordStch);
        map.EnableFeature("ccmp", FeatureFlags.ManualZwj);
        map.EnableFeature("locl", FeatureFlags.ManualZwj);
        map.AddGsubPause(null);
        bool isArabic = planner.Props.Script == Script.Arabic;
        bool useFallback = isArabic;
        for (int i = 0; i < NumFeatures; i++)
        {
            bool hasFallback = isArabic && !FeatureIsSyriac(Features[i]);
            if (useFallback && hasFallback && map.HasFeature(Features[i]))
            {
                useFallback = false;
            }
            map.AddFeature(Features[i], FeatureFlags.ManualZwj | (hasFallback ? FeatureFlags.HasFallback : FeatureFlags.None));
            map.AddGsubPause(null);
        }
        map.AddGsubPause(DeallocateBufferVar);
        map.EnableFeature("rlig", FeatureFlags.ManualZwj | FeatureFlags.HasFallback);
        if (isArabic)
        {
            map.AddGsubPause(useFallback ? FallbackShape : null);
        }
        map.EnableFeature("calt", FeatureFlags.ManualZwj);
        if (!map.HasFeature(OtTags.T("rclt")))
        {
            map.AddGsubPause(null);
        }
        map.EnableFeature("liga", FeatureFlags.ManualZwj);
        map.EnableFeature("clig", FeatureFlags.ManualZwj);
        map.EnableFeature("mset", FeatureFlags.ManualZwj);
    }

    private static bool DeallocateBufferVar(ShapePlan plan, Font font, Buffer buffer) => false;

    public static ArabicShapePlan CreateArabicPlan(ShapePlan plan)
    {
        var arabicPlan = new ArabicShapePlan { HasStch = plan.Map.Get1Mask(OtTags.T("stch")) != 0 };
        for (int i = 0; i < NumFeatures; i++)
        {
            arabicPlan.MaskArray[i] = plan.Map.Get1Mask(Features[i]) & ~plan.UserGlobalMask;
        }
        return arabicPlan;
    }

    public override object? DataCreate(ShapePlan plan) => CreateArabicPlan(plan);

    private static void ArabicJoining(Buffer buffer)
    {
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        int prev = -1;
        int state = 0;
        for (int i = 0; i < buffer.ContextLen[0]; i++)
        {
            uint c = buffer.Context[0][i];
            uint thisType = GetJoiningType(c, UnicodeFuncs.GeneralCategory(c));
            if (thisType == JoiningTypeT)
            {
                continue;
            }
            state = StateTable[state, thisType].NextState;
            break;
        }
        for (int i = 0; i < count; i++)
        {
            uint thisType = GetJoiningType(info[i].Codepoint, GlyphInfoProps.GeneralCategory(info[i]));
            if (thisType == JoiningTypeT)
            {
                info[i].ShaperAuxiliary = None;
                continue;
            }
            Entry entry = StateTable[state, thisType];
            if (entry.PrevAction != None && prev != -1)
            {
                info[prev].ShaperAuxiliary = entry.PrevAction;
                buffer.SafeToInsertTatweel(prev, i + 1);
            }
            else if (prev == -1)
            {
                if (thisType >= JoiningTypeR)
                {
                    buffer.UnsafeToConcatFromOutBuffer(0, i + 1);
                }
            }
            else if (thisType >= JoiningTypeR || (state >= 2 && state <= 5))
            {
                buffer.UnsafeToConcat(prev, i + 1);
            }
            info[i].ShaperAuxiliary = entry.CurrAction;
            prev = i;
            state = entry.NextState;
        }
        for (int i = 0; i < buffer.ContextLen[1]; i++)
        {
            uint c = buffer.Context[1][i];
            uint thisType = GetJoiningType(c, UnicodeFuncs.GeneralCategory(c));
            if (thisType == JoiningTypeT)
            {
                continue;
            }
            Entry entry = StateTable[state, thisType];
            if (entry.PrevAction != None && prev != -1)
            {
                info[prev].ShaperAuxiliary = entry.PrevAction;
                buffer.SafeToInsertTatweel(prev, buffer.Len);
            }
            else if (state >= 2 && state <= 5)
            {
                buffer.UnsafeToConcat(prev, buffer.Len);
            }
            break;
        }
    }

    private static void MongolianVariationSelectors(Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 1; i < buffer.Len; i++)
        {
            if (info[i].Codepoint is (>= 0x180Bu and <= 0x180Du) or 0x180Fu)
            {
                info[i].ShaperAuxiliary = info[i - 1].ShaperAuxiliary;
            }
        }
    }

    public static void SetupMasksArabicPlan(ArabicShapePlan arabicPlan, Buffer buffer, Script script)
    {
        ArabicJoining(buffer);
        if (script == Script.Mongolian)
        {
            MongolianVariationSelectors(buffer);
        }
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].Mask |= arabicPlan.MaskArray[info[i].ShaperAuxiliary];
        }
    }

    public override void SetupMasks(ShapePlan plan, Buffer buffer, Font font) =>
        SetupMasksArabicPlan((ArabicShapePlan)plan.Data!, buffer, plan.Props.Script);

    private static bool FallbackShape(ShapePlan plan, Font font, Buffer buffer)
    {
        var arabicPlan = (ArabicShapePlan)plan.Data!;
        ArabicFallbackPlan? fallbackPlan = Volatile.Read(ref arabicPlan.FallbackPlan);
        if (fallbackPlan is null)
        {
            fallbackPlan = ArabicFallbackPlan.Create(plan, font);
            fallbackPlan = Interlocked.CompareExchange(ref arabicPlan.FallbackPlan, fallbackPlan, null) ?? fallbackPlan;
        }
        fallbackPlan.Shape(font, buffer);
        return true;
    }

    private static bool RecordStch(ShapePlan plan, Font font, Buffer buffer)
    {
        var arabicPlan = plan.Data as ArabicShapePlan ?? (plan.Data as UseShapePlan)?.ArabicPlan;
        if (arabicPlan is null || !arabicPlan.HasStch)
        {
            return false;
        }
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (GlyphInfoProps.Multiplied(info[i]))
            {
                uint comp = GlyphInfoProps.GetLigComp(info[i]);
                info[i].ShaperAuxiliary = comp % 2 != 0 ? StchRepeating : StchFixed;
                buffer.ScratchFlags |= HasStchFlag;
            }
        }
        return false;
    }

    private static bool IsStch(byte action) => action is StchFixed or StchRepeating;

    private static bool IsWord(GeneralCategory gc) => gc is GeneralCategory.Unassigned or GeneralCategory.PrivateUse
        or GeneralCategory.ModifierLetter or GeneralCategory.OtherLetter or GeneralCategory.SpacingMark or GeneralCategory.EnclosingMark
        or GeneralCategory.NonSpacingMark or GeneralCategory.DecimalNumber or GeneralCategory.LetterNumber or GeneralCategory.OtherNumber
        or GeneralCategory.CurrencySymbol or GeneralCategory.ModifierSymbol or GeneralCategory.MathSymbol or GeneralCategory.OtherSymbol;

    private static void ApplyStch(Buffer buffer, Font font)
    {
        if ((buffer.ScratchFlags & HasStchFlag) == 0)
        {
            return;
        }
        bool rtl = buffer.Direction == Direction.RightToLeft;
        if (!rtl)
        {
            buffer.Reverse();
        }
        int sign = font.XScale < 0 ? -1 : +1;
        long extraGlyphsNeeded = 0;
        for (int step = 0; step <= 1; step++)
        {
            bool measure = step == 0;
            int count = buffer.Len;
            GlyphInfo[] info = buffer.Info;
            GlyphPosition[] pos = buffer.Pos;
            int newLen = count + (int)extraGlyphsNeeded;
            int j = newLen;
            bool overflow = false;
            for (int i = count; i != 0; i--)
            {
                if (!IsStch(info[i - 1].ShaperAuxiliary))
                {
                    if (!measure)
                    {
                        --j;
                        info[j] = info[i - 1];
                        pos[j] = pos[i - 1];
                    }
                    continue;
                }
                int wTotal = 0, wFixed = 0, wRepeating = 0;
                int nFixed = 0, nRepeating = 0;
                int end = i;
                while (i != 0 && IsStch(info[i - 1].ShaperAuxiliary))
                {
                    i--;
                    if (measure)
                    {
                        pos[i].StchAdvance = font.GetGlyphHAdvance(info[i].Codepoint);
                    }
                    int width = pos[i].StchAdvance;
                    if (info[i].ShaperAuxiliary == StchFixed)
                    {
                        wFixed = Buffer.SaturateAdd(wFixed, width);
                        nFixed++;
                    }
                    else
                    {
                        wRepeating = Buffer.SaturateAdd(wRepeating, width);
                        nRepeating++;
                    }
                }
                int start = i;
                int context = i;
                while (context != 0 && !IsStch(info[context - 1].ShaperAuxiliary) &&
                    (GlyphInfoProps.IsDefaultIgnorable(info[context - 1]) || IsWord(GlyphInfoProps.GeneralCategory(info[context - 1]))))
                {
                    context--;
                    wTotal = Buffer.SaturateAdd(wTotal, pos[context].XAdvance);
                }
                i++;

                const uint stchMaxGlyphs = 256;
                long nCopies = 0;
                long wRemainingSigned = (long)wTotal - wFixed;
                long wRepeatingSigned = wRepeating;
                if (sign < 0)
                {
                    wRemainingSigned = -wRemainingSigned;
                    wRepeatingSigned = -wRepeatingSigned;
                }
                int wRemaining = Buffer.SaturateSub(wTotal, wFixed);
                if (wRemainingSigned > wRepeatingSigned && wRepeatingSigned > 0)
                {
                    nCopies = (uint)((wRemainingSigned / wRepeatingSigned) - 1);
                }
                int extraRepeatOverlap = 0;
                long shortfall = wRemainingSigned - (wRepeatingSigned * (nCopies + 1));
                if (shortfall <= 0)
                {
                    wRemaining = (int)Math.Clamp(-shortfall * sign, int.MinValue, int.MaxValue);
                }
                if (shortfall > 0 && nRepeating > 0)
                {
                    ++nCopies;
                    long excess = ((nCopies + 1) * wRepeatingSigned) - wRemainingSigned;
                    if (excess > 0)
                    {
                        extraRepeatOverlap = (int)Math.Clamp(excess / (nCopies * nRepeating), int.MinValue, int.MaxValue);
                        wRemaining = 0;
                    }
                }
                long maxCopies = 0;
                if (nRepeating > 0)
                {
                    uint baseGlyphs = (uint)(nFixed + nRepeating);
                    if (baseGlyphs < stchMaxGlyphs)
                    {
                        maxCopies = (stchMaxGlyphs - baseGlyphs) / (uint)nRepeating;
                    }
                }
                nCopies = Math.Min(nCopies, maxCopies);
                if (measure)
                {
                    extraGlyphsNeeded += nCopies * nRepeating;
                    if (extraGlyphsNeeded > int.MaxValue / 4)
                    {
                        overflow = true;
                        break;
                    }
                }
                else
                {
                    buffer.UnsafeToBreak(context, end);
                    int xOffset = wRemaining / 2;
                    if (!rtl)
                    {
                        xOffset = -xOffset;
                    }
                    for (int k = end; k > start; k--)
                    {
                        int width = pos[k - 1].StchAdvance;
                        long repeat = 1;
                        if (info[k - 1].ShaperAuxiliary == StchRepeating)
                        {
                            repeat += nCopies;
                        }
                        pos[k - 1].XAdvance = 0;
                        for (long n = 0; n < repeat; n++)
                        {
                            if (rtl)
                            {
                                xOffset = Buffer.SaturateSub(xOffset, width);
                                if (n > 0)
                                {
                                    xOffset = Buffer.SaturateAdd(xOffset, extraRepeatOverlap);
                                }
                            }
                            pos[k - 1].XOffset = xOffset;
                            --j;
                            info[j] = info[k - 1];
                            pos[j] = pos[k - 1];
                            if (!rtl)
                            {
                                xOffset = Buffer.SaturateAdd(xOffset, width);
                                if (n > 0)
                                {
                                    xOffset = Buffer.SaturateSub(xOffset, extraRepeatOverlap);
                                }
                            }
                        }
                    }
                }
            }
            if (overflow)
            {
                break;
            }
            if (measure)
            {
                if (!buffer.Ensure(count + (int)extraGlyphsNeeded))
                {
                    break;
                }
            }
            else
            {
                buffer.Len = newLen;
            }
        }
        if (!rtl)
        {
            buffer.Reverse();
        }
    }

    public override bool HasPostprocessGlyphs => true;

    public override void PostprocessGlyphs(ShapePlan plan, Buffer buffer, Font font) => ApplyStch(buffer, font);

    private static ReadOnlySpan<uint> ModifierCombiningMarks =>
    [
        0x0654u, 0x0655u, 0x0658u, 0x06DCu, 0x06E3u, 0x06E7u, 0x06E8u, 0x08CAu, 0x08CBu, 0x08CDu, 0x08CEu, 0x08CFu, 0x08D3u, 0x08F3u,
        0x10EF4u, 0x10EF6u, 0x10EF9u,
    ];

    private static bool InfoIsMcm(in GlyphInfo info) => ModifierCombiningMarks.Contains(info.Codepoint);

    public override bool HasReorderMarks => true;

    public override void ReorderMarks(ShapePlan plan, Buffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;
        Span<GlyphInfo> temp = stackalloc GlyphInfo[Normalizer.MaxCombiningMarks];
        int i = start;
        for (uint cc = 220; cc <= 230; cc += 10)
        {
            while (i < end && GlyphInfoProps.GetModifiedCombiningClass(info[i]) < cc)
            {
                i++;
            }
            if (i == end)
            {
                break;
            }
            if (GlyphInfoProps.GetModifiedCombiningClass(info[i]) > cc)
            {
                continue;
            }
            int j = i;
            while (j < end && GlyphInfoProps.GetModifiedCombiningClass(info[j]) == cc && InfoIsMcm(info[j]))
            {
                j++;
            }
            if (i == j)
            {
                continue;
            }
            buffer.MergeClusters(start, j);
            info.AsSpan(i, j - i).CopyTo(temp);
            Array.Copy(info, start, info, start + j - i, i - start);
            temp[..(j - i)].CopyTo(info.AsSpan(start));
            int newStart = start + j - i;
            uint newCc = cc == 220 ? 25u : 26u; // HB_MODIFIED_COMBINING_CLASS_CCC22 / CCC26
            while (start < newStart)
            {
                GlyphInfoProps.SetModifiedCombiningClass(ref info[start], newCc);
                start++;
            }
            i = j;
        }
    }
}
