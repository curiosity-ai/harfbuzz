// Port of hb-subset-plan.cc / hb-subset-plan.hh / hb-subset-plan-member-list.hh (hb_subset_plan_t).
using HarfBuzz.OT;
using HarfBuzz.Subset.Tables;

namespace HarfBuzz.Subset;

/// <summary><c>head_maxp_info_t</c>: head/maxp values recomputed while instancing glyf.</summary>
internal sealed class HeadMaxpInfo
{
    public int XMin = 0x7FFF, XMax = -0x7FFF, YMin = 0x7FFF, YMax = -0x7FFF;
    public uint MaxPoints, MaxContours, MaxCompositePoints, MaxCompositeContours, MaxComponentElements, MaxComponentDepth;
    public bool AllXMinIsLsb = true;
}

/// <summary>
/// A subsetting plan (<c>hb_subset_plan_t</c>): which code points, glyphs, name records, layout
/// lookups/features and variation data the subset keeps, and the old → new glyph mapping.
/// </summary>
public sealed partial class SubsetPlan
{
    internal const int MaxCompositeOperationsPerGlyph = 64;
    internal const int MaxNestingLevel = 64;
    internal const long SubsetGlyfMaxBytesFactor = 16;

    internal bool Successful = true;
    internal SubsetFlags Flags;
    internal bool AttachAcceleratorData;
    internal bool ForceLongLoca;

    internal readonly Dictionary<uint, uint> CodepointToGlyph = [];
    internal readonly Dictionary<uint, uint> GlyphMap = [];
    internal readonly Dictionary<uint, uint> ReverseGlyphMap = [];

    internal readonly Face Source;
    internal readonly Dictionary<uint, byte[]> Dest = [];

    internal uint NumOutputGlyphsValue;
    internal bool AllAxesPinned;
    internal bool PinnedAtDefault = true;
    internal bool HasSeac;

    private long _cffBudget;
    private bool _cffBudgetSet;

    /// <summary><c>cff_budget</c>: the charstring work budget shared by every CFF pass of this plan.</summary>
    internal ref long CffBudget(long initial)
    {
        if (!_cffBudgetSet)
        {
            _cffBudget = initial;
            _cffBudgetSet = true;
        }
        return ref _cffBudget;
    }
    internal bool GsubInsertCatchAllFeatureVariationRec;
    internal bool GposInsertCatchAllFeatureVariationRec;
    internal bool HasGdefVarstore;
    internal Var.IncBimap[] GdefVarstoreInnerMaps = [];
    internal int Colrv1ConstantAfterPinning = -1;
    internal bool HasAvar2;

    /// <summary><c>old_intermediates</c>: avar2 old-intermediate (avar v1 mapped) coordinates of the restricted axes.</summary>
    internal readonly Dictionary<uint, AxisRange> OldIntermediates = [];

    /// <summary><c>avar2_reachable_ranges</c>: reachable old-space final-coordinate range per axis.</summary>
    internal readonly Dictionary<uint, AxisRange> Avar2ReachableRanges = [];

    /// <summary><c>avar2_self_contained</c>: self-contained pinned axes and their constant final coordinate.</summary>
    internal readonly Dictionary<uint, double> Avar2SelfContained = [];

    // hb-subset-plan-member-list.hh
    internal readonly Set Unicodes = new();
    internal readonly List<(uint Cp, uint Gid)> UnicodeToNewGidList = [];
    internal readonly List<(uint New, uint Old)> NewToOldGidList = [];
    internal readonly Set NameIds;
    internal readonly Set NameLanguages;
    internal readonly Set LayoutFeatures;
    internal readonly Set LayoutScripts;
    internal readonly Set GlyphsRequested;
    internal readonly Set NoSubsetTables;
    internal readonly Set DropTables;
    internal readonly Dictionary<uint, uint> GlyphMapGsub = [];
    internal readonly Set GlyphsetValue = new();
    internal readonly Set GlyphsetGsubValue = new();
    internal Set GlyphsetMathed = new();
    internal Set GlyphsetColred = new();
    internal Set GlyphsetVarced = new();

