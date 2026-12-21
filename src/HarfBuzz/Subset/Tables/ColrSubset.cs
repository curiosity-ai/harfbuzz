// Port of COLR / CPAL subsetting (OT/Color/COLR/COLR.hh, colrv1-closure.hh, OT/Color/CPAL/CPAL.hh) and of
// the COLR closure of hb-subset-plan.cc (_colr_closure, remap_colrv1_delta_set_index_indices).
// Partial instancing of COLRv1 is not ported: with normalized coordinates the table is dropped.
using HarfBuzz.OT.Var;
using HarfBuzz.OT;
using HarfBuzz.Subset.Var;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Tables;

/// <summary>Reads of a COLR table at absolute offsets.</summary>
internal readonly struct ColrTable(byte[] t)
{
    public const uint NoVariation = 0xFFFFFFFF;
    public readonly byte[] T = t;

    public bool Valid => T.Length >= 14;
    public uint Version => R.U16(T, 0);
    public int NumBaseGlyphs => R.U16(T, 2);
    public int BaseGlyphs => (int)R.U32(T, 4);
    public int Layers => (int)R.U32(T, 8);
    public int NumLayers => R.U16(T, 12);

    private int V1Off(int at) => Version >= 1 && T.Length >= 34 ? RootOff32(T, at) : 0;
    public int BaseGlyphList => V1Off(14);
    public int LayerList => V1Off(18);
    public int ClipList => V1Off(22);
    public int VarIdxMap => V1Off(26);
    public int VarStore => V1Off(30);

    public uint BaseGlyphListCount => BaseGlyphList == 0 ? 0 : R.U32(T, BaseGlyphList);
    public uint LayerListCount => LayerList == 0 ? 0 : R.U32(T, LayerList);

    public int LayerPaint(uint i) => LayerList == 0 || i >= LayerListCount ? 0 : Off32(T, LayerList, 4 + ((int)i * 4));

    /// <summary><c>get_base_glyph_record</c>: the record offset, or -1.</summary>
    public int BaseGlyphRecord(uint gid)
    {
        // baseGlyphsZ is an NNOffset32To: 0 is the start of the table.
        int lo = 0, hi = NumBaseGlyphs - 1, b = BaseGlyphs;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            uint g = R.U16(T, b + (mid * 6));
            if (gid < g) hi = mid - 1;
            else if (gid > g) lo = mid + 1;
            else return b + (mid * 6);
        }
        return -1;
    }

    /// <summary>The paint of the BaseGlyphPaintRecord of <paramref name="gid"/>, or 0.</summary>
    public int BaseGlyphPaint(uint gid)
    {
        int list = BaseGlyphList;
        if (list == 0) return 0;
        int lo = 0, hi = (int)BaseGlyphListCount - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int rec = list + 4 + (mid * 6);
            uint g = R.U16(T, rec);
            if (gid < g) hi = mid - 1;
            else if (gid > g) lo = mid + 1;
            else return Off32(T, list, rec + 2 - list);
        }
        return 0;
    }

    public bool HasBaseGlyphPaint(uint gid) => BaseGlyphPaint(gid) != 0 || HasBaseGlyphPaintRecord(gid);

    private bool HasBaseGlyphPaintRecord(uint gid)
    {
        int list = BaseGlyphList;
        if (list == 0) return false;
        int lo = 0, hi = (int)BaseGlyphListCount - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            uint g = R.U16(T, list + 4 + (mid * 6));
            if (gid < g) hi = mid - 1;
            else if (gid > g) lo = mid + 1;
            else return true;
        }
        return false;
    }
}

internal static class ColrClosure
{
    private const int MaxNestingLevel = 64;

    private sealed class Context(ColrTable colr, Set glyphs, Set layerIndices, Set paletteIndices, Set variationIndices)
    {
        public readonly ColrTable Colr = colr;
        public readonly Set VisitedPaint = new();
        public Set Glyphs = glyphs;
        public readonly Set LayerIndices = layerIndices;
        public readonly Set PaletteIndices = paletteIndices;
        public readonly Set VariationIndices = variationIndices;
        public uint NumVarIdxes = 1;
        public int NestingLevelLeft = MaxNestingLevel;

        public void AddVarIdxes(uint first, uint num)
        {
            if (num == 0 || first == ColrTable.NoVariation) return;
            ulong last = (ulong)first + num - 1;
            if (last >= ColrTable.NoVariation) last = ColrTable.NoVariation - 1;
            VariationIndices.AddRange(first, (uint)last);
        }
    }

    /// <summary><c>hb_colrv1_closure_context_t::dispatch</c> for a Paint.</summary>
    private static void Dispatch(Context c, int paint)
    {
        if (paint == 0) return;
        if (c.NestingLevelLeft == 0) return;
        if (c.VisitedPaint.Has((uint)paint)) return;
        c.VisitedPaint.Add((uint)paint);
        c.NestingLevelLeft--;
        PaintClosure(c, paint);
        c.NestingLevelLeft++;
    }

    private static int Off24(byte[] t, int b, int at)
    {
        uint o = R.U24(t, b + at);
        return o == 0 ? 0 : b + (int)o;
    }

    private static void ColorLineClosure(Context c, int line, bool var)
    {
        if (line == 0) return;
        byte[] t = c.Colr.T;
        int n = R.U16(t, line + 1);
        int size = var ? 10 : 6;
        for (int i = 0; i < n; i++)
        {
            int stop = line + 3 + (i * size);
            c.PaletteIndices.Add(R.U16(t, stop + 2));
            if (var) c.AddVarIdxes(R.U32(t, stop + 6), 2);
        }
    }

    private static void PaintClosure(Context c, int p)
    {
        byte[] t = c.Colr.T;
        int format = t[p];
        // Variable<T>: the var index follows T.
        void Var(int size, uint num)
        {
            c.AddVarIdxes(R.U32(t, p + size), num);
        }
        switch (format)
        {
            case 1:
            {
                uint count = c.Colr.LayerListCount;
                uint first = Math.Min(R.U32(t, p + 2), count);
                uint num = Math.Min((uint)t[p + 1], count - first);
                if (num != 0 && first != Set.Invalid) c.LayerIndices.AddRange(first, (uint)Math.Min((ulong)first + num - 1, Set.Invalid - 1));
                for (uint i = first; i < first + num; i++) Dispatch(c, c.Colr.LayerPaint(i));
                return;
            }
            case 2:
            case 3:
                c.PaletteIndices.Add(R.U16(t, p + 1));
                if (format == 3) Var(5, 1);
                return;
            case 4:
            case 5:
                ColorLineClosure(c, Off24(t, p, 1), format == 5);
                if (format == 5) Var(16, 6);
                return;
            case 6:
            case 7:
                ColorLineClosure(c, Off24(t, p, 1), format == 7);
                if (format == 7) Var(16, 6);
                return;
            case 8:
            case 9:
                ColorLineClosure(c, Off24(t, p, 1), format == 9);
                if (format == 9) Var(12, 4);
                return;
            case 10:
                c.Glyphs.Add(R.U16(t, p + 4));
                Dispatch(c, Off24(t, p, 1));
                return;
            case 33:
                c.Glyphs.Add(R.U24(t, p + 4));
                Dispatch(c, Off24(t, p, 1));
                return;
            case 11:
            {
                uint gid = R.U16(t, p + 1);
                int paint = c.Colr.BaseGlyphPaint(gid);
                if (paint == 0 && !c.Colr.HasBaseGlyphPaint(gid)) return;
                c.Glyphs.Add(gid);
                Dispatch(c, paint);
                return;
            }
            case 12:
            case 13:
                Dispatch(c, Off24(t, p, 1));
                if (format == 13)
                {
                    int tr = Off24(t, p, 4);
                    if (tr != 0) c.AddVarIdxes(R.U32(t, tr + 24), 6);
                }
                return;
            case 32:
                Dispatch(c, Off24(t, p, 1));
                Dispatch(c, Off24(t, p, 5));
                return;
        }
        if (format is >= 14 and <= 31)
        {
            Dispatch(c, Off24(t, p, 1));
            if ((format & 1) == 1)
            {
                (int size, uint num) = TransformInfo(format);
                Var(size, num);
            }
        }
    }

