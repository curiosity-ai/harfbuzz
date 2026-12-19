// Port of skrifa 0.40 charmap.rs (subtable selection, mapping and the mappings iterator) and of the
// read-fonts 0.37 cmap format 4 / 12 lookups and iterators (tables/cmap.rs) that it uses.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>
/// skrifa's <c>Charmap</c>: the codepoint subtable FreeType would pick (searching the encoding records in
/// reverse, preferring a symbol subtable, then UCS-4, then BMP), formats 4 and 12 only.
/// </summary>
internal sealed class AhCharmap
{
    private enum Format : byte
    {
        None,
        Format4,
        Format12,
    }

    private readonly ReadOnlyMemory<byte> _subtable;
    private readonly Format _format;
    private readonly int _segCount;
    private readonly uint _groupCount;
    private readonly uint _glyphCountLimit;

    public bool IsSymbol { get; }

    public AhCharmap(ReadOnlyMemory<byte> cmap, int glyphCount)
    {
        // CmapIterLimits::default_for_font: maxp glyph count, or u16::MAX without maxp.
        _glyphCountLimit = (uint)glyphCount;
        var c = cmap.Span;
        if (c.Length < 4)
        {
            return;
        }
        int numTables = U16(c, 2);
        if (4 + numTables * 8 > c.Length)
        {
            return;
        }
        int kind = 0; // MappingKind: None, UnicodeBmp, UnicodeFull, Symbol
        for (int i = numTables - 1; i >= 0; i--)
        {
            int rec = 4 + i * 8;
            int platform = U16(c, rec), encoding = U16(c, rec + 2);
            uint offset = U32(c, rec + 4);
            int candidate = (platform, encoding) switch
            {
                (3, 0) => 3,
                (3, 10) or (0, 4) => 2,
                (0, 5) => 0,
                (2, _) or (0, _) or (3, 1) => 1,
                _ => 0,
            };
            if (candidate <= kind)
            {
                continue;
            }
            if (offset > (uint)c.Length)
            {
                continue;
            }
            var sub = cmap[(int)offset..];
            if (!TryParse(sub.Span, out Format format, out int segCount, out uint groupCount))
            {
                continue;
            }
            kind = candidate;
            IsSymbol = candidate == 3;
            _subtable = sub;
            _format = format;
            _segCount = segCount;
            _groupCount = groupCount;
        }
    }

    public bool HasMap => _format != Format.None;

    private static bool TryParse(ReadOnlySpan<byte> s, out Format format, out int segCount, out uint groupCount)
    {
        format = Format.None;
        segCount = 0;
        groupCount = 0;
        if (s.Length < 2)
        {
            return false;
        }
        switch (U16(s, 0))
        {
            case 4:
                if (s.Length < 14)
                {
                    return false;
                }
                segCount = U16(s, 6) / 2;
                // endCode, reservedPad, startCode, idDelta, idRangeOffsets; the glyph array is the rest.
                if (14 + segCount * 8 + 2 > s.Length)
                {
                    return false;
                }
                format = Format.Format4;
                return true;
            case 12:
                if (s.Length < 16)
                {
                    return false;
                }
                groupCount = U32(s, 12);
                if (groupCount > (uint)(s.Length - 16) / 12)
                {
                    return false;
                }
                format = Format.Format12;
                return true;
            default:
                return false;
        }
    }

    /// <summary>The nominal glyph of <paramref name="codepoint"/>, or 0.</summary>
    public uint Map(uint codepoint)
    {
        uint gid = MapImpl(codepoint);
        if (gid == 0 && IsSymbol && codepoint <= 0xFF)
        {
            // HarfBuzz (and skrifa) duplicate U+F000..F0FF at U+0000..00FF for symbol fonts.
            gid = MapImpl(codepoint + 0xF000);
        }
        return gid;
    }

    private uint MapImpl(uint codepoint)
    {
        var s = _subtable.Span;
        switch (_format)
        {
            case Format.Format4:
            {
                if (codepoint > 0xFFFF)
                {
                    return 0;
                }
                int lo = 0, hi = _segCount;
                while (lo < hi)
                {
                    int i = (lo + hi) / 2;
                    int start = StartCode(s, i);
                    if (codepoint < start)
                    {
                        hi = i;
                    }
                    else if (codepoint > EndCode(s, i))
                    {
                        lo = i + 1;
                    }
                    else
                    {
                        return Lookup4(s, (int)codepoint, i, start);
                    }
                }
                return 0;
            }
            case Format.Format12:
            {
                uint lo = 0, hi = _groupCount;
                while (lo < hi)
                {
                    uint i = (lo + hi) / 2;
                    int g = 16 + (int)i * 12;
                    uint start = U32(s, g), end = U32(s, g + 4);
                    if (codepoint < start)
                    {
                        hi = i;
                    }
                    else if (codepoint > end)
                    {
                        lo = i + 1;
                    }
                    else
                    {
                        return unchecked(U32(s, g + 8) + (codepoint - start));
                    }
                }
                return 0;
            }
            case Format.None:
            default:
                return 0;
        }
    }

