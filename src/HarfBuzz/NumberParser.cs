// Port of hb-number-parser.hh (hb_number_parser_t) and hb_pow10 (hb-algs.hh).
namespace HarfBuzz;

/// <summary>
/// <c>hb_number_parser_t</c>: an incremental decimal parser (sign, digits, fraction, exponent) that rounds as
/// HarfBuzz does. Feed characters with <see cref="Consume"/>, then <see cref="Commit"/>.
/// </summary>
internal struct HbNumberParser
{
    private const ulong MaxFract = 10000000000000000000UL; // 10^19

    private enum State : byte
    {
        Start,
        Sign,
        IntDigits,
        AfterDotFromInt,
        AfterDotFromStart,
        FracDigits,
        ExpStart,
        ExpSign,
        ExpDigits,
    }

    private State _state, _preExpState;
    private double _value;
    private uint _exp;
    private bool _neg, _expNeg, _expOverflow, _expSpeculationActive;
    private int _pos, _preExpPos;

    // The fraction accumulator.
    private int _fracCount;
    private ulong _fraction;
    private int _drop;
    private bool _sticky;

    public HbNumberParser() => _drop = -1;

    /// <summary>True when <paramref name="c"/> was accepted; false ends the parse (it is not consumed).</summary>
    public bool Consume(char c)
    {
        switch (_state)
        {
            case State.Start:
                if (c is '+' or '-') { _neg = c == '-'; _state = State.Sign; _pos++; return true; }
                if (c is >= '0' and <= '9') { _value = (_value * 10.0) + (c - '0'); _state = State.IntDigits; _pos++; return true; }
                if (c == '.') { _state = State.AfterDotFromStart; _pos++; return true; }
                return false;
            case State.Sign:
                if (c is >= '0' and <= '9') { _value = (_value * 10.0) + (c - '0'); _state = State.IntDigits; _pos++; return true; }
                if (c == '.') { _state = State.AfterDotFromStart; _pos++; return true; }
                return false;
            case State.IntDigits:
                if (c is >= '0' and <= '9') { _value = (_value * 10.0) + (c - '0'); _pos++; return true; }
                if (c == '.') { _state = State.AfterDotFromInt; _pos++; return true; }
                if (c is 'e' or 'E') { EnterExponent(); return true; }
                return false;
            case State.AfterDotFromInt:
                if (c is >= '0' and <= '9') { AddFraction(c - '0'); _state = State.FracDigits; _pos++; return true; }
                if (c is 'e' or 'E') { EnterExponent(); return true; }
                return false;
            case State.AfterDotFromStart:
                if (c is >= '0' and <= '9') { AddFraction(c - '0'); _state = State.FracDigits; _pos++; return true; }
                return false;
            case State.FracDigits:
                if (c is >= '0' and <= '9') { AddFraction(c - '0'); _pos++; return true; }
                if (c is 'e' or 'E') { EnterExponent(); return true; }
                return false;
            case State.ExpStart:
                if (c is '+' or '-') { _expNeg = c == '-'; _state = State.ExpSign; _pos++; return true; }
                if (c is >= '0' and <= '9') { _exp = (uint)(c - '0'); _state = State.ExpDigits; _pos++; return true; }
                RollbackExponent();
                return false;
            case State.ExpSign:
                if (c is >= '0' and <= '9') { _exp = (uint)(c - '0'); _state = State.ExpDigits; _pos++; return true; }
                RollbackExponent();
                return false;
            case State.ExpDigits:
                if (c is >= '0' and <= '9')
                {
                    const uint MaxExp = 0x7FF; // 2^11-1
                    if ((_exp * 10) + (uint)(c - '0') <= MaxExp)
                    {
                        _exp = (_exp * 10) + (uint)(c - '0');
                    }
                    else
                    {
                        _expOverflow = true;
                    }
                    _pos++;
                    return true;
                }
                return false;
        }
        return false;
    }

    /// <summary>Signals the end of input (a dangling exponent rolls back): the accepted length, or 0 for no number.</summary>
    public int Commit()
    {
        if (_state is State.ExpStart or State.ExpSign)
        {
            RollbackExponent();
        }
        return _state is State.Sign or State.AfterDotFromStart ? 0 : _pos;
    }