    /// <summary>The size of T and the number of variable fields, for formats 14 to 31.</summary>
    public static (int Size, uint Num) TransformInfo(int format) => (format & ~1) switch
    {
        14 => (8, 2),
        16 => (8, 2),
        18 => (12, 4),
        20 => (6, 1),
        22 => (10, 3),
        24 => (6, 1),
        26 => (10, 3),
        28 => (8, 2),
        30 => (12, 4),
        _ => (0, 0),
    };

    /// <summary><c>_colr_closure</c>.</summary>
    public static void Closure(SubsetPlan plan, Set glyphsColred)
    {
        // plan->source->table.COLR: the sanitized table (empty when COLR::sanitize rejects it).
        byte[] t = plan.Source.ReferenceSanitizedTable(OtTags.Colr).ToArray();
        ColrTable colr = new(t);
        if (!colr.Valid) return;

        Set paletteIndices = new(), layerIndices = new();
        // COLRv0 closure_glyphs
        Set glyphsetV0 = new();
        if (colr.NumBaseGlyphs != 0 && colr.NumLayers != 0)
        {
            Set v0Layers = new();
            foreach (uint g in glyphsColred)
            {
                int rec = colr.BaseGlyphRecord(g);
                if (rec < 0) continue;
                CollectV0LayerIndices(colr, rec, v0Layers);
            }
            foreach (uint idx in v0Layers) glyphsetV0.Add(R.U16(t, colr.Layers + ((int)idx * 4)));
        }
        glyphsColred.Union(glyphsetV0);

        Set variationIndices = new(), deltaSetIndices = new();
        if (colr.Version >= 1)
        {
            Set visitedGlyphs = new();
            Context c = new(colr, visitedGlyphs, layerIndices, paletteIndices, variationIndices);
            int list = colr.BaseGlyphList;
            uint n = colr.BaseGlyphListCount;
            for (int i = 0; i < n; i++)
            {
                int rec = list + 4 + (i * 6);
                if (!glyphsColred.Has(R.U16(t, rec))) continue;
                Dispatch(c, Off32(t, list, rec + 2 - list));
            }
            glyphsColred.Union(visitedGlyphs);
            int clip = colr.ClipList;
            c.Glyphs = glyphsColred;
            if (clip != 0)
            {
                uint cn = R.U32(t, clip + 1);
                for (int i = 0; i < cn; i++)
                {
                    int rec = clip + 5 + (i * 7);
                    if (!glyphsColred.Intersects(R.U16(t, rec), R.U16(t, rec + 2))) continue;
                    int box = Off24(t, clip, rec + 4 - clip);
                    if (box != 0 && t[box] == 2) c.AddVarIdxes(R.U32(t, box + 9), 4);
                }
            }
            if (colr.VarIdxMap != 0)
            {
                deltaSetIndices.SetFrom(variationIndices);
                variationIndices.Clear();
                foreach (uint d in deltaSetIndices) variationIndices.Add(HarfBuzz.OT.Var.DeltaSetIndexMap.Map(t, colr.VarIdxMap, d));
            }
        }

        // closure_V0palette_indices
        if (colr.NumBaseGlyphs != 0 && colr.NumLayers != 0)
        {
            Set v0Layers = new();
            for (int i = 0; i < colr.NumBaseGlyphs; i++)
            {
                int rec = colr.BaseGlyphs + (i * 6);
                if (!glyphsColred.Has(R.U16(t, rec))) continue;
                CollectV0LayerIndices(colr, rec, v0Layers);
            }
            foreach (uint idx in v0Layers) paletteIndices.Add(R.U16(t, colr.Layers + ((int)idx * 4) + 2));
        }

        SubsetPlanLayout.RemapIndexes(layerIndices, plan.Colrv1Layers);
        uint newIdx = 0;
        foreach (uint pi in paletteIndices)
        {
            if (pi == 0xFFFF)
            {
                plan.ColrPalettes[pi] = pi;
                continue;
            }
            plan.ColrPalettes[pi] = newIdx++;
        }

        int vs = colr.VarStore;
        if (vs != 0 && !variationIndices.IsEmpty)
        {
            plan.Colrv1VarstoreInnerMaps = LayoutVarIndices.GenerateVarstoreInnerMaps(t, vs, variationIndices);
            if (!plan.AllAxesPinned)
                LayoutVarIndices.RemapVariationIndices(t, vs, variationIndices, plan.NormalizedCoords, false, plan.AllAxesPinned,
                    plan.Colrv1VariationIdxDeltaMap);
        }
        if (!plan.AllAxesPinned && colr.VarIdxMap != 0)
            RemapDeltaSetIndexIndices(t, colr.VarIdxMap, deltaSetIndices, plan.Colrv1VariationIdxDeltaMap, plan.Colrv1NewDeltasetIdxVaridxMap);
    }

    private static void CollectV0LayerIndices(ColrTable colr, int rec, Set layerIndices)
    {
        uint first = R.U16(colr.T, rec + 2), num = R.U16(colr.T, rec + 4);
        // as_array (numLayers).sub_array (first, num)
        uint count = first >= colr.NumLayers ? 0 : Math.Min(num, (uint)colr.NumLayers - first);
        if (count == 0) return;
        layerIndices.AddRange(first, first + count - 1);
    }

    /// <summary><c>remap_colrv1_delta_set_index_indices</c>.</summary>
    private static void RemapDeltaSetIndexIndices(byte[] t, int map, Set deltaSetIdxes, Dictionary<uint, (uint NewIdx, int Delta)> varIdxDeltaMap,
        Dictionary<uint, uint> newDeltasetIdxVaridxMap)
    {
        if (HarfBuzz.OT.Var.DeltaSetIndexMap.GetMapCount(t, map) == 0) return;
        Dictionary<uint, (uint, int)> deltaSetIdxDeltaMap = [];
        uint newDeltaSetIdx = 0;
        foreach (uint d in deltaSetIdxes)
        {
            uint varIdx = HarfBuzz.OT.Var.DeltaSetIndexMap.Map(t, map, d);
            uint newVarIdx = ColrTable.NoVariation;
            int delta = 0;
            if (varIdx != ColrTable.NoVariation)
            {
                if (!varIdxDeltaMap.TryGetValue(varIdx, out (uint NewIdx, int Delta) nd)) continue;
                (newVarIdx, delta) = nd;
            }
            newDeltasetIdxVaridxMap[newDeltaSetIdx] = newVarIdx;
            deltaSetIdxDeltaMap[d] = (newDeltaSetIdx, delta);
            newDeltaSetIdx++;
        }
        varIdxDeltaMap.Clear();
        foreach (KeyValuePair<uint, (uint, int)> kv in deltaSetIdxDeltaMap) varIdxDeltaMap[kv.Key] = kv.Value;
    }
}

