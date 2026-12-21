// Port of the parts of read-fonts 0.37 tables/postscript (index.rs, dict.rs, fd_select.rs) and
// tables/cff.rs that skrifa's CFF scaler uses: INDEX access, DICT tokens and entries (with FreeType's
// fixed-point number parsing) and FDSelect.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.Cff;

internal sealed class CffException : Exception;

/// <summary>A CFF INDEX (format 1, 16-bit count) over the table data.</summary>
internal readonly struct CffIndex
{
    public static readonly CffException Error = new();

    private readonly int _start;      // offset of the INDEX in the table
    private readonly int _end;        // end of the table data the INDEX was read from
    public readonly int Count;
    private readonly int _offSize;
    private readonly int _headerSize; // 3 (CFF: 16-bit count) or 5 (CFF2: 32-bit count)
    public readonly bool IsEmpty;

    private CffIndex(int start, int end, int count, int offSize, bool isEmpty, int headerSize = 3)
    {
        _start = start;
        _end = end;
        Count = count;
        _offSize = offSize;
        IsEmpty = isEmpty;
        _headerSize = headerSize;
    }

    /// <summary>read-fonts' <c>Index2::read</c> (CFF2): a 32-bit count, the offset size and the offsets must fit.</summary>
    public static CffIndex Read2(ReadOnlySpan<byte> table, int start)
    {
        if (start < 0 || start + 5 > table.Length)
        {
            throw Error;
        }
        uint count = U32(table, start);
        int offSize = table[start + 4];
        long offsetsEnd = start + 5 + ((long)count + 1) * offSize;
        if (offsetsEnd > table.Length || count > int.MaxValue - 1)
        {
            throw Error;
        }
        return new CffIndex(start, table.Length, (int)count, offSize, false, 5);
    }

    /// <summary>read-fonts' <c>Index::new</c> for CFF2: four zero bytes at the end of the data are an empty INDEX.</summary>
    public static CffIndex New2(ReadOnlySpan<byte> table, int start)
    {
        if (start >= 0 && start <= table.Length && table.Length - start == 4 && U32(table, start) == 0)
        {
            return new CffIndex(start, table.Length, 0, 0, true, 5);
        }
        return Read2(table, start);
    }

    /// <summary>read-fonts' <c>Index1::read</c>: needs the count and offset size, and the offsets to fit.</summary>
    public static CffIndex Read(ReadOnlySpan<byte> table, int start)
    {
        if (start < 0 || start + 3 > table.Length)
        {
            throw Error;
        }
        int count = U16(table, start);
        int offSize = table[start + 2];
        long offsetsEnd = start + 3 + (long)(count + 1) * offSize;
        if (offsetsEnd > table.Length)
        {
            throw Error;
        }
        return new CffIndex(start, table.Length, count, offSize, false);
    }

    /// <summary>read-fonts' <c>Index::new</c> (CFF): two zero bytes at the end of the data are an empty INDEX.</summary>
    public static CffIndex New(ReadOnlySpan<byte> table, int start)
    {
        if (start >= 0 && start <= table.Length && table.Length - start == 2 && U16(table, start) == 0)
        {
            return new CffIndex(start, table.Length, 0, 0, true);
        }
        return Read(table, start);
    }

    public static CffIndex Empty => new(0, 0, 0, 0, true);

    private int DataStart => _start + _headerSize + (Count + 1) * _offSize;

    /// <summary>The INDEX's size in bytes (2 for an empty one).</summary>
    public int SizeInBytes(ReadOnlySpan<byte> table) => Count == 0 ? 2 : 3 + (Count + 1) * _offSize + GetOffset(table, Count);

    public int GetOffset(ReadOnlySpan<byte> table, int index)
    {
        if (IsEmpty || index > Count || index < 0)
        {
            throw Error;
        }
        int at = _start + _headerSize + index * _offSize;
        int value = _offSize switch
        {
            1 => at + 1 <= table.Length ? table[at] : throw Error,
            2 => at + 2 <= table.Length ? U16(table, at) : throw Error,
            3 => at + 3 <= table.Length ? table[at] << 16 | table[at + 1] << 8 | table[at + 2] : throw Error,
            4 => at + 4 <= table.Length ? (int)Math.Min(U32(table, at), int.MaxValue) : throw Error,
            _ => throw Error,
        };
        if (value == 0)
        {
            throw Error;
        }
        return value - 1;
    }

    /// <summary>The range (start, length) of object <paramref name="index"/> in the table.</summary>
    public (int Start, int Length) Get(ReadOnlySpan<byte> table, int index)
    {
        int a = GetOffset(table, index), b = GetOffset(table, index + 1);
        int dataStart = DataStart;
        if (b < a || (long)dataStart + b > _end)
        {
            throw Error;
        }
        return (dataStart + a, b - a);
    }

    public int SubrBias => Count < 1240 ? 107 : Count < 33900 ? 1131 : 32768;
}

