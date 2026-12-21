// Port of hb-ot-layout-common.hh (Coverage, ClassDef, Device, ScriptList/LangSys, FeatureList,
// FeatureVariations, LookupList) and hb-ot-layout-gdef-table.hh / OT/Layout/GDEF/GDEF.hh.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarfBuzz.OT.Var;

namespace HarfBuzz.OT.Layout;

internal static class LookupFlag
{
    public const uint RightToLeft = 0x0001;
    public const uint IgnoreBaseGlyphs = 0x0002;
    public const uint IgnoreLigatures = 0x0004;
    public const uint IgnoreMarks = 0x0008;
    public const uint IgnoreFlags = 0x000E;
    public const uint UseMarkFilteringSet = 0x0010;
    public const uint MarkAttachmentType = 0xFF00;
}

internal static class GlyphPropsFlags
{
    public const ushort BaseGlyph = 0x02;
    public const ushort Ligature = 0x04;
    public const ushort Mark = 0x08;
    public const ushort Substituted = 0x10;
    public const ushort Ligated = 0x20;
    public const ushort Multiplied = 0x40;
    public const ushort Preserve = Substituted | Ligated | Multiplied;
}

/// <summary>
/// <c>hb_ot_layout_mapping_cache_t</c> (<c>hb_cache_t&lt;16, 8, 8&gt;</c>): a lock-free glyph → small value
/// cache of 256 16-bit entries, each holding the glyph's high 8 bits and an 8-bit value. Entries are
/// written in one aligned 16-bit store, so threads sharing a face see either a valid entry or a miss.
/// A lookup subtable's caches are consecutive 256-entry blocks of one array (<see cref="LookupInfo.SubtableCaches"/>).
/// </summary>
internal static class MappingCache
{
    public const int Size = 256;
    public const uint MaxValue = 255;
    private const ushort Empty = 0xFFFF;

    public static ushort[] Create(int blocks, int extra = 0)
    {
        var values = new ushort[(blocks * Size) + extra];
        values.AsSpan(0, blocks * Size).Fill(Empty);
        return values;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGet(ushort[] cache, int block, uint key, out uint value)
    {
        uint v = cache[(block * Size) + (int)(key & (Size - 1))];
        value = v & MaxValue;
        return ((key >> 16) | ((v >> 8) ^ (key >> 8)) | (v == Empty ? 1u : 0u)) == 0;
    }

    /// <summary>Whether block 0 holds <see cref="MaxValue"/> (not covered) for <paramref name="key"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCachedMiss(ushort[] cache, uint key) =>
        key < 0xFF00 && cache[(int)(key & (Size - 1))] == (ushort)(key | MaxValue); // keys from 0xFF00 would read Empty as a miss

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Set(ushort[] cache, int block, uint key, uint value)
    {
        if (((key >> 16) | (value >> 8)) != 0)
        {
            return;
        }
        cache[(block * Size) + (int)(key & (Size - 1))] = (ushort)(((key >> 8) << 8) | value);
    }
}

/// <summary>
/// The bytes of a table, for tables read on every glyph: a span over them costs two loads, where
/// <see cref="ReadOnlyMemory{T}.Span"/> checks the kind of its backing object on every access.
/// </summary>
internal readonly struct TableBytes
{
    private readonly byte[] _array;
    private readonly int _start;
    public readonly int Length;

    public TableBytes(ReadOnlyMemory<byte> table)
    {
        if (MemoryMarshal.TryGetArray(table, out ArraySegment<byte> segment) && segment.Array is not null)
        {
            _array = segment.Array;
            _start = segment.Offset;
            Length = segment.Count;
        }
        else
        {
            _array = table.ToArray();
            _start = 0;
            Length = _array.Length;
        }
    }

    public ReadOnlySpan<byte> Span
    {
        // SAFETY: _start and Length describe a range inside _array (an ArraySegment's or the whole copy),
        // fixed at construction; the array is never resized.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_array), (nint)(uint)_start), Length);
    }
}

internal static class Coverage
{
    public const int NotCovered = -1;

    /// <summary><c>get_coverage (glyph, cache)</c> with a <see cref="MappingCache"/> block.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Get(ReadOnlySpan<byte> t, int offset, uint glyph, ushort[]? cache, int block)
    {
        if (cache is null)
        {
            return Get(t, offset, glyph);
        }
        if (MappingCache.TryGet(cache, block, glyph, out uint v))
        {
            return v < MappingCache.MaxValue ? (int)v : NotCovered;
        }
        return GetAndCache(t, offset, glyph, cache, block);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GetAndCache(ReadOnlySpan<byte> t, int offset, uint glyph, ushort[] cache, int block)
    {
        int index = Get(t, offset, glyph);
        if (index == NotCovered)
        {
            MappingCache.Set(cache, block, glyph, MappingCache.MaxValue);
        }
        else if ((uint)index < MappingCache.MaxValue)
        {
            MappingCache.Set(cache, block, glyph, (uint)index);
        }
        return index;
    }

    public static int Get(ReadOnlySpan<byte> t, int offset, uint glyph)
    {
        if (offset <= 0)
        {
            return NotCovered;
        }
        return R.U16(t, offset) switch
        {
            1 => GetFormat1<SmallTypes>(t, offset, glyph),
            2 => GetFormat2<SmallTypes>(t, offset, glyph),
            3 => GetFormat1<MediumTypes>(t, offset, glyph),
            4 => GetFormat2<MediumTypes>(t, offset, glyph),
            _ => NotCovered,
        };
    }

    /// <summary><c>CoverageFormat1_3::get_coverage</c>: format, count, sorted glyph ids.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetFormat1<T>(ReadOnlySpan<byte> t, int offset, uint glyph)
        where T : ILayoutTypes
    {
        int size = T.Size;
        int glyphs = offset + 2 + size;
        int lo = 0, hi = (int)T.U(t, offset + 2) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint g = T.U(t, glyphs + (mid * size));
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
                return R.Has(t, glyphs + (mid * size), size) ? mid : NotCovered;
            }
        }
        return NotCovered;
    }

    /// <summary><c>CoverageFormat2_4::get_coverage</c>: format, count, ranges of (first, last, start coverage index).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetFormat2<T>(ReadOnlySpan<byte> t, int offset, uint glyph)
        where T : ILayoutTypes
    {
        int size = T.Size;
        int records = offset + 2 + size, recordSize = 3 * size;
        int lo = 0, hi = (int)T.U(t, offset + 2) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int rec = records + (mid * recordSize);
            uint start = T.U(t, rec), end = T.U(t, rec + size);
            if (glyph < start)
            {
                hi = mid - 1;
            }
            else if (glyph > end)
            {
                lo = mid + 1;
            }
            else
            {
                // HarfBuzz: start > end ranges never match (bsearch over sorted ranges).
                return R.Has(t, rec, recordSize) ? (int)(T.U(t, rec + (2 * size)) + (glyph - start)) : NotCovered;
            }
        }
        return NotCovered;
    }

    /// <summary>Adds the coverage's glyphs to <paramref name="digest"/>.</summary>
    public static void CollectDigest(ReadOnlySpan<byte> t, int offset, ref SetDigest digest)
    {
        if (offset <= 0)
        {
            return;
        }
        switch (R.U16(t, offset))
        {
            case 1:
                CollectDigestFormat1<SmallTypes>(t, offset, ref digest);
                break;
            case 2:
                CollectDigestFormat2<SmallTypes>(t, offset, ref digest);
                break;
            case 3:
                CollectDigestFormat1<MediumTypes>(t, offset, ref digest);
                break;
            case 4:
                CollectDigestFormat2<MediumTypes>(t, offset, ref digest);
                break;
            default:
                break;
        }
    }

    private static void CollectDigestFormat1<T>(ReadOnlySpan<byte> t, int offset, ref SetDigest digest)
        where T : ILayoutTypes
    {
        int size = T.Size;
        int count = (int)T.U(t, offset + 2);
        for (int i = 0; i < count; i++)
        {
            digest.Add(T.U(t, offset + 2 + size + (i * size)));
        }
    }

    private static void CollectDigestFormat2<T>(ReadOnlySpan<byte> t, int offset, ref SetDigest digest)
        where T : ILayoutTypes
    {
        int size = T.Size;
        int count = (int)T.U(t, offset + 2);
        for (int i = 0; i < count; i++)
        {
            int rec = offset + 2 + size + (i * 3 * size);
            uint s = T.U(t, rec), e = T.U(t, rec + size);
            if (s <= e)
            {
                digest.AddRange(s, e);
            }
        }
    }
}