internal static class ColrSubset
{
    private static int Off24(byte[] t, int b, int at)
    {
        uint o = R.U24(t, b + at);
        return o == 0 ? 0 : b + (int)o;
    }

    /// <summary><c>Offset24To&lt;T&gt;::serialize_subset</c>.</summary>
    private static bool SerializeSubset24(Serializer s, int outPos, int src, Func<int, bool> dispatch) =>
        SerializeSubset(s, outPos, 3, src, dispatch);

    private sealed class Ctx(SubsetContext c, byte[] t)
    {
        public readonly SubsetContext C = c;
        public readonly Serializer S = c.Serializer;
        public readonly SubsetPlan Plan = c.Plan;
        public readonly byte[] T = t;

        // ItemVarStoreInstancer over the source store and delta-set index map at the plan's coordinates.
        public int VarStore, VarIdxMap;
        public int[] Coords = [];

        public bool Instancing => Coords.Length != 0;

        /// <summary><c>instancer (varIdx, offset)</c>.</summary>
        public float Delta(uint varIdx, uint offset)
        {
            if (Coords.Length == 0 || varIdx == ColrTable.NoVariation) return 0;
            ulong index = (ulong)varIdx + offset;
            if (index >= ColrTable.NoVariation) return 0;
            uint v = (uint)index;
            if (VarIdxMap != 0) v = HarfBuzz.OT.Var.DeltaSetIndexMap.Map(T, VarIdxMap, v);
            return VarStore == 0 ? 0 : HarfBuzz.OT.Var.ItemVariationStore.GetDelta(T, VarStore, v, Coords);
        }

        /// <summary>The instancer applies to a value with this var index base.</summary>
        public bool Applies(uint varIdxBase) => Instancing && !Plan.PinnedAtDefault && varIdxBase != ColrTable.NoVariation;
    }

    private static float RoundF(float v) => HbMath.RoundF(v);

    private static int ClampI16(double v) => v >= 32767 ? 32767 : v <= -32768 ? -32768 : (int)v;

    private static int ClampU16(double v) => v >= 65535 ? 65535 : v <= 0 ? 0 : (int)v;

    /// <summary><c>F2DOT14::to_float (offset)</c>.</summary>
    private static float F2Dot14(byte[] t, int at, float offset) => (R.I16(t, at) + offset) * (1f / 16384);

    /// <summary><c>set_fixed_clamped</c> for an F2DOT14 field.</summary>
    private static void SetF2Dot14Clamped(Serializer s, int pos, float value)
    {
        float r = RoundF(value / (1f / 16384));
        s.PutI16(pos, r >= 32767 ? 32767 : r <= -32768 ? -32768 : (int)r);
    }

    /// <summary><c>set_fixed_clamped</c> for a 16.16 field.</summary>
    private static void SetFixedClamped(Serializer s, int pos, float value)
    {
        double r = RoundF(value / (1f / 65536));
        s.PutI32(pos, r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : (int)r);
    }

    /// <summary>A FWORD field plus a rounded delta, clamped to int16.</summary>
    private static void FoldI16(Ctx x, int o, int src, uint varIdxBase, uint offset) =>
        x.S.PutI16(o, ClampI16(R.I16(x.T, src) + (double)RoundF(x.Delta(varIdxBase, offset))));

    /// <summary>An F2DOT14 field with its delta, <c>set_fixed_clamped</c>.</summary>
    private static void FoldF2Dot14(Ctx x, int o, int src, uint varIdxBase, uint offset) =>
        SetF2Dot14Clamped(x.S, o, F2Dot14(x.T, src, x.Delta(varIdxBase, offset)));

    /// <summary><c>Variable&lt;T&gt;::subset</c>'s tail: the remapped var index base.</summary>
    private static bool EmbedVarIdx(Ctx x, uint varIdxBase)
    {
        if (x.Plan.AllAxesPinned) return true;
        uint newVarIdx = varIdxBase;
        if (varIdxBase != ColrTable.NoVariation)
        {
            if (!x.Plan.Colrv1VariationIdxDeltaMap.TryGetValue(varIdxBase, out (uint NewIdx, int Delta) nd)) return false;
            newVarIdx = nd.NewIdx;
        }
        int o = x.S.AllocateSize(4);
        if (o < 0) return false;
        x.S.PutU32(o, newVarIdx);
        return true;
    }

    private static int Embed(Ctx x, int src, int size) => x.S.Embed(R.Slice(x.T, src, size));

    private static bool PaletteFix(Ctx x, int pos, uint palette)
    {
        uint v = x.Plan.ColrPalettes.TryGetValue(palette, out uint n) ? n : 0xFFFFFFFF;
        return x.S.CheckAssignU16(pos, v, SerializeError.IntOverflow);
    }

    private static bool ColorLineSubset(Ctx x, int line, bool var)
    {
        Serializer s = x.S;
        int outp = s.AllocateSize(3);
        if (outp < 0) return false;
        s.PutU8(outp, x.T[line]);
        int n = R.U16(x.T, line + 1);
        s.PutU16(outp + 1, (uint)n);
        int size = var ? 10 : 6;
        for (int i = 0; i < n; i++)
        {
            int stop = line + 3 + (i * size);
            int o = Embed(x, stop, 6);
            if (o < 0) return false;
            uint vib = var ? R.U32(x.T, stop + 6) : ColrTable.NoVariation;
            if (x.Applies(vib))
            {
                FoldF2Dot14(x, o, stop, vib, 0);
                float a = F2Dot14(x.T, stop + 4, x.Delta(vib, 1));
                SetF2Dot14Clamped(s, o + 4, x.Plan.AllAxesPinned ? Math.Clamp(a, 0f, 1f) : a);
            }
            if (!PaletteFix(x, o + 2, R.U16(x.T, stop + 2))) return false;
            if (var && !EmbedVarIdx(x, vib)) return false;
        }
        return true;
    }

