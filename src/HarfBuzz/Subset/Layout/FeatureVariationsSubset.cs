// Port of the subset() parts of FeatureVariations, FeatureVariationRecord, ConditionSet,
// ConditionAxisRange, FeatureTableSubstitution(Record) in hb-ot-layout-common.hh.
using HarfBuzz.OT;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

internal static class FeatureVariationsSubset
{
    public static int RecordCount(ReadOnlySpan<byte> t, int fv) => fv == 0 ? 0 : (int)Math.Min(R.U32(t, fv + 4), 0xFFFF);

    public static int Conditions(ReadOnlySpan<byte> t, int fv, int i) => Off32(t, fv, 8 + (i * 8));

    public static int Substitutions(ReadOnlySpan<byte> t, int fv, int i) => Off32(t, fv, 8 + (i * 8) + 4);

    /// <summary>The FeatureTableSubstitution records: (featureIndex, absolute feature offset).</summary>
    public static IEnumerable<(uint FeatureIndex, int Feature)> SubstitutionRecords(byte[] t, int fts)
    {
        if (fts == 0) yield break;
        int n = R.U16(t, fts + 4);
        for (int i = 0; i < n; i++)
        {
            int rec = fts + 6 + (i * 6);
            yield return (R.U16(t, rec), Off32(t, fts, rec + 2 - fts));
        }
    }

    /// <summary><c>FeatureVariations::closure_features</c> (substitution records only).</summary>
    public static void ClosureFeatures(byte[] t, int fv, Dictionary<uint, uint> lookupIndexes, Dictionary<uint, Set>? recordFilter, Set featureIndexes)
    {
        int n = RecordCount(t, fv);
        for (int i = 0; i < n; i++)
        {
            if (recordFilter is not null && !recordFilter.ContainsKey((uint)i)) continue;
            foreach ((uint fi, int f) in SubstitutionRecords(t, Substitutions(t, fv, i)))
                if (FeatureIntersectsLookupIndexes(t, f, lookupIndexes)) featureIndexes.Add(fi);
        }
        // LookupVariationRecord::closure_features: a FeatureLookupsTable with a retained lookup.
        int lv = LookupVariationRecords(t, fv);
        if (lv == 0) return;
        uint count = R.U32(t, lv);
        for (uint i = 0; i < count; i++)
        {
            int rec = lv + 4 + ((int)i * 6);
            int flt = Off32(t, fv, rec + 2 - fv);
            if (flt == 0) continue;
            uint records = R.U32(t, flt + 6);
            bool intersects = false;
            for (uint j = 0; j < records && !intersects; j++)
            {
                int list = Off32(t, flt, 10 + ((int)j * 8) + 4);
                if (list == 0) continue;
                int ln = R.U16(t, list);
                for (int k = 0; k < ln && !intersects; k++) intersects = lookupIndexes.ContainsKey(R.U16(t, list + 2 + (k * 2)));
            }
            if (intersects) featureIndexes.Add(R.U16(t, rec));
        }
    }

    public static bool FeatureIntersectsLookupIndexes(ReadOnlySpan<byte> t, int f, Dictionary<uint, uint> lookupIndexes)
    {
        int n = U16(t, f, 2);
        for (int i = 0; i < n; i++)
            if (lookupIndexes.ContainsKey(R.U16(t, f + 4 + (i * 2)))) return true;
        return false;
    }

    /// <summary><c>FeatureVariations::collect_feature_indices</c>.</summary>
    public static void CollectFeatureIndices(byte[] t, int fv, Set output)
    {
        int n = RecordCount(t, fv);
        for (int i = 0; i < n; i++)
            foreach ((uint fi, _) in SubstitutionRecords(t, Substitutions(t, fv, i))) output.Add(fi);
    }

    /// <summary>Start of the FeatureVariations 1.1 LookupVariationRecord array (Array32Of), or 0.</summary>
    public static int LookupVariationRecords(ReadOnlySpan<byte> t, int fv)
    {
        if (fv == 0 || R.U32(t, fv) < 0x00010001u) return 0;
        return fv + 8 + ((int)R.U32(t, fv + 4) * 8);
    }

