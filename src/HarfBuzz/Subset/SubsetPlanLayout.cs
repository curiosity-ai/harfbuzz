// Port of hb-subset-plan-layout.cc (layout closure and feature/langsys pruning), GSUBGPOS::prune_features /
// prune_langsys / collect_name_ids (hb-ot-layout-gsubgpos.hh), Script::prune_langsys and LangSys::compare /
// collect_features (hb-ot-layout-common.hh), and the name id closure of hb-subset-plan.cc.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using HarfBuzz.Subset.Layout;

namespace HarfBuzz.Subset;

internal static class SubsetPlanLayout
{
    private const int MaxScripts = 500;
    private const int MaxLangsysFeatureCount = 50000;
    private static readonly uint s_pref = OtTags.T("pref"), s_size = OtTags.T("size"), s_ss = OtTags.T("ss\0\0"), s_cv = OtTags.T("cv\0\0");

    /// <summary><c>remap_indexes</c>: the members of <paramref name="indexes"/> numbered in order.</summary>
    public static void RemapIndexes(Set indexes, Dictionary<uint, uint> mapping)
    {
        uint i = 0;
        foreach (uint v in indexes) mapping[v] = i++;
    }

    /// <summary><c>remap_used_mark_sets</c>.</summary>
    public static void RemapUsedMarkSets(SubsetPlan plan)
    {
        // plan->source_table<GDEF> (): the sanitized table.
        ReadOnlySpan<byte> gdef = plan.Source.SanitizedTable(OtTags.Gdef);
        if (gdef.IsEmpty || R.U32(gdef, 0) == 0) return;
        int mgs = GdefSubset.MarkGlyphSetsDef(gdef);
        if (mgs == 0) return;
        Set used = new();
        GdefSubset.CollectUsedMarkSets(gdef, mgs, plan.GlyphsetGsubValue, used);
        RemapIndexes(used, plan.UsedMarkSetsMap);
    }

    /// <summary><c>layout_populate_gids_to_retain</c>.</summary>
    public static void PopulateGidsToRetain(SubsetPlan plan, Set dropTables)
    {
        if (!dropTables.Has(OtTags.Gsub))
        {
            ClosureGlyphsLookupsFeatures(plan, plan.Source.Ot.Gsub, true, plan.GlyphsetGsubValue, plan.GsubLookups, plan.GsubFeatures,
                plan.GsubFeaturesWDuplicates, plan.GsubLangsys, plan.GsubFeatureRecordCondIdxMap, plan.GsubFeatureSubstitutesMap,
                plan.GsubLookupVariations, plan.GsubOldFeatures, plan.GsubOldFeatureIdxTagMap);
        }
        if (!dropTables.Has(OtTags.Gpos))
        {
            ClosureGlyphsLookupsFeatures(plan, plan.Source.Ot.Gpos, false, plan.GlyphsetGsubValue, plan.GposLookups, plan.GposFeatures,
                plan.GposFeaturesWDuplicates, plan.GposLangsys, plan.GposFeatureRecordCondIdxMap, plan.GposFeatureSubstitutesMap,
                plan.GposLookupVariations, plan.GposOldFeatures, plan.GposOldFeatureIdxTagMap);
        }
    }

    /// <summary><c>_filter_tag_list</c>: drops tags not in <paramref name="filter"/> and duplicates; true if any was dropped.</summary>
    private static bool FilterTagList(List<uint> tags, Set filter)
    {
        List<uint> output = new(tags.Count);
        bool removed = false;
        Set visited = new();
        foreach (uint tag in tags)
        {
            if (tag == 0 || visited.Has(tag)) continue;
            if (!filter.Has(tag))
            {
                removed = true;
                continue;
            }
            visited.Add(tag);
            output.Add(tag);
        }
        tags.Clear();
        tags.AddRange(output);
        return removed;
    }