    private static bool PaintSubset(Ctx x, int p)
    {
        byte[] t = x.T;
        Serializer s = x.S;
        int format = t[p];
        bool pinned = x.Plan.AllAxesPinned;
        switch (format)
        {
            case 1:
            {
                int o = Embed(x, p, 6);
                if (o < 0) return false;
                uint first = 0;
                if (t[p + 1] != 0) first = x.Plan.Colrv1Layers.TryGetValue(R.U32(t, p + 2), out uint f) ? f : 0xFFFFFFFF;
                s.PutU32(o + 2, first);
                return true;
            }
            case 2:
            case 3:
            {
                int o = Embed(x, p, 5);
                if (o < 0) return false;
                uint vib = format == 3 ? R.U32(t, p + 5) : ColrTable.NoVariation;
                if (x.Applies(vib))
                {
                    float a = F2Dot14(t, p + 3, x.Delta(vib, 0));
                    SetF2Dot14Clamped(s, o + 3, pinned ? Math.Clamp(a, 0f, 1f) : a);
                }
                if (format == 3 && pinned) s.PutU8(o, 2);
                if (!PaletteFix(x, o + 1, R.U16(t, p + 1))) return false;
                return format == 2 || EmbedVarIdx(x, R.U32(t, p + 5));
            }
            case 4:
            case 5:
            case 6:
            case 7:
            case 8:
            case 9:
            {
                int size = format <= 7 ? 16 : 12;
                bool var = (format & 1) == 1;
                uint vib = var ? R.U32(t, p + size) : ColrTable.NoVariation;
                if (format == 7 && x.Applies(vib) && (pinned || ConstantAfterPinning(x)) &&
                    (R.U16(t, p + 8) + (double)RoundF(x.Delta(vib, 2)) < 0 || R.U16(t, p + 14) + (double)RoundF(x.Delta(vib, 5)) < 0))
                {
                    if (!RadialSubsetNonnegative(x, p, vib)) return false;
                    return EmbedVarIdx(x, vib);
                }
                int o = Embed(x, p, size);
                if (o < 0) return false;
                if (x.Applies(vib))
                {
                    if (format == 5)
                    {
                        for (int k = 0; k < 6; k++) FoldI16(x, o + 4 + (k * 2), p + 4 + (k * 2), vib, (uint)k);
                    }
                    else if (format == 7)
                    {
                        for (int k = 0; k < 6; k++)
                        {
                            if (k == 2 || k == 5) s.PutU16(o + 4 + (k * 2), (uint)ClampU16(R.U16(t, p + 4 + (k * 2)) + (double)RoundF(x.Delta(vib, (uint)k))));
                            else FoldI16(x, o + 4 + (k * 2), p + 4 + (k * 2), vib, (uint)k);
                        }
                    }
                    else
                    {
                        FoldI16(x, o + 4, p + 4, vib, 0);
                        FoldI16(x, o + 6, p + 6, vib, 1);
                        FoldF2Dot14(x, o + 8, p + 8, vib, 2);
                        FoldF2Dot14(x, o + 10, p + 10, vib, 3);
                    }
                }
                if (var && pinned) s.PutU8(o, (uint)format - 1);
                if (!SerializeSubset24(s, o + 1, Off24(t, p, 1), l => ColorLineSubset(x, l, var))) return false;
                return !var || EmbedVarIdx(x, R.U32(t, p + size));
            }
            case 10:
            case 33:
            {
                int gs = format == 10 ? 2 : 3;
                int o = Embed(x, p, 4 + gs);
                if (o < 0) return false;
                uint gid = format == 10 ? R.U16(t, p + 4) : R.U24(t, p + 4);
                uint ng = x.Plan.GlyphMap.TryGetValue(gid, out uint g) ? g : 0xFFFFFFFF;
                if (format == 10)
                {
                    if (!s.CheckAssignU16(o + 4, ng, SerializeError.IntOverflow)) return false;
                }
                else if (!s.CheckAssignU24(o + 4, ng, SerializeError.IntOverflow))
                {
                    return false;
                }
                return SerializeSubset24(s, o + 1, Off24(t, p, 1), q => PaintSubset(x, q));
            }
            case 11:
            {
                int o = Embed(x, p, 3);
                if (o < 0) return false;
                uint ng = x.Plan.GlyphMap.TryGetValue(R.U16(t, p + 1), out uint g) ? g : 0xFFFFFFFF;
                return s.CheckAssignU16(o + 1, ng, SerializeError.IntOverflow);
            }
            case 12:
            case 13:
            {
                int o = Embed(x, p, 7);
                if (o < 0) return false;
                bool var = format == 13;
                if (!SerializeSubset24(s, o + 4, Off24(t, p, 4), a =>
                    {
                        int ao = Embed(x, a, 24);
                        if (ao < 0) return false;
                        uint vib = var ? R.U32(t, a + 24) : ColrTable.NoVariation;
                        if (x.Applies(vib))
                        {
                            for (int k = 0; k < 6; k++)
                            {
                                double r = Math.Floor(R.I32(t, a + (k * 4)) + (double)x.Delta(vib, (uint)k) + 0.5);
                                s.PutI32(ao + (k * 4), r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : (int)r);
                            }
                        }
                        return !var || EmbedVarIdx(x, vib);
                    }))
                    return false;
                if (var && pinned) s.PutU8(o, 12);
                return SerializeSubset24(s, o + 1, Off24(t, p, 1), q => PaintSubset(x, q));
            }
            case 32:
            {
                int o = Embed(x, p, 8);
                if (o < 0) return false;
                bool ret = SerializeSubset24(s, o + 1, Off24(t, p, 1), q => PaintSubset(x, q));
                ret |= SerializeSubset24(s, o + 5, Off24(t, p, 5), q => PaintSubset(x, q));
                return ret;
            }
        }
        if (format is >= 14 and <= 31)
        {
            (int size, _) = ColrClosure.TransformInfo(format);
            bool var = (format & 1) == 1;
            uint vib = var ? R.U32(t, p + size) : ColrTable.NoVariation;
            if (pinned && x.Applies(vib) && format is 17 or 19 or 21 or 23)
            {
                bool uniform = format >= 21;
                float sx = RoundF(F2Dot14(t, p + 4, x.Delta(vib, 0)) * 16384) / 16384;
                float sy = uniform ? sx : RoundF(F2Dot14(t, p + 6, x.Delta(vib, 1)) * 16384) / 16384;
                if (sx < -2 || sx >= 2 || sy < -2 || sy >= 2)
                {
                    float cx = 0, cy = 0;
                    if (format == 19)
                    {
                        cx = R.I16(t, p + 8) + RoundF(x.Delta(vib, 2));
                        cy = R.I16(t, p + 10) + RoundF(x.Delta(vib, 3));
                    }
                    else if (format == 23)
                    {
                        cx = R.I16(t, p + 6) + RoundF(x.Delta(vib, 1));
                        cy = R.I16(t, p + 8) + RoundF(x.Delta(vib, 2));
                    }
                    return SubsetScaleAsTransform(x, Off24(t, p, 1), sx, sy, cx, cy);
                }
            }
            int o = Embed(x, p, size);
            if (o < 0) return false;
            if (x.Applies(vib))
            {
                switch (format)
                {
                    case 15:
                        FoldI16(x, o + 4, p + 4, vib, 0);
                        FoldI16(x, o + 6, p + 6, vib, 1);
                        break;
                    case 17:
                    case 29:
                        FoldF2Dot14(x, o + 4, p + 4, vib, 0);
                        FoldF2Dot14(x, o + 6, p + 6, vib, 1);
                        break;
                    case 19:
                    case 31:
                        FoldF2Dot14(x, o + 4, p + 4, vib, 0);
                        FoldF2Dot14(x, o + 6, p + 6, vib, 1);
                        FoldI16(x, o + 8, p + 8, vib, 2);
                        FoldI16(x, o + 10, p + 10, vib, 3);
                        break;
                    case 21:
                    case 25:
                        FoldF2Dot14(x, o + 4, p + 4, vib, 0);
                        break;
                    case 23:
                    case 27:
                        FoldF2Dot14(x, o + 4, p + 4, vib, 0);
                        FoldI16(x, o + 6, p + 6, vib, 1);
                        FoldI16(x, o + 8, p + 8, vib, 2);
                        break;
                }
            }
            if (var && pinned) s.PutU8(o, (uint)format - 1);
            if (!SerializeSubset24(s, o + 1, Off24(t, p, 1), q => PaintSubset(x, q))) return false;
            return !var || EmbedVarIdx(x, R.U32(t, p + size));
        }
        // Paint::dispatch: an unknown format is hb_subset_context_t's default_return_value (true), with nothing
        // serialized (its offset ends up null).
        return true;
    }

