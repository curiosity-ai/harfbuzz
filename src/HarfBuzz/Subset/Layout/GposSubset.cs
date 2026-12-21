// Port of the subset() methods of OT/Layout/GPOS/* (ValueFormat, Anchor, SinglePos, PairPos,
// CursivePos, MarkBase/MarkLig/MarkMarkPos, MarkArray, AnchorMatrix, LigatureArray) and Device::copy.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using static HarfBuzz.Subset.Layout.LayoutSubset;

namespace HarfBuzz.Subset.Layout;

internal static class GposSubset
{
    public static bool Subset(SubsetContext c) => GsubGposSubset(c, false, (sub, type) => SubtableSubset(c, c.SourceArray, sub, type));

    public static bool SubtableSubset(SubsetContext c, byte[] t, int sub, int type)
    {
        int format = R.U16(t, sub);
        switch (type)
        {
            // The beyond-64k formats (MediumTypes) are the same subsetters with other field sizes.
            case 1: return format switch
            {
                1 or 3 => SinglePosFormat1(c, t, sub, Ty.Of(format == 3)),
                2 or 4 => SinglePosFormat2(c, t, sub, Ty.Of(format == 4)),
                _ => true,
            };
            case 2: return format switch
            {
                1 or 3 => PairPosFormat1(c, t, sub, Ty.Of(format == 3)),
                2 or 4 => PairPosFormat2(c, t, sub, Ty.Of(format == 4)),
                _ => true,
            };
            case 3: return format is 1 or 2 ? CursivePosFormat1(c, t, sub, Ty.Of(format == 2)) : true;
            case 4: return format is 1 or 2 ? MarkBasePosFormat1(c, t, sub, Ty.Of(format == 2), markMark: false) : true;
            case 5: return format is 1 or 2 ? MarkLigPosFormat1(c, t, sub, Ty.Of(format == 2)) : true;
            case 6: return format is 1 or 2 ? MarkBasePosFormat1(c, t, sub, Ty.Of(format == 2), markMark: true) : true;
            case 7: return ContextSubset.Context(c, t, sub);
            case 8: return ContextSubset.ChainContext(c, t, sub);
            case 9: return format == 1 ? GsubSubset.ExtensionSubset(c, t, sub, (o, ty) => SubtableSubset(c, t, o, ty)) : true;
            default: return true;
        }
    }

    // ---- ValueFormat ----

    private const uint XPlacement = 1, YPlacement = 2, XAdvance = 4, YAdvance = 8, XPlaDevice = 0x10, YPlaDevice = 0x20, XAdvDevice = 0x40, YAdvDevice = 0x80;

    public static int Len(uint format) => System.Numerics.BitOperations.PopCount(format & 0xFF);

    private static bool HasFvar(SubsetPlan plan) => plan.Source.Table(OtTags.Fvar).Length > 0;

    /// <summary>The variation index of a Device table (NoVariationsIndex unless a VariationDevice).</summary>
    public static uint DeviceVariationIndex(ReadOnlySpan<byte> t, int dev) =>
        dev > 0 && R.U16(t, dev + 4) == 0x8000 ? R.U32(t, dev) : NoVariationsIndex;

    /// <summary><c>ValueFormat::get_effective_format</c> for one record at <paramref name="values"/>.</summary>
    public static uint EffectiveFormat(uint format0, ReadOnlySpan<byte> t, int values, bool stripHints, bool stripEmpty, int baseOff,
        Dictionary<uint, (uint NewIdx, int Delta)>? varidxDeltaMap)
    {
        uint format = format0;
        for (uint flag = XPlacement; flag <= YAdvDevice; flag <<= 1)
        {
            if ((format0 & flag) == 0) continue;
            uint v = R.U16(t, values);
            if (stripHints && flag >= XPlaDevice)
            {
                format &= ~flag;
                values += 2;
                continue;
            }
            if (varidxDeltaMap is not null && flag >= XPlaDevice)
            {
                // update_var_flag
                bool keep = false;
                if (v != 0)
                {
                    uint varidx = DeviceVariationIndex(t, baseOff + (int)v);
                    if (varidxDeltaMap.TryGetValue(varidx, out var vd))
                    {
                        if (vd.Delta != 0) format |= flag >> 4;
                        if (vd.NewIdx != NoVariationsIndex) keep = true;
                    }
                }
                if (!keep) format &= ~flag;
                values += 2;
                continue;
            }
            if (stripEmpty && v == 0) format &= ~flag;
            values += 2;
        }
        return format;
    }

