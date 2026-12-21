// Port of hb-number.cc's integer parsing (hb_parse_int / hb_parse_uint, whole-buffer form).
namespace HarfBuzz;

internal static class HbNumber
{
    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    private static int DigitValue(char c, int b)
    {
        int d = c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'z' => c - 'a' + 10,
            >= 'A' and <= 'Z' => c - 'A' + 10,
            _ => -1,
        };
        return d < b ? d : -1;
    }

    /// <summary><c>_parse_number</c> over all of <paramref name="s"/>: the magnitude and sign.</summary>
    private static bool Parse(ReadOnlySpan<char> s, int b, out ulong v, out bool neg)
    {
        v = 0;
        neg = false;
        int p = 0;
        while (p < s.Length && IsSpace(s[p]))
        {
            p++;
        }
        if (p < s.Length && s[p] is '+' or '-')
        {
            neg = s[p] == '-';
            p++;
        }
        if (b == 16 && p + 2 < s.Length && s[p] == '0' && s[p + 1] is 'x' or 'X' && DigitValue(s[p + 2], 16) >= 0)
        {
            p += 2;
        }
        ulong cutoff = ulong.MaxValue / (uint)b, cutlim = ulong.MaxValue % (uint)b;
        bool any = false, overflow = false;
        for (; p < s.Length; p++)
        {
            int d = DigitValue(s[p], b);
            if (d < 0)
            {
                break;
            }
            any = true;
            if (v > cutoff || (v == cutoff && (ulong)d > cutlim))
            {
                overflow = true;
            }
            else
            {
                v = (v * (uint)b) + (ulong)d;
            }
        }
        return any && !overflow && p == s.Length;
    }

    /// <summary><c>hb_parse_uint (…, whole_buffer = true, base)</c>; "-1" wraps to <see cref="uint.MaxValue"/>.</summary>
    public static bool TryParseUInt(ReadOnlySpan<char> s, int b, out uint value)
    {
        value = 0;
        if (!Parse(s, b, out ulong v, out bool neg) || v > uint.MaxValue)
        {
            return false;
        }
        value = neg ? 0u - (uint)v : (uint)v;
        return true;
    }

    /// <summary><c>hb_parse_int (…, whole_buffer = true)</c>.</summary>
    public static bool TryParseInt(ReadOnlySpan<char> s, out int value)
    {
        value = 0;
        if (!Parse(s, 10, out ulong v, out bool neg) || v > (neg ? (ulong)int.MaxValue + 1 : int.MaxValue))
        {
            return false;
        }
        value = (int)(neg ? -(long)v : (long)v);
        return true;
    }
}
