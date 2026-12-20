// Port of the subsetting parts of hb-ot-cmap-table.hh: CmapSubtable collect_unicodes /
// collect_mapping, the format 4 / 12 / 14 serializers, cmap::subset and the cmap accelerator
// queries hb-subset-plan.cc uses (closure_glyphs, collect_mapping, closure_symbol_unicodes).
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

/// <summary>Read helpers over a cmap table (<c>cmap</c>, <c>CmapSubtable</c>).</summary>
internal static class CmapReader
{
    public const uint UnicodeMax = 0x10FFFF;

    public static int RecordCount(ReadOnlySpan<byte> t) => R.U16(t, 2);

    public static (ushort Platform, ushort Encoding, int Subtable) Record(ReadOnlySpan<byte> t, int i)
    {
        int r = 4 + (8 * i);
        return (R.U16(t, r), R.U16(t, r + 2), (int)Math.Min(R.U32(t, r + 4), int.MaxValue));
    }

    public static int Format(ReadOnlySpan<byte> t, int sub) => R.U16(t, sub);

    public static bool IsVariationSelector(ReadOnlySpan<byte> t, int sub) => Format(t, sub) is 14 or 15;

    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.Length < 4 || R.U16(t, 0) != 0) return false;
        int n = R.U16(t, 2);
        return R.Has(t, 4, (long)n * 8);
    }

    /// <summary><c>cmap::find_subtable</c> (binary search; encoding 0xFFFF matches any).</summary>
    public static int FindSubtable(ReadOnlySpan<byte> t, uint platform, uint encoding)
    {
        int lo = 0, hi = RecordCount(t) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            (ushort p, ushort e, int sub) = Record(t, mid);
            int c = platform.CompareTo(p);
            if (c == 0 && encoding != 0xFFFF) c = encoding.CompareTo(e);
            if (c < 0) hi = mid - 1;
            else if (c > 0) lo = mid + 1;
            else return sub == 0 ? -1 : sub;
        }
        return -1;
    }

    /// <summary><c>cmap::find_best_subtable</c>; -1 for the Null subtable.</summary>
    public static int FindBestSubtable(ReadOnlySpan<byte> t, out bool symbol, out bool mac, out bool macroman)
    {
        symbol = mac = macroman = false;
        int s;
        if ((s = FindSubtable(t, 3, 0)) >= 0) { symbol = true; return s; }
        if ((s = FindSubtable(t, 3, 10)) >= 0) return s;
        if ((s = FindSubtable(t, 0, 6)) >= 0) return s;
        if ((s = FindSubtable(t, 0, 4)) >= 0) return s;
        if ((s = FindSubtable(t, 3, 1)) >= 0) return s;
        if ((s = FindSubtable(t, 0, 3)) >= 0) return s;
        if ((s = FindSubtable(t, 0, 2)) >= 0) return s;
        if ((s = FindSubtable(t, 0, 1)) >= 0) return s;
        if ((s = FindSubtable(t, 0, 0)) >= 0) return s;
        if ((s = FindSubtable(t, 1, 0)) >= 0) { mac = macroman = true; return s; }
        if ((s = FindSubtable(t, 1, 0xFFFF)) >= 0) { mac = true; return s; }
        return -1;
    }

    /// <summary><c>cmap::find_variation_selector_subtable</c>.</summary>
    public static int FindVariationSelectorSubtable(ReadOnlySpan<byte> t)
    {
        int format14 = -1;
        int n = RecordCount(t);
        for (int i = 0; i < n; i++)
        {
            (ushort p, ushort e, int sub) = Record(t, i);
            if (p != 0 || e != 5) continue;
            int f = Format(t, sub);
            if (f == 15) return sub;
            if (f == 14) format14 = sub;
        }
        return format14;
    }

    public static int DataSize(ReadOnlySpan<byte> t, int sub) => sub >= 0 && sub < t.Length ? t.Length - sub : 0;

    public static uint Language(ReadOnlySpan<byte> t, int sub) => Format(t, sub) switch
    {
        0 or 4 or 6 => R.U16(t, sub + 4),
        10 or 12 or 13 => R.U32(t, sub + 8),
        _ => 0,
    };

    /// <summary><c>CmapSubtable::get_glyph</c> with an explicit data size (format 4 needs one).</summary>
    public static bool GetGlyph(ReadOnlySpan<byte> t, int sub, uint cp, out uint glyph, int dataSize)
    {
        glyph = 0;
        if (sub < 0) return false;
        uint gid;
        switch (Format(t, sub))
        {
            case 0:
                gid = cp < 256 ? R.U8(t, sub + 6 + (int)cp) : 0u;
                break;
            case 4:
                if (dataSize == 0) return false;
                return Format4GetGlyph(t, sub, dataSize, cp, out glyph);
            case 6:
            {
                uint start = R.U16(t, sub + 6), count = R.U16(t, sub + 8);
                uint i = cp - start;
                gid = i < count ? R.U16(t, sub + 10 + (int)(i * 2)) : 0u;
                break;
            }
            case 10:
            {
                uint start = R.U32(t, sub + 12), count = R.U32(t, sub + 16);
                uint i = cp - start;
                gid = i < count ? R.U16(t, sub + 20 + (int)(i * 2)) : 0u;
                break;
            }
            case 12:
            case 13:
            {
                bool f12 = Format(t, sub) == 12;
                int n = (int)Math.Min(R.U32(t, sub + 12), int.MaxValue);
                int lo = 0, hi = n - 1;
                gid = 0;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    int g = sub + 16 + (mid * 12);
                    uint s = R.U32(t, g), e = R.U32(t, g + 4);
                    if (cp < s) hi = mid - 1;
                    else if (cp > e) lo = mid + 1;
                    else
                    {
                        uint id = R.U32(t, g + 8);
                        gid = f12 ? (s <= e ? id + (cp - s) : 0u) : id;
                        break;
                    }
                }
                break;
            }
            default:
                return false;
        }
        if (gid == 0) return false;
        glyph = gid;
        return true;
    }

    private static bool Format4GetGlyph(ReadOnlySpan<byte> t, int sub, int dataSize, uint cp, out uint glyph)
    {
        glyph = 0;
        int segCount = R.U16(t, sub + 6) / 2;
        int endCount = sub + 14, startCount = endCount + (segCount * 2) + 2, idDelta = startCount + (segCount * 2),
            idRangeOffset = idDelta + (segCount * 2), glyphIdArray = idRangeOffset + (segCount * 2);
        int valuesOffset = 16 + (8 * segCount);
        uint glyphIdArrayLength = dataSize > valuesOffset ? (uint)(dataSize - valuesOffset) / 2 : 0;
        int lo = 0, hi = segCount - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint last = R.U16(t, endCount + (mid * 2));
            uint first = R.U16(t, startCount + (mid * 2));
            if (cp > last) lo = mid + 1;
            else if (cp < first) hi = mid - 1;
            else { found = mid; break; }
        }
        if (found < 0) return false;
        int i = found;
        uint gid;
        uint rangeOffset = R.U16(t, idRangeOffset + (i * 2));
        if (rangeOffset == 0)
        {
            gid = cp + R.U16(t, idDelta + (i * 2));
        }
        else
        {
            uint index = (rangeOffset / 2) + (cp - R.U16(t, startCount + (i * 2))) + (uint)i - (uint)segCount;
            if (index >= glyphIdArrayLength) return false;
            gid = R.U16(t, glyphIdArray + (int)(index * 2));
            if (gid == 0) return false;
            gid += R.U16(t, idDelta + (i * 2));
        }
        gid &= 0xFFFF;
        if (gid == 0) return false;
        glyph = gid;
        return true;
    }

    /// <summary><c>CmapSubtable::collect_unicodes</c>.</summary>
    public static void CollectUnicodes(ReadOnlySpan<byte> t, int sub, Set output, uint numGlyphs, int dataSize)
    {
        if (sub < 0) return;
        switch (Format(t, sub))
        {
            case 0:
                for (uint i = 0; i < 256; i++)
                    if (R.U8(t, sub + 6 + (int)i) != 0) output.Add(i);
                return;
            case 4:
                Format4Collect(t, sub, dataSize != 0 ? dataSize : R.U16(t, sub + 2), output, null);
                return;
            case 6:
            {
                uint start = R.U16(t, sub + 6), count = R.U16(t, sub + 8);
                for (uint i = 0; i < count; i++)
                    if (R.U16(t, sub + 10 + (int)(i * 2)) != 0) output.Add(start + i);
                return;
            }
            case 10:
            {
                uint start = R.U32(t, sub + 12), count = R.U32(t, sub + 16);
                for (uint i = 0; i < count && R.Has(t, sub + 20 + (int)(i * 2), 2); i++)
                    if (R.U16(t, sub + 20 + (int)(i * 2)) != 0) output.Add(start + i);
                return;
            }
            case 12:
            case 13:
                LongSegmentedCollectUnicodes(t, sub, output, numGlyphs, Format(t, sub) == 12);
                return;
            case 14:
            case 15:
            default:
                return;
        }
    }

    private static void LongSegmentedCollectUnicodes(ReadOnlySpan<byte> t, int sub, Set output, uint numGlyphs, bool increment)
    {
        uint next = 0;
        uint n = R.U32(t, sub + 12);
        for (uint i = 0; i < n; i++)
        {
            int g = sub + 16 + (int)(i * 12);
            if (!R.Has(t, g, 12)) break;
            uint start = R.U32(t, g);
            uint end = Math.Min(R.U32(t, g + 4), UnicodeMax);
            if (start > end) continue;
            uint gid = R.U32(t, g + 8);
            if (gid == 0)
            {
                if (!increment) continue;
                start++;
                gid++;
                if (start > end) continue;
            }
            if (gid >= numGlyphs) continue;
            if (increment && end - start >= numGlyphs - gid)
                end = start + (numGlyphs - gid - 1);
            start = Math.Max(start, next);
            if (start > end) continue;
            output.AddRange(start, end);
            next = end + 1;
            if (next > UnicodeMax) break;
        }
    }

    private static void Format4Collect(ReadOnlySpan<byte> t, int sub, int dataSize, Set unicodes, Dictionary<uint, uint>? mapping)
    {
        int segCount = R.U16(t, sub + 6) / 2;
        int endCount = sub + 14, startCount = endCount + (segCount * 2) + 2, idDelta = startCount + (segCount * 2),
            idRangeOffset = idDelta + (segCount * 2), glyphIdArray = idRangeOffset + (segCount * 2);
        int valuesOffset = 16 + (8 * segCount);
        uint glyphIdArrayLength = dataSize > valuesOffset ? (uint)(dataSize - valuesOffset) / 2 : 0;
        int count = segCount;
        if (count > 0 && R.U16(t, startCount + ((count - 1) * 2)) == 0xFFFF) count--;
        uint next = 0;
        for (int i = 0; i < count; i++)
        {
            uint start = Math.Max(R.U16(t, startCount + (i * 2)), next);
            uint end = R.U16(t, endCount + (i * 2));
            if (start > end) continue;
            next = end + 1;
            uint rangeOffset = R.U16(t, idRangeOffset + (i * 2));
            uint delta = R.U16(t, idDelta + (i * 2));
            uint segStart = R.U16(t, startCount + (i * 2));
            if (mapping is null)
            {
                unicodes.AddRange(start, end);
                if (rangeOffset == 0)
                {
                    for (uint cp = start; cp <= end; cp++)
                        if (((cp + delta) & 0xFFFF) == 0) unicodes.Remove(cp);
                }
                else
                {
                    for (uint cp = start; cp <= end; cp++)
                    {
                        uint index = (rangeOffset / 2) + (cp - segStart) + (uint)i - (uint)segCount;
                        if (index >= glyphIdArrayLength)
                        {
                            unicodes.RemoveRange(cp, end);
                            break;
                        }
                        if (R.U16(t, glyphIdArray + (int)(index * 2)) == 0) unicodes.Remove(cp);
                    }
                }
            }
            else
            {
                if (rangeOffset == 0)
                {
                    for (uint cp = start; cp <= end; cp++)
                    {
                        uint gid = (cp + delta) & 0xFFFF;
                        if (gid == 0) continue;
                        unicodes.Add(cp);
                        mapping[cp] = gid;
                    }
                }
                else
                {
                    for (uint cp = start; cp <= end; cp++)
                    {
                        uint index = (rangeOffset / 2) + (cp - segStart) + (uint)i - (uint)segCount;
                        if (index >= glyphIdArrayLength) break;
                        uint gid = R.U16(t, glyphIdArray + (int)(index * 2));
                        if (gid == 0) continue;
                        gid = (gid + delta) & 0xFFFF;
                        unicodes.Add(cp);
                        mapping[cp] = gid;
                    }
                }
            }
        }
    }

    /// <summary><c>CmapSubtable::collect_mapping</c>.</summary>
    public static void CollectMapping(ReadOnlySpan<byte> t, int sub, Set unicodes, Dictionary<uint, uint> mapping, uint numGlyphs, int dataSize)
    {
        if (sub < 0) return;
        switch (Format(t, sub))
        {
            case 0:
                for (uint i = 0; i < 256; i++)
                {
                    uint g = R.U8(t, sub + 6 + (int)i);
                    if (g != 0) { unicodes.Add(i); mapping[i] = g; }
                }
                return;
            case 4:
                Format4Collect(t, sub, dataSize != 0 ? dataSize : R.U16(t, sub + 2), unicodes, mapping);
                return;
            case 6:
            {
                uint start = R.U16(t, sub + 6), count = R.U16(t, sub + 8);
                for (uint i = 0; i < count; i++)
                {
                    uint g = R.U16(t, sub + 10 + (int)(i * 2));
                    if (g != 0) { unicodes.Add(start + i); mapping[start + i] = g; }
                }
                return;
            }
            case 10:
            {
                uint start = R.U32(t, sub + 12), count = R.U32(t, sub + 16);
                for (uint i = 0; i < count && R.Has(t, sub + 20 + (int)(i * 2), 2); i++)
                {
                    uint g = R.U16(t, sub + 20 + (int)(i * 2));
                    if (g != 0) { unicodes.Add(start + i); mapping[start + i] = g; }
                }
                return;
            }
            case 12:
            case 13:
            {
                bool increment = Format(t, sub) == 12;
                uint lastEnd = 0;
                uint n = R.U32(t, sub + 12);
                for (uint i = 0; i < n; i++)
                {
                    int g = sub + 16 + (int)(i * 12);
                    if (!R.Has(t, g, 12)) break;
                    uint start = R.U32(t, g);
                    uint end = Math.Min(R.U32(t, g + 4), UnicodeMax);
                    if (start > end || start < lastEnd) continue;
                    lastEnd = end;
                    uint gid = R.U32(t, g + 8);
                    if (gid == 0)
                    {
                        if (!increment) continue;
                        start++;
                        gid++;
                    }
                    if (gid >= numGlyphs) continue;
                    if (increment && (gid + end - start) >= numGlyphs)
                        end = start + numGlyphs - gid - 1;
                    unicodes.AddRange(start, end);
                    for (uint cp = start; cp <= end; cp++)
                    {
                        mapping[cp] = gid;
                        if (increment) gid++;
                        if (cp == uint.MaxValue) break;
                    }
                }
                return;
            }
            default:
                return;
        }
    }

    // ---- format 14 / 15 ----

    private static int UvsMappingSize(ReadOnlySpan<byte> t, int sub) => Format(t, sub) == 15 ? 6 : 5;

    public static void CollectVariationSelectors(ReadOnlySpan<byte> t, int sub, Set output)
    {
        if (sub < 0 || !IsVariationSelector(t, sub)) return;
        uint n = R.U32(t, sub + 6);
        for (uint i = 0; i < n; i++)
        {
            int r = sub + 10 + (int)(i * 11);
            if (!R.Has(t, r, 11)) break;
            output.Add(R.U24(t, r));
        }
    }

    /// <summary><c>CmapSubtableFormat14_15::closure_glyphs</c>.</summary>
    public static void Format14ClosureGlyphs(ReadOnlySpan<byte> t, int sub, Set unicodes, Set glyphset)
    {
        int msize = UvsMappingSize(t, sub);
        uint n = R.U32(t, sub + 6);
        for (uint i = 0; i < n; i++)
        {
            int r = sub + 10 + (int)(i * 11);
            if (!R.Has(t, r, 11)) break;
            uint nonDefault = R.U32(t, r + 7);
            if (nonDefault == 0) continue;
            if (!unicodes.Contains(R.U24(t, r))) continue;
            int nd = sub + (int)nonDefault;
            uint m = R.U32(t, nd);
            for (uint k = 0; k < m; k++)
            {
                int e = nd + 4 + (int)(k * msize);
                if (!R.Has(t, e, msize)) break;
                if (unicodes.Contains(R.U24(t, e)))
                    glyphset.Add(msize == 6 ? R.U24(t, e + 3) : R.U16(t, e + 3));
            }
        }
    }

    /// <summary><c>cmap::closure_glyphs</c>.</summary>
    public static void ClosureGlyphs(ReadOnlySpan<byte> t, Set unicodes, Set glyphset)
    {
        int n = RecordCount(t);
        for (int i = 0; i < n; i++)
        {
            int sub = Record(t, i).Subtable;
            if (IsVariationSelector(t, sub)) Format14ClosureGlyphs(t, sub, unicodes, glyphset);
        }
    }
}