    /// <summary><c>ValueFormat::copy_values</c>.</summary>
    public static void CopyValues(Serializer c, uint format, uint newFormat, ReadOnlySpan<byte> t, int baseOff, int values,
        Dictionary<uint, (uint NewIdx, int Delta)>? map)
    {
        if (format == 0) return;
        int xp = -1, yp = -1, xa = -1, ya = -1;
        int v = values;
        if (((format | newFormat) & XPlacement) != 0) xp = CopyOne(c, t, format, newFormat, XPlacement, ref v);
        if (((format | newFormat) & YPlacement) != 0) yp = CopyOne(c, t, format, newFormat, YPlacement, ref v);
        if (((format | newFormat) & XAdvance) != 0) xa = CopyOne(c, t, format, newFormat, XAdvance, ref v);
        if (((format | newFormat) & YAdvance) != 0) ya = CopyOne(c, t, format, newFormat, YAdvance, ref v);
        if ((format & 0xF0) == 0) return;
        Dev(c, t, baseOff, format, newFormat, XPlaDevice, xp, ref v, map);
        Dev(c, t, baseOff, format, newFormat, YPlaDevice, yp, ref v, map);
        Dev(c, t, baseOff, format, newFormat, XAdvDevice, xa, ref v, map);
        Dev(c, t, baseOff, format, newFormat, YAdvDevice, ya, ref v, map);

        static int CopyOne(Serializer c, ReadOnlySpan<byte> t, uint format, uint newFormat, uint flag, ref int v)
        {
            uint val = 0;
            if ((format & flag) != 0)
            {
                val = R.U16(t, v);
                v += 2;
            }
            if ((newFormat & flag) == 0) return -1;
            return c.WriteU16(val);
        }

        static void Dev(Serializer c, ReadOnlySpan<byte> t, int baseOff, uint format, uint newFormat, uint flag, int valuePos, ref int v,
            Dictionary<uint, (uint NewIdx, int Delta)>? map)
        {
            if ((format & flag) == 0) return;
            AddDeltaToValue(c, valuePos, t, baseOff, v, map);
            CopyDevice(c, t, baseOff, v, map, newFormat, flag);
            v += 2;
        }
    }

    private static void AddDeltaToValue(Serializer c, int valuePos, ReadOnlySpan<byte> t, int baseOff, int srcValue, Dictionary<uint, (uint NewIdx, int Delta)>? map)
    {
        if (valuePos < 0 || map is null) return;
        uint off = R.U16(t, srcValue);
        uint varidx = off == 0 ? NoVariationsIndex : DeviceVariationIndex(t, baseOff + (int)off);
        if (!map.TryGetValue(varidx, out var vd)) return;
        c.CheckAssignI16(valuePos, c.GetI16(valuePos) + (long)vd.Delta, SerializeError.IntOverflow);
    }

    private static void CopyDevice(Serializer c, ReadOnlySpan<byte> t, int baseOff, int srcValue, Dictionary<uint, (uint NewIdx, int Delta)>? map, uint newFormat, uint flag)
    {
        if ((newFormat & flag) == 0) return;
        uint off = R.U16(t, srcValue);
        int dst = c.WriteU16(off);
        if (dst < 0) return;
        if (off == 0) return;
        c.PutU16(dst, 0);
        c.Push();
        if (DeviceCopy(c, t, baseOff + (int)off, map)) c.AddLink16(dst, c.PopPack());
        else c.PopDiscard();
    }

    /// <summary><c>Device::copy</c>.</summary>
    public static bool DeviceCopy(Serializer c, ReadOnlySpan<byte> t, int dev, Dictionary<uint, (uint NewIdx, int Delta)>? map)
    {
        uint format = R.U16(t, dev + 4);
        switch (format)
        {
            case 1:
            case 2:
            case 3:
            {
                uint start = R.U16(t, dev), end = R.U16(t, dev + 2);
                int size = start > end ? 6 : 2 * (4 + (int)((end - start) >> (int)(4 - format)));
                return c.Embed(R.Slice(t, dev, size)) >= 0;
            }
            case 0x8000:
            {
                if (map is null) return false;
                uint varIdx = R.U32(t, dev);
                if (!map.TryGetValue(varIdx, out var v)) return false;
                if (v.NewIdx == NoVariationsIndex) return false;
                c.StartZerocopy(6);
                int o = c.Embed(R.Slice(t, dev, 6));
                if (o < 0) return false;
                return c.CheckAssignU32(o, v.NewIdx, SerializeError.IntOverflow);
            }
            default:
                return false;
        }
    }

    // ---- Anchor ----

    private static bool AnchorSubset(SubsetContext c, byte[] t, int a)
    {
        Serializer s = c.Serializer;
        switch (R.U16(t, a))
        {
            case 1:
            {
                int o = s.Embed(R.Slice(t, a, 6));
                if (o < 0) return false;
                s.PutU16(o, 1);
                return true;
            }
            case 2:
                if ((c.Plan.Flags & SubsetFlags.NoHinting) != 0)
                {
                    int o = s.Embed(R.Slice(t, a, 6));
                    if (o < 0) return false;
                    s.PutU16(o, 1);
                    return true;
                }
                return s.Embed(R.Slice(t, a, 8)) >= 0;
            case 3:
                return AnchorFormat3Subset(c, t, a);
            default:
                return false;
        }
    }

