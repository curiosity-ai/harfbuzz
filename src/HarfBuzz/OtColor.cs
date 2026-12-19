// Port of hb-ot-color.cc / hb-ot-color.h: palettes (CPAL), COLRv0 layers, COLRv1 paint presence
// and PNG glyph data (sbix, CBDT).
using HarfBuzz.OT;
using HarfBuzz.OT.Color;

namespace HarfBuzz;

/// <summary>A COLRv0 layer (<c>hb_ot_color_layer_t</c>): a glyph painted in a palette color (0xFFFF: foreground).</summary>
public readonly record struct ColorLayer(uint Glyph, uint ColorIndex);

/// <summary>Palette flags (<c>hb_ot_color_palette_flags_t</c>).</summary>
[Flags]
public enum ColorPaletteFlags : uint
{
    Default = 0,
    UsableWithLightBackground = 1,
    UsableWithDarkBackground = 2,
}

/// <summary>The <c>hb_ot_color_*</c> API.</summary>
public static class OtColor
{
    public static bool HasPalettes(Face face) => new Cpal(face.Table(OtTags.Cpal)).PaletteCount != 0;

    public static int PaletteCount(Face face) => new Cpal(face.Table(OtTags.Cpal)).PaletteCount;

    public static uint PaletteNameId(Face face, int palette) => new Cpal(face.Table(OtTags.Cpal)).PaletteNameId(palette);

    public static uint PaletteColorNameId(Face face, int color) => new Cpal(face.Table(OtTags.Cpal)).ColorNameId(color);

    public static ColorPaletteFlags PaletteFlags(Face face, int palette) => (ColorPaletteFlags)new Cpal(face.Table(OtTags.Cpal)).PaletteFlags(palette);

    /// <summary>Copies the palette's colors from <paramref name="start"/> into <paramref name="colors"/>; returns the palette size.</summary>
    public static int GetPaletteColors(Face face, int palette, int start, Span<Color> colors, out int count)
    {
        var cpal = new Cpal(face.Table(OtTags.Cpal));
        ReadOnlySpan<byte> p = cpal.PaletteColors(palette);
        int total = p.Length / 4;
        count = Math.Clamp(total - start, 0, colors.Length);
        for (int i = 0; i < count; i++)
        {
            colors[i] = Cpal.ColorAt(p, start + i);
        }
        return total;
    }

    public static bool HasLayers(Face face) => Colr.HasV0Data(face.Table(OtTags.Colr));

    /// <summary>The glyph's COLRv0 layers from <paramref name="start"/>; returns the layer count.</summary>
    public static int GetGlyphLayers(Face face, uint glyph, int start, Span<ColorLayer> layers, out int count) =>
        Colr.GetGlyphLayers(face.Table(OtTags.Colr), glyph, start, layers, out count);

    public static bool HasPaint(Face face) => Colr.HasV1Data(face.Table(OtTags.Colr));

    public static bool GlyphHasPaint(Face face, uint glyph) => Colr.GetBaseGlyphPaint(face.Table(OtTags.Colr), glyph) != 0;

    /// <summary><c>hb_ot_color_has_svg</c>.</summary>
    public static bool HasSvg(Face face) => Svg.HasData(face);

    /// <summary><c>hb_ot_color_get_svg_document_count</c>.</summary>
    public static int GetSvgDocumentCount(Face face) => Svg.DocumentCount(face);

    /// <summary><c>hb_ot_color_glyph_get_svg_document_index</c>.</summary>
    public static bool TryGetGlyphSvgDocumentIndex(Face face, uint glyph, out int index) => Svg.TryGetDocumentIndex(face, glyph, out index);

    /// <summary><c>hb_ot_color_get_svg_document_glyph_range</c>.</summary>
    public static bool TryGetSvgDocumentGlyphRange(Face face, int index, out uint startGlyph, out uint endGlyph) =>
        Svg.TryGetDocumentGlyphRange(face, index, out startGlyph, out endGlyph);

    /// <summary>The glyph's SVG document as stored (possibly gzip-compressed), or empty (<c>hb_ot_color_glyph_reference_svg</c>).</summary>
    public static ReadOnlyMemory<byte> GlyphReferenceSvg(Face face, uint glyph)
    {
        ArgumentNullException.ThrowIfNull(face);
        return Svg.ReferenceBlob(face, glyph);
    }

    public static bool HasPng(Face face) =>
        R.U16(face.Table(OtTags.Sbix), 0) != 0 || R.U16(face.Ot.Cbdt, 0) != 0;

    /// <summary>The glyph's PNG at the font's ppem (sbix first, then CBDT), or empty (<c>hb_ot_color_glyph_reference_png</c>).</summary>
    public static ReadOnlyMemory<byte> GlyphReferencePng(Font font, uint glyph)
    {
        ArgumentNullException.ThrowIfNull(font);
        ReadOnlyMemory<byte> png = Sbix.ReferencePng(font, glyph);
        return png.IsEmpty ? Cbdt.ReferencePng(font, glyph) : png;
    }
}
