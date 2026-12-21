// Port of the subset() methods of OT/Layout/GSUB/* (Single, Multiple, Alternate, Ligature,
// ReverseChainSingle, Extension) and of the (Chain)Context formats in hb-ot-layout-gsubgpos.hh.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

internal static class GsubSubset
{
    public static bool Subset(SubsetContext c) => GsubGposSubset(c, true, (sub, type) => SubtableSubset(c, c.SourceArray, sub, type));

    /// <summary><c>SubstLookupSubTable::dispatch</c> for subsetting.</summary>
    public static bool SubtableSubset(SubsetContext c, byte[] t, int sub, int type)
    {
        int format = R.U16(t, sub);
        // The beyond-64k formats (MediumTypes) are the same subsetters with other field sizes.
        switch (type)
        {
            case 1:
                return format switch
                {
                    1 or 3 => SingleSubstFormat1(c, t, sub, Ty.Of(format == 3)),
                    2 or 4 => SingleSubstFormat2(c, t, sub, Ty.Of(format == 4)),
                    _ => true,
                };
            case 2: return format is 1 or 2 ? ArrayOfSetsSubset(c, t, sub, Ty.Of(format == 2), SequenceSubset) : true;
            case 3: return format is 1 or 2 ? ArrayOfSetsSubset(c, t, sub, Ty.Of(format == 2), AlternateSetSubset) : true;
            case 4: return format is 1 or 2 ? LigatureSubstFormat1(c, t, sub, Ty.Of(format == 2)) : true;
            case 5: return ContextSubset.Context(c, t, sub);
            case 6: return ContextSubset.ChainContext(c, t, sub);
            case 7: return format == 1 ? ExtensionSubset(c, t, sub, (o, ty) => SubtableSubset(c, t, o, ty)) : true;
            case 8: return format is 1 or 2 ? ReverseChainSingleSubst(c, t, sub, Ty.Of(format == 2)) : true;
            default: return true;
        }
    }

