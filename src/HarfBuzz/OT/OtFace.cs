// Port of the table accelerators hb-ot-font uses: hb-ot-cmap-table.hh, hb-ot-hmtx-table.hh,
// hb-ot-post-table.hh, hb-ot-os2-table.hh, hb-ot-hhea-table.hh, hb-ot-vorg-table.hh, glyf extents.
using HarfBuzz.Tables;

namespace HarfBuzz.OT;

internal static class OtTags
{
    public static uint T(string s) => ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];

    public static readonly uint Head = T("head"), Maxp = T("maxp"), Cmap = T("cmap"), Hmtx = T("hmtx"), Hhea = T("hhea"),
        Vmtx = T("vmtx"), Vhea = T("vhea"), Os2 = T("OS/2"), Post = T("post"), Glyf = T("glyf"), Loca = T("loca"),
        Cff = T("CFF "), Cff2 = T("CFF2"), Vorg = T("VORG"), Gdef = T("GDEF"), Gsub = T("GSUB"), Gpos = T("GPOS"),
        Kern = T("kern"), Morx = T("morx"), Mort = T("mort"), Kerx = T("kerx"), Trak = T("trak"), Ankr = T("ankr"),
        Fvar = T("fvar"), Avar = T("avar"), Gvar = T("gvar"), Hvar = T("HVAR"), Vvar = T("VVAR"), Mvar = T("MVAR"),
        Name = T("name"), Sbix = T("sbix"), Cbdt = T("CBDT"), Cblc = T("CBLC"), Colr = T("COLR"), Cpal = T("CPAL"),
        Base = T("BASE"), Math = T("MATH"), Feat = T("feat"), Ltag = T("ltag");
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
    private readonly CffTable? _cff;
    private readonly int _cffOffset = -1, _cffLength;
    private readonly PostNames _post;

    public OtFace(Face face)
    {
        Face = face;
        GlyphCount = face.GlyphCount;
        ReadOnlySpan<byte> os2 = face.Table(OtTags.Os2);
        Os2Version = os2.Length >= 2 ? R.U16(os2, 0) : -1;
        Cmap = new CmapAccelerator(face, Os2Version == 0 ? (R.U16(os2, 62) & 0xFF00) : 0);
        Hmtx = new MetricsAccelerator(face, OtTags.Hmtx, OtTags.Hhea, horizontal: true);
        Vmtx = new MetricsAccelerator(face, OtTags.Vmtx, OtTags.Vhea, horizontal: false);
        _post = new PostNames(face);

        // glyf_accelerator_t: valid formats only; the beyond-64k GLYF/LOCA pair wins when both exist.
        ReadOnlySpan<byte> head = face.Table(OtTags.Head);
        int indexToLocFormat = R.I16(head, 50), glyphDataFormat = R.I16(head, 52);
        _longLoca = indexToLocFormat != 0;
        if (indexToLocFormat is >= 0 and <= 1 && glyphDataFormat is >= 0 and <= 1)
        {
            uint glyfTag = OtTags.Glyf, locaTag = OtTags.Loca;
            if (face.Table(OtTags.T("GLYF")).Length > 0 && face.Table(OtTags.T("LOCA")).Length > 0)
            {
                glyfTag = OtTags.T("GLYF");
                locaTag = OtTags.T("LOCA");
            }
            _glyfLength = face.Table(glyfTag).Length;
            _glyf = _glyfLength > 0 ? face.TableOffset(glyfTag) : 0;
            _locaLength = face.Table(locaTag).Length;
            _loca = _locaLength > 0 ? face.TableOffset(locaTag) : 0;
            GlyfGlyphCount = Math.Min(Math.Max(1, _locaLength / (_longLoca ? 4 : 2)) - 1, face.GlyphCount);
        }
        ReadOnlySpan<byte> cff = face.Table(OtTags.Cff);
        if (cff.Length > 0)
        {
            try
            {
                _cff = CffTable.Parse(cff);
                _cffOffset = face.TableOffset(OtTags.Cff);
                _cffLength = cff.Length;
            }
            catch (Exception e) when (e is FontFormatException or ArgumentOutOfRangeException or IndexOutOfRangeException)
            {
                _cff = null;
            }
        }
    }

    public int Os2Version { get; }

    private Layout.Gdef? _gdef;
    private Layout.GsubGpos? _gsub, _gpos;

    public Layout.Gdef Gdef => _gdef ?? Interlocked.CompareExchange(ref _gdef, new Layout.Gdef(Face), null) ?? _gdef;

    public Layout.GsubGpos Gsub => _gsub ?? Interlocked.CompareExchange(ref _gsub, new Layout.GsubGpos(Face, gsub: true), null) ?? _gsub;

    public Layout.GsubGpos Gpos => _gpos ?? Interlocked.CompareExchange(ref _gpos, new Layout.GsubGpos(Face, gsub: false), null) ?? _gpos;

    public bool UseTypoMetrics
    {
        get
        {
            ReadOnlySpan<byte> os2 = Face.Table(OtTags.Os2);
            return os2.Length >= 78 && (R.U16(os2, 62) & (1 << 7)) != 0;
        }
    }

    public bool HasCffOutlines => _cff is not null;

    private Cff2? _cff2;

    private int _cblcState; // 0 unknown, 1 sane, 2 rejected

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

    /// <summary>Streams a CFF glyph outline (unscaled, y up).</summary>
    public bool DrawCff<TSink>(uint glyph, ref TSink sink, in OutlineTransform transform)
        where TSink : IGlyphOutlineSink
    {
        if (_cff is null || glyph > ushort.MaxValue)
        {
            return false;
        }
        try
        {
            return _cff.Decode(Face.Data.Span.Slice(_cffOffset, _cffLength), (ushort)glyph, ref sink, transform);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or FontFormatException)
        {
            return false;
        }
    }

    /// <summary>glyf_accelerator_t::num_glyphs.</summary>
    public readonly int GlyfGlyphCount;

    public bool HasGlyf => GlyfGlyphCount != 0;

    public ReadOnlySpan<byte> GlyphData(uint glyph)
    {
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

    public bool HasCff => _cff is not null;

    /// <summary>CFF control-point bounds in font units.</summary>
    public bool TryGetCffBounds(uint glyph, out GlyphBounds bounds, out bool empty)
    {
        bounds = default;
        empty = true;
        if (_cff is null || glyph >= _cff.GlyphCount)
        {
            return false;
        }
        var sink = new CffExtentsSink();
        try
        {
            if (!_cff.Decode(Face.Data.Span.Slice(_cffOffset, _cffLength), (ushort)glyph, ref sink, OutlineTransform.Identity))
            {
                return false;
            }
        }
        catch (Exception e) when (e is FontFormatException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return false;
        }
        empty = !sink.Any;
        // cff1::accelerator_t::get_extents: an axis with no extent collapses to the origin.
        bool hasX = sink.XMin < sink.XMax, hasY = sink.YMin < sink.YMax;
        bounds = new GlyphBounds(hasX ? sink.XMin : 0, hasY ? sink.YMin : 0, hasX ? sink.XMax : 0, hasY ? sink.YMax : 0);
        return true;
    }

    /// <summary>
    /// <c>cff1_path_procs_extents_t</c>: bounds of every drawn segment including control points; a
    /// move only sets the current point, so a glyph that only moves has no extents.
    /// </summary>
    private struct CffExtentsSink : IGlyphOutlineSink
    {
        public float XMin, YMin, XMax, YMax;
        public bool Any;
        private float _x, _y;
        private bool _open;

        private void Update(float x, float y)
        {
            if (!Any)
            {
                XMin = XMax = x;
                YMin = YMax = y;
                Any = true;
                return;
            }
            XMin = MathF.Min(XMin, x);
            YMin = MathF.Min(YMin, y);
            XMax = MathF.Max(XMax, x);
            YMax = MathF.Max(YMax, y);
        }

        private void Open()
        {
            if (!_open)
            {
                _open = true;
                Update(_x, _y);
            }
        }

        public void MoveTo(float x, float y)
        {
            _open = false;
            (_x, _y) = (x, y);
        }

        public void LineTo(float x, float y)
        {
            Open();
            (_x, _y) = (x, y);
            Update(x, y);
        }

        public void QuadraticTo(float cx, float cy, float x, float y)
        {
            Open();
            Update(cx, cy);
            (_x, _y) = (x, y);
            Update(x, y);
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
        {
            Open();
            Update(c1x, c1y);
            Update(c2x, c2y);
            (_x, _y) = (x, y);
            Update(x, y);
        }

        public void Close() => _open = false;
    }

    public string? GetGlyphName(uint glyph) => _post.Get(glyph) ?? CffGlyphName(glyph);

    private string? CffGlyphName(uint glyph) => _cff?.GetGlyphName(Face.Data.Span.Slice(_cffOffset, _cffLength), glyph);

    /// <summary>The glyph with the given name, from post or CFF charset.</summary>
    public bool TryGetGlyphFromName(ReadOnlySpan<char> name, out uint glyph)
    {
        if (_post.TryFind(name, out glyph))
        {
            return true;
        }
        if (_cff is not null)
        {
            for (uint g = 0; g < _cff.GlyphCount; g++)
            {
                if (name.SequenceEqual(CffGlyphName(g)))
                {
                    glyph = g;
                    return true;
                }
            }
        }
        glyph = 0;
        return false;
    }

    /// <summary>VORG default vertical origin, if the table exists.</summary>
    public bool TryGetVorg(uint glyph, out int y)
    {
        ReadOnlySpan<byte> vorg = Face.Table(OtTags.Vorg);
        y = 0;
        if (vorg.Length < 8 || R.U16(vorg, 0) != 1)
        {
            return false;
        }
        y = R.I16(vorg, 4);
        int n = R.U16(vorg, 6);
        int lo = 0, hi = n - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint g = R.U16(vorg, 8 + (mid * 4));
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
                y = R.I16(vorg, 8 + (mid * 4) + 2);
                break;
            }
        }
        return true;
    }
}

