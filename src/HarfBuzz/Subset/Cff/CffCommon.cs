// Port of the CFF pieces the subsetter needs: CFFIndex (hb-open-type.hh), number_t / byte_str_ref_t /
// arg stack / opset_t (hb-cff-interp-common.hh), dict interpretation (hb-cff-interp-dict-common.hh),
// Dict / FDSelect serialization (hb-ot-cff-common.hh, hb-subset-cff-common.cc) and str_encoder_t
// (hb-subset-cff-common.hh). All offsets are absolute positions in the source table byte array.
using System.Globalization;
using HarfBuzz.OT;
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset.Cff;

internal static class CffOp
{
    public const uint Escape = 12;
    public const uint EscBase = 256;

    public static uint Esc(uint b) => EscBase + b;

    public static bool IsEsc(uint op) => op >= EscBase;

    public static int Size(uint op) => IsEsc(op) ? 2 : 1;

    // Dict operators.
    public const uint Version = 0, Notice = 1, FullName = 2, FamilyName = 3, Weight = 4, FontBBox = 5, BlueValues = 6, OtherBlues = 7,
        FamilyBlues = 8, FamilyOtherBlues = 9, StdHW = 10, StdVW = 11, UniqueID = 13, XUID = 14, Charset = 15, Encoding = 16,
        CharStrings = 17, Private = 18, Subrs = 19, DefaultWidthX = 20, NominalWidthX = 21, VsIndexDict = 22, BlendDict = 23, VStore = 24,
        ShortInt = 28, LongIntDict = 29, Bcd = 30;

    public static readonly uint Copyright = Esc(0), IsFixedPitch = Esc(1), ItalicAngle = Esc(2), UnderlinePosition = Esc(3),
        UnderlineThickness = Esc(4), PaintType = Esc(5), CharstringType = Esc(6), FontMatrix = Esc(7), StrokeWidth = Esc(8),
        BlueScale = Esc(9), BlueShift = Esc(10), BlueFuzz = Esc(11), StemSnapH = Esc(12), StemSnapV = Esc(13), ForceBold = Esc(14),
        LanguageGroup = Esc(17), ExpansionFactor = Esc(18), InitialRandomSeed = Esc(19), SyntheticBase = Esc(20), PostScript = Esc(21),
        BaseFontName = Esc(22), BaseFontBlend = Esc(23), Ros = Esc(30), CidFontVersion = Esc(31), CidFontRevision = Esc(32),
        CidFontType = Esc(33), CidCount = Esc(34), UidBase = Esc(35), FdArray = Esc(36), FdSelect = Esc(37), FontName = Esc(38);

    // CharString operators.
    public const uint Hstem = 1, Vstem = 3, Vmoveto = 4, Rlineto = 5, Hlineto = 6, Vlineto = 7, Rrcurveto = 8, CallSubr = 10,
        Return = 11, EndChar = 14, VsIndexCs = 15, BlendCs = 16, Hstemhm = 18, Hintmask = 19, Cntrmask = 20, Rmoveto = 21,
        Hmoveto = 22, Vstemhm = 23, Rcurveline = 24, Rlinecurve = 25, Vvcurveto = 26, Hhcurveto = 27, CallGsubr = 29,
        Vhcurveto = 30, Hvcurveto = 31, FixedCs = 255;

    public static readonly uint DotSection = Esc(0), Hflex = Esc(34), Flex = Esc(35), Hflex1 = Esc(36), Flex1 = Esc(37);

    public const uint OneByteIntFirst = 32, OneByteIntLast = 246, TwoBytePosInt0 = 247, TwoBytePosInt3 = 250, TwoByteNegInt0 = 251,
        TwoByteNegInt3 = 254;

    public const uint Invalid = 0xFFFF;

    public static bool IsHintOp(uint op) =>
        op == BlueValues || op == OtherBlues || op == FamilyBlues || op == FamilyOtherBlues || op == StemSnapH || op == StemSnapV ||
        op == StdHW || op == StdVW || op == BlueScale || op == BlueShift || op == BlueFuzz || op == ForceBold || op == LanguageGroup ||
        op == ExpansionFactor;
}

