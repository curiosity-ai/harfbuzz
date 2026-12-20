// Port of the layout condition machinery of hb-ot-layout-common.hh used by the subsetter:
// Condition::collect_var_indices with condition values, FeatureVariations / ConditionSet / FeatureLookupsTable
// collect_variation_indices, Condition::subset_lookup_condition (lookup_condition_subset_result_t),
// LookupVariationRecord / FeatureLookupsTable / LookupConditionRecord / LookupIndexList subset, and
// hb_subset_plan_t::layout_variation_delta.
using HarfBuzz.OT;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

internal static class LayoutConditions
{
    private const int MaxNestingLevel = 64;

    /// <summary><c>lookup_condition_subset_result_t</c>.</summary>
    public enum Result
    {
        Error,
        False,
        True,
        Keep,
    }

    /// <summary>The key of a ConditionValue in <c>layout_condition_values</c>: its table and offset there.</summary>
    public static long ConditionKey(bool gpos, int offset) => ((gpos ? 1L : 0L) << 32) | (uint)offset;

    /// <summary>
    /// <c>Condition::collect_var_indices</c>: the varIdx of every ConditionValue, recorded with its default in
    /// <paramref name="values"/> when given; <paramref name="c"/> 0 is the Null condition.
    /// </summary>
    public static bool CollectVarIndices(ReadOnlySpan<byte> t, int c, Set varIndices, int depth,
        Dictionary<long, (uint VarIdx, int Default)>? values, bool gpos)
    {
        if (depth == 0) return false;
        int format = c == 0 ? 0 : R.U16(t, c);
        switch (format)
        {
            case 0:
            case 1:
                return true;
            case 2:
            {
                uint varIdx = R.U32(t, c + 4);
                if (varIdx != NoVariationsIndex)
                {
                    varIndices.Add(varIdx);
                    if (values is not null) values[ConditionKey(gpos, c)] = (varIdx, R.I16(t, c + 2));
                }
                return true;
            }
            case 3:
            case 4:
            {
                int n = R.U8(t, c + 2);
                for (int i = 0; i < n; i++)
                {
                    int o = (int)R.U24(t, c + 3 + (i * 3));
                    if (!CollectVarIndices(t, o == 0 ? 0 : c + o, varIndices, depth - 1, values, gpos)) return false;
                }
                return true;
            }
            case 5:
            {
                int o = (int)R.U24(t, c + 2);
                return CollectVarIndices(t, o == 0 ? 0 : c + o, varIndices, depth - 1, values, gpos);
            }
            default:
                return false;
        }
    }

    /// <summary><c>FeatureVariations::collect_variation_indices</c> (FeatureVariationRecords and LookupVariationRecords).</summary>
    public static void CollectFeatureVariationIndices(ReadOnlySpan<byte> t, int fv, Set varIndices,
        Dictionary<long, (uint VarIdx, int Default)>? values, bool gpos)
    {
        if (fv == 0) return;
        int n = FeatureVariationsSubset.RecordCount(t, fv);
        for (int i = 0; i < n; i++)
        {
            int cs = FeatureVariationsSubset.Conditions(t, fv, i);
            if (cs == 0) continue;
            int m = R.U16(t, cs);
            for (int k = 0; k < m; k++)
            {
                int cond = Off32(t, cs, 2 + (k * 4));
                CollectVarIndices(t, cond, varIndices, MaxNestingLevel, values, gpos);
            }
        }
        int lv = FeatureVariationsSubset.LookupVariationRecords(t, fv);
        if (lv == 0) return;
        uint count = R.U32(t, lv);
        for (uint i = 0; i < count; i++)
        {
            int flt = Off32(t, fv, lv + 4 + ((int)i * 6) + 2 - fv);
            if (flt == 0) continue;
            uint records = R.U32(t, flt + 6);
            for (uint j = 0; j < records; j++)
            {
                int cond = Off32(t, flt, 10 + ((int)j * 8));
                CollectVarIndices(t, cond, varIndices, MaxNestingLevel, values, gpos);
            }
        }
    }

