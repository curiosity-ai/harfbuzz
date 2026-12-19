// Port of hb-ot-shaper-use.cc: the Universal Shaping Engine.
using HarfBuzz.OT.Layout;
using static HarfBuzz.OT.Shape.UseMachine;

namespace HarfBuzz.OT.Shape;

internal sealed class UseShapePlan
{
    public uint RphfMask;
    public ArabicShapePlan? ArabicPlan;
}

internal sealed class UseShaper : OtShaper
{
    private static readonly uint[] BasicFeatures =
    [
        OtTags.T("rkrf"), OtTags.T("abvf"), OtTags.T("blwf"), OtTags.T("half"), OtTags.T("pstf"), OtTags.T("vatu"), OtTags.T("cjct"),
    ];

    private static readonly uint[] TopographicalFeatures = [OtTags.T("isol"), OtTags.T("init"), OtTags.T("medi"), OtTags.T("fina")];

    private const int FormIsol = 0, FormInit = 1, FormMedi = 2, FormFina = 3, FormNone = 4;

    private static readonly uint[] OtherFeatures = [OtTags.T("abvs"), OtTags.T("blws"), OtTags.T("haln"), OtTags.T("pres"), OtTags.T("psts")];

    public override bool HasCollectFeatures => true;

    public override void CollectFeatures(ShapePlanner planner)
    {
        MapBuilder map = planner.Map;
        map.AddGsubPause(SetupSyllables);
        map.EnableFeature("locl", FeatureFlags.PerSyllable);
        map.EnableFeature("ccmp", FeatureFlags.PerSyllable);
        map.EnableFeature("nukt", FeatureFlags.PerSyllable);
        map.EnableFeature("akhn", FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
        map.AddGsubPause(Syllabic.ClearSubstitutionFlags);
        map.AddFeature("rphf", FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
        map.AddGsubPause(RecordRphf);
        map.AddGsubPause(Syllabic.ClearSubstitutionFlags);
        map.EnableFeature("pref", FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
        map.AddGsubPause(RecordPref);
        foreach (uint f in BasicFeatures)
        {
            map.EnableFeature(f, FeatureFlags.ManualZwj | FeatureFlags.PerSyllable);
        }
        map.AddGsubPause(Reorder);
        map.AddGsubPause(Syllabic.ClearVar);
        foreach (uint f in TopographicalFeatures)
        {
            map.AddFeature(f);
        }
        map.AddGsubPause(null);
        foreach (uint f in OtherFeatures)
        {
            map.EnableFeature(f, FeatureFlags.ManualZwj);
        }
    }

    public override object? DataCreate(ShapePlan plan)
    {
        var usePlan = new UseShapePlan { RphfMask = plan.Map.Get1Mask(OtTags.T("rphf")) };
        if (ArabicShaper.HasArabicJoining(plan.Props.Script))
        {
            usePlan.ArabicPlan = ArabicShaper.CreateArabicPlan(plan);
        }
        return usePlan;
    }

    public override void SetupMasks(ShapePlan plan, Buffer buffer, Font font)
    {
        var usePlan = (UseShapePlan)plan.Data!;
        if (usePlan.ArabicPlan is not null)
        {
            ArabicShaper.SetupMasksArabicPlan(usePlan.ArabicPlan, buffer, plan.Props.Script);
        }
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].ShaperCategory = ShaperTables.UseCategory(info[i].Codepoint);
        }
    }

    private static void SetupRphfMask(ShapePlan plan, Buffer buffer)
    {
        uint mask = ((UseShapePlan)plan.Data!).RphfMask;
        if (mask == 0)
        {
            return;
        }
        GlyphInfo[] info = buffer.Info;
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            int limit = info[start].ShaperCategory == UseMachine.R ? 1 : Math.Min(3, end - start);
            for (int i = start; i < start + limit; i++)
            {
                info[i].Mask |= mask;
            }
        }
    }

