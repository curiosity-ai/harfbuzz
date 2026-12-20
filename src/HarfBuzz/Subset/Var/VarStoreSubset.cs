// Port of the subset/serialize parts of ItemVariationStore, VarData, VarRegionList and DeltaSetIndexMap
// (hb-ot-layout-common.hh) and of hb_inc_bimap_t (hb-bimap.hh).
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Var;

/// <summary><c>hb_inc_bimap_t</c>: maps keys to consecutive values in insertion order.</summary>
internal sealed class IncBimap
{
    private readonly Dictionary<uint, uint> _forward = [];
    private readonly List<uint> _back = [];

    public int Population => _forward.Count;

    public uint NextValue => (uint)_back.Count;

    public uint Add(uint lhs)
    {
        if (_forward.TryGetValue(lhs, out uint rhs)) return rhs;
        rhs = (uint)_back.Count;
        _forward[lhs] = rhs;
        _back.Add(lhs);
        return rhs;
    }

    public uint Skip()
    {
        uint start = (uint)_back.Count;
        _back.Add(0xFFFFFFFF);
        return start;
    }

    public void AddSet(Set set)
    {
        foreach (uint v in set) Add(v);
    }

    public void Clear()
    {
        _forward.Clear();
        _back.Clear();
    }

    /// <summary>Reassigns values so that they follow key order.</summary>
    public void Sort()
    {
        int count = Population;
        uint[] work = new uint[count];
        for (int i = 0; i < count; i++) work[i] = _back[i];
        Array.Sort(work, (a, b) => (int)a - (int)b);
        Clear();
        foreach (uint v in work) Add(v);
    }

    public bool Has(uint lhs) => _forward.ContainsKey(lhs);

    public uint this[uint lhs] => _forward.TryGetValue(lhs, out uint v) ? v : 0xFFFFFFFF;

    public uint Backward(uint rhs) => rhs < (uint)_back.Count ? _back[(int)rhs] : 0xFFFFFFFF;

    public IEnumerable<uint> Keys => _forward.Keys;
}

/// <summary>Reads of ItemVariationStore / VarData / VarRegionList over a table at absolute offsets.</summary>
internal static class VarStoreReader
{
    public static int Regions(ReadOnlySpan<byte> t, int ivs) => ivs == 0 || R.U32(t, ivs + 2) == 0 ? 0 : ivs + (int)R.U32(t, ivs + 2);

    public static int DataSetCount(ReadOnlySpan<byte> t, int ivs) => ivs == 0 ? 0 : R.U16(t, ivs + 6);

    public static int DataSet(ReadOnlySpan<byte> t, int ivs, int i)
    {
        if (ivs == 0 || i >= DataSetCount(t, ivs)) return 0;
        uint o = R.U32(t, ivs + 8 + (i * 4));
        return o == 0 ? 0 : ivs + (int)o;
    }

    public static int RegionCount(ReadOnlySpan<byte> t, int regions) => regions == 0 ? 0 : R.U16(t, regions + 2);

    public static int RegionAxisCount(ReadOnlySpan<byte> t, int regions) => regions == 0 ? 0 : R.U16(t, regions);

    public static int ItemCount(ReadOnlySpan<byte> t, int vd) => vd == 0 ? 0 : R.U16(t, vd);

    public static int WordCount(ReadOnlySpan<byte> t, int vd) => vd == 0 ? 0 : R.U16(t, vd + 2) & 0x7FFF;

    public static bool LongWords(ReadOnlySpan<byte> t, int vd) => vd != 0 && (R.U16(t, vd + 2) & 0x8000) != 0;

    public static int RegionIndexCount(ReadOnlySpan<byte> t, int vd) => vd == 0 ? 0 : R.U16(t, vd + 4);

    public static uint RegionIndex(ReadOnlySpan<byte> t, int vd, int i) => R.U16(t, vd + 6 + (i * 2));

    public static int RowSize(ReadOnlySpan<byte> t, int vd) => (WordCount(t, vd) + RegionIndexCount(t, vd)) * (LongWords(t, vd) ? 2 : 1);

    public static int DeltaBytes(ReadOnlySpan<byte> t, int vd) => vd + 6 + (RegionIndexCount(t, vd) * 2);

