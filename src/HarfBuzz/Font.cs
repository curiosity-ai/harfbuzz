// Port of hb-font.hh / hb-font.cc with the OpenType font functions of hb-ot-font.cc built in.
using HarfBuzz.OT;

namespace HarfBuzz;

/// <summary>Glyph ink extents in font scale units (<c>hb_glyph_extents_t</c>); y grows up, so height is negative.</summary>
public record struct GlyphExtents(int XBearing, int YBearing, int Width, int Height);

/// <summary>Font-wide extents (<c>hb_font_extents_t</c>).</summary>
public record struct FontExtents(int Ascender, int Descender, int LineGap);

/// <summary>
/// A face at a size, with variation coordinates and synthetic styling (<c>hb_font_t</c>). Glyph
/// metrics come from the OpenType tables (<c>hb_ot_font_set_funcs</c>). Configure it before
/// sharing; reads are thread-safe.
/// </summary>
public sealed partial class Font
{
    private int _xScale, _yScale;
    private float _xEmbolden, _yEmbolden, _slant;
    private int[] _coords = [];
    private float[] _designCoords = [];

    public Font(Face face)
    {
        ArgumentNullException.ThrowIfNull(face);
        Face = face;
        // hb_font_create makes the face immutable: tables, upem and glyph count are fixed from here on.
        face.MakeImmutable();
        _xScale = _yScale = face.Upem;
        // _hb_font_init_variations: the default (or the face index's named) instance, so a variable font
        // has one normalized coordinate per axis, as HarfBuzz's font->coords does.
        if (face.Index >> 16 != 0)
        {
            SetVariationNamedInstance((face.Index >> 16) - 1);
        }
        else
        {
            SetVariations([]);
        }
        Changed();
    }

    public Face Face { get; }

    private FontFuncs? _funcs;

    /// <summary>The parent of a sub-font (<c>hb_font_get_parent</c>); null for a top-level font.</summary>
    public Font? Parent { get; private set; }

    /// <summary>The user font functions (<c>hb_font_set_funcs</c>); null while the built-in OpenType functions are used.</summary>
    public FontFuncs? Funcs => _funcs;

    /// <summary><c>hb_font_set_funcs</c>: answer glyph queries with <paramref name="funcs"/> (null: the OpenType functions).</summary>
    public void SetFuncs(FontFuncs? funcs)
    {
        if (IsImmutable)
        {
            return;
        }
        _funcs = funcs;
        Changed();
    }

    /// <summary><c>hb_ot_font_set_funcs</c>: use the built-in OpenType functions.</summary>
    public void SetOpenTypeFuncs() => SetFuncs(null);

    /// <summary><c>hb_font_set_parent</c>.</summary>
    public void SetParent(Font? parent)
    {
        if (!IsImmutable && !ReferenceEquals(Parent, parent))
        {
            Parent = parent;
            Changed();
        }
    }

    /// <summary>
    /// <c>hb_font_create_sub_font</c>: a font on the same face whose functions forward to
    /// <paramref name="parent"/> (<see cref="FontFuncs.Default"/>); it starts with the parent's scale, ppem,
    /// point size, synthetic settings and variation coordinates.
    /// </summary>
    public static Font CreateSubFont(Font parent)
    {
        var font = new Font(parent.Face, parent)
        {
            XPpem = parent.XPpem,
            YPpem = parent.YPpem,
            Ptem = parent.Ptem,
        };
        return font;
    }

    private Font(Face face, Font parent)
    {
        Face = face;
        Parent = parent;
        _funcs = FontFuncs.Default;
        _xScale = parent._xScale;
        _yScale = parent._yScale;
        _xEmbolden = parent._xEmbolden;
        _yEmbolden = parent._yEmbolden;
        EmboldenInPlace = parent.EmboldenInPlace;
        _slant = parent._slant;
        _coords = parent._coords;
        _designCoords = parent._designCoords;
        HasNonzeroCoords = parent.HasNonzeroCoords;
        Changed();
    }

    /// <summary><c>hb_font_make_immutable</c>: later setters are ignored; the parent lineage becomes immutable too.</summary>
    public void MakeImmutable()
    {
        if (IsImmutable)
        {
            return;
        }
        Parent?.MakeImmutable();
        IsImmutable = true;
    }

    /// <summary><c>hb_font_is_immutable</c>.</summary>
    public bool IsImmutable { get; private set; }

    /// <summary><c>parent_scale_x_distance</c>: a parent distance in this font's scale.</summary>
    internal int ParentScaleXDistance(int v) =>
        Parent is Font p && p._xScale != 0 && p._xScale != _xScale ? (int)(v * (long)_xScale / p._xScale) : v;

    /// <summary><c>parent_scale_y_distance</c>.</summary>
    internal int ParentScaleYDistance(int v) =>
        Parent is Font p && p._yScale != 0 && p._yScale != _yScale ? (int)(v * (long)_yScale / p._yScale) : v;

    internal OtFace Ot => Face.Ot;

    internal int XScale => _xScale;
    internal int YScale => _yScale;
    internal float XMultF { get; private set; }
    internal float YMultF { get; private set; }
    internal long XMult { get; private set; }
    internal long YMult { get; private set; }
    /// <summary><c>hb_font_is_synthetic</c>: synthetic bold or slant is set.</summary>
    public bool IsSynthetic { get; private set; }
    internal int XStrength { get; private set; }
    internal int YStrength { get; private set; }
    internal float SlantXY { get; private set; }
    internal bool EmboldenInPlace { get; private set; }

    /// <summary>The horizontal pixels per em (<c>hb_font_set_ppem</c> / <c>hb_font_get_ppem</c>); 0 when unset.</summary>
    public uint XPpem
    {
        get => _xPpem;
        set
        {
            if (!IsImmutable && _xPpem != value)
            {
                _xPpem = value;
                Changed();
            }
        }
    }

    /// <summary>The vertical pixels per em; 0 when unset.</summary>
    public uint YPpem
    {
        get => _yPpem;
        set
        {
            if (!IsImmutable && _yPpem != value)
            {
                _yPpem = value;
                Changed();
            }
        }
    }