    private static void CollectLayoutIndices(SubsetPlan plan, GsubGpos g, Set lookupIndices, Set featureIndices,
        Dictionary<uint, int> featureSubstitutesMap, Set catchAllRecordFeatureIdxes,
        Dictionary<uint, (int Feature, uint Tag)> catchAllRecordIdxFeatureMap, Dictionary<uint, Set> lookupVariations)
    {
        List<uint> features = new(g.FeatureCount);
        for (int i = 0; i < g.FeatureCount; i++) features.Add(g.FeatureTag(i));
        bool retainAllFeatures = !FilterTagList(features, plan.LayoutFeatures);

        List<uint> scripts = new(g.ScriptCount);
        for (int i = 0; i < g.ScriptCount; i++) scripts.Add(g.ScriptTag(i));
        bool retainAllScripts = !FilterTagList(scripts, plan.LayoutScripts);

        LayoutClosure.CollectFeatures(g, retainAllScripts ? default : scripts.ToArray(), retainAllScripts, default, true,
            retainAllFeatures ? default : features.ToArray(), retainAllFeatures, featureIndices);

        if (plan.UserAxesLocation.Count != 0)
        {
            byte[] gdef = plan.Source.ReferenceSanitizedTable(OtTags.Gdef).ToArray();
            int gdefStore = gdef.Length != 0 ? GdefSubset.VarStore(gdef) : 0;
            FeatureSubstitutesContext fc = new()
            {
                AxesIndexTagMap = plan.AxesOldIndexTagMap,
                AxesLocation = plan.AxesLocation,
                RecordCondIdxMap = g.IsGsub ? plan.GsubFeatureRecordCondIdxMap : plan.GposFeatureRecordCondIdxMap,
                FeatureSubstitutesMap = featureSubstitutesMap,
                CatchAllRecordFeatureIdxes = catchAllRecordFeatureIdxes,
                FeatureIndices = featureIndices,
                Gdef = gdef,
                VarStore = gdefStore,
                Coords = plan.NormalizedCoords,
                AllAxesPinned = plan.AllAxesPinned,
            };
            FeatureVariationsCollect.Collect(fc, g.Table.ToArray(), g.FeatureVariations);
        }
        if (plan.AllAxesPinned) CollectInstancedLookupVariations(plan, g, featureIndices, lookupVariations);

        ReadOnlySpan<byte> t = g.Table;
        foreach (uint featureIndex in featureIndices)
        {
            if (lookupVariations.TryGetValue(featureIndex, out Set? lookups))
            {
                lookupIndices.Union(lookups);
                continue;
            }
            int f = featureSubstitutesMap.TryGetValue(featureIndex, out int sub) ? sub : g.FeatureOffset((int)featureIndex);
            LayoutClosure.AddFeatureLookups(t, f, lookupIndices);
        }

        foreach (uint featureIndex in catchAllRecordFeatureIdxes)
        {
            int f = g.FeatureOffset((int)featureIndex);
            LayoutClosure.AddFeatureLookups(t, f, lookupIndices);
            catchAllRecordIdxFeatureMap[featureIndex] = (f, g.FeatureTag((int)featureIndex));
        }

        if (!plan.AllAxesPinned)
        {
            Set? filter = null;
            if (plan.UserAxesLocation.Count != 0)
            {
                Dictionary<uint, Set> condMap = g.IsGsub ? plan.GsubFeatureRecordCondIdxMap : plan.GposFeatureRecordCondIdxMap;
                filter = new Set(condMap.Keys);
            }
            LayoutClosure.FeatureVariationCollectLookups(g, featureIndices, filter, lookupIndices);
        }
    }

    /// <summary>
    /// <c>_collect_instanced_lookup_variations</c>: at a full instance, the lookups each feature's first
    /// LookupVariationRecord gives (its conditions evaluated at the instance).
    /// </summary>
    private static void CollectInstancedLookupVariations(SubsetPlan plan, GsubGpos g, Set featureIndices, Dictionary<uint, Set> lookupVariations)
    {
        int fv = g.FeatureVariations;
        int lv = FeatureVariationsSubset.LookupVariationRecords(g.Table, fv);
        if (lv == 0) return;
        Gdef gdef = plan.Source.Ot.Gdef;
        uint variationsIndex = g.FindVariationsIndex(plan.NormalizedCoords, gdef);
        ReadOnlySpan<byte> t = g.Table;
        uint count = R.U32(t, lv);
        List<int> lookups = [];
        for (uint i = 0; i < count; i++)
        {
            uint featureIndex = R.U16(t, lv + 4 + ((int)i * 6));
            if (!featureIndices.Has(featureIndex) || lookupVariations.ContainsKey(featureIndex)) continue;
            Set set = new();
            if (g.GetLookupVariations((int)featureIndex, variationsIndex, plan.NormalizedCoords, gdef, lookups))
                foreach (int lookup in lookups) set.Add((uint)lookup);
            lookupVariations[featureIndex] = set;
        }
    }

