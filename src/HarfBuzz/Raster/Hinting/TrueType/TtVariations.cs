// Port of read-fonts 0.37 tables/variations.rs (tuple variation stores: headers, scalars, packed point
// numbers and deltas, dense/sparse accumulation, the delta iterator), tables/gvar.rs (glyph variation data,
// phantom point deltas), tables/cvar.rs, and skrifa 0.40 outline/glyf/deltas.rs (glyph deltas with
// FreeType's interpolation of untouched points). All in 16.16 fixed point, bit-exact with skrifa.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.TrueType;

/// <summary>A read-fonts <c>ReadError</c> while computing deltas; callers treat it as skrifa does.</summary>
internal sealed class TtVariationException : Exception
{
    public static readonly TtVariationException Instance = new();
}

/// <summary>The <c>gvar</c> table (read-fonts' <c>Gvar</c>).</summary>
internal sealed class TtGvar
{
    private const int MaxComponentRecursion = 64;

    public readonly ReadOnlyMemory<byte> Data;
    public readonly int AxisCount;
    private readonly int _sharedTupleCount;
    private readonly uint _sharedTuplesOffset;
    private readonly int _glyphCount;
    private readonly bool _longOffsets;
    private readonly uint _dataArrayOffset;

    private TtGvar(ReadOnlyMemory<byte> data)
    {
        var d = data.Span;
        Data = data;
        AxisCount = U16(d, 4);
        _sharedTupleCount = U16(d, 6);
        _sharedTuplesOffset = U32(d, 8);
        _glyphCount = U16(d, 12);
        _longOffsets = (U16(d, 14) & 1) != 0;
        _dataArrayOffset = U32(d, 16);
    }

    /// <summary>read-fonts' <c>Gvar::read</c>: the header and the offset array must fit.</summary>
    public static TtGvar? TryCreate(ReadOnlyMemory<byte> data)
    {
        var d = data.Span;
        if (d.Length < 20)
        {
            return null;
        }
        long offsets = (U16(d, 12) + 1L) * ((U16(d, 14) & 1) != 0 ? 4 : 2);
        return 20 + offsets <= d.Length ? new TtGvar(data) : null;
    }

    /// <summary>
    /// read-fonts' <c>glyph_variation_data</c>: false with <paramref name="isError"/> for malformed data, false
    /// otherwise when the glyph has no variation data.
    /// </summary>
    public bool TryGetGlyphVariationData(int glyph, out TupleVariationData data, out bool isError)
    {
        data = default;
        isError = true;
        var d = Data.Span;
        // shared_tuples()
        long sharedStart = _sharedTuplesOffset;
        long sharedLength = (long)_sharedTupleCount * AxisCount * 2;
        if (sharedStart > d.Length || sharedStart + sharedLength > d.Length)
        {
            return false;
        }
        // data_range_for_gid
        if (glyph + 1 > _glyphCount)
        {
            return false;
        }
        uint startOffset = _longOffsets ? U32(d, 20 + glyph * 4) : U16(d, 20 + glyph * 2) * 2u;
        uint endOffset = _longOffsets ? U32(d, 24 + glyph * 4) : U16(d, 22 + glyph * 2) * 2u;
        ulong start = (ulong)_dataArrayOffset + startOffset, end = (ulong)_dataArrayOffset + endOffset;
        if (start > uint.MaxValue || end > uint.MaxValue)
        {
            return false;
        }
        if (start >= end)
        {
            // An empty (or reversed) range is no data.
            isError = false;
            return false;
        }
        if (end > (ulong)d.Length)
        {
            return false;
        }
        var glyphData = d.Slice((int)start, (int)(end - start));
        if (!TupleVariationData.TryCreate(glyphData, AxisCount, d.Slice((int)sharedStart, (int)sharedLength), _sharedTupleCount, true, out data))
        {
            return false;
        }
        isError = false;
        return true;
    }

    /// <summary>
    /// read-fonts' <c>phantom_point_deltas</c> for a glyph that <see cref="TtOutlines"/> resolves: the four phantom
    /// deltas (left, right, top, bottom) in 16.16. False when the glyph has no variation data; throws
    /// <see cref="TtVariationException"/> on errors.
    /// </summary>
    public bool PhantomPointDeltas(TtOutlines outlines, ReadOnlySpan<short> coords, int glyph, Span<TtPoint> deltas)
    {
        var (target, pointCount) = FindGlyphAndPointCount(outlines, glyph, 0);
        deltas[..4].Clear();
        if (!TryGetGlyphVariationData(target, out var data, out bool isError))
        {
            return isError ? throw TtVariationException.Instance : false;
        }
        var tuples = data.ActiveTuples(coords);
        while (tuples.Next(out var tuple, out int scalar))
        {
            var it = tuple.Deltas(true);
            while (it.Next(out int position, out int dx, out int dy))
            {
                if (position >= pointCount && position < pointCount + 4)
                {
                    ref TtPoint p = ref deltas[position - pointCount];
                    p.X = unchecked(p.X + HintMath.Mul(dx << 16, scalar));
                    p.Y = unchecked(p.Y + HintMath.Mul(dy << 16, scalar));
                }
            }
        }
        return true;
    }