    /// <summary>The point size (<c>hb_font_set_ptem</c> / <c>hb_font_get_ptem</c>); 0 when unset.</summary>
    public float Ptem
    {
        get => _ptem;
        set
        {
            if (!IsImmutable && _ptem != value)
            {
                _ptem = value;
                Changed();
            }
        }
    }

    private uint _xPpem, _yPpem;
    private float _ptem;

    /// <summary>Normalized variation coordinates (F2DOT14 as int), one per fvar axis.</summary>
    internal ReadOnlySpan<int> Coords => _coords;

    /// <summary>
    /// Caches of values that depend on the variation coordinates (<c>hb_ot_font_t</c>'s advance caches,
    /// <c>hb_cache_t&lt;24, 16&gt;</c>, and the HVAR/VVAR/GDEF variation stores' region scalar caches), valid for one
    /// coordinate array of one face. Each entry is one 32-bit word or a float that is set to the only value it
    /// can have, so threads shaping with the font share them without locks.
    /// </summary>
    internal sealed class VarCache(int[] coords, OT.OtFace ot)
    {
        public const int Size = 256;
        public readonly int[] CoordsKey = coords;
        public readonly OT.OtFace Ot = ot;
        private readonly uint[] _h = NewAdvanceCache(), _v = NewAdvanceCache();
        private float[]? _hScalars, _vScalars, _gdefScalars;

        private static uint[] NewAdvanceCache()
        {
            var a = new uint[Size];
            a.AsSpan().Fill(uint.MaxValue);
            return a;
        }

        public float[] HScalars => _hScalars ??= ScalarsOf(Ot.Hvar);

        public float[] VScalars => _vScalars ??= ScalarsOf(Ot.Vvar);

        public float[] GdefScalars => _gdefScalars ??= OT.Var.ItemVariationStore.CreateScalarCache(Ot.Gdef.Table, Ot.Gdef.VarStore);

        private static float[] ScalarsOf(ReadOnlySpan<byte> hvar) =>
            R.U16(hvar, 0) == 1 ? OT.Var.ItemVariationStore.CreateScalarCache(hvar, (int)R.U32(hvar, 4)) : [];

        /// <summary><c>hb_cache_t&lt;24, 16&gt;::get</c>.</summary>
        public static bool TryGet(uint[] cache, uint glyph, out int value)
        {
            uint v = cache[glyph & (Size - 1)];
            value = (int)(v & 0xFFFF);
            return ((glyph >> 24) | ((v >> 16) ^ (glyph >> 8)) | (v == uint.MaxValue ? 1u : 0u)) == 0;
        }

        /// <summary><c>hb_cache_t&lt;24, 16&gt;::set</c>: advances outside 16 bits are not cached.</summary>
        public static void Set(uint[] cache, uint glyph, int value)
        {
            if (((glyph >> 24) | ((uint)value >> 16)) != 0)
            {
                return;
            }
            cache[glyph & (Size - 1)] = ((glyph >> 8) << 16) | (uint)value;
        }

        public uint[] Advances(bool vertical) => vertical ? _v : _h;
    }

    private VarCache? _varCache;

    /// <summary>The <see cref="VarCache"/> for the current coordinates (made when they change).</summary>
    internal VarCache GetVarCache()
    {
        VarCache? c = _varCache;
        OT.OtFace ot = Ot;
        if (c is null || !ReferenceEquals(c.CoordsKey, _coords) || !ReferenceEquals(c.Ot, ot))
        {
            c = new VarCache(_coords, ot);
            _varCache = c;
        }
        return c;
    }

    /// <summary>The unscaled advance of <paramref name="glyph"/> with variations, through the advance cache.</summary>
    private int AdvanceWithVariations(uint glyph, int advance, bool vertical)
    {
        VarCache cache = GetVarCache();
        uint[] advances = cache.Advances(vertical);
        if (VarCache.TryGet(advances, glyph, out int v))
        {
            return v;
        }
        v = OT.Var.Hvar.AdvanceWithVariations(this, glyph, advance, vertical, vertical ? cache.VScalars : cache.HScalars);
        VarCache.Set(advances, glyph, v);
        return v;
    }
    internal bool HasNonzeroCoords { get; private set; }

    public void SetScale(int xScale, int yScale)
    {
        if (IsImmutable || (_xScale == xScale && _yScale == yScale))
        {
            return;
        }
        _xScale = xScale;
        _yScale = yScale;
        Changed();
    }

    public (int X, int Y) Scale => (_xScale, _yScale);

    public void SetSyntheticBold(float xEmbolden, float yEmbolden, bool inPlace)
    {
        if (IsImmutable || (_xEmbolden == xEmbolden && _yEmbolden == yEmbolden && EmboldenInPlace == inPlace))
        {
            return;
        }
        _xEmbolden = xEmbolden;
        _yEmbolden = yEmbolden;
        EmboldenInPlace = inPlace;
        Changed();
    }

    public void SetSyntheticSlant(float slant)
    {
        if (IsImmutable || _slant == slant)
        {
            return;
        }
        _slant = slant;
        Changed();
    }

    public float SyntheticSlant => _slant;

    /// <summary><c>HB_FONT_NO_VAR_NAMED_INSTANCE</c>.</summary>
    public const uint NoVarNamedInstance = 0xFFFFFFFF;

    private uint _instanceIndex = NoVarNamedInstance;

    /// <summary><c>_hb_font_adopt_var_coords</c>.</summary>
    private void AdoptVarCoords(int[] coords, float[] design)
    {
        _coords = coords;
        _designCoords = design;
        HasNonzeroCoords = coords.AsSpan().ContainsAnyExcept(0);
        Changed();
    }

    /// <summary>The normalized (2.14) coordinates, one per fvar axis (<c>hb_font_get_var_coords_normalized</c>).</summary>
    public ReadOnlySpan<int> VarCoordsNormalized => _coords;

    /// <summary>The design coordinates (<c>hb_font_get_var_coords_design</c>); NaN after
    /// <see cref="SetVariationCoordsNormalized"/>.</summary>
    public ReadOnlySpan<float> VarCoordsDesign => _designCoords;