    private static bool AnchorFormat3Subset(SubsetContext c, byte[] t, int a)
    {
        Serializer s = c.Serializer;
        Dictionary<uint, (uint NewIdx, int Delta)> map = c.Plan.LayoutVariationIdxDeltaMap;
        int outp = s.Embed(R.Slice(t, a, 6));
        if (outp < 0) return false;
        int xDev = Off16(t, a, 6), yDev = Off16(t, a, 8);
        uint xVaridx = xDev != 0 ? DeviceVariationIndex(t, xDev) : NoVariationsIndex;
        if (xVaridx != NoVariationsIndex)
        {
            if (!map.TryGetValue(xVaridx, out var nv)) return false;
            xVaridx = nv.NewIdx;
            if (nv.Delta != 0 && !s.CheckAssignI16(outp + 2, R.I16(t, a + 2) + (long)nv.Delta, SerializeError.IntOverflow)) return false;
        }
        uint yVaridx = yDev != 0 ? DeviceVariationIndex(t, yDev) : NoVariationsIndex;
        if (yVaridx != NoVariationsIndex)
        {
            if (!map.TryGetValue(yVaridx, out var nv)) return false;
            yVaridx = nv.NewIdx;
            if (nv.Delta != 0 && !s.CheckAssignI16(outp + 4, R.I16(t, a + 4) + (long)nv.Delta, SerializeError.IntOverflow)) return false;
        }
        bool noDowngrade = (xDev != 0 && R.U16(t, xDev + 4) != 0x8000) || xVaridx != NoVariationsIndex || yVaridx != NoVariationsIndex ||
                           (yDev != 0 && R.U16(t, yDev + 4) != 0x8000);
        if (!noDowngrade) return s.CheckAssignU16(outp, 1, SerializeError.IntOverflow);
        int offs = s.AllocateSize(4);
        if (offs < 0) return false;
        CopyOffsetTarget(s, offs, t, xDev, map);
        CopyOffsetTarget(s, offs + 2, t, yDev, map);
        return true;
    }

    /// <summary><c>OffsetTo&lt;Device&gt;::serialize_copy</c>.</summary>
    /// <summary><c>OffsetTo::serialize_copy</c> of a Device: false for a null offset or a device that is not copied.</summary>
    public static bool CopyOffsetTarget(Serializer s, int outPos, ReadOnlySpan<byte> t, int dev, Dictionary<uint, (uint NewIdx, int Delta)>? map, int bias = 0)
    {
        s.PutU16(outPos, 0);
        if (dev == 0) return false;
        s.Push();
        bool ret = DeviceCopy(s, t, dev, map);
        s.AddLink(outPos, 2, s.PopPack(), Whence.Head, bias);
        return ret;
    }

    // ---- SinglePos ----

    private static uint NoHintingFormat(SubsetPlan plan, out bool strip)
    {
        bool hasFvar = HasFvar(plan);
        strip = !hasFvar;
        if (hasFvar && !plan.HasGdefVarstore) strip = true;
        return 0;
    }

    private static bool SinglePosFormat1(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = ty.LOff(t, sub, 2);
        uint valueFormat = R.U16(t, sub + 2 + ty.L);
        int values = sub + 4 + ty.L;
        if (!c.CheckOps(CoverageSet.RecordCount(t, cov))) return false;
        Set intersection = new();
        CoverageSet.IntersectSet(t, cov, glyphset, intersection);
        if (!c.CheckOps(intersection.Population)) return false;
        uint newFormat = valueFormat;
        if (plan.HasNormalizedCoords)
            newFormat = EffectiveFormat(valueFormat, t, values, false, false, sub, plan.LayoutVariationIdxDeltaMap);
        else if ((plan.Flags & SubsetFlags.NoHinting) != 0)
        {
            NoHintingFormat(plan, out bool strip);
            newFormat = EffectiveFormat(valueFormat, t, values, strip, true, sub, null);
        }
        List<(uint, int)> it = [];
        foreach (uint g in intersection) it.Add((GsubSubset.Map(plan, g), values));
        bool ret = it.Count > 0;
        SinglePosSerialize(c, t, sub, valueFormat, it, newFormat);
        return ret;
    }