    /// <summary><c>PaintRadialGradient::constant_after_pinning</c>.</summary>
    private static bool ConstantAfterPinning(Ctx x)
    {
        SubsetPlan plan = x.Plan;
        if (plan.HasAvar2) return false;
        if (plan.Colrv1ConstantAfterPinning >= 0) return plan.Colrv1ConstantAfterPinning != 0;
        byte[] t = x.T;
        int regions = VarStoreReader.Regions(t, x.VarStore);
        int axisCount = VarStoreReader.RegionAxisCount(t, regions);
        int regionCount = VarStoreReader.RegionCount(t, regions) & 0x7FFF;
        for (int r = 0; r < regionCount; r++)
        {
            int rec = regions + 4 + (r * axisCount * 6);
            for (int i = 0; i < axisCount; i++)
            {
                if (!plan.AxesOldIndexTagMap.TryGetValue((uint)i, out uint tag))
                {
                    x.S.Err(SerializeError.OutOfRoom);
                    return false;
                }
                if (R.I16(t, rec + (i * 6) + 2) == 0) continue;
                if (!plan.UserAxesLocation.TryGetValue(tag, out AxisRange limit) || limit.Minimum != limit.Maximum)
                {
                    plan.Colrv1ConstantAfterPinning = 0;
                    return false;
                }
            }
        }
        plan.Colrv1ConstantAfterPinning = 1;
        return true;
    }

    /// <summary><c>PaintRadialGradient::subset_nonnegative</c>: a static radial gradient with both radii non-negative.</summary>
    private static bool RadialSubsetNonnegative(Ctx x, int p, uint vib)
    {
        byte[] t = x.T;
        Serializer s = x.S;
        double[] source =
        [
            R.I16(t, p + 4) + (double)RoundF(x.Delta(vib, 0)),
            R.I16(t, p + 6) + (double)RoundF(x.Delta(vib, 1)),
            R.U16(t, p + 8) + (double)RoundF(x.Delta(vib, 2)),
            R.I16(t, p + 10) + (double)RoundF(x.Delta(vib, 3)),
            R.I16(t, p + 12) + (double)RoundF(x.Delta(vib, 4)),
            R.U16(t, p + 14) + (double)RoundF(x.Delta(vib, 5)),
        ];
        bool Transparent()
        {
            int o = s.AllocateSize(5);
            if (o < 0) return false;
            s.PutU8(o, 2);
            s.PutU16(o + 1, 0xFFFF);
            s.PutI16(o + 3, 0);
            return true;
        }
        int line = Off24(t, p, 1);
        int stopCount = line == 0 ? 0 : R.U16(t, line + 1);
        int extend = line == 0 ? 0 : t[line];
        if (source[2] == source[5] || stopCount == 0) return Transparent();
        var stops = new (double Offset, double Alpha, uint Palette, uint Order)[stopCount];
        for (int i = 0; i < stopCount; i++)
        {
            // The color line of a PaintVarRadialGradient holds variable stops.
            int stop = line + 3 + (i * 10);
            uint svib = R.U32(t, stop + 6);
            double off = RoundF(F2Dot14(t, stop, x.Delta(svib, 0)) * 16384f) / 16384.0;
            double alpha = Math.Clamp(F2Dot14(t, stop + 4, x.Delta(svib, 1)), 0f, 1f);
            stops[i] = (off, alpha, R.U16(t, stop + 2), (uint)i);
        }
        HbSort.Sort(stops.AsSpan(), new StopComparer());
        double dr = source[5] - source[2];
        uint lattice = 16384;
        for (int j = 0; j < 3; j++)
        {
            double remainder = Math.Abs(source[j + 3] - source[j]) % 16384.0;
            if (!(remainder >= 0 && remainder < 16384))
            {
                s.Err(SerializeError.IntOverflow);
                return false;
            }
            uint right = (uint)remainder;
            while (right != 0)
            {
                uint r = lattice % right;
                lattice = right;
                right = r;
            }
        }
        for (int shift = 0; shift < 16; shift++)
        {
            double b = 1u << shift;
            double coarse = dr > 0 ? Math.Ceiling(-source[2] / dr) : Math.Floor(source[2] / -dr) - b;
            double fine = dr > 0 ? Math.Ceiling(-source[2] / dr * lattice) / lattice : (Math.Floor(source[2] / -dr * lattice) / lattice) - b;
            foreach (double a in (ReadOnlySpan<double>)[coarse, fine])
            {
                double[] geometry = new double[6];
                bool fits = true;
                for (int j = 0; j < 3; j++)
                {
                    double difference = source[j + 3] - source[j];
                    geometry[j] = source[j] + (a * difference);
                    geometry[j + 3] = source[j] + ((a + b) * difference);
                    double low = j == 2 ? 0 : -32768, high = j == 2 ? 65535 : 32767;
                    fits &= geometry[j] >= low && geometry[j] <= high && geometry[j + 3] >= low && geometry[j + 3] <= high;
                }
                if (!fits) continue;
                int first = 0, count = stops.Length;
                double min = (stops[0].Offset - a) / b, max = (stops[^1].Offset - a) / b;
                double bias = 0;
                bool constant = false;
                if (extend == 0)
                {
                    double tip = -geometry[2] / (b * dr);
                    if ((dr > 0 && max <= tip) || (dr < 0 && min > tip))
                    {
                        first = dr > 0 ? stops.Length - 1 : 0;
                        count = 1;
                        constant = true;
                    }
                }
                else
                {
                    double period = max - min;
                    if (extend == 2) period *= 2;
                    if (period <= 0) return Transparent();
                    double n = Math.Ceiling((-2 - min) / period);
                    if (n > Math.Floor(((32767.0 / 16384.0) - max) / period)) continue;
                    bias = n * period;
                }
                for (int j = 0; j < count; j++)
                {
                    double bits = constant ? 0 : ((stops[first + j].Offset - a) / b + bias) * 16384;
                    fits &= bits >= -32768 && bits <= 32767 && bits == Math.Round(bits, MidpointRounding.AwayFromZero);
                }
                if (!fits) continue;
                int o = s.AllocateSize(16);
                if (o < 0) return false;
                s.PutU8(o, 6);
                s.PutI16(o + 4, (int)geometry[0]);
                s.PutI16(o + 6, (int)geometry[1]);
                s.PutU16(o + 8, (uint)geometry[2]);
                s.PutI16(o + 10, (int)geometry[3]);
                s.PutI16(o + 12, (int)geometry[4]);
                s.PutU16(o + 14, (uint)geometry[5]);
                s.Push();
                int ol = s.AllocateSize(3 + (count * 6));
                if (ol < 0)
                {
                    s.PopDiscard();
                    return false;
                }
                s.PutU8(ol, (uint)extend);
                s.PutU16(ol + 1, (uint)count);
                for (int j = 0; j < count; j++)
                {
                    var stop = stops[first + j];
                    int so = ol + 3 + (j * 6);
                    s.PutI16(so, F2Dot14Set((float)(constant ? 0 : ((stop.Offset - a) / b) + bias)));
                    s.PutI16(so + 4, F2Dot14Set((float)stop.Alpha));
                    uint pal = x.Plan.ColrPalettes.TryGetValue(stop.Palette, out uint np) ? np : 0xFFFFFFFF;
                    if (!s.CheckAssignU16(so + 2, pal, SerializeError.IntOverflow))
                    {
                        s.PopDiscard();
                        return false;
                    }
                }
                s.AddLink(o + 1, 3, s.PopPack());
                return !s.InError;
            }
        }
        s.Err(SerializeError.IntOverflow);
        return false;
    }