internal static class ClassDef
{
    /// <summary><c>get_class (glyph, cache)</c> with a <see cref="MappingCache"/> block.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Get(ReadOnlySpan<byte> t, int offset, uint glyph, ushort[]? cache, int block)
    {
        if (cache is null)
        {
            return Get(t, offset, glyph);
        }
        if (MappingCache.TryGet(cache, block, glyph, out uint v))
        {
            return v;
        }
        return GetAndCache(t, offset, glyph, cache, block);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint GetAndCache(ReadOnlySpan<byte> t, int offset, uint glyph, ushort[] cache, int block)
    {
        uint klass = Get(t, offset, glyph);
        MappingCache.Set(cache, block, glyph, klass);
        return klass;
    }

    /// <summary><c>ClassDef::cost</c>: what a lookup costs (1 for formats 1/3, the binary search depth for formats 2/4).</summary>
    public static uint Cost(ReadOnlySpan<byte> t, int offset)
    {
        if (offset <= 0)
        {
            return 0;
        }
        return R.U16(t, offset) switch
        {
            1 or 3 => 1,
            2 => (uint)(32 - System.Numerics.BitOperations.LeadingZeroCount((uint)R.U16(t, offset + 2))),
            4 => (uint)(32 - System.Numerics.BitOperations.LeadingZeroCount(R.U24(t, offset + 2))),
            _ => 0,
        };
    }

    public static uint Get(ReadOnlySpan<byte> t, int offset, uint glyph)
    {
        if (offset <= 0)
        {
            return 0;
        }
        return R.U16(t, offset) switch
        {
            1 => GetFormat1<SmallTypes>(t, offset, glyph),
            2 => GetFormat2<SmallTypes>(t, offset, glyph),
            3 => GetFormat1<MediumTypes>(t, offset, glyph),
            4 => GetFormat2<MediumTypes>(t, offset, glyph),
            _ => 0,
        };
    }

    /// <summary><c>ClassDefFormat1_3::get_class</c>: format, start glyph, count, <c>Types::HBUINT</c> class values.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetFormat1<T>(ReadOnlySpan<byte> t, int offset, uint glyph)
        where T : ILayoutTypes
    {
        int size = T.Size;
        uint start = T.U(t, offset + 2);
        uint count = T.U(t, offset + 2 + size);
        uint i = glyph - start;
        return i < count ? T.U(t, offset + 2 + (2 * size) + ((int)i * size)) : 0u;
    }

    /// <summary><c>ClassDefFormat2_4::get_class</c>: format, count, ranges of (first, last, 16-bit class).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetFormat2<T>(ReadOnlySpan<byte> t, int offset, uint glyph)
        where T : ILayoutTypes
    {
        int size = T.Size;
        int records = offset + 2 + size, recordSize = (2 * size) + 2;
        int lo = 0, hi = (int)T.U(t, offset + 2) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int rec = records + (mid * recordSize);
            uint s = T.U(t, rec), e = T.U(t, rec + size);
            if (glyph < s)
            {
                hi = mid - 1;
            }
            else if (glyph > e)
            {
                lo = mid + 1;
            }
            else
            {
                return R.U16(t, rec + (2 * size));
            }
        }
        return 0;
    }
}

/// <summary>Device and VariationIndex tables.</summary>
internal static class Device
{
    private static int HintingDelta(ReadOnlySpan<byte> t, int d, uint ppem, int scale)
    {
        if (ppem == 0)
        {
            return 0;
        }
        uint startSize = R.U16(t, d), endSize = R.U16(t, d + 2);
        uint f = R.U16(t, d + 4);
        if (f < 1 || f > 3 || ppem < startSize || ppem > endSize)
        {
            return 0;
        }
        uint s = ppem - startSize;
        uint word = R.U16(t, d + 6 + ((int)(s >> (int)(4 - f)) * 2));
        uint bits = word >> (int)(16 - (((s & ((1u << (int)(4 - f)) - 1)) + 1) << (int)f));
        uint mask = 0xFFFFu >> (int)(16 - (1 << (int)f));
        int delta = (int)(bits & mask);
        if ((uint)delta >= ((mask + 1) >> 1))
        {
            delta -= (int)(mask + 1);
        }
        if (delta == 0)
        {
            return 0;
        }
        return (int)(delta * (long)scale / ppem);
    }

    private static float VariationDelta(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore, float[]? scalars)
    {
        uint outer = R.U16(t, d), inner = R.U16(t, d + 2);
        return ItemVariationStore.GetDelta(gdef, varStore, outer, inner, font.Coords, scalars);
    }

    /// <summary>The x delta of a Device or VariationIndex table; <paramref name="scalars"/> is a region scalar cache of <paramref name="varStore"/>.</summary>
    public static int GetXDelta(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore, float[]? scalars = null)
    {
        if (d <= 0)
        {
            return 0;
        }
        switch (R.U16(t, d + 4))
        {
            case 1 or 2 or 3:
                return HintingDelta(t, d, font.XPpem, font.XScale);
            case 0x8000:
                return !font.HasNonzeroCoords ? 0 : font.EmScalefX(VariationDelta(t, d, font, gdef, varStore, scalars));
            default:
                return 0;
        }
    }

    /// <inheritdoc cref="GetXDelta"/>
    public static int GetYDelta(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore, float[]? scalars = null)
    {
        if (d <= 0)
        {
            return 0;
        }
        switch (R.U16(t, d + 4))
        {
            case 1 or 2 or 3:
                return HintingDelta(t, d, font.YPpem, font.YScale);
            case 0x8000:
                return !font.HasNonzeroCoords ? 0 : font.EmScalefY(VariationDelta(t, d, font, gdef, varStore, scalars));
            default:
                return 0;
        }
    }

    public static float GetXDeltaF(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore) =>
        R.U16(t, d + 4) == 0x8000
            ? (!font.HasNonzeroCoords ? 0f : VariationDelta(t, d, font, gdef, varStore, null) * font.XMultF)
            : GetXDelta(t, d, font, gdef, varStore);

    public static float GetYDeltaF(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore) =>
        R.U16(t, d + 4) == 0x8000
            ? (!font.HasNonzeroCoords ? 0f : VariationDelta(t, d, font, gdef, varStore, null) * font.YMultF)
            : GetYDelta(t, d, font, gdef, varStore);
}

/// <summary>GDEF accelerator (<c>GDEF::accelerator_t</c>).</summary>
internal sealed class Gdef
{
    private readonly TableBytes _table;
    private readonly int _glyphClassDef;
    private readonly int _markAttachClassDef;
    private readonly int _markGlyphSets;
    public readonly int VarStore;
    public readonly int MarkGlyphSetCount;

    /// <summary>The AttachList's offset in <see cref="Table"/> (0 = none; attachList2 when set).</summary>
    public readonly int AttachList;

    /// <summary>The LigCaretList's offset in <see cref="Table"/> (0 = none; ligCaretList2 when set).</summary>
    public readonly int LigCaretList;

    /// <summary><see cref="LigCaretList"/> is a beyond-64k LigCaretList2 (32-bit coverage offset, 24-bit count and offsets).</summary>
    public readonly bool LigCaretListMedium;

    public Gdef(Face face)
    {
        ReadOnlyMemory<byte> table = face.ReferenceTable(new Tag(OtTags.Gdef));
        ReadOnlySpan<byte> t = table.Span;
        if (R.U16(t, 0) != 1 || t.Length < 12 || !LayoutSanitize.SanitizeGdef(t) || IsBlocklisted(t.Length, face))
        {
            table = ReadOnlyMemory<byte>.Empty;
            t = default;
        }
        _table = new TableBytes(table);
        uint version = R.U32(t, 0);
        _glyphClassDef = R.U16(t, 4);
        AttachList = R.U16(t, 6);
        LigCaretList = R.U16(t, 8);
        _markAttachClassDef = R.U16(t, 10);
        _markGlyphSets = version >= 0x00010002 ? R.U16(t, 12) : 0;
        VarStore = version >= 0x00010003 ? (int)R.U32(t, 14) : 0;
        if (version >= 0x00010004)
        {
            // Beyond 64k: 32-bit offsets that replace the 16-bit ones when set; LigCaretList2 is LigCaretList<MediumTypes>.
            static int Offset2(ReadOnlySpan<byte> t, int at, int fallback) => R.U32(t, at) is var o and not 0 ? (int)Math.Min(o, int.MaxValue) : fallback;
            _glyphClassDef = Offset2(t, 18, _glyphClassDef);
            AttachList = Offset2(t, 22, AttachList);
            if (R.U32(t, 26) != 0)
            {
                LigCaretList = Offset2(t, 26, LigCaretList);
                LigCaretListMedium = true;
            }
            _markAttachClassDef = Offset2(t, 30, _markAttachClassDef);
            _markGlyphSets = Offset2(t, 34, _markGlyphSets);
        }
        MarkGlyphSetCount = _markGlyphSets > 0 && R.U16(t, _markGlyphSets) == 1 ? R.U16(t, _markGlyphSets + 2) : 0;
        _markSetBits = new ulong[MarkGlyphSetCount][];
        _markSetMin = new uint[MarkGlyphSetCount];
        for (int i = 0; i < MarkGlyphSetCount; i++)
        {
            int cov = (int)R.U32(t, _markGlyphSets + 4 + (i * 4));
            _markSetBits[i] = BuildMarkSetBits(t, cov == 0 ? 0 : _markGlyphSets + cov, out _markSetMin[i]);
        }
    }

    // GDEF::accelerator_t::mark_glyph_set_bitmaps: each set's coverage collected into a bit vector over its
    // [min, max] glyph extent when that is under 512 glyphs wide (hb_min_max_t, then hb_bit_vector_t), else
    // null and the coverage is searched (the digest pre-filter never changes that answer). Collection ignores
    // ranges with first > last and does not require sorted records, so on broken tables this differs from a
    // binary search exactly as upstream's does. A set with no glyphs gets an empty vector.
    private readonly ulong[]?[] _markSetBits;
    private readonly uint[] _markSetMin;

    private static ulong[]? BuildMarkSetBits(ReadOnlySpan<byte> t, int cov, out uint min)
    {
        min = 0;
        if (cov == 0)
        {
            return [];
        }
        uint format = R.U16(t, cov);
        int w = format is 3 or 4 ? 3 : 2;
        if (format is not (1 or 2 or 3 or 4))
        {
            return [];
        }
        bool ranges = format is 2 or 4;
        int count = (int)(w == 3 ? R.U24(t, cov + 2) : R.U16(t, cov + 2));
        int start = cov + 2 + w, stride = ranges ? (w * 2) + w : w;
        uint lo = uint.MaxValue, hi = 0;
        for (int i = 0; i < count; i++)
        {
            int at = start + (i * stride);
            uint a = w == 3 ? R.U24(t, at) : R.U16(t, at);
            uint b = !ranges ? a : w == 3 ? R.U24(t, at + 3) : R.U16(t, at + 2);
            if (a <= b)
            {
                lo = Math.Min(lo, a);
                hi = Math.Max(hi, b);
            }
        }
        if (lo == uint.MaxValue)
        {
            return [];
        }
        if (hi - lo >= 512)
        {
            return null;
        }
        min = lo;
        var bits = new ulong[((hi - lo) / 64) + 1];
        for (int i = 0; i < count; i++)
        {
            int at = start + (i * stride);
            uint a = w == 3 ? R.U24(t, at) : R.U16(t, at);
            uint b = !ranges ? a : w == 3 ? R.U24(t, at + 3) : R.U16(t, at + 2);
            for (uint g = a; g <= b && g >= a; g++)
            {
                bits[(g - lo) >> 6] |= 1UL << (int)((g - lo) & 63);
            }
        }
        return bits;
    }