/// <summary>Values read from a CFF DICT (only the operators skrifa's scaler consults).</summary>
internal struct CffDictValues
{
    public int CharstringsOffset;
    public int FdArrayOffset;
    public int FdSelectOffset;
    public bool HasPrivate;
    public int PrivateStart, PrivateEnd;
    public bool HasFontMatrix;
    public FixedMatrix FontMatrix;
    public int FontMatrixUpem;
    public bool HasSubrs;
    public int SubrsOffset;
    public CffHintParams Hints;
    public bool HasCharset;
    public int CharsetOffset;
    public bool HasRos;
    public int StoreIndex;
    public bool HasVarStore;
    public int VarStoreOffset;
}

internal struct FixedMatrix
{
    public int Xx, Yx, Xy, Yy, Dx, Dy;

    public readonly bool IsIdentity => Xx == 0x10000 && Yx == 0 && Xy == 0 && Yy == 0x10000 && Dx == 0 && Dy == 0;
}

/// <summary>Blue zones and related private DICT values (skrifa's <c>HintParams</c>).</summary>
internal struct CffHintParams
{
    public const int MaxBlueValues = 7;
    public int[] Blues;        // pairs (bottom, top), 16.16
    public int BlueCount;
    public int[] FamilyBlues;
    public int FamilyBlueCount;
    public int[] OtherBlues;
    public int OtherBlueCount;
    public int[] FamilyOtherBlues;
    public int FamilyOtherBlueCount;
    public int BlueScale;
    public int BlueShift;
    public int BlueFuzz;
    public int LanguageGroup;

    public static CffHintParams Default() => new()
    {
        Blues = new int[MaxBlueValues * 2],
        FamilyBlues = new int[MaxBlueValues * 2],
        OtherBlues = new int[MaxBlueValues * 2],
        FamilyOtherBlues = new int[MaxBlueValues * 2],
        BlueScale = TtOutlinesFixed.FromF64(0.039625),
        BlueShift = 7 << 16,
        BlueFuzz = 1 << 16,
        LanguageGroup = 0,
    };
}

internal static class TtOutlinesFixed
{
    /// <summary><c>Fixed::from_f64</c>.</summary>
    public static int FromF64(double x)
    {
        double frac = (double.IsNegative(x) ? 0.0 : 1.0) - 0.5;
        return (int)(x * 65536 + frac);
    }
}

