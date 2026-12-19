// Port of skrifa 0.40 outline/glyf/mod.rs (Outlines::new, compute_scale, compute_hinted_scale) and
// outline/metrics.rs (GlyphHMetrics: the loader only checks whether HVAR is present).
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.TrueType;

/// <summary>The TrueType outline tables of a font, as skrifa's <c>glyf::Outlines</c> keeps them.</summary>
internal sealed class TtOutlines
{
    public readonly ReadOnlyMemory<byte> Glyf, Loca, Hmtx, Fpgm, Prep, Cvt;
    public readonly bool LongLoca;
    public readonly int NumberOfHMetrics;
    public readonly int CvtLength;
    public readonly ushort MaxFunctionDefs, MaxInstructionDefs, MaxTwilightPoints, MaxStackElements, MaxStorage;
    public readonly ushort GlyphCount;
    public readonly ushort UnitsPerEm;
    public readonly short TypoAscender, TypoDescender;
    public readonly bool PreferInterpreter;
    public readonly bool FractionalSizeHinting;
    public readonly bool HasGvar;
    public readonly int AxisCount;
    /// <summary>The gvar table, or null (skrifa's <c>font.gvar().ok()</c>).</summary>
    public readonly TtGvar? Gvar;
    /// <summary>The cvar table (empty when absent or too short to read).</summary>
    public readonly ReadOnlyMemory<byte> Cvar;
    /// <summary>True when an HVAR table can be read: skrifa then rounds phantom point deltas like FreeType does HVAR deltas.</summary>
    public readonly bool HasHvar;

    private TtOutlines(SfntTables tables, ReadOnlySpan<byte> head, ReadOnlyMemory<byte> glyf, ReadOnlyMemory<byte> loca, ReadOnlyMemory<byte> hmtx, int numberOfHMetrics)
    {
        Glyf = glyf;
        Loca = loca;
        Hmtx = hmtx;
        NumberOfHMetrics = numberOfHMetrics;
        FractionalSizeHinting = (U16(head, 16) & 0x0008) == 0;
        LongLoca = I16(head, 50) == 1;
        UnitsPerEm = U16(head, 18);
        var maxp = tables.Get("maxp").Span;
        ushort maxInstructions = 0;
        if (maxp.Length >= 6)
        {
            uint version = U32(maxp, 0);
            if (version == 0x00010000 && maxp.Length >= 32)
            {
                GlyphCount = U16(maxp, 4);
                MaxTwilightPoints = (ushort)Math.Min(U16(maxp, 16) + 4, ushort.MaxValue);
                MaxStorage = U16(maxp, 18);
                MaxFunctionDefs = U16(maxp, 20);
                MaxInstructionDefs = U16(maxp, 22);
                MaxStackElements = (ushort)Math.Min(U16(maxp, 24) + 32, ushort.MaxValue);
                maxInstructions = U16(maxp, 26);
            }
            else if (version == 0x00005000)
            {
                GlyphCount = U16(maxp, 4);
                MaxTwilightPoints = 4;
                MaxStackElements = 32;
            }
        }
        var os2 = tables.Get("OS/2").Span;
        if (os2.Length >= 72)
        {
            TypoAscender = I16(os2, 68);
            TypoDescender = I16(os2, 70);
        }
        Fpgm = tables.Get("fpgm");
        Prep = tables.Get("prep");
        Cvt = tables.Get("cvt ");
        CvtLength = Cvt.Length / 2;
        PreferInterpreter = !(maxInstructions == 0 && Fpgm.IsEmpty && Prep.IsEmpty);
        Gvar = TtGvar.TryCreate(tables.Get("gvar"));
        HasGvar = Gvar is not null;
        // skrifa's hinting instance takes the axis count from gvar.
        AxisCount = Gvar?.AxisCount ?? 0;
        var cvar = tables.Get("cvar");
        Cvar = TtCvar.IsValid(cvar.Span) ? cvar : default;
        HasHvar = tables.Get("HVAR").Length >= 20;
    }

