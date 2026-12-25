// Port of hb-ot-shaper-indic.cc.
using HarfBuzz.OT.Layout;
using HarfBuzz.Unicode;
using static HarfBuzz.OT.Shape.IndicMachine;

namespace HarfBuzz.OT.Shape;

/// <summary><c>ot_position_t</c> (hb-ot-shaper-indic.hh).</summary>
internal static class IndicPosition
{
    public const byte Start = 0, RaToBecomeReph = 1, PreM = 2, PreC = 3, BaseC = 4, AfterMain = 5, AboveC = 6, BeforeSub = 7,
        BelowC = 8, AfterSub = 9, BeforePost = 10, PostC = 11, AfterPost = 12, Smvd = 13, End = 14;
}

/// <summary><c>hb_indic_would_substitute_feature_t</c>.</summary>
internal readonly struct WouldSubstituteFeature
{
    private readonly int[] _lookups;
    private readonly bool _zeroContext;

    public WouldSubstituteFeature(Map map, uint featureTag, bool zeroContext)
    {
        _zeroContext = zeroContext;
        int stage = map.GetFeatureStage(0, featureTag);
        List<Map.StageMap> stages = map.Stages[0];
        List<Map.LookupMap> lookups = map.Lookups[0];
        if (stage > stages.Count)
        {
            _lookups = [];
            return;
        }
        int start = stage != 0 ? stages[stage - 1].LastLookup : 0;
        int end = stage < stages.Count ? stages[stage].LastLookup : lookups.Count;
        _lookups = new int[Math.Max(0, end - start)];
        for (int i = start; i < end; i++)
        {
            _lookups[i - start] = lookups[i].Index;
        }
    }

    public bool WouldSubstitute(ReadOnlySpan<uint> glyphs, Face face, Buffer buffer)
    {
        if (!buffer.Successful)
        {
            return false;
        }
        int[] lookups = _lookups ?? [];
        if (buffer.MaxOps < lookups.Length)
        {
            buffer.Successful = false;
            return false;
        }
        buffer.MaxOps -= lookups.Length;
        foreach (int lookup in lookups)
        {
            if (WouldApply.LookupWouldSubstitute(face, lookup, glyphs, _zeroContext, buffer))
            {
                return true;
            }
        }
        return false;
    }
}

internal sealed class IndicShapePlan
{
    public required IndicShaper.Config Config;
    public bool IsOldSpec;
    public int ViramaGlyph = -1;
    public WouldSubstituteFeature Rphf, Pref, Blwf, Pstf, Vatu;
    public readonly uint[] MaskArray = new uint[IndicShaper.NumFeatures];

    /// <summary>
    /// <c>consonant_position_from_face</c> answers by (consonant, virama) glyph pair, with the operations they charged:
    /// [consonant:16][virama:16][ops:16][position:8][1:8], 0 when empty. Entries are written in one 64-bit store, so
    /// threads sharing the plan read whole entries.
    /// </summary>
    public readonly ulong[] ConsonantPositions = new ulong[256];

    public bool LoadViramaGlyph(Font font, out uint glyph)
    {
        int g = Volatile.Read(ref ViramaGlyph);
        if (g == -1)
        {
            if (Config.Virama == 0 || !font.TryGetNominalGlyph(Config.Virama, out uint vg))
            {
                vg = 0;
            }
            g = (int)vg;
            Volatile.Write(ref ViramaGlyph, g);
        }
        glyph = (uint)g;
        return glyph != 0;
    }
}

internal sealed class IndicShaper : OtShaper
{
    public enum RephMode : byte
    {
        Implicit,
        Explicit,
        LogRepha,
    }

    public enum BlwfMode : byte
    {
        PreAndPost,
        PostOnly,
    }

    public sealed record Config(string Script, bool HasOldSpec, uint Virama, byte RephPos, RephMode RephMode, BlwfMode BlwfMode);

    // Scripts with rules of their own, compared as tags: a string would be allocated for every syllable.
    private const uint Deva = 0x44657661, Knda = 0x4B6E6461, Mlym = 0x4D6C796D, Taml = 0x54616D6C;