    private static (int Glyph, int PointCount) FindGlyphAndPointCount(TtOutlines outlines, int glyph, int depth)
    {
        if (depth > MaxComponentRecursion || !outlines.TryGetGlyphData(glyph, out var data))
        {
            throw TtVariationException.Instance;
        }
        if (data.IsEmpty)
        {
            return (glyph, 0);
        }
        var g = data.Span;
        int contours = I16(g, 0);
        if (contours >= 0)
        {
            // SimpleGlyph::num_points: the last end point + 1 (0 without contours).
            int p = 10 + contours * 2;
            if (p > g.Length)
            {
                throw TtVariationException.Instance;
            }
            return (glyph, contours > 0 ? U16(g, p - 2) + 1 : 0);
        }
        int count = 0;
        int inherit = -1;
        var components = new TtComponentReader(g);
        while (components.Next(out ushort flags, out ushort component))
        {
            count++;
            if ((flags & 0x0200) != 0)
            {
                inherit = component;
            }
        }
        return inherit >= 0 ? FindGlyphAndPointCount(outlines, inherit, depth + 1) : (glyph, count);
    }
}

/// <summary>The <c>cvar</c> table (read-fonts' <c>Cvar</c>).</summary>
internal static class TtCvar
{
    /// <summary>
    /// read-fonts' <c>Cvar::deltas</c>: accumulates the 16.16 deltas of the CVT entries into
    /// <paramref name="deltas"/>. False when the table cannot be read (deltas may be partly accumulated then).
    /// </summary>
    public static bool Deltas(ReadOnlySpan<byte> cvar, int axisCount, ReadOnlySpan<short> coords, Span<int> deltas)
    {
        if (cvar.Length < 8)
        {
            return false;
        }
        int dataOffset = U16(cvar, 6);
        if (dataOffset > cvar.Length)
        {
            return false;
        }
        var data = new TupleVariationData(axisCount, default, 0, false, cvar[8..], U16(cvar, 4), cvar[dataOffset..]);
        var tuples = data.ActiveTuples(coords);
        while (tuples.Next(out var tuple, out int scalar))
        {
            var it = tuple.Deltas(false);
            while (it.Next(out int position, out int value, out _))
            {
                if (position < deltas.Length)
                {
                    deltas[position] = unchecked(deltas[position] + HintMath.Mul(value << 16, scalar));
                }
            }
        }
        return true;
    }

    /// <summary>read-fonts' <c>Cvar::read</c>: version, tuple count and data offset.</summary>
    public static bool IsValid(ReadOnlySpan<byte> cvar) => cvar.Length >= 8;
}

