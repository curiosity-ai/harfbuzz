// Port of hb-ot-var-fvar-table.hh, hb-ot-var-avar-table.hh, hb-ot-var-hvar-table.hh,
// hb-ot-var-mvar-table.hh and the ItemVariationStore / DeltaSetIndexMap of hb-ot-layout-common.hh.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Var;

/// <summary>ItemVariationStore (and VarRegionList) reads over a table span.</summary>
internal static class ItemVariationStore
{
    public static float GetDelta(ReadOnlySpan<byte> t, int store, uint varIdx, ReadOnlySpan<int> coords) =>
        GetDelta<float>(t, store, varIdx >> 16, varIdx & 0xFFFF, coords);

    public static float GetDelta(ReadOnlySpan<byte> t, int store, uint outer, uint inner, ReadOnlySpan<int> coords) =>
        GetDelta<float>(t, store, outer, inner, coords);

    /// <summary><c>get_delta&lt;double&gt;</c>: float region scalars, accumulated in double (condition values).</summary>
    public static double GetDeltaDouble(ReadOnlySpan<byte> t, int store, uint varIdx, ReadOnlySpan<int> coords) =>
        GetDelta<double>(t, store, varIdx >> 16, varIdx & 0xFFFF, coords);

    /// <summary><c>get_delta (outer, inner, coords, cache)</c> with a region scalar cache (<see cref="CreateScalarCache"/>).</summary>
    public static float GetDelta(ReadOnlySpan<byte> t, int store, uint outer, uint inner, ReadOnlySpan<int> coords, float[]? scalars) =>
        GetDelta<float>(t, store, outer, inner, coords, scalars);

    /// <summary>
    /// <c>hb_scalar_cache_t</c> for the store's region list: one scalar per region, NaN until computed. The scalars
    /// depend only on the coordinates, so a cache is valid for one set of coordinates.
    /// </summary>
    public static float[] CreateScalarCache(ReadOnlySpan<byte> t, int store)
    {
        int count = store <= 0 || R.U16(t, store) != 1 ? 0 : VarStoreReader.RegionCount(t, VarStoreReader.Regions(t, store));
        var cache = new float[count];
        cache.AsSpan().Fill(float.NaN);
        return cache;
    }

    /// <summary><c>ItemVariationStore::get_delta&lt;Float&gt;</c>.</summary>
    public static T GetDelta<T>(ReadOnlySpan<byte> t, int store, uint outer, uint inner, ReadOnlySpan<int> coords, float[]? scalars = null)
        where T : System.Numerics.IFloatingPointIeee754<T>
    {
        if (store <= 0 || R.U16(t, store) != 1)
        {
            return T.Zero;
        }
        int regionList = (int)R.U32(t, store + 2);
        int dataCount = R.U16(t, store + 6);
        if (outer >= dataCount)
        {
            return T.Zero;
        }
        int data = (int)R.U32(t, store + 8 + ((int)outer * 4));
        if (data == 0)
        {
            return T.Zero;
        }
        data += store;
        int itemCount = R.U16(t, data);
        int wordDeltaCount = R.U16(t, data + 2);
        int regionIndexCount = R.U16(t, data + 4);
        if (inner >= itemCount || regionIndexCount == 0)
        {
            return T.Zero;
        }
        bool isLong = (wordDeltaCount & 0x8000) != 0;
        int wordCount = wordDeltaCount & 0x7FFF;
        int rowSize = (wordCount + regionIndexCount) * (isLong ? 2 : 1);
        int deltas = data + 6 + (regionIndexCount * 2);
        int row = deltas + ((int)inner * rowSize);
        int scount = isLong ? regionIndexCount : wordCount;
        int lcount = isLong ? wordCount : 0;
        int rl = regionList > 0 ? store + regionList : 0;
        T delta = T.Zero;
        int p = row;
        int i = 0;
        for (; i < lcount; i++, p += 4)
        {
            float s = EvaluateRegion(t, rl, R.U16(t, data + 6 + (i * 2)), coords, scalars);
            if (s != 0)
            {
                delta += T.CreateTruncating(s) * T.CreateTruncating(R.I32(t, p));
            }
        }
        for (; i < scount; i++, p += 2)
        {
            float s = EvaluateRegion(t, rl, R.U16(t, data + 6 + (i * 2)), coords, scalars);
            if (s != 0)
            {
                delta += T.CreateTruncating(s) * T.CreateTruncating(R.I16(t, p));
            }
        }
        for (; i < regionIndexCount; i++, p++)
        {
            float s = EvaluateRegion(t, rl, R.U16(t, data + 6 + (i * 2)), coords, scalars);
            if (s != 0)
            {
                delta += T.CreateTruncating(s) * T.CreateTruncating(R.I8(t, p));
            }
        }
        return delta;
    }

