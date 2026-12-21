// Port of the subset() methods of the (Chain)Context formats 1-3 and their beyond-64k formats (Context 4-6,
// ChainContext 4-5), Rule/RuleSet, ChainRule/ChainRuleSet and LookupRecord in hb-ot-layout-gsubgpos.hh. The field
// sizes follow the C++ templates: RuleSet<Types> is RuleSetOf<SmallTypes, Rule<Types>> (16-bit rule offsets, Types
// glyphs), ClassRuleSet<Types> RuleSetOf<Types, Rule<SmallTypes>>, ChainRuleSet<Types> ChainRuleSetOf<Types,
// ChainRule<Types>> and ChainClassRuleSet<Types> ChainRuleSetOf<Types, ChainRule<SmallTypes>>.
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
            case 1: return ContextFormat1(c, t, sub, chain: false, Ty.Small);
            case 2: return ContextFormat2(c, t, sub, Ty.Small);
            case 3: return ContextFormat3(c, t, sub, Ty.Small);
            case 4: return ContextFormat1(c, t, sub, chain: false, Ty.Medium);
            case 5: return ContextFormat2(c, t, sub, Ty.Medium);
            case 6: return ContextFormat3(c, t, sub, Ty.Medium);
            default: return true;
        }
    }

    public static bool ChainContext(SubsetContext c, byte[] t, int sub)
    {
        switch (R.U16(t, sub))
        {
            case 1: return ContextFormat1(c, t, sub, chain: true, Ty.Small);
            case 2: return ChainContextFormat2(c, t, sub, Ty.Small);
            case 3: return ChainContextFormat3(c, t, sub);
            case 4: return ContextFormat1(c, t, sub, chain: true, Ty.Medium);
            case 5: return ChainContextFormat2(c, t, sub, Ty.Medium);
            default: return true;
        }
    }

    // ---- Format 1 (glyphs) ----

    /// <summary>
    /// <c>(Chain)ContextFormat1_4&lt;Types&gt;::subset</c>: Types::LOffset coverage, a Types::ArrayOf Types::Offset rule sets.
    /// </summary>
    private static bool ContextFormat1(SubsetContext c, byte[] t, int sub, bool chain, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int arr = 2 + ty.L;
        int outp = s.AllocateSize(arr + ty.W);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        Dictionary<uint, uint> lookupMap = LookupMap(c);
        int cov = ty.LOff(t, sub, 2);
        int count = (int)ty.V(t, sub + arr);
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            int rs = ty.Off(t, sub, arr + ty.W + (i * ty.W));
            bool ok = chain
                ? SubsetOffsetArrayAppend(s, outp + arr, ref len, ty.W, rs, o => ChainRuleSetSubset(c, t, o, lookupMap, null, null, null, ty.W, ty.W), ty.W)
                : SubsetOffsetArrayAppend(s, outp + arr, ref len, ty.W, rs, o => RuleSetSubset(c, t, o, lookupMap, null, 2, ty.W), ty.W);
            if (!ok) continue;
            newCoverage.Add(GsubSubset.Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp + 2, newCoverage, ty.L);
        return newCoverage.Count > 0;
    }

    /// <summary><c>RuleSetOf::subset</c>: an Array16Of <paramref name="offW"/>-byte offsets to rules with <paramref name="valW"/>-byte values.</summary>
    private static bool RuleSetSubset(SubsetContext c, byte[] t, int rs, Dictionary<uint, uint> lookupMap, Dictionary<uint, uint>? klassMap, int offW, int valW)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, rs);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int rule = OffN(t, rs, 2 + (i * offW), offW);
            if (rule == 0) continue;
            SubsetOffsetArrayAppend(s, outp, ref len, offW, rule, o => RuleSubset(c, t, o, lookupMap, klassMap, valW));
        }
        bool ret = len > 0;
        if (!ret) s.Revert(snap);
        return ret;
    }

    /// <summary><c>Rule&lt;Types&gt;::subset</c>: 16-bit counts, inputs of <paramref name="valW"/> bytes.</summary>
    private static bool RuleSubset(SubsetContext c, byte[] t, int rule, Dictionary<uint, uint> lookupMap, Dictionary<uint, uint>? klassMap, int valW)
    {
        int inputCount = R.U16(t, rule);
        int lookupCount = R.U16(t, rule + 2);
        if (inputCount == 0) return false;
        Dictionary<uint, uint> mapping = klassMap ?? c.Plan.GlyphMapGsub;
        for (int i = 0; i < inputCount - 1; i++)
            if (!mapping.ContainsKey(LT.Value(t, rule + 4 + (i * valW), valW))) return false;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        s.PutU16(outp, (uint)inputCount);
        for (int i = 0; i < inputCount - 1; i++)
        {
            uint org = LT.Value(t, rule + 4 + (i * valW), valW);
            s.WriteW(valW, mapping.TryGetValue(org, out uint v) ? v : Set.Invalid);
        }
        int records = rule + 4 + ((inputCount - 1) * valW);
        uint count = SerializeLookupRecordArray(s, t, records, lookupCount, lookupMap);
        return s.CheckAssignU16(outp + 2, count, SerializeError.IntOverflow);
    }

    /// <summary><c>ChainRuleSetOf::subset</c>: an Array16Of <paramref name="offW"/>-byte offsets to rules with <paramref name="valW"/>-byte values.</summary>
    private static bool ChainRuleSetSubset(SubsetContext c, byte[] t, int rs, Dictionary<uint, uint> lookupMap,
        Dictionary<uint, uint>? backtrackMap, Dictionary<uint, uint>? inputMap, Dictionary<uint, uint>? lookaheadMap, int offW, int valW)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, rs);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int rule = OffN(t, rs, 2 + (i * offW), offW);
            if (rule == 0) continue;
            SubsetOffsetArrayAppend(s, outp, ref len, offW, rule, o => ChainRuleSubset(c, t, o, lookupMap, backtrackMap, inputMap, lookaheadMap, valW));
        }
        bool ret = len > 0;
        if (!ret) s.Revert(snap);
        return ret;
    }

    /// <summary><c>ChainRule&lt;Types&gt;::subset</c>: 16-bit counts, values of <paramref name="w"/> bytes.</summary>
    private static bool ChainRuleSubset(SubsetContext c, byte[] t, int rule, Dictionary<uint, uint> lookupMap,
        Dictionary<uint, uint>? backtrackMap, Dictionary<uint, uint>? inputMap, Dictionary<uint, uint>? lookaheadMap, int w)
    {
        int backtrack = rule;
        int nb = R.U16(t, backtrack);
        int input = backtrack + 2 + (nb * w);
        int niP1 = R.U16(t, input);
        int ni = niP1 > 0 ? niP1 - 1 : 0;
        int lookahead = input + 2 + (ni * w);
        int nl = R.U16(t, lookahead);
        int lookup = lookahead + 2 + (nl * w);
        int nlk = R.U16(t, lookup);

        SubsetPlan plan = c.Plan;
        Dictionary<uint, uint> bm, im, lm;
        if (backtrackMap is null)
        {
            Set glyphset = plan.GlyphsetGsub;
            for (int i = 0; i < nb; i++) if (!glyphset.Contains(LT.Value(t, backtrack + 2 + (i * w), w))) return false;
            for (int i = 0; i < ni; i++) if (!glyphset.Contains(LT.Value(t, input + 2 + (i * w), w))) return false;
            for (int i = 0; i < nl; i++) if (!glyphset.Contains(LT.Value(t, lookahead + 2 + (i * w), w))) return false;
            bm = im = lm = plan.GlyphMap;
        }
        else
        {
            for (int i = 0; i < nb; i++) if (!backtrackMap.ContainsKey(LT.Value(t, backtrack + 2 + (i * w), w))) return false;
            for (int i = 0; i < ni; i++) if (!inputMap!.ContainsKey(LT.Value(t, input + 2 + (i * w), w))) return false;
            for (int i = 0; i < nl; i++) if (!lookaheadMap!.ContainsKey(LT.Value(t, lookahead + 2 + (i * w), w))) return false;
            bm = backtrackMap;
            im = inputMap ?? backtrackMap;
            lm = lookaheadMap ?? im;
        }

        Serializer s = c.Serializer;
        SerializeArray(s, t, backtrack, nb, (uint)nb, bm, w);
        SerializeArray(s, t, input, ni, (uint)niP1, im, w);
        SerializeArray(s, t, lookahead, nl, (uint)nl, lm, w);
        int lookupCount = s.WriteU16((uint)nlk);
        if (lookupCount < 0) return false;
        uint count = SerializeLookupRecordArray(s, t, lookup + 2, nlk, lookupMap);
        s.CheckAssignU16(lookupCount, count, SerializeError.IntOverflow);
        return true;
    }

    private static void SerializeArray(Serializer s, ReadOnlySpan<byte> t, int arr, int n, uint len, Dictionary<uint, uint> mapping, int w)
    {
        s.WriteU16(len);
        for (int i = 0; i < n; i++)
        {
            uint g = LT.Value(t, arr + 2 + (i * w), w);
            s.WriteW(w, mapping.TryGetValue(g, out uint v) ? v : Set.Invalid);
        }
    }

    // ---- Format 2 (classes) ----

    /// <summary><c>ContextFormat2_5&lt;Types&gt;::subset</c>: Types::LOffset coverage and class def, a Types::ArrayOf rule sets.</summary>
    private static bool ContextFormat2(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        Serializer s = c.Serializer;
        int arr = 2 + (2 * ty.L);
        int outp = s.AllocateSize(arr + ty.W);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int cov = ty.LOff(t, sub, 2), classDef = ty.LOff(t, sub, 2 + ty.L);
        if (!SerializeSubset(s, outp + 2, ty.L, cov, o => CoverageSubset(c, t, o))) return false;
        Dictionary<uint, uint> klassMap = [];
        SerializeSubset(s, outp + 2 + ty.L, ty.L, classDef, o => ClassDefSubset(c, t, o, klassMap));

        Set retainedCoverageGlyphs = new();
        CoverageSet.IntersectSet(t, cov, c.Plan.GlyphsetGsub, retainedCoverageGlyphs);
        Set coverageGlyphClasses = new();
        ClassDefSet.IntersectedClasses(t, classDef, retainedCoverageGlyphs, coverageGlyphClasses);

        Dictionary<uint, uint> lookupMap = LookupMap(c);
        bool ret = true;
        int nonZeroIndex = -1, index = 0;
        Serializer.Snapshot snapshot = s.TakeSnapshot();
        int n = (int)ty.V(t, sub + arr);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (!klassMap.ContainsKey((uint)i)) continue;
            len++;
            if (!s.ExtendSize(outp + arr, ty.W + (len * (long)ty.W)))
            {
                ret = false;
                break;
            }
            s.PutW(outp + arr, ty.W, len);
            int o = outp + arr + (int)(len * ty.W);
            int rs = ty.Off(t, sub, arr + ty.W + (i * ty.W));
            if (coverageGlyphClasses.Contains((uint)i) &&
                SerializeSubset(s, o, ty.W, rs, x => RuleSetSubset(c, t, x, lookupMap, klassMap, ty.W, 2)))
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
        s.PutW(outp + arr, ty.W, len);
        return len > 0;
    }

    /// <summary>
    /// <c>ChainContextFormat2_5&lt;Types&gt;::subset</c>: Types::LOffset coverage and class defs, an Array16Of Types::Offset
    /// rule sets.
    /// </summary>
    private static bool ChainContextFormat2(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        Serializer s = c.Serializer;
        int arr = 2 + (4 * ty.L);
        int outp = s.AllocateSize(arr + 2);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int L = ty.L;
        int cov = ty.LOff(t, sub, 2), backtrackCd = ty.LOff(t, sub, 2 + L), inputCd = ty.LOff(t, sub, 2 + (2 * L)), lookaheadCd = ty.LOff(t, sub, 2 + (3 * L));
        SerializeSubset(s, outp + 2, L, cov, o => CoverageSubset(c, t, o));
        Dictionary<uint, uint> backtrackMap = [], inputMap = [], lookaheadMap = [];
        SerializeSubset(s, outp + 2 + L, L, backtrackCd, o => ClassDefSubset(c, t, o, backtrackMap));
        SerializeSubset(s, outp + 2 + (2 * L), L, inputCd, o => ClassDefSubset(c, t, o, inputMap));
        SerializeSubset(s, outp + 2 + (3 * L), L, lookaheadCd, o => ClassDefSubset(c, t, o, lookaheadMap));

        Set retainedCoverageGlyphs = new();
        CoverageSet.IntersectSet(t, cov, c.Plan.GlyphsetGsub, retainedCoverageGlyphs);
        Set coverageGlyphClasses = new();
        ClassDefSet.IntersectedClasses(t, inputCd, retainedCoverageGlyphs, coverageGlyphClasses);

        int nonZeroIndex = -1, index = 0;
        bool ret = true;
        Dictionary<uint, uint> lookupMap = LookupMap(c);
        Serializer.Snapshot lastNonZero = s.TakeSnapshot();
        int n = R.U16(t, sub + arr);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (!inputMap.ContainsKey((uint)i)) continue;
            len++;
            if (!s.ExtendSize(outp + arr, 2 + (len * (long)ty.W)))
            {
                ret = false;
                break;
            }
            s.PutU16(outp + arr, len);
            int o = outp + arr + 2 + (int)((len - 1) * ty.W);
            int rs = ty.Off(t, sub, arr + 2 + (i * ty.W));
            if (coverageGlyphClasses.Contains((uint)i) &&
                SerializeSubset(s, o, ty.W, rs, x => ChainRuleSetSubset(c, t, x, lookupMap, backtrackMap, inputMap, lookaheadMap, ty.W, 2)))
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
            s.PutU16(outp + arr, len);
        }
        return len > 0;
    }

    // ---- Format 3 (coverages) ----

    /// <summary><c>ContextFormat3_6&lt;Types&gt;::subset</c>: 16-bit counts, Types::Offset coverages.</summary>
    private static bool ContextFormat3(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int glyphCount = R.U16(t, sub + 2);
        int lookupCount = R.U16(t, sub + 4);
        s.PutU16(outp + 2, (uint)glyphCount);
        for (int i = 0; i < glyphCount; i++)
        {
            int o = s.AllocateSize(ty.W);
            if (o < 0) return false;
            int src = ty.Off(t, sub, 6 + (i * ty.W));
            if (!SerializeSubset(s, o, ty.W, src, x => CoverageSubset(c, t, x))) return false;
        }
        int records = sub + 6 + (glyphCount * ty.W);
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