    private static bool SinglePosFormat2(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int cov = ty.LOff(t, sub, 2);
        uint valueFormat = R.U16(t, sub + 2 + ty.L);
        int valueCount = (int)ty.V(t, sub + 4 + ty.L);
        int values = sub + 4 + ty.L + ty.W;
        int subLength = Len(valueFormat);
        List<(uint, int)> it = [];
        foreach ((uint g, int i) in ZipCoverage(t, cov, valueCount))
        {
            if (!glyphset.Contains(g)) continue;
            it.Add((GsubSubset.Map(plan, g), values + (i * subLength * 2)));
        }
        uint newFormat;
        if (plan.HasNormalizedCoords)
        {
            newFormat = 0;
            foreach ((_, int v) in it) newFormat |= EffectiveFormat(valueFormat, t, v, false, false, sub, plan.LayoutVariationIdxDeltaMap);
        }
        else if ((plan.Flags & SubsetFlags.NoHinting) != 0)
        {
            NoHintingFormat(plan, out bool strip);
            newFormat = 0;
            foreach ((_, int v) in it) newFormat |= EffectiveFormat(valueFormat, t, v, strip, true, sub, null);
        }
        else newFormat = valueFormat;
        bool ret = it.Count > 0;
        SinglePosSerialize(c, t, sub, valueFormat, it, newFormat);
        return ret;
    }

    /// <summary><c>SinglePos::serialize</c>.</summary>
    private static void SinglePosSerialize(SubsetContext ctx, byte[] t, int src, uint srcFormat, List<(uint Gid, int Values)> it, uint newFormat)
    {
        Serializer c = ctx.Serializer;
        int pos = c.Head;
        if (c.AllocateSize(2) < 0) return;
        uint format = 2;
        int len = Len(srcFormat) * 2;
        if (it.Count > 0)
        {
            format = 1;
            ReadOnlySpan<byte> first = R.Slice(t, it[0].Values, len);
            foreach ((_, int v) in it)
            {
                if (!R.Slice(t, v, len).SequenceEqual(first))
                {
                    format = 2;
                    break;
                }
            }
        }
        bool big = false;
        foreach (var x in it) if (x.Gid > 0xFFFF) big = true;
        if (big) format += 2;
        c.PutU16(pos, format);
        Dictionary<uint, (uint, int)> map = ctx.Plan.LayoutVariationIdxDeltaMap;
        List<uint> glyphs = new(it.Count);
        foreach (var x in it) glyphs.Add(x.Gid);
        // SinglePosFormat1_3 / 2_4<MediumTypes>: an Offset32 coverage and a 24-bit valueCount.
        int offW = big ? 4 : 2;
        if (format is 1 or 3)
        {
            int o = c.AllocateSize(offW + 2);
            if (o < 0) return;
            if (!c.CheckAssignU16(o + offW, newFormat, SerializeError.IntOverflow)) return;
            if (it.Count > 0) CopyValues(c, srcFormat, newFormat, t, src, it[0].Values, map);
            CoverageSerializeSerialize(c, o, glyphs, offW);
        }
        else
        {
            int o = c.AllocateSize(offW + 2 + (big ? 3 : 2));
            if (o < 0) return;
            if (!c.CheckAssignU16(o + offW, newFormat, SerializeError.IntOverflow)) return;
            if (big) { if (!c.CheckAssignU24(o + offW + 2, it.Count, SerializeError.ArrayOverflow)) return; }
            else if (!c.CheckAssignU16(o + offW + 2, it.Count, SerializeError.ArrayOverflow)) return;
            foreach ((_, int v) in it) CopyValues(c, srcFormat, newFormat, t, src, v, map);
            CoverageSerializeSerialize(c, o, glyphs, offW);
        }
    }

    // ---- PairPos ----

    /// <summary>
    /// <c>PairPosFormat1_3&lt;Types&gt;::subset</c>: Types::LOffset coverage, a Types::ArrayOf Types::Offset pair sets.
    /// </summary>
    private static bool PairPosFormat1(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int L = ty.L, arr = 6 + L;
        int outp = s.AllocateSize(arr + ty.W);
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        uint vf0 = R.U16(t, sub + 2 + L), vf1 = R.U16(t, sub + 4 + L);
        int cov = ty.LOff(t, sub, 2);
        int count = (int)ty.V(t, sub + arr);
        List<(uint, int)> zipped = ZipCoverage(t, cov, count);
        (uint, uint) newFormats = (vf0, vf1);
        if (plan.HasNormalizedCoords)
            newFormats = PairPos1EffectiveFormats(t, sub, ty, zipped, glyphset, vf0, vf1, false, false, plan.LayoutVariationIdxDeltaMap);
        else if ((plan.Flags & SubsetFlags.NoHinting) != 0)
        {
            NoHintingFormat(plan, out bool strip);
            newFormats = PairPos1EffectiveFormats(t, sub, ty, zipped, glyphset, vf0, vf1, strip, true, null);
        }
        s.PutU16(outp + 2 + L, newFormats.Item1);
        s.PutU16(outp + 4 + L, newFormats.Item2);
        List<uint> newCoverage = [];
        uint len = 0;
        foreach ((uint g, int i) in zipped)
        {
            if (!glyphset.Contains(g)) continue;
            int ps = ty.Off(t, sub, arr + ty.W + (i * ty.W));
            if (!SubsetOffsetArrayAppend(s, outp + arr, ref len, ty.W, ps, o => PairSetSubset(c, t, o, ty, vf0, vf1, newFormats.Item1, newFormats.Item2), ty.W))
                continue;
            newCoverage.Add(GsubSubset.Map(plan, g));
        }
        CoverageSerializeSerialize(s, outp + 2, newCoverage, L);
        return newCoverage.Count > 0;
    }