    private static float EvaluateRegion(ReadOnlySpan<byte> t, int regionList, int regionIndex, ReadOnlySpan<int> coords, float[]? scalars)
    {
        if (scalars is null || (uint)regionIndex >= (uint)scalars.Length)
        {
            return EvaluateRegion(t, regionList, regionIndex, coords);
        }
        float v = scalars[regionIndex];
        if (float.IsNaN(v))
        {
            v = EvaluateRegion(t, regionList, regionIndex, coords);
            scalars[regionIndex] = v;
        }
        return v;
    }

    internal static float EvaluateRegion(ReadOnlySpan<byte> t, int regionList, int regionIndex, ReadOnlySpan<int> coords)
    {
        if (regionList <= 0)
        {
            return 0;
        }
        int axisCount = R.U16(t, regionList);
        int regionCount = R.U16(t, regionList + 2);
        if (regionIndex >= regionCount)
        {
            return 0;
        }
        int axes = regionList + 4 + (regionIndex * axisCount * 6);
        float v = 1;
        for (int a = 0; a < axisCount; a++)
        {
            int coord = a < coords.Length ? coords[a] : 0;
            float f = EvaluateAxis(R.I16(t, axes + (a * 6)), R.I16(t, axes + (a * 6) + 2), R.I16(t, axes + (a * 6) + 4), coord);
            if (f == 0)
            {
                return 0;
            }
            v *= f;
        }
        return v;
    }

    internal static float EvaluateAxis(int start, int peak, int end, int coord)
    {
        if (peak == 0 || coord == peak)
        {
            return 1;
        }
        if (coord == 0)
        {
            return 0;
        }
        if (start > peak || peak > end)
        {
            return 1;
        }
        if (start < 0 && end > 0)
        {
            return 1;
        }
        if (coord <= start || end <= coord)
        {
            return 0;
        }
        return coord < peak ? (float)(coord - start) / (peak - start) : (float)(end - coord) / (end - peak);
    }
}

/// <summary>DeltaSetIndexMap formats 0 and 1.</summary>
/// <summary>
/// Structural reads of an ItemVariationStore and its VarData (counts, region indices, rows; <c>VarData::get_item_delta_fast</c>),
/// for the instancer and the subsetter. <see cref="ItemVariationStore.GetDelta{T}"/> reads the same layout inline.
/// </summary>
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
}

internal static class DeltaSetIndexMap
{
    /// <summary><c>DeltaSetIndexMap::sanitize</c>.</summary>
    public static bool Sanitize(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 1))
        {
            return false;
        }
        int width = ((c.U8(p + 1) >> 4) & 3) + 1;
        return c.U8(p) switch
        {
            0 => c.CheckStruct(p, 4) && c.CheckRange(p + 4, c.U16(p + 2), width),
            1 => c.CheckStruct(p, 6) && c.CheckRange(p + 6, c.U32(p + 2), width),
            _ => true,
        };
    }

    /// <summary><c>DeltaSetIndexMap::get_map_count</c>.</summary>
    public static uint GetMapCount(ReadOnlySpan<byte> t, int map) => map <= 0
        ? 0
        : R.U8(t, map) switch
        {
            0 => R.U16(t, map + 2),
            1 => R.U32(t, map + 2),
            _ => 0,
        };

    /// <summary><c>DeltaSetIndexMap::map</c>.</summary>
    public static uint Map(ReadOnlySpan<byte> t, int map, uint v)
    {
        if (map <= 0)
        {
            return v;
        }
        int format = R.U8(t, map);
        int entryFormat = R.U8(t, map + 1);
        uint count;
        int data;
        switch (format)
        {
            case 0:
                count = R.U16(t, map + 2);
                data = map + 4;
                break;
            case 1:
                count = R.U32(t, map + 2);
                data = map + 6;
                break;
            default:
                return v;
        }
        if (count == 0)
        {
            return v;
        }
        if (v >= count)
        {
            v = count - 1;
        }
        int width = ((entryFormat >> 4) & 3) + 1;
        int innerBits = (entryFormat & 0xF) + 1;
        uint u = 0;
        int p = data + (width * (int)v);
        for (int w = 0; w < width; w++)
        {
            u = (u << 8) + R.U8(t, p + w);
        }
        uint outer = u >> innerBits;
        uint inner = u & ((1u << innerBits) - 1);
        return (outer << 16) | inner;
    }
}