/// <summary>Tuple variation data for one glyph or the CVT (read-fonts' <c>TupleVariationData</c>).</summary>
internal readonly ref struct TupleVariationData
{
    public readonly int AxisCount;
    private readonly ReadOnlySpan<byte> _sharedTuples;
    private readonly int _sharedTupleCount;
    private readonly bool _hasSharedTuples;
    private readonly ReadOnlySpan<byte> _sharedPointNumbers;
    private readonly bool _hasSharedPointNumbers;
    private readonly int _tupleCount;
    private readonly ReadOnlySpan<byte> _headerData;
    private readonly ReadOnlySpan<byte> _serializedData;

    /// <summary>For cvar: <paramref name="headers"/> starts at the first tuple header, <paramref name="body"/> at the data offset.</summary>
    public TupleVariationData(int axisCount, ReadOnlySpan<byte> sharedTuples, int sharedTupleCount, bool hasSharedTuples, ReadOnlySpan<byte> headers, int tupleVariationCount, ReadOnlySpan<byte> body)
    {
        AxisCount = axisCount;
        _sharedTuples = sharedTuples;
        _sharedTupleCount = sharedTupleCount;
        _hasSharedTuples = hasSharedTuples;
        _tupleCount = tupleVariationCount & 0x0FFF;
        _headerData = headers;
        if ((tupleVariationCount & 0x8000) != 0)
        {
            var points = new PackedPointNumbers(body);
            _sharedPointNumbers = body;
            _hasSharedPointNumbers = true;
            int total = points.TotalLength();
            _serializedData = total <= body.Length ? body[total..] : default;
        }
        else
        {
            _serializedData = body;
        }
    }

    /// <summary><c>GlyphVariationData::new</c> over one glyph's variation data.</summary>
    public static bool TryCreate(ReadOnlySpan<byte> data, int axisCount, ReadOnlySpan<byte> sharedTuples, int sharedTupleCount, bool hasSharedTuples, out TupleVariationData result)
    {
        result = default;
        if (data.Length < 4)
        {
            return false;
        }
        int offset = U16(data, 2);
        if (offset > data.Length)
        {
            return false;
        }
        result = new TupleVariationData(axisCount, sharedTuples, sharedTupleCount, hasSharedTuples, data[4..], U16(data, 0), data[offset..]);
        return true;
    }

    public ActiveTupleIterator ActiveTuples(ReadOnlySpan<short> coords) =>
        new(this, coords, _headerData, _serializedData);

    internal ReadOnlySpan<byte> SharedPointNumbers => _sharedPointNumbers;

    internal bool HasSharedPointNumbers => _hasSharedPointNumbers;

    internal int TupleCount => _tupleCount;

    /// <summary>A shared peak tuple, or false when there is none at <paramref name="index"/>.</summary>
    internal bool TryGetSharedTuple(int index, out ReadOnlySpan<byte> tuple)
    {
        tuple = default;
        if (!_hasSharedTuples || index >= _sharedTupleCount)
        {
            return false;
        }
        tuple = _sharedTuples.Slice(index * AxisCount * 2, AxisCount * 2);
        return true;
    }
}

/// <summary>read-fonts' <c>ActiveTupleVariationIter</c>: the tuples whose scalar is not zero at the coordinates.</summary>
internal ref struct ActiveTupleIterator
{
    private readonly TupleVariationData _parent;
    private readonly ReadOnlySpan<short> _coords;
    private ReadOnlySpan<byte> _headers;
    private readonly ReadOnlySpan<byte> _serialized;
    private int _current;
    private int _dataOffset;

    internal ActiveTupleIterator(TupleVariationData parent, ReadOnlySpan<short> coords, ReadOnlySpan<byte> headers, ReadOnlySpan<byte> serialized)
    {
        _parent = parent;
        _coords = coords;
        _headers = headers;
        _serialized = serialized;
    }

    public bool Next(out TupleVariation tuple, out int scalar)
    {
        tuple = default;
        scalar = 0;
        int axisCount = _parent.AxisCount;
        while (true)
        {
            if (_current == _parent.TupleCount)
            {
                return false;
            }
            _current++;
            // TupleVariationHeader::read
            var h = _headers;
            if (h.Length < 4)
            {
                return false;
            }
            int dataSize = U16(h, 0);
            ushort tupleIndex = U16(h, 2);
            bool embedded = (tupleIndex & 0x8000) != 0;
            bool intermediate = (tupleIndex & 0x4000) != 0;
            int tupleBytes = axisCount * 2;
            int headerLength = 4 + (embedded ? tupleBytes : 0) + (intermediate ? tupleBytes * 2 : 0);
            if (headerLength > h.Length)
            {
                return false;
            }
            _headers = h[headerLength..];
            int start = _dataOffset;
            int end = start + dataSize;
            _dataOffset = end;
            ReadOnlySpan<byte> peak;
            if (!embedded)
            {
                if (!_parent.TryGetSharedTuple(tupleIndex & 0x0FFF, out peak))
                {
                    continue;
                }
            }
            else
            {
                peak = h.Slice(4, tupleBytes);
            }
            ReadOnlySpan<byte> interStart = default, interEnd = default;
            if (intermediate)
            {
                int at = 4 + (embedded ? tupleBytes : 0);
                interStart = h.Slice(at, tupleBytes);
                interEnd = h.Slice(at + tupleBytes, tupleBytes);
            }
            if (!ComputeScalar(peak, intermediate, interStart, interEnd, axisCount, _coords, out scalar))
            {
                continue;
            }
            if (end > _serialized.Length)
            {
                return false;
            }
            tuple = new TupleVariation(tupleIndex, _serialized[start..end], _parent.SharedPointNumbers, _parent.HasSharedPointNumbers);
            return true;
        }
    }

    /// <summary>read-fonts' <c>compute_scalar</c> (16.16).</summary>
    private static bool ComputeScalar(ReadOnlySpan<byte> peakTuple, bool intermediate, ReadOnlySpan<byte> startTuple, ReadOnlySpan<byte> endTuple, int axisCount, ReadOnlySpan<short> coords, out int scalar)
    {
        scalar = 0x10000;
        if (peakTuple.Length != axisCount * 2)
        {
            return false;
        }
        for (int i = 0; i < axisCount; i++)
        {
            short peak = I16(peakTuple, i * 2);
            if (peak == 0)
            {
                continue;
            }
            short coord = i < coords.Length ? coords[i] : (short)0;
            if (coord == 0)
            {
                return false;
            }
            if (peak == coord)
            {
                continue;
            }
            if (intermediate)
            {
                short start = I16(startTuple, i * 2), end = I16(endTuple, i * 2);
                if (coord <= start || coord >= end)
                {
                    return false;
                }
                int c = coord * 4, p = peak * 4;
                scalar = c < p ? HintMath.MulDiv(scalar, c - start * 4, p - start * 4) : HintMath.MulDiv(scalar, end * 4 - c, end * 4 - p);
            }
            else
            {
                if (coord < Math.Min(peak, (short)0) || coord > Math.Max(peak, (short)0))
                {
                    return false;
                }
                scalar = HintMath.MulDiv(scalar, coord * 4, peak * 4);
            }
        }
        return scalar != 0;
    }
}