    private static void ClosureGlyphsLookupsFeatures(SubsetPlan plan, GsubGpos g, bool gsub, Set gidsToRetain,
        Dictionary<uint, uint> lookups, Dictionary<uint, uint> features, Dictionary<uint, uint> featuresWDuplicates,
        Dictionary<uint, Set> langsysMap, Dictionary<uint, Set> featureRecordCondIdxMap, Dictionary<uint, int> featureSubstitutesMap,
        Dictionary<uint, Set> lookupVariations, Set catchAllRecordFeatureIdxes, Dictionary<uint, (int Feature, uint Tag)> catchAllRecordIdxFeatureMap)
    {
        Set lookupIndices = new(), featureIndices = new();
        CollectLayoutIndices(plan, g, lookupIndices, featureIndices, featureSubstitutesMap, catchAllRecordFeatureIdxes,
            catchAllRecordIdxFeatureMap, lookupVariations);

        if (gsub && (plan.Flags & SubsetFlags.NoLayoutClosure) == 0)
            LayoutClosure.LookupsSubstituteClosure(plan.Source, lookupIndices, gidsToRetain);
        LayoutClosure.ClosureLookups(g, gidsToRetain, lookupIndices);
        RemapIndexes(lookupIndices, lookups);

        PruneFeatures(g, lookups, plan.UserAxesLocation.Count == 0 ? null : featureRecordCondIdxMap, featureSubstitutesMap, featureIndices);
        Dictionary<uint, uint> duplicateFeatureMap = [];
        FindDuplicateFeatures(g, lookups, featureIndices, featureSubstitutesMap, plan.AllAxesPinned, duplicateFeatureMap);

        featureIndices.Clear();
        PruneLangsys(g, duplicateFeatureMap, plan.LayoutScripts, langsysMap, featureIndices);
        RemapFeatureIndices(featureIndices, duplicateFeatureMap, catchAllRecordIdxFeatureMap, features, featuresWDuplicates);

        // Populate alternate parameter tags after deduplication.
        if (FeatureVariationsSubset.RecordCount(g.Table, g.FeatureVariations) != 0)
        {
            foreach (uint i in featuresWDuplicates.Keys)
                catchAllRecordIdxFeatureMap[i] = (g.FeatureOffset((int)i), g.FeatureTag((int)i));
        }
    }

    private static bool FeatureIntersectsLookupIndexes(ReadOnlySpan<byte> t, int f, Dictionary<uint, uint> lookupIndexes)
    {
        if (f == 0) return false;
        int n = R.U16(t, f + 2);
        for (int i = 0; i < n; i++)
            if (lookupIndexes.ContainsKey(R.U16(t, f + 4 + (i * 2)))) return true;
        return false;
    }

    /// <summary><c>GSUBGPOS::prune_features</c>.</summary>
    private static void PruneFeatures(GsubGpos g, Dictionary<uint, uint> lookupIndices, Dictionary<uint, Set>? featureRecordCondIdxMap,
        Dictionary<uint, int> featureSubstitutesMap, Set featureIndices)
    {
        ReadOnlySpan<byte> t = g.Table;
        Set alternateFeatureIndices = new();
        FeatureVariationsSubset.ClosureFeatures(t.ToArray(), g.FeatureVariations, lookupIndices, featureRecordCondIdxMap, alternateFeatureIndices);

        foreach (uint i in featureIndices.ToArray())
        {
            uint tag = g.FeatureTag((int)i);
            // Never drop 'pref', even if empty: HarfBuzz picks the Khmer shaper by its presence.
            if (tag == s_pref) continue;
            int f = featureSubstitutesMap.TryGetValue(i, out int sub) ? sub : g.FeatureOffset((int)i);
            if (f != 0 && R.U16(t, f) != 0 && tag == s_size) continue;
            if (!FeatureIntersectsLookupIndexes(t, f, lookupIndices) && !alternateFeatureIndices.Has(i))
                featureIndices.Remove(i);
        }
    }

