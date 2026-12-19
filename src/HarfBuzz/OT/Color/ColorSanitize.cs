// Port of the sanitize methods of OT/Color/COLR/COLR.hh, OT/Color/CPAL/CPAL.hh and
// OT/Color/sbix/sbix.hh. The face loads each table through hb_sanitize_context_t; a table that
// fails reads as empty (HarfBuzz 15.2 never edits, so one bad offset drops the whole table).
namespace HarfBuzz.OT.Color;

internal static class ColorSanitize
{
    private const int MaxNestingLevel = 64; // HB_MAX_NESTING_LEVEL

    /// <summary><c>CPAL::sanitize</c>: the color records, the palette indices and the version 1 arrays.</summary>
    public static bool Cpal(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 12))
        {
            return false;
        }
        int numColors = c.U16(2), numPalettes = c.U16(4), numColorRecords = c.U16(6);
        if (!c.CheckArray(c.U32(8), numColorRecords, 4) || !c.CheckArray(12, numPalettes, 2))
        {
            return false;
        }
        if (c.U16(0) == 0)
        {
            return true;
        }
        // CPALV1Tail::sanitize after the palette indices; each array is optional.
        long v1 = 12 + (numPalettes * 2L);
        if (!c.CheckStruct(v1, 12))
        {
            return false;
        }
        uint flags = c.U32(v1), paletteLabels = c.U32(v1 + 4), colorLabels = c.U32(v1 + 8);
        return (flags == 0 || c.CheckArray(flags, numPalettes, 4)) &&
            (paletteLabels == 0 || c.CheckArray(paletteLabels, numPalettes, 2)) &&
            (colorLabels == 0 || c.CheckArray(colorLabels, numColors, 2));
    }

    /// <summary><c>sbix::sanitize</c>: version 1+, every strike with an offset for each glyph and one past the last.</summary>
    public static bool Sbix(ReadOnlySpan<byte> t, uint numGlyphs)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t, numGlyphs);
        if (!c.CheckStruct(0, 8) || c.U16(0) < 1 || !c.CheckStruct(4, 4))
        {
            return false;
        }
        uint strikes = c.U32(4);
        if (!c.CheckArray(8, strikes, 4))
        {
            return false;
        }
        for (uint i = 0; i < strikes; i++)
        {
            long field = 8 + (i * 4L);
            if (!c.CheckStruct(field, 4))
            {
                return false;
            }
            uint strike = c.U32(field);
            if (strike != 0 && !(c.CheckStruct(strike, 4) && c.CheckArray(strike + 4L, (long)numGlyphs + 1, 4)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// <c>COLR::sanitize</c>: the version 0 base glyph and layer records; for version 1 also the base
    /// glyph list, the layer list, the clip list, the delta-set index map and the variation store.
    /// </summary>
    public static bool Colr(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 14) || !c.CheckArray(c.U32(4), c.U16(2), 6) || !c.CheckArray(c.U32(8), c.U16(12), 4))
        {
            return false;
        }
        if (c.U16(0) == 0)
        {
            return true;
        }
        return Offset32(ref c, 14, out uint baseGlyphList) && (baseGlyphList == 0 || BaseGlyphList(ref c, baseGlyphList)) &&
            Offset32(ref c, 18, out uint layerList) && (layerList == 0 || LayerList(ref c, layerList)) &&
            Offset32(ref c, 22, out uint clipList) && (clipList == 0 || ClipList(ref c, clipList)) &&
            Offset32(ref c, 26, out uint varIdxMap) && (varIdxMap == 0 || Var.DeltaSetIndexMap.Sanitize(ref c, varIdxMap)) &&
            Offset32(ref c, 30, out uint varStore) && (varStore == 0 || Layout.LayoutSanitize.ItemVariationStore(ref c, varStore));
    }

    /// <summary><c>OffsetTo::sanitize_shallow</c>: the offset field is readable.</summary>
    private static bool Offset32(ref Sanitizer c, long field, out uint offset)
    {
        offset = c.CheckStruct(field, 4) ? c.U32(field) : 0;
        return c.CheckStruct(field, 4);
    }

    private static bool Offset24(ref Sanitizer c, long field, out uint offset)
    {
        offset = c.CheckStruct(field, 3) ? c.U24(field) : 0;
        return c.CheckStruct(field, 3);
    }

    /// <summary><c>BaseGlyphList::sanitize</c>: <c>BaseGlyphPaintRecord</c>s whose paints are relative to the list.</summary>
    private static bool BaseGlyphList(ref Sanitizer c, long list)
    {
        if (!c.CheckStruct(list, 4))
        {
            return false;
        }
        uint count = c.U32(list);
        if (!c.CheckArray(list + 4, count, 6))
        {
            return false;
        }
        for (uint i = 0; i < count; i++)
        {
            long rec = list + 4 + (i * 6L);
            if (!c.CheckStruct(rec, 6) || !Offset32(ref c, rec + 2, out uint paint) || (paint != 0 && !Paint(ref c, list + paint)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>LayerList::sanitize</c>: <c>Array32OfOffset32To&lt;Paint&gt;</c> relative to the list.</summary>
    private static bool LayerList(ref Sanitizer c, long list)
    {
        if (!c.CheckStruct(list, 4))
        {
            return false;
        }
        uint count = c.U32(list);
        if (!c.CheckArray(list + 4, count, 4))
        {
            return false;
        }
        for (uint i = 0; i < count; i++)
        {
            if (!Offset32(ref c, list + 4 + (i * 4L), out uint paint) || (paint != 0 && !Paint(ref c, list + paint)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>ClipList::sanitize</c>: <c>ClipRecord</c>s and their <c>ClipBox</c>es (formats 1 and 2).</summary>
    private static bool ClipList(ref Sanitizer c, long list)
    {
        if (!c.CheckStruct(list, 5) || !c.CheckStruct(list + 1, 4))
        {
            return false;
        }
        uint count = c.U32(list + 1);
        if (!c.CheckArray(list + 5, count, 7))
        {
            return false;
        }
        for (uint i = 0; i < count; i++)
        {
            long rec = list + 5 + (i * 7L);
            if (!c.CheckStruct(rec, 7) || !Offset24(ref c, rec + 4, out uint box))
            {
                return false;
            }
            if (box == 0)
            {
                continue;
            }
            long p = list + box;
            if (!c.CheckStruct(p, 1))
            {
                return false;
            }
            bool ok = c.U8(p) switch
            {
                1 => c.CheckStruct(p, 9),
                2 => c.CheckStruct(p, 13) && c.CheckStruct(p, 9),
                _ => true,
            };
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>Paint::sanitize</c>: the recursion limit, then the format's own checks.</summary>
    private static bool Paint(ref Sanitizer c, long p)
    {
        if (c.RecursionDepth >= MaxNestingLevel)
        {
            return false;
        }
        c.RecursionDepth++;
        bool ok = PaintFormat(ref c, p);
        c.RecursionDepth--;
        return ok;
    }

    /// <summary>An <c>Offset24To&lt;Paint&gt;</c> relative to <paramref name="base"/>.</summary>
    private static bool SubPaint(ref Sanitizer c, long field, long @base) =>
        Offset24(ref c, field, out uint o) && (o == 0 || Paint(ref c, @base + o));

    /// <summary>An <c>Offset24To&lt;ColorLine&gt;</c>: the extend byte and the stops (6 bytes, 10 when variable).</summary>
    private static bool ColorLine(ref Sanitizer c, long field, long @base, bool variable)
    {
        if (!Offset24(ref c, field, out uint o))
        {
            return false;
        }
        if (o == 0)
        {
            return true;
        }
        long line = @base + o;
        return c.CheckStruct(line, 3) && c.CheckStruct(line + 1, 2) && c.CheckRange(line + 3, c.U16(line + 1) * (variable ? 10L : 6L));
    }

    /// <summary>
    /// The format dispatch of <c>Paint</c> (formats 1–33; unknown formats pass). <c>Variable&lt;T&gt;</c>
    /// checks its own size (four more bytes for the VarIdxBase) before the value's checks.
    /// </summary>
    private static bool PaintFormat(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 1))
        {
            return false;
        }
        int format = c.U8(p);
        switch (format)
        {
            case 1:
                return c.CheckStruct(p, 6);
            case 2:
                return c.CheckStruct(p, 5);
            case 3:
                return c.CheckStruct(p, 9) && c.CheckStruct(p, 5);
            case 4 or 6:
                return c.CheckStruct(p, 16) && ColorLine(ref c, p + 1, p, variable: false);
            case 5 or 7:
                return c.CheckStruct(p, 20) && c.CheckStruct(p, 16) && ColorLine(ref c, p + 1, p, variable: true);
            case 8:
                return c.CheckStruct(p, 12) && ColorLine(ref c, p + 1, p, variable: false);
            case 9:
                return c.CheckStruct(p, 16) && c.CheckStruct(p, 12) && ColorLine(ref c, p + 1, p, variable: true);
            case 10:
                return c.CheckStruct(p, 6) && SubPaint(ref c, p + 1, p);
            case 11:
                return c.CheckStruct(p, 3);
            case 12 or 13:
            {
                // PaintTransform: the source paint, then the (variable) Affine2x3.
                if (!c.CheckStruct(p, 7) || !SubPaint(ref c, p + 1, p) || !Offset24(ref c, p + 4, out uint transform))
                {
                    return false;
                }
                return transform == 0 || (format == 12 ? c.CheckStruct(p + transform, 24) : c.CheckStruct(p + transform, 28) && c.CheckStruct(p + transform, 24));
            }
            case 32:
                // PaintComposite spends ops on every visit: a shared sub-graph can make the walk exponential.
                return c.CheckStruct(p, 8) && c.CheckOps(8) && SubPaint(ref c, p + 1, p) && SubPaint(ref c, p + 5, p);
            case 33:
                return c.CheckStruct(p, 7) && SubPaint(ref c, p + 1, p);
            case >= 14 and <= 31:
            {
                int size = ((format - 14) / 2) switch
                {
                    0 => 8, // PaintTranslate
                    1 => 8, // PaintScale
                    2 => 12, // PaintScaleAroundCenter
                    3 => 6, // PaintScaleUniform
                    4 => 10, // PaintScaleUniformAroundCenter
                    5 => 6, // PaintRotate
                    6 => 10, // PaintRotateAroundCenter
                    7 => 8, // PaintSkew
                    _ => 12, // PaintSkewAroundCenter
                };
                bool variable = (format & 1) != 0;
                return (!variable || c.CheckStruct(p, size + 4)) && c.CheckStruct(p, size) && SubPaint(ref c, p + 1, p);
            }
            default:
                return true;
        }
    }
}
