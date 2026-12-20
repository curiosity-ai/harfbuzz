// Port of the hb-algs.hh arithmetic that hb-raster and hb-vector rely on: hb_min / hb_max /
// hb_clamp (whose NaN behavior differs from Math.Min/Max), hb_clamp_to<int> and the saturating
// float-to-int conversions, and the HB_PI constants of hb.hh.
using System.Runtime.CompilerServices;

namespace HarfBuzz;

internal static class HbFloat
{
    /// <summary><c>HB_PI</c>, a float.</summary>
    public const float Pi = 3.14159265358979323846f;

    /// <summary><c>HB_2_PI</c>: <c>2.f * HB_PI</c>.</summary>
    public const float TwoPi = 2f * Pi;

    /// <summary><c>hb_min</c>: <c>a &lt;= b ? a : b</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Min(float a, float b) => a <= b ? a : b;

    /// <summary><c>hb_max</c>: <c>a &gt;= b ? a : b</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Max(float a, float b) => a >= b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Min(double a, double b) => a <= b ? a : b;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Max(double a, double b) => a >= b ? a : b;

    /// <summary><c>hb_clamp</c>: <c>hb_min (hb_max (x, lo), hi)</c>; NaN gives <paramref name="lo"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Clamp(float x, float lo, float hi) => Min(Max(x, lo), hi);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double Clamp(double x, double lo, double hi) => Min(Max(x, lo), hi);

    /// <summary><c>hb_clamp_to&lt;int32_t&gt; (double)</c>: saturating; NaN gives <see cref="int.MinValue"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ClampToInt(double v) => (int)Clamp(v, int.MinValue, int.MaxValue);

    /// <summary><c>hb_clamp_to&lt;int64_t&gt; (double)</c>.</summary>
    public static long ClampToLong(double v)
    {
        // (double) INT64_MAX rounds up to 2^63, which the cast would overflow; C++ gets INT64_MIN
        // there (x86 cvttsd2si), but no caller reaches that range.
        double c = Clamp(v, long.MinValue, long.MaxValue);
        return c >= 9.2233720368547758e18 ? long.MaxValue : (long)c;
    }

    /// <summary>
    /// HarfBuzz's <c>roundf</c> (hb-algs.hh redefines it as <c>_hb_roundf</c>): <c>floor ((double) x + .5)</c>,
    /// halves rounded up, not away from zero.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float RoundF(float x) => (float)Math.Floor((double)x + .5);

    /// <summary><c>(uint8_t) v</c> of a float known to be in [0, 256).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ToByte(float v) => (byte)(uint)v;

    /// <summary><c>hb_clamp_to&lt;uint8_t&gt; (double)</c>.</summary>
    public static byte ClampToByte(double v) => (byte)Clamp(v, 0, 255);
}