    private static readonly Config[] Configs =
    [
        new("", false, 0, IndicPosition.BeforePost, RephMode.Implicit, BlwfMode.PreAndPost),
        new("Deva", true, 0x094D, IndicPosition.BeforePost, RephMode.Implicit, BlwfMode.PreAndPost),
        new("Beng", true, 0x09CD, IndicPosition.AfterSub, RephMode.Implicit, BlwfMode.PreAndPost),
        new("Guru", true, 0x0A4D, IndicPosition.BeforeSub, RephMode.Implicit, BlwfMode.PreAndPost),
        new("Gujr", true, 0x0ACD, IndicPosition.BeforePost, RephMode.Implicit, BlwfMode.PreAndPost),
        new("Orya", true, 0x0B4D, IndicPosition.AfterMain, RephMode.Implicit, BlwfMode.PreAndPost),
        new("Taml", true, 0x0BCD, IndicPosition.AfterPost, RephMode.Implicit, BlwfMode.PreAndPost),
        new("Telu", true, 0x0C4D, IndicPosition.AfterPost, RephMode.Explicit, BlwfMode.PostOnly),
        new("Knda", true, 0x0CCD, IndicPosition.AfterPost, RephMode.Implicit, BlwfMode.PostOnly),
        new("Mlym", true, 0x0D4D, IndicPosition.AfterMain, RephMode.LogRepha, BlwfMode.PreAndPost),
    ];

