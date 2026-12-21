// Port of collect_layout_variation_indices (hb-subset-plan-layout.cc), remap_variation_indices /
// generate_varstore_inner_maps (hb-subset-plan-var.cc) and the collect_variation_indices methods of
// GDEF (LigCaretList), GPOS (ValueFormat, Anchor, MarkArray, AnchorMatrix, LigatureArray, every
// subtable) and Device.
using HarfBuzz.OT.Var;
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using HarfBuzz.Subset.Layout;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Var;

internal sealed class VarIndicesContext(Set indices, Set glyphSet, Dictionary<uint, uint> gposLookups)
{
    public readonly Set Indices = indices;
    public readonly Set GlyphSet = glyphSet;
    public readonly Dictionary<uint, uint> GposLookups = gposLookups;
}

internal static class LayoutVarIndices
{
    /// <summary><c>collect_layout_variation_indices</c>.</summary>
    public static void Collect(SubsetPlan plan)
    {
        // plan->source_table<GDEF> (): the sanitized table; has_data () is a non-zero version.
        byte[] gdef = plan.Source.ReferenceSanitizedTable(OtTags.Gdef).ToArray();
        if (gdef.Length == 0 || R.U32(gdef, 0) == 0) return;
        int varStore = GdefSubset.VarStore(gdef);
        if (varStore == 0) return;

        Set varidxSet = new();
        VarIndicesContext c = new(varidxSet, plan.GlyphsetGsubValue, plan.GposLookups);
        GdefCollect(c, gdef);
        Dictionary<long, (uint VarIdx, int Default)>? conditionValues =
            plan.HasNormalizedCoords && !plan.AllAxesPinned ? plan.LayoutConditionValues : null;
        GsubGpos gsub = plan.Source.Ot.Gsub;
        Set? frozen = null;
        if (gsub.HasData) LayoutConditions.CollectFeatureVariationIndices(gsub.Table, gsub.FeatureVariations, varidxSet, conditionValues, false, ref frozen);
        GsubGpos gpos = plan.Source.Ot.Gpos;
        if (gpos.HasData)
        {
            LayoutConditions.CollectFeatureVariationIndices(gpos.Table, gpos.FeatureVariations, varidxSet, conditionValues, true, ref frozen);
            GposCollect(c, gpos.Table.ToArray());
        }
        if (!plan.DropTables.Has(OtTags.Math))
        {
            byte[] math = plan.Source.ReferenceTable(new Tag(OtTags.Math)).ToArray();
            Tables.MathSubset.CollectVariationIndices(new VarIndicesContext(varidxSet, plan.GlyphsetMathed, plan.GposLookups), math, plan.GlyphsetGsubValue);
        }

        // An hb_set_t in error takes no more values: what was collected after the first failure is dropped.
        if (frozen is not null) varidxSet = frozen;
        RemapVariationIndices(gdef, varStore, varidxSet, plan.NormalizedCoords, !plan.PinnedAtDefault, plan.AllAxesPinned,
            plan.LayoutVariationIdxDeltaMap);
        plan.GdefVarstoreInnerMaps = GenerateVarstoreInnerMaps(gdef, varStore, varidxSet);
    }

    public static bool HasDeltaSet(ReadOnlySpan<byte> t, int ivs, uint index)
    {
        int outer = (int)(index >> 16);
        uint inner = index & 0xFFFF;
        return outer < VarStoreReader.DataSetCount(t, ivs) && inner < (uint)VarStoreReader.ItemCount(t, VarStoreReader.DataSet(t, ivs, outer));
    }

    /// <summary><c>remap_variation_indices</c>.</summary>
    public static void RemapVariationIndices(ReadOnlySpan<byte> t, int ivs, Set variationIndices, int[] normalizedCoords,
        bool calculateDelta, bool noVariations, Dictionary<uint, (uint NewIdx, int Delta)> map)
    {
        if (ivs == 0) return;
        int subtableCount = VarStoreReader.DataSetCount(t, ivs);
        uint newMajor = 0, newMinor = 0, lastMajor = 0xFFFFFFFF;
        foreach (uint idx in variationIndices)
        {
            int delta = 0;
            if (calculateDelta)
            {
                float d = HarfBuzz.OT.Var.ItemVariationStore.GetDelta(t, ivs, idx, normalizedCoords);
                delta = (int)Math.Clamp(HbMath.RoundF(d), int.MinValue, int.MaxValue);
            }
            if (noVariations)
            {
                map[idx] = (NoVariationsIndex, delta);
                continue;
            }
            uint major = idx >> 16;
            if (major >= subtableCount) break;
            if (!HasDeltaSet(t, ivs, idx))
            {
                map[idx] = (NoVariationsIndex, delta);
                continue;
            }
            if (lastMajor != 0xFFFFFFFF && major != lastMajor)
            {
                newMinor = 0;
                ++newMajor;
            }
            map[idx] = ((newMajor << 16) + newMinor, delta);
            ++newMinor;
            lastMajor = major;
        }
    }

