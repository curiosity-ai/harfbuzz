// Port of the AAT subtable accelerators (hb_accelerate_subtables_context_t, hb_aat_layout_chain_accelerator_t
// in hb-aat-layout-morx-table.hh, kern_accelerator_data_t in hb-aat-layout-kerx-table.hh) and of the glyph
// collection they use (collect_glyphs, collect_initial_glyphs, collect_second_glyphs in
// hb-aat-layout-common.hh). HarfBuzz skips a subtable when the buffer has none of its initial glyphs, and,
// when the completer set gates it, none of its completer glyphs: that changes results (an end-of-text action
// does not run), so the sets are part of the behavior, not only a speed-up.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Aat;

/// <summary>A set of 16-bit glyph ids in 512-bit pages allocated on demand (for <c>hb_bit_set_t</c>).</summary>
internal sealed class GlyphSet
{
    private const int PageBits = 512;
    private const int PageWords = PageBits / 64;
    private const int PageCount = 0x10000 / PageBits;

    private ulong[]?[]? _pages;

    public bool IsEmpty => _pages is null;

    private ulong[] Page(uint g)
    {
        _pages ??= new ulong[PageCount][];
        return _pages[g / PageBits] ??= new ulong[PageWords];
    }

    public void Add(uint g)
    {
        if (g > 0xFFFF)
        {
            return;
        }
        Page(g)[(g % PageBits) / 64] |= 1UL << (int)(g % 64);
    }

    public void AddRange(uint first, uint last)
    {
        last = Math.Min(last, 0xFFFFu);
        for (uint g = first; g <= last;)
        {
            if (g % 64 == 0 && last - g >= 63)
            {
                Page(g)[(g % PageBits) / 64] = ulong.MaxValue;
                g += 64;
            }
            else
            {
                Add(g);
                g++;
            }
            if (g == 0)
            {
                break;
            }
        }
    }

    public bool Has(uint g)
    {
        if (g > 0xFFFF || _pages is null)
        {
            return false;
        }
        ulong[]? page = _pages[g / PageBits];
        return page is not null && (page[(g % PageBits) / 64] & (1UL << (int)(g % 64))) != 0;
    }
}

/// <summary>The classes of a state machine selected by <c>collect_*_glyphs</c> (an <c>hb_bit_page_t</c> over class values).</summary>
internal struct ClassFilter
{
    [System.Runtime.CompilerServices.InlineArray(8)]
    private struct Bits
    {
        private ulong _e;
    }

    private Bits _bits;

    public void Add(uint k) => _bits[(int)(k / 64)] |= 1UL << (int)(k % 64);

    public readonly bool Has(uint v) => v < 512 && (_bits[(int)(v / 64)] & (1UL << (int)(v % 64))) != 0;
}

/// <summary>Glyph collection over AAT lookups, class tables and state tables.</summary>
internal static class AatCollect
{
    /// <summary>A subtable's <c>is_action_initiable</c> / <c>is_actionable</c>.</summary>
    internal interface IEntryPredicates
    {
        bool IsActionInitiable(ReadOnlySpan<byte> t, int entry);

        bool IsActionable(ReadOnlySpan<byte> t, int entry);
    }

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

    private static uint ReadValue(ReadOnlySpan<byte> t, int o, int size)
    {
        uint v = 0;
        for (int i = 0; i < size; i++)
        {
            v = (v << 8) | R.U8(t, o + i);
        }
        return v;
    }

