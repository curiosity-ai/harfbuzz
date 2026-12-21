// Port of BASE subsetting and collect_base_variation_indices (hb-ot-layout-base-table.hh,
// hb-subset-plan-var.cc). BASE instancing is not ported.
using HarfBuzz.OT;
using HarfBuzz.Subset.Layout;
using HarfBuzz.Subset.Var;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Tables;

internal static class BaseSubset
{
    private static int VarStore(byte[] t) => t.Length >= 12 && R.U32(t, 0) >= 0x00010001 ? RootOff32(t, 8) : 0;

    // ---- variation indices ----

    private static void CoordCollect(byte[] t, int coord, Set set)
    {
        if (coord == 0 || R.U16(t, coord) != 3) return;
        set.Add(GposSubset.DeviceVariationIndex(t, Off16(t, coord, 4)));
    }

    private static void MinMaxCollect(SubsetPlan plan, byte[] t, int mm, Set set)
    {
        if (mm == 0) return;
        CoordCollect(t, Off16(t, mm, 0), set);
        CoordCollect(t, Off16(t, mm, 2), set);
        int n = R.U16(t, mm + 4);
        for (int i = 0; i < n; i++)
        {
            int rec = mm + 6 + (i * 8);
            if (!plan.LayoutFeatures.Has(R.U32(t, rec))) continue;
            CoordCollect(t, Off16(t, mm, rec + 4 - mm), set);
            CoordCollect(t, Off16(t, mm, rec + 6 - mm), set);
        }
    }

    private static void AxisCollect(SubsetPlan plan, byte[] t, int axis, Set set)
    {
        if (axis == 0) return;
        int list = Off16(t, axis, 2);
        if (list == 0) return;
        int n = R.U16(t, list);
        for (int i = 0; i < n; i++)
        {
            int rec = list + 2 + (i * 6);
            if (!plan.LayoutScripts.Has(R.U32(t, rec))) continue;
            int script = Off16(t, list, rec + 4 - list);
            if (script == 0) continue;
            int values = Off16(t, script, 0);
            if (values != 0)
            {
                int vn = R.U16(t, values + 2);
                for (int k = 0; k < vn; k++) CoordCollect(t, Off16(t, values, 4 + (k * 2)), set);
            }
            MinMaxCollect(plan, t, Off16(t, script, 2), set);
            int ln = R.U16(t, script + 4);
            for (int k = 0; k < ln; k++) MinMaxCollect(plan, t, Off16(t, script, 6 + (k * 6) + 4), set);
        }
    }

    /// <summary><c>collect_base_variation_indices</c>.</summary>
    public static void CollectVariationIndices(SubsetPlan plan)
    {
        byte[] t = plan.Source.ReferenceTable(new Tag(OtTags.Base)).ToArray();
        int vs = VarStore(t);
        if (vs == 0) return;
        Set set = new();
        AxisCollect(plan, t, RootOff16(t, 4), set);
        AxisCollect(plan, t, RootOff16(t, 6), set);
        LayoutVarIndices.RemapVariationIndices(t, vs, set, plan.NormalizedCoords, !plan.PinnedAtDefault, plan.AllAxesPinned, plan.BaseVariationIdxMap);
        plan.BaseVarstoreInnerMaps = LayoutVarIndices.GenerateVarstoreInnerMaps(t, vs, set);
    }

    // ---- subset ----

    private sealed class Ctx(SubsetContext c, byte[] t)
    {
        public readonly Serializer S = c.Serializer;
        public readonly SubsetPlan Plan = c.Plan;
        public readonly byte[] T = t;
    }

