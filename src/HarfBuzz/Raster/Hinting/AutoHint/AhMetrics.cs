// Port of skrifa 0.40 outline/autohint/metrics/mod.rs (style metrics, Scale, width quantization and the
// fixed point helpers) and the data types of metrics/blues.rs.
namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>Width properties of one axis.</summary>
internal struct WidthMetrics
{
    /// <summary>Used for creating edges.</summary>
    public int EdgeDistanceThreshold;

    /// <summary>Default stem thickness.</summary>
    public int StandardWidth;

    /// <summary>Is the standard width very light?</summary>
    public bool IsExtraLight;
}

internal struct ScaledWidth
{
    /// <summary>Width after applying the scale.</summary>
    public int Scaled;

    /// <summary>Grid-fitted width.</summary>
    public int Fitted;

    public ScaledWidth(int scaled, int fitted)
    {
        Scaled = scaled;
        Fitted = fitted;
    }
}

internal struct UnscaledBlue
{
    public int Position, Overshoot, Ascender, Descender;
    public BlueZones Zones;
}

internal struct ScaledBlue
{
    public ScaledWidth Position, Overshoot;
    public BlueZones Zones;
    public bool IsActive;
}

/// <summary>Unscaled metrics of one axis (the union of FreeType's latin and cjk axis records).</summary>
internal sealed class UnscaledAxisMetrics
{
    public const int MaxWidths = 16;
    public const int MaxBlues = 8;

    public int Dim;
    public readonly int[] Widths = new int[MaxWidths];
    public int WidthCount;
    public WidthMetrics WidthMetrics;
    public readonly UnscaledBlue[] Blues = new UnscaledBlue[MaxBlues];
    public int BlueCount;

    public ReadOnlySpan<int> WidthSpan => Widths.AsSpan(0, WidthCount);

    public ReadOnlySpan<UnscaledBlue> BlueSpan => Blues.AsSpan(0, BlueCount);

    /// <summary>The largest width, or null without widths.</summary>
    public int? MaxWidth => WidthCount > 0 ? Widths[WidthCount - 1] : null;
}

/// <summary>Unscaled metrics of one style; immutable once computed and shared by all sizes.</summary>
internal sealed class UnscaledStyleMetrics
{
    public int ClassIndex;
    public bool DigitsHaveSameWidth;
    public readonly UnscaledAxisMetrics[] Axes = [new() { Dim = AhAxis.Horizontal }, new() { Dim = AhAxis.Vertical }];

    public StyleClass StyleClass => AhTables.StyleClasses[ClassIndex];
}

/// <summary>Scaled metrics of one axis (reused per glyph).</summary>
internal sealed class ScaledAxisMetrics
{
    public int Dim;

    /// <summary>Font unit to 26.6 scale in the axis direction.</summary>
    public int Scale;

    /// <summary>1/64 pixel delta in the axis direction.</summary>
    public int Delta;

    public readonly ScaledWidth[] Widths = new ScaledWidth[UnscaledAxisMetrics.MaxWidths];
    public int WidthCount;
    public WidthMetrics WidthMetrics;
    public readonly ScaledBlue[] Blues = new ScaledBlue[UnscaledAxisMetrics.MaxBlues];
    public int BlueCount;

    public ReadOnlySpan<ScaledWidth> WidthSpan => Widths.AsSpan(0, WidthCount);

    public void Reset(int dim)
    {
        Dim = dim;
        Scale = 0;
        Delta = 0;
        WidthCount = 0;
        WidthMetrics = default;
        BlueCount = 0;
    }
}

/// <summary>Scaled metrics of one style (reused per glyph).</summary>
internal sealed class ScaledStyleMetrics
{
    public AhScale Scale;
    public readonly ScaledAxisMetrics[] Axes = [new(), new()];
}

/// <summary>skrifa's autohinter <c>Scale</c>: scaling parameters, adjusted while scaling metrics.</summary>
internal struct AhScale
{
    /// <summary>Stem width snapping.</summary>
    public const uint HorizontalSnap = 1 << 0;