    private static int FeatureParams(ReadOnlySpan<byte> t, int f) => f == 0 || R.U16(t, f) == 0 ? 0 : f + R.U16(t, f);

    /// <summary><c>_features_have_equal_params</c>.</summary>
    private static bool FeaturesHaveEqualParams(ReadOnlySpan<byte> t, int a, int b, uint tag)
    {
        int ap = FeatureParams(t, a), bp = FeatureParams(t, b);
        if ((ap != 0) != (bp != 0)) return false;
        if (ap == 0) return true;
        int size;
        if (tag == s_size) size = 10;
        else if ((tag & 0xFFFF0000u) == s_ss) size = 4;
        else if ((tag & 0xFFFF0000u) == s_cv)
        {
            int asz = 14 + (3 * R.U16(t, ap + 12)), bsz = 14 + (3 * R.U16(t, bp + 12));
            if (asz != bsz) return false;
            size = asz;
        }
        else return true;
        return Bytes(t, ap, size).SequenceEqual(Bytes(t, bp, size));
    }

    private static ReadOnlySpan<byte> Bytes(ReadOnlySpan<byte> t, int o, int n)
    {
        // Out-of-range bytes read as Null (zeros); compare what is in range and pad.
        if (o + n <= t.Length) return t.Slice(o, n);
        byte[] b = new byte[n];
        if (o < t.Length) t[o..].CopyTo(b);
        return b;
    }

    private static List<uint> FilteredLookups(ReadOnlySpan<byte> t, int f, Dictionary<uint, uint> lookupIndices)
    {
        List<uint> r = [];
        if (f == 0) return r;
        int n = R.U16(t, f + 2);
        for (int i = 0; i < n; i++)
        {
            uint l = R.U16(t, f + 4 + (i * 2));
            if (lookupIndices.ContainsKey(l)) r.Add(l);
        }
        return r;
    }

    /// <summary><c>_GSUBGPOS_find_duplicate_features</c>.</summary>
    private static void FindDuplicateFeatures(GsubGpos g, Dictionary<uint, uint> lookupIndices, Set featureIndices,
        Dictionary<uint, int> featureSubstitutesMap, bool allAxesPinned, Dictionary<uint, uint> duplicateFeatureMap)
    {
        if (featureIndices.IsEmpty) return;
        ReadOnlySpan<byte> t = g.Table;
        Set variableFeatures = new();
        byte[] arr = t.ToArray();
        if (!allAxesPinned) FeatureVariationsSubset.CollectFeatureIndices(arr, g.FeatureVariations, variableFeatures);
        FeatureVariationsSubset.CollectLookupVariationFeatureIndices(arr, g.FeatureVariations, variableFeatures);

        Dictionary<uint, List<uint>> uniqueFeatures = [];
        foreach (uint i in featureIndices)
        {
            uint tag = g.FeatureTag((int)i);
            if (!uniqueFeatures.TryGetValue(tag, out List<uint>? same))
            {
                // hb_set_t: kept sorted.
                uniqueFeatures[tag] = [i];
                duplicateFeatureMap[i] = i;
                continue;
            }

            bool found = false;
            foreach (uint other in same)
            {
                if (variableFeatures.Has(i) || variableFeatures.Has(other)) continue;
                int f = featureSubstitutesMap.TryGetValue(i, out int fs) ? fs : g.FeatureOffset((int)i);
                int of = featureSubstitutesMap.TryGetValue(other, out int os) ? os : g.FeatureOffset((int)other);
                if (!FeaturesHaveEqualParams(t, f, of, tag)) continue;
                List<uint> a = FilteredLookups(t, f, lookupIndices), b = FilteredLookups(t, of, lookupIndices);
                if (!a.SequenceEqual(b)) continue;
                found = true;
                duplicateFeatureMap[i] = other;
                break;
            }
            if (!found)
            {
                same.Add(i); // feature indices ascend, so the list stays sorted.
                duplicateFeatureMap[i] = i;
            }
        }
    }

