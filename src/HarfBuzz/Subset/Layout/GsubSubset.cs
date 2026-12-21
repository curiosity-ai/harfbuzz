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
        switch (type)
        {
            case 1:
                return format switch
                {
                    1 => SingleSubstFormat1(c, t, sub),
                    2 => SingleSubstFormat2(c, t, sub),
                    _ => true,
                };
            case 2: return format == 1 ? ArrayOfSetsSubset(c, t, sub, SequenceSubset) : true;
            case 3: return format == 1 ? ArrayOfSetsSubset(c, t, sub, AlternateSetSubset) : true;
            case 4: return format == 1 ? LigatureSubstFormat1(c, t, sub) : true;
            case 5: return ContextSubset.Context(c, t, sub);
            case 6: return ContextSubset.ChainContext(c, t, sub);
            case 7: return format == 1 ? ExtensionSubset(c, t, sub, (o, ty) => SubtableSubset(c, t, o, ty)) : true;
            case 8: return format == 1 ? ReverseChainSingleSubst(c, t, sub) : true;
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

    private static bool SingleSubstFormat1(SubsetContext c, byte[] t, int sub)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = Off16(t, sub, 2);
        uint d = R.U16(t, sub + 4);
        const uint mask = 0xFFFF;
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

    private static bool SingleSubstFormat2(SubsetContext c, byte[] t, int sub)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = Off16(t, sub, 2);
        int count = R.U16(t, sub + 4);
        List<(uint, uint)> it = [];
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            uint g2 = R.U16(t, sub + 6 + (i * 2));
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
            case 3:
            {
                int o = c.AllocateSize(6);
                if (o < 0) return;
                if (!CoverageSerializeSerialize(c, o, cov, 3)) return;
                c.CheckAssignU24(o + 3, delta, SerializeError.IntOverflow);
                return;
            }
            case 4:
            {
                int o = c.AllocateSize(6);
                if (o < 0) return;
                c.PutU24(o + 3, (uint)glyphs.Count);
                int arr = c.AllocateSize(glyphs.Count * 3L, false);
                if (arr < 0) return;
                for (int i = 0; i < glyphs.Count; i++) c.PutU24(arr + (i * 3), glyphs[i].S);
                CoverageSerializeSerialize(c, o, cov, 3);
                return;
            }
        }
    }

    // ---- MultipleSubst / AlternateSubst: coverage + array of offsets to glyph arrays ----

    private static bool ArrayOfSetsSubset(SubsetContext c, byte[] t, int sub, Func<SubsetContext, byte[], int, bool> setSubset)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int cov = Off16(t, sub, 2);
        int count = R.U16(t, sub + 4);
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            int set = Off16(t, sub, 6 + (i * 2));
            if (!SubsetOffsetArrayAppend(s, outp + 4, ref len, 2, set, o => setSubset(c, t, o))) continue;
            newCoverage.Add(Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp + 2, newCoverage);
        return newCoverage.Count > 0;
    }

    private static bool SequenceSubset(SubsetContext c, byte[] t, int seq)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int n = R.U16(t, seq);
        for (int i = 0; i < n; i++) if (!glyphset.Contains(R.U16(t, seq + 2 + (i * 2)))) return false;
        Serializer s = c.Serializer;
        if (s.WriteU16((uint)n) < 0) return false;
        for (int i = 0; i < n; i++) s.WriteU16(Map(plan, R.U16(t, seq + 2 + (i * 2))));
        return !s.InError;
    }

    private static bool AlternateSetSubset(SubsetContext c, byte[] t, int set)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int n = R.U16(t, set);
        List<uint> alts = [];
        for (int i = 0; i < n; i++)
        {
            uint g = R.U16(t, set + 2 + (i * 2));
            if (glyphset.Contains(g)) alts.Add(Map(plan, g));
        }
        Serializer s = c.Serializer;
        if (s.WriteU16((uint)alts.Count) < 0) return false;
        foreach (uint g in alts) s.WriteU16(g);
        return !s.InError && alts.Count > 0;
    }

    // ---- LigatureSubst ----

    private static bool LigatureSubstFormat1(SubsetContext c, byte[] t, int sub)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int cov = Off16(t, sub, 2);
        int count = R.U16(t, sub + 4);
        Set newCoverage = new();
        List<(uint, int)> zipped = ZipCoverage(t, cov, count);
        foreach ((uint g, int i) in zipped)
        {
            if (!glyphset.Contains(g)) continue;
            int ls = Off16(t, sub, 6 + (i * 2));
            if (LigatureSetIntersectsLigGlyph(t, ls, glyphset)) newCoverage.Add(g);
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
        s.AddLink16(outp + 2, coverageIdx);

        uint len = 0;
        foreach ((uint g, int i) in zipped)
        {
            if (!newCoverage.Contains(g)) continue;
            int ls = Off16(t, sub, 6 + (i * 2));
            SubsetOffsetArrayAppend(s, outp + 4, ref len, 2, ls, o => LigatureSetSubset(c, t, o, coverageIdx));
        }
        return newCoverage.Population > 0;
    }

    /// <summary><c>LigatureSet::intersects_lig_glyph</c>: some ligature whose glyph and components are all in the set.</summary>
    private static bool LigatureSetIntersectsLigGlyph(byte[] t, int ls, Set glyphs)
    {
        int n = U16(t, ls, 0);
        for (int i = 0; i < n; i++)
        {
            int lig = Off16(t, ls, 2 + (i * 2));
            if (!glyphs.Contains(U16(t, lig, 0))) continue;
            // Ligature::intersects: every component after the first.
            int compCount = U16(t, lig, 2);
            bool all = true;
            for (int k = 1; k < compCount && all; k++) all = glyphs.Contains(U16(t, lig, 4 + ((k - 1) * 2)));
            if (all) return true;
        }
        return false;
    }

    private static bool LigatureSetSubset(SubsetContext c, byte[] t, int ls, int coverageIdx)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, ls);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int lig = Off16(t, ls, 2 + (i * 2));
            SubsetOffsetArrayAppend(s, outp, ref len, 2, lig, o => LigatureSubset(c, t, o, coverageIdx));
        }
        if (len > 0) s.AddVirtualLink(coverageIdx);
        return len > 0;
    }

    private static bool LigatureSubset(SubsetContext c, byte[] t, int lig, int coverageIdx)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        uint ligGlyph = R.U16(t, lig);
        int compCount = R.U16(t, lig + 2);
        for (int i = 1; i < compCount; i++) if (!glyphset.Contains(R.U16(t, lig + 4 + ((i - 1) * 2)))) return false;
        if (!glyphset.Contains(ligGlyph)) return false;
        Serializer s = c.Serializer;
        s.AddVirtualLink(coverageIdx);
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        s.PutU16(outp, Map(plan, ligGlyph));
        s.PutU16(outp + 2, (uint)compCount);
        for (int i = 1; i < compCount; i++) s.WriteU16(Map(plan, R.U16(t, lig + 4 + ((i - 1) * 2))));
        return !s.InError;
    }

    // ---- ReverseChainSingleSubst ----

    private static bool ReverseChainSingleSubst(SubsetContext c, byte[] t, int sub)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = Off16(t, sub, 2);
        int backtrack = sub + 4;
        int nb = R.U16(t, backtrack);
        int lookahead = backtrack + 2 + (nb * 2);
        int nl = R.U16(t, lookahead);
        int substitute = lookahead + 2 + (nl * 2);
        int ns = R.U16(t, substitute);
        List<(uint, uint)> it = [];
        foreach ((uint g, int i) in ZipCoverage(t, cov, ns))
        {
            uint g2 = R.U16(t, substitute + 2 + (i * 2));
            if (!glyphset.Contains(g) || !glyphset.Contains(g2)) continue;
            it.Add((Map(plan, g), Map(plan, g2)));
        }
        if (it.Count == 0) return false;

        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4, false);
        if (outp < 0) return false;
        s.PutU16(outp, 1);
        s.PutU16(outp + 2, R.U16(t, sub + 2));
        if (!SerializeCoverageOffsetArray(c, t, sub, backtrack)) return false;
        if (!SerializeCoverageOffsetArray(c, t, sub, lookahead)) return false;
        if (s.WriteU16((uint)it.Count) < 0) return false;
        foreach ((_, uint g2) in it) s.WriteU16(g2);
        if (!s.CheckSuccess(!s.InError)) return false;
        List<uint> glyphs = [];
        foreach ((uint g, _) in it) glyphs.Add(g);
        return CoverageSerializeSerialize(s, outp + 2, glyphs);
    }

    /// <summary><c>serialize_coverage_offset_array</c>: every offset must subset.</summary>
    internal static bool SerializeCoverageOffsetArray(SubsetContext c, byte[] t, int baseOff, int arr)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, arr);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            len++;
            if (!s.ExtendSize(outp, 2 + (len * 2L))) return false;
            s.PutU16(outp, len);
            int o = outp + 2 + (int)((len - 1) * 2);
            int src = Off16(t, baseOff, arr + 2 + (i * 2) - baseOff);
            if (!SerializeSubset(s, o, 2, src, x => CoverageSubset(c, t, x))) return false;
        }
        return true;
    }
}