/// <summary>One tuple variation (read-fonts' <c>TupleVariation</c>).</summary>
internal readonly ref struct TupleVariation
{
    private readonly ushort _tupleIndex;
    private readonly ReadOnlySpan<byte> _data;
    private readonly ReadOnlySpan<byte> _sharedPoints;
    private readonly bool _hasSharedPoints;

    public TupleVariation(ushort tupleIndex, ReadOnlySpan<byte> data, ReadOnlySpan<byte> sharedPoints, bool hasSharedPoints)
    {
        _tupleIndex = tupleIndex;
        _data = data;
        _sharedPoints = sharedPoints;
        _hasSharedPoints = hasSharedPoints;
    }

    private bool HasPrivatePoints => (_tupleIndex & 0x2000) != 0;

    public bool HasDeltasForAllPoints =>
        HasPrivatePoints ? new PackedPointNumbers(_data).Count == 0 : _hasSharedPoints && new PackedPointNumbers(_sharedPoints).Count == 0;

    private void PointNumbersAndPackedDeltas(out PackedPointNumbers points, out ReadOnlySpan<byte> deltas)
    {
        if (HasPrivatePoints)
        {
            points = new PackedPointNumbers(_data);
            int total = points.TotalLength();
            deltas = total <= _data.Length ? _data[total..] : default;
        }
        else
        {
            points = new PackedPointNumbers(_hasSharedPoints ? _sharedPoints : default);
            deltas = _data;
        }
    }

    /// <summary>The explicitly encoded deltas (read-fonts' <c>deltas</c>).</summary>
    public TupleDeltaIterator Deltas(bool isPoint)
    {
        PointNumbersAndPackedDeltas(out var points, out var packed);
        int count = points.Count;
        int deltaCount = count == 0 ? PackedDeltas.CountAll(packed) : isPoint ? count * 2 : count;
        return new TupleDeltaIterator(points, packed, deltaCount, isPoint);
    }

    /// <summary>read-fonts' <c>accumulate_dense_deltas</c>: one delta per entry of <paramref name="deltas"/>.</summary>
    public void AccumulateDenseDeltas(Span<TtPoint> deltas, int scalar)
    {
        PointNumbersAndPackedDeltas(out _, out var packed);
        int p = 0;
        ReadDense(packed, ref p, deltas, scalar, true);
        ReadDense(packed, ref p, deltas, scalar, false);
    }

    private static void ReadDense(ReadOnlySpan<byte> data, ref int p, Span<TtPoint> deltas, int scalar, bool x)
    {
        int count = deltas.Length;
        int cur = 0;
        while (cur < count)
        {
            if (p >= data.Length)
            {
                throw TtVariationException.Instance;
            }
            byte control = data[p++];
            int type = PackedDeltas.RunType(control);
            int run = (control & 0x3F) + 1;
            if (cur + run > count)
            {
                throw TtVariationException.Instance;
            }
            if (type != 0)
            {
                if (p + run * type > data.Length)
                {
                    throw TtVariationException.Instance;
                }
                for (int k = 0; k < run; k++)
                {
                    int value = PackedDeltas.Read(data, p + k * type, type);
                    int add = scalar == 0x10000 ? value << 16 : HintMath.Mul(value << 16, scalar);
                    ref TtPoint d = ref deltas[cur + k];
                    if (x)
                    {
                        d.X = unchecked(d.X + add);
                    }
                    else
                    {
                        d.Y = unchecked(d.Y + add);
                    }
                }
                p += run * type;
            }
            cur += run;
        }
    }

    /// <summary>
    /// read-fonts' <c>accumulate_sparse_deltas</c>: deltas for the tuple's points; each point with an x delta gets
    /// <see cref="PointFlag.HasDelta"/>.
    /// </summary>
    public void AccumulateSparseDeltas(Span<TtPoint> deltas, Span<byte> flags, int scalar)
    {
        PointNumbersAndPackedDeltas(out var points, out var packed);
        int count = points.Count;
        int p = 0;
        ReadSparse(packed, ref p, points, count, deltas, flags, scalar, true);
        ReadSparse(packed, ref p, points, count, deltas, flags, scalar, false);
    }

    private static void ReadSparse(ReadOnlySpan<byte> data, ref int p, PackedPointNumbers points, int count, Span<TtPoint> deltas, Span<byte> flags, int scalar, bool x)
    {
        int cur = 0;
        var it = points.GetIterator();
        while (cur < count)
        {
            if (p >= data.Length)
            {
                throw TtVariationException.Instance;
            }
            byte control = data[p++];
            int type = PackedDeltas.RunType(control);
            int run = (control & 0x3F) + 1;
            if (type == 0)
            {
                for (int k = 0; k < run; k++)
                {
                    if (!it.Next(out int ix))
                    {
                        throw TtVariationException.Instance;
                    }
                    Apply(deltas, flags, ix, 0, scalar, x);
                }
            }
            else
            {
                if (p + run * type > data.Length)
                {
                    throw TtVariationException.Instance;
                }
                for (int k = 0; k < run && it.Next(out int ix); k++)
                {
                    Apply(deltas, flags, ix, PackedDeltas.Read(data, p + k * type, type), scalar, x);
                }
                p += run * type;
            }
            cur += run;
        }
    }

    private static void Apply(Span<TtPoint> deltas, Span<byte> flags, int ix, int value, int scalar, bool x)
    {
        int add = scalar == 0x10000 ? value << 16 : HintMath.Mul(value << 16, scalar);
        if (x)
        {
            if (ix < deltas.Length && ix < flags.Length)
            {
                ref TtPoint d = ref deltas[ix];
                d.X = unchecked(d.X + add);
                flags[ix] |= PointFlag.HasDelta;
            }
        }
        else if (ix < deltas.Length)
        {
            ref TtPoint d = ref deltas[ix];
            d.Y = unchecked(d.Y + add);
        }
    }
}