/// <summary>fvar axes and named instances.</summary>
internal readonly ref struct Fvar
{
    private readonly ReadOnlySpan<byte> _t;
    private readonly Face _face;
    private readonly int _axes;
    private readonly int _axisCount;
    private readonly int _axisSize;
    private readonly int _instanceCount;
    private readonly int _instanceSize;

    public Fvar(Face face)
    {
        _face = face;
        _t = face.Table(OtTags.Fvar);
        if (!Sanitize(_t))
        {
            _t = default;
        }
        _axes = R.U16(_t, 4);
        _axisCount = R.U16(_t, 8);
        _axisSize = R.U16(_t, 10);
        _instanceCount = R.U16(_t, 12);
        _instanceSize = R.U16(_t, 14);
        if (_axisSize < 20 || !R.Has(_t, _axes, (long)_axisCount * _axisSize))
        {
            _axisCount = 0;
        }
    }

    /// <summary>
    /// <c>fvar::sanitize</c>: version 1, 20-byte axis records, instance records that hold every axis
    /// coordinate, and both arrays in range (a null axis offset never is).
    /// </summary>
    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 4) || c.U16(0) != 1 || !c.CheckStruct(0, 16))
        {
            return false;
        }
        uint firstAxis = c.U16(4), axisCount = c.U16(8), axisSize = c.U16(10), instanceCount = c.U16(12), instanceSize = c.U16(14);
        return axisSize == 20 && instanceSize >= (axisCount * 4) + 4 && firstAxis != 0 &&
            c.CheckArray(firstAxis, axisCount, 20) && c.CheckRange(firstAxis + (axisCount * 20L), instanceCount, instanceSize);
    }

    public int AxisCount => _axisCount;

    public int InstanceCount => _instanceCount;

    public Tag AxisTag(int a) => new(R.U32(_t, _axes + (a * _axisSize)));

    public void GetAxis(int a, out float min, out float def, out float max) => Coordinates(a, out min, out def, out max);

    private void Coordinates(int a, out float min, out float def, out float max)
    {
        int rec = _axes + (a * _axisSize);
        def = R.I32(_t, rec + 8) / 65536f;
        min = Math.Min(def, R.I32(_t, rec + 4) / 65536f);
        max = Math.Max(def, R.I32(_t, rec + 12) / 65536f);
    }

    public float[] DefaultDesignCoords()
    {
        var d = new float[_axisCount];
        for (int a = 0; a < _axisCount; a++)
        {
            d[a] = R.I32(_t, _axes + (a * _axisSize) + 8) / 65536f;
        }
        return d;
    }

    public bool TryGetNamedInstance(int index, out float[] design)
    {
        design = DefaultDesignCoords();
        return TryGetNamedInstance(index, design);
    }

    /// <summary><c>get_instance_coords</c>: writes the instance's coordinates (as many as fit) over
    /// <paramref name="design"/>.</summary>
    public bool TryGetNamedInstance(int index, Span<float> design)
    {
        int rec = InstanceRecord(index);
        if (rec < 0)
        {
            return false;
        }
        for (int a = 0, n = Math.Min(_axisCount, design.Length); a < n; a++)
        {
            design[a] = R.I32(_t, rec + 4 + (a * 4)) / 65536f;
        }
        return true;
    }

    /// <summary>The offset of instance <paramref name="index"/>'s record (-1 if out of range).</summary>
    private int InstanceRecord(int index) =>
        (uint)index >= (uint)_instanceCount ? -1 : _axes + (_axisCount * _axisSize) + (index * _instanceSize);

    public OtNameId AxisNameId(int a) => (OtNameId)R.U16(_t, _axes + (a * _axisSize) + 18);

    public uint AxisFlags(int a) => R.U16(_t, _axes + (a * _axisSize) + 16);

    public bool HasData => R.U32(_t, 0) != 0;

    public OtNameId InstanceSubfamilyNameId(int index)
    {
        int rec = InstanceRecord(index);
        return rec < 0 ? OtNameId.Invalid : (OtNameId)R.U16(_t, rec);
    }

    public OtNameId InstancePostscriptNameId(int index)
    {
        int rec = InstanceRecord(index);
        if (rec < 0)
        {
            return OtNameId.Invalid;
        }
        return _instanceSize >= (_axisCount * 4) + 6 ? (OtNameId)R.U16(_t, rec + 4 + (_axisCount * 4)) : OtNameId.Invalid;
    }

    /// <summary><c>fvar::find_axis_info</c>'s index (-1 if none).</summary>
    public int FindAxis(Tag tag)
    {
        for (int a = 0; a < _axisCount; a++)
        {
            if (AxisTag(a) == tag)
            {
                return a;
            }
        }
        return -1;
    }

    public float NormalizeAxisValue(int a, float v)
    {
        if ((uint)a >= (uint)_axisCount)
        {
            return 0; // The Null axis record.
        }
        Coordinates(a, out float min, out float def, out float max);
        v = Math.Clamp(v, min, max);
        if (v == def)
        {
            return 0;
        }
        return v < def ? (v - def) / (def - min) : (v - def) / (max - def);
    }

    /// <summary>Port of <c>hb_ot_var_normalize_coords</c> (fvar, then avar v1/v2, then rounding to 2.14).</summary>
    public int[] Normalize(ReadOnlySpan<float> design)
    {
        int n = _axisCount;
        var coords = new int[n];
        for (int a = 0; a < n; a++)
        {
            coords[a] = (int)HbMath.RoundF(NormalizeAxisValue(a, design[a]) * 65536.0f);
        }
        Avar.MapCoords16_16(_face, coords);
        for (int a = 0; a < n; a++)
        {
            coords[a] = (coords[a] + 2) >> 2;
        }
        return coords;
    }
}