    internal readonly Dictionary<uint, uint> GsubLookups = [];
    internal readonly Dictionary<uint, uint> GposLookups = [];
    internal readonly Dictionary<uint, uint> UsedMarkSetsMap = [];
    internal readonly Dictionary<uint, Set> GsubLangsys = [];
    internal readonly Dictionary<uint, Set> GposLangsys = [];
    internal readonly Dictionary<uint, uint> GsubFeatures = [];
    internal readonly Dictionary<uint, uint> GposFeatures = [];
    internal readonly Dictionary<uint, uint> GsubFeaturesWDuplicates = [];
    internal readonly Dictionary<uint, uint> GposFeaturesWDuplicates = [];

    internal readonly Dictionary<uint, Set> GsubFeatureRecordCondIdxMap = [];
    internal readonly Dictionary<uint, Set> GposFeatureRecordCondIdxMap = [];
    internal readonly Dictionary<uint, int> GsubFeatureSubstitutesMap = [];
    internal readonly Dictionary<uint, int> GposFeatureSubstitutesMap = [];
    internal readonly Dictionary<uint, Set> GsubLookupVariations = [];
    internal readonly Dictionary<uint, Set> GposLookupVariations = [];
    internal readonly Set GsubOldFeatures = new();
    internal readonly Set GposOldFeatures = new();
    internal readonly Dictionary<uint, (int Feature, uint Tag)> GsubOldFeatureIdxTagMap = [];
    internal readonly Dictionary<uint, (int Feature, uint Tag)> GposOldFeatureIdxTagMap = [];

    internal readonly Dictionary<uint, uint> Colrv1Layers = [];
    internal readonly Dictionary<uint, uint> ColrPalettes = [];
    internal readonly Dictionary<uint, (uint NewIdx, int Delta)> Colrv1VariationIdxDeltaMap = [];
    internal Var.IncBimap[] Colrv1VarstoreInnerMaps = [];
    internal readonly Dictionary<uint, uint> Colrv1NewDeltasetIdxVaridxMap = [];
    internal readonly Dictionary<uint, (uint NewIdx, int Delta)> BaseVariationIdxMap = [];
    internal Var.IncBimap[] BaseVarstoreInnerMaps = [];

    internal readonly Dictionary<uint, (uint NewIdx, int Delta)> LayoutVariationIdxDeltaMap = [];

    /// <summary><c>layout_condition_values</c>: ConditionValue (table, offset) → (varIdx, default value).</summary>
    internal readonly Dictionary<long, (uint VarIdx, int Default)> LayoutConditionValues = [];

    /// <summary><c>layout_condition_idx_value_map</c>: ConditionValue → its instanced (varIdx, default value).</summary>
    internal readonly Dictionary<long, (uint VarIdx, int Default)> LayoutConditionIdxValueMap = [];

    internal readonly Dictionary<uint, AxisRange> AxesLocation = [];
    internal readonly Dictionary<uint, AxisRange> AxesLocationPreAvar = [];
    internal readonly Dictionary<uint, List<ContourPoint>> NewGidContourPointsMap = [];
    internal readonly Set CompositeNewGids = new();
    internal int[] NormalizedCoords = [];
    internal readonly Dictionary<uint, AxisRange> UserAxesLocation = [];
    internal readonly Dictionary<uint, (double Negative, double Positive)> AxesTripleDistances = [];
    internal readonly Dictionary<uint, uint> AxesIndexMap = [];
    internal readonly Dictionary<uint, uint> AxesOldIndexTagMap = [];
    internal readonly List<uint> AxisTags = [];

    internal readonly Dictionary<uint, (uint Advance, int Lsb)> HmtxMap = [];
    internal readonly Dictionary<uint, (uint Advance, int Lsb)> VmtxMap = [];
    internal uint[] BoundsWidthVec = [];
    internal uint[] BoundsHeightVec = [];

    internal readonly Dictionary<(ushort, ushort, ushort, ushort), byte[]> NameTableOverrides = [];

    internal readonly HeadMaxpInfo HeadMaxpInfo = new();
    internal uint Os2MinCmapCodepoint, Os2MaxCmapCodepoint;

