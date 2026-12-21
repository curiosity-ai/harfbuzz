// Port of the subset() methods of OT/Layout/GDEF/GDEF.hh (AttachList, LigCaretList, CaretValue,
// MarkGlyphSets, GDEF) and collect_used_mark_sets.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

internal static class GdefSubset
{
    /// <summary><c>get_mark_glyph_sets</c>: markGlyphSetsDef2 of a version 1.4 table when set.</summary>
    public static int MarkGlyphSetsDef(ReadOnlySpan<byte> t)
    {
        uint version = R.U32(t, 0);
        if (version < 0x00010002) return 0;
        if (version >= 0x00010004 && RootOff32(t, 34) != 0) return RootOff32(t, 34);
        return RootOff16(t, 12);
    }

    /// <summary>The LigCaretList (ligCaretList2 of a version 1.4 table when set) and its types.</summary>
    public static int LigCaretList(ReadOnlySpan<byte> t, out Ty ty)
    {
        ty = Ty.Small;
        if (R.U32(t, 0) >= 0x00010004 && RootOff32(t, 26) != 0)
        {
            ty = Ty.Medium;
            return RootOff32(t, 26);
        }
        return RootOff16(t, 8);
    }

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
        // The source passed GDEF::sanitize (LayoutSanitize.SanitizeGdef, through _hb_subset_table's source_table).
        ReadOnlySpan<byte> t = c.Source.Span;
        if (R.U16(t, 0) != 1) return false;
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
        // Version 1.4: the header grows to get_size () (the five Offset32s), and is written as 1.4 when the source
        // sets one of them.
        bool useV14 = version >= 0x00010004 &&
            (R.U32(t, 18) != 0 || R.U32(t, 22) != 0 || R.U32(t, 26) != 0 || R.U32(t, 30) != 0 || R.U32(t, 34) != 0);
        if (version >= 0x00010004 && !s.ExtendSize(outp, 38)) return false;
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
        s.PutU32(outp, version);
        if (!subsetVarstore && version >= 0x00010002 && !useV14) s.Revert(snapshotVersion2);
        if (!subsetVarstore)
        {
            if (version >= 0x00010003 && s.Length >= 18) s.PutU32(outp + 14, 0);
        }
        else plan.HasGdefVarstore = true;

        bool subsetMarkGlyphSetsDef = false;
        if (version >= 0x00010002)
            subsetMarkGlyphSetsDef = Pick(12, 34, o => MarkGlyphSetsSubset(c, arr, o));

        uint minor;
        if (useV14) minor = 4;
        else if (subsetVarstore) minor = 3;
        else if (subsetMarkGlyphSetsDef) minor = 2;
        else
        {
            minor = 0;
            s.Revert(snapshotVersion0);
        }
        s.PutU32(outp, 0x00010000 | minor);

        bool subsetGlyphClassDef = Pick(4, 18, o => ClassDefSubset(c, arr, o, null, false, true));
        bool subsetAttachList = Pick(6, 22, o => AttachListSubset(c, arr, o));
        bool subsetMarkAttachClassDef = Pick(10, 30, o => ClassDefSubset(c, arr, o, null, false, true));
        bool subsetLigCaretList = useV14 && RootOff32(t, 26) != 0
            ? Pick(8, 26, o => LigCaretListSubset(c, arr, o, Ty.Medium))
            : Pick(8, 26, o => LigCaretListSubset(c, arr, o, Ty.Small));

        if (subsetVarstore && varstoreIndex != -1) s.RepackLast(varstoreIndex);

        uint outVersion = 0x00010000 | minor;

        // A field and its version 1.4 Offset32 counterpart: the 32-bit one when the output is 1.4 and the source sets it
        // (the 16-bit one is zeroed), else the 16-bit one (and a 1.4 output's 32-bit one is zeroed).
        bool Pick(int at16, int at32, Func<int, bool> subset)
        {
            if (useV14 && RootOff32(arr, at32) != 0)
            {
                s.PutU16(outp + at16, 0);
                return SerializeSubset(s, outp + at32, 4, RootOff32(arr, at32), subset);
            }
            if (useV14) s.PutU32(outp + at32, 0);
            return SerializeSubset(s, outp + at16, 2, RootOff16(arr, at16), subset);
        }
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

    /// <summary><c>LigCaretList&lt;Types&gt;::subset</c> (MediumTypes: an Offset32 coverage and a 24-bit array of 24-bit offsets).</summary>
    private static bool LigCaretListSubset(SubsetContext c, byte[] t, int lcl, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(ty.L + ty.W);
        if (outp < 0) return false;
        int cov = ty.LOff(t, lcl, 0);
        int count = (int)ty.V(t, lcl + ty.L);
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            int lg = ty.Off(t, lcl, ty.L + ty.W + (i * ty.W));
            if (!SubsetOffsetArrayAppend(s, outp + ty.L, ref len, ty.W, lg, o => LigGlyphSubset(c, t, o), ty.W)) continue;
            newCoverage.Add(GsubSubset.Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp, newCoverage, ty.L);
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
                // CaretValueFormat3::subset returns serialize_copy's result: no device, no caret.
                return GposSubset.CopyOffsetTarget(s, o, t, dev, c.Plan.LayoutVariationIdxDeltaMap, s.ToBias(outp));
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