    /// <summary><c>ItemVariationStore::get_delta&lt;double&gt;</c>: float region scalars, double accumulation.</summary>
    public static double GetDeltaDouble(ReadOnlySpan<byte> t, int store, uint varIdx, ReadOnlySpan<int> coords)
    {
        uint outer = varIdx >> 16, inner = varIdx & 0xFFFF;
        if (store <= 0 || R.U16(t, store) != 1) return 0;
        int regionList = (int)R.U32(t, store + 2);
        if (outer >= R.U16(t, store + 6)) return 0;
        int data = (int)R.U32(t, store + 8 + ((int)outer * 4));
        if (data == 0) return 0;
        data += store;
        int itemCount = R.U16(t, data);
        int wordDeltaCount = R.U16(t, data + 2);
        int regionIndexCount = R.U16(t, data + 4);
        if (inner >= itemCount) return 0;
        bool isLong = (wordDeltaCount & 0x8000) != 0;
        int wordCount = wordDeltaCount & 0x7FFF;
        int rowSize = (wordCount + regionIndexCount) * (isLong ? 2 : 1);
        int p = data + 6 + (regionIndexCount * 2) + ((int)inner * rowSize);
        int scount = isLong ? regionIndexCount : wordCount;
        int lcount = isLong ? wordCount : 0;
        int rl = regionList > 0 ? store + regionList : 0;
        double delta = 0;
        int i = 0;
        for (; i < lcount; i++, p += 4)
        {
            float s = OT.Var.ItemVariationStore.EvaluateRegion(t, rl, R.U16(t, data + 6 + (i * 2)), coords);
            if (s != 0) delta += (double)s * R.I32(t, p);
        }
        for (; i < scount; i++, p += 2)
        {
            float s = OT.Var.ItemVariationStore.EvaluateRegion(t, rl, R.U16(t, data + 6 + (i * 2)), coords);
            if (s != 0) delta += (double)s * R.I16(t, p);
        }
        for (; i < regionIndexCount; i++, p++)
        {
            float s = OT.Var.ItemVariationStore.EvaluateRegion(t, rl, R.U16(t, data + 6 + (i * 2)), coords);
            if (s != 0) delta += (double)s * R.I8(t, p);
        }
        return delta;
    }

    /// <summary><c>hb_subset_plan_t::layout_variation_delta</c>: the GDEF store's delta at the instance.</summary>
    public static double LayoutVariationDelta(SubsetPlan plan, uint varIdx)
    {
        byte[] gdef = plan.Source.ReferenceTable(new Tag(OtTags.Gdef)).ToArray();
        int store = GdefSubset.Sanitize(gdef) ? GdefSubset.VarStore(gdef) : 0;
        return store == 0 ? 0 : GetDeltaDouble(gdef, store, varIdx, plan.NormalizedCoords);
    }

    /// <summary><c>Condition::serialize_constant</c>.</summary>
    public static bool SerializeConstant(Serializer s, bool value)
    {
        int o = s.AllocateSize(8);
        if (o < 0) return false;
        s.PutU16(o, 2);
        s.PutU16(o + 2, value ? 1u : 0u);
        s.PutU32(o + 4, NoVariationsIndex);
        return true;
    }

