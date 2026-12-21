// Port of the table accelerators hb-ot-font uses: hb-ot-cmap-table.hh, hb-ot-hmtx-table.hh,
// hb-ot-post-table.hh, hb-ot-os2-table.hh, hb-ot-hhea-table.hh, hb-ot-vorg-table.hh, glyf extents.
using HarfBuzz.Tables;

namespace HarfBuzz.OT;

internal static class OtTags
{
    public static uint T(string s) => ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];

    public static readonly uint Head = T("head"), Maxp = T("maxp"), Cmap = T("cmap"), Dmap = T("DMAP"), Hmtx = T("hmtx"), Hhea = T("hhea"),
        Vmtx = T("vmtx"), Vhea = T("vhea"), Os2 = T("OS/2"), Post = T("post"), Glyf = T("glyf"), Loca = T("loca"),
        Cff = T("CFF "), Cff2 = T("CFF2"), Vorg = T("VORG"), Gdef = T("GDEF"), Gsub = T("GSUB"), Gpos = T("GPOS"),
        Kern = T("kern"), Morx = T("morx"), Mort = T("mort"), Kerx = T("kerx"), Trak = T("trak"), Ankr = T("ankr"),
        Fvar = T("fvar"), Avar = T("avar"), Gvar = T("gvar"), Hvar = T("HVAR"), Vvar = T("VVAR"), Mvar = T("MVAR"), Varc = T("VARC"),
        Name = T("name"), Sbix = T("sbix"), Cbdt = T("CBDT"), Cblc = T("CBLC"), Colr = T("COLR"), Cpal = T("CPAL"),
        Base = T("BASE"), Math = T("MATH"), Feat = T("feat"), Ltag = T("ltag"),
        // The beyond-64k companion tables (uppercase tags).
        BigMaxp = T("MAXP"), BigHhea = T("HHEA"), BigHmtx = T("HMTX"), BigVhea = T("VHEA"), BigVmtx = T("VMTX"),
        BigGlyf = T("GLYF"), BigLoca = T("LOCA"), BigGvar = T("GVAR");
}

/// <summary>Per-face accelerators for the OpenType font functions (<c>hb_ot_face_t</c>).</summary>
internal sealed class OtFace
{
    public readonly Face Face;
    public readonly CmapAccelerator Cmap;
    public readonly MetricsAccelerator Hmtx;
    public readonly MetricsAccelerator Vmtx;
    public readonly int GlyphCount;
    private readonly int _glyf, _glyfLength, _loca, _locaLength;
    private readonly bool _longLoca;
    private readonly PostNames _post;

    public OtFace(Face face)
    {
        Face = face;
        GlyphCount = face.GlyphCount;
        _os2Valid = SanitizeOs2(face.Table(OtTags.Os2));
        ReadOnlySpan<byte> os2 = Os2;
        Os2Version = os2.Length >= 2 ? R.U16(os2, 0) : -1;
        // OS2::get_font_page: only version 0 has one (the Null OS/2 reads as version 0, page 0).
        Cmap = new CmapAccelerator(face, Os2Version == 0 ? (R.U16(os2, 62) & 0xFF00) : 0);
        Hmtx = MetricsAccelerator.Create(face, horizontal: true);
        Vmtx = MetricsAccelerator.Create(face, horizontal: false);
        _post = new PostNames(face);

        // glyf_accelerator_t: valid formats only; the beyond-64k GLYF/LOCA pair wins when both exist.
        ReadOnlySpan<byte> head = face.Head;
        int indexToLocFormat = R.I16(head, 50), glyphDataFormat = R.I16(head, 52);
        _longLoca = indexToLocFormat != 0;
        if (indexToLocFormat is >= 0 and <= 1 && glyphDataFormat is >= 0 and <= 1)
        {
            uint glyfTag = OtTags.Glyf, locaTag = OtTags.Loca;
            if (face.Table(OtTags.T("GLYF")).Length > 0 && face.Table(OtTags.T("LOCA")).Length > 0)
            {
                glyfTag = OtTags.T("GLYF");
                locaTag = OtTags.T("LOCA");
                GlyfExtended = true;
            }
            _glyfLength = face.Table(glyfTag).Length;
            _glyf = _glyfLength > 0 ? face.TableOffset(glyfTag) : 0;
            _locaLength = face.Table(locaTag).Length;
            _loca = _locaLength > 0 ? face.TableOffset(locaTag) : 0;
            GlyfGlyphCount = Math.Min(Math.Max(1, _locaLength / (_longLoca ? 4 : 2)) - 1, face.GlyphCount);
        }
    }

    public int Os2Version { get; }

    private Layout.Gdef? _gdef;
    private Layout.GsubGpos? _gsub, _gpos;

    public Layout.Gdef Gdef => _gdef ?? Interlocked.CompareExchange(ref _gdef, new Layout.Gdef(Face), null) ?? _gdef;

    public Layout.GsubGpos Gsub => _gsub ?? Interlocked.CompareExchange(ref _gsub, new Layout.GsubGpos(Face, gsub: true), null) ?? _gsub;

    public Layout.GsubGpos Gpos => _gpos ?? Interlocked.CompareExchange(ref _gpos, new Layout.GsubGpos(Face, gsub: false), null) ?? _gpos;

    private readonly bool _os2Valid;

    /// <summary>The OS/2 table as <c>face->table.OS2</c> holds it: empty when <c>OS2::sanitize</c> rejects it.</summary>
    public ReadOnlySpan<byte> Os2 => _os2Valid ? Face.Table(OtTags.Os2) : default;

    /// <summary><c>OS2::sanitize</c>: the version 0 fields, then the tail of each later version.</summary>
    internal static bool SanitizeOs2(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        if (t.Length < 78)
        {
            return false;
        }
        int version = R.U16(t, 0);
        int size = version >= 5 ? 100 : version >= 2 ? 96 : version >= 1 ? 86 : 78;
        return t.Length >= size;
    }