/// <summary><c>number_t</c> helpers over double.</summary>
internal static class CffNumber
{
    public static bool InInt16Range(double v) => v >= short.MinValue && v <= short.MaxValue && (short)v == v;

    public static bool InInt32Range(double v) => v >= int.MinValue && v <= int.MaxValue && (int)v == v;

    public static int ToInt(double v)
    {
        if (v >= int.MinValue && v <= int.MaxValue) return (int)v;
        return v < 0 ? int.MinValue : v > 0 ? int.MaxValue : 0;
    }

    public static int ToFixed(double v) => (int)Math.Clamp(v * 65536.0, int.MinValue, int.MaxValue);
}

/// <summary>A CFF INDEX in the source table.</summary>
internal readonly struct CffIndex
{
    public readonly int Offset;
    public readonly uint Count;
    public readonly int OffSize;
    private readonly int _countSize;

    private CffIndex(int offset, uint count, int offSize, int countSize)
    {
        Offset = offset;
        Count = count;
        OffSize = offSize;
        _countSize = countSize;
    }

    public static readonly CffIndex Null = new(-1, 0, 0, 2);

    public bool IsNull => Offset < 0;

    /// <summary>Reads and sanitizes an INDEX at <paramref name="offset"/>; <see cref="Null"/> when invalid.</summary>
    public static CffIndex Read(ReadOnlySpan<byte> t, long offset, int countSize = 2)
    {
        if (offset <= 0 || offset + countSize > t.Length) return Null;
        int o = (int)offset;
        uint count = countSize == 2 ? R.U16(t, o) : R.U32(t, o);
        if (count == 0) return new CffIndex(o, 0, 0, countSize);
        if (o + countSize + 1 > t.Length) return Null;
        int offSize = t[o + countSize];
        if (offSize is < 1 or > 4) return Null;
        long offsetsEnd = o + countSize + 1 + ((long)(count + 1) * offSize);
        if (offsetsEnd > t.Length) return Null;
        CffIndex idx = new(o, count, offSize, countSize);
        long last = idx.OffsetAt(t, count);
        // check_range (data_base (), offset_at (count)): a last offset of 0 is an empty range, which passes.
        if (offsetsEnd - 1 + last > t.Length) return Null;
        return idx;
    }

    private long OffsetAt(ReadOnlySpan<byte> t, uint i)
    {
        int p = Offset + _countSize + 1 + (int)(i * (uint)OffSize);
        return OffSize switch
        {
            1 => t[p],
            2 => R.U16(t, p),
            3 => (uint)((t[p] << 16) | (t[p + 1] << 8) | t[p + 2]),
            _ => R.U32(t, p),
        };
    }

    private int DataBase => Offset + _countSize + 1 + ((int)(Count + 1) * OffSize) - 1;

    /// <summary>The (start, length) of element <paramref name="i"/>; (0, 0) when out of range.</summary>
    public (int Start, int Length) this[ReadOnlySpan<byte> t, uint i]
    {
        get
        {
            if (IsNull || i >= Count) return (0, 0);
            long o0 = OffsetAt(t, i), o1 = OffsetAt(t, i + 1);
            if (o1 < o0 || o1 > OffsetAt(t, Count)) return (0, 0);
            return (DataBase + (int)o0, (int)(o1 - o0));
        }
    }

    /// <summary>
    /// Element <paramref name="i"/> where the accelerator sanitizes it (<c>hb_ubytes_t::sanitize</c>): false for the
    /// null bytes <c>operator []</c> gives out of range or for reversed offsets (an empty element is fine).
    /// </summary>
    public bool TryGet(ReadOnlySpan<byte> t, uint i, out int start, out int length)
    {
        start = length = 0;
        if (IsNull || i >= Count) return false;
        long o0 = OffsetAt(t, i), o1 = OffsetAt(t, i + 1);
        if (o1 < o0 || o1 > OffsetAt(t, Count)) return false;
        (start, length) = (DataBase + (int)o0, (int)(o1 - o0));
        return true;
    }

    public int Size(ReadOnlySpan<byte> t)
    {
        if (IsNull) return 0;
        if (Count == 0) return _countSize;
        // offset_at (count) - 1 is unsigned: a last offset of 0 puts whatever follows past the table (64-bit size_t).
        long size = _countSize + 1 + ((long)(Count + 1) * OffSize) + (uint)(OffsetAt(t, Count) - 1);
        return (int)Math.Min(size, int.MaxValue / 2);
    }
}