    /// <summary><c>generate_varstore_inner_maps</c>.</summary>
    public static IncBimap[] GenerateVarstoreInnerMaps(ReadOnlySpan<byte> t, int ivs, Set varidxSet)
    {
        int subtableCount = VarStoreReader.DataSetCount(t, ivs);
        if (varidxSet.IsEmpty || subtableCount == 0) return [];
        IncBimap[] maps = new IncBimap[subtableCount];
        for (int i = 0; i < subtableCount; i++) maps[i] = new IncBimap();
        foreach (uint idx in varidxSet)
        {
            if (!HasDeltaSet(t, ivs, idx)) continue;
            maps[idx >> 16].Add(idx & 0xFFFF);
        }
        return maps;
    }

    // ---- Device ----

    private static void DeviceCollect(VarIndicesContext c, ReadOnlySpan<byte> t, int dev)
    {
        if (dev <= 0) return;
        if (R.U16(t, dev + 4) == 0x8000) c.Indices.Add(R.U32(t, dev));
    }

    // ---- GDEF ----

    private static void GdefCollect(VarIndicesContext c, byte[] t)
    {
        // TODO(beyond-64k): ligCaretList2 of GDEF 1.4.
        int lcl = RootOff16(t, 8);
        if (lcl == 0) return;
        int cov = Off16(t, lcl, 0);
        int count = R.U16(t, lcl + 2);
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int lig = Off16(t, lcl, 4 + (i * 2));
            if (lig == 0) continue;
            int n = R.U16(t, lig);
            for (int k = 0; k < n; k++)
            {
                int caret = Off16(t, lig, 2 + (k * 2));
                if (caret != 0 && R.U16(t, caret) == 3) DeviceCollect(c, t, Off16(t, caret, 4));
            }
        }
    }

    // ---- GPOS ----

    private static void GposCollect(VarIndicesContext c, byte[] t)
    {
        int lookupList = RootOff16(t, 8);
        int count = U16(t, lookupList, 0);
        for (int i = 0; i < count; i++)
        {
            if (!c.GposLookups.ContainsKey((uint)i)) continue;
            int lookup = Off16(t, lookupList, 2 + (i * 2));
            if (lookup == 0) continue;
            int type = R.U16(t, lookup);
            int n = R.U16(t, lookup + 4);
            for (int k = 0; k < n; k++) SubtableCollect(c, t, Off16(t, lookup, 6 + (k * 2)), type);
        }
    }

    private static void SubtableCollect(VarIndicesContext c, byte[] t, int sub, int type)
    {
        if (sub == 0) return;
        int format = R.U16(t, sub);
        switch (type)
        {
            case 1:
                if (format == 1) SinglePos1(c, t, sub);
                else if (format == 2) SinglePos2(c, t, sub);
                break;
            case 2:
                if (format == 1) PairPos1(c, t, sub);
                else if (format == 2) PairPos2(c, t, sub);
                break;
            case 3:
                if (format == 1) CursivePos(c, t, sub);
                break;
            case 4:
            case 6:
                if (format == 1) MarkBase(c, t, sub);
                break;
            case 5:
                if (format == 1) MarkLig(c, t, sub);
                break;
            case 9:
                if (format == 1)
                {
                    int extType = R.U16(t, sub + 2);
                    if (extType != 9) SubtableCollect(c, t, Off32(t, sub, 4), extType);
                }
                break;
        }
    }

    private static bool HasDevice(uint format) => (format & 0xF0) != 0;

    /// <summary><c>ValueFormat::collect_variation_indices</c>.</summary>
    private static void ValuesCollect(VarIndicesContext c, ReadOnlySpan<byte> t, uint format, int baseOff, int values)
    {
        int i = System.Numerics.BitOperations.PopCount(format & 0xF);
        for (uint flag = 0x10; flag <= 0x80; flag <<= 1)
        {
            if ((format & flag) == 0) continue;
            DeviceCollect(c, t, Off16(t, baseOff, values + (i * 2) - baseOff));
            i++;
        }
    }

    private static void SinglePos1(VarIndicesContext c, byte[] t, int sub)
    {
        uint vf = R.U16(t, sub + 4);
        if (!HasDevice(vf)) return;
        if (!CoverageSet.Intersects(t, Off16(t, sub, 2), c.GlyphSet)) return;
        ValuesCollect(c, t, vf, sub, sub + 6);
    }

    private static void SinglePos2(VarIndicesContext c, byte[] t, int sub)
    {
        uint vf = R.U16(t, sub + 4);
        if (!HasDevice(vf)) return;
        int valueCount = R.U16(t, sub + 6);
        int len = GposSubset.Len(vf);
        foreach ((uint g, int i) in ZipCoverage(t, Off16(t, sub, 2), valueCount))
            if (c.GlyphSet.Has(g)) ValuesCollect(c, t, vf, sub, sub + 8 + (i * len * 2));
    }

    private static void PairPos1(VarIndicesContext c, byte[] t, int sub)
    {
        uint vf0 = R.U16(t, sub + 4), vf1 = R.U16(t, sub + 6);
        if (!HasDevice(vf0) && !HasDevice(vf1)) return;
        int len1 = GposSubset.Len(vf0), len2 = GposSubset.Len(vf1);
        int count = R.U16(t, sub + 8);
        foreach ((uint g, int i) in ZipCoverage(t, Off16(t, sub, 2), count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int ps = Off16(t, sub, 10 + (i * 2));
            if (ps == 0) continue;
            int n = R.U16(t, ps);
            int recordSize = 2 + ((len1 + len2) * 2);
            for (int k = 0; k < n; k++)
            {
                int rec = ps + 2 + (k * recordSize);
                if (!c.GlyphSet.Has(R.U16(t, rec))) continue;
                if (HasDevice(vf0)) ValuesCollect(c, t, vf0, ps, rec + 2);
                if (HasDevice(vf1)) ValuesCollect(c, t, vf1, ps, rec + 2 + (len1 * 2));
            }
        }
    }

    private static void PairPos2(VarIndicesContext c, byte[] t, int sub)
    {
        uint vf0 = R.U16(t, sub + 4), vf1 = R.U16(t, sub + 6);
        if (!HasDevice(vf0) && !HasDevice(vf1)) return;
        int cov = Off16(t, sub, 2), cd1 = Off16(t, sub, 8), cd2 = Off16(t, sub, 10);
        uint class1Count = R.U16(t, sub + 12), class2Count = R.U16(t, sub + 14);
        Set firstGlyphs = new();
        CoverageSet.IntersectSet(t, cov, c.GlyphSet, firstGlyphs);
        if (firstGlyphs.IsEmpty) return;
        Set class1 = new(), class2 = new();
        ClassDefSet.IntersectedClasses(t, cd1, firstGlyphs, class1);
        class1.RemoveRange(class1Count, Set.Invalid - 1);
        ClassDefSet.IntersectedClasses(t, cd2, c.GlyphSet, class2);
        class2.RemoveRange(class2Count, Set.Invalid - 1);
        class2.Add(0);
        if (class1.IsEmpty || class2.IsEmpty || (class2.Population == 1 && class2.Has(0))) return;
        int len1 = GposSubset.Len(vf0), len2 = GposSubset.Len(vf1);
        int values = sub + 16;
        foreach (uint c1 in class1)
        {
            foreach (uint c2 in class2)
            {
                int start = values + (int)(((c1 * class2Count) + c2) * (uint)(len1 + len2) * 2);
                if (HasDevice(vf0)) ValuesCollect(c, t, vf0, sub, start);
                if (HasDevice(vf1)) ValuesCollect(c, t, vf1, sub, start + (len1 * 2));
            }
        }
    }

    /// <summary><c>Anchor::collect_variation_indices</c>.</summary>
    private static void AnchorCollect(VarIndicesContext c, ReadOnlySpan<byte> t, int a)
    {
        if (a == 0 || R.U16(t, a) != 3) return;
        DeviceCollect(c, t, Off16(t, a, 6));
        DeviceCollect(c, t, Off16(t, a, 8));
    }

    private static void CursivePos(VarIndicesContext c, byte[] t, int sub)
    {
        int count = R.U16(t, sub + 4);
        foreach ((uint g, int i) in ZipCoverage(t, Off16(t, sub, 2), count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int rec = sub + 6 + (i * 4);
            AnchorCollect(c, t, Off16(t, sub, rec - sub));
            AnchorCollect(c, t, Off16(t, sub, rec + 2 - sub));
        }
    }

    private static void MarkArrayCollect(VarIndicesContext c, byte[] t, int markArray, int coverage)
    {
        int count = U16(t, markArray, 0);
        if (count == 0) return;
        foreach ((uint g, int i) in ZipCoverage(t, coverage, count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            AnchorCollect(c, t, Off16(t, markArray, 2 + (i * 4) + 2));
        }
    }

    private static void AnchorMatrixCollect(VarIndicesContext c, byte[] t, int matrix, List<uint> indexes)
    {
        foreach (uint i in indexes)
        {
            int a = Off16(t, matrix, 2 + ((int)i * 2));
            if (a != 0) AnchorCollect(c, t, a);
        }
    }

    private static List<uint> AnchorIndexes(byte[] t, int coverage, int rows, uint classCount, Set glyphset, Dictionary<uint, uint> klassMapping)
    {
        List<uint> indexes = [];
        foreach ((uint g, int row) in ZipCoverage(t, coverage, rows))
        {
            if (!glyphset.Has(g)) continue;
            for (uint col = 0; col < classCount; col++)
                if (klassMapping.ContainsKey(col)) indexes.Add(((uint)row * classCount) + col);
        }
        return indexes;
    }

    // MarkBase and MarkMark share the layout.
    private static void MarkBase(VarIndicesContext c, byte[] t, int sub)
    {
        int markCoverage = Off16(t, sub, 2), baseCoverage = Off16(t, sub, 4);
        uint classCount = R.U16(t, sub + 6);
        int markArray = Off16(t, sub, 8), baseArray = Off16(t, sub, 10);
        MarkArrayCollect(c, t, markArray, markCoverage);
        Dictionary<uint, uint> klassMapping = GposSubset.MarkclassClosureAndRemapIndexes(t, markCoverage, markArray, c.GlyphSet);
        List<uint> baseIndexes = AnchorIndexes(t, baseCoverage, U16(t, baseArray, 0), classCount, c.GlyphSet, klassMapping);
        AnchorMatrixCollect(c, t, baseArray, baseIndexes);
    }

    private static void MarkLig(VarIndicesContext c, byte[] t, int sub)
    {
        int markCoverage = Off16(t, sub, 2), ligCoverage = Off16(t, sub, 4);
        uint classCount = R.U16(t, sub + 6);
        int markArray = Off16(t, sub, 8), ligArray = Off16(t, sub, 10);
        MarkArrayCollect(c, t, markArray, markCoverage);
        Dictionary<uint, uint> klassMapping = GposSubset.MarkclassClosureAndRemapIndexes(t, markCoverage, markArray, c.GlyphSet);
        int count = U16(t, ligArray, 0);
        foreach ((uint g, int i) in ZipCoverage(t, ligCoverage, count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int matrix = Off16(t, ligArray, 2 + (i * 2));
            if (matrix == 0) continue;
            int rows = R.U16(t, matrix);
            List<uint> indexes = [];
            for (uint row = 0; row < rows; row++)
                for (uint col = 0; col < classCount; col++)
                    if (klassMapping.ContainsKey(col)) indexes.Add((row * classCount) + col);
            AnchorMatrixCollect(c, t, matrix, indexes);
        }
    }
}

internal static class GdefVarStore
{
    /// <summary>
    /// <c>out->varStore.serialize_subset (c, varStore, this, gdef_varstore_inner_maps)</c>: (subset, objidx of the store).
    /// </summary>
    public static (bool, int) Subset(SubsetContext c, byte[] t, int varStore, int outPos)
    {
        Serializer s = c.Serializer;
        s.PutU32(outPos, 0);
        if (varStore == 0) return (false, -1);
        s.Push();
        // ItemVariationStore::subset
        bool ok = VarStoreSubset.Serialize(s, t, varStore, c.Plan.GdefVarstoreInnerMaps, Avar2Culling.CollectDeadRegions(c.Plan, t, varStore)) || !s.InError;
        ok = !s.InError && ok && SetCount(c.Plan.GdefVarstoreInnerMaps) != 0;
        if (ok) s.AddLink(outPos, 4, s.PopPack());
        else s.PopDiscard();
        return (ok, s.LastAddedChildIndex());
    }

    private static int SetCount(IncBimap[] maps)
    {
        int n = 0;
        foreach (IncBimap m in maps)
            if (m.Population != 0) n++;
        return n;
    }
}