    public bool UseTypoMetrics
    {
        get
        {
            ReadOnlySpan<byte> os2 = Os2;
            return os2.Length >= 78 && (R.U16(os2, 62) & (1 << 7)) != 0;
        }
    }

    private Cff1? _cff1;

    /// <summary>The CFF accelerator (<c>IsValid</c> false when the font has no usable CFF table).</summary>
    public Cff1 Cff1 => _cff1 ?? Interlocked.CompareExchange(ref _cff1, new Cff1(Face), null) ?? _cff1;

    private Cff2? _cff2;

    private int _cblcState; // 0 unknown, 1 sane, 2 rejected
    private int _avarState;
    private int _svgState;

    private int _colrState, _cpalState, _sbixState, _gvarState, _varcState, _hvarState, _vvarState, _mvarState;

    /// <summary>The HVAR table as <c>hmtx_accelerator_t</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Hvar
    {
        get
        {
            if (_hvarState == 0)
            {
                _hvarState = Var.Hvar.Sanitize(Face.Table(OtTags.Hvar), vertical: false) ? 1 : 2;
            }
            return _hvarState == 1 ? Face.Table(OtTags.Hvar) : default;
        }
    }

    /// <summary>The VVAR table as <c>vmtx_accelerator_t</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Vvar
    {
        get
        {
            if (_vvarState == 0)
            {
                _vvarState = Var.Hvar.Sanitize(Face.Table(OtTags.Vvar), vertical: true) ? 1 : 2;
            }
            return _vvarState == 1 ? Face.Table(OtTags.Vvar) : default;
        }
    }

    /// <summary>The MVAR table as <c>face->table.MVAR</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Mvar
    {
        get
        {
            if (_mvarState == 0)
            {
                _mvarState = Var.Mvar.Sanitize(Face.Table(OtTags.Mvar)) ? 1 : 2;
            }
            return _mvarState == 1 ? Face.Table(OtTags.Mvar) : default;
        }
    }

    /// <summary>The VARC table as <c>VARC::accelerator_t</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Varc
    {
        get
        {
            if (_varcState == 0)
            {
                _varcState = OT.Varc.Sanitize(Face.Table(OtTags.Varc)) ? 1 : 2;
            }
            return _varcState == 1 ? Face.Table(OtTags.Varc) : default;
        }
    }

    /// <summary>
    /// The gvar table as <c>gvar_accelerator_t</c> holds it (<c>hb_dual_accelerator_t</c>): the beyond-64k GVAR
    /// when it sanitizes and has data, else gvar; empty when <c>sanitize_shallow</c> rejects it.
    /// </summary>
    public ReadOnlySpan<byte> Gvar
    {
        get
        {
            if (_gvarState == 0)
            {
                ReadOnlySpan<byte> big = Face.Table(OtTags.BigGvar);
                _gvarState = !big.IsEmpty && SanitizeGvar(big, (uint)GlyphCount, wide: true) && R.U32(big, 0) != 0 ? 3
                    : SanitizeGvar(Face.Table(OtTags.Gvar), (uint)GlyphCount, wide: false) ? 1 : 2;
            }
            return _gvarState switch
            {
                1 => Face.Table(OtTags.Gvar),
                3 => Face.Table(OtTags.BigGvar),
                _ => default,
            };
        }
    }

    /// <summary>The <see cref="Gvar"/> in use is GVAR (24-bit glyph count and GlyphVariationData offsets).</summary>
    public bool GvarWide
    {
        get
        {
            _ = Gvar;
            return _gvarState == 3;
        }
    }

