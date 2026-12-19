// Port of read-fonts 0.37 tables/postscript/blend.rs (BlendState), the blend operator of
// tables/postscript/stack.rs (Stack::apply_blend) and the parts of tables/variations.rs CFF2 needs
// (ItemVariationStore, VariationRegion::compute_scalar), in 16.16 fixed point.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.Cff;

/// <summary>
/// The blend state of a CFF2 DICT or charstring (read-fonts' <c>BlendState</c>): the item variation store, the
/// normalized coordinates and the active store index, with up to 16 precomputed region scalars. Reused.
/// </summary>
internal sealed class CffBlendState
{
    private const int MaxPrecomputedScalars = 16;

    private readonly int[] _scalars = new int[MaxPrecomputedScalars];
    private ReadOnlyMemory<byte> _table;
    private int _store;        // offset of the ItemVariationStore in the table
    private int _storeEnd;     // end of the store's data (the end of the table)
    private short[] _coords = [];
    private int _storeIndex;
    private int _regionIndices; // offset of the region indices of the active ItemVariationData
    private int _regionCount;

    /// <summary><c>BlendState::new</c>; throws <see cref="CffException"/> when the store index or the store is invalid.</summary>
    public void Reset(ReadOnlyMemory<byte> table, int store, short[] coords, int storeIndex)
    {
        _table = table;
        _store = store;
        _storeEnd = table.Length;
        _coords = coords;
        _storeIndex = storeIndex;
        UpdatePrecomputedScalars();
    }

    /// <summary>The number of regions of the active store index.</summary>
    public int RegionCount => _regionCount;

    /// <summary><c>set_store_index</c> (the <c>vsindex</c> operator).</summary>
    public void SetStoreIndex(int storeIndex)
    {
        if (_storeIndex != storeIndex)
        {
            _storeIndex = storeIndex;
            UpdatePrecomputedScalars();
        }
    }

    /// <summary>The scalar of region <paramref name="i"/> of the active store index (computed past the first 16).</summary>
    public int Scalar(int i) => i < MaxPrecomputedScalars ? _scalars[i] : RegionScalar(U16(_table.Span, _regionIndices + i * 2));

    /// <summary>read-fonts' <c>ItemVariationStore::read</c>: format, region list offset and the data offsets must fit.</summary>
    public static bool IsValidStore(ReadOnlySpan<byte> table, int store)
    {
        if (store < 0 || store + 8 > table.Length)
        {
            return false;
        }
        int count = U16(table, store + 6);
        return store + 8 + count * 4 <= table.Length;
    }

    private void UpdatePrecomputedScalars()
    {
        _regionIndices = 0;
        _regionCount = 0;
        var t = _table.Span;
        int count = U16(t, _store + 6);
        if (_storeIndex >= count)
        {
            throw CffIndex.Error;
        }
        uint dataOffset = U32(t, _store + 8 + _storeIndex * 4);
        if (dataOffset == 0)
        {
            // A null offset.
            throw CffIndex.Error;
        }
        long data = _store + (long)dataOffset;
        // ItemVariationData::read: item count, word delta count, region index count, region indices, delta sets.
        if (data + 6 > _storeEnd)
        {
            throw CffIndex.Error;
        }
        int d = (int)data;
        int itemCount = U16(t, d);
        int wordDeltaCount = U16(t, d + 2);
        int regionIndexCount = U16(t, d + 4);
        bool longWords = (wordDeltaCount & 0x8000) != 0;
        int longCount = wordDeltaCount & 0x7FFF;
        int shortCount = Math.Max(regionIndexCount - longCount, 0);
        long rowLength = longCount * (longWords ? 4 : 2) + shortCount * (longWords ? 2 : 1);
        if (d + 6 + regionIndexCount * 2L + rowLength * itemCount > _storeEnd)
        {
            throw CffIndex.Error;
        }
        RegionList(out int axisCount, out int regionCount, out int regions);
        int precomputed = Math.Min(regionIndexCount, MaxPrecomputedScalars);
        for (int i = 0; i < precomputed; i++)
        {
            int region = U16(t, d + 6 + i * 2);
            if (region >= regionCount)
            {
                throw CffIndex.Error;
            }
            _scalars[i] = ComputeScalar(t, regions + region * axisCount * 6, axisCount, _coords);
        }
        _regionIndices = d + 6;
        _regionCount = regionIndexCount;
    }