    /// <summary>The value; valid after <see cref="Commit"/> returned nonzero.</summary>
    public readonly double Value
    {
        get
        {
            double v = _value;
            if (_fracCount != 0)
            {
                v += FractionValue();
            }
            if (_neg)
            {
                v *= -1.0;
            }
            // Zero mantissa: any exponent gives zero (and -0.0 stays).
            if (v == 0)
            {
                return v;
            }
            if (_expOverflow)
            {
                return _expNeg ? (_neg ? -0.0 : 0.0) : (_neg ? double.NegativeInfinity : double.PositiveInfinity);
            }
            if (_exp != 0)
            {
                uint e = _exp;
                if (_expNeg)
                {
                    // 10^308 is the largest finite power of ten, so two reductions of 308 suffice.
                    if (e > 308)
                    {
                        v /= 1e308;
                        e -= 308;
                        if (e > 308)
                        {
                            v /= 1e308;
                            e -= 308;
                        }
                    }
                    v /= Pow10(e);
                }
                else
                {
                    v *= Pow10(e);
                }
            }
            return v;
        }
    }

    private void AddFraction(int digit)
    {
        if (_fraction <= MaxFract / 10)
        {
            _fraction = (_fraction * 10) + (ulong)digit;
            ++_fracCount;
        }
        else if (_drop < 0)
        {
            _drop = digit;
        }
        else if (digit != 0)
        {
            _sticky = true;
        }
    }

    private readonly double FractionValue()
    {
        // (double) fraction rounds to nearest; division by an exact power of ten rounds once more.
        double result = _fraction;
        if (_drop > 5 || (_drop == 5 && (_sticky || (_fraction & 1) != 0)))
        {
            result += 1;
        }
        return result / Pow10((uint)_fracCount);
    }

    private void EnterExponent()
    {
        _preExpState = _state;
        _preExpPos = _pos;
        _expSpeculationActive = true;
        _state = State.ExpStart;
        _pos++;
    }

    private void RollbackExponent()
    {
        if (!_expSpeculationActive)
        {
            return;
        }
        _state = _preExpState;
        _pos = _preExpPos;
        _exp = 0;
        _expNeg = false;
        _expOverflow = false;
        _expSpeculationActive = false;
    }

    private static ReadOnlySpan<double> SmallPowers => [1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15];

    private static ReadOnlySpan<double> LargePowers =>
        [1e0, 1e16, 1e32, 1e48, 1e64, 1e80, 1e96, 1e112, 1e128, 1e144, 1e160, 1e176, 1e192, 1e208, 1e224, 1e240, 1e256, 1e272, 1e288, 1e304];

    /// <summary><c>hb_pow10</c>: 0..308; anything larger is infinity.</summary>
    public static double Pow10(uint n)
    {
        if (n > 308)
        {
            return double.PositiveInfinity;
        }
        if (n < 16)
        {
            return SmallPowers[(int)n];
        }
        return LargePowers[(int)(n >> 4)] * SmallPowers[(int)(n & 15)];
    }

    /// <summary>
    /// <c>hb_parse_double</c> (hb-number.cc, <c>whole_buffer</c> false): skips spaces, then reads the longest number at
    /// <paramref name="p"/>, which moves past it; false when there is none.
    /// </summary>
    public static bool ParseDouble(ReadOnlySpan<char> s, ref int p, out double value)
    {
        value = 0;
        int q = p;
        while (q < s.Length && s[q] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
        {
            q++;
        }
        int start = q;
        var parser = new HbNumberParser();
        while (q < s.Length && parser.Consume(s[q]))
        {
            q++;
        }
        int length = parser.Commit();
        if (length == 0)
        {
            return false;
        }
        value = parser.Value;
        p = start + length;
        return true;
    }

    /// <summary>
    /// <c>dict_opset_t::parse_bcd</c>: the CFF real number at <paramref name="p"/> (after the 30 operator), moving
    /// <paramref name="p"/> past the bytes read; false (an error) when it is malformed or unterminated.
    /// </summary>
    public static bool ParseCffBcd(ReadOnlySpan<byte> d, ref int p, out double value)
    {
        const string Chars = "0123456789.EE?-?";
        const int MaxBcdChars = 32;
        value = 0;
        var parser = new HbNumberParser();
        byte b = 0;
        for (int i = 0, count = 0; count < MaxBcdChars; ++i, ++count)
        {
            int nibble;
            if ((i & 1) == 0)
            {
                if (p >= d.Length)
                {
                    break;
                }
                b = d[p++];
                nibble = b >> 4;
            }
            else
            {
                nibble = b & 0x0F;
            }
            if (nibble == 13)
            {
                break;
            }
            if (nibble == 15)
            {
                int length = parser.Commit();
                if (length == 0 || length != count)
                {
                    break;
                }
                value = parser.Value;
                return true;
            }
            if (!parser.Consume(Chars[nibble]))
            {
                break;
            }
            if (nibble == 12)
            {
                ++count;
                if (count == MaxBcdChars || !parser.Consume('-'))
                {
                    break;
                }
            }
        }
        return false;
    }
}
