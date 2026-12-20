// Port of hb-vector-buf.hh (hb_vector_buf_t): the byte buffer hb-vector writes SVG and PDF into,
// with the document-size cap (HB_VECTOR_MAX_DOCUMENT_SIZE) and number formatting identical to
// HarfBuzz's (fixed point with trailing zeros dropped, values that round to zero written as 0).
using System.Globalization;

namespace HarfBuzz.Vector;

/// <summary><c>hb_vector_buf_t</c>.</summary>
internal class VectorBuffer
{
    /// <summary><c>HB_VECTOR_MAX_DOCUMENT_SIZE</c>.</summary>
    public const uint MaxDocumentSize = 40u << 20;

    private static ReadOnlySpan<byte> Hex => "0123456789ABCDEF"u8;

    private static ReadOnlySpan<byte> Base64 => "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"u8;

    private byte[] _data;

    public VectorBuffer(int capacity = 0) => _data = capacity > 0 ? new byte[capacity] : [];

    public uint Precision = 2;

    /// <summary>Sticky: the document would exceed the cap.</summary>
    public bool Overflowed;

    /// <summary>Bytes held by the buffers this one will be appended to.</summary>
    public uint Base;

    public int Length { get; private set; }

    public bool InError => Overflowed;

    public ReadOnlySpan<byte> Span => _data.AsSpan(0, Length);

    public Span<byte> WritableSpan => _data.AsSpan(0, Length);

    public void Clear()
    {
        Overflowed = false;
        Length = 0;
    }

    /// <summary><c>shrink</c>.</summary>
    public void Shrink(int length)
    {
        if (length < Length)
        {
            Length = length;
        }
    }

    public void Reserve(int capacity)
    {
        if (capacity > _data.Length)
        {
            Array.Resize(ref _data, capacity);
        }
    }

    /// <summary><c>resize</c>: new bytes are zero.</summary>
    public void Resize(int length)
    {
        Grow(length);
        if (length > Length)
        {
            _data.AsSpan(Length, length - Length).Clear();
        }
        Length = length;
    }

    public uint ScalePrecision => Precision < 7 ? 7 : Precision;

    private void Grow(int length)
    {
        if (length > _data.Length)
        {
            long a = _data.Length;
            while (a < length)
            {
                a += (a >> 1) + 8;
            }
            Array.Resize(ref _data, (int)Math.Min(a, int.MaxValue));
        }
    }

    /// <summary>Swaps contents with <paramref name="other"/> (<c>hb_swap</c> of the storage).</summary>
    public void SwapStorage(VectorBuffer other)
    {
        (_data, other._data) = (other._data, _data);
        (int l, int ol) = (Length, other.Length);
        Length = ol;
        other.Length = l;
    }

    public bool WouldOverflow(uint add)
    {
        if (InError)
        {
            return true;
        }
        ulong newLen = (ulong)(uint)Length + add + Base;
        if (newLen > MaxDocumentSize)
        {
            Overflowed = true;
            return true;
        }
        return false;
    }

    public bool Append(ReadOnlySpan<byte> s)
    {
        if (WouldOverflow((uint)s.Length))
        {
            return false;
        }
        Grow(Length + s.Length);
        s.CopyTo(_data.AsSpan(Length));
        Length += s.Length;
        return true;
    }

    public bool Append(VectorBuffer other) => Append(other.Span);

    public bool AppendC(byte c)
    {
        if (WouldOverflow(1))
        {
            return false;
        }
        Grow(Length + 1);
        _data[Length++] = c;
        return true;
    }

    public bool AppendC(char c) => AppendC((byte)c);

    public bool AppendUnsigned(uint v)
    {
        Span<byte> tmp = stackalloc byte[16];
        v.TryFormat(tmp, out int n, default, CultureInfo.InvariantCulture);
        return Append(tmp[..n]);
    }

    public bool AppendHexByte(uint v)
    {
        Span<byte> tmp = [Hex[(int)((v >> 4) & 15)], Hex[(int)(v & 15)]];
        return Append(tmp);
    }

    public void AppendNum(float v) => AppendNum(v, Precision);

