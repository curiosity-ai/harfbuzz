// Port of collect_feature_substitutes_with_variations (FeatureVariations, FeatureVariationRecord,
// ConditionSet::keep_with_variations, Condition*::keep_with_variations / evaluate,
// FeatureTableSubstitution(Record)) in hb-ot-layout-common.hh.
using HarfBuzz.OT;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

/// <summary><c>hb_collect_feature_substitutes_with_var_context_t</c>.</summary>
internal sealed class FeatureSubstitutesContext
{
    public required Dictionary<uint, uint> AxesIndexTagMap;
    public required Dictionary<uint, AxisRange> AxesLocation;
    public required Dictionary<uint, Set> RecordCondIdxMap;
    public required Dictionary<uint, int> FeatureSubstitutesMap;
    public required Set CatchAllRecordFeatureIdxes;
    public required Set FeatureIndices;
    public bool Apply;
    public bool VariationApplied;
    public bool Universal;
    public uint CurRecordIdx;
    public readonly HashSet<string> ConditionsetMap = [];
    public required byte[] Gdef;
    public required int VarStore;
    public required int[] Coords;
    public required bool AllAxesPinned;
    public long ConditionBudget = 1L << 20;
}

internal static class FeatureVariationsCollect
{
    private enum CondFlag
    {
        KeepCondWithVar = 1,
        KeepRecordWithVar,
        DropCondWithVar,
        DropRecordWithVar,
    }

    private const int MaxNesting = 64; // HB_MAX_NESTING_LEVEL

    /// <summary><c>FeatureVariations::collect_feature_substitutes_with_variations</c>.</summary>
    public static void Collect(FeatureSubstitutesContext c, byte[] t, int fv)
    {
        int count = FeatureVariationsSubset.RecordCount(t, fv);
        for (int i = 0; i < count; i++)
        {
            c.CurRecordIdx = (uint)i;
            // FeatureVariationRecord::collect_feature_substitutes_with_variations
            KeepWithVariations(c, t, FeatureVariationsSubset.Conditions(t, fv, i));
            if (c.Apply && !c.VariationApplied)
            {
                foreach ((uint fi, int f) in FeatureVariationsSubset.SubstitutionRecords(t, FeatureVariationsSubset.Substitutions(t, fv, i)))
                {
                    if (!c.FeatureIndices.Has(fi)) continue;
                    c.FeatureSubstitutesMap[fi] = f;
                    c.CatchAllRecordFeatureIdxes.Add(fi);
                }
                c.VariationApplied = true;
            }
            if (c.Universal) break;
        }
        if (c.Universal || c.RecordCondIdxMap.Count == 0) c.CatchAllRecordFeatureIdxes.Clear();
    }

    /// <summary><c>ConditionSet::keep_with_variations</c>.</summary>
    private static void KeepWithVariations(FeatureSubstitutesContext c, byte[] t, int cs)
    {
        SortedDictionary<uint, uint> conditionMap = [];
        Set condSet = new();
        c.Apply = true;
        bool shouldKeep = false, canDeduplicate = true;
        int numKeptCond = 0;
        int n = U16(t, cs, 0);
        for (int i = 0; i < n; i++)
        {
            int cond = Off32(t, cs, 2 + (i * 4));
            canDeduplicate &= U16(t, cond, 0) <= 1;
            CondFlag ret = ConditionKeep(c, t, cond, conditionMap, MaxNesting);
            if (ret == CondFlag.DropRecordWithVar)
            {
                c.Apply = false;
                return;
            }
            if (ret == CondFlag.KeepCondWithVar)
            {
                shouldKeep = true;
                condSet.Add((uint)i);
                numKeptCond++;
            }
            if (ret == CondFlag.KeepRecordWithVar) shouldKeep = true;
        }
        c.Universal = numKeptCond == 0;
        if (!shouldKeep && c.AllAxesPinned) return;
        string key = string.Join(";", conditionMap.Select(kv => kv.Key + ":" + kv.Value));
        if (canDeduplicate && c.ConditionsetMap.Contains(key)) return;
        if (canDeduplicate) c.ConditionsetMap.Add(key);
        c.RecordCondIdxMap[c.CurRecordIdx] = condSet;
    }