/// <summary>One <c>cmap::accelerator_t</c> (of cmap or DMAP) as the subset plan reads it.</summary>
internal sealed class SubsetCmapPart
{
    public readonly byte[] Table;
    public readonly int Subtable, Uvs;
    public readonly bool Symbol;

    public SubsetCmapPart(ReadOnlySpan<byte> t)
    {
        Table = CmapReader.Sanitize(t) ? t.ToArray() : [];
        t = Table;
        if (t.Length == 0)
        {
            Subtable = Uvs = -1;
            return;
        }
        Subtable = CmapReader.FindBestSubtable(t, out Symbol, out _, out _);
        Uvs = CmapReader.FindVariationSelectorSubtable(t);
    }

    public bool HasData => Table.Length > 0;

    private int DataSize => CmapReader.DataSize(Table, Subtable);

    public void CollectMapping(Set unicodes, Dictionary<uint, uint> mapping, uint numGlyphs) =>
        CmapReader.CollectMapping(Table, Subtable, unicodes, mapping, numGlyphs, DataSize);

    public void CollectUnicodes(Set output, uint numGlyphs) =>
        CmapReader.CollectUnicodes(Table, Subtable, output, numGlyphs, DataSize);

    public void CollectVariationSelectors(Set output) => CmapReader.CollectVariationSelectors(Table, Uvs, output);