    /// <summary>
    /// <c>Lookup::collect_glyphs</c> (no filter) or <c>collect_glyphs_filtered</c> with the class filter
    /// <paramref name="filter"/> on the lookup values (2-byte values; format 10 has its own size).
    /// </summary>
    public static void LookupGlyphs(ReadOnlySpan<byte> t, int lookup, uint numGlyphs, GlyphSet glyphs, in ClassFilter filter, bool filtered, int valueSize = 2)
    {
        switch (R.U16(t, lookup))
        {
            case 0:
                if (!filtered)
                {
                    if (numGlyphs > 0)
                    {
                        glyphs.AddRange(0, numGlyphs - 1);
                    }
                    return;
                }
                for (uint i = 0; i < numGlyphs; i++)
                {
                    if (filter.Has(ReadValue(t, lookup + 2 + ((int)i * valueSize), valueSize)))
                    {
                        glyphs.Add(i);
                    }
                }
                return;
            case 2:
            case 4:
            {
                bool format4 = R.U16(t, lookup) == 4;
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int count = BinSearchLength(t, header, 2);
                int bytes = header + 10;
                uint next = 0;
                int i;
                for (i = 0; i < count; i++)
                {
                    int seg = bytes + (i * unitSize);
                    uint last = R.U16(t, seg), first = R.U16(t, seg + 2);
                    if (first < next)
                    {
                        break;
                    }
                    if (!SegmentMayMatch(t, seg, first, last, format4, filter, filtered, valueSize))
                    {
                        continue;
                    }
                    if (format4)
                    {
                        int values = lookup + R.U16(t, seg + 4);
                        for (uint g = first; g <= last; g++)
                        {
                            if (!filtered || filter.Has(ReadValue(t, values + ((int)(g - first) * valueSize), valueSize)))
                            {
                                glyphs.Add(g);
                            }
                        }
                    }
                    else
                    {
                        glyphs.AddRange(first, last);
                    }
                    next = last + 1;
                }
                uint lo = uint.MaxValue, hi = 0;
                for (; i < count; i++)
                {
                    int seg = bytes + (i * unitSize);
                    uint last = R.U16(t, seg), first = R.U16(t, seg + 2);
                    if (!SegmentMayMatch(t, seg, first, last, format4, filter, filtered, valueSize))
                    {
                        continue;
                    }
                    lo = Math.Min(lo, first);
                    hi = Math.Max(hi, last);
                }
                if (lo <= hi)
                {
                    glyphs.AddRange(lo, hi);
                }
                return;
            }
            case 6:
            {
                int header = lookup + 2;
                int unitSize = R.U16(t, header);
                int count = BinSearchLength(t, header, 1);
                for (int i = 0; i < count; i++)
                {
                    int e = header + 10 + (i * unitSize);
                    uint g = R.U16(t, e);
                    if (g == AatConst.DeletedGlyph)
                    {
                        continue;
                    }
                    if (!filtered || filter.Has(ReadValue(t, e + 2, valueSize)))
                    {
                        glyphs.Add(g);
                    }
                }
                return;
            }
            case 8:
            case 10:
            {
                bool f10 = R.U16(t, lookup) == 10;
                int size = f10 ? R.U16(t, lookup + 2) : valueSize;
                int o = f10 ? 4 : 2;
                uint first = R.U16(t, lookup + o);
                uint count = R.U16(t, lookup + o + 2);
                int values = lookup + o + 4;
                if (count == 0 || first == AatConst.DeletedGlyph)
                {
                    return;
                }
                if (!filtered)
                {
                    glyphs.AddRange(first, first + count - 1);
                    return;
                }
                for (uint i = 0; i < count; i++)
                {
                    if (filter.Has(ReadValue(t, values + ((int)i * size), size)))
                    {
                        glyphs.Add(first + i);
                    }
                }
                return;
            }
            default:
                return;
        }
    }

    private static bool SegmentMayMatch(ReadOnlySpan<byte> t, int seg, uint first, uint last, bool format4, in ClassFilter filter, bool filtered, int valueSize)
    {
        if (first == AatConst.DeletedGlyph || first > last)
        {
            return false;
        }
        return format4 || !filtered || filter.Has(ReadValue(t, seg + 4, valueSize));
    }

    /// <summary><c>ClassTable::collect_glyphs</c> / <c>collect_glyphs_filtered</c>.</summary>
    public static void ClassTableGlyphs(ReadOnlySpan<byte> t, int table, GlyphSet glyphs, in ClassFilter filter, bool filtered, int itemSize)
    {
        uint first = R.U16(t, table);
        int len = R.U16(t, table + 2);
        for (int i = 0; i < len; i++)
        {
            uint v = itemSize == 1 ? R.U8(t, table + 4 + i) : R.U16(t, table + 4 + (2 * i));
            if (filtered ? filter.Has(v) : v != AatConst.ClassOutOfBounds)
            {
                glyphs.Add(first + (uint)i);
            }
        }
    }

    private static void ClassGlyphs(ReadOnlySpan<byte> t, in StateTable machine, uint numGlyphs, GlyphSet glyphs, in ClassFilter filter, bool filtered)
    {
        if (machine.Extended)
        {
            LookupGlyphs(t, machine.ClassTable, numGlyphs, glyphs, filter, filtered);
        }
        else
        {
            ClassTableGlyphs(t, machine.ClassTable, glyphs, filter, filtered, 1);
        }
    }