/// <summary>Growable byte buffer (<c>str_buff_t</c>) with the <c>str_encoder_t</c> methods.</summary>
internal sealed class StrBuff
{
    public byte[] Data = [];
    public int Length;
    public bool Error;

    public ReadOnlySpan<byte> Span => Data.AsSpan(0, Length);

    public void Reset() => Length = 0;

    public void Clear() => Length = 0;

    public void EncodeByte(uint b)
    {
        if (Length == Data.Length) Array.Resize(ref Data, Math.Max(16, Data.Length * 2));
        Data[Length++] = (byte)b;
    }

    public void CopyStr(ReadOnlySpan<byte> s)
    {
        if (Length + s.Length > Data.Length) Array.Resize(ref Data, Math.Max(Length + s.Length, Data.Length * 2));
        s.CopyTo(Data.AsSpan(Length));
        Length += s.Length;
    }

    public void EncodeInt(int v)
    {
        if (v >= -1131 && v <= 1131)
        {
            if (v >= -107 && v <= 107)
            {
                EncodeByte((uint)(v + 139));
            }
            else if (v > 0)
            {
                v -= 108;
                EncodeByte((uint)((v >> 8) + CffOp.TwoBytePosInt0));
                EncodeByte((uint)(v & 0xFF));
            }
            else
            {
                v = -v - 108;
                EncodeByte((uint)((v >> 8) + CffOp.TwoByteNegInt0));
                EncodeByte((uint)(v & 0xFF));
            }
        }
        else
        {
            v = Math.Clamp(v, -32768, 32767);
            EncodeByte(CffOp.ShortInt);
            EncodeByte((uint)((v >> 8) & 0xFF));
            EncodeByte((uint)(v & 0xFF));
        }
    }

    public void EncodeInt32Payload(int v)
    {
        EncodeByte((uint)((v >> 24) & 0xFF));
        EncodeByte((uint)((v >> 16) & 0xFF));
        EncodeByte((uint)((v >> 8) & 0xFF));
        EncodeByte((uint)(v & 0xFF));
    }

    public void EncodeNumCs(double n)
    {
        if (CffNumber.InInt16Range(n))
        {
            EncodeInt(CffNumber.ToInt(n));
        }
        else
        {
            EncodeByte(CffOp.FixedCs);
            EncodeInt32Payload(CffNumber.ToFixed(n));
        }
    }

