// Port of hb-aat-layout-common.hh: the AAT apply context, lookup tables, (extended) state tables and
// the state-table driver. The per-subtable glyph sets and class caches of the C++ accelerators are
// pre-filters only (they never change results) and are not ported, except where a set changes the
// result (the kerx format 2/6 left/right glyph sets, see Kerx.cs).
using HarfBuzz.OT.Layout;
using HarfBuzz.OT.Shape;

namespace HarfBuzz.OT.Aat;

internal static class AatConst
{
    public const uint DeletedGlyph = 0xFFFF;
    public const int MaxContextLength = 64;
    public const int MaxSubtables = 1024;

    // enum Class
    public const uint ClassEndOfText = 0;
    public const uint ClassOutOfBounds = 1;
    public const uint ClassDeletedGlyph = 2;
    public const uint ClassEndOfLine = 3;

    public const int StateStartOfText = 0;

    /// <summary>The DontAdvance flag shared by every state-machine subtable.</summary>
    public const ushort DontAdvance = 0x4000;

    /// <summary><c>HB_BUFFER_SCRATCH_FLAG_AAT_HAS_DELETED</c>.</summary>
    public const ScratchFlags AatHasDeleted = ScratchFlags.Shaper0;
}

/// <summary>
/// <c>hb_sanitize_context_t</c> for the AAT tables: range checks relative to <see cref="Data"/>, with the
/// same max-ops accounting. Offsets are byte positions in <see cref="Data"/>.
/// </summary>
internal ref struct AatSanitizer
{
    public const int MaxOpsMax = 0x3FFFFFFF;
    private const int MaxOpsFactor = 64;
    private const int MaxOpsMin = 16384;

    public readonly ReadOnlySpan<byte> Data;
    public int Start;
    public int End;
    public int MaxOps;
    public readonly uint NumGlyphs;

    public AatSanitizer(ReadOnlySpan<byte> data, uint numGlyphs, bool applying)
    {
        Data = data;
        Start = 0;
        End = data.Length;
        NumGlyphs = numGlyphs;
        long m = (long)data.Length * MaxOpsFactor;
        MaxOps = applying ? MaxOpsMax : (int)Math.Clamp(m, MaxOpsMin, MaxOpsMax);
    }

    public readonly int Length => End - Start;

    /// <summary><c>check_range (base, len)</c>.</summary>
    public bool CheckRange(long p, long len)
    {
        if (p < Start || p - Start > Length || len < 0 || End - p < len)
        {
            return false;
        }
        long ops = MaxOps - len;
        MaxOps = ops < int.MinValue ? int.MinValue : (int)ops;
        return MaxOps > 0;
    }

    /// <summary><c>check_range (base, a, b)</c> with overflow check.</summary>
    public bool CheckRange(long p, long a, long b)
    {
        long m = a * b;
        return a >= 0 && b >= 0 && m <= uint.MaxValue && CheckRange(p, m);
    }

    public bool CheckArray(long p, long count, int itemSize) => CheckRange(p, count, itemSize);

    public bool CheckArray(long p, long a, long b, int itemSize)
    {
        long m = a * b;
        return a >= 0 && b >= 0 && m <= uint.MaxValue && CheckRange(p, itemSize, m);
    }

    /// <summary><c>hb_sanitize_with_object_t</c>: limits checks to [<paramref name="start"/>, start + length) (or the whole blob for -1).</summary>
    public void SetObject(int start, long length)
    {
        Start = 0;
        End = Data.Length;
        if (start < 0)
        {
            return;
        }
        if (start < Start || End <= start)
        {
            Start = End = 0;
            return;
        }
        Start = start;
        End = start + (int)Math.Min(End - start, length);
    }

    public void ResetObject()
    {
        Start = 0;
        End = Data.Length;
    }
}

/// <summary><c>AAT::Lookup&lt;T&gt;</c> over a value size of 2 or 4 bytes (formats 0, 2, 4, 6, 8 and 10).</summary>
internal static class AatLookup
{
    private static uint ReadValue(ReadOnlySpan<byte> t, int o, int valueSize) => valueSize == 4 ? R.U32(t, o) : R.U16(t, o);