    /// <summary><c>StateTable::collect_initial_glyphs</c>.</summary>
    public static void InitialGlyphs<TPred>(ReadOnlySpan<byte> t, in StateTable machine, uint numGlyphs, GlyphSet glyphs, TPred pred)
        where TPred : struct, IEntryPredicates
    {
        uint numClasses = machine.NClasses;
        var filter = default(ClassFilter);
        if (numClasses > 512)
        {
            ClassGlyphs(t, machine, numGlyphs, glyphs, filter, filtered: false);
            return;
        }
        for (uint i = 0; i < numClasses; i++)
        {
            int entry = machine.GetEntry(t, AatConst.StateStartOfText, i);
            if (machine.NewState(StateTable.NewStateField(t, entry)) == AatConst.StateStartOfText &&
                !pred.IsActionInitiable(t, entry) && !pred.IsActionable(t, entry))
            {
                continue;
            }
            filter.Add(i);
        }
        if (filter.Has(AatConst.ClassDeletedGlyph))
        {
            glyphs.Add(AatConst.DeletedGlyph);
        }
        ClassGlyphs(t, machine, numGlyphs, glyphs, filter, filtered: true);
    }

    /// <summary><c>StateTable::collect_second_glyphs</c>: true when the set gates the subtable.</summary>
    public static bool SecondGlyphs<TPred>(ReadOnlySpan<byte> t, in StateTable machine, uint numGlyphs, GlyphSet glyphs, TPred pred)
        where TPred : struct, IEntryPredicates
    {
        if (!machine.Extended)
        {
            return false;
        }
        uint numClasses = machine.NClasses;
        if (numClasses > 512)
        {
            return false;
        }
        var filter = default(ClassFilter);
        var visited = new HashSet<int> { AatConst.StateStartOfText };
        var queue = new Stack<int>();
        queue.Push(AatConst.StateStartOfText);
        while (queue.Count > 0)
        {
            int s = queue.Pop();
            for (uint k = 0; k < numClasses; k++)
            {
                int entry = machine.GetEntry(t, s, k);
                if (pred.IsActionable(t, entry))
                {
                    if (k is AatConst.ClassEndOfText or AatConst.ClassOutOfBounds)
                    {
                        return false;
                    }
                    filter.Add(k);
                }
                int ns = machine.NewState(StateTable.NewStateField(t, entry));
                if (ns >= 0 && visited.Add(ns))
                {
                    queue.Push(ns);
                }
            }
        }
        if (filter.Has(AatConst.ClassDeletedGlyph))
        {
            glyphs.Add(AatConst.DeletedGlyph);
        }
        ClassGlyphs(t, machine, numGlyphs, glyphs, filter, filtered: true);
        return true;
    }
}

/// <summary>One subtable's <c>hb_applicable_t</c> / <c>kern_subtable_accelerator_data_t</c>.</summary>
internal sealed class AatSubtableAccel
{
    public readonly GlyphSet FirstSet = new();
    public readonly GlyphSet SecondSet = new();
    public bool SecondSetGates;

    /// <summary>The state machine's glyph classes (<c>class_cache</c>, an <c>hb_aat_class_cache_t</c>), shared by the face's users.</summary>
    public readonly ushort[] ClassCache = MappingCache.Create(1);
}

/// <summary>
/// The glyphs of the buffer for the subtable skip tests (<c>buffer_glyph_set</c>). Morx adds every glyph it
/// outputs without removing replaced ones, so for buffers of 4 glyphs or more the test sees a superset of the
/// current glyphs, as in HarfBuzz; shorter buffers are scanned directly.
/// </summary>
internal sealed class AatBufferGlyphs
{
    [ThreadStatic]
    private static AatBufferGlyphs? t_free;

    private uint[] _glyphs = new uint[64];
    private int _count;
    public bool Using;

    public static AatBufferGlyphs Rent()
    {
        AatBufferGlyphs s = t_free ?? new AatBufferGlyphs();
        t_free = null;
        s._count = 0;
        s.Using = false;
        return s;
    }

    public static void Return(AatBufferGlyphs s) => t_free = s;

    /// <summary><c>setup_buffer_glyph_set</c>.</summary>
    public void Setup(Buffer buffer)
    {
        _count = 0;
        Using = buffer.Len >= 4;
        if (Using)
        {
            for (int i = 0; i < buffer.Len; i++)
            {
                Add(buffer.Info[i].Codepoint);
            }
        }
    }

    public void Add(uint glyph)
    {
        if (_count == _glyphs.Length)
        {
            Array.Resize(ref _glyphs, _glyphs.Length * 2);
        }
        _glyphs[_count++] = glyph;
    }

    public bool Intersects(GlyphSet set, Buffer buffer)
    {
        if (Using)
        {
            for (int i = 0; i < _count; i++)
            {
                if (set.Has(_glyphs[i]))
                {
                    return true;
                }
            }
            return false;
        }
        return ScanIntersects(set, buffer);
    }

    public static bool ScanIntersects(GlyphSet set, Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (set.Has(info[i].Codepoint))
            {
                return true;
            }
        }
        return false;
    }
}