    /// <summary><c>hb_font_set_var_coords_normalized</c>: sets 2.14 coordinates directly; missing axes are 0,
    /// extra values are dropped.</summary>
    public void SetVariationCoordsNormalized(ReadOnlySpan<int> coords)
    {
        if (IsImmutable)
        {
            return;
        }
        int n = new OT.Var.Fvar(Face).AxisCount;
        var copy = new int[n];
        coords[..Math.Min(coords.Length, n)].CopyTo(copy);
        var design = new float[n];
        design.AsSpan().Fill(float.NaN);
        AdoptVarCoords(copy, design);
    }

    /// <summary><c>hb_font_set_var_coords_design</c>: missing axes take their default.</summary>
    public void SetVariationCoordsDesign(ReadOnlySpan<float> coords)
    {
        if (IsImmutable)
        {
            return;
        }
        var fvar = new OT.Var.Fvar(Face);
        float[] design = fvar.DefaultDesignCoords();
        coords[..Math.Min(coords.Length, design.Length)].CopyTo(design);
        AdoptVarCoords(fvar.Normalize(design), design);
    }

    /// <summary>Sets axis values by tag (<c>hb_font_set_variations</c>); the other axes take their value in
    /// the named instance (<see cref="VarNamedInstance"/>), else their default.</summary>
    public void SetVariations(ReadOnlySpan<Variation> variations)
    {
        if (IsImmutable)
        {
            return;
        }
        var fvar = new OT.Var.Fvar(Face);
        float[] design = fvar.DefaultDesignCoords();
        if (_instanceIndex != NoVarNamedInstance && _instanceIndex <= int.MaxValue)
        {
            fvar.TryGetNamedInstance((int)_instanceIndex, design);
        }
        foreach (Variation v in variations)
        {
            for (int a = 0; a < design.Length; a++)
            {
                if (fvar.AxisTag(a) == v.Tag)
                {
                    design[a] = v.Value;
                }
            }
        }
        AdoptVarCoords(fvar.Normalize(design), design);
    }

    /// <summary><c>hb_font_set_variation</c>: sets one axis, keeping the others' current design values.</summary>
    public void SetVariation(Tag tag, float value)
    {
        if (IsImmutable)
        {
            return;
        }
        var fvar = new OT.Var.Fvar(Face);
        float[] design;
        if (_designCoords.Length != 0 && _designCoords.Length == fvar.AxisCount)
        {
            design = (float[])_designCoords.Clone();
        }
        else
        {
            design = fvar.DefaultDesignCoords();
            if (_instanceIndex != NoVarNamedInstance && _instanceIndex <= int.MaxValue)
            {
                fvar.TryGetNamedInstance((int)_instanceIndex, design);
            }
        }
        for (int a = 0; a < design.Length; a++)
        {
            if (fvar.AxisTag(a) == tag)
            {
                design[a] = value;
            }
        }
        AdoptVarCoords(fvar.Normalize(design), design);
    }

    /// <summary><c>hb_font_set_var_named_instance</c>: selects a named instance from fvar (an index out of
    /// range selects the default instance).</summary>
    public void SetVariationNamedInstance(int instance) => SetVariationNamedInstance(unchecked((uint)instance));

    /// <inheritdoc cref="SetVariationNamedInstance(int)"/>
    public void SetVariationNamedInstance(uint instance)
    {
        if (IsImmutable || _instanceIndex == instance)
        {
            return;
        }
        _instanceIndex = instance;
        SetVariations([]);
    }

    /// <summary><c>hb_font_get_var_named_instance</c> (<see cref="NoVarNamedInstance"/> if none was set).</summary>
    public uint VarNamedInstance => _instanceIndex;

    private Font? _unsynthetic;

    /// <summary>
    /// <c>hb_font_create_sub_font</c> with synthetic bold (0, 0, in place) and slant 0: the font COLR paints
    /// glyph clips with. Cached until the font changes.
    /// </summary>
    internal Font Unsynthetic
    {
        get
        {
            Font f = _unsynthetic ?? new Font(this);
            f.XPpem = XPpem;
            f.YPpem = YPpem;
            f.Ptem = Ptem;
            _unsynthetic = f;
            return f;
        }
    }

    /// <summary>The font a sub-font was made from (<c>hb_font_t::parent</c>), for the default paint funcs.</summary>
    private readonly Font? _parent;

    private Font(Font parent)
    {
        _parent = parent;
        Face = parent.Face;
        _xScale = parent._xScale;
        _yScale = parent._yScale;
        _coords = parent._coords;
        _designCoords = parent._designCoords;
        HasNonzeroCoords = parent.HasNonzeroCoords;
        EmboldenInPlace = true;
        Changed();
    }

    private void Changed()
    {
        _unsynthetic = null;
        float upem = Face.Upem;
        XMultF = _xScale / upem;
        YMultF = _yScale / upem;
        XMult = (long)_xScale * 0x10000 / Face.Upem;
        YMult = (long)_yScale * 0x10000 / Face.Upem;
        IsSynthetic = _xEmbolden != 0 || _yEmbolden != 0 || _slant != 0;
        XStrength = EmboldenStrength(_xScale, _xEmbolden);
        YStrength = EmboldenStrength(_yScale, _yEmbolden);
        SlantXY = _yScale != 0 ? _slant * _xScale / _yScale : 0f;
        _serial++;
    }

    private static int EmboldenStrength(int scale, float embolden) =>
        Math.Max(ClampToInt(HbMath.RoundF(MathF.Abs((float)scale) * embolden)), -int.MaxValue);

    internal static int ClampToInt(double v) => v >= int.MaxValue ? int.MaxValue : v <= int.MinValue ? int.MinValue : (int)v;

    // ---- Scaling.

    internal static int EmMult(int v, long mult) => (int)((v * mult + 32768) >> 16);

    internal int EmScaleX(int v) => EmMult(v, XMult);
    internal int EmScaleY(int v) => EmMult(v, YMult);
    internal int EmScaleDir(int v, Direction d) => EmMult(v, d.IsVertical() ? YMult : XMult);
    internal int EmScalefX(float v) => ClampToInt(HbMath.RoundF(v * XMultF));
    internal int EmScalefY(float v) => ClampToInt(HbMath.RoundF(v * YMultF));
    internal float EmFScaleX(int v) => v * XMultF;
    internal float EmFScaleY(int v) => v * YMultF;