    /// <summary>Glyphs retained in the subset, not counting retain-gids holes.</summary>
    internal Set Glyphset => GlyphsetValue;

    internal Set GlyphsetGsub => GlyphsetGsubValue;

    internal uint NumOutputGlyphs => NumOutputGlyphsValue;

    internal bool InError => !Successful;

    internal bool HasNormalizedCoords => NormalizedCoords.Length > 0;

    private static readonly bool s_traceErrors = Environment.GetEnvironmentVariable("HB_SUBSET_DEBUG") == "2";

    internal bool CheckSuccess(bool success)
    {
        if (!success && Successful && s_traceErrors) Console.Error.WriteLine("plan error at " + Environment.StackTrace);
        Successful = Successful && success;
        return Successful;
    }

    internal bool NewGidForCodepoint(uint cp, out uint newGid)
    {
        newGid = 0;
        return CodepointToGlyph.TryGetValue(cp, out uint old) && NewGidForOldGid(old, out newGid);
    }

    internal bool NewGidForOldGid(uint oldGid, out uint newGid) => GlyphMap.TryGetValue(oldGid, out newGid);

    internal bool OldGidForNewGid(uint newGid, out uint oldGid) => ReverseGlyphMap.TryGetValue(newGid, out oldGid);

    internal uint MapGsubGlyph(uint oldGid) => GlyphMapGsub.TryGetValue(oldGid, out uint v) ? v : Set.Invalid;

    internal bool AddTable(uint tag, byte[] contents)
    {
        if (Dest.Count >= 0xFFFF && !Dest.ContainsKey(tag)) return false;
        Dest[tag] = contents;
        return true;
    }

    /// <summary>The old → new glyph mapping (<c>hb_subset_plan_old_to_new_glyph_mapping</c>).</summary>
    public IReadOnlyDictionary<uint, uint> OldToNewGlyphMapping => GlyphMap;

    /// <summary>The new → old glyph mapping (<c>hb_subset_plan_new_to_old_glyph_mapping</c>).</summary>
    public IReadOnlyDictionary<uint, uint> NewToOldGlyphMapping => ReverseGlyphMap;

    /// <summary>Code point → old glyph (<c>hb_subset_plan_unicode_to_old_glyph_mapping</c>).</summary>
    public IReadOnlyDictionary<uint, uint> UnicodeToOldGlyphMapping => CodepointToGlyph;

    /// <summary><c>hb_subset_plan_create_or_fail</c>: null when planning fails.</summary>
    public static SubsetPlan? Create(Face face, SubsetInput input)
    {
        SubsetPlan plan = new(face, input);
        return plan.InError ? null : plan;
    }

    private static readonly string[] UnsubsettableGlyphTables =
    [
        "EBDT", "EBLC", "JSTF", "LTSH", "SVG ",
        "Zapf", "bdat", "bloc", "gcid", "hvgl", "hvpm",
        "ankr", "bsln", "just",
        "kern", "kerx", "mort", "morx",
        "lcar", "opbd", "prop",
        "Glat", "Gloc", "Silf",
    ];

    private static bool HasRetainedUnsubsettableGlyphTable(Face face, Set dropTables, Set noSubsetTables, SubsetFlags flags)
    {
        bool passthrough = (flags & SubsetFlags.PassthroughUnrecognized) != 0;
        foreach (string s in UnsubsettableGlyphTables)
        {
            uint tag = OtTags.T(s);
            if (dropTables.Contains(tag)) continue;
            if (!passthrough && !noSubsetTables.Contains(tag)) continue;
            if (face.Table(tag).Length != 0) return true;
        }
        return false;
    }

