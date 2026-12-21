// Port of VARC subsetting: OT/Var/VARC/VARC-subset.hh (varc_subset_plan_t, VARC::subset), VARC::closure_glyphs and
// VarComponent::decompile_record (OT/Var/VARC/VARC.cc, with the field offsets the subsetter rewrites), and the
// serializers it uses from hb-ot-layout-common.hh: Condition / ConditionList (serialize, collect_var_indices) and
// MultiItemVariationStore / SparseVarRegionList / SparseVariationRegion / SparseVarRegionAxis / MultiVarData.
using HarfBuzz.OT;
using HarfBuzz.Subset.Layout;
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset.Tables;

internal static class VarcSubset
{
    private const uint NoVariation = 0xFFFFFFFF;
    private const long Budget32 = 32; // HB_BUDGET_32
    private const int MaxNestingLevel = 64;

    // VarComponent::flags_t
    private const uint HaveAxes = 1u << 1, AxisValuesHaveVariation = 1u << 2, TransformHasVariation = 1u << 3,
        HaveCondition = 1u << 7, GidIs24Bit = 1u << 12, ReservedMask = ~((1u << 15) - 1);

    // The transform fields, in record order: translate x/y, rotation, scale x/y, skew x/y, tcenter x/y.
    private static ReadOnlySpan<uint> TransformFlags => [1u << 4, 1u << 5, 1u << 6, 1u << 8, 1u << 9, 1u << 13, 1u << 14, 1u << 10, 1u << 11];

    /// <summary><c>VarComponent::record_t</c> without the transform.</summary>
    private struct Component
    {
        public uint Flags, Gid;
        public int GidOffset, GidSize;
        public uint ConditionIndex;
        public int ConditionOffset, ConditionSize;
        public uint AxisIndicesIndex;
        public int AxisIndicesOffset, AxisIndicesSize;
        public uint AxisValuesVarIdx;
        public int AxisValuesVarOffset, AxisValuesVarSize;
        public uint TransformVarIdx;
        public int TransformVarOffset, TransformVarSize;
        public int Size;
    }

    private static int Off32(ReadOnlySpan<byte> t, int at) => (int)R.U32(t, at);

    private static int AxisIndicesList(ReadOnlySpan<byte> t) => Cff2.IndexOrNull(t, R.U32(t, 16));

    private static int GlyphRecords(ReadOnlySpan<byte> t) => Cff2.IndexOrNull(t, R.U32(t, 20));

    /// <summary><c>CFFIndex::get_size</c>.</summary>
    private static long IndexSize(ReadOnlySpan<byte> t, int index)
    {
        uint count = Cff2.IndexCount(t, index);
        if (count == 0) return 4;
        int offSize = t[index + 4];
        int p = index + 5 + (int)(count * (uint)offSize);
        uint last = offSize switch { 1 => R.U8(t, p), 2 => R.U16(t, p), 3 => R.U24(t, p), _ => R.U32(t, p) };
        return 4 + 1 + ((long)offSize * (count + 1)) + (uint)(last - 1); // unsigned, as get_size on 64-bit
    }

