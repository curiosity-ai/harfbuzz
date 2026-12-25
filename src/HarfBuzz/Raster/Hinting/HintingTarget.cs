// Port of skrifa 0.40 outline/hint.rs (Target, SmoothMode).
namespace HarfBuzz.Raster.Hinting;

/// <summary>The rendering mode hinting is done for (skrifa's <c>SmoothMode</c>).</summary>
internal enum SmoothMode : byte
{
    Normal,
    Light,
    Lcd,
    VerticalLcd,
}

/// <summary>What <see cref="GlyphHinter"/> hints for.</summary>
public enum HintingMode : byte
{
    /// <summary>Smooth rendering as swash asks for it: horizontal LCD with linear metrics. The default.</summary>
    Subpixel,

    /// <summary>
    /// FreeType's <c>FT_LOAD_TARGET_LIGHT</c>: vertical hinting only, with the automatic hinter for TrueType outlines even
    /// when the font has instructions. CFF outlines are hinted as in every other mode.
    /// </summary>
    Light,

    /// <summary>
    /// FreeType's <c>FT_LOAD_TARGET_MONO</c>: strong hinting in both directions for one bit per pixel. CFF outlines are
    /// hinted as in every other mode.
    /// </summary>
    Mono,
}

/// <summary>
/// skrifa's <c>Target</c>: monochrome (strong) hinting, or smooth hinting in one of the
/// <see cref="SmoothMode"/>s. swash (and so GPUI) uses <see cref="Swash"/>: smooth, horizontal LCD,
/// symmetric rendering, linear metrics preserved.
/// </summary>
internal readonly record struct HintingTarget(bool IsSmooth, SmoothMode Mode, bool SymmetricRendering, bool PreserveLinearMetrics)
{
    public static HintingTarget Mono => new(false, SmoothMode.Normal, false, false);

    /// <summary><c>HintingMode::Smooth { lcd_subpixel: Some(LcdLayout::Horizontal), preserve_linear_metrics: true }</c>.</summary>
    public static HintingTarget Swash => new(true, SmoothMode.Lcd, true, true);

    public static HintingTarget Light => new(true, SmoothMode.Light, false, false);

    public static HintingTarget For(HintingMode mode) => mode switch { HintingMode.Light => Light, HintingMode.Mono => Mono, _ => Swash };

    public bool IsGrayscaleCleartype => IsSmooth && Mode is SmoothMode.Normal or SmoothMode.Light;

    public bool IsLight => IsSmooth && Mode == SmoothMode.Light;

    public bool IsLcd => IsSmooth && Mode == SmoothMode.Lcd;

    public bool IsVerticalLcd => IsSmooth && Mode == SmoothMode.VerticalLcd;

    public bool HasSymmetricRendering => IsSmooth && SymmetricRendering;

    public bool HasPreserveLinearMetrics => IsSmooth && PreserveLinearMetrics;
}