    private static void RoundGlyphExtents(float x1, float y1, float x2, float y2, ref GlyphExtents e)
    {
        bool xForward = x1 <= x2;
        bool yForward = y1 >= y2;
        e.XBearing = ClampToInt(xForward ? MathF.Floor(x1) : MathF.Ceiling(x1));
        e.YBearing = ClampToInt(yForward ? MathF.Ceiling(y1) : MathF.Floor(y1));
        e.Width = ClampToInt((double)(xForward ? MathF.Ceiling(x2) : MathF.Floor(x2)) - e.XBearing);
        e.Height = ClampToInt((double)(yForward ? MathF.Floor(y2) : MathF.Ceiling(y2)) - e.YBearing);
    }

    internal void ScaleGlyphExtents(ref GlyphExtents e)
    {
        float x1 = EmFScaleX(e.XBearing);
        float y1 = EmFScaleY(e.YBearing);
        float x2 = x1 + EmFScaleX(e.Width);
        float y2 = y1 + EmFScaleY(e.Height);
        RoundGlyphExtents(x1, y1, x2, y2, ref e);
    }

    internal void ScaleGlyphBounds(float xMin, float yMin, float xMax, float yMax, ref GlyphExtents e) =>
        RoundGlyphExtents(xMin * XMultF, yMax * YMultF, xMax * XMultF, yMin * YMultF, ref e);

    private void SyntheticGlyphExtents(ref GlyphExtents e)
    {
        if (SlantXY != 0)
        {
            long y1 = e.YBearing;
            long y2 = (long)e.YBearing + e.Height;
            long x1 = e.XBearing + (long)MathF.Floor(Math.Min(y1 * SlantXY, y2 * SlantXY));
            long x2 = e.XBearing + (long)e.Width + (long)MathF.Ceiling(Math.Max(y1 * SlantXY, y2 * SlantXY));
            e.XBearing = ClampToInt(x1);
            e.Width = ClampToInt(x2 - x1);
        }
        if (XStrength != 0 || YStrength != 0)
        {
            int yShift = _yScale < 0 ? -YStrength : YStrength;
            e.YBearing = ClampToInt((long)e.YBearing + yShift);
            e.Height = ClampToInt((long)e.Height - yShift);
            int xShift = _xScale < 0 ? -XStrength : XStrength;
            if (EmboldenInPlace)
            {
                e.XBearing = ClampToInt((long)e.XBearing - (xShift / 2));
            }
            e.Width = ClampToInt((long)e.Width + xShift);
        }
    }

    // ---- Character to glyph.

    public bool TryGetNominalGlyph(uint unicode, out uint glyph) =>
        _funcs is null ? Ot.Cmap.GetNominalGlyph(unicode, out glyph) : _funcs.GetNominalGlyph(this, unicode, out glyph);

    public bool HasGlyph(uint unicode) => TryGetNominalGlyph(unicode, out _);

    public bool TryGetVariationGlyph(uint unicode, uint selector, out uint glyph) =>
        _funcs is null ? Ot.Cmap.GetVariationGlyph(unicode, selector, out glyph) : _funcs.GetVariationGlyph(this, unicode, selector, out glyph);

    /// <summary><c>hb_font_get_nominal_glyphs</c>: maps code points until one has no glyph; returns how many were mapped.</summary>
    public int GetNominalGlyphs(ReadOnlySpan<uint> unicodes, Span<uint> glyphs)
    {
        if (_funcs is not null)
        {
            return _funcs.GetNominalGlyphs(this, unicodes, glyphs);
        }
        for (int i = 0; i < unicodes.Length; i++)
        {
            if (!TryGetNominalGlyph(unicodes[i], out glyphs[i]))
            {
                return i;
            }
        }
        return unicodes.Length;
    }

    /// <summary><c>hb_font_get_glyph</c>: the variation glyph when <paramref name="variationSelector"/> is nonzero, else the nominal one.</summary>
    public bool TryGetGlyph(uint unicode, uint variationSelector, out uint glyph) =>
        variationSelector != 0 ? TryGetVariationGlyph(unicode, variationSelector, out glyph) : TryGetNominalGlyph(unicode, out glyph);

    // ---- Advances.

    public int GetGlyphHAdvance(uint glyph) => GetGlyphHAdvance(glyph, synthetic: true);

    internal int GetGlyphHAdvance(uint glyph, bool synthetic)
    {
        int advance;
        MetricsAccelerator hmtx = Ot.Hmtx;
        if (_funcs is not null)
        {
            advance = _funcs.GetGlyphHAdvance(this, glyph);
        }
        else if (!hmtx.HasData)
        {
            advance = EmScaleX(Face.Upem / 2);
        }
        else
        {
            int v = hmtx.GetAdvance(glyph);
            if (HasNonzeroCoords)
            {
                v = AdvanceWithVariations(glyph, v, vertical: false);
            }
            advance = EmScaleX(v);
        }
        if (synthetic && XStrength != 0 && !EmboldenInPlace)
        {
            int strength = _xScale >= 0 ? XStrength : -XStrength;
            advance = Buffer.SaturateAdd(advance, advance != 0 ? strength : 0);
        }
        return advance;
    }

    /// <summary>
    /// Sets the horizontal advance of the first <paramref name="count"/> glyphs (<c>hb_font_get_glyph_h_advances</c>),
    /// what <see cref="GetGlyphHAdvance(uint)"/> gives for each.
    /// </summary>
    internal void GetGlyphHAdvances(GlyphInfo[] info, GlyphPosition[] pos, int count)
    {
        MetricsAccelerator hmtx = Ot.Hmtx;
        if (_funcs is null && hmtx.HasData && !HasNonzeroCoords && (XStrength == 0 || EmboldenInPlace))
        {
            hmtx.GetAdvances(info.AsSpan(0, count), pos.AsSpan(0, count), XMult, vertical: false);
            return;
        }
        for (int i = 0; i < count; i++)
        {
            pos[i].XAdvance = GetGlyphHAdvance(info[i].Codepoint);
        }
    }