    /// <summary>
    /// <c>gvar_GVAR::sanitize_shallow</c>: version 1, the shared tuples and an offset for each of the face's
    /// glyphs and one past the last; the glyph variation data is checked when it is read. GVAR's glyph count
    /// is 24-bit, which moves the fields after it one byte.
    /// </summary>
    internal static bool SanitizeGvar(ReadOnlySpan<byte> t, uint numGlyphs, bool wide)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        int w = wide ? 1 : 0;
        var c = new Sanitizer(t, numGlyphs);
        return c.CheckStruct(0, 20 + w) && c.U16(0) == 1 &&
            c.CheckStruct(8, 4) && c.CheckArray(c.U32(8), (long)c.U16(4) * c.U16(6), 2) &&
            c.CheckArray(20 + w, (long)numGlyphs + 1, (c.U16(14 + w) & 1) != 0 ? 4 : 2);
    }

    /// <summary>The COLR table as <c>COLR::accelerator_t</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Colr
    {
        get
        {
            if (_colrState == 0)
            {
                _colrState = Color.ColorSanitize.Colr(Face.Table(OtTags.Colr)) ? 1 : 2;
            }
            return _colrState == 1 ? Face.Table(OtTags.Colr) : default;
        }
    }

    /// <summary>The CPAL table as <c>face->table.CPAL</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Cpal
    {
        get
        {
            if (_cpalState == 0)
            {
                _cpalState = Color.ColorSanitize.Cpal(Face.Table(OtTags.Cpal)) ? 1 : 2;
            }
            return _cpalState == 1 ? Face.Table(OtTags.Cpal) : default;
        }
    }

    /// <summary>The sbix table as <c>sbix::accelerator_t</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlyMemory<byte> Sbix
    {
        get
        {
            if (_sbixState == 0)
            {
                _sbixState = Color.ColorSanitize.Sbix(Face.Table(OtTags.Sbix), (uint)GlyphCount) ? 1 : 2;
            }
            return _sbixState == 1 ? Face.ReferenceTable(new Tag(OtTags.Sbix)) : default;
        }
    }

    /// <summary>The SVG table as <c>face->table.SVG</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Svg
    {
        get
        {
            if (_svgState == 0)
            {
                _svgState = Color.Svg.Sanitize(Face.Table(OtTags.T("SVG "))) ? 1 : 2;
            }
            return _svgState == 1 ? Face.Table(OtTags.T("SVG ")) : default;
        }
    }

    /// <summary>The avar table as <c>face->table.avar</c> holds it: empty when the sanitizer rejects it.</summary>
    public ReadOnlySpan<byte> Avar
    {
        get
        {
            if (_avarState == 0)
            {
                _avarState = Var.Avar.Sanitize(Face.Table(OtTags.Avar)) ? 1 : 2;
            }
            return _avarState == 1 ? Face.Table(OtTags.Avar) : default;
        }
    }

    /// <summary>The CBLC and CBDT tables as <c>CBDT::accelerator_t</c> holds them: empty when the sanitizer rejects them.</summary>
    public ReadOnlySpan<byte> Cblc
    {
        get
        {
            if (_cblcState == 0)
            {
                _cblcState = Color.Cbdt.SanitizeCblc(Face.Table(OtTags.Cblc)) ? 1 : 2;
            }
            return _cblcState == 1 ? Face.Table(OtTags.Cblc) : default;
        }
    }

    public ReadOnlySpan<byte> Cbdt
    {
        get
        {
            ReadOnlySpan<byte> cbdt = Face.Table(OtTags.Cbdt);
            return cbdt.Length >= 4 && R.U16(cbdt, 0) is 2 or 3 ? cbdt : default;
        }
    }

    /// <summary>The CFF2 accelerator (<c>IsValid</c> false when the font has no usable CFF2 table).</summary>
    public Cff2 Cff2 => _cff2 ?? Interlocked.CompareExchange(ref _cff2, new Cff2(Face), null) ?? _cff2;

    /// <summary>glyf_accelerator_t::extended: the beyond-64k GLYF/LOCA pair is in use.</summary>
    public readonly bool GlyfExtended;

    /// <summary>glyf_accelerator_t::num_glyphs.</summary>
    public readonly int GlyfGlyphCount;

    public bool HasGlyf => GlyfGlyphCount != 0;

    public ReadOnlySpan<byte> GlyphData(uint glyph) => GlyphData(glyph, out _);

    /// <summary>
    /// <c>glyf_accelerator_t::glyph_for_gid</c>: the glyph's bytes; <paramref name="valid"/> is false for the
    /// default <c>Glyph ()</c> HarfBuzz returns for an out-of-range glyph or loca entry (whose gid is -1).
    /// </summary>
    public ReadOnlySpan<byte> GlyphData(uint glyph, out bool valid)
    {
        valid = false;
        if (glyph >= GlyfGlyphCount)
        {
            return default;
        }
        ReadOnlySpan<byte> d = Face.Data.Span;
        ReadOnlySpan<byte> loca = d.Slice(_loca, _locaLength);
        int start, end;
        if (_longLoca)
        {
            start = (int)R.U32(loca, (int)glyph * 4);
            end = (int)R.U32(loca, ((int)glyph + 1) * 4);
            if (!R.Has(loca, ((int)glyph + 1) * 4, 4))
            {
                return default;
            }
        }
        else
        {
            if (!R.Has(loca, ((int)glyph + 1) * 2, 2))
            {
                return default;
            }
            start = R.U16(loca, (int)glyph * 2) * 2;
            end = R.U16(loca, ((int)glyph + 1) * 2) * 2;
        }
        if (start < 0 || end < start || end > _glyfLength)
        {
            return default;
        }
        valid = true;
        return d.Slice(_glyf + start, end - start);
    }

    /// <summary>glyf header extents (unscaled, with lsb as x bearing), like GlyphHeader::get_extents_without_var_scaled.</summary>
    public bool TryGetGlyfExtents(uint glyph, out int xBearing, out int yBearing, out int width, out int height)
    {
        xBearing = yBearing = width = height = 0;
        if (glyph >= GlyfGlyphCount)
        {
            return false;
        }
        ReadOnlySpan<byte> g = GlyphData(glyph);
        if (g.Length < 10 || R.I16(g, 0) == 0)
        {
            return true; // Empty glyph; zero extents.
        }
        int xMin = R.I16(g, 2), yMin = R.I16(g, 4), xMax = R.I16(g, 6), yMax = R.I16(g, 8);
        int lsb = Math.Min(xMin, xMax);
        Hmtx.TryGetLeadingBearing(glyph, ref lsb);
        xBearing = lsb;
        yBearing = Math.Max(yMin, yMax);
        width = Math.Max(xMin, xMax) - Math.Min(xMin, xMax);
        height = Math.Min(yMin, yMax) - Math.Max(yMin, yMax);
        return true;
    }

    public string? GetGlyphName(uint glyph) => _post.Get(glyph) ?? Cff1.GetGlyphName(glyph);

    /// <summary>The glyph with the given name, from post or CFF charset.</summary>
    public bool TryGetGlyphFromName(ReadOnlySpan<char> name, out uint glyph)
    {
        if (_post.TryFind(name, out glyph))
        {
            return true;
        }
        if (Cff1.TryGetGlyphFromName(name, out glyph))
        {
            return true;
        }
        glyph = 0;
        return false;
    }

    /// <summary>
    /// <c>VORG::get_y_origin</c> when the table has data: version 1 (16-bit glyph ids) or the beyond-64k version 2
    /// (24-bit glyph ids and count); a table that fails <c>VORG::sanitize</c> has none.
    /// </summary>
    public bool TryGetVorg(uint glyph, out int y)
    {
        ReadOnlySpan<byte> vorg = Face.Table(OtTags.Vorg);
        y = 0;
        int major = R.U16(vorg, 0);
        int w = major == 2 ? 3 : 2;
        // VORGFormat1_2::sanitize: check_struct, the version, vertYOrigins.sanitize_shallow.
        if (major is not (1 or 2) || vorg.Length < 6 + w)
        {
            return false;
        }
        int n = (int)Layout.LT.Value(vorg, 6, w);
        int recordSize = w + 2;
        if (!R.Has(vorg, 6 + w, (long)n * recordSize))
        {
            return false;
        }
        y = R.I16(vorg, 4);
        int lo = 0, hi = n - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int rec = 6 + w + (mid * recordSize);
            uint g = Layout.LT.Value(vorg, rec, w);
            if (g < glyph)
            {
                lo = mid + 1;
            }
            else if (g > glyph)
            {
                hi = mid - 1;
            }
            else
            {
                y = R.I16(vorg, rec + w);
                break;
            }
        }
        return true;
    }
}