    /// <summary><c>ExtensionFormat1::subset</c>.</summary>
    public static bool ExtensionSubset(SubsetContext c, byte[] t, int sub, Func<int, int, bool> dispatch)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(8);
        if (outp < 0) return false;
        int type = R.U16(t, sub + 2);
        s.PutU16(outp, 1);
        s.PutU16(outp + 2, (uint)type);
        return SerializeSubset(s, outp + 4, 4, Off32(t, sub, 4), o => dispatch(o, type));
    }

    // ---- SingleSubst ----

    private static bool SingleSubstFormat1(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = ty.LOff(t, sub, 2);
        uint d = ty.V(t, sub + 2 + ty.L);
        uint mask = ty.IsMedium ? 0xFFFFFFu : 0xFFFFu;
        if (!c.CheckOps(CoverageSet.RecordCount(t, cov))) return false;
        Set intersection = new();
        CoverageSet.IntersectSet(t, cov, glyphset, intersection);
        if (!c.CheckOps(intersection.Population)) return false;
        List<(uint, uint)> it = [];
        foreach (uint g in intersection)
        {
            uint g2 = (g + d) & mask;
            if (!glyphset.Contains(g2)) continue;
            it.Add((Map(plan, g), Map(plan, g2)));
        }
        bool ret = it.Count > 0;
        SingleSubstSerialize(c.Serializer, it);
        return ret;
    }

    private static bool SingleSubstFormat2(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = ty.LOff(t, sub, 2);
        int count = (int)ty.V(t, sub + 2 + ty.L);
        int arr = sub + 2 + ty.L + ty.W;
        List<(uint, uint)> it = [];
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            uint g2 = ty.V(t, arr + (i * ty.W));
            if (!glyphset.Contains(g) || !glyphset.Contains(g2)) continue;
            it.Add((Map(plan, g), Map(plan, g2)));
        }
        bool ret = it.Count > 0;
        SingleSubstSerialize(c.Serializer, it);
        return ret;
    }

    internal static uint Map(SubsetPlan plan, uint g) => plan.GlyphMap.TryGetValue(g, out uint n) ? n : Set.Invalid;

    /// <summary><c>SingleSubst::serialize</c>.</summary>
    private static void SingleSubstSerialize(Serializer c, List<(uint G, uint S)> glyphs)
    {
        int pos = c.Head;
        if (c.AllocateSize(2) < 0) return;
        uint format = 2, delta = 0;
        uint mask = 0xFFFF;
        if (glyphs.Count > 0)
        {
            format = 1;
            bool big = false;
            foreach (var x in glyphs) if (x.S > 0xFFFF) big = true;
            if (big)
            {
                format += 2;
                mask = 0xFFFFFF;
            }
            delta = (glyphs[0].S - glyphs[0].G) & mask;
            for (int i = 1; i < glyphs.Count; i++)
            {
                if (((glyphs[i].S - glyphs[i].G) & mask) != delta)
                {
                    format += 1;
                    break;
                }
            }
        }
        c.PutU16(pos, format);
        List<uint> cov = new(glyphs.Count);
        foreach (var x in glyphs) cov.Add(x.G);
        switch (format)
        {
            case 1:
            {
                int o = c.AllocateSize(4);
                if (o < 0) return;
                if (!CoverageSerializeSerialize(c, o, cov)) return;
                c.CheckAssignU16(o + 2, delta, SerializeError.IntOverflow);
                return;
            }
            case 2:
            {
                int o = c.AllocateSize(4);
                if (o < 0) return;
                c.PutU16(o + 2, (uint)glyphs.Count);
                int arr = c.AllocateSize(glyphs.Count * 2L, false);
                if (arr < 0) return;
                for (int i = 0; i < glyphs.Count; i++) c.PutU16(arr + (i * 2), glyphs[i].S);
                CoverageSerializeSerialize(c, o, cov);
                return;
            }
            case 3: // SingleSubstFormat1_3<MediumTypes>: Offset32 coverage, 24-bit delta
            {
                int o = c.AllocateSize(7);
                if (o < 0) return;
                if (!CoverageSerializeSerialize(c, o, cov, 4)) return;
                c.CheckAssignU24(o + 4, delta, SerializeError.IntOverflow);
                return;
            }
            case 4: // SingleSubstFormat2_4<MediumTypes>: Offset32 coverage, Array24Of<HBGlyphID24>
            {
                int o = c.AllocateSize(7);
                if (o < 0) return;
                c.PutU24(o + 4, (uint)glyphs.Count);
                int arr = c.AllocateSize(glyphs.Count * 3L, false);
                if (arr < 0) return;
                for (int i = 0; i < glyphs.Count; i++) c.PutU24(arr + (i * 3), glyphs[i].S);
                CoverageSerializeSerialize(c, o, cov, 4);
                return;
            }
        }
    }

    // ---- MultipleSubst / AlternateSubst: coverage + array of offsets to glyph arrays ----

    private static bool ArrayOfSetsSubset(SubsetContext c, byte[] t, int sub, Ty ty, Func<SubsetContext, byte[], int, Ty, bool> setSubset)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2 + ty.L + ty.W);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int cov = ty.LOff(t, sub, 2);
        int count = (int)ty.V(t, sub + 2 + ty.L);
        int arr = 2 + ty.L;
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            int set = ty.Off(t, sub, arr + ty.W + (i * ty.W));
            if (!SubsetOffsetArrayAppend(s, outp + arr, ref len, ty.W, set, o => setSubset(c, t, o, ty), ty.W)) continue;
            newCoverage.Add(Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp + 2, newCoverage, ty.L);
        return newCoverage.Count > 0;
    }

    /// <summary><c>Sequence&lt;Types&gt;::subset</c>: an Array16Of glyph ids of Types::size bytes.</summary>
    private static bool SequenceSubset(SubsetContext c, byte[] t, int seq, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int n = R.U16(t, seq);
        for (int i = 0; i < n; i++) if (!glyphset.Contains(ty.V(t, seq + 2 + (i * ty.W)))) return false;
        Serializer s = c.Serializer;
        if (s.WriteU16((uint)n) < 0) return false;
        for (int i = 0; i < n; i++) s.WriteW(ty.W, Map(plan, ty.V(t, seq + 2 + (i * ty.W))));
        return !s.InError;
    }

    private static bool AlternateSetSubset(SubsetContext c, byte[] t, int set, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int n = R.U16(t, set);
        List<uint> alts = [];
        for (int i = 0; i < n; i++)
        {
            uint g = ty.V(t, set + 2 + (i * ty.W));
            if (glyphset.Contains(g)) alts.Add(Map(plan, g));
        }
        Serializer s = c.Serializer;
        if (s.WriteU16((uint)alts.Count) < 0) return false;
        foreach (uint g in alts) s.WriteW(ty.W, g);
        return !s.InError && alts.Count > 0;
    }

    // ---- LigatureSubst ----

    private static bool LigatureSubstFormat1(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2 + ty.L + ty.W);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int cov = ty.LOff(t, sub, 2);
        int count = (int)ty.V(t, sub + 2 + ty.L);
        int arr = 2 + ty.L;
        Set newCoverage = new();
        List<(uint, int)> zipped = ZipCoverage(t, cov, count);
        foreach ((uint g, int i) in zipped)
        {
            if (!glyphset.Contains(g)) continue;
            int ls = ty.Off(t, sub, arr + ty.W + (i * ty.W));
            if (LigatureSetIntersectsLigGlyph(t, ls, glyphset, ty)) newCoverage.Add(g);
        }
        s.Push();
        List<uint> mapped = [];
        foreach (uint g in newCoverage) mapped.Add(Map(plan, g));
        if (!CoverageSerialize(s, mapped))
        {
            s.PopDiscard();
            return false;
        }
        int coverageIdx = s.PopPack();
        s.AddLink(outp + 2, ty.L, coverageIdx);

        uint len = 0;
        foreach ((uint g, int i) in zipped)
        {
            if (!newCoverage.Contains(g)) continue;
            int ls = ty.Off(t, sub, arr + ty.W + (i * ty.W));
            SubsetOffsetArrayAppend(s, outp + arr, ref len, ty.W, ls, o => LigatureSetSubset(c, t, o, coverageIdx, ty), ty.W);
        }
        return newCoverage.Population > 0;
    }

    /// <summary><c>LigatureSet::intersects_lig_glyph</c>: some ligature whose glyph and components are all in the set.</summary>
    private static bool LigatureSetIntersectsLigGlyph(byte[] t, int ls, Set glyphs, Ty ty)
    {
        int n = U16(t, ls, 0);
        for (int i = 0; i < n; i++)
        {
            int lig = ty.Off(t, ls, 2 + (i * ty.W));
            if (!glyphs.Contains(lig <= 0 ? 0 : ty.V(t, lig))) continue;
            // Ligature::intersects: every component after the first.
            int compCount = U16(t, lig, ty.W);
            bool all = true;
            for (int k = 1; k < compCount && all; k++) all = glyphs.Contains(ty.V(t, lig + ty.W + 2 + ((k - 1) * ty.W)));
            if (all) return true;
        }
        return false;
    }

    /// <summary><c>LigatureSet&lt;Types&gt;::subset</c>: an Array16Of Types::Offset to the ligatures.</summary>
    private static bool LigatureSetSubset(SubsetContext c, byte[] t, int ls, int coverageIdx, Ty ty)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, ls);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int lig = ty.Off(t, ls, 2 + (i * ty.W));
            SubsetOffsetArrayAppend(s, outp, ref len, ty.W, lig, o => LigatureSubset(c, t, o, coverageIdx, ty));
        }
        if (len > 0) s.AddVirtualLink(coverageIdx);
        return len > 0;
    }

    /// <summary><c>Ligature&lt;Types&gt;::subset</c>: the ligature glyph, a 16-bit component count and the components (Types::size each).</summary>
    private static bool LigatureSubset(SubsetContext c, byte[] t, int lig, int coverageIdx, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        uint ligGlyph = ty.V(t, lig);
        int compCount = R.U16(t, lig + ty.W);
        int comps = lig + ty.W + 2;
        for (int i = 1; i < compCount; i++) if (!glyphset.Contains(ty.V(t, comps + ((i - 1) * ty.W)))) return false;
        if (!glyphset.Contains(ligGlyph)) return false;
        Serializer s = c.Serializer;
        s.AddVirtualLink(coverageIdx);
        int outp = s.AllocateSize(ty.W + 2);
        if (outp < 0) return false;
        s.PutW(outp, ty.W, Map(plan, ligGlyph));
        s.PutU16(outp + ty.W, (uint)compCount);
        for (int i = 1; i < compCount; i++) s.WriteW(ty.W, Map(plan, ty.V(t, comps + ((i - 1) * ty.W))));
        return !s.InError;
    }

    // ---- ReverseChainSingleSubst ----

    /// <summary>
    /// <c>ReverseChainSingleSubstFormat1_2&lt;Types&gt;::subset</c>: Types::LOffset coverage, Array16Of Types::Offset backtrack
    /// and lookahead coverages, a Types::ArrayOf substitutes.
    /// </summary>
    private static bool ReverseChainSingleSubst(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = ty.LOff(t, sub, 2);
        int backtrack = sub + 2 + ty.L;
        int nb = R.U16(t, backtrack);
        int lookahead = backtrack + 2 + (nb * ty.W);
        int nl = R.U16(t, lookahead);
        int substitute = lookahead + 2 + (nl * ty.W);
        int ns = (int)ty.V(t, substitute);
        List<(uint, uint)> it = [];
        foreach ((uint g, int i) in ZipCoverage(t, cov, ns))
        {
            uint g2 = ty.V(t, substitute + ty.W + (i * ty.W));
            if (!glyphset.Contains(g) || !glyphset.Contains(g2)) continue;
            it.Add((Map(plan, g), Map(plan, g2)));
        }
        if (it.Count == 0) return false;

        Serializer s = c.Serializer;
        // embed (format), embed (coverage): the source's values, the coverage offset is set by its serialize_serialize.
        int outp = s.Embed(R.Slice(t, sub, 2 + ty.L));
        if (outp < 0) return false;
        if (!SerializeCoverageOffsetArray(c, t, sub, backtrack, ty.W)) return false;
        if (!SerializeCoverageOffsetArray(c, t, sub, lookahead, ty.W)) return false;
        if (s.WriteW(ty.W, (uint)it.Count) < 0) return false;
        foreach ((_, uint g2) in it) s.WriteW(ty.W, g2);
        if (!s.CheckSuccess(!s.InError)) return false;
        List<uint> glyphs = [];
        foreach ((uint g, _) in it) glyphs.Add(g);
        return CoverageSerializeSerialize(s, outp + 2, glyphs, ty.L);
    }

    /// <summary><c>serialize_coverage_offset_array</c>: an Array16Of offsets of <paramref name="width"/> bytes; every one must subset.</summary>
    internal static bool SerializeCoverageOffsetArray(SubsetContext c, byte[] t, int baseOff, int arr, int width = 2)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, arr);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            len++;
            if (!s.ExtendSize(outp, 2 + (len * (long)width))) return false;
            s.PutU16(outp, len);
            int o = outp + 2 + (int)((len - 1) * width);
            int src = OffN(t, baseOff, arr + 2 + (i * width) - baseOff, width);
            if (!SerializeSubset(s, o, width, src, x => CoverageSubset(c, t, x))) return false;
        }
        return true;
    }
}
