// Port of hb-ot-shaper-khmer.cc and hb-ot-shaper-myanmar.cc.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

internal sealed class KhmerShaper : OtShaper
{
    private static readonly (string Tag, FeatureFlags Flags)[] Features =
    [
        ("pref", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("blwf", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("abvf", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("pstf", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("cfar", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("pres", FeatureFlags.GlobalManualJoiners),
        ("abvs", FeatureFlags.GlobalManualJoiners),
        ("blws", FeatureFlags.GlobalManualJoiners),
        ("psts", FeatureFlags.GlobalManualJoiners),
    ];

    private const int Pref = 0, Blwf = 1, Abvf = 2, Pstf = 3, Cfar = 4, BasicFeatures = 5, NumFeatures = 9;

    public override bool HasCollectFeatures => true;

    public override void CollectFeatures(ShapePlanner planner)
    {
        MapBuilder map = planner.Map;
        map.AddGsubPause(SetupSyllables);
        map.AddGsubPause(Reorder);
        map.EnableFeature("locl", FeatureFlags.PerSyllable);
        map.EnableFeature("ccmp", FeatureFlags.PerSyllable);
        int i = 0;
        for (; i < BasicFeatures; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
        }
        map.AddGsubPause(Syllabic.ClearVar);
        for (; i < NumFeatures; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
        }
    }

    public override void OverrideFeatures(ShapePlanner planner)
    {
        planner.Map.EnableFeature("clig");
        planner.Map.DisableFeature("liga");
    }

    public override object? DataCreate(ShapePlan plan)
    {
        var masks = new uint[NumFeatures];
        for (int i = 0; i < NumFeatures; i++)
        {
            masks[i] = (Features[i].Flags & FeatureFlags.Global) != 0 ? 0 : plan.Map.Get1Mask(OtTags.T(Features[i].Tag));
        }
        return masks;
    }

    public override void SetupMasks(ShapePlan plan, Buffer buffer, Font font)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].ShaperCategory = ShaperTables.IndicCategory(info[i].Codepoint);
        }
    }

    private static bool SetupSyllables(ShapePlan plan, Font font, Buffer buffer)
    {
        buffer.SyllableAllocated = true; // HB_BUFFER_ALLOCATE_VAR (buffer, syllable)
        KhmerMachine.FindSyllables(buffer);
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            Syllabic.RecordCut(buffer, start, end);
            buffer.UnsafeToBreak(start, end);
        }
        return false;
    }

    private static void ReorderConsonantSyllable(ShapePlan plan, Buffer buffer, int start, int end)
    {
        var masks = (uint[])plan.Data!;
        GlyphInfo[] info = buffer.Info;
        uint mask = masks[Blwf] | masks[Abvf] | masks[Pstf];
        for (int i = start + 1; i < end; i++)
        {
            info[i].Mask |= mask;
        }
        int numCoengs = 0;
        for (int i = start + 1; i < end; i++)
        {
            if (info[i].ShaperCategory == KhmerMachine.H && numCoengs < 2 && i + 1 < end)
            {
                numCoengs++;
                if (info[i + 1].ShaperCategory == KhmerMachine.Ra)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        info[i + j].Mask |= masks[Pref];
                    }
                    buffer.MergeClusters(start, i + 2);
                    GlyphInfo t0 = info[i];
                    GlyphInfo t1 = info[i + 1];
                    Array.Copy(info, start, info, start + 2, i - start);
                    info[start] = t0;
                    info[start + 1] = t1;
                    if (masks[Cfar] != 0)
                    {
                        for (int j = i + 2; j < end; j++)
                        {
                            info[j].Mask |= masks[Cfar];
                        }
                    }
                    numCoengs = 2;
                }
            }
            else if (info[i].ShaperCategory == KhmerMachine.VPre)
            {
                buffer.MergeClusters(start, i + 1);
                GlyphInfo t = info[i];
                Array.Copy(info, start, info, start + 1, i - start);
                info[start] = t;
            }
        }
    }

    private static bool Reorder(ShapePlan plan, Font font, Buffer buffer)
    {
        bool ret = Syllabic.InsertDottedCircles(font, buffer, (uint)KhmerMachine.SyllableType.BrokenCluster, KhmerMachine.DOTTEDCIRCLE, -1);
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            var type = (KhmerMachine.SyllableType)(buffer.Info[start].Syllable & 0x0F);
            if (type is KhmerMachine.SyllableType.BrokenCluster or KhmerMachine.SyllableType.ConsonantSyllable)
            {
                ReorderConsonantSyllable(plan, buffer, start, end);
            }
        }
        return ret;
    }

    public override bool HasDecompose => true;

    public override bool Decompose(NormalizeContext c, uint ab, out uint a, out uint b)
    {
        switch (ab)
        {
            case 0x17BEu or 0x17BFu or 0x17C0u or 0x17C4u or 0x17C5u:
                a = 0x17C1u;
                b = ab;
                return true;
        }
        return UnicodeFuncs.Decompose(ab, out a, out b);
    }

    public override bool HasCompose => true;

    public override bool Compose(NormalizeContext c, uint a, uint b, out uint ab)
    {
        if (GlyphInfoProps.IsMarkCategory(UnicodeFuncs.GeneralCategory(a)))
        {
            ab = 0;
            return false;
        }
        return UnicodeFuncs.Compose(a, b, out ab);
    }

    public override NormalizationMode NormalizationPreference => NormalizationMode.ComposedDiacriticsNoShortCircuit;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;
}