    /// <summary><c>VarSizedBinSearchArrayOf::get_length</c>.</summary>
    private static int BinSearchLength(ReadOnlySpan<byte> t, int header, int terminationWords)
    {
        int unitSize = R.U16(t, header);
        int nUnits = R.U16(t, header + 2);
        if (nUnits == 0)
        {
            return 0;
        }
        int last = header + 10 + ((nUnits - 1) * unitSize);
        for (int i = 0; i < terminationWords; i++)
        {
            if (R.U16(t, last + (2 * i)) != 0xFFFF)
            {
                return nUnits;
            }
        }
        return nUnits - 1;
    }

    /// <summary>
    /// <c>get_value</c>: the byte position of the value for <paramref name="glyph"/>, or -1. Format 10 has no
    /// addressable value (it returns -1, like the C++ pointer API).
    /// </summary>
    public static int GetValue(ReadOnlySpan<byte> t, int lookup, uint glyph, uint numGlyphs, int valueSize)
    {
        switch (R.U16(t, lookup))
        {
            case 0:
                return glyph >= numGlyphs ? -1 : lookup + 2 + ((int)glyph * valueSize);
            case 2:
            {
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int n = BinSearchLength(t, header, 2);
                int seg = BSearchSegment(t, header + 10, unitSize, n, glyph);
                return seg < 0 ? -1 : seg + 4;
            }
            case 4:
            {
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int n = BinSearchLength(t, header, 2);
                int seg = BSearchSegment(t, header + 10, unitSize, n, glyph);
                if (seg < 0)
                {
                    return -1;
                }
                uint last = R.U16(t, seg), first = R.U16(t, seg + 2);
                if (!(first <= glyph && glyph <= last))
                {
                    return -1;
                }
                return lookup + R.U16(t, seg + 4) + ((int)(glyph - first) * valueSize);
            }
            case 6:
            {
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int n = BinSearchLength(t, header, 1);
                int lo = 0, hi = n - 1;
                int bytes = header + 10;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    int e = bytes + (mid * unitSize);
                    uint g = R.U16(t, e);
                    if (glyph < g)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph > g)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return e + 2;
                    }
                }
                return -1;
            }
            case 8:
            {
                uint first = R.U16(t, lookup + 2);
                uint count = R.U16(t, lookup + 4);
                return first <= glyph && glyph - first < count ? lookup + 6 + ((int)(glyph - first) * valueSize) : -1;
            }
            default:
                return -1;
        }
    }

    private static int BSearchSegment(ReadOnlySpan<byte> t, int bytes, int unitSize, int n, uint glyph)
    {
        int lo = 0, hi = n - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int e = bytes + (mid * unitSize);
            uint last = R.U16(t, e), first = R.U16(t, e + 2);
            if (glyph < first)
            {
                hi = mid - 1;
            }
            else if (glyph > last)
            {
                lo = mid + 1;
            }
            else
            {
                return e;
            }
        }
        return -1;
    }

    public static bool TryGetValue(ReadOnlySpan<byte> t, int lookup, uint glyph, uint numGlyphs, int valueSize, out uint value)
    {
        int o = GetValue(t, lookup, glyph, numGlyphs, valueSize);
        if (o < 0)
        {
            value = 0;
            return false;
        }
        value = ReadValue(t, o, valueSize);
        return true;
    }

    /// <summary><c>get_value_or_null</c> (also handles format 10).</summary>
    public static uint GetValueOrNull(ReadOnlySpan<byte> t, int lookup, uint glyph, uint numGlyphs, int valueSize)
    {
        if (R.U16(t, lookup) == 10)
        {
            int size = R.U16(t, lookup + 2);
            uint first = R.U16(t, lookup + 4);
            uint count = R.U16(t, lookup + 6);
            if (!(first <= glyph && glyph - first < count))
            {
                return 0;
            }
            int p = lookup + 8 + ((int)(glyph - first) * size);
            uint v = 0;
            for (int i = 0; i < size; i++)
            {
                v = (v << 8) | R.U8(t, p + i);
            }
            return v;
        }
        return TryGetValue(t, lookup, glyph, numGlyphs, valueSize, out uint value) ? value : 0;
    }

    /// <summary><c>get_class</c>.</summary>
    public static uint GetClass(ReadOnlySpan<byte> t, int lookup, uint glyph, uint numGlyphs, uint outOfRange) =>
        TryGetValue(t, lookup, glyph, numGlyphs, 2, out uint v) ? v : outOfRange;

    /// <summary>
    /// Whether <c>collect_glyphs</c> would add <paramref name="glyph"/> (the kerx left/right glyph sets).
    /// Segments are assumed sorted and disjoint, as the C++ assumes for its exact path.
    /// </summary>
    public static bool Covers(ReadOnlySpan<byte> t, int lookup, uint glyph, uint numGlyphs)
    {
        switch (R.U16(t, lookup))
        {
            case 0:
                return glyph < numGlyphs;
            case 2:
            case 4:
            {
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int n = BinSearchLength(t, header, 2);
                int seg = BSearchSegment(t, header + 10, unitSize, n, glyph);
                return seg >= 0 && R.U16(t, seg + 2) != AatConst.DeletedGlyph;
            }
            case 6:
                return glyph != AatConst.DeletedGlyph && GetValue(t, lookup, glyph, numGlyphs, 2) >= 0;
            case 8:
            case 10:
            {
                int o = R.U16(t, lookup) == 8 ? 2 : 4;
                uint first = R.U16(t, lookup + o);
                uint count = R.U16(t, lookup + o + 2);
                return count != 0 && first != AatConst.DeletedGlyph && first <= glyph && glyph - first < count;
            }
            default:
                return false;
        }
    }

    /// <summary><c>Lookup&lt;T&gt;::sanitize (c)</c> (and <c>sanitize (c, base)</c>, which only differs for offset values).</summary>
    public static bool Sanitize(ref AatSanitizer c, int lookup, int valueSize, bool allowFormat10 = true)
    {
        ReadOnlySpan<byte> t = c.Data;
        if (!c.CheckRange(lookup, 2))
        {
            return false;
        }
        switch (R.U16(t, lookup))
        {
            case 0:
                return c.CheckArray(lookup + 2, c.NumGlyphs, valueSize);
            case 2:
                return SanitizeBinSearch(ref c, lookup + 2, 4 + valueSize, 2);
            case 4:
            {
                if (!SanitizeBinSearch(ref c, lookup + 2, 6, 2))
                {
                    return false;
                }
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int n = BinSearchLength(t, header, 2);
                for (int i = 0; i < n; i++)
                {
                    int seg = header + 10 + (i * unitSize);
                    if (!c.CheckRange(seg, 6))
                    {
                        return false;
                    }
                    uint last = R.U16(t, seg), first = R.U16(t, seg + 2);
                    if (first > last)
                    {
                        return false;
                    }
                    if (!c.CheckArray(lookup + R.U16(t, seg + 4), last - first + 1, valueSize))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 6:
                return SanitizeBinSearch(ref c, lookup + 2, 2 + valueSize, 1);
            case 8:
                return c.CheckRange(lookup, 6) && c.CheckArray(lookup + 6, R.U16(t, lookup + 4), valueSize);
            case 10:
            {
                if (!allowFormat10)
                {
                    return false;
                }
                int size = R.U16(t, lookup + 2);
                return c.CheckRange(lookup, 8) && size is >= 1 and <= 4 && c.CheckRange(lookup + 8, (long)R.U16(t, lookup + 6) * size);
            }
            default:
                return true;
        }
    }

    /// <summary>
    /// The value walk of <c>Lookup&lt;T&gt;::sanitize (c, base)</c> for offset values: calls
    /// <paramref name="check"/> on every value position of a lookup that passed <see cref="Sanitize"/>,
    /// and fails on the first value that fails.
    /// </summary>
    public static bool ForEachValue(ref AatSanitizer c, int lookup, int valueSize, long arg, ValueCheck check)
    {
        ReadOnlySpan<byte> t = c.Data;
        switch (R.U16(t, lookup))
        {
            case 0:
                for (uint g = 0; g < c.NumGlyphs; g++)
                {
                    if (!check(ref c, lookup + 2 + ((int)g * valueSize), arg))
                    {
                        return false;
                    }
                }
                return true;
            case 2:
            case 6:
            {
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                bool segments = R.U16(t, lookup) == 2;
                int n = BinSearchLength(t, header, segments ? 2 : 1);
                for (int i = 0; i < n; i++)
                {
                    if (!check(ref c, header + 10 + (i * unitSize) + (segments ? 4 : 2), arg))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 4:
            {
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int n = BinSearchLength(t, header, 2);
                for (int i = 0; i < n; i++)
                {
                    int seg = header + 10 + (i * unitSize);
                    int values = lookup + R.U16(t, seg + 4);
                    int count = R.U16(t, seg) - R.U16(t, seg + 2) + 1;
                    for (int k = 0; k < count; k++)
                    {
                        if (!check(ref c, values + (k * valueSize), arg))
                        {
                            return false;
                        }
                    }
                }
                return true;
            }
            case 8:
            {
                int count = R.U16(t, lookup + 4);
                for (int k = 0; k < count; k++)
                {
                    if (!check(ref c, lookup + 6 + (k * valueSize), arg))
                    {
                        return false;
                    }
                }
                return true;
            }
            default:
                return true;
        }
    }

    /// <summary>The per-value sanitizer of <see cref="ForEachValue"/>.</summary>
    public delegate bool ValueCheck(ref AatSanitizer c, int value, long arg);

    private static bool SanitizeBinSearch(ref AatSanitizer c, int header, int itemSize, int terminationWords)
    {
        if (!c.CheckRange(header, 10))
        {
            return false;
        }
        int unitSize = R.U16(c.Data, header);
        int nUnits = R.U16(c.Data, header + 2);
        if (itemSize > unitSize)
        {
            return false;
        }
        return c.CheckRange(header + 10, nUnits, unitSize);
    }
}

/// <summary><c>AAT::ClassTable&lt;HBUCHAR&gt;</c>: firstGlyph, then a 16-bit counted array of 8- or 16-bit classes.</summary>
internal static class AatClassTable
{
    public static uint GetClass(ReadOnlySpan<byte> t, int table, uint glyph, uint outOfRange, int itemSize)
    {
        uint i = glyph - R.U16(t, table);
        uint len = R.U16(t, table + 2);
        if (i >= len)
        {
            return outOfRange;
        }
        return itemSize == 1 ? R.U8(t, table + 4 + (int)i) : R.U16(t, table + 4 + ((int)i * 2));
    }

    /// <summary>Whether <c>collect_glyphs</c> would add <paramref name="glyph"/> (class not CLASS_OUT_OF_BOUNDS).</summary>
    public static bool Covers(ReadOnlySpan<byte> t, int table, uint glyph, int itemSize) =>
        glyph - R.U16(t, table) < R.U16(t, table + 2) && GetClass(t, table, glyph, AatConst.ClassOutOfBounds, itemSize) != AatConst.ClassOutOfBounds;

    public static bool Sanitize(ref AatSanitizer c, int table, int itemSize) =>
        c.CheckRange(table, 4) && c.CheckArray(table + 4, R.U16(c.Data, table + 2), itemSize);
}

/// <summary>
/// <c>AAT::StateTable&lt;Types, Extra&gt;</c>: the header of an (extended) state table at <see cref="Base"/>,
/// with absolute positions of its class table, state array and entry table.
/// </summary>
internal readonly struct StateTable
{
    public readonly int Base;
    public readonly bool Extended;
    public readonly uint NClasses;
    public readonly int ClassTable;
    public readonly int StateArray;
    public readonly int EntryTable;
    public readonly int EntrySize;
    public readonly int StateArrayOffset;

    public StateTable(ReadOnlySpan<byte> t, int @base, bool extended, int entryDataSize)
    {
        Base = @base;
        Extended = extended;
        EntrySize = 4 + entryDataSize;
        if (extended)
        {
            NClasses = R.U32(t, @base);
            ClassTable = @base + (int)Math.Min(R.U32(t, @base + 4), int.MaxValue / 2);
            StateArrayOffset = (int)Math.Min(R.U32(t, @base + 8), int.MaxValue / 2);
            EntryTable = @base + (int)Math.Min(R.U32(t, @base + 12), int.MaxValue / 2);
        }
        else
        {
            NClasses = R.U16(t, @base);
            ClassTable = @base + R.U16(t, @base + 2);
            StateArrayOffset = R.U16(t, @base + 4);
            EntryTable = @base + R.U16(t, @base + 6);
        }
        StateArray = @base + StateArrayOffset;
    }

    public int HeaderSize => Extended ? 16 : 8;

    public int StateItemSize => Extended ? 2 : 1;

    /// <summary><c>new_state</c>.</summary>
    public int NewState(uint newState) =>
        Extended ? (int)newState : NClasses == 0 ? 0 : ((int)newState - StateArrayOffset) / (int)NClasses;

    /// <summary><c>get_class</c>.</summary>
    public uint GetClass(ReadOnlySpan<byte> t, uint glyph, uint numGlyphs, ushort[]? cache = null)
    {
        if (cache is not null && MappingCache.TryGet(cache, 0, glyph, out uint cached))
        {
            return cached;
        }
        if (glyph == AatConst.DeletedGlyph)
        {
            return AatConst.ClassDeletedGlyph;
        }
        uint klass = Extended
            ? AatLookup.GetClass(t, ClassTable, glyph, numGlyphs, AatConst.ClassOutOfBounds)
            : AatClassTable.GetClass(t, ClassTable, glyph, AatConst.ClassOutOfBounds, 1);
        if (cache is not null)
        {
            MappingCache.Set(cache, 0, glyph, klass);
        }
        return klass;
    }

    /// <summary><c>get_entry</c>: the byte position of the entry for (<paramref name="state"/>, <paramref name="klass"/>).</summary>
    public int GetEntry(ReadOnlySpan<byte> t, int state, uint klass)
    {
        if (klass >= NClasses)
        {
            klass = AatConst.ClassOutOfBounds;
        }
        long idx = ((long)state * NClasses) + klass;
        uint entry = Extended ? R.U16(t, (int)Math.Clamp(StateArray + (idx * 2), int.MinValue, int.MaxValue))
                              : R.U8(t, (int)Math.Clamp(StateArray + idx, int.MinValue, int.MaxValue));
        return (int)Math.Min(EntryTable + ((long)entry * EntrySize), int.MaxValue);
    }

    public static ushort NewStateField(ReadOnlySpan<byte> t, int entry) => R.U16(t, entry);

    public static ushort Flags(ReadOnlySpan<byte> t, int entry) => R.U16(t, entry + 2);

    /// <summary><c>StateTable::sanitize</c>; <paramref name="numEntries"/> is the number of entries reachable.</summary>
    public bool Sanitize(ref AatSanitizer c, out uint numEntries)
    {
        numEntries = 0;
        ReadOnlySpan<byte> t = c.Data;
        if (!(c.CheckRange(Base, HeaderSize) && NClasses >= 4))
        {
            return false;
        }
        bool classOk = Extended ? AatLookup.Sanitize(ref c, ClassTable, 2) : AatClassTable.Sanitize(ref c, ClassTable, 1);
        if (!classOk)
        {
            return false;
        }
        long numClasses = NClasses;
        int itemSize = StateItemSize;
        if (numClasses * itemSize > uint.MaxValue)
        {
            return false;
        }
        long rowStride = numClasses * itemSize;
        int minState = 0, maxState = 0;
        uint entries = 0;
        int statePos = 0, stateNeg = 0;
        uint entry = 0;
        while (minState < stateNeg || statePos <= maxState)
        {
            if (minState < stateNeg)
            {
                long numNegStates = -(long)minState;
                if (numNegStates * numClasses > uint.MaxValue)
                {
                    return false;
                }
                if (!c.CheckRange(StateArray - (numNegStates * rowStride), numNegStates, rowStride))
                {
                    return false;
                }
                if ((c.MaxOps -= stateNeg - minState) <= 0)
                {
                    return false;
                }
                long stop = -(numNegStates * numClasses);
                for (long p = 0; stop < p; p--)
                {
                    entries = Math.Max(entries, ReadState(t, p - 1) + 1u);
                }
                stateNeg = minState;
            }
            if (statePos <= maxState)
            {
                if (!c.CheckRange(StateArray, (long)maxState + 1, rowStride))
                {
                    return false;
                }
                if ((c.MaxOps -= maxState - statePos + 1) <= 0)
                {
                    return false;
                }
                if (((long)maxState + 1) * numClasses > uint.MaxValue)
                {
                    return false;
                }
                long stop = ((long)maxState + 1) * numClasses;
                for (long p = (long)statePos * numClasses; p < stop; p++)
                {
                    entries = Math.Max(entries, ReadState(t, p) + 1u);
                }
                statePos = maxState + 1;
            }
            if (!c.CheckArray(EntryTable, entries, EntrySize))
            {
                return false;
            }
            if ((c.MaxOps -= (int)(entries - entry)) <= 0)
            {
                return false;
            }
            for (uint p = entry; p < entries; p++)
            {
                int newState = NewState(R.U16(t, EntryTable + ((int)p * EntrySize)));
                minState = Math.Min(minState, newState);
                maxState = Math.Max(maxState, newState);
            }
            entry = entries;
        }
        numEntries = entries;
        return true;
    }

    private uint ReadState(ReadOnlySpan<byte> t, long index) =>
        Extended ? R.U16(t, (int)(StateArray + (index * 2))) : R.U8(t, (int)(StateArray + index));
}

/// <summary><c>hb_aat_map_t::range_flags_t</c>.</summary>
internal readonly record struct AatRangeFlags(uint Flags, uint ClusterFirst, uint ClusterLast)
{
    public int Cmp(uint cluster) => cluster < ClusterFirst ? -1 : cluster <= ClusterLast ? 0 : +1;
}

/// <summary><c>AAT::hb_aat_apply_context_t</c>.</summary>
internal ref struct AatApplyContext
{
    public readonly ShapePlan Plan;
    public readonly Font Font;
    public readonly Face Face;
    public readonly Buffer Buffer;
    /// <summary>The table blob (morx, mort, kerx or kern), also the sanitizer's data.</summary>
    public AatSanitizer Sanitizer;
    public ReadOnlySpan<byte> AnkrTable;
    public readonly Gdef Gdef;
    public readonly bool HasGlyphClasses;
    public ReadOnlySpan<AatRangeFlags> RangeFlags;
    public bool HasRangeFlags;
    public uint SubtableFlags;
    public bool BufferIsReversed;
    public readonly uint NumGlyphs;
    /// <summary>The buffer glyphs for the subtable skip tests (morx only), or null to scan the buffer.</summary>
    public AatBufferGlyphs? BufferGlyphs;
    public GlyphSet? FirstSet;
    public GlyphSet? SecondSet;
    /// <summary>The subtable's <see cref="AatSubtableAccel.ClassCache"/>, or null.</summary>
    public ushort[]? ClassCache;
    public bool SecondSetGates;

    public AatApplyContext(ShapePlan plan, Font font, Buffer buffer, ReadOnlySpan<byte> table)
    {
        Plan = plan;
        Font = font;
        Face = font.Face;
        Buffer = buffer;
        NumGlyphs = (uint)font.Face.GlyphCount;
        Sanitizer = new AatSanitizer(table, NumGlyphs, applying: true);
        Gdef = font.Face.Ot.Gdef;
        HasGlyphClasses = Gdef.HasGlyphClasses;
    }

    public readonly ReadOnlySpan<byte> Table => Sanitizer.Data;

    /// <summary><c>buffer_intersects_machine</c>.</summary>
    public readonly bool BufferIntersectsMachine() =>
        FirstSet is not null && (BufferGlyphs is { } g ? g.Intersects(FirstSet, Buffer) : AatBufferGlyphs.ScanIntersects(FirstSet, Buffer));

    /// <summary><c>buffer_intersects_second</c>.</summary>
    public readonly bool BufferIntersectsSecond() =>
        !SecondSetGates || (BufferGlyphs is { } g ? g.Intersects(SecondSet!, Buffer) : AatBufferGlyphs.ScanIntersects(SecondSet!, Buffer));

    private readonly void Collect(uint glyph)
    {
        if (BufferGlyphs is { Using: true } g)
        {
            g.Add(glyph);
        }
    }

    /// <summary>
    /// <c>hb_buffer_t::move_to</c>, refusing positions past the end, which HarfBuzz only asserts against:
    /// malformed ligature or insertion actions can ask for them.
    /// </summary>
    public readonly bool MoveTo(int i)
    {
        Buffer buffer = Buffer;
        if (i < 0 || i > buffer.OutLen + (buffer.Len - buffer.Idx))
        {
            return false;
        }
        return buffer.MoveTo(i);
    }

    public void ReverseBuffer()
    {
        Buffer.Reverse();
        BufferIsReversed = !BufferIsReversed;
    }

    /// <summary><c>output_glyphs</c>: outputs <paramref name="count"/> 16-bit glyphs from the table at <paramref name="glyphs"/>.</summary>
    public bool OutputGlyphs(int count, int glyphs)
    {
        Buffer buffer = Buffer;
        ReadOnlySpan<byte> t = Table;
        for (int i = 0; i < count; i++)
        {
            Collect(R.U16(t, glyphs + (2 * i)));
        }
        for (int i = 0; i < count; i++)
        {
            uint glyph = R.U16(t, glyphs + (2 * i));
            bool atEndOfText = buffer.Idx == buffer.Len;
            if (atEndOfText && !buffer.OutputGlyph(glyph))
            {
                return false;
            }
            ref GlyphInfo info = ref (atEndOfText ? ref buffer.Prev() : ref buffer.Cur());
            if (glyph == AatConst.DeletedGlyph)
            {
                buffer.ScratchFlags |= AatConst.AatHasDeleted;
                GlyphInfoProps.SetAatDeleted(ref info);
            }
            else if (HasGlyphClasses)
            {
                info.GlyphProps = Gdef.GetGlyphProps(glyph);
            }
            if (!atEndOfText && !buffer.OutputGlyph(glyph))
            {
                return false;
            }
        }
        return true;
    }

    public bool ReplaceGlyph(uint glyph)
    {
        Buffer buffer = Buffer;
        if (glyph == AatConst.DeletedGlyph)
        {
            buffer.ScratchFlags |= AatConst.AatHasDeleted;
            GlyphInfoProps.SetAatDeleted(ref buffer.Cur());
        }
        Collect(glyph);
        if (HasGlyphClasses)
        {
            buffer.Cur().GlyphProps = Gdef.GetGlyphProps(glyph);
        }
        return buffer.ReplaceGlyph(glyph);
    }

    public bool DeleteGlyph()
    {
        Buffer buffer = Buffer;
        buffer.ScratchFlags |= AatConst.AatHasDeleted;
        GlyphInfoProps.SetAatDeleted(ref buffer.Cur());
        Collect(AatConst.DeletedGlyph);
        return buffer.ReplaceGlyph(AatConst.DeletedGlyph);
    }

    public void ReplaceGlyphInplace(int i, uint glyph)
    {
        Buffer buffer = Buffer;
        buffer.Info[i].Codepoint = glyph;
        if (glyph == AatConst.DeletedGlyph)
        {
            buffer.ScratchFlags |= AatConst.AatHasDeleted;
            GlyphInfoProps.SetAatDeleted(ref buffer.Info[i]);
        }
        Collect(glyph);
        if (HasGlyphClasses)
        {
            buffer.Info[i].GlyphProps = Gdef.GetGlyphProps(glyph);
        }
    }

    /// <summary>
    /// The range-flags lookup shared by <c>StateTableDriver::drive</c> and <c>NoncontextualSubtable::apply</c>:
    /// whether the subtable is enabled for the glyph's cluster.
    /// </summary>
    public readonly bool RangeEnabled(ref int lastRange, uint cluster)
    {
        ReadOnlySpan<AatRangeFlags> ranges = RangeFlags;
        int range = lastRange;
        int dir = ranges[range].Cmp(cluster);
        if (dir != 0)
        {
            range += dir;
            if ((uint)range >= (uint)ranges.Length || ranges[range].Cmp(cluster) != 0)
            {
                range = BSearch(ranges, cluster, lastRange);
            }
        }
        lastRange = range;
        return (ranges[range].Flags & SubtableFlags) != 0;
    }

    private static int BSearch(ReadOnlySpan<AatRangeFlags> ranges, uint cluster, int notFound)
    {
        int lo = 0, hi = ranges.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int c = ranges[mid].Cmp(cluster);
            if (c < 0)
            {
                hi = mid - 1;
            }
            else if (c > 0)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return notFound;
    }
}

/// <summary>The <c>driver_context_t</c> of a state-machine subtable.</summary>
internal interface IAatDriverContext : AatCollect.IEntryPredicates
{
    bool InPlace { get; }

    void Transition(ref AatApplyContext c, in StateTable machine, int entry);
}

/// <summary><c>AAT::StateTableDriver</c>.</summary>
internal static class StateTableDriver
{
    public static void Drive<TContext>(in StateTable machine, ref TContext dc, ref AatApplyContext ac)
        where TContext : struct, IAatDriverContext
    {
        Buffer buffer = ac.Buffer;
        ReadOnlySpan<byte> t = ac.Table;
        uint numGlyphs = ac.NumGlyphs;
        if (!dc.InPlace)
        {
            buffer.ClearOutput();
        }
        int state = AatConst.StateStartOfText;
        int lastRange = ac.HasRangeFlags && ac.RangeFlags.Length > 1 ? 0 : -1;
        bool startStateSafeToBreakEot = !dc.IsActionable(t, machine.GetEntry(t, AatConst.StateStartOfText, AatConst.ClassEndOfText));
        for (buffer.Idx = 0; buffer.Successful;)
        {
            uint klass = buffer.Idx < buffer.Len ? machine.GetClass(t, buffer.Cur().Codepoint, numGlyphs, ac.ClassCache) : AatConst.ClassEndOfText;
        resume:
            int entry = machine.GetEntry(t, state, klass);
            ushort flags = StateTable.Flags(t, entry);
            int nextState = machine.NewState(StateTable.NewStateField(t, entry));
            bool isNotEpsilonTransition = (flags & AatConst.DontAdvance) == 0;
            bool isNotActionable = !dc.IsActionable(t, entry);
            if (lastRange >= 0)
            {
                bool enabled;
                if (buffer.Idx < buffer.Len)
                {
                    enabled = ac.RangeEnabled(ref lastRange, buffer.Cur().Cluster);
                }
                else
                {
                    enabled = (ac.RangeFlags[lastRange].Flags & ac.SubtableFlags) != 0;
                }
                if (!enabled)
                {
                    if (buffer.Idx == buffer.Len)
                    {
                        break;
                    }
                    state = AatConst.StateStartOfText;
                    buffer.NextGlyph();
                    continue;
                }
            }
            else
            {
                bool isNullTransition = state == AatConst.StateStartOfText && nextState == AatConst.StateStartOfText &&
                    startStateSafeToBreakEot && isNotActionable && isNotEpsilonTransition;
                if (isNullTransition)
                {
                    uint oldKlass = klass;
                    do
                    {
                        dc.Transition(ref ac, machine, entry);
                        if (buffer.Idx == buffer.Len || !buffer.Successful)
                        {
                            break;
                        }
                        buffer.NextGlyph();
                        klass = buffer.Idx < buffer.Len ? machine.GetClass(t, buffer.Cur().Codepoint, numGlyphs, ac.ClassCache) : AatConst.ClassEndOfText;
                    }
                    while (klass == oldKlass);
                    if (buffer.Idx == buffer.Len || !buffer.Successful)
                    {
                        break;
                    }
                    goto resume;
                }
            }

            bool isSafeToBreak = isNotActionable && IsSafeToBreak2(t, machine, ref dc, state, klass, flags, nextState) &&
                !dc.IsActionable(t, machine.GetEntry(t, state, AatConst.ClassEndOfText));
            if (!isSafeToBreak && buffer.BacktrackLen > 0 && buffer.Idx < buffer.Len)
            {
                buffer.UnsafeToBreakFromOutBuffer(buffer.BacktrackLen - 1, buffer.Idx + 1);
            }
            dc.Transition(ref ac, machine, entry);
            state = nextState;
            if (buffer.Idx == buffer.Len)
            {
                break;
            }
            if (isNotEpsilonTransition)
            {
                buffer.NextGlyph();
            }
            else if (buffer.MaxOps-- <= 0)
            {
                buffer.Successful = false;
                break;
            }
        }
        if (!dc.InPlace)
        {
            buffer.Sync();
        }
    }

    private static bool IsSafeToBreak2<TContext>(ReadOnlySpan<byte> t, in StateTable machine, ref TContext dc, int state, uint klass, ushort flags, int nextState)
        where TContext : struct, IAatDriverContext
    {
        if (state == AatConst.StateStartOfText)
        {
            return true;
        }
        if ((flags & AatConst.DontAdvance) != 0 && nextState == AatConst.StateStartOfText)
        {
            return true;
        }
        int wouldbe = machine.GetEntry(t, AatConst.StateStartOfText, klass);
        return !dc.IsActionable(t, wouldbe) &&
            nextState == machine.NewState(StateTable.NewStateField(t, wouldbe)) &&
            (flags & AatConst.DontAdvance) == (StateTable.Flags(t, wouldbe) & AatConst.DontAdvance);
    }
}