    private static (uint, uint) PairPos1EffectiveFormats(byte[] t, int sub, Ty ty, List<(uint, int)> zipped, Set glyphset, uint vf0, uint vf1,
        bool stripHints, bool stripEmpty, Dictionary<uint, (uint, int)>? map)
    {
        uint f1 = 0, f2 = 0;
        int len1 = Len(vf0), len2 = Len(vf1);
        int recordSize = ty.W + ((len1 + len2) * 2);
        int arr = 6 + ty.L;
        foreach ((uint g, int i) in zipped)
        {
            if (!glyphset.Contains(g)) continue;
            int ps = ty.Off(t, sub, arr + ty.W + (i * ty.W));
            int n = ps <= 0 ? 0 : (int)ty.V(t, ps);
            for (int k = 0; k < n; k++)
            {
                int rec = ps + ty.W + (k * recordSize);
                if (!glyphset.Contains(ty.V(t, rec))) continue;
                f1 |= EffectiveFormat(vf0, t, rec + ty.W, stripHints, stripEmpty, ps, map);
                f2 |= EffectiveFormat(vf1, t, rec + ty.W + (len1 * 2), stripHints, stripEmpty, ps, map);
            }
            if (map is null && f1 == vf0 && f2 == vf1) break;
        }
        return (f1, f2);
    }

    /// <summary><c>PairSet&lt;Types&gt;::subset</c>: a Types::HBUINT count of records led by a Types::HBGlyphID.</summary>
    private static bool PairSetSubset(SubsetContext c, byte[] t, int ps, Ty ty, uint vf0, uint vf1, uint nf0, uint nf1)
    {
        Serializer s = c.Serializer;
        SubsetPlan plan = c.Plan;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int outp = s.AllocateSize(ty.W);
        if (outp < 0) return false;
        Set glyphset = plan.GlyphsetGsub;
        int len1 = Len(vf0), len2 = Len(vf1);
        int recordSize = ty.W + ((len1 + len2) * 2);
        int count = (int)ty.V(t, ps);
        uint num = 0;
        Dictionary<uint, (uint, int)> map = plan.LayoutVariationIdxDeltaMap;
        for (int i = 0; i < count; i++)
        {
            int rec = ps + ty.W + (i * recordSize);
            uint second = ty.V(t, rec);
            if (!glyphset.Contains(second)) continue;
            int o = s.AllocateSize(ty.W);
            if (o < 0) continue;
            s.PutW(o, ty.W, GsubSubset.Map(plan, second));
            CopyValues(s, vf0, nf0, t, ps, rec + ty.W, map);
            CopyValues(s, vf1, nf1, t, ps, rec + ty.W + (len1 * 2), map);
            num++;
        }
        s.PutW(outp, ty.W, num);
        if (num == 0) s.Revert(snap);
        return num > 0;
    }