    /// <summary><c>VarData::get_item_delta_fast</c>.</summary>
    public static int GetItemDeltaFast(ReadOnlySpan<byte> t, int vd, uint item, int region, int deltaBytes, int rowSize)
    {
        if (item >= (uint)ItemCount(t, vd) || region >= RegionIndexCount(t, vd)) return 0;
        int p = deltaBytes + ((int)item * rowSize);
        int wordCount = WordCount(t, vd);
        if (LongWords(t, vd))
        {
            if (region < wordCount) return R.I32(t, p + (4 * region));
            return R.I16(t, p + (4 * wordCount) + (2 * (region - wordCount)));
        }
        if (region < wordCount) return R.I16(t, p + (2 * region));
        return (sbyte)R.U8(t, p + (2 * wordCount) + (region - wordCount));
    }

    /// <summary><c>DeltaSetIndexMap::map</c>.</summary>
    public static uint IndexMapMap(ReadOnlySpan<byte> t, int map, uint v)
    {
        if (map == 0) return v;
        int format = R.U8(t, map);
        if (format > 1) return v;
        int entryFormat = R.U8(t, map + 1);
        uint mapCount = format == 0 ? R.U16(t, map + 2) : R.U32(t, map + 2);
        if (mapCount == 0) return v;
        int data = map + (format == 0 ? 4 : 6);
        if (v >= mapCount) v = mapCount - 1;
        int w = ((entryFormat >> 4) & 3) + 1;
        uint u = 0;
        int p = data + (w * (int)v);
        for (int i = 0; i < w; i++) u = (u << 8) + R.U8(t, p + i);
        int n = (entryFormat & 0xF) + 1;
        uint outer = u >> n;
        uint inner = u & ((1u << n) - 1);
        return (outer << 16) | inner;
    }

    public static uint IndexMapCount(ReadOnlySpan<byte> t, int map)
    {
        if (map == 0) return 0;
        return R.U8(t, map) switch
        {
            0 => R.U16(t, map + 2),
            1 => R.U32(t, map + 2),
            _ => 0,
        };
    }
}