    /// <summary><c>remap_feature_indices</c>.</summary>
    private static void RemapFeatureIndices(Set featureIndices, Dictionary<uint, uint> duplicateFeatureMap,
        Dictionary<uint, (int Feature, uint Tag)> catchAllRecordIdxFeatureMap, Dictionary<uint, uint> mapping, Dictionary<uint, uint> mappingWDuplicates)
    {
        uint i = 0;
        foreach (uint f in featureIndices)
        {
            if (catchAllRecordIdxFeatureMap.ContainsKey(f))
            {
                mapping[f] = i;
                mappingWDuplicates[f] = i;
                i++;
                continue;
            }
            uint fIdx = duplicateFeatureMap.TryGetValue(f, out uint d) ? d : 0xFFFFFFFFu;
            if (mapping.TryGetValue(fIdx, out uint newIdx))
            {
                mappingWDuplicates[f] = newIdx;
            }
            else
            {
                mapping[f] = i;
                mappingWDuplicates[f] = i;
                i++;
            }
        }
    }

    private sealed class PruneLangsysContext(Dictionary<uint, Set> scriptLangsysMap, Dictionary<uint, uint> duplicateFeatureMap, Set newFeatureIndexes)
    {
        public readonly Dictionary<uint, Set> ScriptLangsysMap = scriptLangsysMap;
        public readonly Dictionary<uint, uint> DuplicateFeatureMap = duplicateFeatureMap;
        public readonly Set NewFeatureIndexes = newFeatureIndexes;
        private int _scriptCount, _langsysFeatureCount;

        public bool VisitScript() => _scriptCount++ < MaxScripts;

        public bool VisitLangsys(int featureCount)
        {
            _langsysFeatureCount += featureCount;
            return _langsysFeatureCount < MaxLangsysFeatureCount;
        }
    }

    /// <summary><c>GSUBGPOS::prune_langsys</c>.</summary>
    private static void PruneLangsys(GsubGpos g, Dictionary<uint, uint> duplicateFeatureMap, Set layoutScripts,
        Dictionary<uint, Set> scriptLangsysMap, Set newFeatureIndexes)
    {
        PruneLangsysContext c = new(scriptLangsysMap, duplicateFeatureMap, newFeatureIndexes);
        int count = g.ScriptCount;
        for (int scriptIndex = 0; scriptIndex < count; scriptIndex++)
        {
            if (!layoutScripts.Has(g.ScriptTag(scriptIndex))) continue;
            ScriptPruneLangsys(c, g, scriptIndex);
        }
    }

    private static void LangSysCollectFeatures(PruneLangsysContext c, ReadOnlySpan<byte> t, int l)
    {
        uint req = R.U16(t, l + 2);
        int n = R.U16(t, l + 4);
        bool hasReq = l != 0 && req != 0xFFFF;
        if (!hasReq && n == 0) return;
        if (hasReq && c.DuplicateFeatureMap.ContainsKey(req)) c.NewFeatureIndexes.Add(req);
        for (int i = 0; i < n; i++)
        {
            uint fi = R.U16(t, l + 6 + (i * 2));
            if (c.DuplicateFeatureMap.ContainsKey(fi)) c.NewFeatureIndexes.Add(fi);
        }
    }

    private static uint ReqFeatureIndex(ReadOnlySpan<byte> t, int l) => l == 0 ? 0xFFFFu : R.U16(t, l + 2);