    /// <summary><c>encode_num_tp</c>: a Top / Private DICT number.</summary>
    public void EncodeNumTp(double n)
    {
        if (CffNumber.InInt16Range(n))
        {
            EncodeInt(CffNumber.ToInt(n));
            return;
        }
        if (CffNumber.InInt32Range(n))
        {
            EncodeByte(CffOp.LongIntDict);
            EncodeInt32Payload(CffNumber.ToInt(n));
            return;
        }
        string s = FormatG8(n);
        if (s.StartsWith("0.", StringComparison.Ordinal))
        {
            s = s[1..];
        }
        else if (s.StartsWith("-0.", StringComparison.Ordinal))
        {
            s = "-" + s[2..];
        }
        else if (s.Length > 3 && s.EndsWith("000", StringComparison.Ordinal))
        {
            int exponent = 0;
            int k = s.Length - 1;
            while (s[k] == '0')
            {
                k--;
                exponent++;
            }
            s = s[..(k + 1)] + "E" + exponent.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            int dot = s.IndexOf('.', StringComparison.Ordinal), e = s.IndexOf('E', StringComparison.Ordinal);
            if (dot >= 0 && e >= 0)
            {
                string mant = s[..dot] + s[(dot + 1)..e];
                int exponent = int.Parse(s[(e + 1)..], CultureInfo.InvariantCulture);
                int newExponent = exponent - (e - (dot + 1));
                s = newExponent == 1 ? mant + "0" : mant + "E" + newExponent.ToString(CultureInfo.InvariantCulture);
            }
        }
        if ((s.StartsWith(".0", StringComparison.Ordinal)) || s.StartsWith("-.0", StringComparison.Ordinal))
        {
            int sign = s[0] == '-' ? 1 : 0;
            int k = sign + 1;
            while (k < s.Length && s[k] == '0') k++;
            string rest = s[k..];
            int exp10 = s.Length - sign - 1;
            s = (sign == 1 ? "-" : "") + rest + "E-" + exp10.ToString(CultureInfo.InvariantCulture);
        }
        List<byte> nibbles = [];
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case 'E':
                    if (i + 1 < s.Length && s[i + 1] == '-')
                    {
                        i++;
                        nibbles.Add(0x0C);
                    }
                    else
                    {
                        if (i + 1 < s.Length && s[i + 1] == '+') i++;
                        nibbles.Add(0x0B);
                    }
                    if (i + 1 < s.Length && s[i + 1] == '0') i++;
                    continue;
                case '.':
                    nibbles.Add(0x0A);
                    continue;
                case '-':
                    nibbles.Add(0x0E);
                    continue;
            }
            nibbles.Add((byte)(c - '0'));
        }
        nibbles.Add(0x0F);
        if ((nibbles.Count & 1) != 0) nibbles.Add(0x0F);
        EncodeByte(CffOp.Bcd);
        for (int i = 0; i < nibbles.Count; i += 2) EncodeByte((uint)((nibbles[i] << 4) | nibbles[i + 1]));
    }

    /// <summary>printf ("%.8G").</summary>
    private static string FormatG8(double v)
    {
        if (v == 0) return "0";
        int exp = (int)Math.Floor(Math.Log10(Math.Abs(v)));
        // Round to 8 significant digits first; rounding may bump the exponent.
        string e = v.ToString("E7", CultureInfo.InvariantCulture);
        int ei = e.IndexOf('E', StringComparison.Ordinal);
        exp = int.Parse(e[(ei + 1)..], CultureInfo.InvariantCulture);
        if (exp < -4 || exp >= 8)
        {
            string mant = e[..ei];
            if (mant.Contains('.', StringComparison.Ordinal)) mant = mant.TrimEnd('0').TrimEnd('.');
            return mant + "E" + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture);
        }
        string f = v.ToString("F" + Math.Max(0, 7 - exp).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (f.Contains('.', StringComparison.Ordinal)) f = f.TrimEnd('0').TrimEnd('.');
        return f;
    }

    public void EncodeOp(uint op)
    {
        if (CffOp.IsEsc(op))
        {
            EncodeByte(CffOp.Escape);
            EncodeByte(op - CffOp.EscBase);
        }
        else
        {
            EncodeByte(op);
        }
    }

    public byte[] ToArray() => Data.AsSpan(0, Length).ToArray();
}

/// <summary>An operator with its operand bytes (<c>op_str_t</c>): a slice of the source table.</summary>
internal struct OpStr
{
    public int Start;
    public int Length;
    public uint Op;
    public int LastArgOffset;
}

/// <summary>A parsed DICT (<c>parsed_values_t&lt;op_str_t&gt;</c>).</summary>
internal sealed class DictValues
{
    public readonly List<OpStr> Values = [];
    public int OpStart;

    public void AddOp(uint op, int strStart, int offset, int lastArgOffset = 0)
    {
        Values.Add(new OpStr { Op = op, Start = strStart + OpStart, Length = offset - OpStart, LastArgOffset = lastArgOffset });
        OpStart = offset;
    }

    public bool HasOp(uint op)
    {
        foreach (OpStr v in Values)
            if (v.Op == op) return true;
        return false;
    }
}

/// <summary><c>interp_env_t&lt;number_t&gt;</c> for DICTs: a cursor over a byte string and an argument stack.</summary>
internal class DictEnv(byte[] t, int start, int length)
{
    public readonly byte[] T = t;
    public readonly int Start = start;
    public readonly int Length = length;
    public int Offset;
    public readonly double[] Args = new double[513];
    public int ArgCount;
    public bool ArgError;

    public bool StrError => Offset > Length;

    public bool InError => StrError || ArgError;

    public void SetError() => Offset = Length + 1;

    public bool Avail(int count = 1) => Offset + count <= Length;