/// <summary>hmtx/vmtx accelerator (<c>hmtxvmtx::accelerator_t</c>).</summary>
internal sealed class MetricsAccelerator
{
    private readonly Layout.TableBytes _table;
    private readonly int _numLongMetrics;
    private readonly int _numBearings;
    private readonly int _numAdvances;
    private readonly int _defaultAdvance;

    /// <summary>
    /// <c>hmtx_accelerator_t</c> / <c>vmtx_accelerator_t</c> (<c>hb_dual_accelerator_t</c>): the beyond-64k
    /// HMTX/VMTX with HHEA/VHEA's 32-bit metric count when it has data, else hmtx/vmtx with hhea/vhea.
    /// </summary>
    public static MetricsAccelerator Create(Face face, bool horizontal)
    {
        var upper = new MetricsAccelerator(face, horizontal ? OtTags.BigHmtx : OtTags.BigVmtx,
            horizontal ? OtTags.BigHhea : OtTags.BigVhea, horizontal, wideCount: true);
        return upper.HasData ? upper
            : new MetricsAccelerator(face, horizontal ? OtTags.Hmtx : OtTags.Vmtx, horizontal ? OtTags.Hhea : OtTags.Vhea, horizontal, wideCount: false);
    }

    /// <summary>
    /// The hhea/vhea table as <c>hhea_accelerator_t</c> / <c>vhea_accelerator_t</c> read it (<c>HB_DUAL_GET</c>):
    /// HHEA/VHEA when it sanitizes, else hhea/vhea when it does, else empty. The fields read here (up to
    /// numberOfLongMetrics) are at the same offsets in both.
    /// </summary>
    public static ReadOnlySpan<byte> Hea(Face face, bool horizontal)
    {
        ReadOnlySpan<byte> t = face.Table(horizontal ? OtTags.BigHhea : OtTags.BigVhea);
        if (t.Length >= 38 && R.U16(t, 0) == 1)
        {
            return t;
        }
        t = face.Table(horizontal ? OtTags.Hhea : OtTags.Vhea);
        return t.Length >= 36 && R.U16(t, 0) == 1 ? t : default;
    }

    private MetricsAccelerator(Face face, uint tag, uint heaTag, bool horizontal, bool wideCount)
    {
        ReadOnlySpan<byte> hea = face.Table(heaTag);
        long numLong = wideCount ? (hea.Length >= 38 && R.U16(hea, 0) == 1 ? R.U32(hea, 34) : 0)
            : hea.Length >= 36 && R.U16(hea, 0) == 1 ? R.U16(hea, 34) : 0;
        _defaultAdvance = horizontal ? face.Upem / 2 : face.Upem;
        _table = new Layout.TableBytes(face.ReferenceTable(new Tag(tag)));
        int len = _table.Length;
        if ((len & 1) != 0)
        {
            len--;
        }
        _numLongMetrics = (int)Math.Min(numLong, len / 4);
        len -= _numLongMetrics * 4;
        int numBearings = face.GlyphCount;
        if (numBearings < _numLongMetrics)
        {
            numBearings = _numLongMetrics;
        }
        if ((numBearings - _numLongMetrics) * 2 > len)
        {
            numBearings = _numLongMetrics + (len / 2);
        }
        len -= (numBearings - _numLongMetrics) * 2;
        if (_numLongMetrics == 0)
        {
            numBearings = 0;
        }
        _numBearings = numBearings;
        _numAdvances = numBearings + (len / 2);
    }

    public bool HasData => _numBearings != 0;

    private ReadOnlySpan<byte> Table => _table.Span;

    public void TryGetLeadingBearing(uint glyph, ref int lsb)
    {
        if (glyph < _numLongMetrics)
        {
            lsb = R.I16(Table, ((int)glyph * 4) + 2);
            return;
        }
        if (glyph >= _numBearings)
        {
            lsb = 0;
            return;
        }
        lsb = R.I16(Table, (_numLongMetrics * 4) + (((int)glyph - _numLongMetrics) * 2));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public int GetAdvance(uint glyph)
    {
        if (glyph < _numBearings)
        {
            return R.U16(Table, (int)Math.Min(glyph, (uint)_numLongMetrics - 1) * 4);
        }
        return _numAdvances == 0 ? _defaultAdvance : 0;
    }

    /// <summary>The scaled advances of <paramref name="count"/> glyphs (<c>get_glyph_h/v_advances</c> without variations).</summary>
    public void GetAdvances(ReadOnlySpan<GlyphInfo> info, Span<GlyphPosition> pos, long mult, bool vertical)
    {
        ReadOnlySpan<byte> table = Table;
        uint numBearings = (uint)_numBearings;
        uint lastLong = (uint)_numLongMetrics - 1;
        int fallback = _numAdvances == 0 ? _defaultAdvance : 0;
        for (int i = 0; i < info.Length; i++)
        {
            uint glyph = info[i].Codepoint;
            int v = glyph < numBearings ? R.U16(table, (int)Math.Min(glyph, lastLong) * 4) : fallback;
            int scaled = Font.EmMult(v, mult);
            ref GlyphPosition p = ref pos[i];
            if (vertical)
            {
                p.YAdvance = scaled;
            }
            else
            {
                p.XAdvance = scaled;
            }
        }
    }
}

/// <summary>post table glyph names (<c>post::accelerator_t</c>).</summary>
internal sealed class PostNames
{
    private readonly Face _face;
    private readonly uint _version;
    private readonly int[] _indexToOffset = [];
    private readonly int _pool;
    private readonly int _numIndices;