/// <summary>avar segment maps (v1) and the avar2 variation store.</summary>
internal static class Avar
{
    /// <summary><c>avar::sanitize</c>: versions 1 and 2, every segment map, the avar2 tail.</summary>
    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 4) || c.U16(0) is not (1 or 2) || !c.CheckStruct(0, 8))
        {
            return false;
        }
        long map = 8;
        int axisCount = c.U16(6);
        for (int i = 0; i < axisCount; i++)
        {
            // SegmentMaps: Array16Of<AxisValueMap>
            if (!c.CheckStruct(map, 2) || !c.CheckRange(map + 2, c.U16(map) * 4L))
            {
                return false;
            }
            map += 2 + (c.U16(map) * 4L);
        }
        if (c.U16(0) < 2)
        {
            return true;
        }
        // avarV2Tail: Offset32To<DeltaSetIndexMap> varIdxMap, Offset32To<ItemVariationStore> varStore
        if (!c.CheckStruct(map, 4) || !c.CheckStruct(map + 4, 4))
        {
            return false;
        }
        uint varIdxMap = c.U32(map), varStore = c.U32(map + 4);
        return (varIdxMap == 0 || DeltaSetIndexMap.Sanitize(ref c, varIdxMap))
            && (varStore == 0 || Layout.LayoutSanitize.ItemVariationStore(ref c, varStore));
    }

    public static void MapCoords16_16(Face face, int[] coords)
    {
        ReadOnlySpan<byte> t = face.Ot.Avar;
        int major = R.U16(t, 0);
        if (major is not (1 or 2))
        {
            return;
        }
        int axisCount = R.U16(t, 6);
        int count = Math.Min(coords.Length, axisCount);
        int map = 8;
        for (int i = 0; i < count; i++)
        {
            coords[i] = (int)HbMath.RoundF(MapFloat(t, map, coords[i] / 65536f) * 65536f);
            map += 2 + (R.U16(t, map) * 4);
        }
        if (major < 2)
        {
            return;
        }
        for (; count < axisCount; count++)
        {
            map += 2 + (R.U16(t, map) * 4);
        }
        int varIdxMap = (int)R.U32(t, map);
        int varStore = (int)R.U32(t, map + 4);
        var coords214 = new int[coords.Length];
        for (int i = 0; i < coords.Length; i++)
        {
            coords214[i] = (int)HbMath.RoundF(coords[i] / 4f);
        }
        var output = new int[coords.Length];
        for (int i = 0; i < coords.Length; i++)
        {
            int v = coords[i];
            uint varIdx = DeltaSetIndexMap.Map(t, varIdxMap, (uint)i);
            float delta = ItemVariationStore.GetDelta(t, varStore, varIdx, coords214);
            float d = Math.Clamp(delta * 4, -(float)(1 << 17), (float)(1 << 17));
            v += (int)HbMath.RoundF(d);
            output[i] = Math.Clamp(v, -(1 << 16), 1 << 16);
        }
        output.CopyTo(coords, 0);
    }

    /// <summary>
    /// <c>avar::map_coords_2_14</c> (used by the subsetter): maps normalized float coordinates through the
    /// segment maps, rounding to 2.14, then (unless <paramref name="v1Only"/>) through the avar2 store.
    /// </summary>
    internal static bool MapCoords2_14(ReadOnlySpan<byte> t, Span<float> coords, bool v1Only = false)
    {
        int major = R.U16(t, 0);
        if (major is not (1 or 2)) return true;
        int axisCount = R.U16(t, 6);
        int count = Math.Min(coords.Length, axisCount);
        int[] coords214 = new int[coords.Length];
        int map = 8;
        for (int i = 0; i < count; i++)
        {
            int v = (int)HbMath.RoundF(MapFloat(t, map, coords[i]) * 16384f);
            coords214[i] = v;
            coords[i] = v / 16384f;
            map += 2 + (R.U16(t, map) * 4);
        }
        if (v1Only || major < 2) return true;
        for (; count < axisCount; count++) map += 2 + (R.U16(t, map) * 4);
        int varIdxMap = (int)R.U32(t, map);
        int varStore = (int)R.U32(t, map + 4);
        for (int i = 0; i < coords.Length; i++)
        {
            int v = coords214[i];
            uint varIdx = DeltaSetIndexMap.Map(t, varIdxMap, (uint)i);
            float delta = ItemVariationStore.GetDelta(t, varStore, varIdx, coords214);
            v += (int)Math.Clamp(HbMath.RoundF(delta), -(float)(1 << 15), (float)(1 << 15));
            v = Math.Clamp(v, -(1 << 14), 1 << 14);
            coords[i] = v / 16384f;
        }
        return true;
    }

    internal static float MapFloat(ReadOnlySpan<byte> t, int segmentMap, float value)
    {
        int len = R.U16(t, segmentMap);
        Span<float> fromBuf = len <= 64 ? stackalloc float[len] : new float[len];
        Span<float> toBuf = len <= 64 ? stackalloc float[len] : new float[len];
        for (int k = 0; k < len; k++)
        {
            fromBuf[k] = R.I16(t, segmentMap + 2 + (k * 4)) / 16384f;
            toBuf[k] = R.I16(t, segmentMap + 2 + (k * 4) + 2) / 16384f;
        }
        return MapFloat(fromBuf, toBuf, value);
    }

    internal static float MapFloat(ReadOnlySpan<float> fromCoords, ReadOnlySpan<float> toCoords, float value)
    {
        int len = fromCoords.Length;
        if (len < 2)
        {
            return len == 0 ? value : value - fromCoords[0] + toCoords[0];
        }
        int start = 0, end = len;
        if (fromCoords[start] == -1 && toCoords[start] == -1 && fromCoords[start + 1] == -1)
        {
            start++;
        }
        if (fromCoords[end - 1] == 1 && toCoords[end - 1] == 1 && fromCoords[end - 2] == 1)
        {
            end--;
        }
        int i;
        for (i = start; i < end; i++)
        {
            if (value == fromCoords[i])
            {
                break;
            }
        }
        if (i < end)
        {
            int j = i;
            for (; j + 1 < end; j++)
            {
                if (value != fromCoords[j + 1])
                {
                    break;
                }
            }
            if (i == j)
            {
                return toCoords[i];
            }
            if (i + 2 == j)
            {
                return toCoords[i + 1];
            }
            if (value < 0)
            {
                return toCoords[j];
            }
            if (value > 0)
            {
                return toCoords[i];
            }
            return MathF.Abs(toCoords[i]) < MathF.Abs(toCoords[j]) ? toCoords[i] : toCoords[j];
        }
        for (i = start; i < end; i++)
        {
            if (value < fromCoords[i])
            {
                break;
            }
        }
        if (i == start)
        {
            return value - fromCoords[start] + toCoords[start];
        }
        if (i == end)
        {
            return value - fromCoords[end - 1] + toCoords[end - 1];
        }
        float denom = fromCoords[i] - fromCoords[i - 1];
        return toCoords[i - 1] + ((toCoords[i] - toCoords[i - 1]) * (value - fromCoords[i - 1]) / denom);
    }
}