    public int GetGlyphVAdvance(uint glyph) => GetGlyphVAdvance(glyph, synthetic: true);

    internal int GetGlyphVAdvance(uint glyph, bool synthetic)
    {
        int advance;
        MetricsAccelerator vmtx = Ot.Vmtx;
        if (_funcs is not null)
        {
            advance = _funcs.GetGlyphVAdvance(this, glyph);
        }
        else if (!vmtx.HasData)
        {
            FontExtents fe = GetHExtentsWithFallback();
            advance = Buffer.SaturateSub(fe.Descender, fe.Ascender);
        }
        else
        {
            int v = vmtx.GetAdvance(glyph);
            if (HasNonzeroCoords)
            {
                v = AdvanceWithVariations(glyph, v, vertical: true);
            }
            advance = EmScaleY(-v);
        }
        if (synthetic && YStrength != 0 && !EmboldenInPlace)
        {
            int strength = _yScale >= 0 ? YStrength : -YStrength;
            advance = Buffer.SaturateAdd(advance, advance != 0 ? strength : 0);
        }
        return advance;
    }

    public void GetGlyphAdvanceForDirection(uint glyph, Direction direction, out int x, out int y)
    {
        x = y = 0;
        if (direction.IsHorizontal())
        {
            x = GetGlyphHAdvance(glyph);
        }
        else
        {
            y = GetGlyphVAdvance(glyph);
        }
    }

    // ---- Origins.

    /// <summary>Horizontal origin. The OpenType functions have none, so it is (0, 0) plus synthetic bold.</summary>
    public bool TryGetGlyphHOrigin(uint glyph, out int x, out int y) => TryGetGlyphHOrigin(glyph, out x, out y, synthetic: true);

    internal bool TryGetGlyphHOrigin(uint glyph, out int x, out int y, bool synthetic)
    {
        x = y = 0;
        if (_funcs is not null)
        {
            bool ret = _funcs.GetGlyphHOrigin(this, glyph, out x, out y);
            if (ret && synthetic && !EmboldenInPlace)
            {
                x = Buffer.SaturateAdd(x, _xScale < 0 ? -XStrength : XStrength);
                y = Buffer.SaturateAdd(y, _yScale < 0 ? -YStrength : YStrength);
            }
            return ret;
        }
        if (synthetic && !EmboldenInPlace)
        {
            x = Buffer.SaturateAdd(x, _xScale < 0 ? -XStrength : XStrength);
            y = Buffer.SaturateAdd(y, _yScale < 0 ? -YStrength : YStrength);
        }
        return true;
    }

    public bool TryGetGlyphVOrigin(uint glyph, out int x, out int y) => TryGetGlyphVOrigin(glyph, out x, out y, synthetic: true);

    internal bool TryGetGlyphVOrigin(uint glyph, out int x, out int y, bool synthetic)
    {
        bool ret = _funcs is null ? OtVOrigin(glyph, out x, out y) : _funcs.GetGlyphVOrigin(this, glyph, out x, out y);
        if (synthetic && IsSynthetic && ret && !EmboldenInPlace)
        {
            x = Buffer.SaturateAdd(x, _xScale < 0 ? -XStrength : XStrength);
            y = Buffer.SaturateAdd(y, _yScale < 0 ? -YStrength : YStrength);
        }
        return ret;
    }

    /// <summary>Port of <c>hb_ot_get_glyph_v_origins</c> for one glyph.</summary>
    private bool OtVOrigin(uint glyph, out int x, out int y)
    {
        x = GetGlyphHAdvance(glyph) / 2;
        y = 0;
        if (Ot.TryGetVorg(glyph, out int vorgY))
        {
            float delta = HasNonzeroCoords ? OT.Var.Hvar.VorgDelta(this, glyph) : 0;
            y = EmScalefY(vorgY + delta);
            return true;
        }
        if (Ot.Vmtx.HasData && Ot.HasGlyf)
        {
            y = EmScalefY(OT.Glyf.GetVOriginUnscaled(this, glyph));
            return true;
        }
        FontExtents fe = GetHExtentsWithFallback();
        int fontAdvance = Buffer.SaturateSub(fe.Ascender, fe.Descender);
        y = TryGetGlyphExtents(glyph, out GlyphExtents e)
            ? ClampToInt(e.YBearing + (((long)fontAdvance + e.Height) >> 1))
            : fe.Ascender;
        return true;
    }

    internal void GuessVOriginMinusHOrigin(uint glyph, out int x, out int y)
    {
        x = GetGlyphHAdvance(glyph) / 2;
        y = GetHExtentsWithFallback().Ascender;
    }

    internal void GetGlyphHOriginWithFallback(uint glyph, out int x, out int y)
    {
        if (!TryGetGlyphHOrigin(glyph, out x, out y) && TryGetGlyphVOrigin(glyph, out x, out y))
        {
            GuessVOriginMinusHOrigin(glyph, out int dx, out int dy);
            x = Buffer.SaturateSub(x, dx);
            y = Buffer.SaturateSub(y, dy);
        }
    }

    internal void GetGlyphVOriginWithFallback(uint glyph, out int x, out int y)
    {
        if (!TryGetGlyphVOrigin(glyph, out x, out y) && TryGetGlyphHOrigin(glyph, out x, out y))
        {
            GuessVOriginMinusHOrigin(glyph, out int dx, out int dy);
            x = Buffer.SaturateAdd(x, dx);
            y = Buffer.SaturateAdd(y, dy);
        }
    }

    public void GetGlyphOriginForDirection(uint glyph, Direction direction, out int x, out int y)
    {
        if (direction.IsHorizontal())
        {
            GetGlyphHOriginWithFallback(glyph, out x, out y);
        }
        else
        {
            GetGlyphVOriginWithFallback(glyph, out x, out y);
        }
    }

    public void AddGlyphOriginForDirection(uint glyph, Direction direction, ref int x, ref int y)
    {
        GetGlyphOriginForDirection(glyph, direction, out int ox, out int oy);
        x = Buffer.SaturateAdd(x, ox);
        y = Buffer.SaturateAdd(y, oy);
    }

