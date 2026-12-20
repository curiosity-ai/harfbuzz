// Port of the subset() methods of the (Chain)Context formats 1-3, Rule/RuleSet, ChainRule/ChainRuleSet
// and LookupRecord in hb-ot-layout-gsubgpos.hh.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

internal static class ContextSubset
{
    private static Dictionary<uint, uint> LookupMap(SubsetContext c) => c.TableTag == OtTags.Gsub ? c.Plan.GsubLookups : c.Plan.GposLookups;

    /// <summary><c>serialize_lookuprecord_array</c>: the records whose lookup is retained, remapped.</summary>
    private static uint SerializeLookupRecordArray(Serializer s, ReadOnlySpan<byte> t, int records, int count, Dictionary<uint, uint> lookupMap)
    {
        uint n = 0;
        for (int i = 0; i < count; i++)
        {
            int r = records + (i * 4);
            uint li = R.U16(t, r + 2);
            if (!lookupMap.TryGetValue(li, out uint ni)) continue;
            int o = s.Embed(R.Slice(t, r, 4));
            if (o < 0) return 0;
            if (!s.CheckAssignU16(o + 2, ni, SerializeError.IntOverflow)) return 0;
            n++;
        }
        return n;
    }

    public static bool Context(SubsetContext c, byte[] t, int sub)
    {
        switch (R.U16(t, sub))
        {
            case 1: return ContextFormat1(c, t, sub, chain: false);
            case 2: return ContextFormat2(c, t, sub);
            case 3: return ContextFormat3(c, t, sub);
            default: return true;
        }
    }

    public static bool ChainContext(SubsetContext c, byte[] t, int sub)
    {
        switch (R.U16(t, sub))
        {
            case 1: return ContextFormat1(c, t, sub, chain: true);
            case 2: return ChainContextFormat2(c, t, sub);
            case 3: return ChainContextFormat3(c, t, sub);
            default: return true;
        }
    }

    // ---- Format 1 (glyphs) ----