    private static bool CoordSubset(Ctx x, int coord)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        switch (R.U16(t, coord))
        {
            case 1:
                return s.Embed(R.Slice(t, coord, 4)) >= 0;
            case 2:
            case 4:
            {
                int gs = R.U16(t, coord) == 2 ? 2 : 3;
                int o = s.Embed(R.Slice(t, coord, 6 + gs));
                if (o < 0) return false;
                uint g = gs == 2 ? R.U16(t, coord + 4) : R.U24(t, coord + 4);
                if (!x.Plan.GlyphMap.TryGetValue(g, out uint ng)) return false;
                return gs == 2 ? s.CheckAssignU16(o + 4, ng, SerializeError.IntOverflow) : s.CheckAssignU24(o + 4, ng, SerializeError.IntOverflow);
            }
            case 3:
            {
                int o = s.Embed(R.Slice(t, coord, 6));
                if (o < 0) return false;
                int dev = Off16(t, coord, 4);
                if (!x.Plan.PinnedAtDefault)
                {
                    uint varIdx = GposSubset.DeviceVariationIndex(t, dev);
                    if (varIdx != NoVariationsIndex)
                    {
                        if (!x.Plan.BaseVariationIdxMap.TryGetValue(varIdx, out (uint NewIdx, int Delta) v)) return false;
                        if (!s.CheckAssignI16(o + 2, R.I16(t, coord + 2) + (long)v.Delta, SerializeError.IntOverflow)) return false;
                    }
                }
                GposSubset.CopyOffsetTarget(s, o + 4, t, dev, x.Plan.BaseVariationIdxMap);
                return true;
            }
        }
        return false;
    }

    private static bool MinMaxSubset(Ctx x, int mm)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        bool ret = SerializeSubset(s, outp, 2, Off16(t, mm, 0), c => CoordSubset(x, c));
        ret |= SerializeSubset(s, outp + 2, 2, Off16(t, mm, 2), c => CoordSubset(x, c));
        uint len = 0;
        int n = R.U16(t, mm + 4);
        for (int i = 0; i < n; i++)
        {
            int rec = mm + 6 + (i * 8);
            if (!x.Plan.LayoutFeatures.Has(R.U32(t, rec))) continue;
            Serializer.Snapshot snap = s.TakeSnapshot();
            int o = s.Embed(R.Slice(t, rec, 8));
            bool ok = o >= 0;
            if (ok)
            {
                bool r = SerializeSubset(s, o + 4, 2, Off16(t, mm, rec + 4 - mm), c => CoordSubset(x, c));
                r |= SerializeSubset(s, o + 6, 2, Off16(t, mm, rec + 6 - mm), c => CoordSubset(x, c));
                ok = r;
            }
            if (!ok) s.Revert(snap);
            else len++;
        }
        if (len > 0) ret = true;
        if (!ret) return false;
        return s.CheckAssignU16(outp + 4, len, SerializeError.IntOverflow);
    }

    private static bool ValuesSubset(Ctx x, int values)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, values));
        int n = R.U16(t, values + 2);
        bool ret = false;
        for (int i = 0; i < n; i++)
        {
            int o = s.AllocateSize(2);
            if (o < 0) return false;
            s.PutU16(outp + 2, (uint)i + 1);
            ret |= SerializeSubset(s, o, 2, Off16(t, values, 4 + (i * 2)), c => CoordSubset(x, c));
        }
        return ret;
    }

    private static bool ScriptSubset(Ctx x, int script)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        bool ret = SerializeSubset(s, outp, 2, Off16(t, script, 0), v => ValuesSubset(x, v));
        ret |= SerializeSubset(s, outp + 2, 2, Off16(t, script, 2), m => MinMaxSubset(x, m));
        uint len = 0;
        int n = R.U16(t, script + 4);
        for (int i = 0; i < n; i++)
        {
            int rec = script + 6 + (i * 6);
            Serializer.Snapshot snap = s.TakeSnapshot();
            int o = s.Embed(R.Slice(t, rec, 6));
            if (o >= 0 && SerializeSubset(s, o + 4, 2, Off16(t, script, rec + 4 - script), m => MinMaxSubset(x, m)))
            {
                ret = true;
                len++;
            }
            else
            {
                s.Revert(snap);
            }
        }
        if (!ret) return false;
        return s.CheckAssignU16(outp + 4, len, SerializeError.IntOverflow);
    }

    private static bool ScriptListSubset(Ctx x, int list)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        uint len = 0;
        int n = R.U16(t, list);
        for (int i = 0; i < n; i++)
        {
            int rec = list + 2 + (i * 6);
            if (!x.Plan.LayoutScripts.Has(R.U32(t, rec))) continue;
            Serializer.Snapshot snap = s.TakeSnapshot();
            int o = s.Embed(R.Slice(t, rec, 6));
            if (o >= 0 && SerializeSubset(s, o + 4, 2, Off16(t, list, rec + 4 - list), sc => ScriptSubset(x, sc))) len++;
            else s.Revert(snap);
        }
        if (len == 0) return false;
        return s.CheckAssignU16(outp, len, SerializeError.IntOverflow);
    }

    private static bool AxisSubset(Ctx x, int axis)
    {
        Serializer s = x.S;
        byte[] t = x.T;
        int o = s.Embed(R.Slice(t, axis, 4));
        if (o < 0) return false;
        bool ret = false;
        s.PutU16(o, 0);
        int tags = Off16(t, axis, 0);
        if (tags != 0)
        {
            s.Push();
            ret = s.Embed(R.Slice(t, tags, 2 + (4 * R.U16(t, tags)))) >= 0;
            s.AddLink(o, 2, s.PopPack());
        }
        ret |= SerializeSubset(s, o + 2, 2, Off16(t, axis, 2), l => ScriptListSubset(x, l));
        return ret;
    }

    /// <summary>The instancing branch of <c>BASE::subset_varstore</c>: the instanced store, then the remapped varidx map.</summary>
    private static bool InstantiateVarStore(SubsetContext c, byte[] t, int vs, int vo)
    {
        Serializer s = c.Serializer;
        ItemVariations itemVars = new();
        if (!itemVars.Instantiate(t, vs, c.Plan, true, true, c.Plan.BaseVarstoreInnerMaps)) return false;
        s.Push();
        if (!itemVars.Serialize(s, c.Plan.AxisTags))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(vo, 4, s.PopPack());
        // The plan's map is old varidx -> (varidx, delta); the instanced store renumbers the varidxes.
        foreach (uint key in c.Plan.BaseVariationIdxMap.Keys.ToArray())
        {
            (uint varIdx, int delta) = c.Plan.BaseVariationIdxMap[key];
            c.Plan.BaseVariationIdxMap[key] = (itemVars.VaridxMap.TryGetValue(varIdx, out uint n) ? n : NoVariationsIndex, delta);
        }
        return true;
    }

    public static bool Subset(SubsetContext c)
    {
        byte[] t = c.SourceArray;
        if (t.Length < 8 || R.U16(t, 0) != 1) return false;
        Ctx x = new(c, t);
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(8);
        if (outp < 0) return false;
        uint version = R.U32(t, 0);
        s.PutU32(outp, version);
        bool ret = false;
        if (version >= 0x00010001)
        {
            int vo = s.AllocateSize(4);
            if (vo < 0) return false;
            int vs = VarStore(t);
            if (c.Plan.HasNormalizedCoords)
            {
                if (!c.Plan.AllAxesPinned) ret |= InstantiateVarStore(c, t, vs, vo);
                else ret = true;
            }
            else if (vs != 0)
            {
                s.Push();
                bool ok = VarStoreSubset.Serialize(s, t, vs, c.Plan.BaseVarstoreInnerMaps, Avar2Culling.CollectDeadRegions(c.Plan, t, vs)) && !s.InError;
                int sets = 0;
                foreach (IncBimap m in c.Plan.BaseVarstoreInnerMaps)
                    if (m.Population != 0) sets++;
                ok &= sets != 0;
                if (ok) s.AddLink(vo, 4, s.PopPack());
                else s.PopDiscard();
                ret |= ok;
            }
        }
        ret |= SerializeSubset(s, outp + 4, 2, RootOff16(t, 4), a => AxisSubset(x, a));
        ret |= SerializeSubset(s, outp + 6, 2, RootOff16(t, 6), a => AxisSubset(x, a));
        return ret;
    }
}