internal sealed class MyanmarShaper : OtShaper
{
    private static readonly string[] BasicFeatures = ["rphf", "pref", "blwf", "pstf"];
    private static readonly string[] OtherFeatures = ["pres", "abvs", "blws", "psts"];

    private static uint Flag(int x) => 1u << x;

    private static uint FlagUnsafe(int x) => x < 32 ? 1u << x : 0;

    private static readonly uint ConsonantFlags = Flag(MyanmarMachine.C) | Flag(MyanmarMachine.CS) | Flag(MyanmarMachine.Ra) |
        Flag(MyanmarMachine.IV) | Flag(MyanmarMachine.GB) | Flag(MyanmarMachine.DOTTEDCIRCLE);

    private static bool IsConsonant(in GlyphInfo info) =>
        !GlyphInfoProps.Ligated(info) && (FlagUnsafe(info.ShaperCategory) & ConsonantFlags) != 0;

    public override bool HasCollectFeatures => true;

    public override void CollectFeatures(ShapePlanner planner)
    {
        MapBuilder map = planner.Map;
        map.AddGsubPause(SetupSyllables);
        map.EnableFeature("locl", FeatureFlags.PerSyllable);
        map.EnableFeature("ccmp", FeatureFlags.PerSyllable);
        map.AddGsubPause(Reorder);
        foreach (string f in BasicFeatures)
        {
            map.EnableFeature(f, FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
            map.AddGsubPause(null);
        }
        map.AddGsubPause(Syllabic.ClearVar);
        foreach (string f in OtherFeatures)
        {
            map.EnableFeature(f, FeatureFlags.ManualZwj);
        }
    }

    public override void SetupMasks(ShapePlan plan, Buffer buffer, Font font)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].ShaperCategory = ShaperTables.IndicCategory(info[i].Codepoint);
        }
    }

    private static bool SetupSyllables(ShapePlan plan, Font font, Buffer buffer)
    {
        buffer.SyllableAllocated = true; // HB_BUFFER_ALLOCATE_VAR (buffer, syllable)
        MyanmarMachine.FindSyllables(buffer);
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            Syllabic.RecordCut(buffer, start, end);
            buffer.UnsafeToBreak(start, end);
        }
        return false;
    }

    private static int ComparePosition(in GlyphInfo a, in GlyphInfo b) => a.ShaperAuxiliary - b.ShaperAuxiliary;

    private static void InitialReorderingConsonantSyllable(Buffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;
        int @base = end;
        bool hasReph = false;
        {
            int limit = start;
            if (start + 3 <= end && info[start].ShaperCategory == MyanmarMachine.Ra && info[start + 1].ShaperCategory == MyanmarMachine.As &&
                info[start + 2].ShaperCategory == MyanmarMachine.H)
            {
                limit += 3;
                @base = start;
                hasReph = true;
            }
            if (!hasReph)
            {
                @base = limit;
            }
            for (int i = limit; i < end; i++)
            {
                if (IsConsonant(info[i]))
                {
                    @base = i;
                    break;
                }
            }
        }
        {
            int i = start;
            for (; i < start + (hasReph ? 3 : 0); i++)
            {
                info[i].ShaperAuxiliary = IndicPosition.AfterMain;
            }
            for (; i < @base; i++)
            {
                info[i].ShaperAuxiliary = IndicPosition.PreC;
            }
            if (i < end)
            {
                info[i].ShaperAuxiliary = IndicPosition.BaseC;
                i++;
            }
            byte pos = IndicPosition.AfterMain;
            for (; i < end; i++)
            {
                byte cat = info[i].ShaperCategory;
                if (cat == MyanmarMachine.MR)
                {
                    info[i].ShaperAuxiliary = IndicPosition.PreC;
                    continue;
                }
                if (cat == MyanmarMachine.VPre)
                {
                    info[i].ShaperAuxiliary = IndicPosition.PreM;
                    continue;
                }
                if (cat == MyanmarMachine.VS)
                {
                    info[i].ShaperAuxiliary = info[i - 1].ShaperAuxiliary;
                    continue;
                }
                if (pos == IndicPosition.AfterMain && cat == MyanmarMachine.VBlw)
                {
                    pos = IndicPosition.BelowC;
                    info[i].ShaperAuxiliary = pos;
                    continue;
                }
                if (pos == IndicPosition.BelowC && cat == MyanmarMachine.A)
                {
                    info[i].ShaperAuxiliary = IndicPosition.BeforeSub;
                    continue;
                }
                if (pos == IndicPosition.BelowC && cat == MyanmarMachine.VBlw)
                {
                    info[i].ShaperAuxiliary = pos;
                    continue;
                }
                if (pos == IndicPosition.BelowC && cat != MyanmarMachine.A)
                {
                    pos = IndicPosition.AfterSub;
                    info[i].ShaperAuxiliary = pos;
                    continue;
                }
                info[i].ShaperAuxiliary = pos;
            }
        }
        buffer.Sort(start, end, ComparePosition);
        int firstLeftMatra = end;
        int lastLeftMatra = end;
        for (int i = start; i < end; i++)
        {
            if (info[i].ShaperAuxiliary == IndicPosition.PreM)
            {
                if (firstLeftMatra == end)
                {
                    firstLeftMatra = i;
                }
                lastLeftMatra = i;
            }
        }
        if (firstLeftMatra < lastLeftMatra)
        {
            buffer.ReverseRange(firstLeftMatra, lastLeftMatra + 1);
            int i = firstLeftMatra;
            for (int j = i; j <= lastLeftMatra; j++)
            {
                if (info[j].ShaperCategory == MyanmarMachine.VPre)
                {
                    buffer.ReverseRange(i, j + 1);
                    i = j + 1;
                }
            }
        }
    }

    private static bool Reorder(ShapePlan plan, Font font, Buffer buffer)
    {
        bool ret = Syllabic.InsertDottedCircles(font, buffer, (uint)MyanmarMachine.SyllableType.BrokenCluster, MyanmarMachine.DOTTEDCIRCLE);
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            var type = (MyanmarMachine.SyllableType)(buffer.Info[start].Syllable & 0x0F);
            if (type is MyanmarMachine.SyllableType.BrokenCluster or MyanmarMachine.SyllableType.ConsonantSyllable)
            {
                InitialReorderingConsonantSyllable(buffer, start, end);
            }
        }
        return ret;
    }

    public override NormalizationMode NormalizationPreference => NormalizationMode.ComposedDiacriticsNoShortCircuit;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefEarly;

    public override bool FallbackPosition => false;
}

/// <summary>Zawgyi-encoded Myanmar: no shaping logic at all.</summary>
internal sealed class MyanmarZawgyiShaper : OtShaper
{
    public override NormalizationMode NormalizationPreference => NormalizationMode.None;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;
}