    public void SubtractGlyphOriginForDirection(uint glyph, Direction direction, ref int x, ref int y)
    {
        GetGlyphOriginForDirection(glyph, direction, out int ox, out int oy);
        x = Buffer.SaturateSub(x, ox);
        y = Buffer.SaturateSub(y, oy);
    }

    /// <summary>Port of <c>apply_glyph_h_origins_with_fallback</c> / <c>apply_glyph_v_origins_with_fallback</c>.</summary>
    internal void ApplyGlyphOrigins(Buffer buf, bool vertical, int mult)
    {
        for (int i = 0; i < buf.Len; i++)
        {
            uint glyph = buf.Info[i].Codepoint;
            int ox, oy;
            if (!vertical)
            {
                // The OpenType functions always provide h origins.
                TryGetGlyphHOrigin(glyph, out ox, out oy);
            }
            else if (!TryGetGlyphVOrigin(glyph, out ox, out oy))
            {
                TryGetGlyphHOrigin(glyph, out ox, out oy);
                ox = Buffer.SaturateAdd(ox, GetGlyphHAdvance(glyph) / 2);
                oy = Buffer.SaturateAdd(oy, GetHExtentsWithFallback().Ascender);
            }
            ref GlyphPosition pos = ref buf.Pos[i];
            if (mult > 0)
            {
                pos.XOffset = Buffer.SaturateAdd(pos.XOffset, ox);
                pos.YOffset = Buffer.SaturateAdd(pos.YOffset, oy);
            }
            else
            {
                pos.XOffset = Buffer.SaturateSub(pos.XOffset, ox);
                pos.YOffset = Buffer.SaturateSub(pos.YOffset, oy);
            }
        }
    }

    // ---- Draw (hb_font_draw_glyph).

    /// <summary>
    /// Draws the glyph outline in the font's scaled units, y up, with its variations applied to
    /// glyf outlines (gvar) — <c>hb_font_draw_glyph_or_fail</c>. CFF outlines are drawn unvaried;
    /// CFF2 is not supported. Returns false when the glyph has no outline.
    /// </summary>
    public bool DrawGlyph<TSink>(uint glyph, ref TSink sink)
        where TSink : IGlyphOutlineSink
    {
        long budget = OT.Glyf.GlyphBudget;
        return DrawGlyph(glyph, ref sink, ref budget);
    }

    /// <summary>
    /// <see cref="DrawGlyph{TSink}(uint, ref TSink)"/> charging the draw session's live
    /// <paramref name="budget"/> (HarfBuzz's <c>get_budget_remaining</c>, e.g. a paint-extents session's).
    /// </summary>
    internal bool DrawGlyph<TSink>(uint glyph, ref TSink sink, ref long budget)
        where TSink : IGlyphOutlineSink
    {
        return DrawGlyphCore(glyph, ref sink, ref budget, synthetic: true);
    }

    /// <summary>
    /// <c>hb_font_t::draw_glyph_or_fail</c>: the font functions' outline in the font's scale, with the
    /// synthetic slant and bold applied when <paramref name="synthetic"/>.
    /// </summary>
    internal bool DrawGlyphCore<TSink>(uint glyph, ref TSink sink, ref long budget, bool synthetic)
        where TSink : IGlyphOutlineSink
    {
        var t = new OutlineTransform(XMultF, 0, 0, YMultF, 0, 0);
        bool embolden = synthetic && (XStrength != 0 || YStrength != 0);
        bool slanted = synthetic && SlantXY != 0;
        if (!embolden && !slanted)
        {
            return _funcs is null ? DrawGlyph(glyph, ref sink, t, ref budget) : _funcs.DrawGlyph(this, glyph, ref sink);
        }
        // hb_font_t::draw_glyph_or_fail with synthetic settings: record, slant, embolden, replay.
        OutlineRecording outline = OutlineRecording.Rent();
        try
        {
            if (!(_funcs is null ? DrawGlyph(glyph, ref outline, t, ref budget) : _funcs.DrawGlyph(this, glyph, ref outline)))
            {
                return false;
            }
            // Slant before embolden; produces nicer results.
            if (slanted)
            {
                TryGetGlyphHOrigin(glyph, out int xo, out int yo, synthetic: false);
                outline.Translate(-xo, -yo);
                outline.Slant(SlantXY);
                outline.Translate(xo, yo);
            }
            if (embolden)
            {
                float xShift = EmboldenInPlace ? 0 : XStrength / 2f;
                float yShift = YStrength / 2f;
                if (_xScale < 0)
                {
                    xShift = -xShift;
                }
                if (_yScale < 0)
                {
                    yShift = -yShift;
                }
                outline.Embolden(XStrength, YStrength, xShift, yShift);
            }
            outline.Replay(ref sink);
            return true;
        }
        finally
        {
            outline.Return();
        }
    }

    /// <summary>
    /// Draws the outline with <paramref name="transform"/> applied to font-unit coordinates (the font
    /// functions' outline: synthetic slant and emboldening are not applied).
    /// </summary>
    public bool DrawGlyph<TSink>(uint glyph, ref TSink sink, in OutlineTransform transform)
        where TSink : IGlyphOutlineSink
    {
        long budget = OT.Glyf.GlyphBudget;
        return DrawGlyph(glyph, ref sink, transform, ref budget);
    }

    internal bool DrawGlyph<TSink>(uint glyph, ref TSink sink, in OutlineTransform transform, ref long budget)
        where TSink : IGlyphOutlineSink
    {
        OutlineTransform t = transform;
        // hb_ot_draw_glyph_or_fail: VARC, glyf, CFF2, CFF, all on the draw session's budget.
        if (OT.Varc.Draw(this, glyph, ref sink, t, ref budget))
        {
            return true;
        }
        ReadOnlySpan<int> coords = HasNonzeroCoords ? Coords : default;
        if (Ot.HasGlyf && OT.Glyf.Draw(this, glyph, ref sink, t, coords, ref budget))
        {
            return true;
        }
        if (Ot.Cff2.IsValid && Ot.Cff2.Draw(this, glyph, ref sink, t, coords, ref budget))
        {
            return true;
        }
        return Ot.Cff1.Draw(glyph, ref sink, t, ref budget);
    }