    /// <summary><c>Condition::subset_lookup_condition</c>.</summary>
    public static Result SubsetLookupCondition(SubsetContext c, byte[] t, bool gpos, int cond, int depth, bool materializeTrue)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        Result result = SubsetLookupConditionImpl(c, t, gpos, cond, depth);
        if (result == Result.Keep) return result;
        s.Revert(snap);
        if (result != Result.True || !materializeTrue) return result;
        return SerializeConstant(s, true) ? Result.Keep : Result.Error;
    }

    private static Result SubsetChildOffset(SubsetContext c, byte[] t, bool gpos, int outp, int child, int depth)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int o = s.AllocateSize(3);
        if (o < 0) return Result.Error;
        uint count = s.GetU8(outp + 2) + 1u;
        s.PutU8(outp + 2, count);
        s.Push();
        Result result = SubsetLookupCondition(c, t, gpos, child, depth - 1, false);
        if (result == Result.Keep)
        {
            s.AddLink(o, 3, s.PopPack());
        }
        else
        {
            s.PopDiscard();
            s.PutU8(outp + 2, count - 1);
            s.Revert(snap);
        }
        return result;
    }

    private static Result SubsetLookupConditionImpl(SubsetContext c, byte[] t, bool gpos, int cond, int depth)
    {
        if (depth == 0) return Result.Error;
        Serializer s = c.Serializer;
        SubsetPlan plan = c.Plan;
        int format = cond == 0 ? 0 : R.U16(t, cond);
        switch (format)
        {
            case 0:
                return Result.True;
            case 1:
            {
                if (plan.UserAxesLocation.Count == 0) return s.Embed(t.AsSpan(cond, 8)) >= 0 ? Result.Keep : Result.Error;
                uint axisIndex = R.U16(t, cond + 2);
                if (!plan.AxesOldIndexTagMap.TryGetValue(axisIndex, out uint axisTag)) return Result.Error;
                AxisRange axisLimit = plan.AxesLocation.TryGetValue(axisTag, out AxisRange lim) ? lim : new AxisRange(-1f, 0f, 1f);
                float filterMin = R.I16(t, cond + 4) / 16384f, filterMax = R.I16(t, cond + 6) / 16384f;
                if (filterMin > filterMax) return Result.False;
                if (axisLimit.IsPoint)
                    return filterMin <= axisLimit.Middle && axisLimit.Middle <= filterMax ? Result.True : Result.False;
                if (axisLimit.Maximum < filterMin || filterMax < axisLimit.Minimum) return Result.False;
                if (filterMin <= axisLimit.Minimum && axisLimit.Maximum <= filterMax) return Result.True;
                if (!plan.AxesIndexMap.TryGetValue(axisIndex, out uint newIndex)) return Result.Error;
                int o = s.Embed(t.AsSpan(cond, 8));
                if (o < 0) return Result.Error;
                (double, double) dist = plan.AxesTripleDistances.TryGetValue(axisTag, out var d) ? d : (1.0, 1.0);
                float nmin = Instancer.Solver.RenormalizeValue(filterMin, axisLimit, dist, false);
                float nmax = Instancer.Solver.RenormalizeValue(filterMax, axisLimit, dist, false);
                s.PutI16(o + 4, (int)HbMath.RoundF(nmin * 16384f));
                s.PutI16(o + 6, (int)HbMath.RoundF(nmax * 16384f));
                return s.CheckAssignU16(o + 2, newIndex, SerializeError.IntOverflow) ? Result.Keep : Result.Error;
            }
            case 2:
            {
                int o = s.Embed(t.AsSpan(cond, 8));
                if (o < 0) return Result.Error;
                int defaultValue = R.I16(t, cond + 2);
                uint varIdx = R.U32(t, cond + 4);
                if (varIdx == NoVariationsIndex)
                    return plan.UserAxesLocation.Count == 0 ? Result.Keep : defaultValue > 0 ? Result.True : Result.False;
                if (plan.LayoutConditionIdxValueMap.TryGetValue(ConditionKey(gpos, cond), out (uint VarIdx, int Default) cv))
                {
                    s.PutI16(o + 2, cv.Default);
                    s.PutU32(o + 4, cv.VarIdx);
                    if (cv.VarIdx == NoVariationsIndex) return (short)cv.Default > 0 ? Result.True : Result.False;
                    return Result.Keep;
                }
                if (!plan.LayoutVariationIdxDeltaMap.TryGetValue(varIdx, out (uint NewIdx, int Delta) nd))
                    return plan.UserAxesLocation.Count == 0 ? Result.Keep : defaultValue > 0 ? Result.True : Result.False;
                if (plan.UserAxesLocation.Count != 0 && nd.NewIdx == NoVariationsIndex)
                {
                    // Conditions becoming constant depend on the unrounded sign, not the rounded delta.
                    double value = defaultValue + LayoutVariationDelta(plan, varIdx);
                    return value > 0 ? Result.True : Result.False;
                }
                if (!s.CheckAssignI16(o + 2, defaultValue + (long)nd.Delta, SerializeError.IntOverflow)) return Result.Error;
                s.PutU32(o + 4, nd.NewIdx);
                return Result.Keep;
            }
            case 3:
            case 4:
            {
                int outp = s.AllocateSize(3);
                if (outp < 0) return Result.Error;
                s.PutU16(outp, (uint)format);
                int n = R.U8(t, cond + 2);
                for (int i = 0; i < n; i++)
                {
                    int co = (int)R.U24(t, cond + 3 + (i * 3));
                    Result r = SubsetChildOffset(c, t, gpos, outp, co == 0 ? 0 : cond + co, depth);
                    if (r == Result.Error || r == (format == 3 ? Result.False : Result.True)) return r;
                }
                bool any = s.GetU8(outp + 2) != 0;
                return any ? Result.Keep : format == 3 ? Result.True : Result.False;
            }
            case 5:
            {
                int o = s.Embed(t.AsSpan(cond, 5));
                if (o < 0) return Result.Error;
                s.PutU24(o + 2, 0);
                int co = (int)R.U24(t, cond + 2);
                s.Push();
                Result r = SubsetLookupCondition(c, t, gpos, co == 0 ? 0 : cond + co, depth - 1, false);
                if (r == Result.Keep)
                {
                    s.AddLink(o + 2, 3, s.PopPack());
                    return r;
                }
                s.PopDiscard();
                return r switch
                {
                    Result.True => Result.False,
                    Result.False => Result.True,
                    _ => r,
                };
            }
            default:
                return Result.False;
        }
    }

    /// <summary>The LookupVariationRecords of <c>FeatureVariations::subset</c>, appended to the current object.</summary>
    public static bool SubsetLookupVariationRecords(SubsetContext c, LayoutContext l, byte[] t, int fv)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        int lv = FeatureVariationsSubset.LookupVariationRecords(t, fv);
        uint count = lv == 0 ? 0 : R.U32(t, lv);
        uint len = 0;
        for (uint i = 0; i < count; i++)
        {
            int rec = lv + 4 + ((int)i * 6);
            Serializer.Snapshot snap = s.TakeSnapshot();
            if (LookupVariationRecordSubset(c, l, t, fv, rec))
            {
                len++;
                s.PutU32(outp, len);
            }
            else
            {
                s.Revert(snap);
            }
        }
        return len != 0;
    }

    private static bool LookupVariationRecordSubset(SubsetContext c, LayoutContext l, byte[] t, int fv, int rec)
    {
        Serializer s = c.Serializer;
        if (!l.FeatureMapWDuplicates.TryGetValue(R.U16(t, rec), out uint newFeatureIndex)) return false;
        int o = s.Embed(t.AsSpan(rec, 6));
        if (o < 0 || !s.CheckAssignU16(o, newFeatureIndex, SerializeError.IntOverflow)) return false;
        return SerializeSubset(s, o + 2, 4, Off32(t, fv, rec + 2 - fv), flt => FeatureLookupsTableSubset(c, l, t, flt));
    }

    /// <summary><c>FeatureLookupsTable::subset</c>.</summary>
    private static bool FeatureLookupsTableSubset(SubsetContext c, LayoutContext l, byte[] t, int flt)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(10);
        if (outp < 0) return false;
        t.AsSpan(flt, 6).CopyTo(s.Span(outp, 6));
        uint records = R.U32(t, flt + 6);
        uint len = 0;
        for (uint i = 0; i < records; i++)
        {
            int rec = flt + 10 + ((int)i * 8);
            Serializer.Snapshot snap = s.TakeSnapshot();
            if (LookupConditionRecordSubset(c, l, t, flt, rec))
            {
                len++;
                s.PutU32(outp + 6, len);
            }
            else
            {
                s.Revert(snap);
            }
        }
        return true;
    }

    /// <summary><c>LookupConditionRecord::subset</c>.</summary>
    private static bool LookupConditionRecordSubset(SubsetContext c, LayoutContext l, byte[] t, int flt, int rec)
    {
        Serializer s = c.Serializer;
        int o = s.Embed(t.AsSpan(rec, 8));
        if (o < 0) return false;
        s.PutU32(o, 0);
        s.Push();
        Result r = SubsetLookupCondition(c, t, l.TableTag == OtTags.Gpos, Off32(t, flt, rec - flt), MaxNestingLevel, true);
        if (r != Result.Keep)
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(o, 4, s.PopPack());
        return SerializeSubset(s, o + 4, 4, Off32(t, flt, rec + 4 - flt), list => LookupIndexListSubset(c, l, t, list));
    }

    /// <summary><c>LookupIndexList::subset</c>.</summary>
    private static bool LookupIndexListSubset(SubsetContext c, LayoutContext l, byte[] t, int list)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, list);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (!l.LookupIndexMap.TryGetValue(R.U16(t, list + 2 + (i * 2)), out uint mapped)) continue;
            if (!l.VisitLookupIndex()) break;
            if (s.WriteU16(mapped) < 0) return false;
            len++;
        }
        s.PutU16(outp, len);
        return len != 0;
    }
}