    public PostNames(Face face)
    {
        _face = face;
        ReadOnlySpan<byte> t = face.Table(OtTags.Post);
        if (t.Length < 32)
        {
            return;
        }
        _version = R.U32(t, 0);
        if (_version != 0x00020000)
        {
            return;
        }
        _numIndices = R.U16(t, 32);
        if (!R.Has(t, 34, (long)_numIndices * 2))
        {
            _version = 0;
            return;
        }
        _pool = 34 + (_numIndices * 2);
        var offsets = new List<int>();
        for (int p = _pool; offsets.Count < 65535 && p < t.Length && p + t[p] < t.Length; p += 1 + t[p])
        {
            offsets.Add(p - _pool);
        }
        _indexToOffset = [.. offsets];
    }

    public string? Get(uint glyph)
    {
        if (_version == 0x00010000)
        {
            return glyph < StaticTables.MacGlyphNames.Length ? StaticTables.MacGlyphNames[glyph] : null;
        }
        if (_version != 0x00020000 || glyph >= _numIndices)
        {
            return null;
        }
        ReadOnlySpan<byte> t = _face.Table(OtTags.Post);
        int index = R.U16(t, 34 + ((int)glyph * 2));
        if (index < StaticTables.MacGlyphNames.Length)
        {
            return StaticTables.MacGlyphNames[index];
        }
        index -= StaticTables.MacGlyphNames.Length;
        if (index >= _indexToOffset.Length)
        {
            return null;
        }
        int at = _pool + _indexToOffset[index];
        int len = t[at];
        return len == 0 ? null : System.Text.Encoding.Latin1.GetString(t.Slice(at + 1, len));
    }

    /// <summary>
    /// <c>post::accelerator_t::get_glyph_from_name</c>: a binary search over the glyphs sorted by name (by length,
    /// then bytes) with HarfBuzz's own unstable sort, so a name the font repeats finds the glyph HarfBuzz finds.
    /// </summary>
    public bool TryFind(ReadOnlySpan<char> name, out uint glyph)
    {
        glyph = 0;
        int count = _version == 0x00010000 ? StaticTables.MacGlyphNames.Length : _version == 0x00020000 ? _numIndices : 0;
        if (count == 0 || name.IsEmpty)
        {
            return false;
        }
        byte[][] names = _sortedNames ?? Interlocked.CompareExchange(ref _sortedNames, SortNames(count), null) ?? _sortedNames!;
        ushort[] gids = _sortedGids!;
        // The caller's name as bytes: names are Latin-1 here, as they are decoded.
        Span<byte> key = name.Length <= 256 ? stackalloc byte[name.Length] : new byte[name.Length];
        for (int i = 0; i < name.Length; i++)
        {
            key[i] = name[i] <= 0xFF ? (byte)name[i] : (byte)'?';
        }
        // hb_bsearch with cmp_key: name (o).cmp (key).
        int min = 0, max = count - 1;
        while (min <= max)
        {
            int mid = (int)(((uint)min + (uint)max) / 2);
            int c = CompareNames(key, names[mid]);
            if (c < 0)
            {
                max = mid - 1;
            }
            else if (c > 0)
            {
                min = mid + 1;
            }
            else
            {
                glyph = gids[mid];
                return true;
            }
        }
        return false;
    }

    // The names in sorted order, and their glyphs (gids_sorted_by_name).
    private byte[][]? _sortedNames;
    private ushort[]? _sortedGids;

    /// <summary><c>hb_bytes_t::cmp</c> as <c>a.cmp (b)</c> is used for sorting: by length, then <c>memcmp</c>.</summary>
    private static int CompareNames(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) =>
        a.Length != b.Length ? a.Length - b.Length : a.SequenceCompareTo(b);

    private readonly struct NameOrder(byte[][] names) : HbSort.IComparer<ushort>
    {
        public int Compare(in ushort a, in ushort b) => CompareNames(names[a], names[b]);
    }

    private byte[][] SortNames(int count)
    {
        var byGlyph = new byte[count][];
        for (int g = 0; g < count; g++)
        {
            byGlyph[g] = NameBytes((uint)g);
        }
        var gids = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            gids[i] = (ushort)i;
        }
        HbSort.Sort(gids.AsSpan(), new NameOrder(byGlyph));
        var sorted = new byte[count][];
        for (int i = 0; i < count; i++)
        {
            sorted[i] = byGlyph[gids[i]];
        }
        _sortedGids = gids;
        return sorted;
    }

    /// <summary><c>find_glyph_name</c>: the name's bytes, empty when there is none.</summary>
    private byte[] NameBytes(uint glyph)
    {
        if (_version == 0x00010000)
        {
            return glyph < StaticTables.MacGlyphNames.Length ? System.Text.Encoding.Latin1.GetBytes(StaticTables.MacGlyphNames[glyph]) : [];
        }
        if (glyph >= _numIndices)
        {
            return [];
        }
        ReadOnlySpan<byte> t = _face.Table(OtTags.Post);
        int index = R.U16(t, 34 + ((int)glyph * 2));
        if (index < StaticTables.MacGlyphNames.Length)
        {
            return System.Text.Encoding.Latin1.GetBytes(StaticTables.MacGlyphNames[index]);
        }
        index -= StaticTables.MacGlyphNames.Length;
        if (index >= _indexToOffset.Length)
        {
            return [];
        }
        int at = _pool + _indexToOffset[index];
        return t.Slice(at + 1, t[at]).ToArray();
    }
}

