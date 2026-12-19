// Port of skrifa 0.40 outline/glyf/hint/math.rs and the fixed-point operators of font-types 0.11
// (Fixed / F26Dot6 multiplication, division and mul_div, which follow FreeType's FT_MulFix,
// FT_DivFix and FT_MulDiv).
using System.Runtime.CompilerServices;

namespace HarfBuzz.Raster.Hinting;

/// <summary>Fixed-point arithmetic shared by the hinters, bit-exact with skrifa (and FreeType).</summary>
internal static class HintMath
{
    /// <summary>26.6 floor.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Floor(int x) => x & ~63;

    /// <summary>26.6 round (half up).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Round(int x) => Floor(x + 32);

    /// <summary>26.6 ceiling.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Ceil(int x) => Floor(x + 63);

    public static int RoundPad(int x, int n) => (x + n / 2) & ~(n - 1);

    /// <summary><c>Fixed * Fixed</c>: (a·b + 0x8000 − (a·b &lt; 0)) &gt;&gt; 16.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Mul(int a, int b)
    {
        long ab = (long)a * b;
        return (int)((ab + 0x8000 - (ab < 0 ? 1 : 0)) >> 16);
    }

    /// <summary><c>Fixed / Fixed</c> with rounding; 0x7FFFFFFF (signed) for a zero divisor.</summary>
    public static int Div(int a, int b)
    {
        bool negative = (a < 0) ^ (b < 0);
        ulong au = (ulong)(uint)Math.Abs((long)a);
        ulong bu = (ulong)(uint)Math.Abs((long)b);
        uint q = bu == 0 ? 0x7FFFFFFFu : (uint)(((au << 16) + (bu >> 1)) / bu);
        return negative ? unchecked(-(int)q) : (int)q;
    }

    /// <summary><c>a * b / c</c> with rounding (font-types' <c>mul_div</c>).</summary>
    public static int MulDiv(int a, int b, int c)
    {
        int sign = 1;
        ulong su = (ulong)(long)a, au = (ulong)(long)b, bu = (ulong)(long)c;
        if (a < 0)
        {
            su = unchecked(0UL - su);
            sign = -1;
        }
        if (b < 0)
        {
            au = unchecked(0UL - au);
            sign = -sign;
        }
        if (c < 0)
        {
            bu = unchecked(0UL - bu);
            sign = -sign;
        }
        ulong result = bu > 0 ? unchecked(su * au + (bu >> 1)) / bu : 0x7FFFFFFFUL;
        return sign < 0 ? unchecked(-(int)result) : unchecked((int)result);
    }

    public static int MulDivNoRound(int a, int b, int c)
    {
        int s = 1;
        if (a < 0)
        {
            a = unchecked(-a);
            s = -1;
        }
        if (b < 0)
        {
            b = unchecked(-b);
            s = -s;
        }
        if (c < 0)
        {
            c = unchecked(-c);
            s = -s;
        }
        long d = c > 0 ? (long)a * b / c : 0x7FFFFFFF;
        return s < 0 ? unchecked(-(int)d) : unchecked((int)d);
    }

    public static int Mul14(int a, int b)
    {
        long v = (long)a * b;
        v += 0x2000 + (v >> 63);
        return (int)(v >> 14);
    }

    public static int Dot14(int ax, int ay, int bx, int by)
    {
        long v1 = (long)ax * bx;
        long v2 = (long)ay * by;
        v1 += v2;
        v1 += 0x2000 + (v1 >> 63);
        return (int)(v1 >> 14);
    }

    /// <summary>Normalizes a vector to a 2.14 unit vector (FreeType's <c>FT_Vector_NormLen</c> as ported by skrifa).</summary>
    public static (int X, int Y) Normalize14(int x, int y)
    {
        unchecked
        {
            int sx = 1, sy = 1;
            uint ux = (uint)x, uy = (uint)y;
            if (x < 0)
            {
                ux = 0u - ux;
                sx = -sx;
            }
            if (y < 0)
            {
                uy = 0u - uy;
                sy = -sy;
            }
            int rx = 0, ry = 0;
            if (ux == 0)
            {
                rx = x / 4;
                if (uy > 0)
                {
                    ry = sy * 0x10000 / 4;
                }
                return (rx, ry);
            }
            if (uy == 0)
            {
                ry = y / 4;
                if (ux > 0)
                {
                    rx = sx * 0x10000 / 4;
                }
                return (rx, ry);
            }
            uint len = ux > uy ? ux + (uy >> 1) : uy + (ux >> 1);
            int shift = System.Numerics.BitOperations.LeadingZeroCount(len);
            shift -= 15 + (len >= (0xAAAAAAAAu >> shift) ? 1 : 0);
            if (shift > 0)
            {
                ux <<= shift;
                uy <<= shift;
                len = ux > uy ? ux + (uy >> 1) : uy + (ux >> 1);
            }
            else
            {
                int s = -shift;
                ux >>= s;
                uy >>= s;
                len >>= s;
            }
            int b = 0x10000 - (int)len;
            int xi = (int)ux, yi = (int)uy;
            uint u, v;
            int z;
            while (true)
            {
                u = (uint)(xi + ((xi * b) >> 16));
                v = (uint)(yi + ((yi * b) >> 16));
                z = -(int)(u * u + v * v) / 0x200;
                z = z * ((0x10000 + b) >> 8) / 0x10000;
                b += z;
                if (z <= 0)
                {
                    break;
                }
            }
            return ((int)u * sx / 4, (int)v * sy / 4);
        }
    }

    /// <summary>16.16 → 26.6 (<c>Fixed::to_f26dot6</c>).</summary>
    public static int FixedToF26Dot6(int x) => unchecked(x + 0x200) >> 10;

    /// <summary>16.16 → integer, rounding (<c>Fixed::to_i32</c>).</summary>
    public static int FixedToInt(int x) => unchecked(x + 0x8000) >> 16;

    /// <summary>26.6 → integer, rounding (<c>F26Dot6::to_i32</c>).</summary>
    public static int F26Dot6ToInt(int x) => unchecked(x + 32) >> 6;

    /// <summary>Fixed-point round to an integer multiple of <c>1 &lt;&lt; fractBits</c> (font-types' <c>round</c>).</summary>
    public static int RoundF26Dot6(int x) => unchecked(x + 32) & ~63;

    public static int RoundFixed(int x) => unchecked(x + 0x8000) & ~0xFFFF;

    public static int FloorFixed(int x) => x & ~0xFFFF;
}
