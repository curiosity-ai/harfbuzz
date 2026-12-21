// Port of MATH subsetting, closure and variation-index collection (hb-ot-math-table.hh).
using HarfBuzz.OT;
using HarfBuzz.Subset.Layout;
using HarfBuzz.Subset.Var;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Tables;

internal static class MathSubset
{
    private static bool HasData(byte[] t) => t.Length >= 10 && R.U32(t, 0) != 0;

    // ---- closure ----

    /// <summary><c>MATH::closure_glyphs</c>.</summary>
    public static void Closure(SubsetPlan plan, Set glyphset)
    {
        byte[] t = plan.Source.ReferenceTable(new Tag(OtTags.Math)).ToArray();
        if (!HasData(t)) return;
        int mv = RootOff16(t, 8);
        if (mv == 0) return;
        Set variants = new();
        int vertCov = Off16(t, mv, 2), horizCov = Off16(t, mv, 4);
        int vertCount = R.U16(t, mv + 6), horizCount = R.U16(t, mv + 8);
        void Walk(int cov, int start, int count)
        {
            if (cov == 0) return;
            foreach ((uint g, int i) in ZipCoverage(t, cov, count))
            {
                if (!glyphset.Has(g)) continue;
                int con = Off16(t, mv, 10 + ((start + i) * 2));
                if (con == 0) continue;
                int asm = Off16(t, con, 0);
                if (asm != 0)
                {
                    int n = R.U16(t, asm + 4);
                    for (int k = 0; k < n; k++) variants.Add(R.U16(t, asm + 6 + (k * 10)));
                }
                int vn = R.U16(t, con + 2);
                for (int k = 0; k < vn; k++) variants.Add(R.U16(t, con + 4 + (k * 4)));
            }
        }
        Walk(vertCov, 0, vertCount);
        Walk(horizCov, vertCount, horizCount);
        glyphset.Union(variants);
    }

    // ---- variation indices ----

    private static void Device(VarIndicesContext c, byte[] t, int dev)
    {
        if (dev > 0 && R.U16(t, dev + 4) == 0x8000) c.Indices.Add(R.U32(t, dev));
    }

    private static void ValueRecord(VarIndicesContext c, byte[] t, int rec, int baseOff) => Device(c, t, Off16(t, baseOff, rec + 2 - baseOff));

    /// <summary><c>MATH::collect_variation_indices</c>.</summary>
    public static void CollectVariationIndices(VarIndicesContext c, byte[] t, Set variantGlyphSet)
    {
        if (!HasData(t)) return;
        int consts = RootOff16(t, 4);
        if (consts != 0)
            for (int i = 0; i < 51; i++) ValueRecord(c, t, consts + 8 + (i * 4), consts);
        int info = RootOff16(t, 6);
        if (info != 0)
        {
            foreach (int list in new[] { Off16(t, info, 0), Off16(t, info, 2) })
            {
                if (list == 0) continue;
                foreach ((uint g, int i) in ZipCoverage(t, Off16(t, list, 0), R.U16(t, list + 2)))
                    if (c.GlyphSet.Has(g)) ValueRecord(c, t, list + 4 + (i * 4), list);
            }
            int ki = Off16(t, info, 6);
            if (ki != 0)
            {
                foreach ((uint g, int i) in ZipCoverage(t, Off16(t, ki, 0), R.U16(t, ki + 2)))
                {
                    if (!c.GlyphSet.Has(g)) continue;
                    int rec = ki + 4 + (i * 8);
                    for (int k = 0; k < 4; k++)
                    {
                        int kern = Off16(t, ki, rec + (k * 2) - ki);
                        if (kern == 0) continue;
                        int n = (2 * R.U16(t, kern)) + 1;
                        for (int j = 0; j < n; j++) ValueRecord(c, t, kern + 2 + (j * 4), kern);
                    }
                }
            }
        }
        int mv = RootOff16(t, 8);
        if (mv != 0)
        {
            int vertCount = R.U16(t, mv + 6), horizCount = R.U16(t, mv + 8);
            void Walk(int cov, int start, int count)
            {
                foreach ((uint g, int i) in ZipCoverage(t, cov, count))
                {
                    if (!variantGlyphSet.Has(g)) continue;
                    int con = Off16(t, mv, 10 + ((start + i) * 2));
                    int asm = Off16(t, con, 0);
                    if (asm != 0) ValueRecord(c, t, asm, asm);
                }
            }
            Walk(Off16(t, mv, 2), 0, vertCount);
            Walk(Off16(t, mv, 4), vertCount, horizCount);
        }
    }