    private static bool ContextFormat1(SubsetContext c, byte[] t, int sub, bool chain)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        Dictionary<uint, uint> lookupMap = LookupMap(c);
        int cov = Off16(t, sub, 2);
        int count = R.U16(t, sub + 4);
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            int rs = Off16(t, sub, 6 + (i * 2));
            bool ok = chain
                ? SubsetOffsetArrayAppend(s, outp + 4, ref len, 2, rs, o => ChainRuleSetSubset(c, t, o, lookupMap, null, null, null))
                : SubsetOffsetArrayAppend(s, outp + 4, ref len, 2, rs, o => RuleSetSubset(c, t, o, lookupMap, null));
            if (!ok) continue;
            newCoverage.Add(GsubSubset.Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp + 2, newCoverage);
        return newCoverage.Count > 0;
    }

    /// <summary><c>RuleSet::subset</c>.</summary>
    private static bool RuleSetSubset(SubsetContext c, byte[] t, int rs, Dictionary<uint, uint> lookupMap, Dictionary<uint, uint>? klassMap)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, rs);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int rule = Off16(t, rs, 2 + (i * 2));
            if (rule == 0) continue;
            SubsetOffsetArrayAppend(s, outp, ref len, 2, rule, o => RuleSubset(c, t, o, lookupMap, klassMap));
        }
        bool ret = len > 0;
        if (!ret) s.Revert(snap);
        return ret;
    }

    /// <summary><c>Rule::subset</c>.</summary>
    private static bool RuleSubset(SubsetContext c, byte[] t, int rule, Dictionary<uint, uint> lookupMap, Dictionary<uint, uint>? klassMap)
    {
        int inputCount = R.U16(t, rule);
        int lookupCount = R.U16(t, rule + 2);
        if (inputCount == 0) return false;
        Dictionary<uint, uint> mapping = klassMap ?? c.Plan.GlyphMapGsub;
        for (int i = 0; i < inputCount - 1; i++)
            if (!mapping.ContainsKey(R.U16(t, rule + 4 + (i * 2)))) return false;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        s.PutU16(outp, (uint)inputCount);
        for (int i = 0; i < inputCount - 1; i++)
        {
            uint org = R.U16(t, rule + 4 + (i * 2));
            s.WriteU16(mapping.TryGetValue(org, out uint v) ? v : Set.Invalid);
        }
        int records = rule + 4 + ((inputCount - 1) * 2);
        uint count = SerializeLookupRecordArray(s, t, records, lookupCount, lookupMap);
        return s.CheckAssignU16(outp + 2, count, SerializeError.IntOverflow);
    }

    /// <summary><c>ChainRuleSet::subset</c>.</summary>
    private static bool ChainRuleSetSubset(SubsetContext c, byte[] t, int rs, Dictionary<uint, uint> lookupMap,
        Dictionary<uint, uint>? backtrackMap, Dictionary<uint, uint>? inputMap, Dictionary<uint, uint>? lookaheadMap)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, rs);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int rule = Off16(t, rs, 2 + (i * 2));
            if (rule == 0) continue;
            SubsetOffsetArrayAppend(s, outp, ref len, 2, rule, o => ChainRuleSubset(c, t, o, lookupMap, backtrackMap, inputMap, lookaheadMap));
        }
        bool ret = len > 0;
        if (!ret) s.Revert(snap);
        return ret;
    }

    /// <summary><c>ChainRule::subset</c>.</summary>
    private static bool ChainRuleSubset(SubsetContext c, byte[] t, int rule, Dictionary<uint, uint> lookupMap,
        Dictionary<uint, uint>? backtrackMap, Dictionary<uint, uint>? inputMap, Dictionary<uint, uint>? lookaheadMap)
    {
        int backtrack = rule;
        int nb = R.U16(t, backtrack);
        int input = backtrack + 2 + (nb * 2);
        int niP1 = R.U16(t, input);
        int ni = niP1 > 0 ? niP1 - 1 : 0;
        int lookahead = input + 2 + (ni * 2);
        int nl = R.U16(t, lookahead);
        int lookup = lookahead + 2 + (nl * 2);
        int nlk = R.U16(t, lookup);

        SubsetPlan plan = c.Plan;
        Dictionary<uint, uint> bm, im, lm;
        if (backtrackMap is null)
        {
            Set glyphset = plan.GlyphsetGsub;
            for (int i = 0; i < nb; i++) if (!glyphset.Contains(R.U16(t, backtrack + 2 + (i * 2)))) return false;
            for (int i = 0; i < ni; i++) if (!glyphset.Contains(R.U16(t, input + 2 + (i * 2)))) return false;
            for (int i = 0; i < nl; i++) if (!glyphset.Contains(R.U16(t, lookahead + 2 + (i * 2)))) return false;
            bm = im = lm = plan.GlyphMap;
        }
        else
        {
            for (int i = 0; i < nb; i++) if (!backtrackMap.ContainsKey(R.U16(t, backtrack + 2 + (i * 2)))) return false;
            for (int i = 0; i < ni; i++) if (!inputMap!.ContainsKey(R.U16(t, input + 2 + (i * 2)))) return false;
            for (int i = 0; i < nl; i++) if (!lookaheadMap!.ContainsKey(R.U16(t, lookahead + 2 + (i * 2)))) return false;
            bm = backtrackMap;
            im = inputMap ?? backtrackMap;
            lm = lookaheadMap ?? im;
        }

        Serializer s = c.Serializer;
        SerializeArray(s, t, backtrack, nb, (uint)nb, bm);
        SerializeArray(s, t, input, ni, (uint)niP1, im);
        SerializeArray(s, t, lookahead, nl, (uint)nl, lm);
        int lookupCount = s.WriteU16((uint)nlk);
        if (lookupCount < 0) return false;
        uint count = SerializeLookupRecordArray(s, t, lookup + 2, nlk, lookupMap);
        s.CheckAssignU16(lookupCount, count, SerializeError.IntOverflow);
        return true;
    }

    private static void SerializeArray(Serializer s, ReadOnlySpan<byte> t, int arr, int n, uint len, Dictionary<uint, uint> mapping)
    {
        s.WriteU16(len);
        for (int i = 0; i < n; i++)
        {
            uint g = R.U16(t, arr + 2 + (i * 2));
            s.WriteU16(mapping.TryGetValue(g, out uint v) ? v : Set.Invalid);
        }
    }

    // ---- Format 2 (classes) ----

    private static bool ContextFormat2(SubsetContext c, byte[] t, int sub)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(8);
        if (outp < 0) return false;
        s.PutU16(outp, 2);
        int cov = Off16(t, sub, 2), classDef = Off16(t, sub, 4);
        if (!SerializeSubset(s, outp + 2, 2, cov, o => CoverageSubset(c, t, o))) return false;
        Dictionary<uint, uint> klassMap = [];
        SerializeSubset(s, outp + 4, 2, classDef, o => ClassDefSubset(c, t, o, klassMap));

        Set retainedCoverageGlyphs = new();
        CoverageSet.IntersectSet(t, cov, c.Plan.GlyphsetGsub, retainedCoverageGlyphs);
        Set coverageGlyphClasses = new();
        ClassDefSet.IntersectedClasses(t, classDef, retainedCoverageGlyphs, coverageGlyphClasses);

        Dictionary<uint, uint> lookupMap = LookupMap(c);
        bool ret = true;
        int nonZeroIndex = -1, index = 0;
        Serializer.Snapshot snapshot = s.TakeSnapshot();
        int n = R.U16(t, sub + 6);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (!klassMap.ContainsKey((uint)i)) continue;
            len++;
            if (!s.ExtendSize(outp + 6, 2 + (len * 2L)))
            {
                ret = false;
                break;
            }
            s.PutU16(outp + 6, len);
            int o = outp + 6 + (int)(len * 2);
            int rs = Off16(t, sub, 8 + (i * 2));
            if (coverageGlyphClasses.Contains((uint)i) &&
                SerializeSubset(s, o, 2, rs, x => RuleSetSubset(c, t, x, lookupMap, klassMap)))
            {
                nonZeroIndex = index;
                snapshot = s.TakeSnapshot();
            }
            index++;
        }
        if (!ret || nonZeroIndex == -1) return false;
        --index;
        while (index > nonZeroIndex)
        {
            len--;
            index--;
        }
        s.Revert(snapshot);
        s.PutU16(outp + 6, len);
        return len > 0;
    }

    private static bool ChainContextFormat2(SubsetContext c, byte[] t, int sub)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(12);
        if (outp < 0) return false;
        s.PutU16(outp, 2);
        int cov = Off16(t, sub, 2), backtrackCd = Off16(t, sub, 4), inputCd = Off16(t, sub, 6), lookaheadCd = Off16(t, sub, 8);
        SerializeSubset(s, outp + 2, 2, cov, o => CoverageSubset(c, t, o));
        Dictionary<uint, uint> backtrackMap = [], inputMap = [], lookaheadMap = [];
        SerializeSubset(s, outp + 4, 2, backtrackCd, o => ClassDefSubset(c, t, o, backtrackMap));
        SerializeSubset(s, outp + 6, 2, inputCd, o => ClassDefSubset(c, t, o, inputMap));
        SerializeSubset(s, outp + 8, 2, lookaheadCd, o => ClassDefSubset(c, t, o, lookaheadMap));

        Set retainedCoverageGlyphs = new();
        CoverageSet.IntersectSet(t, cov, c.Plan.GlyphsetGsub, retainedCoverageGlyphs);
        Set coverageGlyphClasses = new();
        ClassDefSet.IntersectedClasses(t, inputCd, retainedCoverageGlyphs, coverageGlyphClasses);

        int nonZeroIndex = -1, index = 0;
        bool ret = true;
        Dictionary<uint, uint> lookupMap = LookupMap(c);
        Serializer.Snapshot lastNonZero = s.TakeSnapshot();
        int n = R.U16(t, sub + 10);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (!inputMap.ContainsKey((uint)i)) continue;
            len++;
            if (!s.ExtendSize(outp + 10, 2 + (len * 2L)))
            {
                ret = false;
                break;
            }
            s.PutU16(outp + 10, len);
            int o = outp + 10 + (int)(len * 2);
            int rs = Off16(t, sub, 12 + (i * 2));
            if (coverageGlyphClasses.Contains((uint)i) &&
                SerializeSubset(s, o, 2, rs, x => ChainRuleSetSubset(c, t, x, lookupMap, backtrackMap, inputMap, lookaheadMap)))
            {
                lastNonZero = s.TakeSnapshot();
                nonZeroIndex = index;
            }
            index++;
        }
        if (!ret || nonZeroIndex == -1) return false;
        if (index > nonZeroIndex)
        {
            s.Revert(lastNonZero);
            len = (uint)(nonZeroIndex + 1);
            s.PutU16(outp + 10, len);
        }
        return len > 0;
    }

    // ---- Format 3 (coverages) ----

    private static bool ContextFormat3(SubsetContext c, byte[] t, int sub)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        s.PutU16(outp, 3);
        int glyphCount = R.U16(t, sub + 2);
        int lookupCount = R.U16(t, sub + 4);
        s.PutU16(outp + 2, (uint)glyphCount);
        for (int i = 0; i < glyphCount; i++)
        {
            int o = s.AllocateSize(2);
            if (o < 0) return false;
            int src = Off16(t, sub, 6 + (i * 2));
            if (!SerializeSubset(s, o, 2, src, x => CoverageSubset(c, t, x))) return false;
        }
        int records = sub + 6 + (glyphCount * 2);
        uint count = SerializeLookupRecordArray(s, t, records, lookupCount, LookupMap(c));
        return s.CheckAssignU16(outp + 4, count, SerializeError.IntOverflow);
    }

    private static bool ChainContextFormat3(SubsetContext c, byte[] t, int sub)
    {
        Serializer s = c.Serializer;
        if (s.WriteU16(3) < 0) return false;
        int backtrack = sub + 2;
        int nb = R.U16(t, backtrack);
        int input = backtrack + 2 + (nb * 2);
        int ni = R.U16(t, input);
        int lookahead = input + 2 + (ni * 2);
        int nl = R.U16(t, lookahead);
        int lookup = lookahead + 2 + (nl * 2);
        if (!GsubSubset.SerializeCoverageOffsetArray(c, t, sub, backtrack)) return false;
        if (!GsubSubset.SerializeCoverageOffsetArray(c, t, sub, input)) return false;
        if (!GsubSubset.SerializeCoverageOffsetArray(c, t, sub, lookahead)) return false;
        int nlk = R.U16(t, lookup);
        int lookupCount = s.WriteU16((uint)nlk);
        if (lookupCount < 0) return false;
        uint count = SerializeLookupRecordArray(s, t, lookup + 2, nlk, LookupMap(c));
        return s.CheckAssignU16(lookupCount, count, SerializeError.IntOverflow);
    }
}