    private static bool LangSysCompare(ReadOnlySpan<byte> t, int l, int o, List<uint> oFeatures, Dictionary<uint, uint> featureIndexMap)
    {
        if (ReqFeatureIndex(t, l) != ReqFeatureIndex(t, o)) return false;
        int n = l == 0 ? 0 : R.U16(t, l + 4);
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            if (!featureIndexMap.TryGetValue(R.U16(t, l + 6 + (i * 2)), out uint a)) continue;
            if (k >= oFeatures.Count || a != oFeatures[k]) return false;
            k++;
        }
        return k == oFeatures.Count;
    }

    /// <summary><c>Script::prune_langsys</c>.</summary>
    private static void ScriptPruneLangsys(PruneLangsysContext c, GsubGpos g, int scriptIndex)
    {
        ReadOnlySpan<byte> t = g.Table;
        int s = g.ScriptOffset(scriptIndex);
        bool hasDefault = s != 0 && R.U16(t, s) != 0;
        int langSysCount = s == 0 ? 0 : R.U16(t, s + 2);
        if (!hasDefault && langSysCount == 0) return;
        if (!c.VisitScript()) return;

        if (!c.ScriptLangsysMap.TryGetValue((uint)scriptIndex, out Set? set))
            c.ScriptLangsysMap[(uint)scriptIndex] = set = new Set();

        if (hasDefault)
        {
            int d = g.LangSysOffset(scriptIndex, GsubGpos.DefaultLanguageIndex);
            int dCount = d == 0 ? 0 : R.U16(t, d + 4);
            if (!c.VisitLangsys(dCount)) return;
            LangSysCollectFeatures(c, t, d);

            List<uint> dFeatures = [];
            for (int i = 0; i < dCount; i++)
                if (c.DuplicateFeatureMap.TryGetValue(R.U16(t, d + 6 + (i * 2)), out uint m)) dFeatures.Add(m);

            for (int i = 0; i < langSysCount; i++)
            {
                int l = g.LangSysOffset(scriptIndex, i);
                if (!c.VisitLangsys(l == 0 ? 0 : R.U16(t, l + 4))) break;
                if (LangSysCompare(t, l, d, dFeatures, c.DuplicateFeatureMap)) continue;
                LangSysCollectFeatures(c, t, l);
                set.Add((uint)i);
            }
        }
        else
        {
            for (int i = 0; i < langSysCount; i++)
            {
                int l = g.LangSysOffset(scriptIndex, i);
                if (!c.VisitLangsys(l == 0 ? 0 : R.U16(t, l + 4))) continue;
                LangSysCollectFeatures(c, t, l);
                set.Add((uint)i);
            }
        }
    }

    // ---- name id closure ----

    /// <summary><c>Feature::collect_name_ids</c> (FeatureParams by tag).</summary>
    internal static void FeatureCollectNameIds(ReadOnlySpan<byte> t, int f, uint tag, Set nameIds)
    {
        int p = FeatureParams(t, f);
        if (p == 0) return;
        if (tag == s_size)
        {
            nameIds.Add(R.U16(t, p + 4));
        }
        else if ((tag & 0xFFFF0000u) == s_ss)
        {
            nameIds.Add(R.U16(t, p + 2));
        }
        else if ((tag & 0xFFFF0000u) == s_cv)
        {
            uint label = R.U16(t, p + 2), tooltip = R.U16(t, p + 4), sample = R.U16(t, p + 6);
            uint numNamed = R.U16(t, p + 8), first = R.U16(t, p + 10);
            if (label != 0) nameIds.Add(label);
            if (tooltip != 0) nameIds.Add(tooltip);
            if (sample != 0) nameIds.Add(sample);
            if (first == 0 || numNamed == 0 || numNamed >= 0x7FFF) return;
            nameIds.AddRange(first, first + numNamed - 1);
        }
    }

    /// <summary><c>GSUBGPOS::collect_name_ids</c>.</summary>
    private static void GsubGposCollectNameIds(SubsetPlan plan, GsubGpos g, Dictionary<uint, uint> featureIndexMap,
        Dictionary<uint, int> featureSubstitutesMap, Dictionary<uint, Set> featureRecordCondIdxMap, Set catchAllFeatures)
    {
        ReadOnlySpan<byte> t = g.Table;
        Set nameIds = plan.NameIds;
        int count = g.FeatureCount;
        for (int i = 0; i < count; i++)
        {
            if (!featureIndexMap.ContainsKey((uint)i)) continue;
            uint tag = g.FeatureTag(i);
            int feature = g.FeatureOffset(i);
            if (featureSubstitutesMap.TryGetValue((uint)i, out int sub))
            {
                if (catchAllFeatures.Has((uint)i)) FeatureCollectNameIds(t, feature, tag, nameIds);
                feature = sub;
            }
            FeatureCollectNameIds(t, feature, tag, nameIds);
        }
        if (plan.AllAxesPinned) return;
        int fv = g.FeatureVariations;
        int n = FeatureVariationsSubset.RecordCount(t, fv);
        Dictionary<uint, Set>? filter = plan.UserAxesLocation.Count == 0 ? null : featureRecordCondIdxMap;
        byte[] arr = t.ToArray();
        for (int r = 0; r < n; r++)
        {
            if (filter is not null && !filter.ContainsKey((uint)r)) continue;
            foreach ((uint fi, int f) in FeatureVariationsSubset.SubstitutionRecords(arr, FeatureVariationsSubset.Substitutions(t, fv, r)))
                if (featureIndexMap.ContainsKey(fi)) FeatureCollectNameIds(t, f, g.FeatureTag((int)fi), nameIds);
        }
    }

    /// <summary><c>layout_nameid_closure</c>.</summary>
    public static void LayoutNameIdClosure(SubsetPlan plan, Set dropTables)
    {
        if (!dropTables.Has(OtTags.Gpos))
            GsubGposCollectNameIds(plan, plan.Source.Ot.Gpos, plan.GposFeatures, plan.GposFeatureSubstitutesMap, plan.GposFeatureRecordCondIdxMap, plan.GposOldFeatures);
        if (!dropTables.Has(OtTags.Gsub))
            GsubGposCollectNameIds(plan, plan.Source.Ot.Gsub, plan.GsubFeatures, plan.GsubFeatureSubstitutesMap, plan.GsubFeatureRecordCondIdxMap, plan.GsubOldFeatures);
    }
}