    private SubsetPlan(Face face, SubsetInput input)
    {
        Source = face;
        Flags = input.Flags;
        if ((Flags & SubsetFlags.NoHinting) != 0 && SubsetHinting.FaceRequiresHinting(face))
            Flags &= ~SubsetFlags.NoHinting;

        NameIds = input.NameIds.Copy();
        NameLanguages = input.NameLanguages.Copy();
        LayoutFeatures = input.LayoutFeatures.Copy();
        LayoutScripts = input.LayoutScripts.Copy();
        GlyphsRequested = input.Glyphs.Copy();
        DropTables = input.DropTables.Copy();
        NoSubsetTables = input.NoSubsetTables.Copy();

        if ((Flags & SubsetFlags.RetainGids) == 0 && HasRetainedUnsubsettableGlyphTable(face, DropTables, NoSubsetTables, Flags))
            Flags |= SubsetFlags.RetainGids;

        foreach (KeyValuePair<uint, AxisRange> kv in input.AxesLocation) UserAxesLocation[kv.Key] = kv.Value;
        foreach (var kv in input.NameTableOverrides) NameTableOverrides[kv.Key] = kv.Value;

        AttachAcceleratorData = input.AttachAcceleratorData;
        ForceLongLoca = input.ForceLongLoca || (Flags & SubsetFlags.IftbRequirements) != 0;

        if (!input.DropTables.Contains(OtTags.T("VARC")) && input.NoSubsetTables.Contains(OtTags.T("VARC")) &&
            (Flags & SubsetFlags.RetainGids) == 0 && face.Table(OtTags.T("VARC")).Length > 0)
        {
            CheckSuccess(false);
            return;
        }

        if (!CheckSuccess(SubsetPlanVar.NormalizeAxesLocation(face, this))) return;

        if (UserAxesLocation.Count > 0 && !input.DropTables.Contains(OtTags.T("VARC")) &&
            input.NoSubsetTables.Contains(OtTags.T("VARC")) && face.Table(OtTags.T("VARC")).Length > 0)
        {
            CheckSuccess(false);
            return;
        }

        PopulateUnicodesToRetain(input.Unicodes, input.Glyphs);
        PopulateGidsToRetain(input.DropTables);
        if (InError) return;

        if (!CheckSuccess(CreateOldGidToNewGidMap((Flags & SubsetFlags.RetainGids) != 0, GlyphsetValue, input.GlyphMap)))
            return;

        if ((input.Flags & SubsetFlags.RetainGids) != 0 && (input.Flags & SubsetFlags.RetainNumGlyphs) != 0)
            NumOutputGlyphsValue = (uint)Source.GlyphCount;

        foreach (uint gid in GlyphsetGsubValue)
            GlyphMapGsub[gid] = GlyphMap.TryGetValue(gid, out uint n) ? n : Set.Invalid;

        for (int i = 0; i < UnicodeToNewGidList.Count; i++)
        {
            (uint cp, uint old) = UnicodeToNewGidList[i];
            UnicodeToNewGidList[i] = (cp, GlyphMap.TryGetValue(old, out uint n) ? n : Set.Invalid);
        }

        if (HasNormalizedCoords)
        {
            BoundsWidthVec = new uint[NumOutputGlyphsValue];
            BoundsHeightVec = new uint[NumOutputGlyphsValue];
            Array.Fill(BoundsWidthVec, 0xFFFFFFFFu);
            Array.Fill(BoundsHeightVec, 0xFFFFFFFFu);
        }

        if (!DropTables.Contains(OtTags.Gdef))
            SubsetPlanLayout.RemapUsedMarkSets(this);

        if (!DropTables.Contains(OtTags.Base))
            SubsetPlanVar.CollectBaseVariationIndices(this);

        if (InError) return;

        SubsetPlanVar.UpdateInstanceMetricsMapFromCff2(this);
        if (!CheckSuccess(SubsetPlanVar.GetInstanceGlyphsContourPoints(this))) return;
    }

    private static void RemoveInvalidGids(Set glyphs, uint numGlyphs) => glyphs.RemoveRange(numGlyphs, Set.Invalid - 1);

    private static Set UnicodeClosure(Set unicodes, bool bidiClosure)
    {
        Set output = unicodes.Copy();
        if (!bidiClosure) return output;
        if (output.IsInverted) return output;
        foreach (uint cp in unicodes)
        {
            uint mirror = UnicodeFuncs.Mirroring(cp);
            if (mirror != cp) output.Add(mirror);
        }
        return output;
    }