/// <summary>Packed point numbers (read-fonts' <c>PackedPointNumbers</c>).</summary>
internal readonly ref struct PackedPointNumbers(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    private (int Count, int CountBytes) CountAndCountBytes()
    {
        int first = _data.Length > 0 ? _data[0] : 0;
        if (first == 0)
        {
            return (0, 1);
        }
        if (first <= 127)
        {
            return (first, 1);
        }
        int count = _data.Length >= 2 ? U16(_data, 0) & 0x7FFF : 0;
        return (count, 2);
    }

    public int Count => CountAndCountBytes().Count;

    public int TotalLength()
    {
        var (points, bytes) = CountAndCountBytes();
        if (points == 0)
        {
            return bytes;
        }
        int p = bytes;
        int seen = 0;
        while (seen < points)
        {
            if (p >= _data.Length)
            {
                return bytes;
            }
            byte control = _data[p++];
            int count = (control & 0x7F) + 1;
            int runSize = ((control & 0x80) != 0 ? 2 : 1) * count;
            bytes += runSize + 1;
            p += runSize;
            seen += count;
        }
        return bytes;
    }

    public PointNumberIterator GetIterator()
    {
        var (count, bytes) = CountAndCountBytes();
        return new PointNumberIterator(_data, bytes, count);
    }
}

/// <summary>read-fonts' <c>PackedPointNumbersIter</c>: a count of zero yields 0, 1, 2, … (all points).</summary>
internal ref struct PointNumberIterator(ReadOnlySpan<byte> data, int position, int count)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private int _p = position;
    private readonly int _count = count;
    private int _seen;
    private int _last;
    private int _remaining;
    private bool _twoBytes;
    private bool _done;

    public bool Next(out int value)
    {
        value = 0;
        if (_done)
        {
            return false;
        }
        if (_count == 0)
        {
            // `last_val.checked_add(1)?` ends the iteration before yielding 65535.
            if (_last == ushort.MaxValue)
            {
                _done = true;
                return false;
            }
            value = _last++;
            return true;
        }
        if (_seen == _count)
        {
            return false;
        }
        _seen++;
        // PointRunIter::next
        while (_remaining == 0)
        {
            if (_p >= _data.Length)
            {
                _done = true;
                return false;
            }
            byte control = _data[_p++];
            _twoBytes = (control & 0x80) != 0;
            _remaining = (control & 0x7F) + 1;
        }
        _remaining--;
        int delta;
        if (_twoBytes)
        {
            if (_p + 2 > _data.Length)
            {
                _done = true;
                return false;
            }
            delta = U16(_data, _p);
            _p += 2;
        }
        else
        {
            if (_p >= _data.Length)
            {
                _done = true;
                return false;
            }
            delta = _data[_p++];
        }
        int next = _last + delta;
        if (next > ushort.MaxValue)
        {
            _done = true;
            return false;
        }
        _last = next;
        value = next;
        return true;
    }
}