internal static partial class SubsetClosures
{
    private static readonly uint s_stat = OtTags.T("STAT");

    /// <summary><c>_nameid_closure</c>.</summary>
    public static void NameIdClosure(SubsetPlan plan, Set dropTables)
    {
        if (!dropTables.Has(s_stat)) StatCollectNameIds(plan.Source.SanitizedTable(s_stat), plan.UserAxesLocation, plan.NameIds);
        if (!plan.AllAxesPinned) FvarCollectNameIds(plan.Source.SanitizedTable(OtTags.Fvar), plan.UserAxesLocation, plan.AxesOldIndexTagMap, plan.NameIds);
        if (!dropTables.Has(OtTags.Cpal)) CpalCollectNameIds(plan.Source.SanitizedTable(OtTags.Cpal), plan.ColrPalettes, plan.NameIds);
        SubsetPlanLayout.LayoutNameIdClosure(plan, dropTables);
    }

    private static bool OutsideAxisRange(uint tag, float value, Dictionary<uint, AxisRange> location) =>
        location.TryGetValue(tag, out AxisRange r) && (value < r.Minimum || value > r.Maximum);

    private static uint AxisTag(ReadOnlySpan<byte> t, int axes, int axisCount, int i) =>
        (uint)i < (uint)axisCount ? R.U32(t, axes + (i * 8)) : 0u;