    public byte this[int i]
    {
        get
        {
            if ((uint)(Offset + i) >= (uint)Length)
            {
                SetError();
                return 0;
            }
            return T[Start + Offset + i];
        }
    }

    public void Inc(int count = 1) => Offset += count;

    public uint FetchOp()
    {
        if (!Avail())
        {
            SetError();
            return CffOp.Invalid;
        }
        uint op = T[Start + Offset];
        Offset++;
        if (op == CffOp.Escape)
        {
            if (!Avail())
            {
                SetError();
                return CffOp.Invalid;
            }
            op = CffOp.Esc(T[Start + Offset]);
            Offset++;
        }
        return op;
    }

    public void Push(double v)
    {
        if (ArgCount < Args.Length) Args[ArgCount++] = v;
        else ArgError = true;
    }

    public double Pop()
    {
        if (ArgCount > 0) return Args[--ArgCount];
        ArgError = true;
        return 0;
    }

    public void PopN(int n)
    {
        if (ArgCount >= n) ArgCount -= n;
        else ArgError = true;
    }

    public int PopInt()
    {
        double v = Pop();
        if (!(v >= int.MinValue && v <= int.MaxValue))
        {
            ArgError = true;
            return 0;
        }
        return (int)v;
    }

    public uint PopUInt()
    {
        int i = PopInt();
        if (i < 0)
        {
            ArgError = true;
            return 0;
        }
        return (uint)i;
    }

    public virtual void ClearArgs() => PopN(ArgCount);

    /// <summary><c>opset_t::process_op</c>: integer operands; anything else clears the stack.</summary>
    public void ProcessNumber(uint op)
    {
        if (op >= CffOp.OneByteIntFirst && op <= CffOp.OneByteIntLast)
        {
            Push((int)op - 139);
        }
        else if (op >= CffOp.TwoBytePosInt0 && op <= CffOp.TwoBytePosInt3)
        {
            Push(((short)(op - CffOp.TwoBytePosInt0) * 256) + this[0] + 108);
            Inc();
        }
        else if (op >= CffOp.TwoByteNegInt0 && op <= CffOp.TwoByteNegInt3)
        {
            Push((-(short)(op - CffOp.TwoByteNegInt0) * 256) - this[0] - 108);
            Inc();
        }
        else if (op == CffOp.ShortInt)
        {
            Push((short)((this[0] << 8) | this[1]));
            Inc(2);
        }
        else
        {
            ClearArgs();
        }
    }

    /// <summary><c>dict_opset_t::process_op</c>.</summary>
    public void ProcessDictNumber(uint op)
    {
        switch (op)
        {
            case CffOp.LongIntDict:
                Push((int)(((uint)this[0] << 24) | ((uint)this[1] << 16) | ((uint)this[2] << 8) | this[3]));
                Inc(4);
                break;
            case CffOp.Bcd:
                Push(ParseBcd());
                break;
            default:
                ProcessNumber(op);
                break;
        }
    }

    /// <summary><c>dict_opset_t::parse_bcd</c> through <see cref="HbNumberParser"/>.</summary>
    private double ParseBcd()
    {
        if (StrError) return 0;
        const string chars = "0123456789.EE?-?";
        HbNumberParser parser = new();
        byte b = 0;
        for (int i = 0, count = 0; count < 32; ++i, ++count)
        {
            int nibble;
            if ((i & 1) == 0)
            {
                if (!Avail()) break;
                b = this[0];
                Inc();
                nibble = b >> 4;
            }
            else
            {
                nibble = b & 0x0F;
            }
            if (nibble == 13) break;
            if (nibble == 15)
            {
                int length = parser.Commit();
                if (length == 0 || length != count) break;
                return parser.Value;
            }
            if (!parser.Consume(chars[nibble])) break;
            if (nibble == 12)
            {
                ++count;
                if (count == 32 || !parser.Consume('-')) break;
            }
        }
        SetError();
        return 0;
    }
}