    private static void SetupTopographicalMasks(ShapePlan plan, Buffer buffer)
    {
        var usePlan = (UseShapePlan)plan.Data!;
        if (usePlan.ArabicPlan is not null)
        {
            return;
        }
        Span<uint> masks = stackalloc uint[4];
        uint allMasks = 0;
        for (int i = 0; i < 4; i++)
        {
            uint mask = plan.Map.GetMask(TopographicalFeatures[i], out int shift, out bool isGlobal);
            masks[i] = mask != 0 && !isGlobal ? 1u << shift : 0;
            allMasks |= masks[i];
        }
        if (allMasks == 0)
        {
            return;
        }
        uint otherMasks = ~allMasks;
        int lastStart = 0;
        int lastForm = FormNone;
        GlyphInfo[] info = buffer.Info;
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            var syllableType = (SyllableType)(info[start].Syllable & 0x0F);
            int @base = start;
            if (info[@base].ShaperCategory == UseMachine.R || info[@base].ShaperCategory == CS)
            {
                @base++;
            }
            if (@base < end && info[@base].ShaperCategory == GB)
            {
                syllableType = SyllableType.NonCluster;
            }
            switch (syllableType)
            {
                case SyllableType.HieroglyphCluster or SyllableType.NonCluster or SyllableType.SymbolCluster:
                    if (lastForm != FormNone)
                    {
                        buffer.UnsafeToConcat(lastStart, end);
                    }
                    lastForm = FormNone;
                    break;
                case SyllableType.ViramaTerminatedCluster or SyllableType.SakotTerminatedCluster or SyllableType.StandardCluster
                    or SyllableType.NumberJoinerTerminatedCluster or SyllableType.NumeralCluster or SyllableType.BrokenCluster:
                {
                    bool join = lastForm is FormFina or FormIsol;
                    buffer.UnsafeToConcat(lastStart, end);
                    if (join)
                    {
                        buffer.UnsafeToBreak(lastStart, end);
                        lastForm = lastForm == FormFina ? FormMedi : FormInit;
                        for (int i = lastStart; i < start; i++)
                        {
                            info[i].Mask = (info[i].Mask & otherMasks) | masks[lastForm];
                        }
                    }
                    lastForm = join ? FormFina : FormIsol;
                    for (int i = start; i < end; i++)
                    {
                        info[i].Mask = (info[i].Mask & otherMasks) | masks[lastForm];
                    }
                    break;
                }
                default:
                    break;
            }
            lastStart = start;
            for (int i = start; i < end; i++)
            {
                if (info[i].ShaperCategory == ZWNJ)
                {
                    lastForm = FormNone;
                    break;
                }
            }
        }
    }

    private static bool SetupSyllables(ShapePlan plan, Font font, Buffer buffer)
    {
        buffer.SyllableAllocated = true; // HB_BUFFER_ALLOCATE_VAR (buffer, syllable)
        FindSyllables(buffer);
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            Syllabic.RecordCut(buffer, start, end);
            buffer.UnsafeToBreak(start, end);
        }
        SetupRphfMask(plan, buffer);
        SetupTopographicalMasks(plan, buffer);
        return false;
    }

    private static bool RecordRphf(ShapePlan plan, Font font, Buffer buffer)
    {
        uint mask = ((UseShapePlan)plan.Data!).RphfMask;
        if (mask == 0)
        {
            return false;
        }
        GlyphInfo[] info = buffer.Info;
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            for (int i = start; i < end && (info[i].Mask & mask) != 0; i++)
            {
                if (GlyphInfoProps.Substituted(info[i]))
                {
                    info[i].ShaperCategory = UseMachine.R;
                    break;
                }
            }
        }
        return false;
    }

    private static bool RecordPref(ShapePlan plan, Font font, Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            for (int i = start; i < end; i++)
            {
                if (GlyphInfoProps.Substituted(info[i]))
                {
                    info[i].ShaperCategory = VPre;
                    break;
                }
            }
        }
        return false;
    }

    private static bool IsHalant(in GlyphInfo info) =>
        (info.ShaperCategory == H || info.ShaperCategory == HVM || info.ShaperCategory == IS) && !GlyphInfoProps.Ligated(info);

    private static readonly ulong PostBaseFlags = Flag64(FAbv) | Flag64(FBlw) | Flag64(FPst) | Flag64(FMAbv) | Flag64(FMBlw) | Flag64(FMPst) |
        Flag64(MAbv) | Flag64(MBlw) | Flag64(MPst) | Flag64(MPre) | Flag64(VAbv) | Flag64(VBlw) | Flag64(VPst) | Flag64(VPre) |
        Flag64(VMAbv) | Flag64(VMBlw) | Flag64(VMPst) | Flag64(VMPre);

    private static ulong Flag64(byte x) => 1ul << x;

    private static ulong Flag64Unsafe(byte x) => x < 64 ? 1ul << x : 0;

    private static void ReorderSyllable(Buffer buffer, int start, int end)
    {
        var syllableType = (SyllableType)(buffer.Info[start].Syllable & 0x0F);
        if (syllableType is not (SyllableType.ViramaTerminatedCluster or SyllableType.SakotTerminatedCluster or SyllableType.StandardCluster
            or SyllableType.SymbolCluster or SyllableType.BrokenCluster))
        {
            return;
        }
        GlyphInfo[] info = buffer.Info;
        if (info[start].ShaperCategory == UseMachine.R && end - start > 1)
        {
            for (int i = start + 1; i < end; i++)
            {
                bool isPostBaseGlyph = (Flag64Unsafe(info[i].ShaperCategory) & PostBaseFlags) != 0 || IsHalant(info[i]);
                if (isPostBaseGlyph || i == end - 1)
                {
                    if (isPostBaseGlyph)
                    {
                        i--;
                    }
                    buffer.MergeClusters(start, i + 1);
                    GlyphInfo t = info[start];
                    Array.Copy(info, start + 1, info, start, i - start);
                    info[i] = t;
                    break;
                }
            }
        }
        int j = start;
        for (int i = start; i < end; i++)
        {
            byte cat = info[i].ShaperCategory;
            if (IsHalant(info[i]))
            {
                j = i + 1;
            }
            else if ((cat == VPre || cat == VMPre) && GlyphInfoProps.GetLigComp(info[i]) == 0 && j < i)
            {
                buffer.MergeClusters(j, i + 1);
                GlyphInfo t = info[i];
                Array.Copy(info, j, info, j + 1, i - j);
                info[j] = t;
            }
        }
    }

    private static bool Reorder(ShapePlan plan, Font font, Buffer buffer)
    {
        bool ret = Syllabic.InsertDottedCircles(font, buffer, (uint)SyllableType.BrokenCluster, B, UseMachine.R);
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            ReorderSyllable(buffer, start, end);
        }
        return ret;
    }

    public override bool HasPreprocessText => true;

    public override void PreprocessText(ShapePlan plan, Buffer buffer, Font font) => VowelConstraints.PreprocessText(buffer);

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

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefEarly;

    public override bool FallbackPosition => false;
}
