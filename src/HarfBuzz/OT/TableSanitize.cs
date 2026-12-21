// Port of hb_sanitize_context_t::reference_table<T> (hb-sanitize.hh) keyed by table tag: whether HarfBuzz 15.2 would
// accept the blob of a table as T::sanitize does, for the tables hb-subset reads through plan->source_table<T>
// (hb-subset-plan.hh) and the face's sanitized table loaders (hb-ot-face-table-list.hh). The checks are the ones the
// face accelerators already use; this only puts them behind one entry point.
using HarfBuzz.OT.Color;
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT;

internal static class TableSanitize
{
    /// <summary>
    /// <c>hb_sanitize_context_t ().reference_table&lt;T&gt; (face)</c> for the table type of <paramref name="tag"/>: false
    /// when that table's sanitize rejects <paramref name="table"/>. An empty table passes (HarfBuzz returns the empty
    /// blob for it, which callers check separately); tags without a sanitizer here pass. CFF and CFF2 are checked by
    /// their accelerators (<c>cff1::accelerator_t</c> is valid only when its blob sanitizes and its DICTs parse).
    /// </summary>
    public static bool Sanitize(Face face, uint tag, ReadOnlySpan<byte> table)
    {
        if (table.IsEmpty)
        {
            return true;
        }
        uint numGlyphs = (uint)face.GlyphCount;
        switch (new Tag(tag).ToString())
        {
            case "head":
                // head::sanitize: check_struct, version.major 1, the magic number.
                return table.Length >= 54 && R.U16(table, 0) == 1 && R.U32(table, 12) == 0x5F0F3CF5u;
            case "maxp":
                return Face.MaxpSanitize(table, 2);
            case "MAXP":
                return Face.MaxpSanitize(table, 3);
            case "hdmx":
                return Hdmx(table);
            case "name":
                return NameAccelerator.Sanitize(table);
            case "cmap":
            case "DMAP":
                return CmapAccelerator.Sanitize(table);
            case "OS/2":
                return OtFace.SanitizeOs2(table);
            case "post":
                return Post(table);
            case "VORG":
                return Vorg(table);
            case "STAT":
                return OtStyle.SanitizeStat(table);
            case "fvar":
                return Var.Fvar.Sanitize(table);
            case "avar":
                return Var.Avar.Sanitize(table);
            case "cvar":
                // cvar::sanitize: check_struct (version and the TupleVariationData header), version.major 1.
                return table.Length >= 8 && R.U16(table, 0) == 1;
            case "gvar":
                return OtFace.SanitizeGvar(table, numGlyphs, wide: false);
            case "GVAR":
                return OtFace.SanitizeGvar(table, numGlyphs, wide: true);
            case "HVAR":
                return Var.Hvar.Sanitize(table, vertical: false);
            case "VVAR":
                return Var.Hvar.Sanitize(table, vertical: true);
            case "MVAR":
                return Var.Mvar.Sanitize(table);
            case "VARC":
                return Varc.Sanitize(table);
            case "sbix":
                return ColorSanitize.Sbix(table, numGlyphs);
            case "COLR":
                return ColorSanitize.Colr(table);
            case "CPAL":
                return ColorSanitize.Cpal(table);
            case "CBLC":
                return Cbdt.SanitizeCblc(table);
            case "SVG ":
                return Svg.Sanitize(table);
            case "GDEF":
                return LayoutSanitize.SanitizeGdef(table);
            case "GSUB":
                return LayoutSanitize.SanitizeGsubGpos(table, gsub: true, lazySomeGpos: false);
            case "GPOS":
                return LayoutSanitize.SanitizeGsubGpos(table, gsub: false, lazySomeGpos: false);
            case "BASE":
                return LayoutSanitize.SanitizeBase(table);
            case "MATH":
                return LayoutSanitize.SanitizeMath(table);
            // hmtxvmtx::sanitize and glyf::sanitize accept anything (their readers check as they go).
            default:
                return true;
        }
    }

    /// <summary><c>hdmx::sanitize</c>: the header, a record size of at least 2 and every device record in range.</summary>
    private static bool Hdmx(ReadOnlySpan<byte> t)
    {
        if (t.Length < 8)
        {
            return false;
        }
        uint numRecords = R.U16(t, 2), size = R.U32(t, 4);
        ulong total = (ulong)numRecords * size;
        if (total > uint.MaxValue)
        {
            return false;
        }
        uint records = (uint)total;
        // min_size + numRecords * sizeDeviceRecord > numRecords * sizeDeviceRecord (no 32-bit wrap).
        if (unchecked(8u + records) <= records || size < 2)
        {
            return false;
        }
        return 8UL + records <= (ulong)t.Length;
    }

    /// <summary><c>post::sanitize</c>: versions 1, 2 (with its glyph name index array) and 3.</summary>
    private static bool Post(ReadOnlySpan<byte> t)
    {
        if (t.Length < 32)
        {
            return false;
        }
        uint version = R.U32(t, 0);
        return version switch
        {
            0x00010000 or 0x00030000 => true,
            0x00020000 => t.Length >= 34 && 34L + (R.U16(t, 32) * 2L) <= t.Length,
            _ => false,
        };
    }

    /// <summary><c>VORG::sanitize</c>: version 1 (16-bit glyph ids) or the beyond-64k version 2 (24-bit ids and count).</summary>
    private static bool Vorg(ReadOnlySpan<byte> t)
    {
        if (t.Length < 4)
        {
            return false;
        }
        int major = R.U16(t, 0);
        int w = major switch
        {
            1 => 2,
            2 => 3,
            _ => 0,
        };
        if (w == 0 || t.Length < 6 + w)
        {
            return false;
        }
        long n = Layout.LT.Value(t, 6, w);
        return 6L + w + (n * (w + 2)) <= t.Length;
    }
}