    /// <summary><c>STAT::collect_name_ids</c>.</summary>
    internal static void StatCollectNameIds(ReadOnlySpan<byte> t, Dictionary<uint, AxisRange> location, Set nameIds)
    {
        if (t.Length < 20 || R.U32(t, 0) == 0) return;
        int axisCount = R.U16(t, 6);
        int axes = (int)R.U32(t, 8);
        // designAxesOffset is an NNOffset32To: 0 is the start of the table.
        for (int i = 0; i < axisCount; i++) nameIds.Add(R.U16(t, axes + (i * 8) + 4));

        int valueCount = R.U16(t, 12);
        int valueOffsets = (int)R.U32(t, 14);
        for (int i = 0; i < valueCount; i++)
        {
            int off = R.U16(t, valueOffsets + (i * 2));
            // A null Offset16To<AxisValue> is the Null AxisValue (format 0), which is not kept.
            if (off == 0) continue;
            int v = valueOffsets + off;
            int format = R.U16(t, v);
            bool keep;
            switch (format)
            {
                case 1:
                case 2:
                case 3:
                    keep = !OutsideAxisRange(AxisTag(t, axes, axisCount, R.U16(t, v + 2)), R.I32(t, v + 8) / 65536f, location);
                    break;
                case 4:
                    keep = true;
                    int n = R.U16(t, v + 2);
                    for (int k = 0; k < n; k++)
                    {
                        int rec = v + 8 + (k * 6);
                        if (OutsideAxisRange(AxisTag(t, axes, axisCount, R.U16(t, rec)), R.I32(t, rec + 2) / 65536f, location))
                        {
                            keep = false;
                            break;
                        }
                    }
                    break;
                default:
                    keep = false;
                    break;
            }
            if (keep) nameIds.Add(R.U16(t, v + 6));
        }
        nameIds.Add(R.U16(t, 18));
    }

    /// <summary><c>fvar::collect_name_ids</c>.</summary>
    internal static void FvarCollectNameIds(ReadOnlySpan<byte> t, Dictionary<uint, AxisRange> location, Dictionary<uint, uint> axesIndexTagMap, Set nameIds)
    {
        if (t.Length < 16 || R.U32(t, 0) == 0) return;
        int axesOff = R.U16(t, 4), axisCount = R.U16(t, 8), instanceCount = R.U16(t, 12), instanceSize = R.U16(t, 14);
        for (int i = 0; i < axisCount; i++)
        {
            int a = axesOff + (i * 20);
            uint tag = R.U32(t, a);
            if (location.TryGetValue(tag, out AxisRange r) && r.Minimum == r.Middle && r.Middle == r.Maximum) continue;
            nameIds.Add(R.U16(t, a + 18));
        }
        int instances = axesOff + (axisCount * 20);
        for (int i = 0; i < instanceCount; i++)
        {
            int inst = instances + (i * instanceSize);
            if (!KeepInstance(t, inst + 4, axisCount, axesIndexTagMap, location)) continue;
            nameIds.Add(R.U16(t, inst));
            if (instanceSize >= (axisCount * 4) + 6)
            {
                uint ps = R.U16(t, inst + 4 + (axisCount * 4));
                if (ps != 0xFFFF) nameIds.Add(ps);
            }
        }
    }

    /// <summary><c>InstanceRecord::keep_instance</c>.</summary>
    internal static bool KeepInstance(ReadOnlySpan<byte> t, int coords, int axisCount, Dictionary<uint, uint> axesIndexTagMap, Dictionary<uint, AxisRange> location)
    {
        if (location.Count == 0) return true;
        for (int i = 0; i < axisCount; i++)
        {
            if (!axesIndexTagMap.TryGetValue((uint)i, out uint tag)) return false;
            if (!location.TryGetValue(tag, out AxisRange limit)) continue;
            float coord = R.I32(t, coords + (i * 4)) / 65536f;
            if (limit.Minimum == limit.Middle && limit.Middle == limit.Maximum)
            {
                if (limit.Minimum != coord) return false;
            }
            else if (coord < limit.Minimum || coord > limit.Maximum)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>CPAL::collect_name_ids</c>.</summary>
    internal static void CpalCollectNameIds(ReadOnlySpan<byte> t, Dictionary<uint, uint> colorIndexMap, Set nameIds)
    {
        if (t.Length < 12 || R.U16(t, 0) != 1) return;
        int numColors = R.U16(t, 2), numPalettes = R.U16(t, 4);
        int tail = 12 + (numPalettes * 2);
        int labels = (int)R.U32(t, tail + 4), colorLabels = (int)R.U32(t, tail + 8);
        if (labels != 0)
            for (int i = 0; i < numPalettes; i++) nameIds.Add(R.U16(t, labels + (i * 2)));
        if (colorLabels != 0)
            for (int i = 0; i < numColors; i++)
                if (colorIndexMap.ContainsKey((uint)i)) nameIds.Add(R.U16(t, colorLabels + (i * 2)));
    }
}