    /// <summary><c>CmapSubtableFormat14_15::collect_variation_non_default_unicodes</c>.</summary>
    public void CollectVariationNonDefaultUnicodes(uint selector, Set output)
    {
        ReadOnlySpan<byte> t = Table;
        int sub = Uvs;
        if (sub < 0 || !CmapReader.IsVariationSelector(t, sub)) return;
        int msize = CmapReader.Format(t, sub) == 15 ? 6 : 5;
        uint n = R.U32(t, sub + 6);
        int lo = 0, hi = (int)Math.Min(n, (uint)Math.Max(0, (t.Length - sub - 10) / 11)) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int r = sub + 10 + (mid * 11);
            uint vs = R.U24(t, r);
            if (vs < selector) lo = mid + 1;
            else if (vs > selector) hi = mid - 1;
            else
            {
                uint nonDefault = R.U32(t, r + 7);
                if (nonDefault == 0) return;
                int nd = sub + (int)nonDefault;
                uint m = R.U32(t, nd);
                for (uint k = 0; k < m; k++)
                {
                    int e = nd + 4 + (int)(k * msize);
                    if (!R.Has(t, e, msize)) break;
                    output.Add(R.U24(t, e));
                }
                return;
            }
        }
    }

    /// <summary><c>accelerator_t::closure_symbol_unicodes</c>.</summary>
    public void ClosureSymbolUnicodes(Set unicodes)
    {
        if (unicodes.IsInverted || !Symbol) return;
        int dataSize = DataSize;
        for (uint cp = 0; cp <= 0xFF; cp++)
        {
            uint mapped = 0xF000u + cp;
            if (unicodes.Contains(cp) && !CmapReader.GetGlyph(Table, Subtable, cp, out _, dataSize) &&
                CmapReader.GetGlyph(Table, Subtable, mapped, out _, dataSize))
                unicodes.Add(mapped);
        }
    }
}