    // ---- Paint (hb_font_paint_glyph).

    /// <summary>
    /// Paints a color glyph (COLRv1, COLRv0, sbix or CBDT, in HarfBuzz's order) with
    /// <paramref name="funcs"/>; false if the glyph has no color data (<c>hb_font_paint_glyph_or_fail</c>).
    /// </summary>
    /// <param name="palette">CPAL palette index; out-of-range indices use palette 0.</param>
    /// <param name="foreground">The foreground color (unpremultiplied), for palette index 0xFFFF.</param>
    public bool TryPaintGlyph<TPaint>(uint glyph, ref TPaint funcs, uint palette, Color foreground)
        where TPaint : IPaintFuncs
    {
        if (_parent is { } parent)
        {
            // hb_font_paint_glyph_or_fail_default: a sub-font paints through its parent, scaled to its own scale,
            // with the parent's synthetic settings.
            funcs.PushTransform(parent._xScale != 0 ? _xScale / (float)parent._xScale : 0f, 0f, 0f, parent._yScale != 0 ? _yScale / (float)parent._yScale : 0f, 0f, 0f);
            bool forwarded = parent.TryPaintGlyph(glyph, ref funcs, palette, foreground);
            funcs.PopTransform();
            return forwarded;
        }
        // Synthetic slant.
        if (SlantXY != 0)
        {
            funcs.PushTransform(1f, 0f, SlantXY, 1f, 0f, 0f);
        }
        bool ret = _funcs is not null
            ? _funcs.PaintGlyph(this, glyph, ref funcs, palette, foreground)
            : OT.Color.Colr.PaintGlyph(this, glyph, ref funcs, palette, foreground)
                || OT.Color.Svg.PaintGlyph(this, glyph, ref funcs)
                || OT.Color.Sbix.PaintGlyph(this, glyph, ref funcs)
                || OT.Color.Cbdt.PaintGlyph(this, glyph, ref funcs);
        if (SlantXY != 0)
        {
            funcs.PopTransform();
        }
        return ret;
    }

    /// <summary>Paints the glyph, falling back to filling its outline with the foreground (<c>hb_font_paint_glyph</c>).</summary>
    public void PaintGlyph<TPaint>(uint glyph, ref TPaint funcs, uint palette, Color foreground)
        where TPaint : IPaintFuncs
    {
        if (!TryPaintGlyph(glyph, ref funcs, palette, foreground))
        {
            PaintFuncsExtensions.FillGlyph(ref funcs, glyph, this, true, foreground);
        }
    }

    // ---- Extents.

    public bool TryGetGlyphExtents(uint glyph, out GlyphExtents extents) => TryGetGlyphExtents(glyph, out extents, synthetic: true);

    internal bool TryGetGlyphExtents(uint glyph, out GlyphExtents extents, bool synthetic)
    {
        if (!synthetic)
        {
            return OtGlyphExtents(glyph, out extents);
        }
        if (!IsSynthetic && OtGlyphExtents(glyph, out extents))
        {
            return true;
        }
        // hb_font_t::get_glyph_extents: try paint (), then draw (), *then* get_extents () with the
        // synthetic settings applied.
        PaintExtentsContext c = PaintExtentsContext.Rent();
        try
        {
            if (TryPaintGlyph(glyph, ref c, 0, default))
            {
                extents = c.Extents.ToGlyphExtents();
                return true;
            }
        }
        finally
        {
            c.Return();
        }
        var draw = new DrawExtentsSink();
        if (DrawGlyph(glyph, ref draw))
        {
            extents = draw.Extents.ToGlyphExtents();
            return true;
        }
        bool ret = OtGlyphExtents(glyph, out extents);
        if (ret)
        {
            SyntheticGlyphExtents(ref extents);
        }
        return ret;
    }

    private bool OtGlyphExtents(uint glyph, out GlyphExtents e)
    {
        e = default;
        if (_funcs is not null)
        {
            return _funcs.GetGlyphExtents(this, glyph, out e);
        }
        // hb_ot_get_glyph_extents: bitmaps, COLR (paint extents), VARC, then outlines.
        if (OT.Color.Sbix.TryGetExtents(this, glyph, out e, scale: true) || OT.Color.Cbdt.TryGetExtents(this, glyph, out e)
            || OT.Color.Colr.TryGetExtents(this, glyph, out e) || OT.Varc.TryGetExtents(this, glyph, out e))
        {
            return true;
        }
        if (Ot.HasGlyf)
        {
            // glyf::get_extents_at: with coordinates, the points decide (no header fallback when they fail).
            if (HasNonzeroCoords)
            {
                if (OT.Glyf.TryGetExtentsWithVariations(this, glyph, out e))
                {
                    return true;
                }
            }
            else if (Ot.TryGetGlyfExtents(glyph, out int xb, out int yb, out int w, out int h))
            {
                e = new GlyphExtents(xb, yb, w, h);
                ScaleGlyphExtents(ref e);
                return true;
            }
        }
        if (Ot.Cff2.TryGetExtents(this, glyph, out e))
        {
            return true;
        }
        if (Ot.Cff1.TryGetExtents(this, glyph, out e))
        {
            return true;
        }
        return false;
    }

    internal bool GetGlyphExtentsForOrigin(uint glyph, Direction direction, out GlyphExtents extents)
    {
        bool ret = TryGetGlyphExtents(glyph, out extents);
        if (ret)
        {
            int xb = extents.XBearing, yb = extents.YBearing;
            SubtractGlyphOriginForDirection(glyph, direction, ref xb, ref yb);
            extents.XBearing = xb;
            extents.YBearing = yb;
        }
        return ret;
    }

    // ---- Contour points.