    /// <summary>The variation region list: axis count, region count and the offset of the regions (it must fit).</summary>
    private void RegionList(out int axisCount, out int regionCount, out int regions)
    {
        var t = _table.Span;
        long list = _store + (long)U32(t, _store + 2);
        if (list + 4 > _storeEnd)
        {
            throw CffIndex.Error;
        }
        int l = (int)list;
        axisCount = U16(t, l);
        regionCount = U16(t, l + 2);
        if (l + 4 + (long)regionCount * axisCount * 6 > _storeEnd)
        {
            throw CffIndex.Error;
        }
        regions = l + 4;
    }

    private int RegionScalar(int region)
    {
        RegionList(out int axisCount, out int regionCount, out int regions);
        if (region >= regionCount)
        {
            throw CffIndex.Error;
        }
        return ComputeScalar(_table.Span, regions + region * axisCount * 6, axisCount, _coords);
    }

    /// <summary>read-fonts' <c>VariationRegion::compute_scalar</c> (16.16).</summary>
    private static int ComputeScalar(ReadOnlySpan<byte> t, int region, int axisCount, ReadOnlySpan<short> coords)
    {
        int scalar = 0x10000;
        for (int i = 0; i < axisCount; i++)
        {
            int at = region + i * 6;
            int peak = I16(t, at + 2) * 4;
            if (peak == 0)
            {
                continue;
            }
            int start = I16(t, at) * 4;
            int end = I16(t, at + 4) * 4;
            if (start > peak || peak > end || (start < 0 && end > 0))
            {
                continue;
            }
            int coord = i < coords.Length ? coords[i] * 4 : 0;
            if (coord < start || coord > end)
            {
                return 0;
            }
            if (coord == peak)
            {
                continue;
            }
            scalar = coord < peak ? HintMath.MulDiv(scalar, coord - start, peak - start) : HintMath.MulDiv(scalar, end - coord, end - peak);
        }
        return scalar;
    }

    /// <summary>
    /// read-fonts' <c>Stack::apply_blend</c> over an operand stack: pops the value count, adds each region's scaled
    /// deltas to the target values (converted to 16.16) and leaves only the targets.
    /// </summary>
    public void ApplyBlend(Span<int> values, Span<bool> isFixed, ref int top)
    {
        // pop_i32
        int countIndex = top > 0 ? --top : 0;
        if (isFixed[countIndex])
        {
            throw CffIndex.Error;
        }
        int targetCount = values[countIndex];
        if (targetCount < 0 || targetCount > top)
        {
            throw CffIndex.Error;
        }
        int regionCount = _regionCount;
        long operandCount = (long)targetCount * (regionCount + 1);
        if (top < operandCount)
        {
            throw CffIndex.Error;
        }
        int start = top - (int)operandCount;
        int end = start + (int)operandCount;
        for (int i = start; i < end; i++)
        {
            if (!isFixed[i])
            {
                values[i] <<= 16;
                isFixed[i] = true;
            }
        }
        int deltas = start + targetCount;
        for (int region = 0; region < regionCount; region++)
        {
            int scalar = Scalar(region);
            if (scalar == 0)
            {
                continue;
            }
            for (int v = 0; v < targetCount; v++)
            {
                int delta = values[deltas + regionCount * v + region];
                values[start + v] = unchecked(values[start + v] + HintMath.Mul(delta, scalar));
            }
        }
        top = start + targetCount;
    }
}