    public ReadOnlySpan<byte> Table
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _table.Span;
    }

    public bool HasData => _table.Length != 0;

    public bool HasGlyphClasses => _glyphClassDef != 0;

    /// <summary>The glyph ClassDef's offset in <see cref="Table"/> (0 = none).</summary>
    public int GlyphClassDef => _glyphClassDef;

    public uint GetGlyphClass(uint glyph) => ClassDef.Get(Table, _glyphClassDef, glyph);

    // glyph → glyph props cache (GDEF::accelerator_t::glyph_props_cache): 256 entries of (glyph << 16) | props
    // for glyphs below 65536, written in one aligned 32-bit store so threads sharing the face see either a valid
    // entry or a miss. All ones is empty: props never reach 0xFFFF (the low byte is 0, 2, 4 or 8).
    private readonly uint[] _propsCache = CreatePropsCache();

    private static uint[] CreatePropsCache()
    {
        var cache = new uint[256];
        cache.AsSpan().Fill(uint.MaxValue);
        return cache;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort GetGlyphProps(uint glyph)
    {
        uint v = _propsCache[glyph & 0xFF];
        if ((v >> 16) == glyph && v != uint.MaxValue)
        {
            return (ushort)v;
        }
        return GetGlyphPropsAndCache(glyph);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ushort GetGlyphPropsAndCache(uint glyph)
    {
        ushort props = GetGlyphPropsUncached(glyph);
        if (glyph <= 0xFFFF)
        {
            _propsCache[glyph & 0xFF] = (glyph << 16) | props;
        }
        return props;
    }

    private ushort GetGlyphPropsUncached(uint glyph)
    {
        ReadOnlySpan<byte> t = Table;
        switch (ClassDef.Get(t, _glyphClassDef, glyph))
        {
            case 1:
                return GlyphPropsFlags.BaseGlyph;
            case 2:
                return GlyphPropsFlags.Ligature;
            case 3:
                return (ushort)(GlyphPropsFlags.Mark | (ClassDef.Get(t, _markAttachClassDef, glyph) << 8));
            default:
                return 0;
        }
    }

    public bool MarkSetCovers(uint setIndex, uint glyph)
    {
        ReadOnlySpan<byte> t = Table;
        if (setIndex >= MarkGlyphSetCount)
        {
            return false;
        }
        ulong[]? bits = _markSetBits[setIndex];
        if (bits is not null)
        {
            uint d = glyph - _markSetMin[setIndex];
            return d < (uint)bits.Length * 64 && (bits[d >> 6] & (1UL << (int)(d & 63))) != 0;
        }
        int cov = (int)R.U32(t, _markGlyphSets + 4 + ((int)setIndex * 4));
        return cov != 0 && Coverage.Get(t, _markGlyphSets + cov, glyph) != Coverage.NotCovered;
    }

    public uint SanitizeLookupProps(uint props)
    {
        if ((props & LookupFlag.UseMarkFilteringSet) != 0 && (props >> 16) >= MarkGlyphSetCount)
        {
            props &= ~LookupFlag.UseMarkFilteringSet;
        }
        return props;
    }

    private static bool IsBlocklisted(int gdefLength, Face face)
    {
        int gsub = face.Table(OtTags.Gsub).Length, gpos = face.Table(OtTags.Gpos).Length;
        return (gdefLength, gsub, gpos) switch
        {
            (442, 2874, 42038) or (430, 2874, 40662) or (442, 2874, 39116) or (430, 2874, 39374) or (490, 3046, 41638)
            or (478, 3046, 41902) or (898, 12554, 46470) or (910, 12566, 47732) or (928, 23298, 59332) or (940, 23310, 60732)
            or (964, 23836, 60072) or (976, 23832, 61456) or (994, 24474, 60336) or (1006, 24470, 61740) or (1006, 24576, 61346)
            or (1018, 24572, 62828) or (1006, 24576, 61352) or (1018, 24572, 62834) or (832, 7324, 47162) or (844, 7302, 45474)
            or (180, 13054, 7254) or (192, 12638, 7254) or (192, 12690, 7254) or (188, 248, 3852) or (188, 264, 3426)
            or (1058, 47032, 11818) or (1046, 47030, 12600) or (1058, 71796, 16770) or (1046, 71790, 17862) or (1046, 71788, 17112)
            or (1058, 71794, 17514) or (1330, 109904, 57938) or (1330, 109904, 58972) or (1004, 59092, 14836) or (588, 5078, 14418)
            or (588, 5078, 14238) or (894, 17162, 33960) or (894, 17154, 34472) or (816, 7868, 17052) or (816, 7868, 17138) => true,
            _ => false,
        };
    }
}

/// <summary>A resolved lookup: type (extension resolved per subtable), props and subtable offsets.</summary>
internal sealed class LookupInfo
{
    public int Type;
    public uint Props;
    public int[] Subtables = [];
    public int[] SubtableTypes = [];

    /// <summary>Glyphs each subtable's first-glyph coverage may contain (<c>hb_accelerate_subtables_context_t</c>).</summary>
    public SetDigest[] SubtableDigests = [];

    /// <summary>The union of <see cref="SubtableDigests"/>.</summary>
    public SetDigest Digest;

    /// <summary>
    /// Glyphs that can be the second glyph a subtable matches (<c>digest_second</c>, from each subtable's
    /// <c>collect_second_glyphs</c>; full for single-glyph subtables). A lookup whose second glyphs are not in
    /// the buffer cannot apply, only set unsafe-to-concat flags, so it is skipped unless those are produced.
    /// </summary>
    public SetDigest DigestSecond;

    /// <summary>
    /// Per-subtable <see cref="MappingCache"/> blocks (the accelerator's <c>external_cache</c>, created for the
    /// first <see cref="GsubGpos.MaxCachedSubtables"/> subtables), null for subtables without one. Shared by every thread shaping with the face.
    /// </summary>
    public ushort[]?[] SubtableCaches = [];

    /// <summary>
    /// Second-glyph digests per set of the cached LigatureSubstFormat1 subtables (one per ligature set; the
    /// <c>seconds</c> digest of <c>LigatureSubstFormat1::external_cache_t</c>, kept per set) and
    /// PairPosFormat1 subtables (one per pair set, <c>PairPosFormat1::external_cache_t::pair_sets</c>).
    /// A glyph outside the digest cannot be the second glyph of any entry of the set.
    /// </summary>
    public SetDigest[]?[] SetDigests = [];

    /// <summary>The above per subtable in one array, for the apply loop (one bounds check per subtable).</summary>
    public SubtableAccel[] Accels = [];

    /// <summary>
    /// Whether one of the cached subtables uses a class cache in the glyphs' syllable byte while the lookup is
    /// applied forward: the (Chain)ContextFormat2 subtable with the costliest class definitions
    /// (<c>subtable_cache_user_idx</c>), marked in its <see cref="ContextCache"/>.
    /// </summary>
    public bool HasCacheUser;
}

/// <summary>What the apply loop needs of a lookup subtable: its first-glyph digest, offset, type and caches.</summary>
internal readonly record struct SubtableAccel(SetDigest Digest, int Offset, int Type, ushort[]? Cache, SetDigest[]? SetDigests, SubtableKind Kind);

/// <summary>
/// A subtable's lookup type and format resolved when its lookup is loaded, so applying it is one dispatch
/// (<c>hb_accelerate_subtables_context_t::apply_to&lt;Format&gt;</c>); S/M are the 16-bit and beyond-64k formats.
/// </summary>
internal enum SubtableKind : byte
{
    None,
    SingleSubst1S, SingleSubst2S, SingleSubst1M, SingleSubst2M,
    MultipleSubstS, MultipleSubstM,
    AlternateSubstS, AlternateSubstM,
    LigatureSubstS, LigatureSubstM,
    ReverseChainS, ReverseChainM,
    Context1S, Context2S, Context3S, Context1M, Context2M, Context3M,
    ChainContext1S, ChainContext2S, ChainContext3, ChainContext1M, ChainContext2M,
    SinglePos1S, SinglePos2S, SinglePos1M, SinglePos2M,
    PairPos1S, PairPos2S, PairPos1M, PairPos2M,
    CursivePosS, CursivePosM,
    MarkBasePosS, MarkBasePosM,
    MarkLigPosS, MarkLigPosM,
    MarkMarkPosS, MarkMarkPosM,
}

/// <summary>
/// The cache array of a (Chain)ContextFormat2 subtable: its <see cref="MappingCache"/> blocks (coverage and input
/// classes; for chains also lookahead and backtrack classes), then a flag set when the subtable is its lookup's syllable-byte cache user,
/// then one 64-bit digest per rule set (four entries each): the input classes its rules accept at the first position
/// after the current glyph, one bit per class modulo 64 (<c>hb_ot_layout_ruleset_digest_t</c>), all ones when a rule
/// has a single input glyph. Kept in one array so applying other subtables costs nothing extra.
/// </summary>
internal static class ContextCache
{
    public const int ContextBlocks = 2;
    public const int ChainBlocks = 4;

    public static ushort[] Create(int blocks, ReadOnlySpan<ulong> ruleSetDigests)
    {
        int head = blocks * MappingCache.Size;
        ushort[] cache = MappingCache.Create(blocks, 1 + (ruleSetDigests.Length * 4));
        for (int i = 0; i < ruleSetDigests.Length; i++)
        {
            Unsafe.WriteUnaligned(ref Unsafe.As<ushort, byte>(ref cache[head + 1 + (i * 4)]), ruleSetDigests[i]);
        }
        return cache;
    }

    public static void SetCacheUser(ushort[] cache, int blocks) => cache[blocks * MappingCache.Size] = 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCacheUser([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] ushort[]? cache, int blocks) => cache is not null && cache[blocks * MappingCache.Size] != 0;

    /// <summary>The digest of rule set <paramref name="klass"/>, all ones when unknown.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong RuleSetDigest(ushort[]? cache, int blocks, uint klass)
    {
        if (cache is null)
        {
            return ulong.MaxValue;
        }
        int at = (blocks * MappingCache.Size) + 1 + ((int)klass * 4);
        if (klass >= (uint)(cache.Length - (blocks * MappingCache.Size) - 1) / 4)
        {
            return ulong.MaxValue;
        }
        return Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ushort, byte>(ref cache[at]));
    }
}