    /// <summary>
    /// <c>PairPosFormat2_4&lt;Types&gt;::subset</c>: Types::LOffset coverage and class defs (value formats and 16-bit class
    /// counts between them).
    /// </summary>
    private static bool PairPosFormat2(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Serializer s = c.Serializer;
        int L = ty.L;
        int outp = s.AllocateSize(10 + (3 * L));
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int cov = ty.LOff(t, sub, 2);
        uint vf1 = R.U16(t, sub + 2 + L), vf2 = R.U16(t, sub + 4 + L);
        int cd1 = ty.LOff(t, sub, 6 + L), cd2 = ty.LOff(t, sub, 6 + (2 * L));
        uint class1Count = R.U16(t, sub + 6 + (3 * L)), class2Count = R.U16(t, sub + 8 + (3 * L));
        int values = sub + 10 + (3 * L);

        Dictionary<uint, uint> klass1Map = [];
        SerializeSubset(s, outp + 6 + L, L, cd1, o => ClassDefSubset(c, t, o, klass1Map, true, true, cov));
        s.PutU16(outp + 6 + (3 * L), (uint)klass1Map.Count);
        Dictionary<uint, uint> klass2Map = [];
        SerializeSubset(s, outp + 6 + (2 * L), L, cd2, o => ClassDefSubset(c, t, o, klass2Map, true, false));
        s.PutU16(outp + 8 + (3 * L), (uint)klass2Map.Count);

        int len1 = Len(vf1), len2 = Len(vf2);
        int recordSize = len1 + len2;
        (uint, uint) Effective(bool stripHints, bool stripEmpty, Dictionary<uint, (uint, int)>? map)
        {
            uint f1 = 0, f2 = 0;
            for (uint a = 0; a < class1Count; a++)
            {
                if (!klass1Map.ContainsKey(a)) continue;
                for (uint b = 0; b < class2Count; b++)
                {
                    if (!klass2Map.ContainsKey(b)) continue;
                    int idx = (int)(((a * class2Count) + b) * (uint)recordSize);
                    f1 |= EffectiveFormat(vf1, t, values + (idx * 2), stripHints, stripEmpty, sub, map);
                    f2 |= EffectiveFormat(vf2, t, values + ((idx + len1) * 2), stripHints, stripEmpty, sub, map);
                }
                if (map is null && f1 == vf1 && f2 == vf2) break;
            }
            return (f1, f2);
        }
        (uint, uint) newFormats = (vf1, vf2);
        if (plan.HasNormalizedCoords) newFormats = Effective(false, false, plan.LayoutVariationIdxDeltaMap);
        else if ((plan.Flags & SubsetFlags.NoHinting) != 0)
        {
            NoHintingFormat(plan, out bool strip);
            newFormats = Effective(strip, true, null);
        }
        s.PutU16(outp + 2 + L, newFormats.Item1);
        s.PutU16(outp + 4 + L, newFormats.Item2);

        List<uint> class2Idxs = [];
        for (uint b = 0; b < class2Count; b++) if (klass2Map.ContainsKey(b)) class2Idxs.Add(b);
        Dictionary<uint, (uint, int)> vmap = plan.LayoutVariationIdxDeltaMap;
        for (uint a = 0; a < class1Count; a++)
        {
            if (!klass1Map.ContainsKey(a)) continue;
            foreach (uint b in class2Idxs)
            {
                int idx = (int)(((a * class2Count) + b) * (uint)recordSize);
                CopyValues(s, vf1, newFormats.Item1, t, sub, values + (idx * 2), vmap);
                CopyValues(s, vf2, newFormats.Item2, t, sub, values + ((idx + len1) * 2), vmap);
            }
        }
        bool ret = SerializeSubset(s, outp + 2, L, cov, o => CoverageSubset(c, t, o));
        return klass1Map.Count > 0 && klass2Map.Count > 0 && ret;
    }

    // ---- CursivePos ----

    /// <summary>
    /// <c>CursivePosFormat1_2&lt;Types&gt;::subset</c>: Types::LOffset coverage, a Types::ArrayOf entry/exit records of two
    /// Types::Offset anchors (from the subtable).
    /// </summary>
    private static bool CursivePosFormat1(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int W = ty.W, arr = 2 + ty.L;
        int cov = ty.LOff(t, sub, 2);
        int count = (int)ty.V(t, sub + arr);
        List<(uint, int)> it = [];
        foreach ((uint g, int i) in ZipCoverage(t, cov, count))
        {
            if (!glyphset.Contains(g)) continue;
            it.Add((GsubSubset.Map(plan, g), sub + arr + W + (i * 2 * W)));
        }
        bool ret = it.Count > 0;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(arr + W);
        if (outp < 0) return ret;
        s.PutU16(outp, R.U16(t, sub));
        s.PutW(outp + arr, W, (uint)it.Count);
        foreach ((_, int rec) in it)
        {
            int o = s.Embed(R.Slice(t, rec, 2 * W));
            if (o < 0) break;
            SerializeSubset(s, o, W, ty.Off(t, sub, rec - sub), x => AnchorSubset(c, t, x));
            SerializeSubset(s, o + W, W, ty.Off(t, sub, rec + W - sub), x => AnchorSubset(c, t, x));
        }
        List<uint> glyphs = [];
        foreach ((uint g, _) in it) glyphs.Add(g);
        CoverageSerializeSerialize(s, outp + 2, glyphs, ty.L);
        return ret;
    }

    // ---- Mark attachment ----

    /// <summary><c>Markclass_closure_and_remap_indexes</c> over a MarkArray of <paramref name="ty"/> (count and anchor offsets Types::size).</summary>
    internal static Dictionary<uint, uint> MarkclassClosureAndRemapIndexes(byte[] t, int markCoverage, int markArray, Set glyphset, Ty ty)
    {
        Set origClasses = new();
        int count = markArray <= 0 ? 0 : (int)ty.V(t, markArray);
        foreach ((uint g, int i) in ZipCoverage(t, markCoverage, count))
            if (glyphset.Contains(g)) origClasses.Add(R.U16(t, markArray + ty.W + (i * (2 + ty.W))));
        Dictionary<uint, uint> map = [];
        uint idx = 0;
        foreach (uint k in origClasses)
        {
            if (map.ContainsKey(k)) continue;
            map[k] = idx++;
        }
        return map;
    }