    /// <summary><c>FeatureVariations::collect_lookup_variation_feature_indices</c>.</summary>
    public static void CollectLookupVariationFeatureIndices(byte[] t, int fv, Set output)
    {
        int lv = LookupVariationRecords(t, fv);
        if (lv == 0) return;
        uint n = R.U32(t, lv);
        for (uint i = 0; i < n && lv + 4 + ((long)(i + 1) * 6) <= t.Length; i++) output.Add(R.U16(t, lv + 4 + ((int)i * 6)));
    }

    /// <summary><c>FeatureVariations::subset</c>.</summary>
    public static bool Subset(SubsetContext c, LayoutContext l, byte[] t, int fv)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(8);
        if (outp < 0) return false;
        uint version = R.U32(t, fv);
        s.PutU32(outp, version);
        int n = RecordCount(t, fv);
        int keepUpTo = -1;
        for (int i = n - 1; i >= 0; i--)
        {
            bool intersects = false;
            foreach ((uint fi, _) in SubstitutionRecords(t, Substitutions(t, fv, i)))
                if (l.FeatureMapWDuplicates.ContainsKey(fi)) { intersects = true; break; }
            if (intersects)
            {
                keepUpTo = i;
                break;
            }
        }
        uint len = 0;
        for (int i = 0; i <= keepUpTo; i++)
        {
            if (l.FeatureRecordCondIdxMap is not null && !l.FeatureRecordCondIdxMap.ContainsKey((uint)i)) continue;
            l.CurFeatureVarRecordIdx = (uint)i;
            Serializer.Snapshot snap = s.TakeSnapshot();
            if (!RecordSubset(c, l, t, fv, i, false)) s.Revert(snap);
            else
            {
                len++;
                s.PutU32(outp + 4, len);
            }
        }
        if (len > 0 && !l.CatchAllRecordFeatureIdxes.IsEmpty)
        {
            Serializer.Snapshot snap = s.TakeSnapshot();
            if (!RecordSubset(c, l, t, fv, 0, true)) s.Revert(snap);
            else
            {
                len++;
                s.PutU32(outp + 4, len);
            }
        }
        bool lookupRecords = false;
        if ((version & 0xFFFF) >= 1) lookupRecords = LayoutConditions.SubsetLookupVariationRecords(c, l, t, fv);
        return len > 0 || lookupRecords;
    }

    private static bool RecordSubset(SubsetContext c, LayoutContext l, byte[] t, int fv, int i, bool insertCatchAll)
    {
        Serializer s = c.Serializer;
        int outp = s.Embed(R.Slice(t, fv + 8 + (i * 8), 8));
        if (outp < 0) return false;
        Set? retained = null;
        if (l.FeatureRecordCondIdxMap is not null) l.FeatureRecordCondIdxMap.TryGetValue(l.CurFeatureVarRecordIdx, out retained);
        if (!insertCatchAll && retained is not null && retained.IsEmpty) s.PutU32(outp, 0);
        else SerializeSubset(s, outp, 4, Conditions(t, fv, i), o => ConditionSetSubset(c, l, t, o, insertCatchAll));
        SerializeSubset(s, outp + 4, 4, Substitutions(t, fv, i), o => SubstitutionSubset(c, l, t, o, insertCatchAll));
        return true;
    }

    private static bool ConditionSetSubset(SubsetContext c, LayoutContext l, byte[] t, int cs, bool insertCatchAll)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        if (insertCatchAll) return true;
        Set? retained = null;
        if (l.FeatureRecordCondIdxMap is not null) l.FeatureRecordCondIdxMap.TryGetValue(l.CurFeatureVarRecordIdx, out retained);
        int n = R.U16(t, cs);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (retained is not null && !retained.Contains((uint)i)) continue;
            int cond = Off32(t, cs, 2 + (i * 4));
            int format = U16(t, cond, 0);
            if (format == 1)
            {
                Serializer.Snapshot snap = s.TakeSnapshot();
                len++;
                if (!s.ExtendSize(outp, 2 + (len * 4L))) return false;
                s.PutU16(outp, len);
                int o = outp + 2 + (int)((len - 1) * 4);
                if (!SerializeSubset(s, o, 4, cond, x => ConditionAxisRangeSubset(c, t, x)))
                {
                    len--;
                    s.PutU16(outp, len);
                    s.Revert(snap);
                }
                continue;
            }
            len++;
            if (!s.ExtendSize(outp, 2 + (len * 4L))) return false;
            s.PutU16(outp, len);
            int offsetPos = outp + 2 + (int)((len - 1) * 4);
            s.Push();
            LayoutConditions.Result result = LayoutConditions.SubsetLookupCondition(c, t, l.TableTag == OtTags.Gpos, cond, 64, true);
            // A false condition must not become a null (true) ConditionSet.
            if (result == LayoutConditions.Result.False)
                result = LayoutConditions.SerializeConstant(s, false) ? LayoutConditions.Result.Keep : LayoutConditions.Result.Error;
            if (result == LayoutConditions.Result.Error)
            {
                s.PopDiscard();
                s.CheckSuccess(false);
                return false;
            }
            s.AddLink(offsetPos, 4, s.PopPack());
        }
        return len > 0;
    }

    private static bool ConditionAxisRangeSubset(SubsetContext c, byte[] t, int cond)
    {
        Serializer s = c.Serializer;
        int outp = s.Embed(R.Slice(t, cond, 8));
        if (outp < 0) return false;
        SubsetPlan plan = c.Plan;
        if (plan.AxesIndexMap.Count == 0) return true;
        uint axisIndex = R.U16(t, cond + 2);
        if (!plan.AxesOldIndexTagMap.TryGetValue(axisIndex, out uint axisTag) || !plan.AxesIndexMap.TryGetValue(axisIndex, out uint newIndex))
            return false;
        AxisRange axisLimit = plan.AxesLocation.TryGetValue(axisTag, out AxisRange lim) ? lim : new AxisRange(-1, 0, 1);
        (double neg, double pos) dist = plan.AxesTripleDistances.TryGetValue(axisTag, out var d) ? d : (1.0, 1.0);
        float nmin = (float)Instancer.Solver.RenormalizeValue(R.I16(t, cond + 4) / 16384.0, axisLimit, dist, false);
        float nmax = (float)Instancer.Solver.RenormalizeValue(R.I16(t, cond + 6) / 16384.0, axisLimit, dist, false);
        s.PutI16(outp + 4, (int)HbMath.RoundF(nmin * 16384.0f));
        s.PutI16(outp + 6, (int)HbMath.RoundF(nmax * 16384.0f));
        return s.CheckAssignU16(outp + 2, newIndex, SerializeError.IntOverflow);
    }

    private static bool SubstitutionSubset(SubsetContext c, LayoutContext l, byte[] t, int fts, bool insertCatchAll)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        s.PutU32(outp, R.U32(t, fts));
        uint len = 0;
        if (insertCatchAll)
        {
            foreach (uint featureIndex in l.CatchAllRecordFeatureIdxes)
            {
                if (!l.FeatureIdxTagMap.TryGetValue(featureIndex, out var p)) return false;
                len++;
                if (!s.ExtendSize(outp + 4, 2 + (len * 6L))) return false;
                s.PutU16(outp + 4, len);
                int o = outp + 6 + (int)((len - 1) * 6);
                if (!l.FeatureMapWDuplicates.TryGetValue(featureIndex, out uint nfi)) return false;
                if (!s.CheckAssignU16(o, nfi, SerializeError.IntOverflow)) return false;
                s.Push();
                bool ret = LayoutSubset.FeatureSubset(c, l, t, p.Feature, p.Tag, true);
                if (ret) s.AddLink32(o + 2, s.PopPack());
                else
                {
                    s.PopDiscard();
                    return false;
                }
            }
            return true;
        }
        int n = R.U16(t, fts + 4);
        for (int i = 0; i < n; i++)
        {
            int rec = fts + 6 + (i * 6);
            Serializer.Snapshot snap = s.TakeSnapshot();
            uint fi = R.U16(t, rec);
            bool ok = false;
            if (l.FeatureMapWDuplicates.TryGetValue(fi, out uint nfi))
            {
                int o = s.Embed(R.Slice(t, rec, 6));
                if (o >= 0)
                {
                    s.PutU16(o, nfi);
                    if (l.FeatureIdxTagMap.TryGetValue(fi, out var orig))
                        ok = SerializeSubset(s, o + 2, 4, Off32(t, fts, rec + 2 - fts), x => LayoutSubset.FeatureSubset(c, l, t, x, orig.Tag, true));
                }
            }
            if (!ok) s.Revert(snap);
            else
            {
                len++;
                s.PutU16(outp + 4, len);
            }
        }
        return len > 0;
    }
}