/// <summary>DICT serialization helpers (<c>Dict</c>, <c>UnsizedByteStr</c>).</summary>
internal static class CffDict
{
    /// <summary><c>serialize_int2/4</c>: the integer operator and value; position of the value, or -1.</summary>
    public static int SerializeInt(Serializer c, uint intOp, long value, int width)
    {
        int p = c.AllocateSize(1);
        if (p < 0) return -1;
        c.PutU8(p, intOp);
        int ip = c.AllocateSize(width);
        if (ip < 0) return -1;
        bool ok = width == 2 ? value is >= short.MinValue and <= short.MaxValue : value is >= int.MinValue and <= int.MaxValue;
        if (width == 2) c.PutU16(ip, (uint)(ushort)value);
        else c.PutU32(ip, (uint)(int)value);
        if (!ok)
        {
            c.Err(SerializeError.IntOverflow);
            return -1;
        }
        return ip;
    }

    public static bool SerializeInt2(Serializer c, long value) => SerializeInt(c, CffOp.ShortInt, value, 2) >= 0;

    public static bool SerializeIntOp(Serializer c, uint op, long value, uint intOp, int width)
    {
        if (SerializeInt(c, intOp, value, width) < 0) return false;
        return WriteOp(c, op);
    }

    public static bool WriteOp(Serializer c, uint op)
    {
        int p = c.AllocateSize(CffOp.Size(op), false);
        if (p < 0) return false;
        if (CffOp.IsEsc(op))
        {
            c.PutU8(p, CffOp.Escape);
            c.PutU8(p + 1, op - CffOp.EscBase);
        }
        else
        {
            c.PutU8(p, op);
        }
        return true;
    }

    public static bool SerializeInt2Op(Serializer c, uint op, long value) => SerializeIntOp(c, op, value, CffOp.ShortInt, 2);

    public static bool SerializeInt4Op(Serializer c, uint op, long value) => SerializeIntOp(c, op, value, CffOp.LongIntDict, 4);

    public static bool SerializeLink4Op(Serializer c, uint op, int link, Whence whence = Whence.Head)
    {
        int ofs = c.Head + 1;
        if (!SerializeIntOp(c, op, 0, CffOp.LongIntDict, 4)) return false;
        c.AddLink(ofs, 4, link, whence, 0, true);
        return true;
    }

    public static bool SerializeLink2Op(Serializer c, uint op, int link, Whence whence = Whence.Head)
    {
        int ofs = c.Head + 1;
        if (!SerializeIntOp(c, op, 0, CffOp.ShortInt, 2)) return false;
        c.AddLink(ofs, 2, link, whence, 0, true);
        return true;
    }

    public static bool CopyOpStr(Serializer c, byte[] t, OpStr op)
    {
        int d = c.AllocateSize(op.Length, false);
        if (d < 0) return false;
        t.AsSpan(op.Start, op.Length).CopyTo(c.Span(d, op.Length));
        return true;
    }

    /// <summary><c>CFFIndex::serialize_header</c>; false on error.</summary>
    public static bool SerializeIndexHeader(Serializer c, IReadOnlyList<int> lengths, long dataSize, int countSize = 2, int minOffSize = 0)
    {
        if (dataSize >= uint.MaxValue)
        {
            c.Err(SerializeError.IntOverflow);
            return false;
        }
        uint ds = (uint)dataSize + 1;
        int offSize = ((32 - System.Numerics.BitOperations.LeadingZeroCount(ds)) + 7) / 8;
        offSize = Math.Max(minOffSize, offSize);
        int p = c.AllocateSize(countSize);
        if (p < 0) return false;
        long count = lengths.Count;
        if (countSize == 2 ? count > 0xFFFF : count > uint.MaxValue)
        {
            c.Err(SerializeError.ArrayOverflow);
            return false;
        }
        if (countSize == 2) c.PutU16(p, (uint)count);
        else c.PutU32(p, (uint)count);
        if (count == 0) return true;
        int os = c.AllocateSize(1);
        if (os < 0) return false;
        c.PutU8(os, (uint)offSize);
        int offs = c.AllocateSize(offSize * (count + 1), false);
        if (offs < 0) return false;
        uint offset = 1;
        for (int i = 0; i <= count; i++)
        {
            int q = offs + (i * offSize);
            switch (offSize)
            {
                case 1: c.PutU8(q, offset); break;
                case 2: c.PutU16(q, offset); break;
                case 3: c.PutU24(q, offset); break;
                case 4: c.PutU32(q, offset); break;
            }
            if (i < count) offset += (uint)lengths[i];
        }
        return true;
    }