    /// <summary><c>MarkArray&lt;Types&gt;::subset</c>: a Types::ArrayOf records of a 16-bit class and a Types::Offset anchor.</summary>
    private static bool MarkArraySubset(SubsetContext c, byte[] t, int markArray, int markCoverage, Dictionary<uint, uint> klassMapping, Ty ty)
    {
        Serializer s = c.Serializer;
        Set glyphset = c.Plan.GlyphsetGsub;
        int W = ty.W;
        int outp = s.AllocateSize(W);
        if (outp < 0) return false;
        int count = (int)ty.V(t, markArray);
        bool ret = false;
        uint newLength = 0;
        foreach ((uint g, int i) in ZipCoverage(t, markCoverage, count))
        {
            if (!glyphset.Contains(g)) continue;
            int rec = markArray + W + (i * (2 + W));
            int o = s.Embed(R.Slice(t, rec, 2 + W));
            if (o >= 0)
            {
                uint klass = R.U16(t, rec);
                s.PutU16(o, klassMapping.TryGetValue(klass, out uint nk) ? nk : Set.Invalid);
                ret |= SerializeSubset(s, o + 2, W, ty.Off(t, markArray, rec + 2 - markArray), x => AnchorSubset(c, t, x));
            }
            newLength++;
        }
        if (!s.CheckAssignW(outp, W, newLength, SerializeError.ArrayOverflow)) return false;
        return ret;
    }

    /// <summary><c>collect_subset_anchor_indexes</c> over a matrix of Types::Offset (<paramref name="w"/>) anchors at <paramref name="offsets"/>.</summary>
    private static void CollectSubsetAnchorIndexes(byte[] t, int coverage, int rows, uint classCount, int offsets, int w, Set glyphset, SubsetPlan plan,
        Dictionary<uint, uint> klassMapping, List<uint> newCoverage, List<uint> indexes)
    {
        foreach ((uint g, int row) in ZipCoverage(t, coverage, rows))
        {
            if (!glyphset.Contains(g)) continue;
            bool nonEmpty = false;
            for (uint col = 0; col < classCount; col++)
            {
                if (klassMapping.ContainsKey(col) && LT.Value(t, offsets + (int)((((uint)row * classCount) + col) * (uint)w), w) != 0)
                {
                    nonEmpty = true;
                    break;
                }
            }
            if (!nonEmpty) continue;
            newCoverage.Add(GsubSubset.Map(plan, g));
            for (uint col = 0; col < classCount; col++)
                if (klassMapping.ContainsKey(col)) indexes.Add(((uint)row * classCount) + col);
        }
    }

    /// <summary>
    /// <c>AnchorMatrix&lt;Types, RowCount&gt;::subset</c>: a <paramref name="rowW"/>-byte row count and Types::Offset anchors.
    /// </summary>
    private static bool AnchorMatrixSubset(SubsetContext c, byte[] t, int matrix, uint numRows, List<uint> indexIter, int rowW, int w)
    {
        if (indexIter.Count == 0) return false;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(rowW);
        if (outp < 0) return false;
        s.PutW(outp, rowW, numRows);
        foreach (uint i in indexIter)
        {
            int at = matrix + rowW + (int)(i * (uint)w);
            int o = s.Embed(R.Slice(t, at, w));
            if (o < 0) return false;
            SerializeSubset(s, o, w, OffN(t, matrix, at - matrix, w), x => AnchorSubset(c, t, x));
        }
        return true;
    }

    /// <summary>
    /// <c>MarkBasePosFormat1_2::subset</c> and <c>MarkMarkPosFormat1_2::subset</c> (same layout; MarkBase's AnchorMatrix rows
    /// are a Types::HBUINT, MarkMark's a HBUINT16).
    /// </summary>
    private static bool MarkBasePosFormat1(SubsetContext c, byte[] t, int sub, Ty ty, bool markMark)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int L = ty.L, W = ty.W;
        int outp = s.AllocateSize(4 + (4 * L));
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int markCoverage = ty.LOff(t, sub, 2), baseCoverage = ty.LOff(t, sub, 2 + L);
        uint classCount = R.U16(t, sub + 2 + (2 * L));
        int markArray = ty.LOff(t, sub, 4 + (2 * L)), baseArray = ty.LOff(t, sub, 4 + (3 * L));
        Dictionary<uint, uint> klassMapping = MarkclassClosureAndRemapIndexes(t, markCoverage, markArray, glyphset, ty);
        if (klassMapping.Count == 0) return false;
        s.PutU16(outp + 2 + (2 * L), (uint)klassMapping.Count);
        List<uint> newCoverage = [];
        foreach ((uint g, _) in ZipCoverage(t, markCoverage, markArray <= 0 ? 0 : (int)ty.V(t, markArray)))
            if (glyphset.Contains(g)) newCoverage.Add(GsubSubset.Map(plan, g));
        if (!CoverageSerializeSerialize(s, outp + 2, newCoverage, L)) return false;
        if (!SerializeSubset(s, outp + 4 + (2 * L), L, markArray, o => MarkArraySubset(c, t, o, markCoverage, klassMapping, ty))) return false;