/// <summary>hmtx/vmtx accelerator (<c>hmtxvmtx::accelerator_t</c>).</summary>
internal sealed class MetricsAccelerator
{
    private readonly ReadOnlyMemory<byte> _table;
    private readonly int _numLongMetrics;
    private readonly int _numBearings;
    private readonly int _numAdvances;
    private readonly int _defaultAdvance;
    public readonly uint HeaTag;

    public MetricsAccelerator(Face face, uint tag, uint heaTag, bool horizontal)
    {
        HeaTag = heaTag;
        ReadOnlySpan<byte> hea = face.Table(heaTag);
        int numLong = hea.Length >= 36 && R.U16(hea, 0) == 1 ? R.U16(hea, 34) : 0;
        _defaultAdvance = horizontal ? face.Upem / 2 : face.Upem;
        _table = face.ReferenceTable(new Tag(tag));
        int len = _table.Length;
        if ((len & 1) != 0)
        {
            len--;
        }
        _numLongMetrics = Math.Min(numLong, len / 4);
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

    public int GetAdvance(uint glyph)
    {
        if (glyph < _numBearings)
        {
            return R.U16(Table, (int)Math.Min(glyph, (uint)_numLongMetrics - 1) * 4);
        }
        return _numAdvances == 0 ? _defaultAdvance : 0;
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
    private Dictionary<string, uint>? _byName;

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

    public bool TryFind(ReadOnlySpan<char> name, out uint glyph)
    {
        glyph = 0;
        if (_version is not (0x00010000 or 0x00020000))
        {
            return false;
        }
        var map = _byName;
        if (map is null)
        {
            map = new Dictionary<string, uint>(StringComparer.Ordinal);
            uint count = _version == 0x00010000 ? (uint)StaticTables.MacGlyphNames.Length : (uint)_numIndices;
            for (uint g = 0; g < count; g++)
            {
                if (Get(g) is { } n)
                {
                    map.TryAdd(n, g);
                }
            }
            _byName = map;
        }
        return map.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out glyph);
    }
}

/// <summary>cmap accelerator: best subtable plus the variation selector subtable (<c>cmap::accelerator_t</c>).</summary>
internal sealed class CmapAccelerator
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
    private readonly Mode _mode;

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