/// <summary>The GSUB/GPOS common header (<c>GSUBGPOS</c>) with script, feature and lookup lists.</summary>
internal sealed class GsubGpos
{
    public const int NoFeatureIndex = 0xFFFF;
    public const uint NoVariationsIndex = 0xFFFFFFFF;

    public readonly bool IsGsub;
    private readonly TableBytes _table;
    public readonly uint Version;
    public readonly int ScriptList;
    public readonly int FeatureList;
    public readonly int LookupList;
    public readonly int FeatureVariations;

    /// <summary>The size of the LookupList's lookup offsets: 2, or 4 for a version 1.2 LookupList2.</summary>
    public readonly int LookupOffsetSize = 2;
    private readonly LookupInfo?[] _lookups;

    public GsubGpos(Face face, bool gsub)
        : this(Sanitized(face.ReferenceTable(new Tag(gsub ? OtTags.Gsub : OtTags.Gpos)), gsub), gsub)
    {
    }

    /// <summary><c>GSUBGPOS::accelerator_t</c> sanitizes the table (with <c>lazy_some_gpos</c>); a failing table is empty.</summary>
    private static ReadOnlyMemory<byte> Sanitized(ReadOnlyMemory<byte> table, bool gsub) =>
        LayoutSanitize.SanitizeGsubGpos(table.Span, gsub) ? table : ReadOnlyMemory<byte>.Empty;

    /// <summary>A GSUB/GPOS table over raw bytes (also used for synthesized fallback lookups).</summary>
    public GsubGpos(ReadOnlyMemory<byte> table, bool gsub)
    {
        IsGsub = gsub;
        ReadOnlySpan<byte> t = table.Span;
        if (R.U16(t, 0) != 1 || t.Length < 10)
        {
            table = ReadOnlyMemory<byte>.Empty;
            t = default;
        }
        _table = new TableBytes(table);
        Version = R.U32(t, 0);
        ScriptList = R.U16(t, 4);
        FeatureList = R.U16(t, 6);
        LookupList = R.U16(t, 8);
        FeatureVariations = Version >= 0x00010001 ? (int)R.U32(t, 10) : 0;
        if (Version >= 0x00010002)
        {
            // Beyond 64k: 32-bit offsets to the lists replace the 16-bit ones when set; LookupList2's lookup
            // offsets are 32-bit (List16OfOffsetTo<Lookup, HBUINT32>).
            uint scriptList2 = R.U32(t, 14), featureList2 = R.U32(t, 18), lookupList2 = R.U32(t, 22);
            if (scriptList2 != 0)
            {
                ScriptList = (int)Math.Min(scriptList2, int.MaxValue);
            }
            if (featureList2 != 0)
            {
                FeatureList = (int)Math.Min(featureList2, int.MaxValue);
            }
            if (lookupList2 != 0)
            {
                LookupList = (int)Math.Min(lookupList2, int.MaxValue);
                LookupOffsetSize = 4;
            }
        }
        _lookups = new LookupInfo?[LookupCount];
    }

