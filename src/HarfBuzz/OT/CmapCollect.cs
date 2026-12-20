// Port of the collect_unicodes / collect_mapping / collect_variation_* walks of hb-ot-cmap-table.hh
// (hb_face_collect_unicodes, hb_face_collect_nominal_glyph_mapping, hb_face_collect_variation_*).
namespace HarfBuzz.OT;

internal sealed partial class CmapAccelerator
{
    // 15.2's cmap_accelerator_t: the base cmap, then the DMAP override (whose mappings win).

    /// <summary><c>collect_unicodes</c>.</summary>
    public void CollectUnicodes(Set output, uint numGlyphs)
    {
        CollectUnicodesCore(output, numGlyphs);
        _dmap?.CollectUnicodesCore(output, numGlyphs);
    }

    /// <summary><c>collect_mapping</c>.</summary>
    public void CollectMapping(Set unicodes, Map mapping, uint numGlyphs)
    {
        CollectMappingCore(unicodes, mapping, numGlyphs);
        _dmap?.CollectMappingCore(unicodes, mapping, numGlyphs);
    }

    /// <summary><c>collect_variation_selectors</c>.</summary>
    public void CollectVariationSelectors(Set output)
    {
        CollectVariationSelectorsCore(output);
        _dmap?.CollectVariationSelectorsCore(output);
    }

    /// <summary><c>collect_variation_unicodes</c>.</summary>
    public void CollectVariationUnicodes(uint selector, Set output)
    {
        CollectVariationUnicodesCore(selector, output);
        _dmap?.CollectVariationUnicodesCore(selector, output);
    }

    private const uint UnicodeMax = 0x10FFFF;

    /// <summary><c>cmap::accelerator_t::collect_unicodes</c>: the code points of the chosen subtable.</summary>
    private void CollectUnicodesCore(Set output, uint numGlyphs)
    {
        CollectUnicodesCore(output, numGlyphs);
        _dmap?.CollectUnicodesCore(output, numGlyphs); // DMAP entries are collected after the cmap's (cmap_accelerator_t).
    }

    private void CollectUnicodesCore(Set output, uint numGlyphs)
    {
        if (_subtable < 0)
        {
            return;
        }
        ReadOnlySpan<byte> s = _cmap.Span[_subtable..];
        switch (R.U16(s, 0))
        {
            case 0:
                for (uint i = 0; i < 256; i++)
                {
                    if (R.U8(s, 6 + (int)i) != 0)
                    {
                        output.Add(i);
                    }
                }
                return;
            case 4:
                Format4Collect(s, output, null);
                return;
            case 6:
            {
                uint start = R.U16(s, 6), count = R.U16(s, 8);
                for (uint i = 0; i < count; i++)
                {
                    if (R.U16(s, 10 + (int)(i * 2)) != 0)
                    {
                        output.Add(start + i);
                    }
                }
                return;
            }
            case 10:
            {
                uint start = R.U32(s, 12), count = R.U32(s, 16);
                for (uint i = 0; i < count; i++)
                {
                    if (R.U16(s, 20 + (int)(i * 2)) != 0)
                    {
                        output.Add(start + i);
                    }
                }
                return;
            }
            case 12 or 13:
            {
                bool increment = R.U16(s, 0) == 12;
                uint next = 0;
                uint n = R.U32(s, 12);
                for (uint i = 0; i < n; i++)
                {
                    int rec = 16 + (int)(i * 12);
                    uint start = R.U32(s, rec);
                    uint end = Math.Min(R.U32(s, rec + 4), UnicodeMax);
                    if (start > end)
                    {
                        continue;
                    }
                    uint gid = R.U32(s, rec + 8);
                    if (gid == 0)
                    {
                        if (!increment)
                        {
                            continue;
                        }
                        start++;
                        gid++;
                        if (start > end)
                        {
                            continue;
                        }
                    }
                    if (gid >= numGlyphs)
                    {
                        continue;
                    }
                    if (increment && end - start >= numGlyphs - gid)
                    {
                        end = start + (numGlyphs - gid - 1);
                    }
                    start = Math.Max(start, next);
                    if (start > end)
                    {
                        continue;
                    }
                    output.AddRange(start, end);
                    next = end + 1;
                    if (next > UnicodeMax)
                    {
                        break;
                    }
                }
                return;
            }
            default:
                return;
        }
    }

