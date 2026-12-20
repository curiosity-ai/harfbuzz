// Port of hb-ot-math-table.hh (the MATH table) with its sanitize methods.
using System.Runtime.CompilerServices;

namespace HarfBuzz.OT.Layout;

internal static partial class LayoutSanitize
{
    /// <summary><c>MATH::sanitize</c>.</summary>
    public static bool SanitizeMath(ReadOnlySpan<byte> table)
    {
        if (table.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(table);
        return c.CheckStruct(0, 10) && c.U16(0) == 1
            && Offset16(ref c, 4, 0, static (ref Sanitizer c, long p) => MathConstants(ref c, p))
            && Offset16(ref c, 6, 0, static (ref Sanitizer c, long p) => MathGlyphInfo(ref c, p))
            && Offset16(ref c, 8, 0, static (ref Sanitizer c, long p) => MathVariants(ref c, p));
    }

    private static bool MathValueRecord(ref Sanitizer c, long p, long @base) =>
        c.CheckStruct(p, 4) && Offset16(ref c, p + 2, @base, static (ref Sanitizer c, long d) => Device(ref c, d));

    private static bool MathValueRecords(ref Sanitizer c, long p, int count, long @base)
    {
        for (int i = 0; i < count; i++)
        {
            if (!MathValueRecord(ref c, p + (i * 4L), @base))
            {
                return false;
            }
        }
        return true;
    }

    private static bool MathConstants(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 214) && MathValueRecords(ref c, p + 8, 51, p);

    private static bool MathCoverageValues(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 4)
        && Offset16(ref c, p, p, static (ref Sanitizer c, long cov) => Coverage(ref c, cov))
        && Array16(ref c, p + 2, 4) && MathValueRecords(ref c, p + 4, c.U16(p + 2), p);

    private static bool MathKern(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 2) && c.CheckRange(p + 2, ((2L * c.U16(p)) + 1) * 4)
        && MathValueRecords(ref c, p + 2, (2 * c.U16(p)) + 1, p);

    private static bool MathKernInfo(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 4)
            || !Offset16(ref c, p, p, static (ref Sanitizer c, long cov) => Coverage(ref c, cov))
            || !Array16(ref c, p + 2, 8))
        {
            return false;
        }
        for (int i = 0, n = c.U16(p + 2) * 4; i < n; i++)
        {
            if (!Offset16(ref c, p + 4 + (i * 2L), p, static (ref Sanitizer c, long k) => MathKern(ref c, k)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool MathGlyphInfo(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 8)
        && Offset16(ref c, p, p, static (ref Sanitizer c, long t) => MathCoverageValues(ref c, t))
        && Offset16(ref c, p + 2, p, static (ref Sanitizer c, long t) => MathCoverageValues(ref c, t))
        && Offset16(ref c, p + 4, p, static (ref Sanitizer c, long t) => Coverage(ref c, t))
        && Offset16(ref c, p + 6, p, static (ref Sanitizer c, long t) => MathKernInfo(ref c, t));

    private static bool MathGlyphAssembly(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 6) && MathValueRecord(ref c, p, p) && Array16(ref c, p + 4, 10);

    private static bool MathGlyphConstruction(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 4)
        && Offset16(ref c, p, p, static (ref Sanitizer c, long a) => MathGlyphAssembly(ref c, a))
        && Array16(ref c, p + 2, 4);

    private static bool MathVariants(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 10)
            || !Offset16(ref c, p + 2, p, static (ref Sanitizer c, long cov) => Coverage(ref c, cov))
            || !Offset16(ref c, p + 4, p, static (ref Sanitizer c, long cov) => Coverage(ref c, cov)))
        {
            return false;
        }
        int count = c.U16(p + 6) + c.U16(p + 8);
        if (!c.CheckRange(p + 10, count * 2L))
        {
            return false;
        }
        for (int i = 0; i < count; i++)
        {
            if (!Offset16(ref c, p + 10 + (i * 2L), p, static (ref Sanitizer c, long g) => MathGlyphConstruction(ref c, g)))
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>The sanitized MATH table of a face (<c>face->table.MATH</c>) and its lookups.</summary>
internal sealed class MathTable
{
    private static readonly ConditionalWeakTable<Face, MathTable> s_tables = [];

    private readonly ReadOnlyMemory<byte> _data;

    private MathTable(Face face)
    {
        ReadOnlyMemory<byte> m = face.ReferenceTable(Tag.Create("MATH"));
        _data = LayoutSanitize.SanitizeMath(m.Span) ? m : ReadOnlyMemory<byte>.Empty;
    }

    public static MathTable Get(Face face) => s_tables.GetValue(face, static f => new MathTable(f));

    public ReadOnlySpan<byte> Data => _data.Span;

    public int Length => _data.Length;

    public bool HasData => R.U32(Data, 0) != 0;

    private static int Off16(ReadOnlySpan<byte> t, int b, int at) => LayoutClosure.Off16(t, b, at);

    public int Constants => R.U16(Data, 4);

    public int GlyphInfo => R.U16(Data, 6);

    public int Variants => R.U16(Data, 8);

    /// <summary><c>MathValueRecord::get_x_value</c> / <c>get_y_value</c>.</summary>
    public static int Value(ReadOnlySpan<byte> t, int record, int @base, Font font, bool x)
    {
        int v = (short)R.U16(t, record);
        int device = Off16(t, @base, record - @base + 2);
        Gdef gdef = font.Face.Ot.Gdef;
        // get_var_store: the GDEF store only for variation devices.
        return x
            ? BaseTable.SaturateAdd(font.EmScaleX(v), Device.GetXDelta(t, device, font, gdef.Table, gdef.VarStore))
            : BaseTable.SaturateAdd(font.EmScaleY(v), Device.GetYDelta(t, device, font, gdef.Table, gdef.VarStore));
    }

    /// <summary><c>MATH::is_bad_cambria</c>.</summary>
    public bool IsBadCambria()
    {
        ReadOnlySpan<byte> t = Data;
        int c = Constants;
        return Length == 25722 && R.U16(t, c + 6) == 2500 && R.U16(t, c + 4) == 3000;
    }

    /// <summary><c>MathConstants::get_value</c>.</summary>
    public int GetConstant(MathConstant constant, Font font)
    {
        ReadOnlySpan<byte> t = Data;
        int c = Constants;
        int k = (int)constant;
        if (c == 0)
        {
            return 0;
        }
        switch (constant)
        {
            case MathConstant.ScriptPercentScaleDown or MathConstant.ScriptScriptPercentScaleDown:
                return (short)R.U16(t, c + (k * 2));
            case MathConstant.DelimitedSubFormulaMinHeight or MathConstant.DisplayOperatorMinHeight:
                return font.EmScaleY(R.U16(t, c + 4 + ((k - 2) * 2)));
            case MathConstant.RadicalKernAfterDegree or MathConstant.RadicalKernBeforeDegree
                or MathConstant.SkewedFractionHorizontalGap or MathConstant.SpaceAfterScript:
                return Value(t, c + 8 + ((k - 4) * 4), c, font, x: true);
            case MathConstant.RadicalDegreeBottomRaisePercent:
                return (short)R.U16(t, c + 212);
            default:
                return (uint)k > (uint)MathConstant.RadicalDegreeBottomRaisePercent
                    ? 0
                    : Value(t, c + 8 + ((k - 4) * 4), c, font, x: false);
        }
    }

    /// <summary>The MathValueRecord for <paramref name="glyph"/> in a coverage + value array table
    /// (-1 = not covered, 0 = the Null record).</summary>
    private static int CoveredRecord(ReadOnlySpan<byte> t, int table, uint glyph)
    {
        int index = table == 0 ? Coverage.NotCovered : Coverage.Get(t, Off16(t, table, 0), glyph);
        if (index < 0)
        {
            return -1;
        }
        return index < R.U16(t, table + 2) ? table + 4 + (index * 4) : 0;
    }

    public int GetItalicsCorrection(uint glyph, Font font)
    {
        ReadOnlySpan<byte> t = Data;
        int table = Off16(t, GlyphInfo, 0);
        int record = CoveredRecord(t, table, glyph);
        return record <= 0 ? 0 : Value(t, record, table, font, x: true);
    }

    public int GetTopAccentAttachment(uint glyph, Font font)
    {
        ReadOnlySpan<byte> t = Data;
        int table = Off16(t, GlyphInfo, 2);
        int record = CoveredRecord(t, table, glyph);
        return record < 0 ? font.GetGlyphHAdvance(glyph) / 2 : record == 0 ? 0 : Value(t, record, table, font, x: true);
    }

    public bool IsExtendedShape(uint glyph)
    {
        ReadOnlySpan<byte> t = Data;
        return Coverage.Get(t, Off16(t, GlyphInfo, 4), glyph) >= 0;
    }

    /// <summary>The MathKern table for <paramref name="glyph"/> at <paramref name="kern"/> (0 = Null).</summary>
    private int KernTable(uint glyph, MathKern kern)
    {
        ReadOnlySpan<byte> t = Data;
        int info = Off16(t, GlyphInfo, 6);
        if (info == 0 || (uint)kern > 3)
        {
            return 0;
        }
        int index = Coverage.Get(t, Off16(t, info, 0), glyph);
        if (index < 0 || index >= R.U16(t, info + 2))
        {
            return 0;
        }
        return Off16(t, info, 4 + (index * 8) + ((int)kern * 2));
    }

    public int GetKerning(uint glyph, MathKern kern, int correctionHeight, Font font)
    {
        ReadOnlySpan<byte> t = Data;
        int k = KernTable(glyph, kern);
        if (k == 0)
        {
            return 0;
        }
        int heightCount = R.U16(t, k);
        int sign = font.YScale < 0 ? -1 : +1;
        // hb_bsearch_impl over the correction heights.
        int lo = 0, hi = heightCount - 1, pos = 0;
        bool found = false;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int b = Value(t, k + 2 + (mid * 4), k, font, x: false);
            int cmp = correctionHeight == b ? 0 : sign > 0 ? (correctionHeight < b ? -1 : +1) : (b < correctionHeight ? -1 : +1);
            if (cmp < 0)
            {
                hi = mid - 1;
            }
            else if (cmp > 0)
            {
                lo = mid + 1;
            }
            else
            {
                pos = mid;
                found = true;
                break;
            }
        }
        if (!found)
        {
            pos = lo;
        }
        int i = found ? pos + 1 : pos;
        return Value(t, k + 2 + ((heightCount + i) * 4), k, font, x: true);
    }

    public int GetKernings(uint glyph, MathKern kern, int start, Span<MathKernEntry> entries, out int count, Font font)
    {
        count = 0;
        ReadOnlySpan<byte> t = Data;
        int k = KernTable(glyph, kern);
        if (k == 0)
        {
            return 0;
        }
        int heightCount = R.U16(t, k);
        int entriesCount = heightCount + 1;
        if ((uint)start < (uint)entriesCount)
        {
            count = Math.Min(entries.Length, entriesCount - start);
        }
        for (int i = 0; i < count; i++)
        {
            int j = start + i;
            int maxHeight = j == heightCount ? int.MaxValue : Value(t, k + 2 + (j * 4), k, font, x: false);
            entries[i] = new MathKernEntry(maxHeight, Value(t, k + 2 + ((heightCount + j) * 4), k, font, x: true));
        }
        return entriesCount;
    }

    public int GetMinConnectorOverlap(Direction direction, Font font) =>
        Variants == 0 ? 0 : font.EmScaleDir(R.U16(Data, Variants), direction);

    /// <summary><c>MathVariants::get_glyph_construction</c> (0 = Null).</summary>
    private int GlyphConstruction(uint glyph, Direction direction)
    {
        ReadOnlySpan<byte> t = Data;
        int v = Variants;
        if (v == 0)
        {
            return 0;
        }
        bool vertical = direction.IsVertical();
        int vertCount = R.U16(t, v + 6);
        int count = vertical ? vertCount : R.U16(t, v + 8);
        int index = Coverage.Get(t, Off16(t, v, vertical ? 2 : 4), glyph);
        if (index < 0 || index >= count)
        {
            return 0;
        }
        if (!vertical)
        {
            index += vertCount;
        }
        return Off16(t, v, 10 + (index * 2));
    }

    public int GetVariants(uint glyph, Direction direction, Font font, int start, Span<MathGlyphVariant> variants, out int count)
    {
        count = 0;
        ReadOnlySpan<byte> t = Data;
        int g = GlyphConstruction(glyph, direction);
        if (g == 0)
        {
            return 0;
        }
        int len = R.U16(t, g + 2);
        if ((uint)start < (uint)len)
        {
            count = Math.Min(variants.Length, len - start);
        }
        long mult = direction.IsVertical() ? font.YMult : font.XMult;
        for (int i = 0; i < count; i++)
        {
            int r = g + 4 + ((start + i) * 4);
            variants[i] = new MathGlyphVariant(R.U16(t, r), Font.EmMult(R.U16(t, r + 2), mult));
        }
        return len;
    }

    public int GetParts(uint glyph, Direction direction, Font font, int start, Span<MathGlyphPart> parts, out int count, out int italicsCorrection)
    {
        count = 0;
        italicsCorrection = 0;
        ReadOnlySpan<byte> t = Data;
        int g = GlyphConstruction(glyph, direction);
        int a = g == 0 ? 0 : Off16(t, g, 0);
        if (a == 0)
        {
            return 0;
        }
        int len = R.U16(t, a + 4);
        if ((uint)start < (uint)len)
        {
            count = Math.Min(parts.Length, len - start);
        }
        long mult = direction.IsVertical() ? font.YMult : font.XMult;
        for (int i = 0; i < count; i++)
        {
            int r = a + 6 + ((start + i) * 10);
            parts[i] = new MathGlyphPart(
                R.U16(t, r),
                Font.EmMult(R.U16(t, r + 2), mult),
                Font.EmMult(R.U16(t, r + 4), mult),
                Font.EmMult(R.U16(t, r + 6), mult),
                (MathGlyphPartFlags)(R.U16(t, r + 8) & 1));
        }
        italicsCorrection = Value(t, a, a, font, x: true);
        return len;
    }
}