    /// <summary><c>F2DOT14::set_float</c>.</summary>
    private static int F2Dot14Set(float f)
    {
        double r = HbMath.RoundF(f / (1f / 16384));
        return r >= 32767 ? 32767 : r <= -32768 ? -32768 : (int)r;
    }

    private readonly struct StopComparer : HbSort.IComparer<(double Offset, double Alpha, uint Palette, uint Order)>
    {
        public int Compare(in (double Offset, double Alpha, uint Palette, uint Order) a, in (double Offset, double Alpha, uint Palette, uint Order) b) =>
            a.Offset < b.Offset ? -1 : a.Offset > b.Offset ? 1 : a.Order < b.Order ? -1 : a.Order > b.Order ? 1 : 0;
    }

    /// <summary><c>serialize_scale_transform</c>: a PaintTransform with a scale/translate matrix over <paramref name="source"/>.</summary>
    private static bool SerializeScaleTransform(Ctx x, float sx, float sy, float dx, float dy, Func<bool> source)
    {
        Serializer s = x.S;
        int o = s.AllocateSize(7);
        if (o < 0) return false;
        s.PutU8(o, 12);
        s.Push();
        int tr = s.AllocateSize(24);
        if (tr < 0)
        {
            s.PopDiscard();
            return false;
        }
        SetFixedClamped(s, tr, sx);
        SetFixedClamped(s, tr + 12, sy);
        SetFixedClamped(s, tr + 16, dx);
        SetFixedClamped(s, tr + 20, dy);
        s.AddLink(o + 4, 3, s.PopPack());
        s.Push();
        bool ret = source();
        if (ret) s.AddLink(o + 1, 3, s.PopPack());
        else s.PopDiscard();
        return ret;
    }

    /// <summary><c>subset_scale_as_transform</c>.</summary>
    private static bool SubsetScaleAsTransform(Ctx x, int src, float sx, float sy, float cx, float cy)
    {
        if (src == 0) return false;
        bool Source() => PaintSubset(x, src);
        float dx = cx * (1 - sx), dy = cy * (1 - sy);
        if (dx >= -32768 && dx < 32768 && dy >= -32768 && dy < 32768) return SerializeScaleTransform(x, sx, sy, dx, dy, Source);
        bool Inner() => SerializeScaleTransform(x, 1, 1, -cx / 2, -cy / 2, Source);
        bool Inverse() => SerializeScaleTransform(x, 1, 1, -cx / 2, -cy / 2, Inner);
        bool Scale() => SerializeScaleTransform(x, sx, sy, 0, 0, Inverse);
        bool Outer() => SerializeScaleTransform(x, 1, 1, cx / 2, cy / 2, Scale);
        return SerializeScaleTransform(x, 1, 1, cx / 2, cy / 2, Outer);
    }