/// <summary>cmap accelerator: best subtable plus the variation selector subtable (<c>cmap::accelerator_t</c>).</summary>
internal sealed partial class CmapAccelerator
{
    private enum Mode : byte
    {
        Normal,
        Symbol,
        SymbolSimpArabic,
        SymbolTradArabic,
        MacRoman,
        Ascii,
    }

    private readonly ReadOnlyMemory<byte> _cmap;
    private readonly int _subtable = -1; // offset within the cmap table
    private readonly int _subtableLength;
    private readonly int _uvs = -1;
    private readonly int _uvsMappingSize = 5; // UVSMapping: 5 bytes in format 14, 6 (24-bit glyph) in format 15
    private readonly Mode _mode;

    /// <summary><c>find_best_subtable</c>'s symbol flag: the (3, 0) subtable was chosen (whatever the font page).</summary>
    private readonly bool _symbolSubtable;

    // Unicode → nominal glyph cache (hb_cache_t<21, 16, 8>, the cmap cache hb-ot-font kept in hb_ot_font_t):
    // each entry holds the code point's high 13 bits above the glyph; written in one aligned 32-bit store, so
    // threads sharing the face see either a valid entry or a miss. Only found glyphs are cached.
    private readonly uint[] _cache = CreateCache();

    private static uint[] CreateCache()
    {
        var cache = new uint[256];
        cache.AsSpan().Fill(uint.MaxValue);
        return cache;
    }

    /// <summary>
    /// <c>cmap_accelerator_t</c>: a DMAP table (a cmap-format table that overrides the cmap) is consulted first,
    /// for nominal and variation glyphs; null when the face has no usable DMAP.
    /// </summary>
    private readonly CmapAccelerator? _dmap;

    public CmapAccelerator(Face face, int fontPage)
        : this(face, fontPage, OtTags.Cmap)
    {
        var dmap = new CmapAccelerator(face, fontPage, OtTags.Dmap);
        if (!dmap._cmap.IsEmpty)
        {
            _dmap = dmap;
        }
    }

    /// <summary><c>cmap::accelerator_t (face, table_tag)</c>.</summary>
    private CmapAccelerator(Face face, int fontPage, uint tableTag)
    {
        _cmap = face.ReferenceTable(new Tag(tableTag));
        if (!Sanitize(_cmap.Span))
        {
            _cmap = ReadOnlyMemory<byte>.Empty;
        }
        ReadOnlySpan<byte> t = _cmap.Span;
        if (t.Length == 0)
        {
            return;
        }
        int n = R.U16(t, 2);
        int st;
        Mode mode = Mode.Normal;
        if ((st = FindSubtable(t, n, 3, 0)) >= 0)
        {
            _symbolSubtable = true;
            // OS2::get_font_page: only symbol fonts look at the font page.
            mode = fontPage switch
            {
                0 => Mode.Symbol,
                0xB200 => Mode.SymbolSimpArabic,
                0xB300 => Mode.SymbolTradArabic,
                _ => Mode.Normal,
            };
        }
        else if ((st = FindSubtable(t, n, 3, 10)) >= 0 || (st = FindSubtable(t, n, 0, 6)) >= 0 || (st = FindSubtable(t, n, 0, 4)) >= 0
            || (st = FindSubtable(t, n, 3, 1)) >= 0 || (st = FindSubtable(t, n, 0, 3)) >= 0 || (st = FindSubtable(t, n, 0, 2)) >= 0 || (st = FindSubtable(t, n, 0, 1)) >= 0 || (st = FindSubtable(t, n, 0, 0)) >= 0)
        {
        }
        else if ((st = FindSubtable(t, n, 1, 0)) >= 0)
        {
            mode = Mode.MacRoman;
        }
        else if ((st = FindSubtable(t, n, 1, 0xFFFF)) >= 0)
        {
            mode = Mode.Ascii;
        }
        _subtable = st;
        _mode = mode;
        if (st >= 0)
        {
            _subtableLength = t.Length - st;
        }
        // find_variation_selector_subtable: a format 15 subtable wins, else the last format 14 one.
        for (int i = 0; i < n; i++)
        {
            int rec = 4 + (i * 8);
            if (R.U16(t, rec) != 0 || R.U16(t, rec + 2) != 5)
            {
                continue;
            }
            int off = (int)R.U32(t, rec + 4);
            int format = R.U16(t, off);
            if (format == 15)
            {
                _uvs = off;
                _uvsMappingSize = 6;
                break;
            }
            if (format == 14)
            {
                _uvs = off;
            }
        }
    }

    /// <summary>
    /// <c>cmap::find_subtable</c>: HarfBuzz's binary search of the encoding records by platform, then
    /// encoding (0xFFFF matches any); a record with a null offset is not a subtable.
    /// </summary>
    private static int FindSubtable(ReadOnlySpan<byte> t, int n, int platform, int encoding)
    {
        int min = 0, max = n - 1;
        while (min <= max)
        {
            int mid = (int)(((uint)min + (uint)max) / 2);
            int rec = 4 + (mid * 8);
            int c = platform.CompareTo(R.U16(t, rec));
            if (c == 0 && encoding != 0xFFFF)
            {
                c = encoding.CompareTo(R.U16(t, rec + 2));
            }
            if (c < 0)
            {
                max = mid - 1;
            }
            else if (c > 0)
            {
                min = mid + 1;
            }
            else
            {
                int off = (int)R.U32(t, rec + 4);
                return off != 0 ? off : -1;
            }
        }
        return -1;
    }