    /// <summary><c>append_num</c>: <paramref name="v"/> to <paramref name="p"/> decimals, trailing zeros dropped.</summary>
    public void AppendNum(float v, uint p)
    {
        if (p > 12)
        {
            p = 12;
        }
        float roundedZeroThreshold = 0.5f;
        for (uint i = 0; i < p; i++)
        {
            roundedZeroThreshold *= 0.1f;
        }
        if (MathF.Abs(v) < roundedZeroThreshold)
        {
            v = 0f;
        }
        if (!float.IsFinite(v))
        {
            AppendC('0');
            return;
        }
        double scaled = (double)v * Pow10(p);
        if (Math.Abs(scaled) < 9.0e18)
        {
            double fl = Math.Floor(scaled);
            double diff = scaled - fl;
            long n = (long)fl;
            if (diff > 0.5 || (diff == 0.5 && (n & 1) != 0))
            {
                n++;
            }
            ulong u = (ulong)(n < 0 ? -n : n);
            uint frac = p;
            while (frac != 0 && u % 10 == 0)
            {
                u /= 10;
                frac--;
            }
            Span<byte> tmp = stackalloc byte[24];
            int s = tmp.Length;
            uint d = 0;
            do
            {
                tmp[--s] = (byte)('0' + (int)(u % 10));
                u /= 10;
                if (++d == frac)
                {
                    tmp[--s] = (byte)'.';
                }
            }
            while (u != 0 || d < frac + 1);
            if (v < 0f)
            {
                tmp[--s] = (byte)'-';
            }
            Append(tmp[s..]);
            return;
        }
        // snprintf ("%.pf"), trailing zeros and point dropped.
        string str = ((double)v).ToString("F" + p.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        int dot = str.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            int end = str.Length - 1;
            while (end > dot && str[end] == '0')
            {
                end--;
            }
            if (end == dot)
            {
                end--;
            }
            str = str[..(end + 1)];
        }
        Span<byte> bytes = stackalloc byte[str.Length];
        for (int i = 0; i < str.Length; i++)
        {
            bytes[i] = (byte)str[i];
        }
        Append(bytes);
    }

    private static double Pow10(uint n) => n switch
    {
        0 => 1e0,
        1 => 1e1,
        2 => 1e2,
        3 => 1e3,
        4 => 1e4,
        5 => 1e5,
        6 => 1e6,
        7 => 1e7,
        8 => 1e8,
        9 => 1e9,
        10 => 1e10,
        11 => 1e11,
        _ => 1e12,
    };

    /// <summary><c>append_svg_color</c>: <c>#RGB</c> or <c>#RRGGBB</c>, and a fill-opacity attribute when asked.</summary>
    public void AppendSvgColor(Color color, bool withAlpha)
    {
        uint r = color.Red, g = color.Green, b = color.Blue, a = color.Alpha;
        AppendC('#');
        if ((r >> 4) == (r & 0xF) && (g >> 4) == (g & 0xF) && (b >> 4) == (b & 0xF))
        {
            AppendC(Hex[(int)(r & 0xF)]);
            AppendC(Hex[(int)(g & 0xF)]);
            AppendC(Hex[(int)(b & 0xF)]);
        }
        else
        {
            AppendHexByte(r);
            AppendHexByte(g);
            AppendHexByte(b);
        }
        if (withAlpha && a != 255)
        {
            Append("\" fill-opacity=\""u8);
            AppendNum(a / 255f, 4);
        }
    }

    public bool AppendBase64(ReadOnlySpan<byte> data)
    {
        uint len = (uint)data.Length;
        ulong outLen = ((ulong)(len / 3) + (len % 3 != 0 ? 1u : 0u)) * 4;
        if (outLen > uint.MaxValue || WouldOverflow((uint)outLen))
        {
            return false;
        }
        Grow(Length + (int)outLen);
        Span<byte> dst = _data.AsSpan(Length, (int)outLen);
        int di = 0;
        int i = 0;
        while (i + 2 < data.Length)
        {
            uint v = ((uint)data[i] << 16) | ((uint)data[i + 1] << 8) | data[i + 2];
            dst[di++] = Base64[(int)((v >> 18) & 63)];
            dst[di++] = Base64[(int)((v >> 12) & 63)];
            dst[di++] = Base64[(int)((v >> 6) & 63)];
            dst[di++] = Base64[(int)(v & 63)];
            i += 3;
        }
        if (i < data.Length)
        {
            uint v = (uint)data[i] << 16;
            if (i + 1 < data.Length)
            {
                v |= (uint)data[i + 1] << 8;
            }
            dst[di++] = Base64[(int)((v >> 18) & 63)];
            dst[di++] = Base64[(int)((v >> 12) & 63)];
            dst[di++] = i + 1 < data.Length ? Base64[(int)((v >> 6) & 63)] : (byte)'=';
            dst[di++] = (byte)'=';
        }
        Length += (int)outLen;
        return true;
    }

    public byte[] ToArray() => Span.ToArray();
}