/// <summary><c>cmap_accelerator_t</c>: the cmap queries the subset plan uses, DMAP consulted first.</summary>
internal sealed class SubsetCmapAccelerator
{
    private readonly SubsetCmapPart _base, _dmap;
    private readonly CmapAccelerator? _nominal;

    public SubsetCmapAccelerator(Face face)
    {
        _base = new SubsetCmapPart(face.Table(OtTags.Cmap));
        _dmap = new SubsetCmapPart(face.Table(OtTags.Dmap));
        if (_base.HasData || _dmap.HasData) _nominal = face.Ot.Cmap;
    }

    public bool HasData => _base.HasData;

    /// <summary>Nominal glyphs, DMAP first (the face's <c>CmapAccelerator</c> already merges it).</summary>
    public bool GetNominalGlyph(uint unicode, out uint glyph)
    {
        glyph = 0;
        return _nominal is not null && _nominal.GetNominalGlyph(unicode, out glyph);
    }

    public bool GetVariationGlyph(uint unicode, uint selector, out uint glyph)
    {
        glyph = 0;
        return _nominal is not null && _nominal.GetVariationGlyph(unicode, selector, out glyph);
    }

    public void CollectMapping(Set unicodes, Dictionary<uint, uint> mapping, uint numGlyphs = uint.MaxValue)
    {
        _base.CollectMapping(unicodes, mapping, numGlyphs);
        _dmap.CollectMapping(unicodes, mapping, numGlyphs);
    }

    public void CollectUnicodes(Set output, uint numGlyphs)
    {
        _base.CollectUnicodes(output, numGlyphs);
        _dmap.CollectUnicodes(output, numGlyphs);
    }

    public void CollectVariationSelectors(Set output)
    {
        _base.CollectVariationSelectors(output);
        _dmap.CollectVariationSelectors(output);
    }

    /// <summary><c>cmap_accelerator_t::closure_glyphs</c>.</summary>
    public void ClosureGlyphs(Set unicodes, Set glyphset)
    {
        if (!_dmap.HasData)
        {
            if (_base.HasData) CmapReader.ClosureGlyphs(_base.Table, unicodes, glyphset);
            return;
        }
        Set selectors = new();
        CollectVariationSelectors(selectors);
        Set variationUnicodes = new();
        foreach (uint selector in selectors)
        {
            if (!unicodes.Contains(selector)) continue;
            variationUnicodes.Clear();
            _base.CollectVariationNonDefaultUnicodes(selector, variationUnicodes);
            _dmap.CollectVariationNonDefaultUnicodes(selector, variationUnicodes);
            foreach (uint unicode in variationUnicodes)
            {
                if (unicodes.Contains(unicode) && GetVariationGlyph(unicode, selector, out uint glyph))
                    glyphset.Add(glyph);
            }
        }
    }

