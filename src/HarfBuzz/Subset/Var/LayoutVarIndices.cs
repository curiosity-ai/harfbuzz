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
        int lcl = GdefSubset.LigCaretList(t, out Ty ty);
        if (lcl == 0) return;
        int cov = ty.LOff(t, lcl, 0);
        int count = (int)ty.V(t, lcl + ty.L);
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int lig = ty.Off(t, lcl, ty.L + ty.W + (i * ty.W));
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
        // get_lookup: LookupList2 (32-bit lookup offsets) of a version 1.2 table when set.
        int width = 2;
        int lookupList = RootOff16(t, 8);
        if (R.U32(t, 0) >= 0x00010002 && RootOff32(t, 22) != 0)
        {
            lookupList = RootOff32(t, 22);
            width = 4;
        }
        int count = U16(t, lookupList, 0);
        for (int i = 0; i < count; i++)
        {
            if (!c.GposLookups.ContainsKey((uint)i)) continue;
            int lookup = OffN(t, lookupList, 2 + (i * width), width);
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
                if (format is 1 or 3) SinglePos1(c, t, sub, Ty.Of(format == 3));
                else if (format is 2 or 4) SinglePos2(c, t, sub, Ty.Of(format == 4));
                break;
            case 2:
                if (format is 1 or 3) PairPos1(c, t, sub, Ty.Of(format == 3));
                else if (format is 2 or 4) PairPos2(c, t, sub, Ty.Of(format == 4));
                break;
            case 3:
                if (format is 1 or 2) CursivePos(c, t, sub, Ty.Of(format == 2));
                break;
            case 4:
            case 6:
                if (format is 1 or 2) MarkBase(c, t, sub, Ty.Of(format == 2), type == 6);
                break;
            case 5:
                if (format is 1 or 2) MarkLig(c, t, sub, Ty.Of(format == 2));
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

    private static void SinglePos1(VarIndicesContext c, byte[] t, int sub, Ty ty)
    {
        uint vf = R.U16(t, sub + 2 + ty.L);
        if (!HasDevice(vf)) return;
        if (!CoverageSet.Intersects(t, ty.LOff(t, sub, 2), c.GlyphSet)) return;
        ValuesCollect(c, t, vf, sub, sub + 4 + ty.L);
    }

    private static void SinglePos2(VarIndicesContext c, byte[] t, int sub, Ty ty)
    {
        uint vf = R.U16(t, sub + 2 + ty.L);
        if (!HasDevice(vf)) return;
        int valueCount = (int)ty.V(t, sub + 4 + ty.L);
        int len = GposSubset.Len(vf);
        int values = sub + 4 + ty.L + ty.W;
        foreach ((uint g, int i) in ZipCoverage(t, ty.LOff(t, sub, 2), valueCount))
            if (c.GlyphSet.Has(g)) ValuesCollect(c, t, vf, sub, values + (i * len * 2));
    }

    private static void PairPos1(VarIndicesContext c, byte[] t, int sub, Ty ty)
    {
        int L = ty.L, W = ty.W;
        uint vf0 = R.U16(t, sub + 2 + L), vf1 = R.U16(t, sub + 4 + L);
        if (!HasDevice(vf0) && !HasDevice(vf1)) return;
        int len1 = GposSubset.Len(vf0), len2 = GposSubset.Len(vf1);
        int count = (int)ty.V(t, sub + 6 + L);
        foreach ((uint g, int i) in ZipCoverage(t, ty.LOff(t, sub, 2), count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int ps = ty.Off(t, sub, 6 + L + W + (i * W));
            if (ps == 0) continue;
            int n = (int)ty.V(t, ps);
            int recordSize = W + ((len1 + len2) * 2);
            for (int k = 0; k < n; k++)
            {
                int rec = ps + W + (k * recordSize);
                if (!c.GlyphSet.Has(ty.V(t, rec))) continue;
                if (HasDevice(vf0)) ValuesCollect(c, t, vf0, ps, rec + W);
                if (HasDevice(vf1)) ValuesCollect(c, t, vf1, ps, rec + W + (len1 * 2));
            }
        }
    }

    private static void PairPos2(VarIndicesContext c, byte[] t, int sub, Ty ty)
    {
        int L = ty.L;
        uint vf0 = R.U16(t, sub + 2 + L), vf1 = R.U16(t, sub + 4 + L);
        if (!HasDevice(vf0) && !HasDevice(vf1)) return;
        int cov = ty.LOff(t, sub, 2), cd1 = ty.LOff(t, sub, 6 + L), cd2 = ty.LOff(t, sub, 6 + (2 * L));
        uint class1Count = R.U16(t, sub + 6 + (3 * L)), class2Count = R.U16(t, sub + 8 + (3 * L));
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
        int values = sub + 10 + (3 * L);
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

    private static void CursivePos(VarIndicesContext c, byte[] t, int sub, Ty ty)
    {
        int W = ty.W;
        int count = (int)ty.V(t, sub + 2 + ty.L);
        foreach ((uint g, int i) in ZipCoverage(t, ty.LOff(t, sub, 2), count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int rec = sub + 2 + ty.L + W + (i * 2 * W);
            AnchorCollect(c, t, ty.Off(t, sub, rec - sub));
            AnchorCollect(c, t, ty.Off(t, sub, rec + W - sub));
        }
    }

    private static void MarkArrayCollect(VarIndicesContext c, byte[] t, int markArray, int coverage, Ty ty)
    {
        int count = markArray <= 0 ? 0 : (int)ty.V(t, markArray);
        if (count == 0) return;
        foreach ((uint g, int i) in ZipCoverage(t, coverage, count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            AnchorCollect(c, t, ty.Off(t, markArray, ty.W + (i * (2 + ty.W)) + 2));
        }
    }

    /// <summary>The anchors of an AnchorMatrix with a <paramref name="rowW"/>-byte row count and <paramref name="w"/>-byte offsets.</summary>
    private static void AnchorMatrixCollect(VarIndicesContext c, byte[] t, int matrix, List<uint> indexes, int rowW, int w)
    {
        foreach (uint i in indexes)
        {
            int a = OffN(t, matrix, rowW + ((int)i * w), w);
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

    // MarkBase and MarkMark share the layout (MarkBase's AnchorMatrix rows are a Types::HBUINT, MarkMark's a HBUINT16).
    private static void MarkBase(VarIndicesContext c, byte[] t, int sub, Ty ty, bool markMark)
    {
        int L = ty.L;
        int markCoverage = ty.LOff(t, sub, 2), baseCoverage = ty.LOff(t, sub, 2 + L);
        uint classCount = R.U16(t, sub + 2 + (2 * L));
        int markArray = ty.LOff(t, sub, 4 + (2 * L)), baseArray = ty.LOff(t, sub, 4 + (3 * L));
        MarkArrayCollect(c, t, markArray, markCoverage, ty);
        Dictionary<uint, uint> klassMapping = GposSubset.MarkclassClosureAndRemapIndexes(t, markCoverage, markArray, c.GlyphSet, ty);
        int rowW = markMark ? 2 : ty.W;
        int rows = baseArray <= 0 ? 0 : (int)LT.Value(t, baseArray, rowW);
        List<uint> baseIndexes = AnchorIndexes(t, baseCoverage, rows, classCount, c.GlyphSet, klassMapping);
        AnchorMatrixCollect(c, t, baseArray, baseIndexes, rowW, ty.W);
    }

    private static void MarkLig(VarIndicesContext c, byte[] t, int sub, Ty ty)
    {
        int L = ty.L, W = ty.W;
        int markCoverage = ty.LOff(t, sub, 2), ligCoverage = ty.LOff(t, sub, 2 + L);
        uint classCount = R.U16(t, sub + 2 + (2 * L));
        int markArray = ty.LOff(t, sub, 4 + (2 * L)), ligArray = ty.LOff(t, sub, 4 + (3 * L));
        MarkArrayCollect(c, t, markArray, markCoverage, ty);
        Dictionary<uint, uint> klassMapping = GposSubset.MarkclassClosureAndRemapIndexes(t, markCoverage, markArray, c.GlyphSet, ty);
        int count = ligArray <= 0 ? 0 : (int)ty.V(t, ligArray);
        foreach ((uint g, int i) in ZipCoverage(t, ligCoverage, count))
        {
            if (!c.GlyphSet.Has(g)) continue;
            int matrix = ty.Off(t, ligArray, W + (i * W));
            if (matrix == 0) continue;
            int rows = R.U16(t, matrix);
            List<uint> indexes = [];
            for (uint row = 0; row < rows; row++)
                for (uint col = 0; col < classCount; col++)
                    if (klassMapping.ContainsKey(col)) indexes.Add((row * classCount) + col);
            AnchorMatrixCollect(c, t, matrix, indexes, 2, W);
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
