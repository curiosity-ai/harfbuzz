// The rest of hb-font.h's hb_font_* API on Font: serial, synthetic getters, the batch and
// direction/origin helpers, and font-funcs selection by name.
namespace HarfBuzz;

public sealed partial class Font
{
    private uint _serial;

    /// <summary><c>hb_font_get_serial</c>: a number that changes whenever the font does (scale, ppem, variations,
    /// funcs, synthetic settings, parent), for invalidating caches keyed on the font.</summary>
    public uint Serial => _serial;

    /// <summary><c>hb_font_changed</c>: tells the font that data its funcs read has changed, bumping
    /// <see cref="Serial"/> and dropping cached derived values. Ignored on an immutable font.</summary>
    public void NotifyChanged()
    {
        if (!IsImmutable)
        {
            Changed();
        }
    }

    /// <summary><c>hb_font_get_synthetic_bold</c>.</summary>
    public (float XEmbolden, float YEmbolden, bool InPlace) SyntheticBold => (_xEmbolden, _yEmbolden, EmboldenInPlace);

    /// <summary><c>hb_font_set_ppem</c>.</summary>
    public void SetPpem(uint xPpem, uint yPpem)
    {
        if (IsImmutable || (_xPpem == xPpem && _yPpem == yPpem))
        {
            return;
        }
        _xPpem = xPpem;
        _yPpem = yPpem;
        Changed();
    }

    /// <summary><c>hb_font_list_funcs</c>: the font-function sets <see cref="SetFuncsUsing"/> knows. HarfBuzz.Net has
    /// the OpenType functions only (no FreeType or Fontations).</summary>
    public static IReadOnlyList<string> FuncsList { get; } = ["ot"];

    /// <summary><c>hb_font_set_funcs_using</c>: selects font functions by name (null or empty: the default, "ot").
    /// False for an unknown name or an immutable font.</summary>
    public bool SetFuncsUsing(string? name)
    {
        if (IsImmutable || (!string.IsNullOrEmpty(name) && name != "ot"))
        {
            return false;
        }
        SetOpenTypeFuncs();
        return true;
    }

    /// <summary>
    /// <c>hb_font_create_without_funcs_or_fail</c>: a font on <paramref name="face"/> with variations set up from
    /// the face (named instance included) but no functions: every query answers like the empty font until
    /// <see cref="SetFuncs"/> is called.
    /// </summary>
    public static Font CreateWithoutFuncs(Face face)
    {
        var font = new Font(face);
        font.SetFuncs(FontFuncs.Default);
        return font;
    }

    /// <summary><c>hb_font_get_glyph_h_advances</c>: the horizontal advances of <paramref name="glyphs"/>.</summary>
    public void GetGlyphHAdvances(ReadOnlySpan<uint> glyphs, Span<int> advances)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(advances.Length, glyphs.Length);
        for (int i = 0; i < glyphs.Length; i++)
        {
            advances[i] = GetGlyphHAdvance(glyphs[i]);
        }
    }

    /// <summary><c>hb_font_get_glyph_v_advances</c>.</summary>
    public void GetGlyphVAdvances(ReadOnlySpan<uint> glyphs, Span<int> advances)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(advances.Length, glyphs.Length);
        for (int i = 0; i < glyphs.Length; i++)
        {
            advances[i] = GetGlyphVAdvance(glyphs[i]);
        }
    }

    /// <summary><c>hb_font_get_glyph_advances_for_direction</c>.</summary>
    public void GetGlyphAdvancesForDirection(Direction direction, ReadOnlySpan<uint> glyphs, Span<int> advances)
    {
        if (direction.IsHorizontal())
        {
            GetGlyphHAdvances(glyphs, advances);
        }
        else
        {
            GetGlyphVAdvances(glyphs, advances);
        }
    }

    /// <summary><c>hb_font_get_glyph_h_origins</c>: the horizontal origins of <paramref name="glyphs"/>; false if any
    /// glyph has none.</summary>
    public bool TryGetGlyphHOrigins(ReadOnlySpan<uint> glyphs, Span<int> x, Span<int> y)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(x.Length, glyphs.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(y.Length, glyphs.Length);
        bool ret = true;
        for (int i = 0; i < glyphs.Length; i++)
        {
            ret &= TryGetGlyphHOrigin(glyphs[i], out x[i], out y[i]);
        }
        return ret;
    }

    /// <summary><c>hb_font_get_glyph_v_origins</c>.</summary>
    public bool TryGetGlyphVOrigins(ReadOnlySpan<uint> glyphs, Span<int> x, Span<int> y)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(x.Length, glyphs.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(y.Length, glyphs.Length);
        bool ret = true;
        for (int i = 0; i < glyphs.Length; i++)
        {
            ret &= TryGetGlyphVOrigin(glyphs[i], out x[i], out y[i]);
        }
        return ret;
    }

    /// <summary><c>hb_font_get_glyph_kerning_for_direction</c>: the pair's kerning along the direction (vertical
    /// kerning is deprecated in HarfBuzz and always 0).</summary>
    public void GetGlyphKerningForDirection(uint firstGlyph, uint secondGlyph, Direction direction, out int x, out int y)
    {
        if (direction.IsHorizontal())
        {
            y = 0;
            x = GetGlyphHKerning(firstGlyph, secondGlyph);
        }
        else
        {
            x = 0;
            y = 0;
        }
    }

    /// <summary><c>hb_font_get_glyph_extents_for_origin</c>: the extents relative to the glyph's origin for
    /// <paramref name="direction"/>.</summary>
    public bool TryGetGlyphExtentsForOrigin(uint glyph, Direction direction, out GlyphExtents extents)
    {
        if (!TryGetGlyphExtents(glyph, out extents))
        {
            return false;
        }
        int x = extents.XBearing, y = extents.YBearing;
        SubtractGlyphOriginForDirection(glyph, direction, ref x, ref y);
        extents = extents with { XBearing = x, YBearing = y };
        return true;
    }

    /// <summary><c>hb_font_get_glyph_contour_point_for_origin</c>.</summary>
    public bool TryGetGlyphContourPointForOrigin(uint glyph, uint pointIndex, Direction direction, out int x, out int y)
    {
        if (!TryGetGlyphContourPoint(glyph, pointIndex, out x, out y))
        {
            return false;
        }
        SubtractGlyphOriginForDirection(glyph, direction, ref x, ref y);
        return true;
    }
}