    /// <summary><c>CFFIndex::serialize</c> of byte strings.</summary>
    public static bool SerializeIndex(Serializer c, IReadOnlyList<byte[]> items, int countSize = 2, int minOffSize = 0)
    {
        long dataSize = 0;
        int[] lengths = new int[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            lengths[i] = items[i].Length;
            dataSize += items[i].Length;
        }
        if (!SerializeIndexHeader(c, lengths, dataSize, countSize, minOffSize)) return false;
        int d = c.AllocateSize(dataSize, false);
        if (d < 0) return false;
        foreach (byte[] item in items)
        {
            item.CopyTo(c.Span(d, item.Length));
            d += item.Length;
        }
        return true;
    }

    /// <summary><c>CFFIndex::total_size</c>.</summary>
    public static long IndexTotalSize(IReadOnlyList<byte[]> items, int countSize = 2, int minOffSize = 0)
    {
        if (items.Count == 0) return countSize;
        long total = 0;
        foreach (byte[] i in items) total += i.Length;
        uint ds = (uint)Math.Min(total + 1, uint.MaxValue);
        int offSize = Math.Max(minOffSize, ((32 - System.Numerics.BitOperations.LeadingZeroCount(ds)) + 7) / 8);
        return countSize + 1 + ((items.Count + 1) * (long)offSize) + total;
    }
}

/// <summary>FDSelect formats 0, 3 and 4 (<c>FDSelect</c>).</summary>
internal readonly struct FdSelect(int offset, int format)
{
    public readonly int Offset = offset;
    public readonly int Format = format;

    public bool IsNull => Offset <= 0;

    /// <param name="numGlyphs">The glyphs the FDSelect must cover (the CharStrings count).</param>
    /// <param name="faceGlyphs">The sanitizer's glyph count (the face's); ranges start and end within it.</param>
    /// <summary>
    /// <c>StructAtOffsetOrNull&lt;CFF1FDSelect|CFF2FDSelect&gt;</c>: the FDSelect at <paramref name="offset"/> when the
    /// library's sanitizer accepts it (CFF1: formats 0 and 3; CFF2 also 4), else the Null one.
    /// </summary>
    public static FdSelect Read(ReadOnlySpan<byte> t, long offset, uint fdCount, uint numGlyphs, uint faceGlyphs, bool cff2)
    {
        if (offset <= 0 || offset >= t.Length) return default;
        int o = (int)offset;
        bool valid = cff2 ? Cff2.SanitizeFdSelect(t, o, fdCount, numGlyphs, faceGlyphs) : Cff1.SanitizeFdSelect(t, o, fdCount, numGlyphs);
        return valid ? new FdSelect(o, t[o]) : default;
    }

    private int GidSize => Format == 3 ? 2 : 4;

    private uint NRanges(ReadOnlySpan<byte> t) => Format == 3 ? R.U16(t, Offset + 1) : R.U32(t, Offset + 1);

    private uint RangeFirst(ReadOnlySpan<byte> t, uint i)
    {
        int p = Offset + 1 + GidSize + (int)(i * (uint)(Format == 3 ? 3 : 6));
        return Format == 3 ? R.U16(t, p) : R.U32(t, p);
    }

    private uint RangeFd(ReadOnlySpan<byte> t, uint i)
    {
        int p = Offset + 1 + GidSize + (int)(i * (uint)(Format == 3 ? 3 : 6)) + GidSize;
        return Format == 3 ? t[p] : R.U16(t, p);
    }

    private uint Sentinel(ReadOnlySpan<byte> t)
    {
        int p = Offset + 1 + GidSize + (int)(NRanges(t) * (uint)(Format == 3 ? 3 : 6));
        return Format == 3 ? R.U16(t, p) : R.U32(t, p);
    }

    public uint GetFd(ReadOnlySpan<byte> t, uint glyph) => GetFdRange(t, glyph).Fd;

    /// <summary><c>get_fd_range</c>: the FD and one after the last glyph of its range.</summary>
    public (uint Fd, uint End) GetFdRange(ReadOnlySpan<byte> t, uint glyph)
    {
        if (IsNull) return (0, 1);
        switch (Format)
        {
            case 0:
                return (t[Offset + 1 + (int)glyph], glyph + 1);
            case 3:
            case 4:
            {
                uint n = NRanges(t);
                // hb_bsearch over ranges [0, n - 1) comparing [first, next first).
                int lo = 0, hi = (int)n - 2;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    uint first = RangeFirst(t, (uint)mid), next = RangeFirst(t, (uint)mid + 1);
                    if (glyph < first) hi = mid - 1;
                    else if (glyph >= next) lo = mid + 1;
                    else return (RangeFd(t, (uint)mid), next);
                }
                return (RangeFd(t, n - 1), Sentinel(t));
            }
        }
        return (0, 1);
    }
}