/// <summary>HVAR/VVAR advance and VORG deltas.</summary>
internal static class Hvar
{
    /// <summary>
    /// <c>HVARVVAR::sanitize</c> (and <c>VVAR::sanitize</c>): version 1.x, the variation store and the advance,
    /// side-bearing (and vertical-origin) delta-set index maps.
    /// </summary>
    public static bool Sanitize(ReadOnlySpan<byte> t, bool vertical)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        return c.CheckStruct(0, 4) && c.U16(0) == 1
            && LayoutSanitize.Offset32(ref c, 4, 0, static (ref Sanitizer c, long p) => LayoutSanitize.ItemVariationStore(ref c, p))
            && IndexMap(ref c, 8) && IndexMap(ref c, 12) && IndexMap(ref c, 16)
            && (!vertical || IndexMap(ref c, 20));

        static bool IndexMap(ref Sanitizer c, long field) =>
            LayoutSanitize.Offset32(ref c, field, 0, static (ref Sanitizer c, long p) => DeltaSetIndexMap.Sanitize(ref c, p));
    }

    public static int AdvanceWithVariations(Font font, uint glyph, int advance, bool vertical, float[]? scalars = null)
    {
        Face face = font.Face;
        ReadOnlySpan<byte> t = vertical ? face.Ot.Vvar : face.Ot.Hvar;
        if (R.U16(t, 0) == 1)
        {
            int advMap = (int)R.U32(t, 8);
            if (advMap == 0 && glyph > 0xFFFF)
            {
                return advance;
            }
            uint varIdx = DeltaSetIndexMap.Map(t, advMap, glyph);
            float delta = ItemVariationStore.GetDelta(t, (int)R.U32(t, 4), varIdx >> 16, varIdx & 0xFFFF, font.Coords, scalars);
            // hb_clamp_to<unsigned> (advance + roundf (delta)): a float sum clamped to unsigned, which the caller
            // then reads as an hb_position_t (wrapping past INT32_MAX).
            float sum = advance + HbMath.RoundF(delta);
            return unchecked((int)(uint)Math.Clamp((double)sum, 0, uint.MaxValue));
        }
        if (!face.Ot.Gvar.IsEmpty && font.Ot.HasGlyf)
        {
            return Glyf.GetAdvanceWithVariationsUnscaled(font, glyph, vertical, advance);
        }
        return advance;
    }

    public static float VorgDelta(Font font, uint glyph)
    {
        ReadOnlySpan<byte> t = font.Face.Ot.Vvar;
        if (R.U16(t, 0) != 1 || t.Length < 24)
        {
            return 0;
        }
        int vorgMap = (int)R.U32(t, 20);
        if (vorgMap == 0)
        {
            return 0;
        }
        uint varIdx = DeltaSetIndexMap.Map(t, vorgMap, glyph);
        return ItemVariationStore.GetDelta(t, (int)R.U32(t, 4), varIdx, font.Coords);
    }
}