    /// <summary>Stem height snapping.</summary>
    public const uint VerticalSnap = 1 << 1;

    /// <summary>Stem width/height adjustment.</summary>
    public const uint StemAdjust = 1 << 2;

    /// <summary>Monochrome rendering.</summary>
    public const uint Mono = 1 << 3;

    /// <summary>Disable horizontal hinting.</summary>
    public const uint NoHorizontal = 1 << 4;

    /// <summary>Disable vertical hinting.</summary>
    public const uint NoVertical = 1 << 5;

    /// <summary>Disable advance hinting.</summary>
    public const uint NoAdvance = 1 << 6;

    public int XScale, YScale, XDelta, YDelta;
    public float Size;
    public int UnitsPerEm;
    public uint Flags;

    /// <summary><c>Scale::new</c>: the initial scale and flags for a size, font style, target and script group.</summary>
    public static AhScale Create(float size, int unitsPerEm, bool isItalic, HintingTarget target, ScriptGroup group)
    {
        int scale = HintMath.Div(TrueType.TtOutlines.FloatToIntSaturating(size * 64f), unitsPerEm);
        uint flags = 0;
        bool isMono = target == HintingTarget.Mono;
        bool isLight = target.IsLight || target.HasPreserveLinearMetrics;
        // Snap vertical stems for monochrome and horizontal LCD rendering.
        if (isMono || target.IsLcd)
        {
            flags |= HorizontalSnap;
        }
        // Snap horizontal stems for monochrome and vertical LCD rendering.
        if (isMono || target.IsVerticalLcd)
        {
            flags |= VerticalSnap;
        }
        // Adjust stems to full pixels unless in LCD or light modes.
        if (!(target.IsLcd || isLight))
        {
            flags |= StemAdjust;
        }
        if (isMono)
        {
            flags |= Mono;
        }
        if (group == ScriptGroup.Default)
        {
            // Horizontal hinting is disabled for LCD, light hinting and italic fonts.
            if (target.IsLcd || isLight || isItalic)
            {
                flags |= NoHorizontal;
            }
        }
        else
        {
            // CJK doesn't hint advances.
            flags |= NoAdvance;
        }
        return new AhScale { XScale = scale, YScale = scale, Size = size, UnitsPerEm = unitsPerEm, Flags = flags };
    }
}

internal static class AhMath
{
    public static int PixRound(int a) => (a + 32) & ~63;

    public static int PixFloor(int a) => a & ~63;

    /// <summary>All the autohinter's constants are defined for 2048 units per em.</summary>
    public static int DerivedConstant(int unitsPerEm, int value) => value * unitsPerEm / 2048;

    /// <summary>FreeType's <c>af_sort_and_quantize_widths</c>; returns the new count.</summary>
    public static int SortAndQuantizeWidths(Span<int> table, int threshold)
    {
        if (table.Length <= 1)
        {
            return table.Length;
        }
        table.Sort();
        int curIx = 0;
        int curVal = table[curIx];
        int lastIx = table.Length - 1;
        int ix = 1;
        // Compute and use mean values for clusters not larger than threshold.
        while (ix < table.Length)
        {
            if (table[ix] - curVal > threshold || ix == lastIx)
            {
                int sum = 0;
                if (table[ix] - curVal <= threshold && ix == lastIx)
                {
                    ix++;
                }
                for (int i = curIx; i < ix; i++)
                {
                    sum += table[i];
                    table[i] = 0;
                }
                table[curIx] = sum / ix;
                if (ix < lastIx)
                {
                    curIx = ix + 1;
                    curVal = table[curIx];
                }
            }
            ix++;
        }
        curIx = 1;
        // Compress the array to remove zero values.
        for (int i = 1; i < table.Length; i++)
        {
            if (table[i] != 0)
            {
                table[curIx] = table[i];
                curIx++;
            }
        }
        return curIx;
    }
}