    public ReadOnlySpan<byte> Table
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _table.Span;
    }

    public bool HasData => _table.Length != 0;

    public int LookupCount => LookupList > 0 ? R.U16(Table, LookupList) : 0;

    public int ScriptCount => ScriptList > 0 ? R.U16(Table, ScriptList) : 0;

    public uint ScriptTag(int i) => R.U32(Table, ScriptList + 2 + (i * 6));

    public int ScriptOffset(int i)
    {
        int o = R.U16(Table, ScriptList + 2 + (i * 6) + 4);
        return o == 0 ? 0 : ScriptList + o;
    }

    public int FeatureCount => FeatureList > 0 ? R.U16(Table, FeatureList) : 0;

    public uint FeatureTag(int i) => (uint)i >= (uint)FeatureCount ? 0u : R.U32(Table, FeatureList + 2 + (i * 6));

    public int FeatureOffset(int i)
    {
        if ((uint)i >= (uint)FeatureCount)
        {
            return 0;
        }
        int o = R.U16(Table, FeatureList + 2 + (i * 6) + 4);
        return o == 0 ? 0 : FeatureList + o;
    }

    /// <summary>Finds the script with <paramref name="tag"/>; -1 when missing.</summary>
    public int FindScriptIndex(uint tag)
    {
        int n = ScriptCount;
        int lo = 0, hi = n - 1;
        // ScriptList is sorted; HarfBuzz bsearches it.
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint t = ScriptTag(mid);
            if (tag < t)
            {
                hi = mid - 1;
            }
            else if (tag > t)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    public const int DefaultLanguageIndex = 0xFFFF;

    /// <summary>The LangSys offset for a script index and language index (0xFFFF = default).</summary>
    public int LangSysOffset(int scriptIndex, int languageIndex)
    {
        if (scriptIndex < 0 || scriptIndex >= ScriptCount)
        {
            return 0;
        }
        int s = ScriptOffset(scriptIndex);
        if (s == 0)
        {
            return 0;
        }
        ReadOnlySpan<byte> t = Table;
        if (languageIndex == DefaultLanguageIndex)
        {
            int d = R.U16(t, s);
            return d == 0 ? 0 : s + d;
        }
        int count = R.U16(t, s + 2);
        if (languageIndex >= count)
        {
            return 0;
        }
        int o = R.U16(t, s + 4 + (languageIndex * 6) + 4);
        return o == 0 ? 0 : s + o;
    }

    public int FindLanguageIndex(int scriptIndex, uint tag)
    {
        int s = scriptIndex >= 0 && scriptIndex < ScriptCount ? ScriptOffset(scriptIndex) : 0;
        if (s == 0)
        {
            return -1;
        }
        ReadOnlySpan<byte> t = Table;
        int count = R.U16(t, s + 2);
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint tg = R.U32(t, s + 4 + (mid * 6));
            if (tag < tg)
            {
                hi = mid - 1;
            }
            else if (tag > tg)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    /// <summary>Feature indices of a LangSys (empty when <paramref name="langSys"/> is 0).</summary>
    public void LangSysFeatures(int langSys, out int requiredIndex, List<int> features)
    {
        features.Clear();
        requiredIndex = NoFeatureIndex;
        if (langSys == 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = Table;
        requiredIndex = R.U16(t, langSys + 2);
        int count = R.U16(t, langSys + 4);
        for (int i = 0; i < count; i++)
        {
            features.Add(R.U16(t, langSys + 6 + (i * 2)));
        }
    }

    /// <summary>The Feature table to use for <paramref name="featureIndex"/> under a FeatureVariations record.</summary>
    public int FeatureVariationOffset(int featureIndex, uint variationsIndex)
    {
        if (variationsIndex != NoVariationsIndex && Version >= 0x00010001 && FeatureVariations > 0)
        {
            ReadOnlySpan<byte> t = Table;
            int fv = FeatureVariations;
            uint count = R.U32(t, fv + 4);
            if (variationsIndex < count)
            {
                int subst = (int)R.U32(t, fv + 8 + ((int)variationsIndex * 8) + 4);
                if (subst != 0)
                {
                    subst += fv;
                    int n = R.U16(t, subst + 4);
                    int lo = 0, hi = n - 1;
                    while (lo <= hi)
                    {
                        int mid = (lo + hi) >>> 1;
                        int rec = subst + 6 + (mid * 6);
                        int fi = R.U16(t, rec);
                        if (featureIndex < fi)
                        {
                            hi = mid - 1;
                        }
                        else if (featureIndex > fi)
                        {
                            lo = mid + 1;
                        }
                        else
                        {
                            int o = (int)R.U32(t, rec + 2);
                            return o == 0 ? 0 : subst + o;
                        }
                    }
                }
            }
        }
        return FeatureOffset(featureIndex);
    }

    public void FeatureLookups(int featureIndex, uint variationsIndex, List<int> lookups)
    {
        lookups.Clear();
        int f = FeatureVariationOffset(featureIndex, variationsIndex);
        if (f == 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = Table;
        int count = R.U16(t, f + 2);
        for (int i = 0; i < count; i++)
        {
            lookups.Add(R.U16(t, f + 4 + (i * 2)));
        }
    }

    /// <summary>
    /// The <c>Array32Of&lt;LookupVariationRecord&gt;</c> of FeatureVariations 1.1 (after the
    /// FeatureVariationRecords), or 0 (<c>FeatureVariations::get_lookup_variation_records</c>).
    /// </summary>
    private int LookupVariationRecords
    {
        get
        {
            if (FeatureVariations == 0)
            {
                return 0;
            }
            ReadOnlySpan<byte> t = Table;
            int fv = FeatureVariations;
            uint version = R.U32(t, fv);
            if (version >> 16 != 1 || version < 0x00010001)
            {
                return 0;
            }
            long p = fv + 8 + ((long)R.U32(t, fv + 4) * 8);
            return p + 4 <= t.Length ? (int)p : 0;
        }
    }

    private int[]? _lookupConditions;

    /// <summary>
    /// The distinct non-null conditions of the lookup variation records (absolute offsets), in the
    /// order <c>FeatureVariations::collect_lookup_conditions</c> visits them.
    /// </summary>
    private int[] LookupConditions
    {
        get
        {
            int[]? cached = Volatile.Read(ref _lookupConditions);
            if (cached is not null)
            {
                return cached;
            }
            var result = new List<int>();
            int lvr = LookupVariationRecords;
            if (lvr != 0)
            {
                ReadOnlySpan<byte> t = Table;
                int fv = FeatureVariations;
                uint count = R.U32(t, lvr);
                var visitedTables = new HashSet<uint>();
                var visited = new HashSet<int>();
                for (long i = 0; i < count && lvr + 4 + ((i + 1) * 6) <= t.Length; i++)
                {
                    uint offset = R.U32(t, lvr + 4 + (int)(i * 6) + 2);
                    if (offset == 0 || !visitedTables.Add(offset))
                    {
                        continue;
                    }
                    int flt = FeatureLookupsTable(fv, offset);
                    if (flt == 0)
                    {
                        continue;
                    }
                    uint records = R.U32(t, flt + 6);
                    for (long j = 0; j < records && flt + 10 + ((j + 1) * 8) <= t.Length; j++)
                    {
                        uint c = R.U32(t, flt + 10 + (int)(j * 8));
                        if (c != 0 && (long)flt + c < t.Length && visited.Add(flt + (int)c))
                        {
                            result.Add(flt + (int)c);
                        }
                    }
                }
            }
            Interlocked.CompareExchange(ref _lookupConditions, [.. result], null);
            return _lookupConditions!;
        }
    }

    /// <summary>A FeatureLookupsTable at <paramref name="offset"/> from FeatureVariations, or 0 when it is not version 1.</summary>
    private int FeatureLookupsTable(int fv, uint offset)
    {
        ReadOnlySpan<byte> t = Table;
        long flt = fv + (long)offset;
        if (offset == 0 || flt + 10 > t.Length || R.U16(t, (int)flt) != 1)
        {
            return 0;
        }
        return (int)flt;
    }

    /// <summary>
    /// Which lookup-variation conditions hold at <paramref name="coords"/>, as the shape-plan key
    /// (<c>hb_ot_shape_plan_key_t::lookup_conditions</c>, there a sorted list of the true conditions):
    /// bit i is condition i of <see cref="LookupConditions"/>; past 64 conditions the rest are hashed in.
    /// </summary>
    public ulong LookupConditionState(ReadOnlySpan<int> coords, Gdef gdef)
    {
        int[] conditions = LookupConditions;
        if (conditions.Length == 0)
        {
            return 0;
        }
        ReadOnlySpan<byte> t = Table;
        ulong state = 0;
        for (int i = 0; i < conditions.Length; i++)
        {
            if (ConditionMatches(t, conditions[i], coords, gdef, 0))
            {
                state = i < 64 ? state | (1ul << i) : System.Numerics.BitOperations.RotateLeft(state, 7) ^ (ulong)(i + 1) * 0x9E3779B97F4A7C15ul;
            }
        }
        return state;
    }

    /// <summary>
    /// The lookups of <paramref name="featureIndex"/> under a lookup variation record, sorted and
    /// without duplicates (<c>FeatureVariations::get_lookup_variations</c>); false when no record
    /// names the feature and its lookups are the (possibly substituted) Feature's.
    /// </summary>
    public bool GetLookupVariations(int featureIndex, uint variationsIndex, ReadOnlySpan<int> coords, Gdef gdef, List<int> lookups)
    {
        int lvr = LookupVariationRecords;
        if (lvr == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = Table;
        uint count = R.U32(t, lvr);
        for (long i = 0; i < count && lvr + 4 + ((i + 1) * 6) <= t.Length; i++)
        {
            int rec = lvr + 4 + (int)(i * 6);
            if (R.U16(t, rec) != featureIndex)
            {
                continue;
            }
            lookups.Clear();
            int flt = FeatureLookupsTable(FeatureVariations, R.U32(t, rec + 2));
            if (flt == 0)
            {
                // A null or broken FeatureLookupsTable is the Null table: no default lookups, no records.
                return true;
            }
            if ((R.U16(t, flt + 4) & 1) != 0)
            {
                FeatureLookups(featureIndex, variationsIndex, lookups);
            }
            uint records = R.U32(t, flt + 6);
            for (long j = 0; j < records && flt + 10 + ((j + 1) * 8) <= t.Length; j++)
            {
                int r = flt + 10 + (int)(j * 8);
                uint c = R.U32(t, r);
                if (c != 0 && !ConditionMatches(t, (long)flt + c < t.Length ? flt + (int)c : -1, coords, gdef, 0))
                {
                    continue;
                }
                uint l = R.U32(t, r + 4);
                if (l == 0 || (long)flt + l >= t.Length)
                {
                    continue;
                }
                int list = flt + (int)l;
                int n = R.U16(t, list);
                for (int k = 0; k < n; k++)
                {
                    lookups.Add(R.U16(t, list + 2 + (k * 2)));
                }
            }
            lookups.Sort();
            int w = 0;
            for (int k = 0; k < lookups.Count; k++)
            {
                if (w == 0 || lookups[k] != lookups[w - 1])
                {
                    lookups[w++] = lookups[k];
                }
            }
            lookups.RemoveRange(w, lookups.Count - w);
            return true;
        }
        return false;
    }

    /// <summary>The first FeatureVariations record whose conditions match <paramref name="coords"/>.</summary>
    public uint FindVariationsIndex(ReadOnlySpan<int> coords, Gdef gdef)
    {
        if (FeatureVariations == 0)
        {
            return NoVariationsIndex;
        }
        ReadOnlySpan<byte> t = Table;
        int fv = FeatureVariations;
        uint count = R.U32(t, fv + 4);
        for (uint i = 0; i < count; i++)
        {
            int cs = (int)R.U32(t, fv + 8 + ((int)i * 8));
            if (ConditionSetMatches(t, cs == 0 ? 0 : fv + cs, coords, gdef))
            {
                return i;
            }
        }
        return NoVariationsIndex;
    }

    private static bool ConditionSetMatches(ReadOnlySpan<byte> t, int cs, ReadOnlySpan<int> coords, Gdef gdef)
    {
        if (cs == 0)
        {
            return true;
        }
        int n = R.U16(t, cs);
        for (int i = 0; i < n; i++)
        {
            int c = (int)R.U32(t, cs + 2 + (i * 4));
            if (!ConditionMatches(t, c == 0 ? 0 : cs + c, coords, gdef, 0))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ConditionMatches(ReadOnlySpan<byte> t, int c, ReadOnlySpan<int> coords, Gdef gdef, int depth)
    {
        var deltas = new GdefConditionDeltas(gdef, coords);
        return Conditions.Evaluate(t, c, coords, ref deltas, depth);
    }

    /// <summary>ConditionValue deltas from the GDEF ItemVariationStore (<c>ItemVarStoreInstancer</c>).</summary>
    private readonly ref struct GdefConditionDeltas(Gdef gdef, ReadOnlySpan<int> coords) : IConditionDeltas
    {
        private readonly Gdef _gdef = gdef;
        private readonly ReadOnlySpan<int> _coords = coords;

        public double ConditionDelta(uint varIdx) =>
            _gdef.HasData && _coords.ContainsAnyExcept(0) && varIdx != 0xFFFFFFFF ? ItemVariationStore.GetDeltaDouble(_gdef.Table, _gdef.VarStore, varIdx, _coords) : 0;

        public bool ChargeCondition() => true;
    }

    /// <summary>The resolved lookup at <paramref name="index"/> (cached).</summary>
    public LookupInfo? GetLookup(int index)
    {
        if ((uint)index >= (uint)_lookups.Length)
        {
            return null;
        }
        LookupInfo? info = Volatile.Read(ref _lookups[index]);
        if (info is not null)
        {
            return info;
        }
        info = BuildLookup(index);
        Interlocked.CompareExchange(ref _lookups[index], info, null);
        return _lookups[index];
    }

    private LookupInfo BuildLookup(int index)
    {
        ReadOnlySpan<byte> t = Table;
        int o = (int)Math.Min(LookupOffsetSize == 2 ? R.U16(t, LookupList + 2 + (index * 2)) : R.U32(t, LookupList + 2 + (index * 4)), int.MaxValue / 2);
        var info = new LookupInfo();
        if (o == 0)
        {
            return info;
        }
        int l = LookupList + o;
        info.Type = R.U16(t, l);
        uint flag = R.U16(t, l + 2);
        int count = R.U16(t, l + 4);
        info.Props = flag;
        if ((flag & LookupFlag.UseMarkFilteringSet) != 0)
        {
            info.Props |= (uint)R.U16(t, l + 6 + (count * 2)) << 16;
        }
        int extType = IsGsub ? 7 : 9;
        var subs = new List<int>(count);
        var types = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            int so = R.U16(t, l + 6 + (i * 2));
            int sub = so == 0 ? 0 : l + so;
            int type = info.Type;
            if (type == extType && sub != 0)
            {
                // ExtensionFormat1: format, extensionLookupType, extensionOffset (32-bit).
                if (R.U16(t, sub) == 1)
                {
                    type = R.U16(t, sub + 2);
                    uint ext = R.U32(t, sub + 4);
                    sub = ext == 0 || type == extType ? 0 : sub + (int)ext;
                }
                else
                {
                    sub = 0;
                }
            }
            subs.Add(sub);
            types.Add(type);
        }
        info.Subtables = [.. subs];
        info.SubtableTypes = [.. types];
        info.SubtableDigests = new SetDigest[subs.Count];
        info.SubtableCaches = new ushort[]?[subs.Count];
        info.SetDigests = new SetDigest[]?[subs.Count];
        uint cacheUserCost = 0;
        int cacheUser = -1;
        for (int i = 0; i < subs.Count; i++)
        {
            bool contextual = subs[i] != 0 && (IsGsub ? types[i] is 5 or 6 : types[i] is 7 or 8);
            bool chain = IsGsub ? types[i] == 6 : types[i] == 8;
            int format = SubtableFormat(t, subs[i], types[i], out bool medium);
            bool classes = contextual && format == 2;
            if (i < MaxCachedSubtables)
            {
                info.SubtableCaches[i] = CreateSubtableCache(t, subs[i], types[i]);
                // The ligature/pair set and rule set digests are HarfBuzz's external caches, which only the first
                // ExternalCacheSubtables subtables get; a digest miss can mark other unsafe-to-concat ranges than the
                // full match, so they are part of the output and stop where HarfBuzz's do.
                bool external = i < ExternalCacheSubtables;
                if (external && subs[i] != 0 && format == 1 && (IsGsub ? types[i] == 4 : types[i] == 2))
                {
                    info.SetDigests[i] = (IsGsub, medium) switch
                    {
                        (true, false) => CreateLigatureSetDigests<SmallTypes>(t, subs[i]),
                        (true, true) => CreateLigatureSetDigests<MediumTypes>(t, subs[i]),
                        (false, false) => CreatePairSetDigests<SmallTypes>(t, subs[i]),
                        (false, true) => CreatePairSetDigests<MediumTypes>(t, subs[i]),
                    };
                }
                if (classes)
                {
                    info.SubtableCaches[i] = ContextCache.Create(chain ? ContextCache.ChainBlocks : ContextCache.ContextBlocks,
                        !external ? [] : medium ? CreateRuleSetDigests<MediumTypes>(t, subs[i], chain) : CreateRuleSetDigests<SmallTypes>(t, subs[i], chain));
                }
            }
            if (classes)
            {
                // cache_cost: the class definitions the subtable looks glyphs up in for every match.
                int lsize = medium ? 4 : 2; // Types::LOffset
                uint cost = chain
                    ? ClassDef.Cost(t, LOff(t, subs[i], 2 + (2 * lsize), lsize)) + ClassDef.Cost(t, LOff(t, subs[i], 2 + (3 * lsize), lsize))
                    : ClassDef.Cost(t, LOff(t, subs[i], 2 + lsize, lsize));
                if (cost > cacheUserCost)
                {
                    cacheUser = i;
                    cacheUserCost = cost;
                }
            }
            info.SubtableDigests[i] = SubtableDigest(t, subs[i], types[i]);
            info.Digest.Union(info.SubtableDigests[i]);
            // A subtable whose first glyphs are empty never applies and adds no second glyphs.
            if (info.SubtableDigests[i].MayIntersect(SetDigest.Full))
            {
                SetDigest second = SecondDigest(t, subs[i], types[i]);
                info.DigestSecond.Union(second);
            }
        }
        info.Accels = new SubtableAccel[subs.Count];
        for (int i = 0; i < subs.Count; i++)
        {
            info.Accels[i] = new SubtableAccel(info.SubtableDigests[i], subs[i], types[i], info.SubtableCaches[i], info.SetDigests[i],
                subs[i] == 0 ? SubtableKind.None : KindOf(IsGsub, types[i], R.U16(t, subs[i])));
        }
        // HarfBuzz gives the syllable-byte cache to the costliest subtable even beyond the cached ones; without a
        // cache array to mark, that subtable applies uncached (the same output).
        if (cacheUser >= 0 && info.SubtableCaches[cacheUser] is { } userCache)
        {
            ContextCache.SetCacheUser(userCache, IsGsub ? (info.SubtableTypes[cacheUser] == 6 ? ContextCache.ChainBlocks : ContextCache.ContextBlocks)
                : (info.SubtableTypes[cacheUser] == 8 ? ContextCache.ChainBlocks : ContextCache.ContextBlocks));
            info.HasCacheUser = true;
        }
        return info;
    }

    // ---- Second glyphs (collect_second_glyphs). These mirror how this port's apply code reads each
    // subtable, so the digest covers every glyph that its second match can be; anything unusual is full.

    private static int Off(ReadOnlySpan<byte> t, int baseOffset, int at)
    {
        int o = R.U16(t, baseOffset + at);
        return o == 0 ? 0 : baseOffset + o;
    }

    /// <summary>A <c>Types::LOffsetTo</c> of <paramref name="size"/> bytes (2 or 4); 0 when null.</summary>
    private static int LOff(ReadOnlySpan<byte> t, int baseOffset, int at, int size) =>
        size == 2 ? Off(t, baseOffset, at) : LT.LOff<MediumTypes>(t, baseOffset, at);

    /// <summary>
    /// The format of a subtable as its 16-bit counterpart (1–3), and whether it is the beyond-64k (MediumTypes)
    /// variant; 0 for a null subtable or an unknown format.
    /// </summary>
    private static SubtableKind KindOf(bool gsub, int type, int format) => (gsub ? type : type + 100, format) switch
    {
        (1, 1) => SubtableKind.SingleSubst1S, (1, 2) => SubtableKind.SingleSubst2S, (1, 3) => SubtableKind.SingleSubst1M, (1, 4) => SubtableKind.SingleSubst2M,
        (2, 1) => SubtableKind.MultipleSubstS, (2, 2) => SubtableKind.MultipleSubstM,
        (3, 1) => SubtableKind.AlternateSubstS, (3, 2) => SubtableKind.AlternateSubstM,
        (4, 1) => SubtableKind.LigatureSubstS, (4, 2) => SubtableKind.LigatureSubstM,
        (8, 1) => SubtableKind.ReverseChainS, (8, 2) => SubtableKind.ReverseChainM,
        (5 or 107, 1) => SubtableKind.Context1S, (5 or 107, 2) => SubtableKind.Context2S, (5 or 107, 3) => SubtableKind.Context3S,
        (5 or 107, 4) => SubtableKind.Context1M, (5 or 107, 5) => SubtableKind.Context2M, (5 or 107, 6) => SubtableKind.Context3M,
        (6 or 108, 1) => SubtableKind.ChainContext1S, (6 or 108, 2) => SubtableKind.ChainContext2S, (6 or 108, 3) => SubtableKind.ChainContext3,
        (6 or 108, 4) => SubtableKind.ChainContext1M, (6 or 108, 5) => SubtableKind.ChainContext2M,
        (101, 1) => SubtableKind.SinglePos1S, (101, 2) => SubtableKind.SinglePos2S, (101, 3) => SubtableKind.SinglePos1M, (101, 4) => SubtableKind.SinglePos2M,
        (102, 1) => SubtableKind.PairPos1S, (102, 2) => SubtableKind.PairPos2S, (102, 3) => SubtableKind.PairPos1M, (102, 4) => SubtableKind.PairPos2M,
        (103, 1) => SubtableKind.CursivePosS, (103, 2) => SubtableKind.CursivePosM,
        (104, 1) => SubtableKind.MarkBasePosS, (104, 2) => SubtableKind.MarkBasePosM,
        (105, 1) => SubtableKind.MarkLigPosS, (105, 2) => SubtableKind.MarkLigPosM,
        (106, 1) => SubtableKind.MarkMarkPosS, (106, 2) => SubtableKind.MarkMarkPosM,
        _ => SubtableKind.None,
    };

    internal int SubtableFormat(ReadOnlySpan<byte> t, int sub, int type, out bool medium) =>
        SubtableFormat(IsGsub, t, sub, type, out medium);

    /// <inheritdoc cref="SubtableFormat(ReadOnlySpan{byte}, int, int, out bool)"/>
    internal static int SubtableFormat(bool gsub, ReadOnlySpan<byte> t, int sub, int type, out bool medium)
    {
        medium = false;
        if (sub == 0)
        {
            return 0;
        }
        int format = R.U16(t, sub);
        switch (gsub ? type : type + 100)
        {
            case 1 or 101 or 102: // SingleSubst, SinglePos, PairPos: 1, 2 and 3, 4
                medium = format is 3 or 4;
                return format is >= 1 and <= 4 ? ((format - 1) & 1) + 1 : 0;
            case 2 or 3 or 4 or 8 or 103 or 104 or 105 or 106: // one format and its beyond-64k format 2
                medium = format == 2;
                return format is 1 or 2 ? 1 : 0;
            case 5 or 107: // Context: 1, 2, 3 and 4, 5, 6
                medium = format is 4 or 5 or 6;
                return format is >= 1 and <= 6 ? ((format - 1) % 3) + 1 : 0;
            case 6 or 108: // ChainContext: 1, 2, 3 and 4, 5
                medium = format is 4 or 5;
                return format is >= 1 and <= 3 ? format : format is 4 or 5 ? format - 3 : 0;
            default:
                return 0;
        }
    }

    private SetDigest SecondDigest(ReadOnlySpan<byte> t, int sub, int type)
    {
        int format = SubtableFormat(t, sub, type, out bool medium);
        var d = default(SetDigest);
        bool ok = medium ? SecondDigest<MediumTypes>(t, sub, type, format, ref d) : SecondDigest<SmallTypes>(t, sub, type, format, ref d);
        return ok ? d : SetDigest.Full;
    }

    private bool SecondDigest<TT>(ReadOnlySpan<byte> t, int sub, int type, int format, ref SetDigest d)
        where TT : ILayoutTypes => (IsGsub, type) switch
        {
            (true, 4) => format == 1 && LigatureSeconds<TT>(t, sub, ref d),
            (true, 5) or (false, 7) => ContextSeconds<TT>(t, sub, format, ref d),
            (true, 6) or (false, 8) => ChainContextSeconds<TT>(t, sub, format, ref d),
            (false, 2) => format == 1 && PairSetSeconds<TT>(t, sub, ref d),
            (false, 3) => format == 1 && CoverageSeconds(t, LT.LOff<TT>(t, sub, 2), ref d), // CursivePos: entry/exit glyphs
            (false, 4 or 5 or 6) => format == 1 && CoverageSeconds(t, LT.LOff<TT>(t, sub, 2 + TT.LSize), ref d), // base, ligature, mark2 coverage
            _ => false,
        };

    private static bool CoverageSeconds(ReadOnlySpan<byte> t, int coverage, ref SetDigest d)
    {
        Coverage.CollectDigest(t, coverage, ref d);
        return true;
    }

    /// <summary>LigatureSubstFormat1_2: each ligature's first component (a one-glyph ligature matches anything).</summary>
    private static bool LigatureSeconds<TT>(ReadOnlySpan<byte> t, int sub, ref SetDigest d)
        where TT : ILayoutTypes
    {
        int array = 2 + TT.LSize;
        uint count = TT.U(t, sub + array);
        for (int i = 0; i < count; i++)
        {
            int set = LT.Off<TT>(t, sub, array + TT.Size + (i * TT.Size));
            if (set == 0)
            {
                continue;
            }
            int numLigs = R.U16(t, set);
            for (int j = 0; j < numLigs; j++)
            {
                int lig = LT.Off<TT>(t, set, 2 + (j * TT.Size));
                if (lig == 0)
                {
                    continue; // LigatureApply rejects a null ligature
                }
                int compCount = R.U16(t, lig + TT.Size);
                if (compCount == 1)
                {
                    return false;
                }
                if (compCount > 1)
                {
                    d.Add(TT.U(t, lig + TT.Size + 2));
                }
            }
        }
        return true;
    }

    /// <summary>PairPosFormat1_3: the second-glyph digest of each pair set (empty for a null set, which never matches).</summary>
    private static SetDigest[] CreatePairSetDigests<TT>(ReadOnlySpan<byte> t, int sub)
        where TT : ILayoutTypes
    {
        int formats = 2 + TT.LSize;
        int len1 = System.Numerics.BitOperations.PopCount(R.U16(t, sub + formats) & 0xFFu);
        int len2 = System.Numerics.BitOperations.PopCount(R.U16(t, sub + formats + 2) & 0xFFu);
        int recordSize = TT.Size + ((len1 + len2) * 2);
        int array = formats + 4;
        int count = (int)Math.Min(TT.U(t, sub + array), (uint)Math.Max(0, t.Length - sub) / (uint)TT.Size);
        var digests = new SetDigest[count];
        for (int i = 0; i < count; i++)
        {
            int set = LT.Off<TT>(t, sub, array + TT.Size + (i * TT.Size));
            uint n = set == 0 ? 0 : TT.U(t, set);
            for (int j = 0; j < n; j++)
            {
                digests[i].Add(TT.U(t, set + TT.Size + (j * recordSize)));
            }
        }
        return digests;
    }

    /// <summary>
    /// LigatureSubstFormat1_2: per ligature set, the first components of its ligatures; full unless every
    /// ligature of the set is non-null with two or more components, so that a miss means exactly what the
    /// apply loop concludes (no ligature applies and the result is unsafe to concat).
    /// </summary>
    private static SetDigest[] CreateLigatureSetDigests<TT>(ReadOnlySpan<byte> t, int sub)
        where TT : ILayoutTypes
    {
        int array = 2 + TT.LSize;
        int count = (int)Math.Min(TT.U(t, sub + array), (uint)Math.Max(0, t.Length - sub) / (uint)TT.Size);
        var digests = new SetDigest[count];
        for (int i = 0; i < count; i++)
        {
            int set = LT.Off<TT>(t, sub, array + TT.Size + (i * TT.Size));
            if (set == 0)
            {
                continue;
            }
            int numLigs = R.U16(t, set);
            for (int j = 0; j < numLigs; j++)
            {
                int lig = LT.Off<TT>(t, set, 2 + (j * TT.Size));
                if (lig == 0 || R.U16(t, lig + TT.Size) < 2)
                {
                    digests[i] = SetDigest.Full;
                    break;
                }
                digests[i].Add(TT.U(t, lig + TT.Size + 2));
            }
        }
        return digests;
    }

    /// <summary>The offset of the rule set array's count in a (Chain)ContextFormat2_5 subtable, and the count's size.</summary>
    private static int RuleSetCountAt<TT>(bool chain, out int countSize)
        where TT : ILayoutTypes
    {
        // ContextFormat2_5: Types::ArrayOf after coverage and class definition; ChainContextFormat2_5: Array16Of
        // after coverage and three class definitions.
        countSize = chain ? 2 : TT.Size;
        return chain ? 2 + (4 * TT.LSize) : 2 + (2 * TT.LSize);
    }

    /// <summary>
    /// (Chain)ContextFormat2_5: per rule set, the first input class after the current glyph of each rule
    /// (<c>collect_first_input_classes</c>). A rule with one input glyph, or a null rule (which the apply loop
    /// reads from the table header), makes the digest full, so a miss means exactly what the rule loop concludes.
    /// </summary>
    private static ulong[] CreateRuleSetDigests<TT>(ReadOnlySpan<byte> t, int sub, bool chain)
        where TT : ILayoutTypes
    {
        int w = TT.Size;
        int countAt = RuleSetCountAt<TT>(chain, out int countSize);
        int count = (int)Math.Min(LT.Value(t, sub + countAt, countSize), (uint)Math.Max(0, t.Length - sub) / (uint)w);
        var digests = new ulong[count];
        for (int i = 0; i < count; i++)
        {
            int set = LT.Off<TT>(t, sub, countAt + countSize + (i * w));
            if (set == 0)
            {
                continue;
            }
            int numRules = R.U16(t, set);
            ulong mask = 0;
            for (int j = 0; j < numRules; j++)
            {
                // (Chain)ClassRuleSet<Types>: Types::Offset rule offsets; the rules' classes are 16-bit.
                int rule = LT.Off<TT>(t, set, 2 + (j * w));
                if (rule == 0)
                {
                    mask = ulong.MaxValue;
                    break;
                }
                if (chain)
                {
                    // ChainRule: backtrackCount, backtrack[], inputCount, input[inputCount - 1], ...
                    int input = rule + 2 + (R.U16(t, rule) * 2);
                    if (R.U16(t, input) <= 1)
                    {
                        mask = ulong.MaxValue;
                        break;
                    }
                    mask |= 1UL << (R.U16(t, input + 2) & 63);
                }
                else
                {
                    // Rule: inputCount, lookupCount, input[inputCount - 1], ...
                    if (R.U16(t, rule) <= 1)
                    {
                        mask = ulong.MaxValue;
                        break;
                    }
                    mask |= 1UL << (R.U16(t, rule + 4) & 63);
                }
            }
            digests[i] = mask;
        }
        return digests;
    }

    /// <summary>PairPosFormat1_3: the second glyphs of every pair set.</summary>
    private static bool PairSetSeconds<TT>(ReadOnlySpan<byte> t, int sub, ref SetDigest d)
        where TT : ILayoutTypes
    {
        int formats = 2 + TT.LSize;
        int len1 = System.Numerics.BitOperations.PopCount(R.U16(t, sub + formats) & 0xFFu);
        int len2 = System.Numerics.BitOperations.PopCount(R.U16(t, sub + formats + 2) & 0xFFu);
        int recordSize = TT.Size + ((len1 + len2) * 2);
        int array = formats + 4;
        uint count = TT.U(t, sub + array);
        for (int i = 0; i < count; i++)
        {
            int set = LT.Off<TT>(t, sub, array + TT.Size + (i * TT.Size));
            if (set == 0)
            {
                continue;
            }
            uint n = TT.U(t, set);
            for (int j = 0; j < n; j++)
            {
                d.Add(TT.U(t, set + TT.Size + (j * recordSize)));
            }
        }
        return true;
    }

    /// <summary>Context formats 1–3 (4–6): the second input glyph, glyph class or coverage.</summary>
    private static bool ContextSeconds<TT>(ReadOnlySpan<byte> t, int sub, int format, ref SetDigest d)
        where TT : ILayoutTypes
    {
        int w = TT.Size;
        switch (format)
        {
            case 1 or 2:
            {
                HashSet<uint>? classes = format == 2 ? [] : null;
                int countAt = format == 1 ? 2 + TT.LSize : 2 + (2 * TT.LSize);
                uint count = TT.U(t, sub + countAt);
                for (int i = 0; i < count; i++)
                {
                    int rs = LT.Off<TT>(t, sub, countAt + w + (i * w));
                    if (rs == 0)
                    {
                        continue;
                    }
                    int numRules = R.U16(t, rs);
                    for (int j = 0; j < numRules; j++)
                    {
                        // RuleSet<Types>: 16-bit rule offsets, Types::HBUINT glyphs; ClassRuleSet<Types>: Types::Offset
                        // rule offsets, 16-bit classes.
                        int rule = format == 1 ? LT.Off<SmallTypes>(t, rs, 2 + (j * 2)) : LT.Off<TT>(t, rs, 2 + (j * w));
                        if (rule == 0 || R.U16(t, rule) <= 1)
                        {
                            return false; // a null rule reads the table header; a one-glyph rule matches anything
                        }
                        if (!AddSecond(format == 1 ? TT.U(t, rule + 4) : R.U16(t, rule + 4), classes, ref d))
                        {
                            return false;
                        }
                    }
                }
                return classes is null || CollectClasses(t, LT.LOff<TT>(t, sub, 2 + TT.LSize), classes, ref d);
            }
            case 3:
                return R.U16(t, sub + 2) > 1 && CoverageSeconds(t, CoverageAt(sub, (int)TT.U(t, sub + 6 + w)), ref d);
            default:
                return true; // never applies
        }
    }

    /// <summary>ChainContext formats 1–3 (4–5): the second input, else the first lookahead.</summary>
    private static bool ChainContextSeconds<TT>(ReadOnlySpan<byte> t, int sub, int format, ref SetDigest d)
        where TT : ILayoutTypes
    {
        int w = TT.Size;
        switch (format)
        {
            case 1 or 2:
            {
                HashSet<uint>? inputClasses = format == 2 ? [] : null;
                HashSet<uint>? lookaheadClasses = format == 2 ? [] : null;
                int countSize = w, countAt = 2 + TT.LSize;
                if (format == 2)
                {
                    countAt = RuleSetCountAt<TT>(chain: true, out countSize);
                }
                uint count = LT.Value(t, sub + countAt, countSize);
                for (int i = 0; i < count; i++)
                {
                    int rs = LT.Off<TT>(t, sub, countAt + countSize + (i * w));
                    if (rs == 0)
                    {
                        continue;
                    }
                    int numRules = R.U16(t, rs);
                    for (int j = 0; j < numRules; j++)
                    {
                        int rule = LT.Off<TT>(t, rs, 2 + (j * w));
                        if (rule == 0)
                        {
                            return false;
                        }
                        // ChainRuleSet<Types>: Types::HBUINT glyphs; ChainClassRuleSet<Types>: 16-bit classes.
                        int v = format == 1 ? w : 2;
                        int inputAt = rule + 2 + (R.U16(t, rule) * v);
                        int inputCount = R.U16(t, inputAt);
                        if (inputCount == 0)
                        {
                            return false;
                        }
                        int lookaheadAt = inputAt + 2 + (Math.Max(0, inputCount - 1) * v);
                        bool added = inputCount > 1
                            ? AddSecond(LT.Value(t, inputAt + 2, v), inputClasses, ref d)
                            : R.U16(t, lookaheadAt) > 0 && AddSecond(LT.Value(t, lookaheadAt + 2, v), lookaheadClasses, ref d);
                        if (!added)
                        {
                            return false;
                        }
                    }
                }
                return inputClasses is null ||
                    (CollectClasses(t, LT.LOff<TT>(t, sub, 2 + (2 * TT.LSize)), inputClasses, ref d)
                        && CollectClasses(t, LT.LOff<TT>(t, sub, 2 + (3 * TT.LSize)), lookaheadClasses!, ref d));
            }
            case 3:
            {
                int inputAt = sub + 4 + (R.U16(t, sub + 2) * 2);
                int inputCount = R.U16(t, inputAt);
                int lookaheadAt = inputAt + 2 + (inputCount * 2);
                if (inputCount == 0)
                {
                    return false;
                }
                if (inputCount > 1)
                {
                    return CoverageSeconds(t, CoverageAt(sub, R.U16(t, inputAt + 4)), ref d);
                }
                return R.U16(t, lookaheadAt) > 0 && CoverageSeconds(t, CoverageAt(sub, R.U16(t, lookaheadAt + 2)), ref d);
            }
            default:
                return true; // never applies
        }
    }

    // MatchKind.Coverage resolves its value against the subtable (0 is a null coverage).
    private static int CoverageAt(int sub, int offset) => offset == 0 ? 0 : sub + offset;

    private static bool AddSecond(uint value, HashSet<uint>? classes, ref SetDigest d)
    {
        if (classes is null)
        {
            d.Add(value);
            return true;
        }
        // Class 0 is every glyph the class definition does not list.
        if (value == 0)
        {
            return false;
        }
        classes.Add(value);
        return true;
    }

    /// <summary><c>ClassDef::collect_classes</c>: the glyphs whose class is in <paramref name="classes"/>.</summary>
    private static bool CollectClasses(ReadOnlySpan<byte> t, int classDef, HashSet<uint> classes, ref SetDigest d)
    {
        if (classes.Count == 0 || classDef <= 0)
        {
            return true;
        }
        switch (R.U16(t, classDef))
        {
            case 1:
                CollectClassesFormat1<SmallTypes>(t, classDef, classes, ref d);
                return true;
            case 2:
                CollectClassesFormat2<SmallTypes>(t, classDef, classes, ref d);
                return true;
            case 3:
                CollectClassesFormat1<MediumTypes>(t, classDef, classes, ref d);
                return true;
            case 4:
                CollectClassesFormat2<MediumTypes>(t, classDef, classes, ref d);
                return true;
            default:
                return true;
        }
    }

    private static void CollectClassesFormat1<TT>(ReadOnlySpan<byte> t, int classDef, HashSet<uint> classes, ref SetDigest d)
        where TT : ILayoutTypes
    {
        int w = TT.Size;
        uint start = TT.U(t, classDef + 2);
        uint count = TT.U(t, classDef + 2 + w);
        for (int i = 0; i < count; i++)
        {
            if (classes.Contains(TT.U(t, classDef + 2 + (2 * w) + (i * w))))
            {
                d.Add(start + (uint)i);
            }
        }
    }

    private static void CollectClassesFormat2<TT>(ReadOnlySpan<byte> t, int classDef, HashSet<uint> classes, ref SetDigest d)
        where TT : ILayoutTypes
    {
        int w = TT.Size;
        uint count = TT.U(t, classDef + 2);
        for (int i = 0; i < count; i++)
        {
            int rec = classDef + 2 + w + (i * ((2 * w) + 2));
            uint s = TT.U(t, rec), e = TT.U(t, rec + w);
            if (s <= e && classes.Contains(R.U16(t, rec + (2 * w))))
            {
                d.AddRange(s, e);
            }
        }
    }

    // HarfBuzz caches the first 8 subtables of a lookup; long chains of contextual subtables (code-ligature
    // fonts have lookups of 30–50) are common enough to cache more. Each cache is 512 bytes per block.
    internal const int MaxCachedSubtables = 32;

    /// <summary>The subtables of a lookup that get HarfBuzz's external caches (<c>hb_accelerate_subtables_context_t</c>: <c>i &lt; 8</c>).</summary>
    internal const int ExternalCacheSubtables = 8;

    /// <summary><c>external_cache_create</c>: mapping caches for the subtables that HarfBuzz caches.</summary>
    private ushort[]? CreateSubtableCache(ReadOnlySpan<byte> t, int sub, int type)
    {
        if (sub == 0)
        {
            return null;
        }
        int format = SubtableFormat(t, sub, type, out _);
        int blocks = (IsGsub, type, format) switch
        {
            (_, _, 0) => 0, // never applies
            (false, 2, 1) => 1, // PairPosFormat1_3: coverage
            (false, 2, 2) => 3, // PairPosFormat2_4: coverage, classDef1, classDef2
            (true, 6, 2) or (false, 8, 2) => 0, // ChainContextFormat2_5: a ContextCache (BuildLookup)
            (true, 5, 2) or (false, 7, 2) => 0, // ContextFormat2_5: a ContextCache (BuildLookup)
            // Every other subtable caches the coverage of its first glyph (block 0), which HarfBuzz caches
            // for the context formats (get_coverage_binary); here it is also done for the simple ones.
            (true, 1 or 2 or 3 or 4 or 5 or 6 or 8, _) or (false, 1 or 3 or 4 or 5 or 6 or 7 or 8, _) => 1,
            _ => 0,
        };
        return blocks == 0 ? null : MappingCache.Create(blocks);
    }

    /// <summary>
    /// The digest of the coverage that the subtable's first glyph must be in (its <c>get_coverage</c>);
    /// a glyph outside it cannot start a match, so the subtable is skipped without side effects.
    /// </summary>
    private SetDigest SubtableDigest(ReadOnlySpan<byte> t, int sub, int type)
    {
        var digest = default(SetDigest);
        if (sub == 0 || sub + 2 > t.Length)
        {
            return digest;
        }
        int format = SubtableFormat(t, sub, type, out bool medium);
        if (format == 0)
        {
            return digest;
        }
        int coverage;
        bool contextual = IsGsub ? type is 5 or 6 : type is 7 or 8;
        bool chain = IsGsub ? type == 6 : type == 8;
        if (contextual && format == 3)
        {
            if (!chain)
            {
                // ContextFormat3_6: format, glyphCount, lookupCount, coverage[glyphCount].
                coverage = R.U16(t, sub + 2) == 0 ? 0 : medium ? LT.Off<MediumTypes>(t, sub, 6) : Off(t, sub, 6);
            }
            else
            {
                // ChainContextFormat3: format, backtrack[], input[], lookahead[].
                int backtrackCount = R.U16(t, sub + 2);
                int inputAt = 4 + (backtrackCount * 2);
                coverage = R.U16(t, sub + inputAt) == 0 ? 0 : Off(t, sub, inputAt + 2);
            }
        }
        else
        {
            coverage = LOff(t, sub, 2, medium ? 4 : 2);
        }
        if (coverage == 0)
        {
            return digest;
        }
        Coverage.CollectDigest(t, coverage, ref digest);
        return digest;
    }

    /// <summary>The <c>rvrn</c>-aware required feature tag of a LangSys.</summary>
    public bool GetRequiredFeature(int scriptIndex, int languageIndex, out int featureIndex, out uint featureTag)
    {
        int ls = LangSysOffset(scriptIndex, languageIndex);
        featureIndex = ls == 0 ? NoFeatureIndex : R.U16(Table, ls + 2);
        featureTag = FeatureTag(featureIndex);
        return featureIndex != NoFeatureIndex;
    }

    /// <summary>Finds a feature by tag in a LangSys (<c>hb_ot_layout_language_find_feature</c>).</summary>
    public bool LanguageFindFeature(int scriptIndex, int languageIndex, uint tag, out int featureIndex)
    {
        int ls = LangSysOffset(scriptIndex, languageIndex);
        featureIndex = NoFeatureIndex;
        if (ls == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = Table;
        int count = R.U16(t, ls + 4);
        for (int i = 0; i < count; i++)
        {
            int fi = R.U16(t, ls + 6 + (i * 2));
            if (FeatureTag(fi) == tag)
            {
                featureIndex = fi;
                return true;
            }
        }
        return false;
    }

    /// <summary>Finds a feature by tag in the whole FeatureList (<c>hb_ot_layout_table_find_feature</c>).</summary>
    public bool TableFindFeature(uint tag, out int featureIndex)
    {
        int n = FeatureCount;
        for (int i = 0; i < n; i++)
        {
            if (FeatureTag(i) == tag)
            {
                featureIndex = i;
                return true;
            }
        }
        featureIndex = NoFeatureIndex;
        return false;
    }
}
