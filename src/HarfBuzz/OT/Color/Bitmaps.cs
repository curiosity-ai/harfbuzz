// Port of OT/Color/CBDT/CBDT.hh and OT/Color/sbix/sbix.hh: PNG bitmap glyphs (glyph extents,
// the PNG data and paint_glyph's image call). Only PNG images are supported, as in HarfBuzz.
namespace HarfBuzz.OT.Color;

internal static class Cbdt
{
    private const int MaxStrikes = 256; // HB_CBLC_MAX_STRIKES

    /// <summary><c>CBLC::sanitize</c>: every strike's index subtable array and index subtables.</summary>
    public static bool SanitizeCblc(ReadOnlySpan<byte> cblc)
    {
        if (cblc.IsEmpty)
        {
            return true; // hb_blob_get_empty: nothing to reject
        }
        var c = new Sanitizer(cblc);
        if (!c.CheckStruct(0, 8) || c.U16(0) is not (2 or 3))
        {
            return false;
        }
        // sizeTables: Array32Of<BitmapSizeTable>
        uint count = c.U32(4);
        if (!c.CheckArray(8, count, 48))
        {
            return false;
        }
        for (uint i = 0; i < count; i++)
        {
            if (!SanitizeBitmapSize(ref c, 8 + (i * 48L)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool SanitizeBitmapSize(ref Sanitizer c, long size)
    {
        if (!c.CheckStruct(size, 48))
        {
            return false;
        }
        // indexSubtableArrayOffset: NNOffset32To<IndexSubtableArray> (base = CBLC), numberOfIndexSubtables
        long array = c.U32(size);
        uint count = c.U32(size + 8);
        if (!c.CheckArray(array, count, 8))
        {
            return false;
        }
        for (uint i = 0; i < count; i++)
        {
            long record = array + (i * 8L);
            if (!c.CheckStruct(record, 8))
            {
                return false;
            }
            uint first = c.U16(record), last = c.U16(record + 2);
            if (first > last)
            {
                return false;
            }
            // offsetToSubtable: Offset32To<IndexSubtable> (base = the array), null is fine
            uint offset = c.U32(record + 4);
            if (offset != 0 && !SanitizeIndexSubtable(ref c, array + offset, last - first + 1))
            {
                return false;
            }
        }
        return true;
    }

    private static bool SanitizeIndexSubtable(ref Sanitizer c, long sub, uint glyphCount)
    {
        if (!c.CheckStruct(sub, 8))
        {
            return false;
        }
        return c.U16(sub) switch
        {
            1 => c.CheckStruct(sub, 8) && c.CheckArray(sub + 8, glyphCount + 1L, 4),
            2 => c.CheckStruct(sub, 20),
            3 => c.CheckStruct(sub, 8) && c.CheckArray(sub + 8, glyphCount + 1L, 2),
            5 => c.CheckStruct(sub, 24) && c.CheckArray(sub + 24, c.U32(sub + 20), 2),
            _ => true,
        };
    }

    /// <summary><c>CBLC::choose_strike</c>: the offset of the BitmapSizeTable, or -1.</summary>
    private static int ChooseStrike(ReadOnlySpan<byte> cblc, Font font)
    {
        int count = (int)Math.Min(R.U32(cblc, 4), MaxStrikes);
        if (count == 0)
        {
            return -1;
        }
        uint requested = Math.Max(font.XPpem, font.YPpem);
        if (requested == 0)
        {
            requested = 1u << 30; // Choose largest strike.
        }
        int best = 0;
        uint bestPpem = Math.Max(R.U8(cblc, 8 + 44), R.U8(cblc, 8 + 45));
        for (int i = 1; i < count; i++)
        {
            int s = 8 + (i * 48);
            uint ppem = Math.Max(R.U8(cblc, s + 44), R.U8(cblc, s + 45));
            if ((requested <= ppem && ppem < bestPpem) || (requested > bestPpem && ppem > bestPpem))
            {
                best = i;
                bestPpem = ppem;
            }
        }
        return 8 + (best * 48);
    }

    private readonly record struct Image(int Offset, int Length, int Format, int Subtable, int StrikePpemX, int StrikePpemY);

    /// <summary>Finds the image data of a glyph in the chosen strike.</summary>
    private static bool TryFind(ReadOnlySpan<byte> cblc, ReadOnlySpan<byte> cbdt, Font font, uint glyph, out Image image)
    {
        image = default;
        if (R.U16(cbdt, 0) == 0 || R.U16(cblc, 0) is not (2 or 3))
        {
            return false;
        }
        int strike = ChooseStrike(cblc, font);
        if (strike < 0)
        {
            return false;
        }
        int ppemX = R.U8(cblc, strike + 44), ppemY = R.U8(cblc, strike + 45);
        int array = (int)R.U32(cblc, strike);
        uint tables = R.U32(cblc, strike + 8);
        for (uint i = 0; i < tables; i++)
        {
            int record = array + (int)(i * 8);
            if (!R.Has(cblc, record, 8))
            {
                return false;
            }
            uint first = R.U16(cblc, record), last = R.U16(cblc, record + 2);
            if (glyph < first || glyph > last)
            {
                continue;
            }
            if (ppemX == 0 || ppemY == 0)
            {
                return false;
            }
            int sub = array + (int)R.U32(cblc, record + 4);
            int indexFormat = R.U16(cblc, sub), imageFormat = R.U16(cblc, sub + 2);
            uint dataOffset = R.U32(cblc, sub + 4);
            long offset, length;
            switch (indexFormat)
            {
                case 1 or 3:
                {
                    int idx = (int)(glyph - first);
                    int width = indexFormat == 1 ? 4 : 2;
                    long a = indexFormat == 1 ? R.U32(cblc, sub + 8 + (idx * 4)) : R.U16(cblc, sub + 8 + (idx * 2));
                    long b = indexFormat == 1 ? R.U32(cblc, sub + 8 + ((idx + 1) * 4)) : R.U16(cblc, sub + 8 + ((idx + 1) * 2));
                    _ = width;
                    if (b <= a)
                    {
                        return false;
                    }
                    offset = dataOffset + a;
                    length = b - a;
                    break;
                }
                case 2 or 5:
                {
                    uint imageSize = R.U32(cblc, sub + 8);
                    long idx = glyph - first;
                    if (indexFormat == 5)
                    {
                        uint n = R.U32(cblc, sub + 20);
                        idx = -1;
                        long lo = 0, hi = (long)n - 1;
                        while (lo <= hi)
                        {
                            long mid = (lo + hi) >>> 1;
                            uint g = R.U16(cblc, sub + 24 + (int)(mid * 2));
                            if (glyph < g)
                            {
                                hi = mid - 1;
                            }
                            else if (glyph > g)
                            {
                                lo = mid + 1;
                            }
                            else
                            {
                                idx = mid;
                                break;
                            }
                        }
                        if (idx < 0)
                        {
                            return false;
                        }
                    }
                    if (imageSize == 0)
                    {
                        return false;
                    }
                    offset = dataOffset + (idx * imageSize);
                    length = imageSize;
                    if (offset > uint.MaxValue)
                    {
                        return false;
                    }
                    break;
                }
                default:
                    return false;
            }
            if (offset > cbdt.Length || cbdt.Length - offset < length)
            {
                return false;
            }
            image = new Image((int)offset, (int)length, imageFormat, sub, ppemX, ppemY);
            return true;
        }
        return false;
    }

    /// <summary>Glyph extents in strike pixels (y up), as <c>CBDT::accelerator_t::get_extents (scale = false)</c>.</summary>
    private static bool TryGetPixelExtents(ReadOnlySpan<byte> cblc, ReadOnlySpan<byte> cbdt, in Image image, out GlyphExtents e)
    {
        e = default;
        int metrics;
        switch (image.Format)
        {
            case 17 when image.Length >= 9:
            case 18 when image.Length >= 12:
                metrics = image.Offset;
                e = new GlyphExtents(R.I8(cbdt, metrics + 2), R.I8(cbdt, metrics + 3), R.U8(cbdt, metrics + 1), -R.U8(cbdt, metrics));
                return true;
            case 19 when image.Length >= 4:
            {
                int indexFormat = R.U16(cblc, image.Subtable);
                if (indexFormat is not (2 or 5))
                {
                    return false;
                }
                metrics = image.Subtable + 12;
                e = new GlyphExtents(R.I8(cblc, metrics + 2), R.I8(cblc, metrics + 3), R.U8(cblc, metrics + 1), -R.U8(cblc, metrics));
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary><c>get_extents (scale = true)</c>: in font units scaled by the font.</summary>
    public static bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents)
    {
        ReadOnlySpan<byte> cblc = font.Face.Ot.Cblc, cbdt = font.Face.Ot.Cbdt;
        extents = default;
        if (!TryFind(cblc, cbdt, font, glyph, out Image image) || !TryGetPixelExtents(cblc, cbdt, image, out GlyphExtents e))
        {
            return false;
        }
        // SmallGlyphMetrics::get_extents scales by the font first, then the strike scale converts to font units.
        font.ScaleGlyphExtents(ref e);
        float xScale = font.Face.Upem / (float)image.StrikePpemX;
        float yScale = font.Face.Upem / (float)image.StrikePpemY;
        extents = new GlyphExtents(Font.ClampToInt(HbMath.RoundF(e.XBearing * xScale)), Font.ClampToInt(HbMath.RoundF(e.YBearing * yScale)),
            Font.ClampToInt(HbMath.RoundF(e.Width * xScale)), Font.ClampToInt(HbMath.RoundF(e.Height * yScale)));
        return true;
    }

    /// <summary>The PNG data of a glyph (<c>reference_png</c>), empty when there is none.</summary>
    public static ReadOnlyMemory<byte> ReferencePng(Font font, uint glyph)
    {
        ReadOnlySpan<byte> cblc = font.Face.Ot.Cblc, cbdt = font.Face.Ot.Cbdt;
        if (!TryFind(cblc, cbdt, font, glyph, out Image image))
        {
            return default;
        }
        int header = image.Format switch
        {
            17 => 9,
            18 => 12,
            19 => 4,
            _ => -1,
        };
        if (header < 0 || image.Length < header)
        {
            return default;
        }
        long length = R.U32(cbdt, image.Offset + header - 4);
        ReadOnlyMemory<byte> table = font.Face.ReferenceTable(new Tag(OtTags.Cbdt));
        long start = image.Offset + header;
        // hb_blob_create_sub_blob clamps to the blob.
        length = Math.Min(length, Math.Max(0, table.Length - start));
        return start > table.Length ? default : table.Slice((int)start, (int)length);
    }

    public static bool PaintGlyph<TPaint>(Font font, uint glyph, ref TPaint funcs)
        where TPaint : IPaintFuncs
    {
        ReadOnlySpan<byte> cblc = font.Face.Ot.Cblc, cbdt = font.Face.Ot.Cbdt;
        if (R.U16(cbdt, 0) == 0)
        {
            return false;
        }
        if (!font.TryGetGlyphExtents(glyph, out GlyphExtents extents, synthetic: false))
        {
            return false;
        }
        if (!TryFind(cblc, cbdt, font, glyph, out Image image) || !TryGetPixelExtents(cblc, cbdt, image, out GlyphExtents pixels))
        {
            return false;
        }
        ReadOnlyMemory<byte> png = ReferencePng(font, glyph);
        if (png.IsEmpty)
        {
            return false;
        }
        return funcs.Image(png.Span, (uint)pixels.Width, (uint)-pixels.Height, PaintImageFormat.Png, 0f, extents);
    }
}

internal static class Sbix
{
    private static readonly uint Png = OtTags.T("png "), Dupe = OtTags.T("dupe");

    /// <summary><c>choose_strike</c>: the smallest strike at least as large as requested, or else the largest; first of equal ppems wins.</summary>
    private static int ChooseStrike(ReadOnlySpan<byte> t, Font font)
    {
        uint count = R.U32(t, 4);
        uint requested = Math.Max(font.XPpem, font.YPpem);
        if (requested == 0)
        {
            requested = 1u << 30;
        }
        int best = -1, max = -1;
        uint bestPpem = uint.MaxValue, maxPpem = 0;
        for (uint i = 0; i < count; i++)
        {
            int strike = (int)R.U32(t, 8 + (int)(i * 4));
            uint ppem = R.U16(t, strike);
            if (ppem >= requested && ppem < bestPpem)
            {
                best = strike;
                bestPpem = ppem;
            }
            if (max < 0 || ppem > maxPpem)
            {
                max = strike;
                maxPpem = ppem;
            }
        }
        return best >= 0 ? best : max;
    }

    /// <summary><c>SBIXStrike::get_glyph_blob</c> for PNG data.</summary>
    private static bool TryGetGlyph(Font font, uint glyph, out int dataOffset, out int dataLength, out int xOffset, out int yOffset, out int strikePpem)
    {
        dataOffset = dataLength = xOffset = yOffset = strikePpem = 0;
        ReadOnlySpan<byte> t = font.Face.Table(OtTags.Sbix);
        if (R.U16(t, 0) == 0)
        {
            return false;
        }
        int strike = ChooseStrike(t, font);
        if (strike <= 0 || strike >= t.Length)
        {
            return false;
        }
        int ppem = R.U16(t, strike);
        if (ppem == 0)
        {
            return false;
        }
        uint numGlyphs = (uint)font.Face.GlyphCount;
        int strikeLength = t.Length - strike;
        for (int retry = 8; ; retry--)
        {
            uint a = R.U32(t, strike + 4 + (int)(glyph * 4)), b = R.U32(t, strike + 8 + (int)(glyph * 4));
            if (glyph >= numGlyphs || b <= a || b - a <= 8 || b > strikeLength)
            {
                return false;
            }
            int g = strike + (int)a;
            int length = (int)(b - a) - 8;
            if (R.U32(t, g + 4) == Dupe)
            {
                if (length >= 2 && retry > 0)
                {
                    glyph = R.U16(t, g + 8);
                    continue;
                }
                return false;
            }
            if (R.U32(t, g + 4) != Png)
            {
                return false;
            }
            strikePpem = ppem;
            xOffset = R.I16(t, g);
            yOffset = R.I16(t, g + 2);
            dataOffset = g + 8;
            dataLength = length;
            return true;
        }
    }

    public static ReadOnlyMemory<byte> ReferencePng(Font font, uint glyph) =>
        TryGetGlyph(font, glyph, out int offset, out int length, out _, out _, out _)
            ? font.Face.ReferenceTable(new Tag(OtTags.Sbix)).Slice(offset, length)
            : default;

    /// <summary><c>get_png_extents</c>.</summary>
    public static bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents, bool scale)
    {
        extents = default;
        if (!TryGetGlyph(font, glyph, out int offset, out int length, out int xOffset, out int yOffset, out int strikePpem))
        {
            // An empty blob reads as a zero PNG header; HarfBuzz returns strike_ppem (0 here).
            return false;
        }
        ReadOnlySpan<byte> png = R.Slice(font.Face.Table(OtTags.Sbix), offset, length);
        uint width = R.U32(png, 16), height = R.U32(png, 20);
        if (height >= 65536 || width >= 65536)
        {
            return false;
        }
        var e = new GlyphExtents(xOffset, Font.ClampToInt((long)height + yOffset), (int)width, -(int)height);
        if (strikePpem != 0 && scale)
        {
            float s = font.Face.Upem / (float)strikePpem;
            e = new GlyphExtents(Font.ClampToInt(HbMath.RoundF(e.XBearing * s)), Font.ClampToInt(HbMath.RoundF(e.YBearing * s)),
                Font.ClampToInt(HbMath.RoundF(e.Width * s)), Font.ClampToInt(HbMath.RoundF(e.Height * s)));
        }
        if (scale)
        {
            font.ScaleGlyphExtents(ref e);
        }
        extents = e;
        return true;
    }

    public static bool PaintGlyph<TPaint>(Font font, uint glyph, ref TPaint funcs)
        where TPaint : IPaintFuncs
    {
        if (R.U16(font.Face.Table(OtTags.Sbix), 0) == 0)
        {
            return false;
        }
        if (!font.TryGetGlyphExtents(glyph, out GlyphExtents extents, synthetic: false) || !TryGetExtents(font, glyph, out GlyphExtents pixels, scale: false))
        {
            return false;
        }
        ReadOnlyMemory<byte> png = ReferencePng(font, glyph);
        if (png.IsEmpty)
        {
            return false;
        }
        return funcs.Image(png.Span, (uint)pixels.Width, (uint)-pixels.Height, PaintImageFormat.Png, 0f, extents);
    }
}