    public CmapAccelerator(Face face, int fontPage)
    {
        _cmap = face.ReferenceTable(new Tag(OtTags.Cmap));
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
        for (int i = 0; i < n; i++)
        {
            int rec = 4 + (i * 8);
            if (R.U16(t, rec) == 0 && R.U16(t, rec + 2) == 5)
            {
                int off = (int)R.U32(t, rec + 4);
                if (R.U16(t, off) == 14)
                {
                    _uvs = off;
                }
                break;
            }
        }
    }

    private static int FindSubtable(ReadOnlySpan<byte> t, int n, int platform, int encoding)
    {
        for (int i = 0; i < n; i++)
        {
            int rec = 4 + (i * 8);
            if (R.U16(t, rec) == platform && (encoding == 0xFFFF || R.U16(t, rec + 2) == encoding))
            {
                int off = (int)R.U32(t, rec + 4);
                if (off > 0 && off < t.Length)
                {
                    return off;
                }
            }
        }
        return -1;
    }

    private static bool ValidFormat(ReadOnlySpan<byte> t, int off) => R.U16(t, off) is 0 or 4 or 6 or 10 or 12 or 13 or 14;

    public bool HasData => _subtable >= 0;

    public bool GetNominalGlyph(uint unicode, out uint glyph)
    {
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
                int i = unicode > 0xFFFF ? -1 : StaticTables.UnicodeToMacRomanKeys.BinarySearch((ushort)unicode);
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
        switch (GetGlyphVariant(unicode, selector, out glyph))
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
            int l = 0, h = (int)Math.Min(count, (uint)(d.Length / 5)) - 1;
            while (l <= h)
            {
                int m = (l + h) >>> 1;
                uint u = R.U24(d, 4 + (m * 5));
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
                    glyph = R.U16(d, 4 + (m * 5) + 3);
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
        int length = R.U16(s, 2);
        int dataSize = Math.Min(length, s.Length);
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