    /// <summary>
    /// <c>hb_font_get_glyph_contour_point</c>. HarfBuzz's OpenType font functions keep their glyf contour-point
    /// implementation disabled (hb-ot-font.cc), so this returns false with (0, 0), as HarfBuzz does; GPOS
    /// anchor format 2 and kerx control-point actions then fall back like they do there.
    /// </summary>
    public bool TryGetGlyphContourPoint(uint glyph, uint pointIndex, out int x, out int y)
    {
        x = y = 0;
        if (_funcs is null || !_funcs.GetGlyphContourPoint(this, glyph, pointIndex, out x, out y))
        {
            return false;
        }
        // Synthetic slant, then synthetic bold unless in place (the sum is clamped, not the shift).
        if (SlantXY != 0)
        {
            x = ClampToInt(x + HbMath.RoundF(y * SlantXY));
        }
        if (!EmboldenInPlace)
        {
            x = Buffer.SaturateAdd(x, _xScale < 0 ? -XStrength : XStrength);
        }
        return true;
    }

    internal bool GetGlyphContourPointForOrigin(uint glyph, uint pointIndex, Direction direction, out int x, out int y)
    {
        bool ret = TryGetGlyphContourPoint(glyph, pointIndex, out x, out y);
        if (ret)
        {
            SubtractGlyphOriginForDirection(glyph, direction, ref x, ref y);
        }
        return ret;
    }

    // ---- Names.

    public bool TryGetGlyphName(uint glyph, out string name)
    {
        if (_funcs is not null)
        {
            return _funcs.GetGlyphName(this, glyph, out name);
        }
        name = Ot.GetGlyphName(glyph) ?? "";
        if (name.Length == 0)
        {
            return false;
        }
        // hb_font_get_glyph_name copies the name as a C string (strncpy): it ends at a NUL byte in the font's name.
        int nul = name.IndexOf('\0');
        if (nul >= 0)
        {
            name = name[..nul];
        }
        return true;
    }

    /// <summary><c>hb_font_get_glyph_name</c> into a buffer: writes as much of the name as fits in
    /// <paramref name="buffer"/> minus one, then a NUL (nothing into an empty buffer).</summary>
    public bool TryGetGlyphName(uint glyph, Span<char> buffer, out int written)
    {
        written = 0;
        if (!buffer.IsEmpty)
        {
            buffer[0] = '\0';
        }
        if (!TryGetGlyphName(glyph, out string name))
        {
            return false;
        }
        if (!buffer.IsEmpty)
        {
            written = Math.Min(buffer.Length - 1, name.Length);
            name.AsSpan(0, written).CopyTo(buffer);
            buffer[written] = '\0';
        }
        return true;
    }

    /// <summary>The glyph's name, or gidDDD.</summary>
    public string GlyphToString(uint glyph) => TryGetGlyphName(glyph, out string name) ? name : "gid" + glyph.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool TryGetGlyphFromName(ReadOnlySpan<char> name, out uint glyph)
    {
        if (_funcs is not null)
        {
            return _funcs.GetGlyphFromName(this, name, out glyph);
        }
        return Ot.TryGetGlyphFromName(name, out glyph);
    }

    /// <summary>Parses a glyph name, a number, gidDDD or uniUUUU (<c>hb_font_glyph_from_string</c>).</summary>
    public bool TryGlyphFromString(ReadOnlySpan<char> s, out uint glyph)
    {
        if (TryGetGlyphFromName(s, out glyph))
        {
            return true;
        }
        if (HbNumber.TryParseUInt(s, 10, out glyph))
        {
            return true;
        }
        if (s.Length > 3)
        {
            if (s.StartsWith("gid") && HbNumber.TryParseUInt(s[3..], 10, out glyph))
            {
                return true;
            }
            if (s.StartsWith("uni") && HbNumber.TryParseUInt(s[3..], 16, out uint u) && TryGetNominalGlyph(u, out glyph))
            {
                return true;
            }
        }
        glyph = 0;
        return false;
    }

    // ---- Font extents.

    public bool TryGetHExtents(out FontExtents extents) => TryGetHExtents(out extents, synthetic: true);

    internal bool TryGetHExtents(out FontExtents extents, bool synthetic)
    {
        bool ret = _funcs is null ? OtMetrics.TryGetHExtents(this, out extents) : _funcs.GetFontHExtents(this, out extents);
        if (ret && synthetic)
        {
            int yShift = _yScale < 0 ? -YStrength : YStrength;
            extents.Ascender = Buffer.SaturateAdd(extents.Ascender, yShift);
        }
        return ret;
    }

    public bool TryGetVExtents(out FontExtents extents) => TryGetVExtents(out extents, synthetic: true);

    internal bool TryGetVExtents(out FontExtents extents, bool synthetic)
    {
        bool ret = _funcs is null ? OtMetrics.TryGetVExtents(this, out extents) : _funcs.GetFontVExtents(this, out extents);
        if (ret && synthetic)
        {
            int xShift = _xScale < 0 ? -XStrength : XStrength;
            if (EmboldenInPlace)
            {
                extents.Ascender = Buffer.SaturateAdd(extents.Ascender, xShift / 2);
                extents.Descender = Buffer.SaturateSub(extents.Descender, xShift - (xShift / 2));
            }
            else
            {
                extents.Ascender = Buffer.SaturateAdd(extents.Ascender, xShift);
            }
        }
        return ret;
    }

    internal FontExtents GetHExtentsWithFallback()
    {
        if (!TryGetHExtents(out FontExtents e))
        {
            e.Ascender = (int)(_yScale * .8);
            e.Descender = e.Ascender - _yScale;
            e.LineGap = 0;
        }
        return e;
    }

    internal FontExtents GetVExtentsWithFallback()
    {
        if (!TryGetVExtents(out FontExtents e))
        {
            e.Ascender = _xScale / 2;
            e.Descender = e.Ascender - _xScale;
            e.LineGap = 0;
        }
        return e;
    }

    public FontExtents GetExtentsForDirection(Direction direction) =>
        direction.IsHorizontal() ? GetHExtentsWithFallback() : GetVExtentsWithFallback();

    /// <summary>
    /// <c>hb_font_get_glyph_h_kerning</c>: the font functions' pair kerning (the OpenType functions have none; the
    /// shaper applies GPOS and the kern table itself).
    /// </summary>
    public int GetGlyphHKerning(uint leftGlyph, uint rightGlyph) => _funcs?.GetGlyphHKerning(this, leftGlyph, rightGlyph) ?? 0;
}