    /// <summary>The outlines of <paramref name="face"/>, or null when it has no usable glyf/loca/hmtx tables.</summary>
    public static TtOutlines? TryCreate(FontFace face)
    {
        var tables = new SfntTables(face);
        var head = tables.Get("head").Span;
        var glyf = tables.Get("glyf");
        var loca = tables.Get("loca");
        var hhea = tables.Get("hhea").Span;
        var hmtx = tables.Get("hmtx");
        if (head.Length < 54 || glyf.IsEmpty || loca.IsEmpty || hhea.Length < 36 || hmtx.IsEmpty)
        {
            return null;
        }
        int numberOfHMetrics = U16(hhea, 34);
        if (hmtx.Length < numberOfHMetrics * 4)
        {
            return null;
        }
        return new TtOutlines(tables, head, glyf, loca, hmtx, numberOfHMetrics);
    }

    public int AdvanceWidth(int glyph)
    {
        var hmtx = Hmtx.Span;
        if (NumberOfHMetrics == 0)
        {
            return 0;
        }
        int index = glyph < NumberOfHMetrics ? glyph : NumberOfHMetrics - 1;
        return U16(hmtx, index * 4);
    }

    public int LeftSideBearing(int glyph)
    {
        var hmtx = Hmtx.Span;
        if (glyph < NumberOfHMetrics)
        {
            return I16(hmtx, glyph * 4 + 2);
        }
        int index = glyph - NumberOfHMetrics;
        int at = NumberOfHMetrics * 4 + index * 2;
        // read-fonts sizes the side bearing array by maxp.numGlyphs - numberOfHMetrics.
        if (index >= GlyphCount - NumberOfHMetrics || at + 2 > hmtx.Length)
        {
            return 0;
        }
        return I16(hmtx, at);
    }

    /// <summary>The <c>glyf</c> record of <paramref name="glyph"/>: false for a bad loca entry, true with empty data for a blank glyph.</summary>
    public bool TryGetGlyphData(int glyph, out ReadOnlyMemory<byte> data)
    {
        data = default;
        var loca = Loca.Span;
        uint start, end;
        if (LongLoca)
        {
            if ((glyph + 2) * 4 > loca.Length)
            {
                return false;
            }
            start = U32(loca, glyph * 4);
            end = U32(loca, glyph * 4 + 4);
        }
        else
        {
            if ((glyph + 2) * 2 > loca.Length)
            {
                return false;
            }
            start = U16(loca, glyph * 2) * 2u;
            end = U16(loca, glyph * 2 + 2) * 2u;
        }
        if (start == end)
        {
            return true;
        }
        if (end < start || end > (uint)Glyf.Length)
        {
            return false;
        }
        data = Glyf.Slice((int)start, (int)(end - start));
        return data.Length >= 10;
    }

    /// <summary>skrifa's <c>compute_scale</c>: (is scaled, 16.16 scale from font units to 26.6).</summary>
    public (bool IsScaled, int Scale) ComputeScale(float? ppem)
    {
        if (ppem is { } p && UnitsPerEm > 0)
        {
            return (true, HintMath.Div(FloatToIntSaturating(p * 64f), UnitsPerEm));
        }
        return (false, 0x10000);
    }

    public (bool IsScaled, int Scale) ComputeHintedScale(float? ppem)
    {
        if (ppem is { } p && !FractionalSizeHinting)
        {
            int bits = F26Dot6FromF64(p);
            return ComputeScale(HintMath.RoundF26Dot6(bits) / 64f);
        }
        return ComputeScale(ppem);
    }

    /// <summary>Rust's saturating <c>f32 as i32</c>.</summary>
    public static int FloatToIntSaturating(float value) =>
        float.IsNaN(value) ? 0 : value >= 2147483648f ? int.MaxValue : value <= -2147483648f ? int.MinValue : (int)value;

    /// <summary><c>F26Dot6::from_f64</c>: round half away from zero, then truncate.</summary>
    public static int F26Dot6FromF64(double x)
    {
        double frac = (double.IsNegative(x) ? 0.0 : 1.0) - 0.5;
        double v = x * 64 + frac;
        return double.IsNaN(v) ? 0 : v >= 2147483648.0 ? int.MaxValue : v <= -2147483648.0 ? int.MinValue : (int)v;
    }
}