    private static bool BaseGlyphListSubset(Ctx x, int list)
    {
        Serializer s = x.S;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        uint n = R.U32(x.T, list);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int rec = list + 4 + (i * 6);
            uint gid = R.U16(x.T, rec);
            if (!x.Plan.GlyphsetColred.Has(gid)) continue;
            int o = Embed(x, rec, 6);
            if (o < 0) return false;
            uint ng = x.Plan.GlyphMap.TryGetValue(gid, out uint g) ? g : 0xFFFFFFFF;
            if (!s.CheckAssignU16(o, ng, SerializeError.IntOverflow)) return false;
            if (!SerializeSubset(s, o + 2, 4, Off32(x.T, list, rec + 2 - list), q => PaintSubset(x, q))) return false;
            len++;
            s.PutU32(outp, len);
        }
        return len != 0;
    }

    private static bool LayerListSubset(Ctx x, int list)
    {
        Serializer s = x.S;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        uint n = R.U32(x.T, list);
        uint len = 0;
        bool ret = false;
        for (uint i = 0; i < n; i++)
        {
            if (!x.Plan.Colrv1Layers.ContainsKey(i)) continue;
            int o = s.AllocateSize(4);
            if (o < 0) return false;
            len++;
            s.PutU32(outp, len);
            ret |= SerializeSubset(s, o, 4, Off32(x.T, list, 4 + ((int)i * 4)), q => PaintSubset(x, q));
        }
        return ret;
    }

    private static bool ClipListSubset(Ctx x, int list)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int outp = s.AllocateSize(5);
        if (outp < 0) return false;
        s.PutU8(outp, t[list]);
        uint n = R.U32(t, list + 1);
        Dictionary<uint, uint> newGidOffset = [];
        Set newGids = new();
        foreach (uint gid in x.Plan.GlyphsetColred)
        {
            if (!x.Plan.GlyphMap.TryGetValue(gid, out uint ng)) continue;
            int lo = 0, hi = (int)n - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int rec = list + 5 + (mid * 7);
                if (gid < R.U16(t, rec)) hi = mid - 1;
                else if (gid > R.U16(t, rec + 2)) lo = mid + 1;
                else
                {
                    found = rec;
                    break;
                }
            }
            if (found < 0) continue;
            newGidOffset[ng] = R.U24(t, found + 4);
            newGids.Add(ng);
        }
        if (newGids.IsEmpty || newGidOffset.Count != newGids.Population) return false;

        uint count = 0;
        bool Record(uint start, uint end, uint offset)
        {
            int o = s.AllocateSize(7);
            if (o < 0) return false;
            s.PutU16(o, start);
            s.PutU16(o + 2, end);
            s.PutU24(o + 4, offset);
            int box = offset == 0 ? 0 : list + (int)offset;
            return SerializeSubset(s, o + 4, 3, box, b => ClipBoxSubset(x, b));
        }
        uint startGid = newGids.Min, prevGid = startGid;
        uint prevOffset = newGidOffset[startGid];
        foreach (uint g in newGids)
        {
            if (g == startGid) continue;
            uint offset = newGidOffset[g];
            if (g == prevGid + 1 && offset == prevOffset)
            {
                prevGid = g;
                continue;
            }
            if (!Record(startGid, prevGid, prevOffset)) return false;
            count++;
            startGid = g;
            prevGid = g;
            prevOffset = offset;
        }
        if (!Record(startGid, prevGid, prevOffset)) return false;
        count++;
        s.PutU32(outp + 1, count);
        return true;
    }

    private static bool ClipBoxSubset(Ctx x, int box)
    {
        int format = x.T[box];
        // ClipBox::subset: an unknown format is default_return_value (true), serializing nothing.
        if (format is not (1 or 2)) return true;
        int o = Embed(x, box, 9);
        if (o < 0) return false;
        uint vib = format == 2 ? R.U32(x.T, box + 9) : ColrTable.NoVariation;
        if (x.Applies(vib))
        {
            x.S.PutI16(o + 1, ClampI16(R.I16(x.T, box + 1) + Math.Floor((double)x.Delta(vib, 0))));
            x.S.PutI16(o + 3, ClampI16(R.I16(x.T, box + 3) + Math.Floor((double)x.Delta(vib, 1))));
            x.S.PutI16(o + 5, ClampI16(R.I16(x.T, box + 5) + Math.Ceiling((double)x.Delta(vib, 2))));
            x.S.PutI16(o + 7, ClampI16(R.I16(x.T, box + 7) + Math.Ceiling((double)x.Delta(vib, 3))));
        }
        if (format == 2 && x.Plan.AllAxesPinned) x.S.PutU8(o, 1);
        return format == 1 || EmbedVarIdx(x, R.U32(x.T, box + 9));
    }

    private static bool SerializeV0(Ctx x, int outp, uint version, List<(uint NewGid, uint NumLayers)> baseRecs, List<List<(uint Gid, uint Color)>> layers)
    {
        Serializer s = x.S;
        if (baseRecs.Count != layers.Count) return false;
        s.PutU16(outp, version);
        s.PutU16(outp + 2, (uint)baseRecs.Count);
        if (baseRecs.Count == 0) return true;
        uint numLayers = 0;
        s.Push();
        foreach ((uint g, uint nl) in baseRecs)
        {
            int r = s.AllocateSize(6);
            if (r < 0) return false;
            s.PutU16(r, g);
            s.PutU16(r + 2, numLayers);
            s.PutU16(r + 4, nl);
            numLayers += nl;
        }
        s.AddLink(outp + 4, 4, s.PopPack());
        s.Push();
        foreach (List<(uint Gid, uint Color)> ls in layers)
        {
            foreach ((uint g, uint col) in ls)
            {
                int r = s.AllocateSize(4);
                if (r < 0) break;
                s.PutU16(r, g);
                s.PutU16(r + 2, col);
            }
        }
        s.AddLink(outp + 8, 4, s.PopPack());
        s.PutU16(outp + 12, numLayers);
        return true;
    }

    public static bool Subset(SubsetContext c)
    {
        byte[] t = c.SourceArray;
        ColrTable colr = new(t);
        if (!colr.Valid) return false;
        SubsetPlan plan = c.Plan;
        Ctx x = new(c, t);
        Set glyphset = plan.GlyphsetColred;

        List<(uint, uint)> baseRecs = [];
        List<List<(uint, uint)>> layerRecs = [];
        uint totalLayers = 0;
        for (uint ng = 0; ng < plan.NumOutputGlyphs; ng++)
        {
            if (!plan.OldGidForNewGid(ng, out uint old) || !glyphset.Has(old)) continue;
            int rec = colr.BaseGlyphRecord(old);
            if (rec < 0) continue;
            uint first = R.U16(t, rec + 2), nl = R.U16(t, rec + 4);
            baseRecs.Add((ng, nl));
            totalLayers += nl;
            if (totalLayers > 0xFFFF) return false;
            if (first >= colr.NumLayers || first + nl > colr.NumLayers)
            {
                baseRecs.RemoveAt(baseRecs.Count - 1);
                return false;
            }
            List<(uint, uint)> ls = [];
            bool ok = true;
            for (uint i = 0; i < nl; i++)
            {
                int l = colr.Layers + ((int)(first + i) * 4);
                if (!plan.NewGidForOldGid(R.U16(t, l), out uint lg))
                {
                    ok = false;
                    break;
                }
                uint col = plan.ColrPalettes.TryGetValue(R.U16(t, l + 2), out uint pc) ? pc : 0xFFFFFFFF;
                ls.Add((lg, col));
            }
            if (ok) layerRecs.Add(ls);
        }
        if (colr.Version == 0 && (baseRecs.Count == 0 || layerRecs.Count == 0)) return false;

        Serializer s = c.Serializer;
        int outp = s.AllocateSize(14);
        if (outp < 0) return false;

        bool downgrade = true;
        if (colr.Version >= 1)
        {
            int list = colr.BaseGlyphList;
            uint n = colr.BaseGlyphListCount;
            for (int i = 0; i < n; i++)
            {
                if (glyphset.Has(R.U16(t, list + 4 + (i * 6))))
                {
                    downgrade = false;
                    break;
                }
            }
        }
        if (colr.Version == 0 || downgrade) return SerializeV0(x, outp, 0, baseRecs, layerRecs);

        if (s.AllocateSize(20) < 0) return false;
        if (!SerializeV0(x, outp, colr.Version, baseRecs, layerRecs)) return false;

        // subset_varstore
        int vs = colr.VarStore;
        if (vs != 0 && !plan.AllAxesPinned && plan.Colrv1VariationIdxDeltaMap.Count != 0 && plan.HasNormalizedCoords)
        {
            ItemVariations itemVars = new();
            bool optimize = colr.VarIdxMap != 0;
            if (!itemVars.Instantiate(t, vs, plan, optimize, optimize, plan.Colrv1VarstoreInnerMaps)) return false;
            if (itemVars.RegionList.Count != 0 && itemVars.Encodings.Count != 0)
            {
                s.Push();
                if (itemVars.Serialize(s, plan.AxisTags)) s.AddLink(outp + 30, 4, s.PopPack());
                else
                {
                    s.PopDiscard();
                    return false;
                }
            }
            if (optimize)
            {
                Dictionary<uint, uint> m = plan.Colrv1NewDeltasetIdxVaridxMap;
                foreach (uint key in m.Keys.ToArray())
                    m[key] = itemVars.VaridxMap.TryGetValue(m[key], out uint nv) ? nv : ColrTable.NoVariation;
            }
        }
        else if (vs != 0 && !plan.AllAxesPinned && plan.Colrv1VariationIdxDeltaMap.Count != 0)
        {
            s.Push();
            if (VarStoreSubset.Serialize(s, t, vs, plan.Colrv1VarstoreInnerMaps, Avar2Culling.CollectDeadRegions(plan, t, vs))) s.AddLink(outp + 30, 4, s.PopPack());
            else
            {
                s.PopDiscard();
                return false;
            }
        }

        if (plan.HasNormalizedCoords && plan.NormalizedCoords.AsSpan().ContainsAnyExcept(0))
        {
            x.Coords = plan.NormalizedCoords;
            x.VarStore = vs;
            x.VarIdxMap = colr.VarIdxMap;
        }
        if (!SerializeSubset(s, outp + 14, 4, colr.BaseGlyphList, l => BaseGlyphListSubset(x, l))) return false;
        SerializeSubset(s, outp + 18, 4, colr.LayerList, l => LayerListSubset(x, l));
        SerializeSubset(s, outp + 22, 4, colr.ClipList, l => ClipListSubset(x, l));

        // subset_delta_set_index_map
        if (colr.VarIdxMap != 0 && !plan.AllAxesPinned && plan.Colrv1NewDeltasetIdxVaridxMap.Count != 0)
        {
            Dictionary<uint, uint> m = plan.Colrv1NewDeltasetIdxVaridxMap;
            uint count = (uint)m.Count;
            uint lastIdx = 0xFFFFFFFF, lastVarIdx = 0xFFFFFFFF;
            for (uint i = count; i > 0; i--)
            {
                uint idx = i - 1;
                uint vi = m.TryGetValue(idx, out uint v) ? v : 0xFFFFFFFF;
                if (i == count)
                {
                    lastIdx = idx;
                    lastVarIdx = vi;
                    continue;
                }
                if (vi != lastVarIdx) break;
                lastIdx = idx;
            }
            uint mapCount = lastIdx + 1;
            uint outerBits = 1, innerBits = 1;
            uint[] output = new uint[mapCount];
            for (uint idx = 0; idx < mapCount; idx++)
            {
                if (!m.TryGetValue(idx, out uint vi)) return false;
                output[idx] = vi;
                uint outer = vi >> 16, inner = vi & 0xFFFF;
                outerBits = Math.Max(outer == 0 ? 1u : (uint)(32 - System.Numerics.BitOperations.LeadingZeroCount(outer)), outerBits);
                innerBits = Math.Max(inner == 0 ? 1u : (uint)(32 - System.Numerics.BitOperations.LeadingZeroCount(inner)), innerBits);
            }
            s.Push();
            if (IndexMapSubsetPlan.SerializeMap(s, output, (outerBits + innerBits + 7) / 8, innerBits)) s.AddLink(outp + 26, 4, s.PopPack());
            else
            {
                s.PopDiscard();
                return false;
            }
        }
        return true;
    }
}