    // ---- subset ----

    private sealed class Ctx(SubsetContext c, byte[] t)
    {
        public readonly Serializer S = c.Serializer;
        public readonly SubsetPlan Plan = c.Plan;
        public readonly byte[] T = t;
        public Dictionary<uint, (uint NewIdx, int Delta)> Map => Plan.LayoutVariationIdxDeltaMap;
    }

    /// <summary><c>MathValueRecord::copy</c>; false on failure.</summary>
    private static bool CopyValueRecord(Ctx x, int rec, int baseOff)
    {
        Serializer s = x.S;
        int o = s.Embed(R.Slice(x.T, rec, 4));
        if (o < 0) return false;
        int dev = Off16(x.T, baseOff, rec + 2 - baseOff);
        uint varIdx = GposSubset.DeviceVariationIndex(x.T, dev);
        if (x.Map.TryGetValue(varIdx, out (uint NewIdx, int Delta) nd) &&
            !s.CheckAssignI16(o, R.I16(x.T, rec) + (long)nd.Delta, SerializeError.IntOverflow))
            return false;
        GposSubset.CopyOffsetTarget(s, o + 2, x.T, dev, x.Map);
        return true;
    }

    private static bool ConstantsCopy(Ctx x, int consts)
    {
        if (x.S.Embed(R.Slice(x.T, consts, 8)) < 0) return false;
        for (int i = 0; i < 51; i++)
            if (!CopyValueRecord(x, consts + 8 + (i * 4), consts)) return false;
        return x.S.Embed(R.Slice(x.T, consts + 212, 2)) >= 0;
    }

    private static uint MapGlyph(Ctx x, uint g) => x.Plan.GlyphMap.TryGetValue(g, out uint n) ? n : 0xFFFFFFFF;