    /// <summary><c>cmap::sanitize</c>: version 0, every encoding record and the subtable it points to.</summary>
    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 4) || c.U16(0) != 0)
        {
            return false;
        }
        int n = c.U16(2);
        if (!c.CheckArray(4, n, 8))
        {
            return false;
        }
        for (int i = 0; i < n; i++)
        {
            long rec = 4 + (i * 8L);
            if (!c.CheckStruct(rec, 8))
            {
                return false;
            }
            uint off = c.U32(rec + 4);
            if (off != 0 && !SanitizeSubtable(ref c, off))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>CmapSubtable::sanitize</c>; formats 2 and 8 (and unknown ones) are not checked.</summary>
    private static bool SanitizeSubtable(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        switch (c.U16(p))
        {
            case 0:
                return c.CheckStruct(p, 6 + 256);
            case 4:
                return c.CheckStruct(p, 14) && c.CheckRange(p + 14, 2 + (4L * c.U16(p + 6)));
            case 6:
                // CmapSubtableTrimmed<HBUINT16>: ArrayOf<HBGlyphID16, HBUINT16> at 8.
                return c.CheckStruct(p, 10) && c.CheckStruct(p + 8, 2) && c.CheckRange(p + 10, c.U16(p + 8) * 2L);
            case 10:
                return c.CheckStruct(p, 20) && c.CheckStruct(p + 16, 4) && c.CheckArray(p + 20, c.U32(p + 16), 2);
            case 12 or 13:
                return c.CheckStruct(p, 16) && c.CheckStruct(p + 12, 4) && c.CheckArray(p + 16, c.U32(p + 12), 12);
            case 14:
                return SanitizeUvs(ref c, p, 5);
            case 15:
                return SanitizeUvs(ref c, p, 6);
            default:
                return true;
        }
    }

    /// <summary><c>CmapSubtableFormat14_15::sanitize</c>: the records, then each default and non-default UVS table.</summary>
    private static bool SanitizeUvs(ref Sanitizer c, long p, int mappingSize)
    {
        if (!c.CheckStruct(p, 10) || !c.CheckStruct(p + 6, 4))
        {
            return false;
        }
        uint n = c.U32(p + 6);
        if (!c.CheckArray(p + 10, n, 11))
        {
            return false;
        }
        for (uint i = 0; i < n; i++)
        {
            long rec = p + 10 + (i * 11L);
            if (!c.CheckStruct(rec, 11))
            {
                return false;
            }
            uint defaultUvs = c.U32(rec + 3), nonDefaultUvs = c.U32(rec + 7);
            if (defaultUvs != 0 && !(c.CheckStruct(p + defaultUvs, 4) && c.CheckArray(p + defaultUvs + 4, c.U32(p + defaultUvs), 4)))
            {
                return false;
            }
            if (nonDefaultUvs != 0 && !(c.CheckStruct(p + nonDefaultUvs, 4) && c.CheckArray(p + nonDefaultUvs + 4, c.U32(p + nonDefaultUvs), mappingSize)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ValidFormat(ReadOnlySpan<byte> t, int off) => R.U16(t, off) is 0 or 4 or 6 or 10 or 12 or 13 or 14;

    public bool HasData => _subtable >= 0;

    public bool GetNominalGlyph(uint unicode, out uint glyph)
    {
        if (_dmap is not null && _dmap.GetNominalGlyph(unicode, out glyph))
        {
            return true;
        }
        uint v = _cache[unicode & 0xFF];
        // An empty entry (all ones) never matches: its tag 0xFFFF is above any 13-bit code point tag.
        if (((unicode >> 21) | ((v >> 16) ^ (unicode >> 8))) == 0)
        {
            glyph = v & 0xFFFF;
            return true;
        }
        if (!GetNominalGlyphUncached(unicode, out glyph))
        {
            return false;
        }
        if ((unicode >> 21) == 0 && glyph <= 0xFFFF)
        {
            _cache[unicode & 0xFF] = ((unicode >> 8) << 16) | glyph;
        }
        return true;
    }

    private bool GetNominalGlyphUncached(uint unicode, out uint glyph)
    {
        glyph = 0;
        if (_subtable < 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = _cmap.Span[_subtable..];
        switch (_mode)
        {
            case Mode.Normal:
                return Lookup(t, unicode, out glyph);
            case Mode.Symbol:
                if (Lookup(t, unicode, out glyph))
                {
                    return true;
                }
                return unicode <= 0xFF && Lookup(t, 0xF000 + unicode, out glyph);
            case Mode.SymbolSimpArabic or Mode.SymbolTradArabic:
            {
                if (Lookup(t, unicode, out glyph))
                {
                    return true;
                }
                uint c = _mode == Mode.SymbolSimpArabic ? ArabicPua.SimpMap(unicode) : ArabicPua.TradMap(unicode);
                return c != 0 && Lookup(t, c, out glyph);
            }
            case Mode.Ascii:
                return unicode < 0x80 && Lookup(t, unicode, out glyph);
            case Mode.MacRoman:
                if (unicode < 0x80 && Lookup(t, unicode, out glyph))
                {
                    return true;
                }
                // unicode_to_macroman compares with _hb_cmp_operator<uint16_t, uint16_t>: the code point is
                // truncated to 16 bits, so U+100A0 finds U+00A0 as in HarfBuzz.
                int i = StaticTables.UnicodeToMacRomanKeys.BinarySearch((ushort)unicode);
                return i >= 0 && Lookup(t, StaticTables.UnicodeToMacRomanValues[i], out glyph);
        }
        return false;
    }

    public enum Variant : byte
    {
        NotFound,
        Found,
        UseDefault,
    }

    public bool GetVariationGlyph(uint unicode, uint selector, out uint glyph)
    {
        glyph = 0;
        Variant result = _dmap is null ? Variant.NotFound : _dmap.GetGlyphVariant(unicode, selector, out glyph);
        if (result == Variant.NotFound)
        {
            result = GetGlyphVariant(unicode, selector, out glyph);
        }
        switch (result)
        {
            case Variant.NotFound:
                return false;
            case Variant.Found:
                return true;
            case Variant.UseDefault:
                break;
        }
        return GetNominalGlyph(unicode, out glyph);
    }

    /// <summary>cmap format 14 lookup.</summary>
    public Variant GetGlyphVariant(uint unicode, uint selector, out uint glyph)
    {
        glyph = 0;
        if (_uvs < 0)
        {
            return Variant.NotFound;
        }
        ReadOnlySpan<byte> t = _cmap.Span[_uvs..];
        uint n = R.U32(t, 6);
        int lo = 0, hi = (int)Math.Min(n, (uint)(t.Length / 11)) - 1;
        int rec = -1;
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
            return Variant.NotFound;
        }
        int defaultUvs = (int)R.U32(t, rec + 3);
        int nonDefaultUvs = (int)R.U32(t, rec + 7);
        if (defaultUvs != 0)
        {
            ReadOnlySpan<byte> d = R.From(t, defaultUvs);
            uint count = R.U32(d, 0);
            int l = 0, h = (int)Math.Min(count, (uint)(d.Length / 4)) - 1;
            while (l <= h)
            {
                int m = (l + h) >>> 1;
                uint start = R.U24(d, 4 + (m * 4));
                uint end = start + R.U8(d, 4 + (m * 4) + 3);
                if (unicode < start)
                {
                    h = m - 1;
                }
                else if (unicode > end)
                {
                    l = m + 1;
                }
                else
                {
                    return Variant.UseDefault;
                }
            }
        }
        if (nonDefaultUvs != 0)
        {
            ReadOnlySpan<byte> d = R.From(t, nonDefaultUvs);
            uint count = R.U32(d, 0);
            int size = _uvsMappingSize;
            int l = 0, h = (int)Math.Min(count, (uint)(d.Length / size)) - 1;
            while (l <= h)
            {
                int m = (l + h) >>> 1;
                uint u = R.U24(d, 4 + (m * size));
                if (unicode < u)
                {
                    h = m - 1;
                }
                else if (unicode > u)
                {
                    l = m + 1;
                }
                else
                {
                    glyph = size == 6 ? R.U24(d, 4 + (m * 6) + 3) : R.U16(d, 4 + (m * 5) + 3);
                    return glyph != 0 ? Variant.Found : Variant.NotFound;
                }
            }
        }
        return Variant.NotFound;
    }

    private static bool Lookup(ReadOnlySpan<byte> s, uint cp, out uint glyph)
    {
        glyph = 0;
        switch (R.U16(s, 0))
        {
            case 0:
                if (cp > 255)
                {
                    return false;
                }
                glyph = R.U8(s, 6 + (int)cp);
                return glyph != 0 && R.Has(s, 6 + (int)cp, 1);
            case 4:
                return Format4(s, cp, out glyph);
            case 6:
            {
                uint first = R.U16(s, 6), count = R.U16(s, 8);
                if (cp - first >= count)
                {
                    return false;
                }
                glyph = R.U16(s, 10 + ((int)(cp - first) * 2));
                return glyph != 0;
            }
            case 10:
            {
                uint first = R.U32(s, 12), count = R.U32(s, 16);
                if (cp - first >= count)
                {
                    return false;
                }
                glyph = R.U16(s, 20 + ((int)(cp - first) * 2));
                return glyph != 0;
            }
            case 12:
            case 13:
            {
                bool f13 = R.U16(s, 0) == 13;
                uint n = R.U32(s, 12);
                int lo = 0, hi = (int)Math.Min(n, (uint)(s.Length / 12)) - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    int rec = 16 + (mid * 12);
                    uint start = R.U32(s, rec), end = R.U32(s, rec + 4);
                    if (cp < start)
                    {
                        hi = mid - 1;
                    }
                    else if (cp > end)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        uint g = R.U32(s, rec + 8);
                        if (!f13)
                        {
                            g += cp - start;
                        }
                        glyph = g;
                        return glyph != 0;
                    }
                }
                return false;
            }
            default:
                return false;
        }
    }

    private static bool Format4(ReadOnlySpan<byte> s, uint cp, out uint glyph)
    {
        glyph = 0;
        if (cp > 0xFFFF)
        {
            return false;
        }
        int segCount = R.U16(s, 6) / 2;
        // get_subtable_data_size: the bytes from the subtable to the end of cmap (the length field is not used).
        int dataSize = s.Length;
        int endCount = 14;
        int startCount = endCount + (segCount * 2) + 2;
        int idDelta = startCount + (segCount * 2);
        int idRangeOffset = idDelta + (segCount * 2);
        int glyphIdArray = idRangeOffset + (segCount * 2);
        int valuesOffset = 16 + (8 * segCount);
        int glyphIdArrayLength = dataSize > valuesOffset ? (dataSize - valuesOffset) / 2 : 0;
        int lo = 0, hi = segCount - 1, i = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint last = R.U16(s, endCount + (mid * 2));
            uint first = R.U16(s, startCount + (mid * 2));
            if (cp > last)
            {
                lo = mid + 1;
            }
            else if (cp < first)
            {
                hi = mid - 1;
            }
            else
            {
                i = mid;
                break;
            }
        }
        if (i < 0)
        {
            return false;
        }
        uint gid;
        uint rangeOffset = R.U16(s, idRangeOffset + (i * 2));
        uint delta = R.U16(s, idDelta + (i * 2));
        if (rangeOffset == 0)
        {
            gid = cp + delta;
        }
        else
        {
            long index = (rangeOffset / 2) + (cp - R.U16(s, startCount + (i * 2))) + i - segCount;
            if (index < 0 || index >= glyphIdArrayLength)
            {
                return false;
            }
            gid = R.U16(s, glyphIdArray + ((int)index * 2));
            if (gid == 0)
            {
                return false;
            }
            gid += delta;
        }
        gid &= 0xFFFF;
        if (gid == 0)
        {
            return false;
        }
        glyph = gid;
        return true;
    }
}