/// <summary>Packed deltas (read-fonts' <c>PackedDeltas</c> and <c>DeltaRunIter</c>).</summary>
internal static class PackedDeltas
{
    /// <summary>Bytes per delta of a run: 0 (zeros), 1, 2 or 4.</summary>
    public static int RunType(byte control) => (control & 0xC0) switch
    {
        0x00 => 1,
        0x40 => 2,
        0x80 => 0,
        _ => 4,
    };

    public static int Read(ReadOnlySpan<byte> data, int at, int type) => type switch
    {
        1 => (sbyte)data[at],
        2 => I16(data, at),
        _ => (int)U32(data, at),
    };

    /// <summary><c>count_all_deltas</c>.</summary>
    public static int CountAll(ReadOnlySpan<byte> data)
    {
        int count = 0;
        long offset = 0;
        while (offset < data.Length)
        {
            byte control = data[(int)offset];
            int run = (control & 0x3F) + 1;
            count += run;
            offset += (long)run * RunType(control) + 1;
        }
        return count;
    }
}

/// <summary>read-fonts' <c>DeltaRunIter</c>.</summary>
internal ref struct DeltaRunIterator
{
    private readonly ReadOnlySpan<byte> _data;
    private long _p;
    private int _limit;
    private int _remaining;
    private int _type;

    public DeltaRunIterator(ReadOnlySpan<byte> data, int limit)
    {
        _data = data;
        _limit = limit;
        _type = 1;
    }

    private bool ReadNextControl()
    {
        _remaining = 0;
        if (_p >= _data.Length)
        {
            return false;
        }
        byte control = _data[(int)_p++];
        _type = PackedDeltas.RunType(control);
        _remaining = (control & 0x3F) + 1;
        return true;
    }

    /// <summary><c>skip_fast</c>.</summary>
    public void SkipFast(int n)
    {
        int wanted = n;
        while (true)
        {
            int remaining = _remaining;
            if (wanted > remaining)
            {
                _p += (long)remaining * _type;
                wanted -= remaining;
                if (!ReadNextControl())
                {
                    _limit = 0;
                    break;
                }
                continue;
            }
            int consumed = Math.Min(wanted, remaining);
            _remaining -= consumed;
            _p += (long)consumed * _type;
            _limit = Math.Max(_limit - n, 0);
            break;
        }
    }

    public bool Next(out int value)
    {
        value = 0;
        if (_limit == 0)
        {
            return false;
        }
        _limit--;
        if (_remaining == 0 && !ReadNextControl())
        {
            return false;
        }
        _remaining--;
        if (_type == 0)
        {
            return true;
        }
        if (_p + _type > _data.Length)
        {
            return false;
        }
        value = PackedDeltas.Read(_data, (int)_p, _type);
        _p += _type;
        return true;
    }
}

/// <summary>read-fonts' <c>TupleDeltaIter</c>: (position, x, y) for each explicit delta.</summary>
internal ref struct TupleDeltaIterator
{
    private PointNumberIterator _points;
    private bool _hasPoints;
    private int _cur;
    private int _nextPoint;
    private DeltaRunIterator _x, _y;
    private readonly bool _isPoint;

    public TupleDeltaIterator(PackedPointNumbers points, ReadOnlySpan<byte> packed, int deltaCount, bool isPoint)
    {
        _isPoint = isPoint;
        _points = points.GetIterator();
        _hasPoints = _points.Next(out _nextPoint);
        if (isPoint)
        {
            _x = new DeltaRunIterator(packed, deltaCount / 2);
            _y = new DeltaRunIterator(packed, deltaCount);
            _y.SkipFast(deltaCount / 2);
        }
        else
        {
            _x = new DeltaRunIterator(packed, deltaCount);
        }
    }

    public bool Next(out int position, out int dx, out int dy)
    {
        dx = dy = 0;
        while (true)
        {
            if (_hasPoints)
            {
                if (_cur > _nextPoint)
                {
                    if (!_points.Next(out _nextPoint))
                    {
                        position = 0;
                        return false;
                    }
                }
                position = _nextPoint;
            }
            else
            {
                position = _cur;
            }
            if (position == _cur)
            {
                if (!_x.Next(out dx))
                {
                    return false;
                }
                if (_isPoint && !_y.Next(out dy))
                {
                    return false;
                }
                break;
            }
            _cur++;
        }
        _cur++;
        return true;
    }
}

