// Port of hb_font_funcs_t (hb-font.h / hb-font.cc): user font functions and their defaults, which
// forward to the parent font with the scale converted (hb_font_get_*_default), as sub-fonts use.
namespace HarfBuzz;

/// <summary>
/// Font functions (<c>hb_font_funcs_t</c>): override the methods a font should answer itself and set
/// them with <see cref="Font.SetFuncs"/>. Every method's default forwards to <see cref="Font.Parent"/>
/// with its values converted to the font's scale (<c>hb_font_get_*_default</c>); a font without a parent
/// answers like the empty font (no glyphs, an advance of one em, and a zero horizontal origin). Fonts made with <see cref="Font(Face)"/> use the built-in OpenType
/// functions until <see cref="Font.SetFuncs"/> is called. Values are in the font's scale; the font adds
/// its synthetic bold and slant on top.
/// </summary>
public class FontFuncs
{
    /// <summary>The functions of a sub-font: every method forwards to the parent.</summary>
    public static FontFuncs Default { get; } = new();

    private static int ScaleX(Font font, int v) => font.ParentScaleXDistance(v);

    private static int ScaleY(Font font, int v) => font.ParentScaleYDistance(v);

    /// <summary><c>font_h_extents</c>.</summary>
    public virtual bool GetFontHExtents(Font font, out FontExtents extents)
    {
        extents = default;
        if (font.Parent is not Font p || !p.TryGetHExtents(out extents, synthetic: false))
        {
            return false;
        }
        extents = new FontExtents(ScaleY(font, extents.Ascender), ScaleY(font, extents.Descender), ScaleY(font, extents.LineGap));
        return true;
    }

    /// <summary><c>font_v_extents</c>.</summary>
    public virtual bool GetFontVExtents(Font font, out FontExtents extents)
    {
        extents = default;
        if (font.Parent is not Font p || !p.TryGetVExtents(out extents, synthetic: false))
        {
            return false;
        }
        extents = new FontExtents(ScaleX(font, extents.Ascender), ScaleX(font, extents.Descender), ScaleX(font, extents.LineGap));
        return true;
    }

    /// <summary><c>nominal_glyph</c>.</summary>
    public virtual bool GetNominalGlyph(Font font, uint unicode, out uint glyph)
    {
        glyph = 0;
        return font.Parent is Font p && p.TryGetNominalGlyph(unicode, out glyph);
    }

    /// <summary><c>nominal_glyphs</c>: maps code points until one has no glyph; returns how many were mapped.</summary>
    public virtual int GetNominalGlyphs(Font font, ReadOnlySpan<uint> unicodes, Span<uint> glyphs)
    {
        for (int i = 0; i < unicodes.Length; i++)
        {
            if (!GetNominalGlyph(font, unicodes[i], out glyphs[i]))
            {
                return i;
            }
        }
        return unicodes.Length;
    }

    /// <summary><c>variation_glyph</c>.</summary>
    public virtual bool GetVariationGlyph(Font font, uint unicode, uint variationSelector, out uint glyph)
    {
        glyph = 0;
        return font.Parent is Font p && p.TryGetVariationGlyph(unicode, variationSelector, out glyph);
    }

    /// <summary><c>glyph_h_advance</c>.</summary>
    public virtual int GetGlyphHAdvance(Font font, uint glyph) =>
        font.Parent is Font p ? ScaleX(font, p.GetGlyphHAdvance(glyph, synthetic: false)) : font.XScale;

    /// <summary><c>glyph_v_advance</c>.</summary>
    public virtual int GetGlyphVAdvance(Font font, uint glyph) =>
        font.Parent is Font p ? ScaleY(font, p.GetGlyphVAdvance(glyph, synthetic: false)) : -font.YScale;

    /// <summary><c>glyph_h_advances</c>.</summary>
    public virtual void GetGlyphHAdvances(Font font, ReadOnlySpan<uint> glyphs, Span<int> advances)
    {
        for (int i = 0; i < glyphs.Length; i++)
        {
            advances[i] = GetGlyphHAdvance(font, glyphs[i]);
        }
    }

    /// <summary><c>glyph_v_advances</c>.</summary>
    public virtual void GetGlyphVAdvances(Font font, ReadOnlySpan<uint> glyphs, Span<int> advances)
    {
        for (int i = 0; i < glyphs.Length; i++)
        {
            advances[i] = GetGlyphVAdvance(font, glyphs[i]);
        }
    }

