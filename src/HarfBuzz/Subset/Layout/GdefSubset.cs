// Port of the subset() methods of OT/Layout/GDEF/GDEF.hh (AttachList, LigCaretList, CaretValue,
// MarkGlyphSets, GDEF) and collect_used_mark_sets.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

internal static class GdefSubset
{
    /// <summary>GDEF::sanitize, structurally (version 1, header in range).</summary>
    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.Length < 12 || R.U16(t, 0) != 1) return false;
        uint v = R.U32(t, 0);
        int size = 12 + (v >= 0x00010002 ? 2 : 0) + (v >= 0x00010003 ? 4 : 0) + (v >= 0x00010004 ? 20 : 0);
        return t.Length >= size;
    }

    public static int MarkGlyphSetsDef(ReadOnlySpan<byte> t) => R.U32(t, 0) >= 0x00010002 ? RootOff16(t, 12) : 0;

    /// <summary><c>remap_varidx_after_instantiation</c>.</summary>
    internal static void RemapVaridxAfterInstantiation(Dictionary<uint, uint> varidxMap, Dictionary<uint, (uint NewIdx, int Delta)> map)
    {
        foreach (uint key in map.Keys.ToArray())
        {
            (uint idx, int delta) = map[key];
            map[key] = (varidxMap.TryGetValue(idx, out uint n) ? n : 0xFFFFFFFF, delta);
        }
    }

    public static int VarStore(ReadOnlySpan<byte> t) => R.U32(t, 0) >= 0x00010003 ? RootOff32(t, 14) : 0;

    /// <summary><c>MarkGlyphSets::collect_used_mark_sets</c>.</summary>
    public static void CollectUsedMarkSets(ReadOnlySpan<byte> t, int mgs, Set glyphSet, Set used)
    {
        if (mgs == 0 || R.U16(t, mgs) != 1) return;
        int n = R.U16(t, mgs + 2);
        for (int i = 0; i < n; i++)
        {
            int cov = Off32(t, mgs, 4 + (i * 4));
            if (CoverageSet.Intersects(t, cov, glyphSet)) used.Add((uint)i);
        }
    }

    public static bool Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!Sanitize(t)) return false;
        byte[] arr = c.SourceArray;
        SubsetPlan plan = c.Plan;
        Serializer s = c.Serializer;
        uint version = R.U32(t, 0);
        int outp = s.AllocateSize(12);
        if (outp < 0) return false;

        Serializer.Snapshot snapshotVersion0 = s.TakeSnapshot();
        if (version >= 0x00010002 && s.Embed(t.Slice(12, 2)) < 0) return false;
        Serializer.Snapshot snapshotVersion2 = s.TakeSnapshot();
        if (version >= 0x00010003 && s.Embed(t.Slice(14, 4)) < 0) return false;
        // Version 1.4 (32-bit offsets) is written back as 1.3 at most: its 24-bit formats are not subset here.
        bool subsetVarstore = false;
        int varstoreIndex = -1;
        if (version >= 0x00010003)
        {
            if (plan.AllAxesPinned) s.PutU32(outp + 14, 0);
            else if (plan.HasNormalizedCoords)
            {
                s.PutU32(outp + 14, 0);
                if (VarStore(t) != 0)
                {
                    Var.ItemVariations itemVars = new();
                    if (!s.CheckSuccess(itemVars.Instantiate(arr, VarStore(t), plan, true, true, plan.GdefVarstoreInnerMaps, true))) return false;
                    s.Push();
                    subsetVarstore = itemVars.Serialize(s, plan.AxisTags);
                    if (subsetVarstore) s.AddLink(outp + 14, 4, s.PopPack());
                    else s.PopDiscard();
                    varstoreIndex = s.LastAddedChildIndex();
                    RemapVaridxAfterInstantiation(itemVars.VaridxMap, plan.LayoutVariationIdxDeltaMap);
                    foreach (long key in plan.LayoutConditionIdxValueMap.Keys.ToArray())
                    {
                        (uint idx, int value) = plan.LayoutConditionIdxValueMap[key];
                        plan.LayoutConditionIdxValueMap[key] = (itemVars.VaridxMap.TryGetValue(idx, out uint n) ? n : 0xFFFFFFFF, value);
                    }
                }
            }
            else
            {
                (subsetVarstore, varstoreIndex) = Var.GdefVarStore.Subset(c, arr, VarStore(t), outp + 14);
            }
        }
        s.PutU32(outp, version >= 0x00010004 ? 0x00010003 : version);
        if (!subsetVarstore && version >= 0x00010002) s.Revert(snapshotVersion2);
        if (!subsetVarstore)
        {
            if (version >= 0x00010003 && s.Length >= 18) s.PutU32(outp + 14, 0);
        }
        else plan.HasGdefVarstore = true;

        bool subsetMarkGlyphSetsDef = false;
        if (version >= 0x00010002)
            subsetMarkGlyphSetsDef = SerializeSubset(s, outp + 12, 2, MarkGlyphSetsDef(t), o => MarkGlyphSetsSubset(c, arr, o));

        uint minor;
        if (subsetVarstore) minor = 3;
        else if (subsetMarkGlyphSetsDef) minor = 2;
        else
        {
            minor = 0;
            s.Revert(snapshotVersion0);
        }
        s.PutU32(outp, 0x00010000 | minor);

        bool subsetGlyphClassDef = SerializeSubset(s, outp + 4, 2, RootOff16(t, 4), o => ClassDefSubset(c, arr, o, null, false, true));
        bool subsetAttachList = SerializeSubset(s, outp + 6, 2, RootOff16(t, 6), o => AttachListSubset(c, arr, o));
        bool subsetMarkAttachClassDef = SerializeSubset(s, outp + 10, 2, RootOff16(t, 10), o => ClassDefSubset(c, arr, o, null, false, true));
        bool subsetLigCaretList = SerializeSubset(s, outp + 8, 2, RootOff16(t, 8), o => LigCaretListSubset(c, arr, o));

        if (subsetVarstore && varstoreIndex != -1) s.RepackLast(varstoreIndex);

        uint outVersion = 0x00010000 | minor;
        return subsetGlyphClassDef || subsetAttachList || subsetLigCaretList || subsetMarkAttachClassDef ||
               (outVersion >= 0x00010002 && subsetMarkGlyphSetsDef) ||
               (outVersion >= 0x00010003 && subsetVarstore);
    }

    private static bool AttachListSubset(SubsetContext c, byte[] t, int al)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        int cov = Off16(t, al, 0);
        int count = R.U16(t, al + 2);
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            int ap = Off16(t, al, 4 + (i * 2));
            if (!SubsetOffsetArrayAppend(s, outp + 2, ref len, 2, ap, o => s.Embed(R.Slice(t, o, 2 + (R.U16(t, o) * 2))) >= 0)) continue;
            newCoverage.Add(GsubSubset.Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp, newCoverage);
        return newCoverage.Count > 0;
    }

    private static bool LigCaretListSubset(SubsetContext c, byte[] t, int lcl)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        int cov = Off16(t, lcl, 0);
        int count = R.U16(t, lcl + 2);
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            int lg = Off16(t, lcl, 4 + (i * 2));
            if (!SubsetOffsetArrayAppend(s, outp + 2, ref len, 2, lg, o => LigGlyphSubset(c, t, o))) continue;
            newCoverage.Add(GsubSubset.Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp, newCoverage);
        return newCoverage.Count > 0;
    }

    private static bool LigGlyphSubset(SubsetContext c, byte[] t, int lg)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        int n = R.U16(t, lg);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int cv = Off16(t, lg, 2 + (i * 2));
            SubsetOffsetArrayAppend(s, outp, ref len, 2, cv, o => CaretValueSubset(c, t, o));
        }
        return len > 0;
    }

    private static bool CaretValueSubset(SubsetContext c, byte[] t, int cv)
    {
        Serializer s = c.Serializer;
        switch (R.U16(t, cv))
        {
            case 1:
            case 2:
                return s.Embed(R.Slice(t, cv, 4)) >= 0;
            case 3:
            {
                int outp = s.Embed(R.Slice(t, cv, 4));
                if (outp < 0) return false;
                int dev = Off16(t, cv, 4);
                uint varidx = GposSubset.DeviceVariationIndex(t, dev);
                if (c.Plan.LayoutVariationIdxDeltaMap.TryGetValue(varidx, out var nv))
                {
                    if (nv.Delta != 0 && !s.CheckAssignI16(outp + 2, R.I16(t, cv + 2) + (long)nv.Delta, SerializeError.IntOverflow)) return false;
                    if (nv.NewIdx == NoVariationsIndex) return s.CheckAssignU16(outp, 1, SerializeError.IntOverflow);
                }
                int o = s.AllocateSize(2);
                if (o < 0) return false;
                GposSubset.CopyOffsetTarget(s, o, t, dev, c.Plan.LayoutVariationIdxDeltaMap, s.ToBias(outp));
                return true;
            }
            default:
                return true;
        }
    }

    private static bool MarkGlyphSetsSubset(SubsetContext c, byte[] t, int mgs)
    {
        if (R.U16(t, mgs) != 1) return false;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        s.PutU16(outp, 1);
        bool ret = true;
        int n = R.U16(t, mgs + 2);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            Serializer.Snapshot snap = s.TakeSnapshot();
            len++;
            if (!s.ExtendSize(outp + 2, 2 + (len * 4L)))
            {
                ret = false;
                break;
            }
            s.PutU16(outp + 2, len);
            int o = outp + 4 + (int)((len - 1) * 4);
            s.Push();
            int cov = Off32(t, mgs, 4 + (i * 4));
            bool res = cov != 0 && CoverageSubset(c, t, cov);
            if (!res)
            {
                s.PopDiscard();
                s.Revert(snap);
                len--;
                s.PutU16(outp + 2, len);
                continue;
            }
            s.AddLink32(o, s.PopPack());
        }
        return ret && len > 0;
    }
}