/// <summary>Composite component flags and glyph ids (read-fonts' <c>component_glyphs_and_flags</c>).</summary>
internal ref struct TtComponentReader(ReadOnlySpan<byte> glyph)
{
    private readonly ReadOnlySpan<byte> _glyph = glyph;
    private int _p = 10;
    private bool _done;

    public bool Next(out ushort flags, out ushort glyph)
    {
        flags = glyph = 0;
        if (_done || _p + 4 > _glyph.Length)
        {
            _done = true;
            return false;
        }
        flags = U16(_glyph, _p);
        glyph = U16(_glyph, _p + 2);
        int size = 4 + ((flags & 0x0001) != 0 ? 4 : 2);
        if ((flags & 0x0008) != 0)
        {
            size += 2;
        }
        else if ((flags & 0x0040) != 0)
        {
            size += 4;
        }
        else if ((flags & 0x0080) != 0)
        {
            size += 8;
        }
        if (_p + size > _glyph.Length)
        {
            _done = true;
            return false;
        }
        _p += size;
        _done = (flags & 0x0020) == 0;
        return true;
    }
}

/// <summary>skrifa's <c>glyf/deltas.rs</c>: per-glyph deltas in 16.16.</summary>
internal static class TtGlyphDeltas
{
    /// <summary>
    /// skrifa's <c>composite_glyph</c>: one delta per component plus four phantom deltas. Throws
    /// <see cref="TtVariationException"/> on errors; no variation data (or unreadable data) leaves zeros.
    /// </summary>
    public static void Composite(TtGvar gvar, int glyph, ReadOnlySpan<short> coords, Span<TtPoint> deltas)
    {
        deltas.Clear();
        if (!gvar.TryGetGlyphVariationData(glyph, out var data, out _))
        {
            return;
        }
        var tuples = data.ActiveTuples(coords);
        while (tuples.Next(out var tuple, out int scalar))
        {
            if (tuple.HasDeltasForAllPoints)
            {
                tuple.AccumulateDenseDeltas(deltas, scalar);
                continue;
            }
            var it = tuple.Deltas(true);
            while (it.Next(out int position, out int dx, out int dy))
            {
                if (position < deltas.Length)
                {
                    ref TtPoint d = ref deltas[position];
                    d.X = unchecked(d.X + HintMath.Mul(dx << 16, scalar));
                    d.Y = unchecked(d.Y + HintMath.Mul(dy << 16, scalar));
                }
            }
        }
    }

    /// <summary>
    /// skrifa's <c>simple_glyph</c>: deltas for the points (and phantom points) of a simple glyph, inferring missing
    /// ones per contour. <paramref name="points"/> are the unscaled points, <paramref name="flags"/> receive
    /// <see cref="PointFlag.HasDelta"/>, <paramref name="contours"/> are the glyph's own end points. Throws
    /// <see cref="TtVariationException"/> on errors.
    /// </summary>
    public static void Simple(TtGvar gvar, int glyph, ReadOnlySpan<short> coords, ReadOnlySpan<TtPoint> points, Span<byte> flags, ReadOnlySpan<ushort> contours, Span<TtPoint> iup, Span<TtPoint> deltas)
    {
        if (iup.Length < points.Length || points.Length < 4)
        {
            throw TtVariationException.Instance;
        }
        deltas.Clear();
        if (!gvar.TryGetGlyphVariationData(glyph, out var data, out _))
        {
            return;
        }
        var tuples = data.ActiveTuples(coords);
        while (tuples.Next(out var tuple, out int scalar))
        {
            if (tuple.HasDeltasForAllPoints)
            {
                tuple.AccumulateDenseDeltas(deltas, scalar);
                continue;
            }
            int n = Math.Min(Math.Min(flags.Length, points.Length), iup.Length);
            for (int i = 0; i < n; i++)
            {
                iup[i] = new TtPoint(points[i].X << 16, points[i].Y << 16);
                flags[i] &= unchecked((byte)~PointFlag.HasDelta);
            }
            tuple.AccumulateSparseDeltas(iup, flags, scalar);
            if (!InterpolateDeltas(points, flags, contours, iup))
            {
                throw TtVariationException.Instance;
            }
            int m = Math.Min(Math.Min(deltas.Length, points.Length), iup.Length);
            for (int i = 0; i < m; i++)
            {
                deltas[i].X = unchecked(deltas[i].X + iup[i].X - (points[i].X << 16));
                deltas[i].Y = unchecked(deltas[i].Y + iup[i].Y - (points[i].Y << 16));
            }
        }
    }