    /// <summary><c>glyph_h_origin</c>.</summary>
    public virtual bool GetGlyphHOrigin(Font font, uint glyph, out int x, out int y)
    {
        x = y = 0;
        if (font.Parent is not Font p)
        {
            return true;
        }
        bool ret = p.TryGetGlyphHOrigin(glyph, out x, out y);
        if (ret)
        {
            x = ScaleX(font, x);
            y = ScaleY(font, y);
        }
        return ret;
    }

    /// <summary><c>glyph_v_origin</c>.</summary>
    public virtual bool GetGlyphVOrigin(Font font, uint glyph, out int x, out int y)
    {
        x = y = 0;
        if (font.Parent is not Font p)
        {
            return false;
        }
        bool ret = p.TryGetGlyphVOrigin(glyph, out x, out y);
        if (ret)
        {
            x = ScaleX(font, x);
            y = ScaleY(font, y);
        }
        return ret;
    }

    /// <summary><c>glyph_h_kerning</c>.</summary>
    public virtual int GetGlyphHKerning(Font font, uint leftGlyph, uint rightGlyph) =>
        font.Parent is Font p ? ScaleX(font, p.GetGlyphHKerning(leftGlyph, rightGlyph)) : 0;

    /// <summary><c>glyph_extents</c>.</summary>
    public virtual bool GetGlyphExtents(Font font, uint glyph, out GlyphExtents extents)
    {
        extents = default;
        if (font.Parent is not Font p || !p.TryGetGlyphExtents(glyph, out extents, synthetic: false))
        {
            return false;
        }
        extents = new GlyphExtents(ScaleX(font, extents.XBearing), ScaleY(font, extents.YBearing), ScaleX(font, extents.Width), ScaleY(font, extents.Height));
        return true;
    }

    /// <summary><c>glyph_contour_point</c>.</summary>
    public virtual bool GetGlyphContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
    {
        x = y = 0;
        if (font.Parent is not Font p || !p.TryGetGlyphContourPoint(glyph, pointIndex, out x, out y))
        {
            return false;
        }
        x = ScaleX(font, x);
        y = ScaleY(font, y);
        return true;
    }

    /// <summary><c>glyph_name</c>.</summary>
    public virtual bool GetGlyphName(Font font, uint glyph, out string name)
    {
        name = "";
        return font.Parent is Font p && p.TryGetGlyphName(glyph, out name);
    }

    /// <summary><c>glyph_from_name</c>.</summary>
    public virtual bool GetGlyphFromName(Font font, ReadOnlySpan<char> name, out uint glyph)
    {
        glyph = 0;
        return font.Parent is Font p && p.TryGetGlyphFromName(name, out glyph);
    }

    /// <summary>
    /// <c>draw_glyph_or_fail</c>: draws the outline in the font's scale; the default draws the parent's
    /// outline scaled by the scale ratio.
    /// </summary>
    public virtual bool DrawGlyph<TSink>(Font font, uint glyph, ref TSink sink)
        where TSink : IGlyphOutlineSink
    {
        if (font.Parent is not Font p)
        {
            return false;
        }
        (int px, int py) = p.Scale;
        (int x, int y) = font.Scale;
        // hb_font_draw_glyph_default_adaptor_t: the parent's outline, scaled.
        OutlineRecording outline = OutlineRecording.Rent();
        try
        {
            long budget = OT.Glyf.GlyphBudget;
            if (!p.DrawGlyphCore(glyph, ref outline, ref budget, synthetic: false))
            {
                return false;
            }
            outline.Scale(px != 0 ? (float)x / px : 0f, py != 0 ? (float)y / py : 0f);
            outline.Replay(ref sink);
            return true;
        }
        finally
        {
            outline.Return();
        }
    }

    /// <summary><c>paint_glyph_or_fail</c>: the default paints the parent's glyph under a scale transform.</summary>
    public virtual bool PaintGlyph<TPaint>(Font font, uint glyph, ref TPaint paint, uint palette, Color foreground)
        where TPaint : IPaintFuncs
    {
        Font? p = font.Parent;
        (int px, int py) = p?.Scale ?? (0, 0);
        (int x, int y) = font.Scale;
        paint.PushTransform(px != 0 ? (float)x / px : 0f, 0f, 0f, py != 0 ? (float)y / py : 0f, 0f, 0f);
        bool ret = p is not null && p.TryPaintGlyph(glyph, ref paint, palette, foreground);
        paint.PopTransform();
        return ret;
    }
}