/// <summary>MVAR metric deltas.</summary>
internal static class Mvar
{
    /// <summary>
    /// <c>MVAR::sanitize</c>: version 1.x, the 12-byte header, value records of at least 8 bytes, the variation
    /// store and every value record in range.
    /// </summary>
    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        return c.CheckStruct(0, 4) && c.U16(0) == 1 && c.CheckStruct(0, 12) && c.U16(6) >= 8
            && Offset16(ref c, 10)
            && c.CheckRange(12, c.U16(8), c.U16(6));

        static bool Offset16(ref Sanitizer c, long field)
        {
            uint o = c.U16(field);
            return o == 0 || LayoutSanitize.ItemVariationStore(ref c, o);
        }
    }

    public static float GetVar(Font font, uint tag)
    {
        if (!font.HasNonzeroCoords)
        {
            return 0;
        }
        ReadOnlySpan<byte> t = font.Face.Ot.Mvar;
        if (R.U16(t, 0) != 1)
        {
            return 0;
        }
        int recordSize = R.U16(t, 6);
        int count = R.U16(t, 8);
        int store = R.U16(t, 10);
        if (recordSize < 8)
        {
            return 0;
        }
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int rec = 12 + (mid * recordSize);
            uint tg = R.U32(t, rec);
            if (tg < tag)
            {
                lo = mid + 1;
            }
            else if (tg > tag)
            {
                hi = mid - 1;
            }
            else
            {
                return ItemVariationStore.GetDelta(t, store, R.U16(t, rec + 4), R.U16(t, rec + 6), font.Coords);
            }
        }
        return 0;
    }
}