    /// <summary><c>cmap::accelerator_t::collect_mapping</c>: code point → glyph of the chosen subtable.</summary>
    private void CollectMappingCore(Set unicodes, Map mapping, uint numGlyphs)
    {
        CollectMappingCore(unicodes, mapping, numGlyphs);
        _dmap?.CollectMappingCore(unicodes, mapping, numGlyphs); // DMAP entries are collected after the cmap's (cmap_accelerator_t).
    }

    private void CollectMappingCore(Set unicodes, Map mapping, uint numGlyphs)
    {
        if (_subtable < 0)
        {
            return;
        }
        ReadOnlySpan<byte> s = _cmap.Span[_subtable..];
        switch (R.U16(s, 0))
        {
            case 0:
                for (uint i = 0; i < 256; i++)
                {
                    uint g = R.U8(s, 6 + (int)i);
                    if (g != 0)
                    {
                        unicodes.Add(i);
                        mapping.Set(i, g);
                    }
                }
                return;
            case 4:
                Format4Collect(s, unicodes, mapping);
                return;
            case 6 or 10:
            {
                bool f10 = R.U16(s, 0) == 10;
                uint start = f10 ? R.U32(s, 12) : R.U16(s, 6);
                uint count = f10 ? R.U32(s, 16) : R.U16(s, 8);
                int array = f10 ? 20 : 10;
                for (uint i = 0; i < count; i++)
                {
                    uint g = R.U16(s, array + (int)(i * 2));
                    if (g != 0)
                    {
                        unicodes.Add(start + i);
                        mapping.Set(start + i, g);
                    }
                }
                return;
            }
            case 12 or 13:
            {
                bool f13 = R.U16(s, 0) == 13;
                uint increment = f13 ? 0u : 1u;
                uint lastEnd = 0;
                uint n = R.U32(s, 12);
                for (uint i = 0; i < n; i++)
                {
                    int rec = 16 + (int)(i * 12);
                    uint start = R.U32(s, rec);
                    uint end = Math.Min(R.U32(s, rec + 4), UnicodeMax);
                    if (start > end || start < lastEnd)
                    {
                        continue;
                    }
                    lastEnd = end;
                    uint gid = R.U32(s, rec + 8);
                    if (gid == 0)
                    {
                        if (f13)
                        {
                            continue;
                        }
                        start++;
                        gid++;
                    }
                    if (gid >= numGlyphs)
                    {
                        continue;
                    }
                    if (!f13 && unchecked(gid + end - start) >= numGlyphs)
                    {
                        end = start + numGlyphs - gid - 1;
                    }
                    unicodes.AddRange(start, end);
                    for (uint cp = start; cp <= end; cp++)
                    {
                        mapping.Set(cp, gid);
                        gid += increment;
                        if (cp == uint.MaxValue)
                        {
                            break;
                        }
                    }
                }
                return;
            }
            default:
                return;
        }
    }

