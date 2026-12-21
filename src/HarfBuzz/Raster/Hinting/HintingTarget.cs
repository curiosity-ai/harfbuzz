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

    public bool IsGrayscaleCleartype => IsSmooth && Mode is SmoothMode.Normal or SmoothMode.Light;

    public bool IsLight => IsSmooth && Mode == SmoothMode.Light;

    public bool IsLcd => IsSmooth && Mode == SmoothMode.Lcd;

    public bool IsVerticalLcd => IsSmooth && Mode == SmoothMode.VerticalLcd;

    public bool HasSymmetricRendering => IsSmooth && SymmetricRendering;

    public bool HasPreserveLinearMetrics => IsSmooth && PreserveLinearMetrics;
}