/// <summary>read-fonts' DICT parser: a token loop over an operand stack like the charstring one.</summary>
internal ref struct CffDictParser
{
    private const int MaxStack = 513;
    private const int BcdNumberLimit = 0xCCCCCCC;
    private const int BcdIntegerLimit = 0x7FFF;
    private const int BcdOverflow = 0x7FFFFFFF;
    private static ReadOnlySpan<int> PowerTens => [1, 10, 100, 1000, 10000, 100000, 1000000, 10000000, 100000000, 1000000000];

    private struct Bcd
    {
        public bool HasError;
        public int Error;
        public int Number, Sign, Exponent, ExponentAdd, IntegerLen, FractionLen;
    }

    /// <summary>Parses a DICT into <paramref name="values"/>; throws on malformed data like read-fonts' entries iterator.</summary>
    public static void Parse(ReadOnlySpan<byte> dict, ref CffDictValues values) => Parse(dict, ref values, null);

    /// <summary>
    /// Parses a DICT, applying <c>blend</c> and <c>vsindex</c> with <paramref name="blend"/> (a CFF2 Private DICT with
    /// a variation store); without a blend state those operators fail.
    /// </summary>
    public static void Parse(ReadOnlySpan<byte> dict, ref CffDictValues values, CffBlendState? blend)
    {
        Span<int> stack = stackalloc int[MaxStack];
        Span<bool> isFixed = stackalloc bool[MaxStack];
        stack.Clear();
        isFixed.Clear();
        int top = 0;
        int p = 0;
        int cursorPos = 0;
        bool haveBcd = false;
        Bcd lastBcd = default;
        while (p < dict.Length)
        {
            byte b0 = dict[p++];
            int op;
            if (b0 == 12)
            {
                if (p >= dict.Length)
                {
                    throw CffIndex.Error;
                }
                op = 1200 + dict[p++];
            }
            else if (b0 is 28 or 29 or (>= 32 and <= 254))
            {
                int value = ParseInt(dict, ref p, b0);
                Push(stack, isFixed, ref top, value, false);
                haveBcd = false;
                continue;
            }
            else if (b0 == 30)
            {
                lastBcd = ParseBcd(dict, ref p);
                haveBcd = true;
                Push(stack, isFixed, ref top, BcdValue(lastBcd, false), true);
                continue;
            }
            else
            {
                op = b0;
            }
            if (!IsKnownOperator(op))
            {
                throw CffIndex.Error;
            }
            if (op is 23 or 22)
            {
                // Blend / VariationStoreIndex need a blend state (CFF2 only).
                if (blend is null)
                {
                    throw CffIndex.Error;
                }
                if (op == 22)
                {
                    blend.SetStoreIndex((ushort)GetI32(stack, isFixed, 0));
                }
                else
                {
                    blend.ApplyBlend(stack, isFixed, ref top);
                    continue;
                }
            }
            if (op == 1209 && haveBcd)
            {
                // BlueScale: FreeType reparses a real number scaled by 1000.
                haveBcd = false;
                Pop(ref top);
                Push(stack, isFixed, ref top, BcdValue(lastBcd, true), true);
            }
            if (op == 1207)
            {
                // FontMatrix: reparse the operands with dynamic scaling.
                top = 0;
                haveBcd = false;
                int q = cursorPos;
                if (ParseFontMatrix(dict, ref q, out FixedMatrix matrix, out int upem))
                {
                    values.HasFontMatrix = true;
                    values.FontMatrix = matrix;
                    values.FontMatrixUpem = upem;
                }
                // The saved cursor position is only updated after other entries.
                continue;
            }
            haveBcd = false;
            ApplyEntry(op, stack, isFixed, ref top, ref values);
            top = 0;
            cursorPos = p;
        }
    }

    private static bool IsKnownOperator(int op) => op switch
    {
        >= 0 and <= 11 => true,
        >= 13 and <= 24 => true,
        1200 or 1201 or 1202 or 1203 or 1204 or 1205 or 1206 or 1207 or 1208 => true,
        1209 or 1210 or 1211 or 1212 or 1213 or 1214 or 1217 or 1218 or 1219 => true,
        >= 1220 and <= 1223 => true,
        >= 1230 and <= 1238 => true,
        _ => false,
    };

    private static void Push(Span<int> stack, Span<bool> isFixed, ref int top, int value, bool fixedValue)
    {
        if (top == MaxStack)
        {
            throw CffIndex.Error;
        }
        stack[top] = value;
        isFixed[top] = fixedValue;
        top++;
    }

    private static int Pop(ref int top)
    {
        if (top > 0)
        {
            top--;
            return top;
        }
        return 0;
    }

    private static int GetI32(ReadOnlySpan<int> stack, ReadOnlySpan<bool> isFixed, int index)
    {
        if (isFixed[index])
        {
            throw CffIndex.Error;
        }
        return stack[index];
    }

    private static int GetFixed(ReadOnlySpan<int> stack, ReadOnlySpan<bool> isFixed, int index) => isFixed[index] ? stack[index] : stack[index] << 16;

    private static void ApplyEntry(int op, Span<int> stack, Span<bool> isFixed, ref int top, ref CffDictValues values)
    {
        switch (op)
        {
            case 17:
                values.CharstringsOffset = GetI32(stack, isFixed, Pop(ref top));
                break;
            case 18:
                {
                    int len = GetI32(stack, isFixed, 0);
                    int start = GetI32(stack, isFixed, 1);
                    if (len < 0 || start < 0 || (long)start + len > int.MaxValue)
                    {
                        throw CffIndex.Error;
                    }
                    values.HasPrivate = true;
                    values.PrivateStart = start;
                    values.PrivateEnd = start + len;
                }
                break;
            case 1236:
                values.FdArrayOffset = GetI32(stack, isFixed, Pop(ref top));
                break;
            case 1237:
                values.FdSelectOffset = GetI32(stack, isFixed, Pop(ref top));
                break;
            case 19:
                values.HasSubrs = true;
                values.SubrsOffset = GetI32(stack, isFixed, Pop(ref top));
                break;
            case 22:
                values.StoreIndex = (ushort)GetI32(stack, isFixed, Pop(ref top));
                break;
            case 24:
                values.HasVarStore = true;
                values.VarStoreOffset = GetI32(stack, isFixed, Pop(ref top));
                break;
            case 15:
                values.HasCharset = true;
                values.CharsetOffset = GetI32(stack, isFixed, Pop(ref top));
                break;
            case 1230:
                GetI32(stack, isFixed, 0);
                GetI32(stack, isFixed, 1);
                values.HasRos = true;
                break;
            case 6:
                values.Hints.BlueCount = Blues(stack, isFixed, top, values.Hints.Blues);
                break;
            case 7:
                values.Hints.OtherBlueCount = Blues(stack, isFixed, top, values.Hints.OtherBlues);
                break;
            case 8:
                values.Hints.FamilyBlueCount = Blues(stack, isFixed, top, values.Hints.FamilyBlues);
                break;
            case 9:
                values.Hints.FamilyOtherBlueCount = Blues(stack, isFixed, top, values.Hints.FamilyOtherBlues);
                break;
            case 1209:
                values.Hints.BlueScale = GetFixed(stack, isFixed, Pop(ref top));
                break;
            case 1210:
                values.Hints.BlueShift = GetFixed(stack, isFixed, Pop(ref top));
                break;
            case 1211:
                values.Hints.BlueFuzz = GetFixed(stack, isFixed, Pop(ref top));
                break;
            case 1217:
                values.Hints.LanguageGroup = GetI32(stack, isFixed, Pop(ref top));
                break;
            default:
                // Entries the scaler ignores; read-fonts still checks their integer operands.
                switch (op)
                {
                    case 0 or 1 or 2 or 3 or 4 or 16 or 13 or 1200 or 1201 or 1205 or 1206 or 1220 or 1221 or 1222
                        or 1233 or 1234 or 1235 or 1238 or 1214 or 1219:
                        GetI32(stack, isFixed, Pop(ref top));
                        break;
                }
                break;
        }
    }

    /// <summary>Delta-decodes (prefix sum, wrapping) and stores up to seven pairs.</summary>
    private static int Blues(Span<int> stack, Span<bool> isFixed, int top, int[] destination)
    {
        if (top > 1)
        {
            int sum = 0;
            for (int i = 0; i < top; i++)
            {
                sum = unchecked(sum + GetFixed(stack, isFixed, i));
                stack[i] = sum;
                isFixed[i] = true;
            }
        }
        int count = 0;
        int stash = 0;
        int n = Math.Min(top, CffHintParams.MaxBlueValues * 2);
        for (int i = 0; i < n; i++)
        {
            int value = GetFixed(stack, isFixed, i);
            if ((i & 1) == 0)
            {
                stash = value;
            }
            else
            {
                destination[2 * (i / 2)] = stash;
                destination[2 * (i / 2) + 1] = value;
                count++;
            }
        }
        return count;
    }

    public static int ParseInt(ReadOnlySpan<byte> data, ref int p, byte b0)
    {
        switch (b0)
        {
            case >= 32 and <= 246:
                return b0 - 139;
            case >= 247 and <= 250:
                if (p >= data.Length)
                {
                    throw CffIndex.Error;
                }
                return (b0 - 247) * 256 + data[p++] + 108;
            case >= 251 and <= 254:
                if (p >= data.Length)
                {
                    throw CffIndex.Error;
                }
                return -(b0 - 251) * 256 - data[p++] - 108;
            case 28:
                if (p + 2 > data.Length)
                {
                    throw CffIndex.Error;
                }
                p += 2;
                return I16(data, p - 2);
            case 29:
                if (p + 4 > data.Length)
                {
                    throw CffIndex.Error;
                }
                p += 4;
                return (int)U32(data, p - 4);
            default:
                throw CffIndex.Error;
        }
    }

    private static Bcd ParseBcd(ReadOnlySpan<byte> data, ref int p)
    {
        int phase = 0; // 0 integer, 1 fraction, 2 exponent
        int sign = 1, exponentSign = 1, number = 0, exponent = 0, exponentAdd = 0, integerLen = 0, fractionLen = 0;
        while (true)
        {
            if (p >= data.Length)
            {
                throw CffIndex.Error;
            }
            byte b = data[p++];
            for (int k = 0; k < 2; k++)
            {
                int nibble = k == 0 ? (b >> 4) & 0xF : b & 0xF;
                switch (phase)
                {
                    case 0:
                        if (nibble <= 9)
                        {
                            if (number >= BcdNumberLimit)
                            {
                                exponentAdd++;
                            }
                            else if (nibble != 0 || number != 0)
                            {
                                number = number * 10 + nibble;
                                integerLen++;
                            }
                        }
                        else if (nibble == 0xE)
                        {
                            sign = -1;
                        }
                        else if (nibble == 0xA)
                        {
                            phase = 1;
                        }
                        else if (nibble == 0xB)
                        {
                            phase = 2;
                        }
                        else if (nibble == 0xC)
                        {
                            phase = 2;
                            exponentSign = -1;
                        }
                        else
                        {
                            goto done;
                        }
                        break;
                    case 1:
                        if (nibble <= 9)
                        {
                            if (nibble == 0 && number == 0)
                            {
                                exponentAdd--;
                            }
                            else if (number < BcdNumberLimit && fractionLen < 9)
                            {
                                number = number * 10 + nibble;
                                fractionLen++;
                            }
                        }
                        else if (nibble == 0xB)
                        {
                            phase = 2;
                        }
                        else if (nibble == 0xC)
                        {
                            phase = 2;
                            exponentSign = -1;
                        }
                        else
                        {
                            goto done;
                        }
                        break;
                    default:
                        if (nibble <= 9)
                        {
                            if (exponent > 1000)
                            {
                                // The rest of the number is not consumed; the value is an error constant.
                                return new Bcd { HasError = true, Error = exponentSign == -1 ? 0 : BcdOverflow };
                            }
                            exponent = exponent * 10 + nibble;
                        }
                        else
                        {
                            goto done;
                        }
                        break;
                }
            }
        }
    done:
        exponent *= exponentSign;
        return new Bcd { Number = number, Sign = sign, Exponent = exponent, ExponentAdd = exponentAdd, IntegerLen = integerLen, FractionLen = fractionLen };
    }

    private static int BcdValue(in Bcd bcd, bool scaleBy1000)
    {
        if (bcd.HasError)
        {
            return bcd.Error;
        }
        int number = bcd.Number;
        if (number == 0)
        {
            return 0;
        }
        int exponent = bcd.Exponent;
        int integerLen = bcd.IntegerLen;
        int fractionLen = bcd.FractionLen;
        exponent += scaleBy1000 ? 3 + bcd.ExponentAdd : bcd.ExponentAdd;
        integerLen += exponent;
        fractionLen -= exponent;
        if (integerLen > 5)
        {
            return BcdOverflow;
        }
        if (integerLen < -5)
        {
            return 0;
        }
        if (integerLen < 0)
        {
            number /= PowerTens[-integerLen];
            fractionLen += integerLen;
        }
        if (fractionLen == 10)
        {
            number /= 10;
            fractionLen--;
        }
        int result;
        if (fractionLen > 0)
        {
            int b = PowerTens[fractionLen];
            result = number / b > BcdIntegerLimit ? 0 : HintMath.Div(number, b);
        }
        else
        {
            number = unchecked(number * PowerTens[-fractionLen]);
            if (number > BcdIntegerLimit)
            {
                return BcdOverflow;
            }
            result = number << 16;
        }
        if (scaleBy1000)
        {
            result = HintMath.Div(result, 1000 << 16);
        }
        return unchecked(result * bcd.Sign);
    }

    private static (int Value, int Scaling) DynamicallyScaled(in Bcd bcd)
    {
        if (bcd.HasError)
        {
            return (bcd.Error, 0);
        }
        int number = bcd.Number;
        if (number == 0)
        {
            return (0, 0);
        }
        int exponent = bcd.Exponent;
        int integerLen = bcd.IntegerLen;
        int fractionLen = bcd.FractionLen;
        exponent += bcd.ExponentAdd;
        fractionLen += integerLen;
        exponent += integerLen;
        int result, scaling;
        if (fractionLen <= 5)
        {
            if (number > BcdIntegerLimit)
            {
                result = HintMath.Div(number, 10);
                scaling = exponent - fractionLen + 1;
            }
            else
            {
                if (exponent > 0)
                {
                    int newFractionLen = Math.Min(exponent, 5);
                    int shift = newFractionLen - fractionLen;
                    if (shift > 0)
                    {
                        exponent -= newFractionLen;
                        number *= PowerTens[shift];
                        if (number > BcdIntegerLimit)
                        {
                            number /= 10;
                            exponent++;
                        }
                    }
                    else
                    {
                        exponent -= fractionLen;
                    }
                }
                else
                {
                    exponent -= fractionLen;
                }
                result = number << 16;
                scaling = exponent;
            }
        }
        else if (number / PowerTens[fractionLen - 5] > BcdIntegerLimit)
        {
            result = HintMath.Div(number, PowerTens[fractionLen - 4]);
            scaling = exponent - 4;
        }
        else
        {
            result = HintMath.Div(number, PowerTens[fractionLen - 5]);
            scaling = exponent - 5;
        }
        return (unchecked(result * bcd.Sign), scaling);
    }

    private static bool ParseFixedDynamic(ReadOnlySpan<byte> data, ref int p, out int value, out int scaling)
    {
        value = scaling = 0;
        if (p >= data.Length)
        {
            return false;
        }
        byte b0 = data[p++];
        if (b0 == 30)
        {
            (value, scaling) = DynamicallyScaled(ParseBcd(data, ref p));
            return true;
        }
        if (b0 is 28 or 29 or (>= 32 and <= 254))
        {
            int num = ParseInt(data, ref p, b0);
            int intLen = 10;
            if (num > BcdIntegerLimit)
            {
                for (int i = 5; i < PowerTens.Length; i++)
                {
                    if (num < PowerTens[i])
                    {
                        intLen = i;
                        break;
                    }
                }
                int s = (num - PowerTens[intLen - 5]) > BcdIntegerLimit ? intLen - 4 : intLen - 5;
                value = HintMath.Div(num, PowerTens[s]);
                scaling = s;
            }
            else
            {
                value = num << 16;
                scaling = 0;
            }
            return true;
        }
        return false;
    }

    private static bool ParseFontMatrix(ReadOnlySpan<byte> data, ref int p, out FixedMatrix matrix, out int upem)
    {
        matrix = default;
        upem = 0;
        Span<int> values = stackalloc int[6];
        Span<int> scalings = stackalloc int[6];
        int maxScaling = int.MinValue, minScaling = int.MaxValue;
        for (int i = 0; i < 6; i++)
        {
            try
            {
                if (!ParseFixedDynamic(data, ref p, out int v, out int s))
                {
                    return false;
                }
                if (v != 0)
                {
                    maxScaling = Math.Max(maxScaling, s);
                    minScaling = Math.Min(minScaling, s);
                }
                values[i] = v;
                scalings[i] = s;
            }
            catch (CffException)
            {
                return false;
            }
        }
        if (maxScaling is < -9 or > 0 || maxScaling - minScaling < 0 || maxScaling - minScaling > 9)
        {
            return false;
        }
        for (int i = 0; i < 6; i++)
        {
            int value = values[i];
            if (value == 0)
            {
                continue;
            }
            int divisor = PowerTens[maxScaling - scalings[i]];
            int halfDivisor = divisor >> 1;
            if (value < 0)
            {
                values[i] = int.MinValue + halfDivisor < value ? (value - halfDivisor) / divisor : int.MinValue / divisor;
            }
            else
            {
                values[i] = int.MaxValue - halfDivisor > value ? (value + halfDivisor) / divisor : int.MaxValue / divisor;
            }
        }
        matrix = new FixedMatrix { Xx = values[0], Yx = values[1], Xy = values[2], Yy = values[3], Dx = values[4], Dy = values[5] };
        if (IsDegenerate(matrix))
        {
            return false;
        }
        upem = PowerTens[-maxScaling];
        return true;
    }

    private static bool IsDegenerate(in FixedMatrix m)
    {
        long xx = m.Xx, yx = m.Yx, xy = m.Xy, yy = m.Yy;
        long val = Math.Abs(xx) | Math.Abs(yx) | Math.Abs(xy) | Math.Abs(yy);
        if (val == 0 || val > 0x7FFFFFFF)
        {
            return true;
        }
        int msb = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)(int)val) - 1;
        int shift = msb - 12;
        if (shift > 0)
        {
            xx >>= shift;
            xy >>= shift;
            yx >>= shift;
            yy >>= shift;
        }
        long temp1 = 32 * Math.Abs(xx * yy - xy * yx);
        long temp2 = xx * xx + xy * xy + yx * yx + yy * yy;
        return temp1 <= temp2;
    }

    /// <summary>read-fonts' <c>normalize_font_matrix</c>.</summary>
    public static (FixedMatrix Matrix, int Upem) Normalize(FixedMatrix m, int scaledUpem)
    {
        int factor = m.Yy != 0 ? Math.Abs(m.Yy) : Math.Abs(m.Yx);
        if (factor != 0x10000)
        {
            scaledUpem = HintMath.Div(scaledUpem, factor);
            m.Xx = HintMath.Div(m.Xx, factor);
            m.Yx = HintMath.Div(m.Yx, factor);
            m.Xy = HintMath.Div(m.Xy, factor);
            m.Yy = HintMath.Div(m.Yy, factor);
            m.Dx = HintMath.Div(m.Dx, factor);
            m.Dy = HintMath.Div(m.Dy, factor);
        }
        m.Dx >>= 16;
        m.Dy >>= 16;
        return (m, scaledUpem);
    }
}