    private static readonly (string Tag, FeatureFlags Flags)[] Features =
    [
        ("nukt", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("akhn", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("rphf", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("rkrf", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("pref", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("blwf", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("abvf", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("half", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("pstf", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("vatu", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("cjct", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("init", FeatureFlags.ManualJoiners | FeatureFlags.PerSyllable),
        ("pres", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("abvs", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("blws", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("psts", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
        ("haln", FeatureFlags.GlobalManualJoiners | FeatureFlags.PerSyllable),
    ];

    public const int Rphf = 2, PrefF = 4, BlwfF = 5, Abvf = 6, Half = 7, PstfF = 8, Init = 11, NumFeatures = 17, BasicFeatures = Init;

    private static uint Flag(int x) => 1u << x;

    private static uint FlagUnsafe(int x) => x < 32 ? 1u << x : 0;

    public static bool IsOneOf(in GlyphInfo info, uint flags) =>
        !GlyphInfoProps.Ligated(info) && (FlagUnsafe(info.ShaperCategory) & flags) != 0;

    public static readonly uint ConsonantFlags = Flag(C) | Flag(CS) | Flag(Ra) | Flag(CM) | Flag(V) | Flag(PLACEHOLDER) | Flag(DOTTEDCIRCLE);
    public static readonly uint JoinerFlags = Flag(ZWJ) | Flag(ZWNJ);

    public static bool IsConsonant(in GlyphInfo info) => IsOneOf(info, ConsonantFlags);

    public static bool IsJoiner(in GlyphInfo info) => IsOneOf(info, JoinerFlags);

    public static bool IsHalant(in GlyphInfo info) => IsOneOf(info, Flag(H));

    public override bool HasCollectFeatures => true;

    public override void CollectFeatures(ShapePlanner planner)
    {
        MapBuilder map = planner.Map;
        map.AddGsubPause(SetupSyllables);
        map.EnableFeature("locl", FeatureFlags.PerSyllable);
        map.EnableFeature("ccmp", FeatureFlags.PerSyllable);
        int i = 0;
        map.AddGsubPause(InitialReordering);
        for (; i < BasicFeatures; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
            map.AddGsubPause(null);
        }
        map.AddGsubPause(FinalReordering);
        for (; i < NumFeatures; i++)
        {
            map.AddFeature(Features[i].Tag, Features[i].Flags);
        }
    }

    public override void OverrideFeatures(ShapePlanner planner)
    {
        planner.Map.AddFeature("half", FeatureFlags.None, 0);
        planner.Map.DisableFeature("liga");
        planner.Map.AddGsubPause(Syllabic.ClearVar);
    }

    public override object? DataCreate(ShapePlan plan)
    {
        Config config = Configs[0];
        string script = ScriptTag.ToString(plan.Props.Script.Tag);
        for (int i = 1; i < Configs.Length; i++)
        {
            if (Configs[i].Script == script)
            {
                config = Configs[i];
                break;
            }
        }
        var indicPlan = new IndicShapePlan { Config = config };
        indicPlan.IsOldSpec = config.HasOldSpec && (plan.Map.ChosenScript[0] & 0xFFu) != '2';
        bool zeroContext = !indicPlan.IsOldSpec && script != "Mlym";
        indicPlan.Rphf = new WouldSubstituteFeature(plan.Map, OtTags.T("rphf"), zeroContext);
        indicPlan.Pref = new WouldSubstituteFeature(plan.Map, OtTags.T("pref"), zeroContext);
        indicPlan.Blwf = new WouldSubstituteFeature(plan.Map, OtTags.T("blwf"), zeroContext);
        indicPlan.Pstf = new WouldSubstituteFeature(plan.Map, OtTags.T("pstf"), zeroContext);
        indicPlan.Vatu = new WouldSubstituteFeature(plan.Map, OtTags.T("vatu"), zeroContext);
        for (int i = 0; i < NumFeatures; i++)
        {
            indicPlan.MaskArray[i] = (Features[i].Flags & FeatureFlags.Global) != 0 ? 0 : plan.Map.Get1Mask(OtTags.T(Features[i].Tag));
        }
        return indicPlan;
    }

    /// <summary>
    /// <see cref="ConsonantPositionFromFaceUncached"/> through the plan's cache. The answer only depends on the glyphs,
    /// and when the buffer has the operations an earlier call charged, none of its checks can run out, so a cached
    /// answer with the same charge is what the call would do.
    /// </summary>
    private static byte ConsonantPositionFromFace(IndicShapePlan indicPlan, uint consonant, uint virama, Face face, Buffer buffer)
    {
        if (((consonant | virama) >> 16) != 0 || !buffer.Successful || ConsonantPositionCacheDisabled)
        {
            return ConsonantPositionFromFaceUncached(indicPlan, consonant, virama, face, buffer);
        }
        ulong key = ((ulong)consonant << 48) | ((ulong)virama << 32);
        ref ulong slot = ref indicPlan.ConsonantPositions[(int)((consonant ^ (virama * 31)) & 0xFF)];
        ulong entry = Volatile.Read(ref slot);
        if (entry != 0 && (entry & 0xFFFFFFFF_00000000UL) == key)
        {
            int ops = (int)((entry >> 16) & 0xFFFF);
            if (buffer.MaxOps >= ops)
            {
                buffer.MaxOps -= ops;
                return (byte)(entry >> 8);
            }
        }
        int before = buffer.MaxOps;
        byte position = ConsonantPositionFromFaceUncached(indicPlan, consonant, virama, face, buffer);
        int charged = before - buffer.MaxOps;
        if (buffer.Successful && charged is >= 0 and <= 0xFFFF)
        {
            Volatile.Write(ref slot, key | ((ulong)(uint)charged << 16) | ((ulong)position << 8) | 1);
        }
        return position;
    }

    /// <summary>Turns <see cref="IndicShapePlan.ConsonantPositions"/> off on this thread (for tests).</summary>
    [ThreadStatic]
    internal static bool ConsonantPositionCacheDisabled;

    private static byte ConsonantPositionFromFaceUncached(IndicShapePlan indicPlan, uint consonant, uint virama, Face face, Buffer buffer)
    {
        ReadOnlySpan<uint> glyphs = [virama, consonant, virama];
        if (indicPlan.Blwf.WouldSubstitute(glyphs[..2], face, buffer) || indicPlan.Blwf.WouldSubstitute(glyphs[1..], face, buffer) ||
            indicPlan.Vatu.WouldSubstitute(glyphs[..2], face, buffer) || indicPlan.Vatu.WouldSubstitute(glyphs[1..], face, buffer))
        {
            return IndicPosition.BelowC;
        }
        if (indicPlan.Pstf.WouldSubstitute(glyphs[..2], face, buffer) || indicPlan.Pstf.WouldSubstitute(glyphs[1..], face, buffer))
        {
            return IndicPosition.PostC;
        }
        if (indicPlan.Pref.WouldSubstitute(glyphs[..2], face, buffer) || indicPlan.Pref.WouldSubstitute(glyphs[1..], face, buffer))
        {
            return IndicPosition.PostC;
        }
        return IndicPosition.BaseC;
    }

    public override void SetupMasks(ShapePlan plan, Buffer buffer, Font font)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            uint u = info[i].Codepoint;
            info[i].ShaperCategory = ShaperTables.IndicCategory(u);
            info[i].ShaperAuxiliary = ShaperTables.IndicPosition(u);
        }
    }

    internal static IEnumerable<(int Start, int End)> Syllables(Buffer buffer)
    {
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            yield return (start, end);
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
        return false;
    }

    /// <summary><c>hb_stable_sort</c> (insertion sort) of info[start..end) by position.</summary>
    internal static void StableSortByPosition(GlyphInfo[] info, int start, int end)
    {
        for (int i = start + 1; i < end; i++)
        {
            int j = i;
            while (j > start && info[j - 1].ShaperAuxiliary > info[i].ShaperAuxiliary)
            {
                j--;
            }
            if (i == j)
            {
                continue;
            }
            GlyphInfo t = info[i];
            Array.Copy(info, j, info, j + 1, i - j);
            info[j] = t;
        }
    }

    private static void UpdateConsonantPositions(ShapePlan plan, Font font, Buffer buffer)
    {
        var indicPlan = (IndicShapePlan)plan.Data!;
        if (indicPlan.LoadViramaGlyph(font, out uint virama))
        {
            Face face = font.Face;
            GlyphInfo[] info = buffer.Info;
            for (int i = 0; i < buffer.Len; i++)
            {
                if (info[i].ShaperAuxiliary == IndicPosition.BaseC)
                {
                    info[i].ShaperAuxiliary = ConsonantPositionFromFace(indicPlan, info[i].Codepoint, virama, face, buffer);
                }
            }
        }
    }

    private static void InitialReorderingConsonantSyllable(ShapePlan plan, Face face, Buffer buffer, int start, int end)
    {
        var indicPlan = (IndicShapePlan)plan.Data!;
        GlyphInfo[] info = buffer.Info;
        uint script = buffer.Script.Tag;

        if (script == Knda && start + 3 <= end && IsOneOf(info[start], Flag(Ra)) && IsOneOf(info[start + 1], Flag(H)) &&
            IsOneOf(info[start + 2], Flag(ZWJ)))
        {
            buffer.MergeClusters(start + 1, start + 3);
            (info[start + 1], info[start + 2]) = (info[start + 2], info[start + 1]);
        }

        int @base = end;
        bool hasReph = false;
        {
            int limit = start;
            if (indicPlan.MaskArray[Rphf] != 0 && start + 3 <= end &&
                ((indicPlan.Config.RephMode == RephMode.Implicit && !IsJoiner(info[start + 2])) ||
                 (indicPlan.Config.RephMode == RephMode.Explicit && info[start + 2].ShaperCategory == ZWJ)))
            {
                ReadOnlySpan<uint> glyphs =
                [
                    info[start].Codepoint, info[start + 1].Codepoint,
                    indicPlan.Config.RephMode == RephMode.Explicit ? info[start + 2].Codepoint : 0,
                ];
                if (indicPlan.Rphf.WouldSubstitute(glyphs[..2], face, buffer) ||
                    (indicPlan.Config.RephMode == RephMode.Explicit && indicPlan.Rphf.WouldSubstitute(glyphs, face, buffer)))
                {
                    limit += 2;
                    while (limit < end && IsJoiner(info[limit]))
                    {
                        limit++;
                    }
                    @base = start;
                    hasReph = true;
                }
            }
            else if (indicPlan.Config.RephMode == RephMode.LogRepha && info[start].ShaperCategory == Repha)
            {
                limit += 1;
                while (limit < end && IsJoiner(info[limit]))
                {
                    limit++;
                }
                @base = start;
                hasReph = true;
            }

            {
                int i = end;
                bool seenBelow = false;
                do
                {
                    i--;
                    if (IsConsonant(info[i]))
                    {
                        if (info[i].ShaperAuxiliary != IndicPosition.BelowC &&
                            (info[i].ShaperAuxiliary != IndicPosition.PostC || seenBelow))
                        {
                            @base = i;
                            break;
                        }
                        if (info[i].ShaperAuxiliary == IndicPosition.BelowC)
                        {
                            seenBelow = true;
                        }
                        @base = i;
                    }
                    else if (start < i && info[i].ShaperCategory == ZWJ && info[i - 1].ShaperCategory == H)
                    {
                        break;
                    }
                }
                while (i > limit);
            }

            if (hasReph && @base == start && limit - @base <= 2)
            {
                hasReph = false;
            }
        }

        for (int i = start; i < @base; i++)
        {
            info[i].ShaperAuxiliary = Math.Min(IndicPosition.PreC, info[i].ShaperAuxiliary);
        }
        if (@base < end)
        {
            info[@base].ShaperAuxiliary = IndicPosition.BaseC;
        }
        if (hasReph)
        {
            info[start].ShaperAuxiliary = IndicPosition.RaToBecomeReph;
        }

        if (indicPlan.IsOldSpec)
        {
            bool disallowDoubleHalants = script == Knda;
            for (int i = @base + 1; i < end; i++)
            {
                if (info[i].ShaperCategory == H)
                {
                    int j;
                    for (j = end - 1; j > i; j--)
                    {
                        if (IsConsonant(info[j]) || (disallowDoubleHalants && info[j].ShaperCategory == H))
                        {
                            break;
                        }
                    }
                    if (info[j].ShaperCategory != H && j > i)
                    {
                        GlyphInfo t = info[i];
                        Array.Copy(info, i + 1, info, i, j - i);
                        info[j] = t;
                    }
                    break;
                }
            }
        }

        // Attach misc marks to previous char to move with them.
        {
            byte lastPos = IndicPosition.Start;
            for (int i = start; i < end; i++)
            {
                if ((FlagUnsafe(info[i].ShaperCategory) & (JoinerFlags | Flag(N) | Flag(RS) | Flag(CM) | Flag(H))) != 0)
                {
                    info[i].ShaperAuxiliary = lastPos;
                    if (info[i].ShaperCategory == H && info[i].ShaperAuxiliary == IndicPosition.PreM)
                    {
                        for (int j = i; j > start; j--)
                        {
                            if (info[j - 1].ShaperAuxiliary != IndicPosition.PreM)
                            {
                                info[i].ShaperAuxiliary = info[j - 1].ShaperAuxiliary;
                                break;
                            }
                        }
                    }
                }
                else if (info[i].ShaperAuxiliary != IndicPosition.Smvd)
                {
                    if (info[i].ShaperCategory == MPst && i > start && info[i - 1].ShaperCategory == SM)
                    {
                        info[i - 1].ShaperAuxiliary = info[i].ShaperAuxiliary;
                    }
                    lastPos = info[i].ShaperAuxiliary;
                }
            }
        }
        // For post-base consonants let them own anything before them since the last consonant or matra.
        {
            int last = @base;
            for (int i = @base + 1; i < end; i++)
            {
                if (IsConsonant(info[i]))
                {
                    for (int j = last + 1; j < i; j++)
                    {
                        if (info[j].ShaperAuxiliary < IndicPosition.Smvd)
                        {
                            info[j].ShaperAuxiliary = info[i].ShaperAuxiliary;
                        }
                    }
                    last = i;
                }
                else if ((FlagUnsafe(info[i].ShaperCategory) & (Flag(M) | Flag(MPst))) != 0)
                {
                    last = i;
                }
            }
        }

        {
            byte syllable = info[start].Syllable;
            for (int i = start; i < end; i++)
            {
                info[i].Syllable = (byte)(i - start);
            }
            StableSortByPosition(info, start, end);

            int firstLeftMatra = end;
            int lastLeftMatra = end;
            @base = end;
            for (int i = start; i < end; i++)
            {
                if (info[i].ShaperAuxiliary == IndicPosition.BaseC)
                {
                    @base = i;
                    break;
                }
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
                    if ((FlagUnsafe(info[j].ShaperCategory) & (Flag(M) | Flag(MPst))) != 0)
                    {
                        buffer.ReverseRange(i, j + 1);
                        i = j + 1;
                    }
                }
            }

            if (indicPlan.IsOldSpec || end - start > 127)
            {
                buffer.MergeClusters(@base, end);
            }
            else
            {
                for (int i = @base; i < end; i++)
                {
                    if (info[i].Syllable != 255)
                    {
                        int min = i;
                        int max = i;
                        int j = start + info[i].Syllable;
                        while (j != i)
                        {
                            min = Math.Min(min, j);
                            max = Math.Max(max, j);
                            int next = start + info[j].Syllable;
                            info[j].Syllable = 255;
                            j = next;
                        }
                        buffer.MergeClusters(Math.Max(@base, min), max + 1);
                    }
                }
            }
            for (int i = start; i < end; i++)
            {
                info[i].Syllable = syllable;
            }
        }

        // Setup masks now.
        {
            for (int i = start; i < end && info[i].ShaperAuxiliary == IndicPosition.RaToBecomeReph; i++)
            {
                info[i].Mask |= indicPlan.MaskArray[Rphf];
            }
            uint mask = indicPlan.MaskArray[Half];
            if (!indicPlan.IsOldSpec && indicPlan.Config.BlwfMode == BlwfMode.PreAndPost)
            {
                mask |= indicPlan.MaskArray[BlwfF];
            }
            for (int i = start; i < @base; i++)
            {
                info[i].Mask |= mask;
            }
            mask = indicPlan.MaskArray[BlwfF] | indicPlan.MaskArray[Abvf] | indicPlan.MaskArray[PstfF];
            for (int i = @base + 1; i < end; i++)
            {
                info[i].Mask |= mask;
            }
        }

        if (indicPlan.IsOldSpec && script == Deva)
        {
            for (int i = start; i + 1 < @base; i++)
            {
                if (info[i].ShaperCategory == Ra && info[i + 1].ShaperCategory == H &&
                    (i + 2 == @base || info[i + 2].ShaperCategory != ZWJ))
                {
                    info[i].Mask |= indicPlan.MaskArray[BlwfF];
                    info[i + 1].Mask |= indicPlan.MaskArray[BlwfF];
                }
            }
        }

        const int prefLen = 2;
        if (indicPlan.MaskArray[PrefF] != 0 && @base + prefLen < end)
        {
            Span<uint> glyphs = stackalloc uint[prefLen];
            for (int i = @base + 1; i + prefLen - 1 < end; i++)
            {
                for (int j = 0; j < prefLen; j++)
                {
                    glyphs[j] = info[i + j].Codepoint;
                }
                if (indicPlan.Pref.WouldSubstitute(glyphs, face, buffer))
                {
                    for (int j = 0; j < prefLen; j++)
                    {
                        info[i++].Mask |= indicPlan.MaskArray[PrefF];
                    }
                    break;
                }
            }
        }

        // Apply ZWJ/ZWNJ effects.
        for (int i = start + 1; i < end; i++)
        {
            if (IsJoiner(info[i]))
            {
                bool nonJoiner = info[i].ShaperCategory == ZWNJ;
                int j = i;
                do
                {
                    j--;
                    if (nonJoiner)
                    {
                        info[j].Mask &= ~indicPlan.MaskArray[Half];
                    }
                }
                while (j > start && !IsConsonant(info[j]));
            }
        }
    }

    private static void InitialReorderingSyllable(ShapePlan plan, Face face, Buffer buffer, int start, int end)
    {
        var syllableType = (SyllableType)(buffer.Info[start].Syllable & 0x0F);
        switch (syllableType)
        {
            case SyllableType.VowelSyllable or SyllableType.ConsonantSyllable or SyllableType.BrokenCluster or SyllableType.StandaloneCluster:
                InitialReorderingConsonantSyllable(plan, face, buffer, start, end);
                break;
            case SyllableType.SymbolCluster or SyllableType.NonIndicCluster:
                break;
        }
    }

    private static bool InitialReordering(ShapePlan plan, Font font, Buffer buffer)
    {
        bool ret = false;
        UpdateConsonantPositions(plan, font, buffer);
        if (Syllabic.InsertDottedCircles(font, buffer, (uint)SyllableType.BrokenCluster, DOTTEDCIRCLE, Repha, IndicPosition.End, Ra, H))
        {
            ret = true;
        }
        int count = buffer.Len;
        for (int start = 0, end = count != 0 ? Syllabic.NextSyllable(buffer, 0) : 0; start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            Syllabic.RecordCut(buffer, start, end);
            InitialReorderingSyllable(plan, font.Face, buffer, start, end);
        }
        return ret;
    }

    private static bool IsFormatToNonSpacingMark(GeneralCategory gc) => (uint)gc >= (uint)GeneralCategory.Format && (uint)gc <= (uint)GeneralCategory.NonSpacingMark;

    private static void FinalReorderingSyllable(ShapePlan plan, Buffer buffer, int start, int end)
    {
        var indicPlan = (IndicShapePlan)plan.Data!;
        GlyphInfo[] info = buffer.Info;
        uint script = buffer.Script.Tag;

        uint viramaGlyph = (uint)Math.Max(0, indicPlan.ViramaGlyph);
        if (viramaGlyph != 0)
        {
            for (int i = start; i < end; i++)
            {
                if (info[i].Codepoint == viramaGlyph && GlyphInfoProps.Ligated(info[i]) && GlyphInfoProps.Multiplied(info[i]))
                {
                    info[i].ShaperCategory = H;
                    GlyphInfoProps.ClearLigatedAndMultiplied(ref info[i]);
                }
            }
        }

        bool tryPref = indicPlan.MaskArray[PrefF] != 0;
        int @base;
        for (@base = start; @base < end; @base++)
        {
            if (info[@base].ShaperAuxiliary >= IndicPosition.BaseC)
            {
                if (tryPref && @base + 1 < end)
                {
                    for (int i = @base + 1; i < end; i++)
                    {
                        if ((info[i].Mask & indicPlan.MaskArray[PrefF]) != 0)
                        {
                            if (!(GlyphInfoProps.Substituted(info[i]) && GlyphInfoProps.LigatedAndDidntMultiply(info[i])))
                            {
                                @base = i;
                                while (@base < end && IsHalant(info[@base]))
                                {
                                    @base++;
                                }
                                if (@base < end)
                                {
                                    info[@base].ShaperAuxiliary = IndicPosition.BaseC;
                                }
                                tryPref = false;
                            }
                            break;
                        }
                    }
                    if (@base == end)
                    {
                        break;
                    }
                }
                if (script == Mlym)
                {
                    for (int i = @base + 1; i < end; i++)
                    {
                        while (i < end && IsJoiner(info[i]))
                        {
                            i++;
                        }
                        if (i == end || !IsHalant(info[i]))
                        {
                            break;
                        }
                        i++;
                        while (i < end && IsJoiner(info[i]))
                        {
                            i++;
                        }
                        if (i < end && IsConsonant(info[i]) && info[i].ShaperAuxiliary == IndicPosition.BelowC)
                        {
                            @base = i;
                            info[@base].ShaperAuxiliary = IndicPosition.BaseC;
                        }
                    }
                }
                if (start < @base && info[@base].ShaperAuxiliary > IndicPosition.BaseC)
                {
                    @base--;
                }
                break;
            }
        }
        if (@base == end && start < @base && IsOneOf(info[@base - 1], Flag(ZWJ)))
        {
            @base--;
        }
        if (@base < end)
        {
            while (start < @base && IsOneOf(info[@base], Flag(N) | Flag(H)))
            {
                @base--;
            }
        }

        // Reorder matras.
        if (start + 1 < end && start < @base)
        {
            int newPos = @base == end ? @base - 2 : @base - 1;
            if (script != Mlym && script != Taml)
            {
                while (true)
                {
                    while (newPos > start && !IsOneOf(info[newPos], Flag(M) | Flag(MPst) | Flag(H)))
                    {
                        newPos--;
                    }
                    if (IsHalant(info[newPos]) && info[newPos].ShaperAuxiliary != IndicPosition.PreM)
                    {
                        if (newPos + 1 < end && info[newPos + 1].ShaperCategory == ZWJ && newPos > start)
                        {
                            newPos--;
                            continue;
                        }
                    }
                    else
                    {
                        newPos = start;
                    }
                    break;
                }
            }
            if (start < newPos && info[newPos].ShaperAuxiliary != IndicPosition.PreM)
            {
                for (int i = newPos; i > start; i--)
                {
                    if (info[i - 1].ShaperAuxiliary == IndicPosition.PreM)
                    {
                        int oldPos = i - 1;
                        if (oldPos < @base && @base <= newPos)
                        {
                            @base--;
                        }
                        GlyphInfo tmp = info[oldPos];
                        Array.Copy(info, oldPos + 1, info, oldPos, newPos - oldPos);
                        info[newPos] = tmp;
                        buffer.MergeClusters(newPos, Math.Min(end, @base + 1));
                        newPos--;
                    }
                }
            }
            else
            {
                for (int i = start; i < @base; i++)
                {
                    if (info[i].ShaperAuxiliary == IndicPosition.PreM)
                    {
                        buffer.MergeClusters(i, Math.Min(end, @base + 1));
                        break;
                    }
                }
            }
        }

        // Reorder reph.
        if (start + 1 < end && info[start].ShaperAuxiliary == IndicPosition.RaToBecomeReph &&
            ((info[start].ShaperCategory == Repha) ^ GlyphInfoProps.LigatedAndDidntMultiply(info[start])))
        {
            int newRephPos = FindRephPosition(indicPlan, info, start, end, @base);
            buffer.MergeClusters(start, newRephPos + 1);
            GlyphInfo reph = info[start];
            Array.Copy(info, start + 1, info, start, newRephPos - start);
            info[newRephPos] = reph;
            if (start < @base && @base <= newRephPos)
            {
                @base--;
            }
        }

        // Reorder pre-base-reordering consonants.
        if (tryPref && @base + 1 < end)
        {
            for (int i = @base + 1; i < end; i++)
            {
                if ((info[i].Mask & indicPlan.MaskArray[PrefF]) != 0)
                {
                    if (GlyphInfoProps.LigatedAndDidntMultiply(info[i]))
                    {
                        int newPos = @base;
                        if (script != Mlym && script != Taml)
                        {
                            while (newPos > start && !IsOneOf(info[newPos - 1], Flag(M) | Flag(MPst) | Flag(H)))
                            {
                                newPos--;
                            }
                        }
                        if (newPos > start && IsHalant(info[newPos - 1]))
                        {
                            if (newPos < end && IsJoiner(info[newPos]))
                            {
                                newPos++;
                            }
                        }
                        int oldPos = i;
                        buffer.MergeClusters(newPos, oldPos + 1);
                        GlyphInfo tmp = info[oldPos];
                        Array.Copy(info, newPos, info, newPos + 1, oldPos - newPos);
                        info[newPos] = tmp;
                        if (newPos <= @base && @base < oldPos)
                        {
                            @base++;
                        }
                    }
                    break;
                }
            }
        }

        // Apply 'init' to the Left Matra if it's a word start.
        if (info[start].ShaperAuxiliary == IndicPosition.PreM)
        {
            GeneralCategory previousCategory = GeneralCategory.SpaceSeparator;
            if (start != 0)
            {
                previousCategory = GlyphInfoProps.GeneralCategory(info[start - 1]);
            }
            else if (buffer.ContextLen[0] != 0)
            {
                previousCategory = UnicodeFuncs.GeneralCategory(buffer.Context[0][0]);
            }
            if (!IsFormatToNonSpacingMark(previousCategory))
            {
                info[start].Mask |= indicPlan.MaskArray[Init];
            }
            else if (start != 0)
            {
                buffer.UnsafeToBreak(start - 1, start + 1);
            }
        }
    }

    private static int FindRephPosition(IndicShapePlan indicPlan, GlyphInfo[] info, int start, int end, int @base)
    {
        byte rephPos = indicPlan.Config.RephPos;
        int newRephPos;
        if (rephPos != IndicPosition.AfterPost)
        {
            // Step 2.
            newRephPos = start + 1;
            while (newRephPos < @base && !IsHalant(info[newRephPos]))
            {
                newRephPos++;
            }
            if (newRephPos < @base && IsHalant(info[newRephPos]))
            {
                if (newRephPos + 1 < @base && IsJoiner(info[newRephPos + 1]))
                {
                    newRephPos++;
                }
                return newRephPos;
            }
            // Step 3.
            if (rephPos == IndicPosition.AfterMain)
            {
                newRephPos = @base;
                while (newRephPos + 1 < end && info[newRephPos + 1].ShaperAuxiliary <= IndicPosition.AfterMain)
                {
                    newRephPos++;
                }
                if (newRephPos < end)
                {
                    return newRephPos;
                }
            }
            // Step 4.
            if (rephPos == IndicPosition.AfterSub)
            {
                newRephPos = @base;
                while (newRephPos + 1 < end &&
                    (FlagUnsafe(info[newRephPos + 1].ShaperAuxiliary) & (Flag(IndicPosition.PostC) | Flag(IndicPosition.AfterPost) | Flag(IndicPosition.Smvd))) == 0)
                {
                    newRephPos++;
                }
                if (newRephPos < end)
                {
                    return newRephPos;
                }
            }
        }
        // Step 5.
        newRephPos = start + 1;
        while (newRephPos < @base && !IsHalant(info[newRephPos]))
        {
            newRephPos++;
        }
        if (newRephPos < @base && IsHalant(info[newRephPos]))
        {
            if (newRephPos + 1 < @base && IsJoiner(info[newRephPos + 1]))
            {
                newRephPos++;
            }
            return newRephPos;
        }
        // Step 6.
        newRephPos = end - 1;
        while (newRephPos > start && info[newRephPos].ShaperAuxiliary == IndicPosition.Smvd)
        {
            newRephPos--;
        }
        if (IsHalant(info[newRephPos]))
        {
            for (int i = @base + 1; i < newRephPos; i++)
            {
                if ((FlagUnsafe(info[i].ShaperCategory) & (Flag(M) | Flag(MPst))) != 0)
                {
                    newRephPos--;
                }
            }
        }
        return newRephPos;
    }

    private static bool FinalReordering(ShapePlan plan, Font font, Buffer buffer)
    {
        int count = buffer.Len;
        if (count == 0)
        {
            return false;
        }
        for (int start = 0, end = Syllabic.NextSyllable(buffer, 0); start < count; start = end, end = start < count ? Syllabic.NextSyllable(buffer, start) : start)
        {
            FinalReorderingSyllable(plan, buffer, start, end);
        }
        return false;
    }

    public override bool HasPreprocessText => true;

    public override void PreprocessText(ShapePlan plan, Buffer buffer, Font font) => VowelConstraints.PreprocessText(buffer);

    public override bool HasDecompose => true;

    public override bool Decompose(NormalizeContext c, uint ab, out uint a, out uint b)
    {
        switch (ab)
        {
            case 0x0931u or 0x09DCu or 0x09DDu or 0x0B94u:
                a = b = 0;
                return false;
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
        if (a == 0x09AFu && b == 0x09BCu)
        {
            ab = 0x09DFu;
            return true;
        }
        return UnicodeFuncs.Compose(a, b, out ab);
    }

    public override NormalizationMode NormalizationPreference => NormalizationMode.ComposedDiacriticsNoShortCircuit;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;
}