    private void FillUnicodeAndGlyphMap(uint cp, uint gid)
    {
        CodepointToGlyph[cp] = gid;
        UnicodeToNewGidList.Add((cp, gid));
    }

    private void PopulateUnicodesToRetain(Set unicodesIn, Set glyphs)
    {
        Set unicodes = UnicodeClosure(unicodesIn, (Flags & SubsetFlags.NoBidiClosure) == 0);
        SubsetCmapAccelerator cmap = new(Source);
        cmap.ClosureSymbolUnicodes(unicodes);
        uint sizeThreshold = (uint)Source.GlyphCount;

        if (glyphs.IsEmpty && unicodes.Population < sizeThreshold)
        {
            foreach (uint cp in unicodes)
            {
                if (!cmap.GetNominalGlyph(cp, out uint gid)) continue;
                FillUnicodeAndGlyphMap(cp, gid);
            }
        }
        else
        {
            Dictionary<uint, uint> unicodeGlyphidMap = [];
            Set cmapUnicodes = new();
            cmap.CollectMapping(cmapUnicodes, unicodeGlyphidMap);
            uint first = Set.Invalid, last = Set.Invalid;
            while (cmapUnicodes.NextRange(ref first, ref last))
            {
                for (uint cp = first; ; cp++)
                {
                    uint gid = unicodeGlyphidMap.TryGetValue(cp, out uint g) ? g : Set.Invalid;
                    if (unicodes.Contains(cp) || glyphs.Contains(gid))
                    {
                        if (gid != Set.Invalid) FillUnicodeAndGlyphMap(cp, gid);
                    }
                    if (cp == last) break;
                }
            }

            uint numGlyphs = (uint)Source.GlyphCount;
            first = last = Set.Invalid;
            while (glyphs.NextRange(ref first, ref last))
            {
                if (first >= numGlyphs) break;
                if (last >= numGlyphs) last = numGlyphs - 1;
                GlyphsetGsubValue.AddRange(first, last);
            }
        }

        foreach ((uint cp, uint gid) in UnicodeToNewGidList)
        {
            Unicodes.Add(cp);
            GlyphsetGsubValue.Add(gid);
        }

        Os2MinCmapCodepoint = Unicodes.Min;
        Os2MaxCmapCodepoint = Unicodes.Max;

        Set variationSelectorsToRetain = new();
        cmap.CollectVariationSelectors(variationSelectorsToRetain);
        foreach (uint vs in variationSelectorsToRetain)
            if (unicodes.Contains(vs)) Unicodes.Add(vs);
    }

    private static int GlyfAddGidAndChildren(GlyfAccelerator glyf, uint gid, Set gidsToRetain, int operationCount, ref long bytesBudget, int depth = 0)
    {
        if (gidsToRetain.Contains(gid)) return operationCount;
        gidsToRetain.Add(gid);
        GlyfGlyph glyph = glyf.GlyphForGid(gid);
        bytesBudget -= glyph.Length;
        if (bytesBudget < 0) return operationCount;
        if (depth++ > MaxNestingLevel) return operationCount;
        if (--operationCount < 0) return operationCount;
        foreach (GlyfComponent item in glyph.Components())
            operationCount = GlyfAddGidAndChildren(glyf, item.Gid, gidsToRetain, operationCount, ref bytesBudget, depth);
        return operationCount;
    }