        newCoverage = [];
        List<uint> baseIndexes = [];
        int rowW = markMark ? 2 : W;
        int rows = baseArray <= 0 ? 0 : (int)LT.Value(t, baseArray, rowW);
        CollectSubsetAnchorIndexes(t, baseCoverage, rows, classCount, baseArray + rowW, W, glyphset, plan, klassMapping, newCoverage, baseIndexes);
        if (newCoverage.Count == 0) return false;
        if (!CoverageSerializeSerialize(s, outp + 2 + L, newCoverage, L)) return false;
        return SerializeSubset(s, outp + 4 + (3 * L), L, baseArray, o => AnchorMatrixSubset(c, t, o, (uint)newCoverage.Count, baseIndexes, rowW, W));
    }

    private static bool MarkLigPosFormat1(SubsetContext c, byte[] t, int sub, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        Serializer s = c.Serializer;
        int L = ty.L;
        int outp = s.AllocateSize(4 + (4 * L));
        if (outp < 0) return false;
        s.PutU16(outp, R.U16(t, sub));
        int markCoverage = ty.LOff(t, sub, 2), ligatureCoverage = ty.LOff(t, sub, 2 + L);
        uint classCount = R.U16(t, sub + 2 + (2 * L));
        int markArray = ty.LOff(t, sub, 4 + (2 * L)), ligatureArray = ty.LOff(t, sub, 4 + (3 * L));
        Dictionary<uint, uint> klassMapping = MarkclassClosureAndRemapIndexes(t, markCoverage, markArray, glyphset, ty);
        if (klassMapping.Count == 0) return false;
        s.PutU16(outp + 2 + (2 * L), (uint)klassMapping.Count);
        List<uint> newMarkCoverage = [];
        foreach ((uint g, _) in ZipCoverage(t, markCoverage, markArray <= 0 ? 0 : (int)ty.V(t, markArray)))
            if (glyphset.Contains(g)) newMarkCoverage.Add(plan.MapGsubGlyph(g));
        if (!CoverageSerializeSerialize(s, outp + 2, newMarkCoverage, L)) return false;
        if (!SerializeSubset(s, outp + 4 + (2 * L), L, markArray, o => MarkArraySubset(c, t, o, markCoverage, klassMapping, ty))) return false;
        List<uint> newLigCoverage = [];
        if (!SerializeSubset(s, outp + 4 + (3 * L), L, ligatureArray, o => LigatureArraySubset(c, t, o, ligatureCoverage, classCount, klassMapping, newLigCoverage, ty)))
            return false;
        return CoverageSerializeSerialize(s, outp + 2 + L, newLigCoverage, L);
    }

    /// <summary>
    /// <c>LigatureArray&lt;Types&gt;::subset</c>: a Types::ArrayOf Types::Offset to LigatureAttach (AnchorMatrix with 16-bit rows).
    /// </summary>
    private static bool LigatureArraySubset(SubsetContext c, byte[] t, int la, int coverage, uint classCount, Dictionary<uint, uint> klassMapping,
        List<uint> newCoverage, Ty ty)
    {
        SubsetPlan plan = c.Plan;
        Serializer s = c.Serializer;
        int W = ty.W;
        int outp = s.AllocateSize(W);
        if (outp < 0) return false;
        bool ret = false;
        int count = (int)ty.V(t, la);
        uint len = 0;
        foreach ((uint g, int i) in ZipCoverage(t, coverage, count))
        {
            if (!plan.GlyphMapGsub.ContainsKey(g)) continue;
            int src = ty.Off(t, la, W + (i * W));
            uint rows = U16(t, src, 0);
            bool nonEmpty = false;
            List<uint> indexes = [];
            for (uint index = 0; index < rows * classCount; index++)
            {
                if (!klassMapping.ContainsKey(index % classCount)) continue;
                indexes.Add(index);
                if (src != 0 && LT.Value(t, src + 2 + (int)(index * (uint)W), W) != 0) nonEmpty = true;
            }
            if (!nonEmpty) continue;
            len++;
            if (!s.ExtendSize(outp, W + (len * (long)W))) return false;
            s.PutW(outp, W, len);
            int o = outp + (int)(len * W);
            ret |= SerializeSubset(s, o, W, src, x => AnchorMatrixSubset(c, t, x, rows, indexes, 2, W));
            newCoverage.Add(plan.MapGsubGlyph(g));
        }
        return ret;
    }
}