    /// <summary><c>VarComponent::decompile_record</c>, recording where each rewritable field sits.</summary>
    private static bool Decompile(ReadOnlySpan<byte> t, ReadOnlySpan<byte> r, out Component d, ref long budget)
    {
        d = default;
        int p = 0;
        if (!Varc.ReadUInt32Var(r, ref p, out d.Flags)) return false;
        d.GidOffset = p;
        d.GidSize = (d.Flags & GidIs24Bit) != 0 ? 3 : 2;
        if (r.Length - p < d.GidSize) return false;
        d.Gid = d.GidSize == 3 ? (uint)((r[p] << 16) | (r[p + 1] << 8) | r[p + 2]) : (uint)((r[p] << 8) | r[p + 1]);
        p += d.GidSize;

        if ((d.Flags & HaveCondition) != 0)
        {
            d.ConditionOffset = p;
            if (!Varc.ReadUInt32Var(r, ref p, out d.ConditionIndex)) return false;
            d.ConditionSize = p - d.ConditionOffset;
        }
        if ((d.Flags & HaveAxes) != 0)
        {
            d.AxisIndicesOffset = p;
            if (!Varc.ReadUInt32Var(r, ref p, out d.AxisIndicesIndex)) return false;
            d.AxisIndicesSize = p - d.AxisIndicesOffset;
            int list = AxisIndicesList(t);
            ReadOnlySpan<byte> indices = list != 0 ? Cff2.IndexItem(t, list, d.AxisIndicesIndex) : default;
            // Counting walks the whole encoded list: charge the walk before doing it.
            budget -= indices.Length;
            if (budget < 0) return false;
            if (!Varc.CountTupleValues(indices, out int axisCount)) return false;
            if (axisCount != 0 && (budget -= axisCount) < 0) return false;
            if (!Varc.SkipTupleValues(r, ref p, axisCount)) return false;
        }
        d.AxisValuesVarIdx = NoVariation;
        if ((d.Flags & AxisValuesHaveVariation) != 0)
        {
            d.AxisValuesVarOffset = p;
            if (!Varc.ReadUInt32Var(r, ref p, out d.AxisValuesVarIdx)) return false;
            d.AxisValuesVarSize = p - d.AxisValuesVarOffset;
        }
        d.TransformVarIdx = NoVariation;
        if ((d.Flags & TransformHasVariation) != 0)
        {
            d.TransformVarOffset = p;
            if (!Varc.ReadUInt32Var(r, ref p, out d.TransformVarIdx)) return false;
            d.TransformVarSize = p - d.TransformVarOffset;
        }
        foreach (uint flag in TransformFlags)
        {
            if ((d.Flags & flag) == 0) continue;
            if (r.Length - p < 2) return false;
            p += 2;
        }
        uint reserved = d.Flags & ReservedMask;
        while (reserved != 0)
        {
            if (!Varc.ReadUInt32Var(r, ref p, out _)) return false;
            reserved &= reserved - 1;
        }
        d.Size = p;
        return true;
    }

    /// <summary><c>VARC::closure_glyphs</c>: adds the components of every VARC glyph, recursively.</summary>
    public static bool Closure(SubsetPlan plan, Set glyphset)
    {
        byte[] t = plan.Source.Table(OtTags.T("VARC")).ToArray();
        if (t.Length == 0 || !Varc.Sanitize(t) || R.U16(t, 0) == 0) return true;
        Stack<uint> pending = new();
        foreach (uint gid in glyphset) pending.Push(gid);
        int records = GlyphRecords(t);
        long recordsSize = records != 0 ? IndexSize(t, records) : 4;
        long budget = SubsetContext.BudgetSubsetLayout;
        int coverage = Off32(t, 4);
        while (pending.Count != 0)
        {
            uint gid = pending.Pop();
            int index = OT.Layout.Coverage.Get(t, coverage, gid);
            if (index == OT.Layout.Coverage.NotCovered) continue;
            ReadOnlySpan<byte> record = records != 0 ? Cff2.IndexItem(t, records, (uint)index) : default;
            if (record.Length > recordsSize) return false;
            recordsSize -= record.Length;
            while (!record.IsEmpty)
            {
                if (!Decompile(t, record, out Component component, ref budget)) return false;
                if (!glyphset.Contains(component.Gid))
                {
                    glyphset.Add(component.Gid);
                    pending.Push(component.Gid);
                }
                record = record[component.Size..];
            }
        }
        return true;
    }

    /// <summary><c>VARC::depend</c>: (glyph, VARC, component) for every component of every VARC glyph; false on failure.</summary>
    public static bool Depend(Face face, Action<uint, uint, uint> addDepend, ref long budget)
    {
        byte[] t = face.Table(OtTags.T("VARC")).ToArray();
        if (t.Length == 0 || !Varc.Sanitize(t) || R.U16(t, 0) == 0) return true;
        int records = GlyphRecords(t);
        long recordsSize = records != 0 ? IndexSize(t, records) : 4;
        uint count = Cff2.IndexCount(t, records);
        foreach ((uint gid, int index) in LayoutSubset.ZipCoverage(t, Off32(t, 4), (int)Math.Min(count, int.MaxValue)))
        {
            ReadOnlySpan<byte> record = Cff2.IndexItem(t, records, (uint)index);
            if (record.Length > recordsSize) return false;
            recordsSize -= record.Length;
            while (!record.IsEmpty)
            {
                if (!Decompile(t, record, out Component component, ref budget)) return false;
                addDepend(gid, OtTags.T("VARC"), component.Gid);
                record = record[component.Size..];
            }
        }
        return true;
    }