    private void PopulateGidsToRetain(Set dropTables)
    {
        GlyfAccelerator glyf = new(Source);
        uint numGlyphs = (uint)Source.GlyphCount;

        GlyphsetGsubValue.Add(0);

        SubsetCmapAccelerator cmap = new(Source);
        cmap.ClosureGlyphs(Unicodes, GlyphsetGsubValue);

        if (!dropTables.Contains(OtTags.Math))
        {
            SubsetClosures.MathClosure(this, GlyphsetGsubValue);
            RemoveInvalidGids(GlyphsetGsubValue, numGlyphs);
        }
        GlyphsetMathed = GlyphsetGsubValue.Copy();

        SubsetPlanLayout.PopulateGidsToRetain(this, dropTables);

        RemoveInvalidGids(GlyphsetGsubValue, numGlyphs);

        GlyphsetMathed = GlyphsetGsubValue.Copy();
        if (!dropTables.Contains(OtTags.Math))
        {
            SubsetClosures.MathClosure(this, GlyphsetMathed);
            RemoveInvalidGids(GlyphsetMathed, numGlyphs);
        }

        Set curGlyphset = GlyphsetMathed.Copy();
        if (!dropTables.Contains(OtTags.Colr))
        {
            SubsetClosures.ColrClosure(this, curGlyphset);
            RemoveInvalidGids(curGlyphset, numGlyphs);
        }
        GlyphsetColred = curGlyphset.Copy();

        if (!dropTables.Contains(OtTags.T("VARC")))
        {
            if (!SubsetClosures.VarcClosure(this, curGlyphset))
            {
                CheckSuccess(false);
                return;
            }
            RemoveInvalidGids(curGlyphset, numGlyphs);
        }
        GlyphsetVarced = curGlyphset.Copy();

        SubsetClosures.NameIdClosure(this, dropTables);

        if (glyf.HasData)
        {
            long bytesBudget = (long)glyf.TableLength * SubsetGlyfMaxBytesFactor;
            int ops = (int)Math.Min((long)curGlyphset.Population * MaxCompositeOperationsPerGlyph, int.MaxValue);
            foreach (uint gid in curGlyphset)
                GlyfAddGidAndChildren(glyf, gid, GlyphsetValue, ops, ref bytesBudget);
            if (!CheckSuccess(bytesBudget >= 0)) return;
        }
        else
        {
            GlyphsetValue.Union(curGlyphset);
        }

        bool allGlyphsRetained = curGlyphset.Population == numGlyphs;
        if (!allGlyphsRetained || AttachAcceleratorData)
            HasSeac = SubsetClosures.CffSeacClosure(this, curGlyphset, GlyphsetValue);

        RemoveInvalidGids(GlyphsetValue, numGlyphs);

        if (!dropTables.Contains(OtTags.Gdef))
            SubsetPlanVar.CollectLayoutVariationIndices(this);
    }

    private bool CreateOldGidToNewGidMap(bool retainGids, Set allGidsToRetain, Dictionary<uint, uint> requestedGlyphMap)
    {
        if (requestedGlyphMap.Count > 0)
        {
            if (new HashSet<uint>(requestedGlyphMap.Values).Count != requestedGlyphMap.Count) return false;
            if (retainGids) return false;
            uint maxGlyph = 0;
            Set remaining = new();
            foreach (uint oldGid in allGidsToRetain)
            {
                if (oldGid == 0)
                {
                    NewToOldGidList.Add((0, 0));
                    continue;
                }
                if (!requestedGlyphMap.TryGetValue(oldGid, out uint newGid))
                {
                    remaining.Add(oldGid);
                    continue;
                }
                if (newGid == 0) return false;
                if (newGid > maxGlyph) maxGlyph = newGid;
                NewToOldGidList.Add((newGid, oldGid));
            }
            NewToOldGidList.Sort();
            const uint maxNumGlyphs = (1u << 24) - 1;
            if (maxGlyph >= maxNumGlyphs || remaining.Population > maxNumGlyphs - (maxGlyph + 1)) return false;
            foreach (uint oldGid in remaining) NewToOldGidList.Add((++maxGlyph, oldGid));
            NumOutputGlyphsValue = maxGlyph + 1;
        }
        else if (!retainGids)
        {
            uint i = 0;
            foreach (uint g in allGidsToRetain) NewToOldGidList.Add((i++, g));
            NumOutputGlyphsValue = (uint)NewToOldGidList.Count;
        }
        else
        {
            foreach (uint g in allGidsToRetain) NewToOldGidList.Add((g, g));
            uint maxGlyph = allGidsToRetain.Max;
            NumOutputGlyphsValue = maxGlyph + 1;
        }

        foreach ((uint n, uint o) in NewToOldGidList)
        {
            ReverseGlyphMap[n] = o;
            GlyphMap[o] = n;
        }
        return true;
    }
}