internal static class VarStoreSubset
{
    /// <summary><c>VarData::collect_region_refs</c>.</summary>
    private static void CollectRegionRefs(ReadOnlySpan<byte> t, int vd, Set regionIndices, IncBimap innerMap)
    {
        int deltaBytes = VarStoreReader.DeltaBytes(t, vd), rowSize = VarStoreReader.RowSize(t, vd);
        int n = VarStoreReader.RegionIndexCount(t, vd);
        for (int r = 0; r < n; r++)
        {
            uint region = VarStoreReader.RegionIndex(t, vd, r);
            if (regionIndices.Has(region)) continue;
            foreach (uint old in innerMap.Keys)
            {
                if (VarStoreReader.GetItemDeltaFast(t, vd, old, r, deltaBytes, rowSize) != 0)
                {
                    regionIndices.Add(region);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// <c>ItemVariationStore::serialize (src, inner_maps)</c> into the current object; false on failure.
    /// </summary>
    public static bool Serialize(Serializer s, byte[] t, int src, IReadOnlyList<IncBimap> innerMaps, Set? culledRegions)
    {
        int outp = s.AllocateSize(8);
        if (outp < 0) return false;
        int setCount = 0;
        foreach (IncBimap m in innerMaps)
            if (m.Population != 0) setCount++;
        s.PutU16(outp, 1);

        int srcRegions = VarStoreReader.Regions(t, src);
        Set regionIndices = new();
        for (int i = 0; i < innerMaps.Count; i++)
            CollectRegionRefs(t, VarStoreReader.DataSet(t, src, i), regionIndices, innerMaps[i]);
        regionIndices.RemoveRange((uint)VarStoreReader.RegionCount(t, srcRegions), 0xFFFFFFFE);
        if (culledRegions is not null) regionIndices.Subtract(culledRegions);

        IncBimap regionMap = new();
        foreach (uint r in regionIndices) regionMap.Add(r);

        s.Push();
        if (!RegionListSerialize(s, t, srcRegions, regionMap))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(outp + 2, 4, s.PopPack());

        s.PutU16(outp + 6, (uint)setCount);
        if (!s.ExtendSize(outp, 8 + (setCount * 4))) return false;
        int setIndex = 0;
        for (int i = 0; i < innerMaps.Count; i++)
        {
            if (innerMaps[i].Population == 0) continue;
            int ofs = outp + 8 + (setIndex++ * 4);
            s.Push();
            if (!VarDataSerialize(s, t, VarStoreReader.DataSet(t, src, i), innerMaps[i], regionMap, culledRegions))
            {
                s.PopDiscard();
                return false;
            }
            s.AddLink(ofs, 4, s.PopPack());
        }
        return !s.InError;
    }

    /// <summary><c>VarRegionList::serialize (src, region_map)</c>.</summary>
    private static bool RegionListSerialize(Serializer s, byte[] t, int src, IncBimap regionMap)
    {
        int count = regionMap.Population;
        if (count > 0x7FFF)
        {
            s.Err(SerializeError.IntOverflow);
            return false;
        }
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        int axisCount = VarStoreReader.RegionAxisCount(t, src);
        s.PutU16(outp, (uint)axisCount);
        s.PutU16(outp + 2, (uint)count);
        int rowBytes = axisCount * 6;
        if (!s.ExtendSize(outp, 4 + ((long)rowBytes * count))) return false;
        int srcCount = VarStoreReader.RegionCount(t, src);
        for (int r = 0; r < count; r++)
        {
            uint backward = regionMap.Backward((uint)r);
            if (backward >= (uint)srcCount) return false;
            t.AsSpan(src + 4 + ((int)backward * rowBytes), rowBytes).CopyTo(s.Span(outp + 4 + (r * rowBytes), rowBytes));
        }
        return true;
    }

    /// <summary><c>VarData::serialize (src, inner_map, region_map, culled_regions)</c>.</summary>
    private static bool VarDataSerialize(Serializer s, byte[] t, int src, IncBimap innerMap, IncBimap regionMap, Set? culledRegions)
    {
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        uint itemCount = innerMap.NextValue;
        s.PutU16(outp, itemCount);

        int riCount = VarStoreReader.RegionIndexCount(t, src);
        byte[] deltaSz = new byte[riCount]; // 0 zero, 1 non-word, 2 word
        int[] riMap = new int[riCount];
        int newWordCount = 0;
        int srcDeltaBytes = VarStoreReader.DeltaBytes(t, src), srcRowSize = VarStoreReader.RowSize(t, src);
        int srcWordCount = VarStoreReader.WordCount(t, src);
        bool srcLongWords = VarStoreReader.LongWords(t, src);

        bool hasLong = false;
        if (srcLongWords)
        {
            for (int r = 0; r < srcWordCount; r++)
            {
                foreach (uint old in innerMap.Keys)
                {
                    int delta = VarStoreReader.GetItemDeltaFast(t, src, old, r, srcDeltaBytes, srcRowSize);
                    if (delta is < -32768 or > 32767)
                    {
                        hasLong = true;
                        break;
                    }
                }
            }
        }

        int minThreshold = hasLong ? -32768 : -128, maxThreshold = hasLong ? 32767 : 127;
        for (int r = 0; r < riCount; r++)
        {
            bool shortCircuit = srcLongWords == hasLong && srcWordCount <= r;
            deltaSz[r] = 0;
            if (culledRegions is not null && culledRegions.Has(VarStoreReader.RegionIndex(t, src, r))) continue;
            foreach (uint old in innerMap.Keys)
            {
                int delta = VarStoreReader.GetItemDeltaFast(t, src, old, r, srcDeltaBytes, srcRowSize);
                if (delta < minThreshold || maxThreshold < delta)
                {
                    deltaSz[r] = 2;
                    newWordCount++;
                    break;
                }
                if (delta != 0)
                {
                    deltaSz[r] = 1;
                    if (shortCircuit) break;
                }
            }
        }

        int wordIndex = 0, nonWordIndex = newWordCount, newRiCount = 0;
        for (int r = 0; r < riCount; r++)
        {
            if (deltaSz[r] == 0) continue;
            int newR = deltaSz[r] == 2 ? wordIndex++ : nonWordIndex++;
            riMap[newR] = r;
            newRiCount++;
        }

        s.PutU16(outp + 2, (uint)newWordCount | (hasLong ? 0x8000u : 0));
        s.PutU16(outp + 4, (uint)newRiCount);
        int rowSize = (newWordCount + newRiCount) * (hasLong ? 2 : 1);
        if (!s.ExtendSize(outp, 6 + (newRiCount * 2) + ((long)rowSize * itemCount))) return false;
        for (int r = 0; r < newRiCount; r++)
            s.PutU16(outp + 6 + (r * 2), regionMap[VarStoreReader.RegionIndex(t, src, riMap[r])]);

        int deltaBytes = outp + 6 + (newRiCount * 2);
        for (uint i = 0; i < itemCount; i++)
        {
            uint old = innerMap.Backward(i);
            int row = deltaBytes + ((int)i * rowSize);
            for (int r = 0; r < newRiCount; r++)
            {
                int delta = VarStoreReader.GetItemDeltaFast(t, src, old, riMap[r], srcDeltaBytes, srcRowSize);
                // set_item_delta_fast
                if (hasLong)
                {
                    if (r < newWordCount) s.PutI32(row + (4 * r), delta);
                    else s.PutI16(row + (4 * newWordCount) + (2 * (r - newWordCount)), delta);
                }
                else
                {
                    if (r < newWordCount) s.PutI16(row + (2 * r), delta);
                    else s.PutU8(row + (2 * newWordCount) + (r - newWordCount), (uint)(delta & 0xFF));
                }
            }
        }
        return true;
    }
}

/// <summary><c>index_map_subset_plan_t</c>.</summary>
internal sealed class IndexMapSubsetPlan
{
    public uint MapCount;
    private uint _fullMapCount;
    private bool _canDropToImplicit;
    private uint[] _maxInners = [];
    private uint _outerBitCount, _innerBitCount;
    public uint[] OutputMap = [];

    private static int BitStorage(uint v) => v == 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount(v);

    public void Init(ReadOnlySpan<byte> t, int indexMap, IncBimap outerMap, Set[] innerSets, SubsetPlan plan, bool bypassEmpty = true)
    {
        MapCount = 0;
        List<(uint New, uint Old)> list = plan.NewToOldGidList;
        _fullMapCount = list.Count != 0 ? list[^1].New + 1 : 0;
        _canDropToImplicit = !bypassEmpty && indexMap == 0;
        _maxInners = [];
        OutputMap = [];
        if (bypassEmpty && (indexMap == 0 || VarStoreReader.IndexMapCount(t, indexMap) == 0)) return;

        uint lastVal = 0xFFFFFFFF, lastGid = 0xFFFFFFFF;
        _maxInners = new uint[innerSets.Length];
        if (indexMap == 0)
        {
            MapCount = list[^1].New + 1;
        }
        else
        {
            for (int j = list.Count; j > 0; j--)
            {
                (uint gid, uint oldGid) = list[j - 1];
                uint v = VarStoreReader.IndexMapMap(t, indexMap, oldGid);
                if (lastGid == 0xFFFFFFFF)
                {
                    lastVal = v;
                    lastGid = gid;
                    continue;
                }
                if (v != lastVal) break;
                lastGid = gid;
            }
            if (lastGid == 0xFFFFFFFF) return;
            MapCount = lastGid + 1;
        }

        foreach ((uint gid, uint oldGid) in list)
        {
            if (gid >= MapCount) break;
            uint v = indexMap != 0 ? VarStoreReader.IndexMapMap(t, indexMap, oldGid) : oldGid;
            uint outer = v >> 16, inner = v & 0xFFFF;
            outerMap.Add(outer);
            if (outer < _maxInners.Length && inner > _maxInners[outer]) _maxInners[outer] = inner;
            if (outer >= innerSets.Length) return;
            innerSets[outer].Add(inner);
        }
    }

    public bool Remap(ReadOnlySpan<byte> t, int inputMap, IncBimap outerMap, IncBimap[] innerMaps, SubsetPlan plan)
    {
        _outerBitCount = 1;
        _innerBitCount = 1;
        for (int i = 0; i < _maxInners.Length; i++)
        {
            if (innerMaps[i].Population == 0) continue;
            uint bitCount = _maxInners[i] == 0 ? 1u : (uint)BitStorage(innerMaps[i][_maxInners[i]]);
            if (bitCount > _innerBitCount) _innerBitCount = bitCount;
        }
        OutputMap = new uint[MapCount];
        foreach ((uint newGid, uint oldGid) in plan.NewToOldGidList)
        {
            if (newGid >= MapCount) break;
            uint v = inputMap != 0 ? VarStoreReader.IndexMapMap(t, inputMap, oldGid) : oldGid;
            uint outer = v >> 16;
            uint newOuter = outerMap[outer];
            uint bitCount = newOuter == 0 ? 1u : (uint)BitStorage(newOuter);
            _outerBitCount = Math.Max(bitCount, _outerBitCount);
            uint inner = outer < innerMaps.Length ? innerMaps[outer][v & 0xFFFF] : 0xFFFFFFFF;
            OutputMap[newGid] = (newOuter << 16) | inner;
        }
        return true;
    }

    public bool RemapAfterInstantiation(SubsetPlan plan, Dictionary<uint, uint> varidxMap)
    {
        _outerBitCount = 1;
        _innerBitCount = 1;
        foreach ((uint newGid, _) in plan.NewToOldGidList)
        {
            if (newGid >= MapCount) break;
            uint v = OutputMap[newGid];
            if (!varidxMap.TryGetValue(v, out uint nv)) return false;
            OutputMap[newGid] = nv;
            uint outer = nv >> 16;
            _outerBitCount = Math.Max(outer == 0 ? 1u : (uint)BitStorage(outer), _outerBitCount);
            uint inner = nv & 0xFFFF;
            _innerBitCount = Math.Max(inner == 0 ? 1u : (uint)BitStorage(inner), _innerBitCount);
        }
        return true;
    }

    public uint InnerBitCount => _innerBitCount;

    public uint Width => (_outerBitCount + _innerBitCount + 7) / 8;

    public bool IsIdentity
    {
        get
        {
            if (OutputMap.Length == 0) return true;
            if (!_canDropToImplicit || MapCount != _fullMapCount) return false;
            for (uint i = 0; i < MapCount; i++)
                if (OutputMap[i] != i) return false;
            return true;
        }
    }

    /// <summary><c>DeltaSetIndexMap::serialize (plan)</c> into the current object.</summary>
    public bool Serialize(Serializer s) => SerializeMap(s, OutputMap, Width, InnerBitCount);

    public static bool SerializeMap(Serializer s, uint[] OutputMap, uint width, uint innerBitCount)
    {
        int length = OutputMap.Length;
        bool format1 = length > 0xFFFF;
        if (length != 0 && (((innerBitCount - 1) & ~0xFu) != 0 || ((width - 1) & ~0x3u) != 0)) return false;
        int hdr = format1 ? 6 : 4;
        int outp = s.AllocateSize(hdr);
        if (outp < 0) return false;
        s.PutU8(outp, format1 ? 1u : 0u);
        s.PutU8(outp + 1, ((width - 1) << 4) | (innerBitCount - 1));
        if (format1) s.PutU32(outp + 2, (uint)length);
        else s.PutU16(outp + 2, (uint)length);
        int p = s.AllocateSize((long)width * length);
        if (p < 0) return false;
        for (int i = 0; i < length; i++)
        {
            uint v = OutputMap[i];
            if (v != 0)
            {
                uint outer = v >> 16, inner = v & 0xFFFF;
                uint u = (outer << (int)innerBitCount) | inner;
                for (int w = (int)width; w > 0;)
                {
                    s.PutU8(p + --w, u & 0xFF);
                    u >>= 8;
                }
            }
            p += (int)width;
        }
        return true;
    }
}

/// <summary><c>hvarvvar_subset_plan_t</c> and <c>HVARVVAR::_subset</c>.</summary>
internal static class HvarSubset
{
    public static bool SubsetHvar(SubsetContext c) => Subset(c, false);

    public static bool SubsetVvar(SubsetContext c) => Subset(c, true);

    private static bool Subset(SubsetContext c, bool vvar)
    {
        SubsetPlan plan = c.Plan;
        byte[] t = c.SourceArray;
        if (t.Length < (vvar ? 24 : 20) || R.U16(t, 0) != 1) return false;
        if (plan.AllAxesPinned) return false;

        static int Off(byte[] t, int at) => (int)Math.Min(R.U32(t, at), int.MaxValue);
        int varStore = Off(t, 4);
        int[] maps = vvar ? [Off(t, 8), Off(t, 12), Off(t, 16), Off(t, 20)] : [Off(t, 8), Off(t, 12), Off(t, 16)];

        // hvarvvar_subset_plan_t::init
        int subTableCount = VarStoreReader.DataSetCount(t, varStore);
        IndexMapSubsetPlan[] imPlans = new IndexMapSubsetPlan[maps.Length];
        for (int i = 0; i < imPlans.Length; i++) imPlans[i] = new IndexMapSubsetPlan();
        Set[] innerSets = new Set[subTableCount];
        for (int i = 0; i < subTableCount; i++) innerSets[i] = new Set();
        Set advSet = new();
        IncBimap[] innerMaps = new IncBimap[subTableCount];
        for (int i = 0; i < subTableCount; i++) innerMaps[i] = new IncBimap();
        IncBimap outerMap = new();

        if (subTableCount != 0)
        {
            bool retainAdvMap = false;
            imPlans[0].Init(t, maps[0], outerMap, innerSets, plan, false);
            if (maps[0] == 0)
            {
                retainAdvMap = (plan.Flags & SubsetFlags.RetainGids) != 0;
                outerMap.Add(0);
                foreach (uint oldGid in plan.Glyphset) innerSets[0].Add(oldGid);
                advSet.Union(innerSets[0]);
            }
            for (int i = 1; i < maps.Length; i++) imPlans[i].Init(t, maps[i], outerMap, innerSets, plan);
            outerMap.Sort();
            if (retainAdvMap)
            {
                foreach ((_, uint oldGid) in plan.NewToOldGidList) innerMaps[0].Add(oldGid);
            }
            else
            {
                innerMaps[0].AddSet(advSet);
                innerSets[0].Subtract(advSet);
                innerMaps[0].AddSet(innerSets[0]);
            }
            for (int i = 1; i < innerMaps.Length; i++) innerMaps[i].AddSet(innerSets[i]);
            for (int i = 0; i < maps.Length; i++)
                if (!imPlans[i].Remap(t, maps[i], outerMap, innerMaps, plan)) return c.Serializer.CheckSuccess(false);
        }

        Serializer s = c.Serializer;
        int outp = s.AllocateSize(vvar ? 24 : 20);
        if (outp < 0) return false;
        s.PutU16(outp, 1);
        s.PutU16(outp + 2, 0);

        if (plan.HasNormalizedCoords)
        {
            ItemVariations itemVars = new();
            if (!itemVars.Instantiate(t, varStore, plan, maps[0] != 0, false, innerMaps)) return false;
            s.Push();
            if (!itemVars.Serialize(s, plan.AxisTags))
            {
                s.PopDiscard();
                return false;
            }
            s.AddLink(outp + 4, 4, s.PopPack());
            if (maps[0] != 0)
            {
                foreach (IndexMapSubsetPlan p in imPlans)
                    if (!p.RemapAfterInstantiation(plan, itemVars.VaridxMap)) return false;
            }
            return SerializeIndexMaps(s, outp, imPlans, vvar);
        }

        // avar2 partial instancing: cull unreachable regions.
        s.Push();
        if (!VarStoreSubset.Serialize(s, t, varStore, innerMaps, Avar2Culling.CollectDeadRegions(plan, t, varStore)))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(outp + 4, 4, s.PopPack());
        return SerializeIndexMaps(s, outp, imPlans, vvar);
    }

    private static bool SerializeIndexMaps(Serializer s, int outp, IndexMapSubsetPlan[] imPlans, bool vvar)
    {
        for (int i = 0; i < 3; i++)
        {
            if (imPlans[i].IsIdentity) continue;
            if (!SerializeMap(s, outp + 8 + (i * 4), imPlans[i])) return false;
        }
        if (vvar && imPlans[3].MapCount != 0)
            if (!SerializeMap(s, outp + 20, imPlans[3])) return false;
        return true;
    }

    private static bool SerializeMap(Serializer s, int ofs, IndexMapSubsetPlan p)
    {
        s.Push();
        if (!p.Serialize(s))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(ofs, 4, s.PopPack());
        return true;
    }
}

/// <summary><c>MVAR::subset</c> (only reached when instancing).</summary>
internal static class MvarSubset
{
    public static bool Subset(SubsetContext c)
    {
        SubsetPlan plan = c.Plan;
        byte[] t = c.SourceArray;
        if (t.Length == 0 || !HarfBuzz.OT.Var.Mvar.Sanitize(t)) return false;
        if (plan.AllAxesPinned) return false;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(12);
        if (outp < 0) return false;
        t.AsSpan(0, 6).CopyTo(s.Span(outp, 6));
        int recSize = R.U16(t, 6), recCount = R.U16(t, 8);
        s.PutU16(outp + 6, 8);
        s.PutU16(outp + 8, (uint)recCount);

        ItemVariations itemVars = new();
        int varStore = R.U16(t, 10);
        if (!itemVars.Instantiate(t, varStore, plan)) return false;
        s.Push();
        if (!itemVars.Serialize(s, plan.AxisTags))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(outp + 10, 2, s.PopPack());

        for (int i = 0; i < recCount; i++)
        {
            int rec = 12 + (i * recSize);
            int o = s.AllocateSize(8);
            if (o < 0) return false;
            t.AsSpan(rec, 4).CopyTo(s.Span(o, 4));
            uint varIdx = R.U32(t, rec + 4);
            s.PutU32(o + 4, itemVars.VaridxMap.TryGetValue(varIdx, out uint n) ? n : 0xFFFFFFFF);
        }
        return true;
    }
}