internal static class CpalSubset
{
    public static bool Subset(SubsetContext c)
    {
        byte[] t = c.SourceArray;
        if (t.Length < 12) return false;
        uint version = R.U16(t, 0);
        int numColors = R.U16(t, 2), numPalettes = R.U16(t, 4), numColorRecords = R.U16(t, 6);
        int colorRecords = (int)R.U32(t, 8);
        if (numPalettes == 0) return false;
        Dictionary<uint, uint> colorIndexMap = c.Plan.ColrPalettes;
        if (colorIndexMap.Count == 0) return false;
        Set retained = new();
        foreach (uint k in colorIndexMap.Keys)
            if (k != 0xFFFF) retained.Add(k);
        if (retained.IsEmpty) return false;
        uint pop = retained.Population;

        Serializer s = c.Serializer;
        int outp = s.AllocateSize(12);
        if (outp < 0) return false;
        s.PutU16(outp, version);
        s.PutU16(outp + 2, pop);
        s.PutU16(outp + 4, (uint)numPalettes);

        List<uint> firstColorIndexForLayer = [];
        Dictionary<uint, uint> firstColorToLayerIndex = [];
        Dictionary<string, uint> retainedToLayer = [];
        for (int p = 0; p < numPalettes; p++)
        {
            uint first = R.U16(t, 12 + (p * 2));
            if (firstColorToLayerIndex.ContainsKey(first)) continue;
            if (!s.CheckAssignU16(outp + 6, (firstColorToLayerIndex.Count + 1) * (long)pop, SerializeError.IntOverflow)) return false;
            System.Text.StringBuilder key = new();
            foreach (uint ci in retained) key.Append(ColorRecord(t, colorRecords, numColorRecords, first + ci)).Append(',');
            uint layerIndex = (uint)firstColorIndexForLayer.Count;
            if (retainedToLayer.TryGetValue(key.ToString(), out uint cand))
            {
                layerIndex = cand;
            }
            else
            {
                firstColorIndexForLayer.Add(first);
                retainedToLayer[key.ToString()] = layerIndex;
            }
            firstColorToLayerIndex[first] = layerIndex;
        }
        s.PutU16(outp + 6, (uint)firstColorIndexForLayer.Count * pop);

        // CPAL::serialize
        for (int p = 0; p < numPalettes; p++)
        {
            uint layer = firstColorToLayerIndex.TryGetValue(R.U16(t, 12 + (p * 2)), out uint l) ? l : 0xFFFFFFFF;
            int o = s.AllocateSize(2);
            if (o < 0) return false;
            s.PutU16(o, layer * pop);
        }
        s.Push();
        foreach (uint first in firstColorIndexForLayer)
        {
            foreach (uint ci in retained)
            {
                int o = s.AllocateSize(4);
                if (o >= 0) s.PutU32(o, ColorRecord(t, colorRecords, numColorRecords, first + ci));
                if (o < 0)
                {
                    s.PopDiscard();
                    return false;
                }
            }
        }
        s.AddLink(outp + 8, 4, s.PopPack());

        if (version == 1)
        {
            int tail = 12 + (numPalettes * 2);
            int o = s.AllocateSize(12);
            if (o < 0) return false;
            int flags = (int)R.U32(t, tail), labels = (int)R.U32(t, tail + 4), colorLabels = (int)R.U32(t, tail + 8);
            if (flags != 0) CopyArray(s, o, t, flags, numPalettes * 4);
            if (labels != 0) CopyArray(s, o + 4, t, labels, numPalettes * 2);
            if (colorLabels != 0)
            {
                s.Push();
                for (uint i = 0; i < numColors; i++)
                {
                    if (!colorIndexMap.ContainsKey(i)) continue;
                    if (s.Embed(R.Slice(t, colorLabels + ((int)i * 2), 2)) < 0)
                    {
                        s.PopDiscard();
                        return false;
                    }
                }
                s.AddLink(o + 8, 4, s.PopPack());
            }
        }
        return true;
    }

    /// <summary><c>colorRecordsZ.as_array (numColorRecords)[i]</c>: past the array it is the Null color (0).</summary>
    private static uint ColorRecord(byte[] t, int colorRecords, int numColorRecords, uint i) =>
        i < (uint)numColorRecords ? R.U32(t, colorRecords + ((int)i * 4)) : 0u;

    private static void CopyArray(Serializer s, int ofs, byte[] t, int src, int size)
    {
        s.Push();
        s.Embed(R.Slice(t, src, size));
        s.AddLink(ofs, 4, s.PopPack());
    }
}