    private static bool InterpolateDeltas(ReadOnlySpan<TtPoint> points, ReadOnlySpan<byte> flags, ReadOnlySpan<ushort> contours, Span<TtPoint> output)
    {
        int pointIx = 0;
        foreach (ushort endValue in contours)
        {
            int end = endValue;
            int first = pointIx;
            while (pointIx <= end)
            {
                if (pointIx >= flags.Length)
                {
                    return false;
                }
                if ((flags[pointIx] & PointFlag.HasDelta) != 0)
                {
                    break;
                }
                pointIx++;
            }
            if (pointIx > end)
            {
                continue;
            }
            int firstDelta = pointIx;
            int curDelta = pointIx;
            pointIx++;
            while (pointIx <= end)
            {
                if (pointIx >= flags.Length)
                {
                    return false;
                }
                if ((flags[pointIx] & PointFlag.HasDelta) != 0)
                {
                    if (!Interpolate(points, output, curDelta + 1, pointIx - 1, curDelta, pointIx))
                    {
                        return false;
                    }
                    curDelta = pointIx;
                }
                pointIx++;
            }
            if (curDelta == firstDelta)
            {
                if (!Shift(points, output, first, end, curDelta))
                {
                    return false;
                }
            }
            else
            {
                if (!Interpolate(points, output, curDelta + 1, end, curDelta, firstDelta))
                {
                    return false;
                }
                if (firstDelta > 0 && !Interpolate(points, output, first, firstDelta - 1, curDelta, firstDelta))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static bool Shift(ReadOnlySpan<TtPoint> points, Span<TtPoint> output, int start, int end, int refIx)
    {
        if (refIx >= points.Length || refIx >= output.Length)
        {
            return false;
        }
        int dx = unchecked(output[refIx].X - (points[refIx].X << 16));
        int dy = unchecked(output[refIx].Y - (points[refIx].Y << 16));
        if (dx == 0 && dy == 0)
        {
            return true;
        }
        // out_points.get_mut(start..ref) and (ref + 1..=end)
        if (start > refIx || refIx + 1 > end + 1 || end + 1 > output.Length)
        {
            return false;
        }
        for (int i = start; i <= end; i++)
        {
            if (i != refIx)
            {
                ref TtPoint o = ref output[i];
                o.X = unchecked(o.X + dx);
                o.Y = unchecked(o.Y + dy);
            }
        }
        return true;
    }

    private static bool Interpolate(ReadOnlySpan<TtPoint> points, Span<TtPoint> output, int start, int end, int ref1, int ref2)
    {
        if (start > end)
        {
            return true;
        }
        if (ref1 >= points.Length || ref2 >= points.Length || ref1 >= output.Length || ref2 >= output.Length
            || end >= points.Length || end >= output.Length)
        {
            return false;
        }
        InterpolateAxis(points, output, start, end, ref1, ref2, true);
        InterpolateAxis(points, output, start, end, ref1, ref2, false);
        return true;
    }

    private static void InterpolateAxis(ReadOnlySpan<TtPoint> points, Span<TtPoint> output, int start, int end, int ref1, int ref2, bool x)
    {
        int C(ReadOnlySpan<TtPoint> p, int i) => x ? p[i].X : p[i].Y;
        int O(Span<TtPoint> p, int i) => x ? p[i].X : p[i].Y;
        if (C(points, ref1) > C(points, ref2))
        {
            (ref1, ref2) = (ref2, ref1);
        }
        int in1 = C(points, ref1) << 16, in2 = C(points, ref2) << 16;
        int out1 = O(output, ref1), out2 = O(output, ref2);
        if (in1 != in2 || out1 == out2)
        {
            int scale = in1 != in2 ? HintMath.Div(unchecked(out2 - out1), unchecked(in2 - in1)) : 0;
            int d1 = unchecked(out1 - in1), d2 = unchecked(out2 - in2);
            for (int i = start; i <= end; i++)
            {
                int o = C(points, i) << 16;
                if (o <= in1)
                {
                    o = unchecked(o + d1);
                }
                else if (o >= in2)
                {
                    o = unchecked(o + d2);
                }
                else
                {
                    o = unchecked(out1 + HintMath.Mul(unchecked(o - in1), scale));
                }
                if (x)
                {
                    output[i].X = o;
                }
                else
                {
                    output[i].Y = o;
                }
            }
        }
    }
}