    // ---- Condition / ConditionList ----

    /// <summary><c>Condition::collect_var_indices</c>; <paramref name="c"/> 0 is the Null condition.</summary>
    internal static bool CollectConditionVarIndices(ReadOnlySpan<byte> t, int c, Set varIndices, int depth, ref long budget)
    {
        if (depth == 0) return false;
        if ((budget -= 1) < 0) return false;
        int format = c == 0 ? 0 : R.U16(t, c);
        switch (format)
        {
            case 0:
            case 1:
                return true;
            case 2:
                if (R.U32(t, c + 4) != NoVariation) varIndices.Add(R.U32(t, c + 4));
                return true;
            case 3:
            case 4:
            {
                int n = R.U8(t, c + 2);
                for (int i = 0; i < n; i++)
                {
                    int o = (int)R.U24(t, c + 3 + (i * 3));
                    if (!CollectConditionVarIndices(t, o == 0 ? 0 : c + o, varIndices, depth - 1, ref budget)) return false;
                }
                return true;
            }
            case 5:
            {
                int o = (int)R.U24(t, c + 2);
                return CollectConditionVarIndices(t, o == 0 ? 0 : c + o, varIndices, depth - 1, ref budget);
            }
            default:
                return false;
        }
    }

    /// <summary><c>Condition::serialize (src, varidx_map, axis_map)</c> into the current object.</summary>
    internal static bool SerializeCondition(Serializer s, ReadOnlySpan<byte> t, int c, Dictionary<uint, uint> varidxMap,
        Dictionary<uint, uint>? axisMap, ref long budget)
    {
        // And/Or children may all share one subtree, or be null: charge every node.
        budget -= Budget32;
        if (!s.CheckSuccess(budget >= 0)) return false;
        int format = c == 0 ? 0 : R.U16(t, c);
        switch (format)
        {
            case 0:
            {
                // The Null condition is True: a constant ConditionValue.
                int o = s.AllocateSize(8);
                if (o < 0) return false;
                s.PutU16(o, 2);
                s.PutU16(o + 2, 1);
                s.PutU32(o + 4, NoVariation);
                return true;
            }
            case 1:
            {
                int o = s.Embed(t.Slice(c, 8));
                if (o < 0) return false;
                if (axisMap is not null)
                {
                    if (!axisMap.TryGetValue(R.U16(t, c + 2), out uint axis))
                    {
                        s.Err(SerializeError.Other);
                        return false;
                    }
                    if (!s.CheckAssignU16(o + 2, axis, SerializeError.IntOverflow)) return false;
                }
                return true;
            }
            case 2:
            {
                int o = s.Embed(t.Slice(c, 8));
                uint varIdx = R.U32(t, c + 4);
                if (o < 0) return false;
                uint mapped = NoVariation;
                if (varIdx != NoVariation && !varidxMap.TryGetValue(varIdx, out mapped)) return false;
                s.PutU32(o + 4, mapped);
                return true;
            }
            case 3:
            case 4:
            {
                int n = R.U8(t, c + 2);
                int o = s.AllocateSize(3 + (n * 3));
                if (o < 0) return false;
                s.PutU16(o, (uint)format);
                s.PutU8(o + 2, (uint)n);
                for (int i = 0; i < n; i++)
                {
                    int co = (int)R.U24(t, c + 3 + (i * 3));
                    int child = co == 0 ? 0 : c + co;
                    s.Push();
                    if (!SerializeCondition(s, t, child, varidxMap, axisMap, ref budget))
                    {
                        s.PopDiscard();
                        return false;
                    }
                    s.AddLink(o + 3 + (i * 3), 3, s.PopPack());
                }
                return true;
            }
            case 5:
            {
                int o = s.Embed(t.Slice(c, 5));
                if (o < 0) return false;
                s.PutU24(o + 2, 0);
                int co = (int)R.U24(t, c + 2);
                s.Push();
                if (!SerializeCondition(s, t, co == 0 ? 0 : c + co, varidxMap, axisMap, ref budget))
                {
                    s.PopDiscard();
                    return false;
                }
                s.AddLink(o + 2, 3, s.PopPack());
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary><c>ConditionList::serialize (src, condition_map, varidx_map, axis_map)</c>.</summary>
    private static bool SerializeConditionList(Serializer s, ReadOnlySpan<byte> t, int list, IncBimap conditionMap,
        Dictionary<uint, uint> varidxMap, Dictionary<uint, uint>? axisMap, ref long budget)
    {
        uint srcCount = list == 0 ? 0 : R.U32(t, list);
        int n = conditionMap.Population;
        int o = s.AllocateSize(4 + (4L * n));
        if (o < 0) return false;
        s.PutU32(o, (uint)n);
        for (int i = 0; i < n; i++)
        {
            uint oldIndex = conditionMap.Backward((uint)i);
            if (oldIndex >= srcCount) return false;
            uint co = R.U32(t, list + 4 + ((int)oldIndex * 4));
            s.Push();
            if (!SerializeCondition(s, t, co == 0 ? 0 : list + (int)co, varidxMap, axisMap, ref budget))
            {
                s.PopDiscard();
                return false;
            }
            s.AddLink(o + 4 + (i * 4), 4, s.PopPack());
        }
        return true;
    }

    // ---- MultiItemVariationStore ----

    private static int MvsDataCount(ReadOnlySpan<byte> t, int store) => store == 0 ? 0 : R.U16(t, store + 6);

    private static int MvsData(ReadOnlySpan<byte> t, int store, int i)
    {
        uint o = R.U32(t, store + 8 + (i * 4));
        return o == 0 ? 0 : store + (int)o;
    }

    private static int MvdRegionCount(ReadOnlySpan<byte> t, int vd) => vd == 0 ? 0 : R.U16(t, vd + 1);

    /// <summary>The delta-set TupleList (a CFF2 INDEX) of a MultiVarData; 0 for none.</summary>
    private static int MvdDeltaSets(ReadOnlySpan<byte> t, int vd)
    {
        if (vd == 0) return 0;
        uint o = R.U32(t, vd + 3 + (MvdRegionCount(t, vd) * 2));
        return o == 0 ? 0 : Cff2.IndexOrNull(t, vd + (long)o);
    }

    /// <summary><c>MultiItemVariationStore::create_subset_plan</c>.</summary>
    private static bool CreateSubsetPlan(ReadOnlySpan<byte> t, int store, Set varIndices, out IncBimap[] innerMaps, Dictionary<uint, uint> varidxMap)
    {
        int count = MvsDataCount(t, store);
        innerMaps = new IncBimap[count];
        for (int i = 0; i < count; i++) innerMaps[i] = new IncBimap();
        foreach (uint varIdx in varIndices)
        {
            uint outer = varIdx >> 16, inner = varIdx & 0xFFFF;
            if (outer >= count || inner >= Cff2.IndexCount(t, MvdDeltaSets(t, MvsData(t, store, (int)outer)))) return false;
            innerMaps[outer].Add(inner);
        }
        uint newOuter = 0;
        for (int outer = 0; outer < count; outer++)
        {
            IncBimap innerMap = innerMaps[outer];
            if (innerMap.Population == 0) continue;
            for (uint newInner = 0; newInner < innerMap.Population; newInner++)
                varidxMap[((uint)outer << 16) | innerMap.Backward(newInner)] = (newOuter << 16) | newInner;
            newOuter++;
        }
        return true;
    }

    /// <summary><c>MultiItemVariationStore::serialize (src, inner_maps, axis_map)</c>.</summary>
    private static bool SerializeMultiVarStore(Serializer s, ReadOnlySpan<byte> t, int store, IncBimap[] innerMaps,
        Dictionary<uint, uint>? axisMap, ref long budget)
    {
        int dataCount = MvsDataCount(t, store);
        int o = s.AllocateSize(8);
        if (o < 0 || innerMaps.Length < dataCount) return false;
        s.PutU16(o, 1);
        uint regionsOff = store == 0 ? 0 : R.U32(t, store + 2);
        int srcRegions = regionsOff == 0 ? 0 : store + (int)regionsOff;
        uint srcRegionCount = srcRegions == 0 ? 0 : R.U32(t, srcRegions);
        Set regionIndices = new();
        int setCount = 0;
        for (int i = 0; i < dataCount; i++)
        {
            if (innerMaps[i].Population == 0) continue;
            setCount++;
            int vd = MvsData(t, store, i);
            for (int r = 0; r < MvdRegionCount(t, vd); r++) regionIndices.Add(R.U16(t, vd + 3 + (r * 2)));
        }
        regionIndices.RemoveRange(srcRegionCount, Set.Invalid);
        IncBimap regionMap = new();
        regionMap.AddSet(regionIndices);

        // regions.serialize_serialize: SparseVarRegionList
        s.Push();
        if (!SerializeRegionList(s, t, srcRegions, srcRegionCount, regionMap, axisMap, ref budget))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(o + 2, 4, s.PopPack());

        s.PutU16(o + 6, (uint)setCount);
        int offs = s.AllocateSize(4L * setCount);
        if (offs < 0) return false;
        int setIndex = 0;
        for (int i = 0; i < dataCount; i++)
        {
            if (innerMaps[i].Population == 0) continue;
            s.Push();
            if (!SerializeMultiVarData(s, t, MvsData(t, store, i), innerMaps[i], regionMap, ref budget))
            {
                s.PopDiscard();
                return false;
            }
            s.AddLink(offs + (setIndex++ * 4), 4, s.PopPack());
        }
        return true;
    }

    private static bool SerializeRegionList(Serializer s, ReadOnlySpan<byte> t, int src, uint srcCount, IncBimap regionMap,
        Dictionary<uint, uint>? axisMap, ref long budget)
    {
        int n = regionMap.Population;
        int o = s.AllocateSize(4 + (4L * n));
        if (o < 0) return false;
        s.PutU32(o, (uint)n);
        for (int i = 0; i < n; i++)
        {
            uint oldIndex = regionMap.Backward((uint)i);
            if (oldIndex >= srcCount) return false;
            uint ro = R.U32(t, src + 4 + ((int)oldIndex * 4));
            int region = ro == 0 ? 0 : src + (int)ro;
            s.Push();
            if (!SerializeRegion(s, t, region, axisMap, ref budget))
            {
                s.PopDiscard();
                return false;
            }
            s.AddLink(o + 4 + (i * 4), 4, s.PopPack());
        }
        return true;
    }

    /// <summary><c>SparseVariationRegion::serialize</c>: an array of offsets to SparseVarRegionAxis records.</summary>
    private static bool SerializeRegion(Serializer s, ReadOnlySpan<byte> t, int region, Dictionary<uint, uint>? axisMap, ref long budget)
    {
        int axes = region == 0 ? 0 : R.U16(t, region);
        // Any number of offsets can share one region or axis: charge every object written.
        budget -= Budget32 * (1 + axes);
        if (!s.CheckSuccess(budget >= 0)) return false;
        int o = s.AllocateSize(2 + (4L * axes));
        if (o < 0) return false;
        s.PutU16(o, (uint)axes);
        for (int i = 0; i < axes; i++)
        {
            uint ao = R.U32(t, region + 2 + (i * 4));
            if (ao == 0) return false;
            int axis = region + (int)ao;
            s.Push();
            int a = s.Embed(t.Slice(axis, 8));
            bool ok = a >= 0;
            if (ok && axisMap is not null)
            {
                if (!axisMap.TryGetValue(R.U16(t, axis), out uint mapped))
                {
                    s.Err(SerializeError.Other);
                    ok = false;
                }
                else
                {
                    ok = s.CheckAssignU16(a, mapped, SerializeError.IntOverflow);
                }
            }
            if (!ok)
            {
                s.PopDiscard();
                return false;
            }
            s.AddLink(o + 2 + (i * 4), 4, s.PopPack());
        }
        return true;
    }

    /// <summary><c>MultiVarData::serialize (src, inner_map, region_map)</c>.</summary>
    private static bool SerializeMultiVarData(Serializer s, ReadOnlySpan<byte> t, int src, IncBimap innerMap, IncBimap regionMap, ref long budget)
    {
        int regionCount = MvdRegionCount(t, src);
        int o = s.AllocateSize(1 + 2 + (regionCount * 2) + 4, false);
        if (o < 0) return false;
        s.PutU8(o, 1);
        s.PutU16(o + 1, (uint)regionCount);
        for (int i = 0; i < regionCount; i++)
        {
            uint oldRegion = R.U16(t, src + 3 + (i * 2));
            if (!regionMap.Has(oldRegion)) return false;
            s.PutU16(o + 3 + (i * 2), regionMap[oldRegion]);
        }
        s.PutU32(o + 3 + (regionCount * 2), 0);
        int srcDeltaSets = MvdDeltaSets(t, src);
        uint srcCount = Cff2.IndexCount(t, srcDeltaSets);
        long deltaSetsSize = srcDeltaSets != 0 ? IndexSize(t, srcDeltaSets) : 4;
        List<byte[]> deltaSets = new(innerMap.Population);
        long dataSize = 0;
        for (uint i = 0; i < innerMap.Population; i++)
        {
            uint oldInner = innerMap.Backward(i);
            if (oldInner >= srcCount) return false;
            ReadOnlySpan<byte> bytes = Cff2.IndexItem(t, srcDeltaSets, oldInner);
            if (bytes.Length > deltaSetsSize) return s.CheckSuccess(false);
            deltaSetsSize -= bytes.Length;
            dataSize += bytes.Length;
            deltaSets.Add(bytes.ToArray());
        }
        budget -= dataSize;
        if (!s.CheckSuccess(budget >= 0)) return false;
        s.Push();
        if (!CffDictIndex(s, deltaSets))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(o + 3 + (regionCount * 2), 4, s.PopPack());
        return true;
    }

    private static bool CffDictIndex(Serializer s, IReadOnlyList<byte[]> items) => Cff.CffDict.SerializeIndex(s, items, 4);

    // ---- VARC::subset ----

    private static void AppendVarint(List<byte> o, uint v)
    {
        if (v < 0x80) o.Add((byte)v);
        else if (v < 0x4000)
        {
            o.Add((byte)(0x80 | (v >> 8)));
            o.Add((byte)v);
        }
        else if (v < 0x200000)
        {
            o.Add((byte)(0xC0 | (v >> 16)));
            o.Add((byte)(v >> 8));
            o.Add((byte)v);
        }
        else if (v < 0x10000000)
        {
            o.Add((byte)(0xE0 | (v >> 24)));
            o.Add((byte)(v >> 16));
            o.Add((byte)(v >> 8));
            o.Add((byte)v);
        }
        else
        {
            o.Add(0xF0);
            o.Add((byte)(v >> 24));
            o.Add((byte)(v >> 16));
            o.Add((byte)(v >> 8));
            o.Add((byte)v);
        }
    }

    private static bool AppendBytes(List<byte> o, ReadOnlySpan<byte> record, int componentSize, int start, int end)
    {
        if (start > end || end > componentSize) return false;
        foreach (byte b in record[start..end]) o.Add(b);
        return true;
    }

    public static bool Subset(SubsetContext c)
    {
        Serializer s = c.Serializer;
        SubsetPlan plan = c.Plan;
        byte[] t = c.SourceArray;
        if (!Varc.Sanitize(t))
        {
            s.Err(SerializeError.Other);
            return false;
        }
        int coverage = Off32(t, 4), varStore = Off32(t, 8), conditionList = Off32(t, 12);
        int axisIndices = AxisIndicesList(t), records = GlyphRecords(t);
        uint conditionCount = conditionList == 0 ? 0 : R.U32(t, conditionList);
        uint axisIndicesCount = Cff2.IndexCount(t, axisIndices);

        bool Fail()
        {
            s.Err(SerializeError.Other);
            return false;
        }

        // collect_glyphs
        List<uint> oldIndices = [], newGids = [];
        long recordsSize = records != 0 ? IndexSize(t, records) : 4;
        long dataSize = 0;
        uint recordCount = Cff2.IndexCount(t, records);
        foreach ((uint oldGid, int index) in LayoutSubset.ZipCoverage(t, coverage, (int)Math.Min(recordCount, int.MaxValue)))
        {
            if (!plan.GlyphsetVarced.Contains(oldGid)) continue;
            if (!plan.NewGidForOldGid(oldGid, out uint newGid)) return Fail();
            oldIndices.Add((uint)index);
            newGids.Add(newGid);
            int length = Cff2.IndexItem(t, records, (uint)index).Length;
            if (length > recordsSize) return Fail();
            recordsSize -= length;
            dataSize += length;
        }
        if (oldIndices.Count == 0) return false;

        // collect_indices
        Set conditionIndices = new(), axisIndicesSet = new(), varIndices = new();
        foreach (uint oldIndex in oldIndices)
        {
            ReadOnlySpan<byte> remaining = Cff2.IndexItem(t, records, oldIndex);
            while (!remaining.IsEmpty)
            {
                if (!Decompile(t, remaining, out Component component, ref c.BudgetRemaining)) return Fail();
                if ((component.Flags & HaveCondition) != 0)
                {
                    if (component.ConditionIndex >= conditionCount) return Fail();
                    conditionIndices.Add(component.ConditionIndex);
                }
                if ((component.Flags & HaveAxes) != 0)
                {
                    if (component.AxisIndicesIndex >= axisIndicesCount) return Fail();
                    axisIndicesSet.Add(component.AxisIndicesIndex);
                }
                if ((component.Flags & AxisValuesHaveVariation) != 0 && component.AxisValuesVarIdx != NoVariation)
                    varIndices.Add(component.AxisValuesVarIdx);
                if ((component.Flags & TransformHasVariation) != 0 && component.TransformVarIdx != NoVariation)
                    varIndices.Add(component.TransformVarIdx);
                remaining = remaining[component.Size..];
            }
        }
        foreach (uint conditionIndex in conditionIndices)
        {
            uint co = R.U32(t, conditionList + 4 + ((int)conditionIndex * 4));
            if (!CollectConditionVarIndices(t, co == 0 ? 0 : conditionList + (int)co, varIndices, MaxNestingLevel, ref c.BudgetRemaining))
                return Fail();
        }

        // create_maps: instancing an axis VARC references is not supported, so the map lacks those.
        Dictionary<uint, uint>? axisMap = null;
        if (plan.UserAxesLocation.Count != 0)
        {
            axisMap = [];
            foreach ((uint oldAxis, uint newAxis) in plan.AxesIndexMap)
                if (!plan.UserAxesLocation.ContainsKey(plan.AxesOldIndexTagMap[oldAxis])) axisMap[oldAxis] = newAxis;
        }
        IncBimap conditionMap = new(), axisIndicesMap = new();
        conditionMap.AddSet(conditionIndices);
        axisIndicesMap.AddSet(axisIndicesSet);
        Dictionary<uint, uint> varidxMap = [];
        if (!CreateSubsetPlan(t, varStore, varIndices, out IncBimap[] varInnerMaps, varidxMap)) return Fail();

        // compile_records
        List<byte[]> outRecords = new(oldIndices.Count);
        bool retainGids = (plan.Flags & SubsetFlags.RetainGids) != 0;
        bool unchanged = true;
        foreach (uint i in conditionIndices) unchanged &= conditionMap[i] == i;
        foreach (uint i in axisIndicesSet) unchanged &= axisIndicesMap[i] == i;
        foreach (uint i in varIndices) unchanged &= varidxMap.TryGetValue(i, out uint v) && v == i;
        if (retainGids && unchanged)
        {
            // The records reference the same indices, so retain them byte for byte.
            foreach (uint oldIndex in oldIndices) outRecords.Add(Cff2.IndexItem(t, records, oldIndex).ToArray());
        }
        else
        {
            List<byte> data = [];
            foreach (uint oldIndex in oldIndices)
            {
                data.Clear();
                ReadOnlySpan<byte> record = Cff2.IndexItem(t, records, oldIndex);
                while (!record.IsEmpty)
                {
                    if (!Decompile(t, record, out Component component, ref c.BudgetRemaining) ||
                        !CompileComponent(data, record, component, retainGids, plan, conditionMap, axisIndicesMap, varidxMap))
                        return Fail();
                    record = record[component.Size..];
                }
                outRecords.Add([.. data]);
            }
        }

        int outp = s.AllocateSize(24);
        if (outp < 0) return false;
        t.AsSpan(0, 4).CopyTo(s.Span(outp, 4));

        // select_axis_indices
        List<byte[]> selectedAxisIndices = new(axisIndicesMap.Population);
        long axisSourceSize = axisIndices != 0 ? IndexSize(t, axisIndices) : 4;
        for (uint i = 0; i < axisIndicesMap.Population; i++)
        {
            ReadOnlySpan<byte> bytes = Cff2.IndexItem(t, axisIndices, axisIndicesMap.Backward(i));
            if (bytes.Length > axisSourceSize) return Fail();
            axisSourceSize -= bytes.Length;
            if (axisMap is not null)
            {
                if (!Varc.CountTupleValues(bytes, out int n)) return Fail();
                int[] indices = new int[n];
                int p = 0;
                if (!Varc.DecompileTupleValues(bytes, ref p, indices.AsSpan()) || p != bytes.Length) return Fail();
                for (int k = 0; k < n; k++)
                {
                    if (!axisMap.TryGetValue((uint)indices[k], out uint mapped)) return Fail();
                    indices[k] = (int)mapped;
                }
                List<byte> compiled = [];
                TupleValues.Compile(indices, compiled);
                selectedAxisIndices.Add([.. compiled]);
            }
            else
            {
                selectedAxisIndices.Add(bytes.ToArray());
            }
        }

        long budget = c.BudgetRemaining;
        bool ok = LayoutSubset.SerializeSerialize(s, outp + 4, 4, () => LayoutSubset.CoverageSerialize(s, newGids));
        if (ok && conditionMap.Population != 0)
            ok = LayoutSubset.SerializeSerialize(s, outp + 12, 4,
                () => SerializeConditionList(s, t, conditionList, conditionMap, varidxMap, axisMap, ref budget));
        if (ok && axisIndicesMap.Population != 0)
            ok = LayoutSubset.SerializeSerialize(s, outp + 16, 4, () => CffDictIndex(s, selectedAxisIndices));
        if (ok && varIndices.Population != 0)
            ok = LayoutSubset.SerializeSerialize(s, outp + 8, 4, () => SerializeMultiVarStore(s, t, varStore, varInnerMaps, axisMap, ref budget));
        if (ok) ok = LayoutSubset.SerializeSerialize(s, outp + 20, 4, () => CffDictIndex(s, outRecords));
        c.BudgetRemaining = budget;
        return ok;
    }

    /// <summary><c>varc_subset_plan_t::compile_component</c>: the component with its gid and indices remapped.</summary>
    private static bool CompileComponent(List<byte> o, ReadOnlySpan<byte> record, in Component component, bool retainGids, SubsetPlan plan,
        IncBimap conditionMap, IncBimap axisIndicesMap, Dictionary<uint, uint> varidxMap)
    {
        uint newGid = component.Gid;
        if ((!retainGids && !plan.NewGidForOldGid(component.Gid, out newGid)) || newGid > 0xFFFFFF) return false;
        uint flags = component.Flags;
        int gidSize = component.GidSize;
        if (newGid > 0xFFFF)
        {
            flags |= GidIs24Bit;
            gidSize = 3;
        }
        AppendVarint(o, flags);
        if (gidSize == 2)
        {
            o.Add((byte)(newGid >> 8));
            o.Add((byte)newGid);
        }
        else
        {
            o.Add((byte)(newGid >> 16));
            o.Add((byte)(newGid >> 8));
            o.Add((byte)newGid);
        }
        int cursor = component.GidOffset + component.GidSize;
        if ((flags & HaveCondition) != 0)
        {
            if (!conditionMap.Has(component.ConditionIndex) || !AppendBytes(o, record, component.Size, cursor, component.ConditionOffset))
                return false;
            AppendVarint(o, conditionMap[component.ConditionIndex]);
            cursor = component.ConditionOffset + component.ConditionSize;
        }
        if ((flags & HaveAxes) != 0)
        {
            if (!axisIndicesMap.Has(component.AxisIndicesIndex) || !AppendBytes(o, record, component.Size, cursor, component.AxisIndicesOffset))
                return false;
            AppendVarint(o, axisIndicesMap[component.AxisIndicesIndex]);
            cursor = component.AxisIndicesOffset + component.AxisIndicesSize;
        }
        if ((flags & AxisValuesHaveVariation) != 0)
        {
            uint varIdx = component.AxisValuesVarIdx;
            uint mapped = varIdx;
            if ((varIdx != NoVariation && !varidxMap.TryGetValue(varIdx, out mapped)) ||
                !AppendBytes(o, record, component.Size, cursor, component.AxisValuesVarOffset))
                return false;
            AppendVarint(o, mapped);
            cursor = component.AxisValuesVarOffset + component.AxisValuesVarSize;
        }
        if ((flags & TransformHasVariation) != 0)
        {
            uint varIdx = component.TransformVarIdx;
            uint mapped = varIdx;
            if ((varIdx != NoVariation && !varidxMap.TryGetValue(varIdx, out mapped)) ||
                !AppendBytes(o, record, component.Size, cursor, component.TransformVarOffset))
                return false;
            AppendVarint(o, mapped);
            cursor = component.TransformVarOffset + component.TransformVarSize;
        }
        return AppendBytes(o, record, component.Size, cursor, component.Size);
    }
}