    /// <summary>MathItalicsCorrectionInfo / MathTopAccentAttachment subset.</summary>
    private static bool ValueListSubset(Ctx x, int list)
    {
        Serializer s = x.S;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(x.T, Off16(x.T, list, 0), R.U16(x.T, list + 2)))
        {
            if (!x.Plan.GlyphsetMathed.Has(g)) continue;
            if (!CopyValueRecord(x, list + 4 + (i * 4), list)) continue;
            s.PutU16(outp + 2, ++len);
            newCoverage.Add(MapGlyph(x, g));
        }
        CoverageSerializeSerialize(s, outp, newCoverage);
        return true;
    }

    private static bool KernCopy(Ctx x, int kern)
    {
        if (x.S.Embed(R.Slice(x.T, kern, 2)) < 0) return false;
        int n = (2 * R.U16(x.T, kern)) + 1;
        for (int i = 0; i < n; i++)
            if (!CopyValueRecord(x, kern + 2 + (i * 4), kern)) return false;
        return true;
    }

    private static bool KernInfoSubset(Ctx x, int ki)
    {
        Serializer s = x.S;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(x.T, Off16(x.T, ki, 0), R.U16(x.T, ki + 2)))
        {
            if (!x.Plan.GlyphsetMathed.Has(g)) continue;
            int rec = ki + 4 + (i * 8);
            int o = s.Embed(R.Slice(x.T, rec, 8));
            if (o < 0) continue;
            for (int k = 0; k < 4; k++)
            {
                s.PutU16(o + (k * 2), 0);
                int kern = Off16(x.T, ki, rec + (k * 2) - ki);
                if (kern == 0) continue;
                s.Push();
                KernCopy(x, kern);
                s.AddLink(o + (k * 2), 2, s.PopPack());
            }
            s.PutU16(outp + 2, ++len);
            newCoverage.Add(MapGlyph(x, g));
        }
        CoverageSerializeSerialize(s, outp, newCoverage);
        return true;
    }

    private static bool GlyphInfoSubset(Ctx x, int info)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int o = s.Embed(R.Slice(t, info, 8));
        if (o < 0) return false;
        SerializeSubset(s, o, 2, Off16(t, info, 0), l => ValueListSubset(x, l));
        SerializeSubset(s, o + 2, 2, Off16(t, info, 2), l => ValueListSubset(x, l));
        List<uint> ext = [];
        int cov = Off16(t, info, 4);
        if (cov != 0)
        {
            // hb_take (num_glyphs): at most as many coverage entries as the face has glyphs.
            List<uint> it = [];
            OT.Layout.CoverageSet.Iterate(t, cov, it, x.Plan.Source.GlyphCount);
            foreach (uint g in it)
                if (x.Plan.GlyphsetMathed.Has(g)) ext.Add(MapGlyph(x, g));
        }
        if (ext.Count > 0) CoverageSerializeSerialize(s, o + 4, ext);
        else s.PutU16(o + 4, 0);
        SerializeSubset(s, o + 6, 2, Off16(t, info, 6), l => KernInfoSubset(x, l));
        return true;
    }

    private static bool AssemblySubset(Ctx x, int asm)
    {
        Serializer s = x.S;
        if (!CopyValueRecord(x, asm, asm)) return false;
        int n = R.U16(x.T, asm + 4);
        int c = s.AllocateSize(2);
        if (c < 0) return false;
        s.PutU16(c, (uint)n);
        for (int i = 0; i < n; i++)
        {
            int rec = asm + 6 + (i * 10);
            int o = s.Embed(R.Slice(x.T, rec, 10));
            if (o < 0) return false;
            if (!s.CheckAssignU16(o, MapGlyph(x, R.U16(x.T, rec)), SerializeError.IntOverflow)) return false;
        }
        return true;
    }

    private static bool ConstructionSubset(Ctx x, int con)
    {
        Serializer s = x.S;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        SerializeSubset(s, outp, 2, Off16(x.T, con, 0), a => AssemblySubset(x, a));
        int n = R.U16(x.T, con + 2);
        s.PutU16(outp + 2, (uint)n);
        for (int i = 0; i < n; i++)
        {
            int rec = con + 4 + (i * 4);
            int o = s.Embed(R.Slice(x.T, rec, 4));
            if (o < 0) return false;
            if (!s.CheckAssignU16(o, MapGlyph(x, R.U16(x.T, rec)), SerializeError.IntOverflow)) return false;
        }
        return true;
    }

    private static bool VariantsSubset(Ctx x, int mv)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int outp = s.AllocateSize(10);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, mv));
        int vertCount = R.U16(t, mv + 6), horizCount = R.U16(t, mv + 8);
        List<uint> newVert = [], newHori = [];
        Set indices = new();
        void Collect(List<uint> nc, int cov, int i, int end)
        {
            if (cov == 0) return;
            List<uint> it = [];
            OT.Layout.CoverageSet.Iterate(t, cov, it);
            foreach (uint g in it)
            {
                if (i >= end) return;
                if (x.Plan.GlyphsetGsub.Has(g))
                {
                    nc.Add(MapGlyph(x, g));
                    indices.Add((uint)i);
                }
                i++;
            }
        }
        Collect(newVert, Off16(t, mv, 2), 0, vertCount);
        Collect(newHori, Off16(t, mv, 4), vertCount, vertCount + horizCount);
        s.PutU16(outp + 6, (uint)newVert.Count);
        s.PutU16(outp + 8, (uint)newHori.Count);
        foreach (uint i in indices)
        {
            int o = s.Embed(R.Slice(t, mv + 10 + ((int)i * 2), 2));
            if (o < 0) return false;
            SerializeSubset(s, o, 2, Off16(t, mv, 10 + ((int)i * 2)), c => ConstructionSubset(x, c));
        }
        if (newVert.Count > 0) CoverageSerializeSerialize(s, outp + 2, newVert);
        if (newHori.Count > 0) CoverageSerializeSerialize(s, outp + 4, newHori);
        return true;
    }

    public static bool Subset(SubsetContext c)
    {
        byte[] t = c.SourceArray;
        if (!HasData(t) || R.U16(t, 0) != 1) return false;
        Ctx x = new(c, t);
        Serializer s = c.Serializer;
        int o = s.Embed(R.Slice(t, 0, 10));
        if (o < 0) return false;
        s.PutU16(o + 4, 0);
        int consts = RootOff16(t, 4);
        if (consts != 0)
        {
            s.Push();
            ConstantsCopy(x, consts);
            s.AddLink(o + 4, 2, s.PopPack());
        }
        SerializeSubset(s, o + 6, 2, RootOff16(t, 6), i => GlyphInfoSubset(x, i));
        SerializeSubset(s, o + 8, 2, RootOff16(t, 8), v => VariantsSubset(x, v));
        return true;
    }
}
