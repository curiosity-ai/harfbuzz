// Port of OT/Color/svg/svg.hh: the SVG table's document index (glyph → document blob) and
// paint_glyph's image call. HarfBuzz computes no SVG glyph extents (hb_ot_get_glyph_extents skips
// SVG), and SVG documents are handed out as stored (gzip included).
namespace HarfBuzz.OT.Color;

internal static class Svg
{
    /// <summary><c>SVG::sanitize</c>: the header and the document index array (entries are not checked).</summary>
    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 10))
        {
            return false;
        }
        long entries = c.U32(2);
        // (this+svgDocEntries).sanitize_shallow: a null offset gives the Null array.
        return entries == 0 || (c.CheckStruct(entries, 2) && c.CheckRange(entries + 2, c.U16(entries) * 12L));
    }

    private static ReadOnlySpan<byte> Table(Face face) => face.Ot.Svg;

    /// <summary><c>has_data</c>: a non-zero document index offset.</summary>
    public static bool HasData(Face face) => R.U32(Table(face), 2) != 0;

    public static int DocumentCount(Face face)
    {
        ReadOnlySpan<byte> t = Table(face);
        uint entries = R.U32(t, 2);
        return entries == 0 ? 0 : R.U16(t, (int)entries);
    }

    /// <summary><c>SortedArray16Of&lt;SVGDocumentIndexEntry&gt;::bfind</c>.</summary>
    public static bool TryGetDocumentIndex(Face face, uint glyph, out int index)
    {
        index = 0;
        ReadOnlySpan<byte> t = Table(face);
        uint entries = R.U32(t, 2);
        if (entries == 0)
        {
            return false;
        }
        int lo = 0, hi = R.U16(t, (int)entries) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int e = (int)entries + 2 + (mid * 12);
            if (glyph < R.U16(t, e))
            {
                hi = mid - 1;
            }
            else if (glyph > R.U16(t, e + 2))
            {
                lo = mid + 1;
            }
            else
            {
                index = mid;
                return true;
            }
        }
        return false;
    }

    public static bool TryGetDocumentGlyphRange(Face face, int index, out uint start, out uint end)
    {
        start = end = 0;
        ReadOnlySpan<byte> t = Table(face);
        uint entries = R.U32(t, 2);
        if (entries == 0 || (uint)index >= R.U16(t, (int)entries))
        {
            return false;
        }
        int e = (int)entries + 2 + (index * 12);
        start = R.U16(t, e);
        end = R.U16(t, e + 2);
        return true;
    }

    /// <summary><c>reference_blob_for_glyph</c>: the document's bytes (a sub-blob clamped to the table), or empty.</summary>
    public static ReadOnlyMemory<byte> ReferenceBlob(Face face, uint glyph)
    {
        if (!TryGetDocumentIndex(face, glyph, out int index))
        {
            return default;
        }
        ReadOnlySpan<byte> t = Table(face);
        uint entries = R.U32(t, 2);
        int e = (int)entries + 2 + (index * 12);
        long offset = entries + (long)R.U32(t, e + 4);
        long length = R.U32(t, e + 8);
        ReadOnlyMemory<byte> table = face.ReferenceTable(new Tag(OtTags.T("SVG ")));
        if (offset >= table.Length)
        {
            return default;
        }
        return table.Slice((int)offset, (int)Math.Min(length, table.Length - offset));
    }

    /// <summary><c>SVG::accelerator_t::paint_glyph</c>: the document as an image without extents.</summary>
    public static bool PaintGlyph<TPaint>(Font font, uint glyph, ref TPaint funcs)
        where TPaint : IPaintFuncs
    {
        if (!HasData(font.Face))
        {
            return false;
        }
        ReadOnlyMemory<byte> blob = ReferenceBlob(font.Face, glyph);
        return !blob.IsEmpty && funcs.Image(blob.Span, 0, 0, PaintImageFormat.Svg, 0f, null);
    }
}