internal static class CffFdSelectSubset
{
    /// <summary><c>hb_plan_subset_cff_fdselect</c>.</summary>
    public static bool Plan(SubsetPlan plan, uint fdCount, ReadOnlySpan<byte> t, FdSelect src, uint srcNumGlyphs,
        out uint subsetFdCount, out uint subsetFdSelectSize, out uint subsetFdSelectFormat,
        List<(uint Code, uint Glyph)> fdselectRanges, IncBimap fdmap)
    {
        subsetFdCount = 0;
        subsetFdSelectSize = 0;
        subsetFdSelectFormat = 0;
        uint numRanges = 0;
        uint subsetNumGlyphs = plan.NumOutputGlyphs;
        if (subsetNumGlyphs == 0) return true;

        Set set = new();
        uint prevFd = 0xFFFFFFFF;
        List<(uint New, uint Old)> list = plan.NewToOldGidList;
        int k = 0;
        for (uint gid = 0; gid < subsetNumGlyphs; gid++)
        {
            uint oldGlyph;
            if (k < list.Count && gid == list[k].New) oldGlyph = list[k++].Old;
            else oldGlyph = gid;
            uint fd = oldGlyph < srcNumGlyphs ? src.GetFd(t, oldGlyph) : 0;
            if (fd != prevFd)
            {
                set.Add(fd);
                numRanges++;
                prevFd = fd;
                fdselectRanges.Add((fd, gid));
            }
        }

        subsetFdCount = set.Population;
        if (subsetFdCount == fdCount)
        {
            fdmap.Clear();
            for (uint i = 0; i < fdCount; i++) fdmap.Add(i);
        }
        else
        {
            fdmap.Clear();
            foreach (uint fd in set) fdmap.Add(fd);
            if (fdmap.Population != subsetFdCount) return false;
        }
        for (int i = 0; i < fdselectRanges.Count; i++) fdselectRanges[i] = (fdmap[fdselectRanges[i].Code], fdselectRanges[i].Glyph);

        if (subsetFdCount > 0xFF)
        {
            if (src.Format != 4) return false;
            subsetFdSelectFormat = 4;
            subsetFdSelectSize = 1 + 4 + (6 * numRanges) + 4;
        }
        else
        {
            subsetFdSelectFormat = 3;
            subsetFdSelectSize = 1 + 2 + (3 * numRanges) + 2;
        }
        return true;
    }

    /// <summary><c>hb_serialize_cff_fdselect</c>.</summary>
    public static bool Serialize(Serializer c, uint numGlyphs, uint format, uint size, List<(uint Code, uint Glyph)> ranges)
    {
        int p = c.AllocateSize(1);
        if (p < 0) return false;
        c.PutU8(p, format);
        size -= 1;
        if (format is not (3 or 4)) return false;
        int q = c.AllocateSize(size);
        if (q < 0) return false;
        int gs = format == 3 ? 2 : 4;
        if (format == 3) c.PutU16(q, (uint)ranges.Count);
        else c.PutU32(q, (uint)ranges.Count);
        int r = q + gs;
        foreach ((uint code, uint glyph) in ranges)
        {
            if (format == 3)
            {
                c.PutU16(r, glyph);
                c.PutU8(r + 2, code);
                r += 3;
            }
            else
            {
                c.PutU32(r, glyph);
                c.PutU16(r + 4, code);
                r += 6;
            }
        }
        if (format == 3) c.PutU16(r, numGlyphs);
        else c.PutU32(r, numGlyphs);
        return true;
    }
}