    /// <summary><c>Condition::keep_with_variations</c>.</summary>
    private static CondFlag ConditionKeep(FeatureSubstitutesContext c, byte[] t, int cond, SortedDictionary<uint, uint> conditionMap, int depth)
    {
        if (depth == 0)
        {
            c.Apply = false;
            return CondFlag.DropRecordWithVar;
        }
        int format = U16(t, cond, 0);
        switch (format)
        {
            case 0: return CondFlag.KeepRecordWithVar;
            case 1: return AxisRangeKeep(c, t, cond, conditionMap);
            case 2: case 3: case 4: case 5: break;
            default:
                c.Apply = false;
                return CondFlag.DropRecordWithVar;
        }
        bool applies = Evaluate(c, t, cond, MaxNesting);
        c.Apply &= applies;
        if (c.AllAxesPinned) return applies ? CondFlag.DropCondWithVar : CondFlag.DropRecordWithVar;
        if (format == 2)
        {
            uint varIdx = R.U32(t, cond + 4);
            return varIdx == 0xFFFFFFFF || c.VarStore == 0 || !Var.LayoutVarIndices.HasDeltaSet(c.Gdef, c.VarStore, varIdx)
                ? (applies ? CondFlag.KeepRecordWithVar : CondFlag.DropRecordWithVar)
                : CondFlag.KeepCondWithVar;
        }

        CondFlag ClassifyChild(int child)
        {
            bool saved = c.Apply;
            c.Apply = true;
            CondFlag r = ConditionKeep(c, t, child, conditionMap, depth - 1);
            c.Apply = saved;
            return r;
        }

        if (format == 5)
        {
            CondFlag result = ClassifyChild(Off24(t, cond, 2));
            return result == CondFlag.DropRecordWithVar ? CondFlag.KeepRecordWithVar :
                   result == CondFlag.KeepCondWithVar ? CondFlag.KeepCondWithVar : CondFlag.DropRecordWithVar;
        }
        bool isAnd = format == 3, variable = false;
        int count = t[cond + 2];
        for (int i = 0; i < count; i++)
        {
            CondFlag result = ClassifyChild(Off24(t, cond, 3 + (i * 3)));
            if (isAnd && result == CondFlag.DropRecordWithVar) return CondFlag.DropRecordWithVar;
            if (!isAnd && (result == CondFlag.DropCondWithVar || result == CondFlag.KeepRecordWithVar)) return CondFlag.KeepRecordWithVar;
            variable |= result == CondFlag.KeepCondWithVar;
        }
        return variable ? CondFlag.KeepCondWithVar : isAnd ? CondFlag.KeepRecordWithVar : CondFlag.DropRecordWithVar;
    }

    private static int Off24(byte[] t, int b, int at)
    {
        if (b <= 0) return 0;
        uint o = R.U24(t, b + at);
        return o == 0 ? 0 : b + (int)o;
    }

    /// <summary><c>ConditionAxisRange::keep_with_variations</c>.</summary>
    private static CondFlag AxisRangeKeep(FeatureSubstitutesContext c, byte[] t, int cond, SortedDictionary<uint, uint> conditionMap)
    {
        uint axisIndex = R.U16(t, cond + 2);
        if (!c.AxesIndexTagMap.TryGetValue(axisIndex, out uint axisTag)) return CondFlag.DropRecordWithVar;
        AxisRange axisRange = new(-1, 0, 1);
        bool axisSetByUser = false;
        if (c.AxesLocation.TryGetValue(axisTag, out AxisRange limit))
        {
            axisRange = limit;
            axisSetByUser = true;
        }
        float filterMin = R.I16(t, cond + 4) / 16384f, filterMax = R.I16(t, cond + 6) / 16384f;
        if (axisRange.Middle < filterMin || axisRange.Middle > filterMax) c.Apply = false;
        if (axisRange.Minimum > filterMax || axisRange.Maximum < filterMin || filterMin > filterMax) return CondFlag.DropRecordWithVar;
        if (axisSetByUser && axisRange.IsPoint) return CondFlag.DropCondWithVar;
        if (filterMax != axisRange.Maximum || filterMin != axisRange.Minimum)
        {
            uint intMax = R.U16(t, cond + 6), intMin = R.U16(t, cond + 4);
            conditionMap[axisIndex] = (intMax << 16) + intMin;
            return CondFlag.KeepCondWithVar;
        }
        return CondFlag.KeepRecordWithVar;
    }

    /// <summary><c>Condition::evaluate</c> with an <c>ItemVarStoreInstancer</c> over GDEF's store.</summary>
    private static bool Evaluate(FeatureSubstitutesContext c, byte[] t, int cond, int depth)
    {
        if (--c.ConditionBudget < 0 || depth == 0) return false;
        switch (U16(t, cond, 0))
        {
            case 0: return true;
            case 1:
            {
                uint axisIndex = R.U16(t, cond + 2);
                int coord = axisIndex < (uint)c.Coords.Length ? c.Coords[axisIndex] : 0;
                return R.I16(t, cond + 4) <= coord && coord <= R.I16(t, cond + 6);
            }
            case 2:
            {
                double value = R.I16(t, cond + 2);
                uint varIdx = R.U32(t, cond + 4);
                // ItemVarStoreInstancer::get_condition_delta: double, and none at all-zero coordinates.
                if (c.VarStore != 0 && varIdx != 0xFFFFFFFF && c.Coords.AsSpan().ContainsAnyExcept(0))
                    value += HarfBuzz.OT.Var.ItemVariationStore.GetDeltaDouble(c.Gdef, c.VarStore, varIdx, c.Coords);
                return value > 0;
            }
            case 3:
            case 4:
            {
                bool isAnd = U16(t, cond, 0) == 3;
                int count = t[cond + 2];
                for (int i = 0; i < count; i++)
                {
                    bool r = Evaluate(c, t, Off24(t, cond, 3 + (i * 3)), depth - 1);
                    if (isAnd && !r) return false;
                    if (!isAnd && r) return true;
                }
                return isAnd;
            }
            case 5: return !Evaluate(c, t, Off24(t, cond, 2), depth - 1);
            default: return false;
        }
    }
}