    private int EndCode(ReadOnlySpan<byte> s, int i) => U16(s, 14 + i * 2);

    private int StartCode(ReadOnlySpan<byte> s, int i) => U16(s, 16 + _segCount * 2 + i * 2);

    /// <summary>read-fonts' <c>Cmap4::lookup_glyph_id</c>.</summary>
    private uint Lookup4(ReadOnlySpan<byte> s, int codepoint, int index, int startCode)
    {
        int deltas = 16 + _segCount * 4;
        int rangeOffsets = deltas + _segCount * 2;
        int delta = I16(s, deltas + index * 2);
        int rangeOffset = U16(s, rangeOffsets + index * 2);
        if (rangeOffset == 0)
        {
            return (ushort)(codepoint + delta);
        }
        int offset = rangeOffset / 2 + (codepoint - startCode);
        offset = Math.Max(offset - (_segCount - index), 0);
        int glyphArray = rangeOffsets + _segCount * 2;
        int glyphArrayLength = (s.Length - glyphArray) / 2;
        if (offset >= glyphArrayLength)
        {
            return 0;
        }
        int gid = U16(s, glyphArray + offset * 2);
        return gid != 0 ? (ushort)(gid + delta) : 0u;
    }

    public MappingIterator Mappings() => new(this);

    /// <summary>skrifa's <c>Mappings</c>: every (codepoint, glyph) pair of the subtable, without .notdef.</summary>
    public struct MappingIterator(AhCharmap charmap)
    {
        private int _rangeIx = -1;
        private ulong _next, _end;
        private int _start4;
        private uint _startCode12, _refGlyph12;

        public bool MoveNext(out uint codepoint, out uint glyph)
        {
            while (true)
            {
                if (!Next(out codepoint, out glyph))
                {
                    return false;
                }
                if (glyph != 0)
                {
                    return true;
                }
            }
        }

        private bool Next(out uint codepoint, out uint glyph)
        {
            codepoint = 0;
            glyph = 0;
            var s = charmap._subtable.Span;
            switch (charmap._format)
            {
                case Format.Format4:
                    if (_rangeIx < 0)
                    {
                        _rangeIx = 0;
                        if (charmap._segCount == 0)
                        {
                            return false;
                        }
                        _start4 = charmap.StartCode(s, 0);
                        _next = (ulong)_start4;
                        _end = (ulong)charmap.EndCode(s, 0) + 1;
                    }
                    while (true)
                    {
                        if (_next < _end)
                        {
                            uint cp = (uint)_next++;
                            // A missing lookup and glyph 0 are both skipped by MoveNext.
                            codepoint = cp;
                            glyph = charmap.Lookup4(s, (int)(ushort)cp, _rangeIx, _start4);
                            return true;
                        }
                        _rangeIx++;
                        if (_rangeIx >= charmap._segCount)
                        {
                            return false;
                        }
                        ulong start = (ulong)charmap.StartCode(s, _rangeIx), end = (ulong)charmap.EndCode(s, _rangeIx) + 1;
                        ulong curEnd = _end;
                        _next = Math.Max(start, curEnd);
                        _end = Math.Max(end, curEnd);
                        _start4 = (ushort)_next;
                    }
                case Format.Format12:
                    if (_rangeIx < 0)
                    {
                        _rangeIx = 0;
                        if (!Group12(s, 0))
                        {
                            return false;
                        }
                    }
                    while (true)
                    {
                        if (_next < _end)
                        {
                            uint cp = (uint)_next++;
                            codepoint = cp;
                            glyph = unchecked(_refGlyph12 + (cp - _startCode12));
                            return true;
                        }
                        ulong prevEnd = _end;
                        _rangeIx++;
                        if (!Group12(s, _rangeIx))
                        {
                            return false;
                        }
                        if (_next < prevEnd)
                        {
                            _next = prevEnd;
                        }
                    }
                case Format.None:
                default:
                    return false;
            }
        }

        /// <summary>read-fonts' <c>cmap1213_iter_group</c> with the default limits.</summary>
        private bool Group12(ReadOnlySpan<byte> s, int index)
        {
            if ((uint)index >= charmap._groupCount)
            {
                return false;
            }
            int g = 16 + index * 12;
            uint start = U32(s, g);
            ulong end = (ulong)U32(s, g + 4) + 1;
            uint refGlyph = U32(s, g + 8);
            const ulong MaxChar = 0x10FFFF;
            ulong glyphLimit = (ulong)Math.Max(0L, (long)charmap._glyphCountLimit - refGlyph) + start;
            end = Math.Min(glyphLimit, Math.Min(end, MaxChar));
            _next = start;
            _end = end;
            _startCode12 = start;
            _refGlyph12 = refGlyph;
            return true;
        }
    }
}