    /// <summary><c>cmap_accelerator_t::closure_symbol_unicodes</c>.</summary>
    public void ClosureSymbolUnicodes(Set unicodes)
    {
        _dmap.ClosureSymbolUnicodes(unicodes);
        _base.ClosureSymbolUnicodes(unicodes);
    }
}

/// <summary><c>cmap::subset</c> and the subtable serializers.</summary>
internal static class CmapSubset
{
    private static bool FilterForSubset(ReadOnlySpan<byte> t, ushort p, ushort e, int sub) =>
        (p == 0 && e == 3) || (p == 0 && e == 4) || (p == 3 && e == 0) || (p == 3 && e == 1) || (p == 3 && e == 10) ||
        CmapReader.IsVariationSelector(t, sub);

    public static bool Subset(SubsetContext c) => Subset(c, isDmap: false);

    /// <summary><c>DMAP::subset</c>: a DMAP is subset like a cmap, without the Unicode-record requirements.</summary>
    public static bool SubsetDmap(SubsetContext c) => Subset(c, isDmap: true);

    private static bool Subset(SubsetContext c, bool isDmap)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!CmapReader.Sanitize(t)) return false;
        List<int> records = [];
        int n = CmapReader.RecordCount(t);
        bool unicodeBmp = false, unicodeUcs4 = false, msBmp = false, msUcs4 = false, msSymbol = false, hasFormat12 = false;
        for (int i = 0; i < n; i++)
        {
            (ushort p, ushort e, int sub) = CmapReader.Record(t, i);
            if (!FilterForSubset(t, p, e, sub)) continue;
            records.Add(i);
            if (CmapReader.Format(t, sub) == 12) hasFormat12 = true;
            if (p == 0 && e == 3) unicodeBmp = true;
            else if (p == 0 && e == 4) unicodeUcs4 = true;
            else if (p == 3 && e == 1) msBmp = true;
            else if (p == 3 && e == 10) msUcs4 = true;
            else if (p == 3 && e == 0) msSymbol = true;
        }
        if (records.Count == 0) return false;
        if (!isDmap && !hasFormat12 && !unicodeBmp && !msBmp && !msSymbol) return false;
        if (!isDmap && hasFormat12 && !unicodeUcs4 && !msUcs4 && !msSymbol) return false;

        List<(uint Cp, uint Gid)> it = [];
        foreach ((uint cp, uint gid) in c.Plan.UnicodeToNewGidList)
            if (gid != Set.Invalid) it.Add((cp, gid));

        return Serialize(c, it, records, false);
    }

    private sealed class UnicodesCache(byte[] table, uint numGlyphs)
    {
        private readonly Dictionary<int, Set> _cache = [];

        public Set SetFor(int subtable)
        {
            if (!_cache.TryGetValue(subtable, out Set? s))
            {
                s = new Set();
                int dataSize = subtable < table.Length ? table.Length - subtable : 0;
                CmapReader.CollectUnicodes(table, subtable, s, numGlyphs, dataSize);
                _cache[subtable] = s;
            }
            return s;
        }
    }

    private static bool IsFirstRecordForEncoding(ReadOnlySpan<byte> t, ushort p, ushort e, int sub, Set seen)
    {
        if (CmapReader.IsVariationSelector(t, sub)) return true;
        uint encoding = ((uint)p << 16) | e;
        if (seen.Contains(encoding)) return false;
        seen.Add(encoding);
        return true;
    }

    private static bool Serialize(SubsetContext c, List<(uint Cp, uint Gid)> it, List<int> records, bool dropFormat4)
    {
        Serializer s = c.Serializer;
        byte[] table = c.SourceArray;
        ReadOnlySpan<byte> t = table;
        int root = s.Head;
        if (s.AllocateSize(4) < 0) return false;
        s.PutU16(root, 0);

        int format4objidx = 0, format12objidx = 0, format14objidx = 0, format15objidx = 0;
        Serializer.Snapshot snap = s.TakeSnapshot();
        UnicodesCache cache = new(table, (uint)c.Plan.Source.GlyphCount);
        Set seen = new();
        foreach (int ri in records)
        {
            if (s.InError) return false;
            (ushort p, ushort e, int sub) = CmapReader.Record(t, ri);
            int format = CmapReader.Format(t, sub);
            if (format is not (4 or 12 or 14 or 15)) continue;
            if (!IsFirstRecordForEncoding(t, p, e, sub, seen)) continue;
            Set unicodesSet = cache.SetFor(sub);
            if (!dropFormat4 && format == 4)
            {
                CopyRecord(c, p, e, sub, Filter(it, unicodesSet), 4, ref format4objidx);
                if (s.InError && s.OnlyOverflow)
                {
                    s.Revert(snap);
                    return SerializeRetry(c, it, records, root);
                }
            }
            else if (format == 12)
            {
                if (CanDrop(t, p, e, sub, unicodesSet, cache, it, records)) continue;
                CopyRecord(c, p, e, sub, Filter(it, unicodesSet), 12, ref format12objidx);
            }
            else if (format == 14) CopyRecord(c, p, e, sub, it, 14, ref format14objidx);
            else if (format == 15) CopyRecord(c, p, e, sub, it, 15, ref format15objidx);
        }
        int length = s.Length;
        int available = length > 4 ? length - 4 : 0;
        s.CheckAssignU16(root + 2, available / 8, SerializeError.IntOverflow);
        return !dropFormat4 || format12objidx != 0;
    }

    // cmap4 overflowed: the C++ reverts to the snapshot taken after the header and re-serializes
    // from the header (extend_min on the same position is a no-op), dropping format 4.
    private static bool SerializeRetry(SubsetContext c, List<(uint Cp, uint Gid)> it, List<int> records, int root)
    {
        Serializer s = c.Serializer;
        // The revert left head just past the 4-byte header; rewind to the header itself.
        s.HeadPos = root;
        return Serialize(c, it, records, true);
    }

    private static List<(uint Cp, uint Gid)> Filter(List<(uint Cp, uint Gid)> it, Set set)
    {
        List<(uint, uint)> r = new(it.Count);
        foreach ((uint cp, uint gid) x in it)
            if (set.Contains(x.cp)) r.Add(x);
        return r;
    }

    private static bool CanDrop(ReadOnlySpan<byte> t, ushort p, ushort e, int sub, Set cmap12Unicodes, UnicodesCache cache,
        List<(uint Cp, uint Gid)> it, List<int> records)
    {
        foreach ((uint cp, _) in it)
            if (cmap12Unicodes.Contains(cp) && cp >= 0x10000) return false;

        uint targetPlatform, targetEncoding;
        uint targetLanguage = CmapReader.Language(t, sub);
        if (p == 0 && e == 4) { targetPlatform = 0; targetEncoding = 3; }
        else if (p == 3 && e == 10) { targetPlatform = 3; targetEncoding = 1; }
        else return false;

        foreach (int ri in records)
        {
            (ushort rp, ushort re, int rsub) = CmapReader.Record(t, ri);
            if (rp != targetPlatform || re != targetEncoding || CmapReader.Language(t, rsub) != targetLanguage) continue;
            Set sibling = cache.SetFor(rsub);
            int a = 0, b = 0;
            while (true)
            {
                while (a < it.Count && !cmap12Unicodes.Contains(it[a].Cp)) a++;
                while (b < it.Count && !sibling.Contains(it[b].Cp)) b++;
                if (a >= it.Count || b >= it.Count) return a >= it.Count && b >= it.Count;
                if (it[a].Cp != it[b].Cp) return false;
                a++;
                b++;
            }
        }
        return false;
    }

    /// <summary><c>EncodingRecord::copy</c>.</summary>
    private static void CopyRecord(SubsetContext c, ushort p, ushort e, int sub, List<(uint Cp, uint Gid)> it, int format, ref int objidx)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        int rec = s.AllocateSize(8, false);
        if (rec < 0) return;
        s.PutU16(rec, p);
        s.PutU16(rec + 2, e);
        s.PutU32(rec + 4, 0);
        if (objidx == 0)
        {
            s.Push();
            int originLength = s.Length;
            switch (format)
            {
                case 4: SerializeFormat4(s, it); break;
                case 12: SerializeFormat12(s, it); break;
                case 14:
                case 15: SerializeFormat14(c, sub, format); break;
            }
            if (s.Length > originLength && !s.InError) objidx = s.PopPack();
            else s.PopDiscard();
        }
        if (objidx == 0)
        {
            s.Revert(snap);
            return;
        }
        s.AddLink32(rec + 4, objidx);
    }

    // ---- format 4 ----

    private delegate void RangeWriter(uint start, uint end, int delta);

    private static void ToRanges(List<(uint Cp, uint Gid)> it, Action<uint, uint, int> writer)
    {
        uint startCp = 0, prevRunStartCp = 0, runStartCp = 0, endCp = 0, lastGid = 0;
        int runLength, delta, prevDelta;
        int i = 0;
        while (i < it.Count)
        {
            (uint cp0, uint g0) = it[i];
            startCp = cp0;
            prevRunStartCp = startCp;
            runStartCp = startCp;
            endCp = startCp;
            lastGid = g0;
            runLength = 1;
            prevDelta = 0;
            delta = (int)(lastGid - startCp);
            bool firstSubRange = true;
            i++;
            while (i < it.Count)
            {
                (uint nextCp, uint nextGid) = it[i];
                if (nextCp != endCp + 1) break;
                if (nextGid == lastGid + 1)
                {
                    endCp = nextCp;
                    runLength++;
                    lastGid = nextGid;
                    i++;
                    continue;
                }
                int splitCost = firstSubRange ? 8 : 16;
                int runCost = runLength * 2;
                if (runCost >= splitCost)
                {
                    CommitCurrentRange(startCp, prevRunStartCp, runStartCp, endCp, delta, prevDelta, splitCost, writer);
                    startCp = nextCp;
                }
                firstSubRange = false;
                prevRunStartCp = runStartCp;
                runStartCp = nextCp;
                endCp = nextCp;
                prevDelta = delta;
                delta = (int)(nextGid - runStartCp);
                runLength = 1;
                lastGid = nextGid;
                i++;
            }
            CommitCurrentRange(startCp, prevRunStartCp, runStartCp, endCp, delta, prevDelta, 8, writer);
        }
        if (endCp != 0xFFFF) writer(0xFFFF, 0xFFFF, 1);
    }

    private static void CommitCurrentRange(uint start, uint prevRunStart, uint runStart, uint end, int runDelta, int previousRunDelta,
        int splitCost, Action<uint, uint, int> writer)
    {
        bool shouldSplit = false;
        if (start < runStart && runStart < end)
        {
            int runCost = (int)(end - runStart + 1) * 2;
            if (runCost >= splitCost) shouldSplit = true;
        }
        if (shouldSplit)
        {
            if (start == prevRunStart) writer(start, runStart - 1, previousRunDelta);
            else writer(start, runStart - 1, 0);
            writer(runStart, end, runDelta);
            return;
        }
        if (start == runStart)
        {
            writer(start, end, runDelta);
            return;
        }
        writer(start, end, 0);
    }

    private static void SerializeFormat4(Serializer c, List<(uint Cp, uint Gid)> all)
    {
        List<(uint Cp, uint Gid)> it = new(all.Count);
        foreach ((uint Cp, uint Gid) x in all)
            if (x.Cp <= 0xFFFF) it.Add(x);
        if (it.Count == 0) return;

        int tableInitpos = c.Length;
        int pos = c.Head;
        if (c.AllocateSize(14) < 0) return;
        c.PutU16(pos, 4);

        int segcount = 0;
        ToRanges(it, (_, _, _) => segcount++);

        int endCode = c.AllocateSize(2 * segcount, false);
        c.AllocateSize(2);
        int startCode = c.AllocateSize(2 * segcount, false);
        int idDelta = c.AllocateSize(2 * segcount, false);
        if (endCode < 0 || startCode < 0 || idDelta < 0) return;
        int index = 0;
        ToRanges(it, (start, end, delta) =>
        {
            c.PutU16(startCode + (index * 2), start);
            c.PutU16(endCode + (index * 2), end);
            c.PutI16(idDelta + (index * 2), delta);
            index++;
        });

        // serialize_rangeoffset_glyid
        Dictionary<uint, uint> cpToGid = new(it.Count);
        foreach ((uint cp, uint gid) in it) cpToGid[cp] = gid;
        int idRangeOffset = c.AllocateSize(2 * segcount);
        if (!c.CheckSuccess(idRangeOffset >= 0)) return;
        for (int i = 0; i < segcount; i++)
        {
            if (c.GetI16(idDelta + (i * 2)) != 0) continue;
            uint s0 = c.GetU16(startCode + (i * 2)), e0 = c.GetU16(endCode + (i * 2));
            bool useDelta = true;
            for (uint cp = s0; cp <= e0; cp++)
            {
                uint gid = cpToGid.TryGetValue(cp, out uint g) ? g : 0;
                if (gid != cp) { useDelta = false; break; }
            }
            if (useDelta) continue;
            c.PutU16(idRangeOffset + (i * 2), (uint)(2 * (((c.Head - idRangeOffset) / 2) - i)));
            for (uint cp = s0; cp <= e0; cp++)
            {
                uint gid = cpToGid.TryGetValue(cp, out uint g) ? g : Set.Invalid;
                c.WriteU16(gid);
            }
        }
        if (c.InError) return;

        long length = c.Length - tableInitpos;
        c.PutU16(pos + 2, (uint)length);
        if ((ushort)length != length)
        {
            c.Err(SerializeError.IntOverflow);
            return;
        }
        c.PutU16(pos + 6, (uint)(segcount * 2));
        int entrySelector = Math.Max(1, BitLength((uint)segcount)) - 1;
        int searchRange = 2 * (1 << entrySelector);
        c.PutU16(pos + 10, (uint)entrySelector);
        c.PutU16(pos + 8, (uint)searchRange);
        c.PutU16(pos + 12, (uint)(segcount * 2 > searchRange ? (2 * segcount) - searchRange : 0));
    }

    internal static int BitLength(uint v) => v == 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount(v);

    // ---- format 12 ----

    private static void SerializeFormat12(Serializer c, List<(uint Cp, uint Gid)> it)
    {
        if (it.Count == 0) return;
        int tableInitpos = c.Length;
        int pos = c.Head;
        if (c.AllocateSize(16) < 0) return;
        uint startCharCode = uint.MaxValue, endCharCode = uint.MaxValue, glyphId = 0;
        foreach ((uint cp, uint gid) in it)
        {
            if (startCharCode == uint.MaxValue)
            {
                startCharCode = endCharCode = cp;
                glyphId = gid;
            }
            else if (!(cp - 1 == endCharCode && gid == glyphId + (cp - startCharCode)))
            {
                WriteGroup(c, startCharCode, endCharCode, glyphId);
                startCharCode = endCharCode = cp;
                glyphId = gid;
            }
            else endCharCode = cp;
        }
        WriteGroup(c, startCharCode, endCharCode, glyphId);
        if (c.InError) return;
        c.PutU16(pos, 12);
        c.PutU16(pos + 2, 0);
        uint length = (uint)(c.Length - tableInitpos);
        c.PutU32(pos + 4, length);
        c.PutU32(pos + 12, (length - 16) / 12);
    }

    private static void WriteGroup(Serializer c, uint s, uint e, uint g)
    {
        int p = c.AllocateSize(12, false);
        if (p < 0) return;
        c.PutU32(p, s);
        c.PutU32(p + 4, e);
        c.PutU32(p + 8, g);
    }

    // ---- format 14 / 15 ----

    private static void SerializeFormat14(SubsetContext ctx, int srcSub, int format)
    {
        Serializer c = ctx.Serializer;
        ReadOnlySpan<byte> t = ctx.SourceArray;
        SubsetPlan plan = ctx.Plan;
        Serializer.Snapshot snap = c.TakeSnapshot();
        int tableInitpos = c.Length;
        int initTail = c.TailPos;
        int pos = c.Head;
        if (c.AllocateSize(10) < 0) return;
        c.PutU16(pos, (uint)format);
        int msize = format == 15 ? 6 : 5;

        List<(int Def, int NonDef)> objIndices = [];
        int n = (int)Math.Min(R.U32(t, srcSub + 6), int.MaxValue);
        for (int i = n - 1; i >= 0; i--)
        {
            int r = srcSub + 10 + (i * 11);
            uint vs = R.U24(t, r);
            if (!plan.Unicodes.Contains(vs)) continue;
            (int d, int nd) = CopyVariationSelectorRecord(c, t, srcSub, r, msize, plan);
            if (d != 0 || nd != 0) objIndices.Add((d, nd));
        }

        if (c.Length - tableInitpos == 10)
        {
            c.Revert(snap);
            return;
        }
        int tailLen = initTail - c.TailPos;
        c.CheckAssignU32(pos + 2, c.Length - tableInitpos + tailLen, SerializeError.IntOverflow);
        int count = (c.Length - tableInitpos - 10) / 11;
        c.CheckAssignU32(pos + 6, count, SerializeError.IntOverflow);

        // Reverse the records (written in reverse order), then link.
        Span<byte> recs = c.Span(pos + 10, count * 11);
        Span<byte> tmp = stackalloc byte[11];
        for (int a = 0, b = count - 1; a < b; a++, b--)
        {
            recs.Slice(a * 11, 11).CopyTo(tmp);
            recs.Slice(b * 11, 11).CopyTo(recs.Slice(a * 11, 11));
            tmp.CopyTo(recs.Slice(b * 11, 11));
        }
        for (int i = 0; i < objIndices.Count; i++)
        {
            int j = objIndices.Count - 1 - i;
            int rec = pos + 10 + (j * 11);
            c.AddLink32(rec + 3, objIndices[i].Def);
            c.AddLink32(rec + 7, objIndices[i].NonDef);
        }
    }

    private static (int, int) CopyVariationSelectorRecord(Serializer c, ReadOnlySpan<byte> t, int baseSub, int r, int msize, SubsetPlan plan)
    {
        Serializer.Snapshot snap = c.TakeSnapshot();
        int outp = c.Embed(t.Slice(r, 11));
        if (outp < 0) return (0, 0);
        c.PutU32(outp + 3, 0);
        c.PutU32(outp + 7, 0);
        uint defaultUvs = R.U32(t, r + 3), nonDefaultUvs = R.U32(t, r + 7);

        int nonDefaultObjidx = 0;
        if (nonDefaultUvs != 0)
        {
            c.Push();
            if (CopyNonDefaultUvs(c, t, baseSub + (int)nonDefaultUvs, msize, plan)) nonDefaultObjidx = c.PopPack();
            else c.PopDiscard();
        }
        int defaultObjidx = 0;
        if (defaultUvs != 0)
        {
            c.Push();
            if (CopyDefaultUvs(c, t, baseSub + (int)defaultUvs, plan.Unicodes)) defaultObjidx = c.PopPack();
            else c.PopDiscard();
        }
        if (defaultObjidx == 0 && nonDefaultObjidx == 0) c.Revert(snap);
        return (defaultObjidx, nonDefaultObjidx);
    }

    private static bool CopyNonDefaultUvs(Serializer c, ReadOnlySpan<byte> t, int nd, int msize, SubsetPlan plan)
    {
        uint m = R.U32(t, nd);
        List<int> keep = [];
        for (uint k = 0; k < m; k++)
        {
            int e = nd + 4 + (int)(k * msize);
            if (!R.Has(t, e, msize)) break;
            uint u = R.U24(t, e);
            uint g = msize == 6 ? R.U24(t, e + 3) : R.U16(t, e + 3);
            if (plan.Unicodes.Contains(u) || plan.GlyphsRequested.Contains(g)) keep.Add(e);
        }
        if (keep.Count == 0) return false;
        if (c.WriteU32((uint)keep.Count) < 0) return false;
        foreach (int e in keep)
        {
            uint g = msize == 6 ? R.U24(t, e + 3) : R.U16(t, e + 3);
            uint ng = plan.GlyphMap.TryGetValue(g, out uint x) ? x : Set.Invalid;
            int p = c.AllocateSize(msize, false);
            if (p < 0) return false;
            c.PutU24(p, R.U24(t, e));
            if (msize == 6) c.PutU24(p + 3, ng); else c.PutU16(p + 3, ng);
        }
        return true;
    }

    private static bool CopyDefaultUvs(Serializer c, ReadOnlySpan<byte> t, int d, Set unicodes)
    {
        int outPos = c.Head;
        Serializer.Snapshot snap = c.TakeSnapshot();
        if (c.WriteU32(0) < 0) return false;
        int initLen = c.Length;
        uint len = R.U32(t, d);
        int bitStorage = CmapSubset.BitLength(len);
        if (len > unicodes.Population * (ulong)bitStorage)
        {
            uint start = Set.Invalid, end = Set.Invalid;
            foreach (uint u in unicodes)
            {
                if (!DefaultUvsHas(t, d, len, u)) continue;
                if (start == Set.Invalid)
                {
                    start = u;
                    end = start - 1;
                }
                if (end + 1 != u || end - start == 255)
                {
                    WriteRange(c, start, end - start);
                    start = u;
                }
                end = u;
            }
            if (start != Set.Invalid) WriteRange(c, start, end - start);
        }
        else
        {
            uint lastCode = Set.Invalid;
            int count = -1;
            for (uint i = 0; i < len; i++)
            {
                int r = d + 4 + (int)(i * 4);
                if (!R.Has(t, r, 4)) break;
                uint curEntry = R.U24(t, r) - 1;
                uint end = curEntry + R.U8(t, r + 3) + 2;
                while (unicodes.Next(ref curEntry) && curEntry < end)
                {
                    count++;
                    if (lastCode == Set.Invalid) lastCode = curEntry;
                    else if (lastCode + count != curEntry || count > 255)
                    {
                        WriteRange(c, lastCode, (uint)(count - 1));
                        lastCode = curEntry;
                        count = 0;
                    }
                }
            }
            if (lastCode != Set.Invalid) WriteRange(c, lastCode, (uint)count);
        }
        if (c.Length - initLen == 0)
        {
            c.Revert(snap);
            return false;
        }
        return c.CheckAssignU32(outPos, (c.Length - initLen) / 4, SerializeError.IntOverflow);
    }

    private static void WriteRange(Serializer c, uint start, uint additional)
    {
        int p = c.AllocateSize(4, false);
        if (p < 0) return;
        c.PutU24(p, start);
        c.PutU8(p + 3, additional);
    }

    private static bool DefaultUvsHas(ReadOnlySpan<byte> t, int d, uint len, uint u)
    {
        int lo = 0, hi = (int)len - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int r = d + 4 + (mid * 4);
            uint s = R.U24(t, r);
            if (u < s) hi = mid - 1;
            else if (u > s + R.U8(t, r + 3)) lo = mid + 1;
            else return true;
        }
        return false;
    }
}