    /// <summary>Format 4 <c>collect_unicodes</c> (mapping null) or <c>collect_mapping</c>.</summary>
    private static void Format4Collect(ReadOnlySpan<byte> s, Set output, Map? mapping)
    {
        uint segCount = (uint)R.U16(s, 6) / 2;
        int endCount = 14;
        int startCount = endCount + (int)(segCount * 2) + 2;
        int idDelta = startCount + (int)(segCount * 2);
        int idRangeOffset = idDelta + (int)(segCount * 2);
        int glyphIdArray = idRangeOffset + (int)(segCount * 2);
        uint valuesOffset = 16 + (8 * segCount);
        uint glyphIdArrayLength = (uint)s.Length > valuesOffset ? ((uint)s.Length - valuesOffset) / 2 : 0;
        uint count = segCount;
        if (count != 0 && R.U16(s, startCount + (int)((count - 1) * 2)) == 0xFFFF)
        {
            count--;
        }
        uint next = 0;
        for (uint i = 0; i < count; i++)
        {
            uint segStart = R.U16(s, startCount + (int)(i * 2));
            uint start = Math.Max(segStart, next);
            uint end = R.U16(s, endCount + (int)(i * 2));
            if (start > end)
            {
                continue;
            }
            next = end + 1;
            uint rangeOffset = R.U16(s, idRangeOffset + (int)(i * 2));
            uint delta = R.U16(s, idDelta + (int)(i * 2));
            if (mapping is null)
            {
                output.AddRange(start, end);
            }
            for (uint cp = start; cp <= end; cp++)
            {
                uint gid;
                if (rangeOffset == 0)
                {
                    gid = (cp + delta) & 0xFFFF;
                }
                else
                {
                    uint index = unchecked((rangeOffset / 2) + (cp - segStart) + i - segCount);
                    if (index >= glyphIdArrayLength)
                    {
                        if (mapping is null)
                        {
                            output.RemoveRange(cp, end);
                        }
                        break;
                    }
                    gid = R.U16(s, glyphIdArray + (int)(index * 2));
                    if (gid != 0 && mapping is not null)
                    {
                        gid = (gid + delta) & 0xFFFF;
                    }
                }
                if (mapping is null)
                {
                    if (gid == 0)
                    {
                        output.Remove(cp);
                    }
                }
                else if (gid != 0)
                {
                    output.Add(cp);
                    mapping.Set(cp, gid);
                }
            }
        }
    }

    /// <summary><c>CmapSubtableFormat14_15::collect_variation_selectors</c>.</summary>
    private void CollectVariationSelectorsCore(Set output)
    {
        CollectVariationSelectorsCore(output);
        _dmap?.CollectVariationSelectorsCore(output); // DMAP entries are collected after the cmap's (cmap_accelerator_t).
    }

    private void CollectVariationSelectorsCore(Set output)
    {
        if (_uvs < 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = _cmap.Span[_uvs..];
        uint n = R.U32(t, 6);
        for (uint i = 0; i < n && 10 + ((i + 1) * 11) <= t.Length; i++)
        {
            output.Add(R.U24(t, 10 + (int)(i * 11)));
        }
    }

    /// <summary><c>collect_variation_unicodes</c>: the default and non-default code points of one selector.</summary>
    private void CollectVariationUnicodesCore(uint selector, Set output)
    {
        CollectVariationUnicodesCore(selector, output);
        _dmap?.CollectVariationUnicodesCore(selector, output); // DMAP entries are collected after the cmap's (cmap_accelerator_t).
    }

    private void CollectVariationUnicodesCore(uint selector, Set output)
    {
        if (_uvs < 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = _cmap.Span[_uvs..];
        uint n = R.U32(t, 6);
        int lo = 0, hi = (int)Math.Min(n, (uint)(t.Length / 11)) - 1, rec = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint vs = R.U24(t, 10 + (mid * 11));
            if (vs < selector)
            {
                lo = mid + 1;
            }
            else if (vs > selector)
            {
                hi = mid - 1;
            }
            else
            {
                rec = 10 + (mid * 11);
                break;
            }
        }
        if (rec < 0)
        {
            return;
        }
        int defaultUvs = (int)R.U32(t, rec + 3);
        int nonDefaultUvs = (int)R.U32(t, rec + 7);
        if (defaultUvs != 0)
        {
            ReadOnlySpan<byte> d = R.From(t, defaultUvs);
            uint count = R.U32(d, 0);
            for (uint i = 0; i < count && 4 + ((i + 1) * 4) <= d.Length; i++)
            {
                uint first = R.U24(d, 4 + (int)(i * 4));
                uint last = Math.Min(first + R.U8(d, 4 + (int)(i * 4) + 3), UnicodeMax);
                output.AddRange(first, last);
            }
        }
        if (nonDefaultUvs != 0)
        {
            ReadOnlySpan<byte> d = R.From(t, nonDefaultUvs);
            uint count = R.U32(d, 0);
            int size = _uvsMappingSize;
            for (uint i = 0; i < count && 4 + ((i + 1) * size) <= d.Length; i++)
            {
                output.Add(R.U24(d, 4 + (int)(i * size)));
            }
        }
    }
}
