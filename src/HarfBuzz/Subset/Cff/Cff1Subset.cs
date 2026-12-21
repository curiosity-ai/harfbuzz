// Port of hb-subset-cff1.cc and of the parts of hb-ot-cff1-table.hh / .cc the subsetter uses
// (accelerator_templ_t with the subset private dict opset, Charset, Encoding, the string INDEX, seac).
using HarfBuzz.OT;
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset.Cff;

/// <summary>A parsed CFF1 Font DICT (<c>cff1_font_dict_values_t</c>).</summary>
internal sealed class Cff1FontDict
{
    public readonly DictValues Dict = new();
    public uint PrivateOffset, PrivateSize;
    public uint FontName = Cff1Accelerator.UndefSid;
}

/// <summary>A parsed CFF1 Private DICT (<c>cff1_private_dict_values_subset_t</c>).</summary>
internal sealed class Cff1PrivateDict
{
    public readonly DictValues Dict = new();
    public int SubrsOffset;
    public CffIndex LocalSubrs = CffIndex.Null;
}

/// <summary><c>OT::cff1::accelerator_subset_t</c>.</summary>
internal sealed class Cff1Accelerator
{
    public const uint UndefSid = 0xFFFFFFFF;
    public const uint UndefCode = 0xFFFFFFFF;
    public const int NameCount = 11;
    public const int Registry = 9, Ordering = 10;

    public readonly byte[] T;
    public readonly bool IsValid;
    public CffIndex NameIndex, TopDictIndex, StringIndex, GlobalSubrs, CharStrings, FdArray = CffIndex.Null;
    public FdSelect FdSelect;
    public int Charset = -1, Encoding = -1;
    public uint NumGlyphs, FdCount = 1;

    // cff1_top_dict_values_t
    public readonly DictValues TopDict = new();
    public readonly uint[] NameSids = new uint[NameCount];
    public int CharStringsOffset, FdArrayOffset, EncodingOffset, CharsetOffset, FdSelectOffset;
    public uint PrivateOffset, PrivateSize;

    public readonly List<Cff1FontDict> FontDicts = [];
    public Cff1PrivateDict[] PrivateDicts = [];

    public Cff1Accelerator(byte[] t, uint numGlyphs)
    {
        T = t;
        Array.Fill(NameSids, UndefSid);
        IsValid = Init(numGlyphs);
        if (IsValid)
        {
            // Distinct subroutines add up to at most the table; overlapping INDEX entries or shared Subrs INDEXes can
            // read more, so a scan that runs out of budget assumes the worst.
            long budget = t.Length;
            SubrsMayEndInSeac = SubrsMayEndInSeacScan(GlobalSubrs, ref budget);
            for (uint fd = 0; !SubrsMayEndInSeac && fd < FdCount; fd++)
            {
                SubrsMayEndInSeac = SubrsMayEndInSeacScan(PrivateDicts[fd].LocalSubrs, ref budget);
            }
        }
    }

    /// <summary><c>subrs_may_end_in_seac</c>: some subroutine has an endchar byte.</summary>
    public bool SubrsMayEndInSeac { get; }

    private const byte OpCallSubr = 10, OpEscape = 12, OpEndChar = 14, OpShortInt = 28, OpCallGSubr = 29, OpFixedCs = 255;

    /// <summary><c>_cff1_subrs_may_end_in_seac</c>.</summary>
    private bool SubrsMayEndInSeacScan(CffIndex subrs, ref long budget)
    {
        for (uint i = 0; i < subrs.Count; i++)
        {
            (int s, int l) = subrs[T, i];
            if ((budget -= 1 + l) < 0)
            {
                return true;
            }
            if (T.AsSpan(s, l).Contains(OpEndChar))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// <c>_cff1_charstring_may_end_in_seac</c>: whether the charstring can end in an endchar with seac operands (or
    /// a subroutine can end it), so that interpreting it is worth it.
    /// </summary>
    private bool CharstringMayEndInSeac(ReadOnlySpan<byte> str, ref long budget)
    {
        // The interpreter fails without budget; do not read the charstring either.
        if (budget <= 0)
        {
            return false;
        }
        if (SubrsMayEndInSeac)
        {
            int i = 0;
            while (i < str.Length && str[i] != OpCallSubr && str[i] != OpCallGSubr)
            {
                i++;
            }
            budget -= i;
            if (i < str.Length)
            {
                return true;
            }
        }
        if (str.Length == 0 || str[^1] != OpEndChar)
        {
            return false;
        }
        int end = str.Length - 1;
        if (end == 0)
        {
            return false;
        }
        int last = str[end - 1];
        // Type 2 numbers are not self-synchronizing when read backwards: any number encoding could end at endchar.
        if (last is >= 32 and <= 246)
        {
            return true;
        }
        if (end >= 2 && str[end - 2] is >= 247 and <= 254)
        {
            return true;
        }
        if (end >= 3 && str[end - 3] == OpShortInt)
        {
            return true;
        }
        if (end >= 5 && str[end - 5] == OpFixedCs)
        {
            return true;
        }
        // A subroutine can leave the seac operands on the shared stack.
        if (last is OpCallSubr or OpCallGSubr)
        {
            return true;
        }
        // Escaped operators include stack-preserving dotsection.
        return end >= 2 && str[end - 2] == OpEscape;
    }

    public bool IsCid => NameSids[Registry] != UndefSid;

    public bool IsPredefCharset => CharsetOffset <= 2;

    public bool IsPredefEncoding => EncodingOffset <= 1;

    private bool Init(uint faceGlyphs)
    {
        ReadOnlySpan<byte> t = T;
        if (t.Length < 4 || t[0] != 1) return false;
        NameIndex = CffIndex.Read(t, t[2]);
        if (NameIndex.IsNull) return false;
        TopDictIndex = CffIndex.Read(t, NameIndex.Offset + NameIndex.Size(t));
        if (TopDictIndex.IsNull || TopDictIndex.Count == 0) return false;
        if (!TopDictIndex.TryGet(t, 0, out int ts, out int tl) || !ParseTopDict(ts, tl)) return false;

        if (!IsPredefCharset)
        {
            Charset = SanitizeCharset(CharsetOffset, faceGlyphs);
            if (Charset < 0) return false;
        }

        if (IsCid)
        {
            FdArray = CffIndex.Read(t, FdArrayOffset);
            FdSelect = FdArray.IsNull ? default : FdSelect.Read(t, FdSelectOffset, FdArray.Count, faceGlyphs, faceGlyphs, cff2: false);
            if (FdArray.IsNull || FdSelect.IsNull) return false;
            FdCount = FdArray.Count;
        }

        if (IsCid)
        {
            if (Charset < 0) return false;
        }
        else if (!IsPredefEncoding)
        {
            Encoding = SanitizeEncoding(EncodingOffset);
            if (Encoding < 0) return false;
        }

        StringIndex = CffIndex.Read(t, TopDictIndex.Offset + TopDictIndex.Size(t));
        if (StringIndex.IsNull) return false;
        GlobalSubrs = CffIndex.Read(t, StringIndex.Offset + StringIndex.Size(t));
        CharStrings = CffIndex.Read(t, CharStringsOffset);
        if (CharStrings.IsNull) return false;
        NumGlyphs = CharStrings.Count;
        if (NumGlyphs != faceGlyphs) return false;

        PrivateDicts = new Cff1PrivateDict[FdCount];
        if (IsCid)
        {
            for (uint i = 0; i < FdCount; i++)
            {
                Cff1FontDict font = new();
                if (!FdArray.TryGet(t, i, out int fs, out int fl) || !ParseFontDict(fs, fl, font)) return false;
                FontDicts.Add(font);
                Cff1PrivateDict? priv = ParsePrivate(font.PrivateOffset, font.PrivateSize);
                if (priv is null) return false;
                PrivateDicts[i] = priv;
            }
        }
        else
        {
            Cff1PrivateDict? priv = ParsePrivate(PrivateOffset, PrivateSize);
            if (priv is null) return false;
            PrivateDicts[0] = priv;
        }
        return true;
    }

    private Cff1PrivateDict? ParsePrivate(uint offset, uint size)
    {
        // StructAtOffsetOrNull<UnsizedByteStr> (cff, offset, sc, size).as_ubytes (size)
        bool nullStr = offset == 0 || offset + (long)size > T.Length;
        if (size != 0 && nullStr) return null;
        int start = nullStr ? 0 : (int)offset;
        int length = nullStr ? 0 : (int)size;
        Cff1PrivateDict priv = new();
        DictEnv env = new(T, start, length);
        while (env.Avail())
        {
            uint op = env.FetchOp();
            ProcessPrivateOp(op, env, priv);
            if (env.InError) return null;
        }
        if (priv.SubrsOffset != 0 && !nullStr)
            priv.LocalSubrs = CffIndex.Read(T, (long)start + priv.SubrsOffset);
        return priv;
    }

    private static void ProcessPrivateOp(uint op, DictEnv env, Cff1PrivateDict priv)
    {
        if (CffOp.IsHintOp(op) || op == CffOp.InitialRandomSeed || op == CffOp.DefaultWidthX || op == CffOp.NominalWidthX)
        {
            env.ClearArgs();
        }
        else if (op == CffOp.Subrs)
        {
            priv.SubrsOffset = env.PopInt();
            env.ClearArgs();
        }
        else
        {
            env.ProcessDictNumber(op);
            if (env.ArgCount != 0) return;
        }
        if (env.InError) return;
        priv.Dict.AddOp(op, env.Start, env.Offset);
    }

    private bool ParseFontDict(int start, int length, Cff1FontDict font)
    {
        DictEnv env = new(T, start, length);
        while (env.Avail())
        {
            uint op = env.FetchOp();
            if (op == CffOp.FontName)
            {
                font.FontName = env.PopUInt();
                env.ClearArgs();
            }
            else if (op == CffOp.FontMatrix || op == CffOp.PaintType)
            {
                env.ClearArgs();
            }
            else if (op == CffOp.Private)
            {
                font.PrivateOffset = env.PopUInt();
                font.PrivateSize = env.PopUInt();
                env.ClearArgs();
            }
            else
            {
                env.ProcessDictNumber(op);
                if (env.ArgCount != 0)
                {
                    if (env.InError) return false;
                    continue;
                }
            }
            if (env.InError) return false;
            font.Dict.AddOp(op, env.Start, env.Offset);
        }
        return true;
    }

    private static int NameIndexOf(uint op) =>
        op == CffOp.Version ? 0 : op == CffOp.Notice ? 1 : op == CffOp.Copyright ? 2 : op == CffOp.FullName ? 3 :
        op == CffOp.FamilyName ? 4 : op == CffOp.Weight ? 5 : op == CffOp.PostScript ? 6 : op == CffOp.FontName ? 7 :
        op == CffOp.BaseFontName ? 8 : -1;

    public static int NameOpToIndex(uint op) => Math.Max(0, NameIndexOf(op));

    private bool ParseTopDict(int start, int length)
    {
        DictEnv env = new(T, start, length);
        int lastOffset = 0;
        while (env.Avail())
        {
            uint op = env.FetchOp();
            int lastArgOffset = 0;
            int ni = NameIndexOf(op);
            if (ni >= 0)
            {
                NameSids[ni] = env.PopUInt();
                env.ClearArgs();
            }
            else if (op == CffOp.IsFixedPitch || op == CffOp.ItalicAngle || op == CffOp.UnderlinePosition || op == CffOp.UnderlineThickness ||
                     op == CffOp.PaintType || op == CffOp.CharstringType || op == CffOp.UniqueID || op == CffOp.StrokeWidth ||
                     op == CffOp.SyntheticBase || op == CffOp.CidFontVersion || op == CffOp.CidFontRevision || op == CffOp.CidFontType ||
                     op == CffOp.UidBase || op == CffOp.FontBBox || op == CffOp.XUID || op == CffOp.BaseFontBlend)
            {
                env.ClearArgs();
            }
            else if (op == CffOp.CidCount)
            {
                env.PopUInt();
                env.ClearArgs();
            }
            else if (op == CffOp.Ros)
            {
                env.PopUInt();
                NameSids[Ordering] = env.PopUInt();
                NameSids[Registry] = env.PopUInt();
                env.ClearArgs();
                if (env.InError) return false;
                lastArgOffset = (lastOffset - 1) - TopDict.OpStart;
            }
            else if (op == CffOp.Encoding)
            {
                EncodingOffset = env.PopInt();
                env.ClearArgs();
                if (EncodingOffset == 0)
                {
                    if (env.InError) return false;
                    continue;
                }
            }
            else if (op == CffOp.Charset)
            {
                CharsetOffset = env.PopInt();
                env.ClearArgs();
                if (CharsetOffset == 0)
                {
                    if (env.InError) return false;
                    continue;
                }
            }
            else if (op == CffOp.FdSelect)
            {
                FdSelectOffset = env.PopInt();
                env.ClearArgs();
            }
            else if (op == CffOp.Private)
            {
                PrivateOffset = (uint)env.PopInt();
                PrivateSize = env.PopUInt();
                env.ClearArgs();
            }
            else
            {
                lastOffset = env.Offset;
                // top_dict_opset_t::process_op
                if (op == CffOp.CharStrings)
                {
                    CharStringsOffset = env.PopInt();
                    env.ClearArgs();
                }
                else if (op == CffOp.FdArray)
                {
                    FdArrayOffset = env.PopInt();
                    env.ClearArgs();
                }
                else if (op == CffOp.FontMatrix)
                {
                    env.ClearArgs();
                }
                else
                {
                    env.ProcessDictNumber(op);
                }
                if (env.ArgCount != 0)
                {
                    if (env.InError) return false;
                    continue;
                }
            }
            if (env.InError) return false;
            TopDict.AddOp(op, env.Start, env.Offset, lastArgOffset);
        }
        return true;
    }

    // ---- Charset ----

    /// <summary><c>Charset::sanitize</c> (the library's): the charset offset, or -1.</summary>
    private int SanitizeCharset(long offset, uint numGlyphs) =>
        offset > 0 && offset < T.Length && Cff1.SanitizeCharset(T, (int)offset, numGlyphs) ? (int)offset : -1;

    /// <summary><c>Charset::get_sid</c> (without the cache).</summary>
    private uint CharsetGetSid(uint glyph)
    {
        if (glyph >= NumGlyphs) return 0;
        int format = T[Charset];
        if (format == 0) return glyph == 0 ? 0u : R.U16(T, Charset + 1 + ((int)(glyph - 1) * 2));
        if (glyph == 0) return 0;
        int rs = format == 1 ? 3 : 4;
        glyph -= 1;
        for (int p = Charset + 1; ; p += rs)
        {
            uint first = R.U16(T, p), nLeft = format == 1 ? T[p + 2] : R.U16(T, p + 2);
            if (glyph <= nLeft) return first + glyph;
            glyph -= nLeft + 1;
        }
    }

    private uint CharsetGetGlyph(uint sid)
    {
        if (sid == 0) return 0;
        int format = T[Charset];
        if (format == 0)
        {
            for (uint glyph = 1; glyph < NumGlyphs; glyph++)
                if (R.U16(T, Charset + 1 + ((int)(glyph - 1) * 2)) == sid) return glyph;
            return 0;
        }
        int rs = format == 1 ? 3 : 4;
        uint g = 1;
        for (int p = Charset + 1; ; p += rs)
        {
            if (g >= NumGlyphs) return 0;
            uint first = R.U16(T, p), nLeft = format == 1 ? T[p + 2] : R.U16(T, p + 2);
            if (first <= sid && sid <= first + nLeft) return g + (sid - first);
            g += nLeft + 1;
        }
    }

    /// <summary><c>glyph_to_sid</c>.</summary>
    public uint GlyphToSid(uint glyph)
    {
        if (Charset >= 0) return CharsetGetSid(glyph);
        switch (CharsetOffset)
        {
            case 0: return glyph <= 228 ? glyph : 0;
            case 1: return glyph < (uint)Cff1.ExpertCharsetToSid.Length ? Cff1.ExpertCharsetToSid[(int)glyph] : 0u;
            case 2: return glyph < (uint)Cff1.ExpertSubsetCharsetToSid.Length ? Cff1.ExpertSubsetCharsetToSid[(int)glyph] : 0u;
            default: return 0;
        }
    }

    /// <summary><c>std_code_to_glyph</c>.</summary>
    public uint StdCodeToGlyph(uint code)
    {
        uint sid = code < (uint)Cff1.StandardEncodingToSid.Length ? Cff1.StandardEncodingToSid[(int)code] : UndefSid;
        if (sid == UndefSid) return 0;
        if (Charset >= 0) return CharsetGetGlyph(sid);
        if (CharsetOffset == 0 && code <= 228) return sid;
        return 0;
    }

    // ---- Encoding ----

    /// <summary><c>Encoding::sanitize</c> (the library's): the encoding offset, or -1.</summary>
    private int SanitizeEncoding(long offset) =>
        offset > 0 && offset < T.Length && Cff1.SanitizeEncoding(T, (int)offset) ? (int)offset : -1;

    private uint EncodingGetCode(uint glyph)
    {
        int format = T[Encoding] & 0x7F;
        glyph--;
        if (format == 0)
        {
            return glyph < T[Encoding + 1] ? T[Encoding + 2 + (int)glyph] : UndefCode;
        }
        int n = T[Encoding + 1];
        for (int i = 0; i < n; i++)
        {
            int r = Encoding + 2 + (i * 2);
            uint first = T[r], nLeft = T[r + 1];
            if (glyph <= nLeft)
            {
                uint code = first + glyph;
                return code < 0x100 ? code : UndefCode;
            }
            glyph -= nLeft + 1;
        }
        return UndefCode;
    }

    /// <summary><c>Encoding::get_supplement_codes</c>.</summary>
    public void GetSupplementCodes(uint sid, List<uint> codes)
    {
        codes.Clear();
        if (Encoding < 0 || (T[Encoding] & 0x80) == 0) return;
        int format = T[Encoding] & 0x7F;
        // StructAfter the last code / range.
        int p = format == 0 ? Encoding + 1 + T[Encoding + 1] + 1 : Encoding + 1 + (T[Encoding + 1] * 2) + 1;
        int n = T[p];
        for (int i = 0; i < n; i++)
        {
            int r = p + 1 + (i * 3);
            if (sid == R.U16(T, r + 1)) codes.Add(T[r]);
        }
    }

    /// <summary><c>glyph_to_code</c>.</summary>
    public uint GlyphToCode(uint glyph)
    {
        if (glyph >= NumGlyphs) return UndefCode;
        if (Encoding >= 0) return EncodingGetCode(glyph);
        uint sid = GlyphToSid(glyph);
        if (sid == 0) return 0;
        return EncodingOffset switch
        {
            0 => sid < (uint)Cff1.StandardEncodingToCode.Length ? Cff1.StandardEncodingToCode[(int)sid] : 0u,
            1 => sid < (uint)ExpertEncodingToCode.Length ? ExpertEncodingToCode[(int)sid] : 0u,
            _ => 0,
        };
    }

    public uint GetFd(uint glyph) => FdSelect.IsNull ? 0 : FdSelect.GetFd(T, glyph);

    /// <summary><c>get_seac_components</c>.</summary>
    public bool GetSeacComponents(uint glyph, out uint baseGlyph, out uint accent, ref long budget)
    {
        baseGlyph = accent = 0;
        if (!IsValid || glyph >= NumGlyphs || IsCid) return false;
        uint fd = GetFd(glyph);
        (int s, int l) = CharStrings[T, glyph];
        if (!CharstringMayEndInSeac(T.AsSpan(s, l), ref budget)) return false;
        CsEnv env = new(T, s, l, GlobalSubrs, PrivateDicts[fd].LocalSubrs);
        SeacOpset op = new(env, this);
        if (!op.Interpret(ref budget)) return false;
        if (op.Base != 0 && op.Accent != 0)
        {
            baseGlyph = op.Base;
            accent = op.Accent;
            return true;
        }
        return false;
    }

    private sealed class SeacOpset(CsEnv env, Cff1Accelerator acc) : Cff1CsOpset(env)
    {
        public uint Base, Accent;

        protected override void ProcessSeac()
        {
            int n = Env.ArgCount;
            uint baseChar = (uint)CffNumber.ToInt(Env.Args[n - 2]);
            uint accentChar = (uint)CffNumber.ToInt(Env.Args[n - 1]);
            Base = acc.StdCodeToGlyph(baseChar);
            Accent = acc.StdCodeToGlyph(accentChar);
        }
    }

    private static ReadOnlySpan<byte> ExpertEncodingToCode =>
    [
        0, 32, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 44, 45, 46,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 58, 59, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 47, 0, 0, 0, 0, 0, 0, 0, 0, 0, 87, 88, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 201, 0, 0, 0, 0, 189, 0, 0, 188, 0,
        0, 0, 0, 190, 202, 0, 0, 0, 0, 203, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 33, 34, 36, 37, 38, 39, 40, 41, 42, 43, 48,
        49, 50, 51, 52, 53, 54, 55, 56, 57, 60, 61, 62, 63, 65, 66, 67,
        68, 69, 73, 76, 77, 78, 79, 82, 83, 84, 86, 89, 90, 91, 93, 94,
        95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110,
        111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126,
        161, 162, 163, 166, 167, 168, 169, 170, 172, 175, 178, 179, 182, 183, 184, 191,
        192, 193, 194, 195, 196, 197, 200, 204, 205, 206, 207, 208, 209, 210, 211, 212,
        213, 214, 215, 216, 217, 218, 219, 220, 221, 222, 223, 224, 225, 226, 227, 228,
        229, 230, 231, 232, 233, 234, 235, 236, 237, 238, 239, 240, 241, 242, 243, 244,
        245, 246, 247, 248, 249, 250, 251, 252, 253, 254, 255,
    ];
}

/// <summary><c>remap_sid_t</c>.</summary>
internal sealed class RemapSid
{
    public const uint NumStdStrings = 391;
    private readonly Dictionary<uint, uint> _map = [];
    public readonly List<uint> Vector = [];

    public int Population => Vector.Count;

    public uint Add(uint sid)
    {
        if (sid < NumStdStrings || sid == Cff1Accelerator.UndefSid) return sid;
        sid -= NumStdStrings;
        if (!_map.TryGetValue(sid, out uint v))
        {
            v = (uint)Vector.Count;
            _map[sid] = v;
            Vector.Add(sid);
        }
        return v + NumStdStrings;
    }

    public uint this[uint sid]
    {
        get
        {
            if (sid < NumStdStrings || sid == Cff1Accelerator.UndefSid) return sid;
            return _map.TryGetValue(sid - NumStdStrings, out uint v) ? v + NumStdStrings : unchecked(0xFFFFFFFF + NumStdStrings);
        }
    }
}

/// <summary><c>cff1_cs_opset_flatten_t</c>.</summary>
internal sealed class Cff1FlattenOpset(CsEnv env, StrBuff flat, bool dropHints) : Cff1CsOpset(env)
{
    public void DropGlyphOutline()
    {
        flat.Clear();
        if (Env.HasWidth) FlushWidth();
        FlushOp(CffOp.EndChar);
    }

    protected override void FlushArgsAndOp(uint op)
    {
        if (Env.ArgStart > 0) FlushWidth();
        if (dropHints && (op == CffOp.Hstem || op == CffOp.Hstemhm || op == CffOp.Vstem || op == CffOp.Vstemhm || op == CffOp.Hintmask ||
                          op == CffOp.Cntrmask || op == CffOp.DotSection))
        {
            Env.ClearArgs();
            return;
        }
        base.FlushArgsAndOp(op);
    }

    protected override void FlushArgs()
    {
        for (int i = Env.ArgStart; i < Env.ArgCount; i++) flat.EncodeNumCs(Env.EvalArg(i));
        base.FlushArgs();
    }

    protected override void FlushOp(uint op) => flat.EncodeOp(op);

    private void FlushWidth() => flat.EncodeNumCs(Env.Width);

    protected override void FlushHintmask(uint op)
    {
        base.FlushHintmask(op);
        if (!dropHints)
            for (int i = 0; i < Env.HintmaskSize; i++) flat.EncodeByte(Env[i]);
    }
}

/// <summary><c>cff1_cs_opset_subr_subset_t</c>.</summary>
internal sealed class Cff1SubrSubsetOpset(CsEnv env, SubrSubsetParam param) : Cff1CsOpset(env)
{
    public override void ProcessOp(uint op)
    {
        switch (op)
        {
            case CffOp.Return:
                param.Current.AddOp(op, Env);
                param.Current.Parsed = true;
                Env.ReturnFromSubr();
                param.SetCurrentStr(Env, false);
                return;
            case CffOp.EndChar:
                param.Current.AddOp(op, Env);
                param.Current.Parsed = true;
                base.ProcessOp(op);
                return;
            case CffOp.CallSubr:
                ProcessCallSubr(op, CsType.LocalSubr, Env.LocalSubrs, param.LocalClosure);
                return;
            case CffOp.CallGsubr:
                ProcessCallSubr(op, CsType.GlobalSubr, Env.GlobalSubrs, param.GlobalClosure);
                return;
            default:
                base.ProcessOp(op);
                param.Current.AddOp(op, Env);
                return;
        }
    }

    private void ProcessCallSubr(uint op, CsType type, BiasedSubrs subrs, Set closure)
    {
        if (!param.Current.HasImmediateSubrNumber())
        {
            Env.SetError();
            return;
        }
        int start = Env.Start, length = Env.Length, offset = Env.Offset;
        Env.CallSubr(subrs, type);
        param.Current.AddCallOp(op, start, length, offset, Env.Context.SubrNum);
        closure.Add(Env.Context.SubrNum);
        param.SetCurrentStr(Env, true);
    }

    /// <summary><c>cff1_subr_subsetter_t::complete_parsed_str</c>.</summary>
    public void CompleteParsedStr(ParsedCsStr charstring)
    {
        if (Env.HasWidth) charstring.SetPrefix(Env.Width);
        param.Current.Parsed = true;
        for (int i = 0; i < Env.CallCount; i++)
        {
            ParsedCsStr? s = param.GetParsedStrForContext(Env.CallStack[i]);
            if (s is not null) s.Parsed = true;
            else Env.SetError();
        }
    }
}

/// <summary><c>cff1_subset_plan</c> and <c>accelerator_subset_t::serialize</c>.</summary>
internal sealed class Cff1Subset
{
    private readonly Cff1Accelerator _acc;
    private readonly SubsetPlan _plan;
    private readonly byte[] _t;

    private uint _numGlyphs;
    private uint _origFdCount;
    private uint _subsetFdCount = 1;
    private uint _subsetFdSelectFormat;
    private uint _fdSelectSize;
    private readonly List<(uint Code, uint Glyph)> _subsetFdSelectRanges = [];
    private readonly IncBimap _fdmap = new();

    private List<byte[]> _subsetCharstrings = [];
    private List<byte[]> _subsetGlobalSubrs = [];
    private List<byte[]>[] _subsetLocalSubrs = [];
    private readonly List<(Cff1FontDict? Base, uint FontName)> _fontDictsMod = [];
    private (uint Size, int Link)[] _fontDictPrivateInfo = [];

    private bool _dropHints, _desubroutinize, _identityCharset;
    private bool _subsetEncoding;
    private uint _subsetEncFormat;
    private uint _subsetEncNumCodes;
    private readonly List<(uint Code, uint Glyph)> _subsetEncCodeRanges = [];
    private readonly List<(uint Code, uint Glyph)> _subsetEncSuppCodes = [];
    private uint _subsetCharsetFormat;
    private readonly List<(uint Code, uint Glyph)> _subsetCharsetRanges = [];
    private bool _subsetCharset;
    private readonly RemapSid _sidmap = new();
    private readonly uint[] _topDictModSids = new uint[Cff1Accelerator.NameCount];
    private readonly List<OpStr> _topDictExtra = [];
    private int _minCharstringsOffSize;

    // cff1_sub_table_info_t
    private int _encodingLink, _charsetLink, _fdArrayLink, _charStringsLink, _fdSelectLink;
    private (uint Size, int Link) _privateDictInfo;

    private Cff1Subset(Cff1Accelerator acc, SubsetPlan plan)
    {
        _acc = acc;
        _plan = plan;
        _t = acc.T;
        Array.Fill(_topDictModSids, Cff1Accelerator.UndefSid);
    }

    public static bool Subset(SubsetContext c)
    {
        Cff1Accelerator acc = new(c.SourceArray, (uint)c.Plan.Source.GlyphCount);
        // The accelerator's blob is null when it is invalid, and _hb_subset_table fails on a null source blob.
        if (!acc.IsValid) return c.Serializer.Err(SerializeError.Other);
        Cff1Subset s = new(acc, c.Plan);
        if (!s.Create())
        {
            c.Serializer.Err(SerializeError.Other);
            return false;
        }
        return s.Serialize(c.Serializer);
    }

    /// <summary><c>range_list_t::complete</c>: replaces the first glyph of each range by its nLeft.</summary>
    private static bool CompleteRanges(List<(uint Code, uint Glyph)> ranges, uint lastGlyph)
    {
        uint all = 0;
        for (int i = ranges.Count; i > 0; i--)
        {
            (uint code, uint glyph) = ranges[i - 1];
            uint nLeft = lastGlyph - glyph - 1;
            all |= nLeft;
            lastGlyph = glyph;
            ranges[i - 1] = (code, nLeft);
        }
        return all >= 0x100;
    }

    private uint OldGlyphAt(ref int k, uint glyph)
    {
        List<(uint New, uint Old)> list = _plan.NewToOldGidList;
        if (k < list.Count && glyph == list[k].New) return list[k++].Old;
        return glyph;
    }

    private int StartIndex()
    {
        List<(uint New, uint Old)> list = _plan.NewToOldGidList;
        return list.Count > 0 && list[0].New == 0 ? 1 : 0;
    }

    private void PlanSubsetEncoding()
    {
        uint lastCode = Cff1Accelerator.UndefCode - 1;
        List<uint> suppCodes = [];
        _subsetEncCodeRanges.Clear();
        _subsetEncNumCodes = _plan.NumOutputGlyphs - 1;
        int k = StartIndex();
        uint glyph;
        for (glyph = 1; glyph < _numGlyphs; glyph++)
        {
            uint oldGlyph = OldGlyphAt(ref k, glyph);
            uint code = _acc.GlyphToCode(oldGlyph);
            if (code == Cff1Accelerator.UndefCode)
            {
                _subsetEncNumCodes = glyph - 1;
                break;
            }
            if (code != lastCode + 1) _subsetEncCodeRanges.Add((code, glyph));
            lastCode = code;
            if (_acc.Encoding >= 0)
            {
                uint sid = _acc.GlyphToSid(oldGlyph);
                _acc.GetSupplementCodes(sid, suppCodes);
                sid = _sidmap[sid];
                foreach (uint sc in suppCodes) _subsetEncSuppCodes.Add((sc, sid));
            }
        }
        CompleteRanges(_subsetEncCodeRanges, glyph);
        uint size0 = 1 + _subsetEncNumCodes;
        uint size1 = 1 + (2 * (uint)_subsetEncCodeRanges.Count);
        _subsetEncFormat = _subsetEncNumCodes <= 0xFF && size0 < size1 ? 0u : 1u;
    }

    private bool PlanSubsetCharset()
    {
        uint lastSid = Cff1Accelerator.UndefCode - 1;
        _subsetCharsetRanges.Clear();
        uint numGlyphs = _plan.NumOutputGlyphs;
        int k = StartIndex();
        bool notIsCid = !_acc.IsCid;
        for (uint glyph = 1; glyph < numGlyphs; glyph++)
        {
            uint oldGlyph = OldGlyphAt(ref k, glyph);
            uint sid;
            if (_identityCharset)
            {
                sid = glyph;
            }
            else
            {
                sid = _acc.GlyphToSid(oldGlyph);
                if (notIsCid) sid = _sidmap.Add(sid);
            }
            if (sid != lastSid + 1) _subsetCharsetRanges.Add((sid, glyph));
            lastSid = sid;
        }
        CompleteRanges(_subsetCharsetRanges, numGlyphs);

        uint size0 = (numGlyphs - 1) * 2;
        uint format1Ranges = 0;
        foreach ((_, uint g) in _subsetCharsetRanges) format1Ranges += (g / 0x100) + 1;
        uint size1 = format1Ranges * 3;
        uint size2 = (uint)_subsetCharsetRanges.Count * 4;
        uint sizeRanges = Math.Min(size1, size2);
        if (size0 < sizeRanges) _subsetCharsetFormat = 0;
        else if (size1 <= size2) _subsetCharsetFormat = 1;
        else _subsetCharsetFormat = 2;
        return true;
    }

    private void CollectSidsInDicts()
    {
        for (int i = 0; i < Cff1Accelerator.NameCount; i++)
        {
            uint sid = _acc.NameSids[i];
            if (sid != Cff1Accelerator.UndefSid) _topDictModSids[i] = _sidmap.Add(sid);
        }
        if (!_acc.FdArray.IsNull)
            for (uint i = 0; i < _origFdCount; i++)
                if (_fdmap.Has(i)) _sidmap.Add(_acc.FontDicts[(int)i].FontName);
    }

    private int FdOf(uint oldGlyph) => (int)(oldGlyph < _acc.NumGlyphs ? _acc.GetFd(oldGlyph) : 0);

    private bool Create()
    {
        List<(uint New, uint Old)> list = _plan.NewToOldGidList;
        if (list.Count == 0 || list[0].New != 0 || list[0].Old != 0) return false;
        _numGlyphs = _plan.NumOutputGlyphs;
        if (_numGlyphs > 0xFFFF) return false;
        _origFdCount = _acc.FdCount;
        _dropHints = (_plan.Flags & SubsetFlags.NoHinting) != 0;
        _desubroutinize = (_plan.Flags & SubsetFlags.Desubroutinize) != 0;
        _identityCharset = (_plan.Flags & SubsetFlags.CffIdentityCharset) != 0 && _acc.IsCid;
        _minCharstringsOffSize = (_plan.Flags & SubsetFlags.IftbRequirements) != 0 ? 4 : 0;

        _subsetCharset = !_acc.IsPredefCharset || _identityCharset;
        if (!_subsetCharset)
        {
            foreach ((uint n, uint o) in list)
            {
                if (n != o)
                {
                    _subsetCharset = true;
                    break;
                }
            }
        }
        _subsetEncoding = !_acc.IsCid && !_acc.IsPredefEncoding;

        bool needEnc = _subsetEncoding && !_acc.TopDict.HasOp(CffOp.Encoding);
        bool needSet = _subsetCharset && !_acc.TopDict.HasOp(CffOp.Charset);
        if (needEnc) _topDictExtra.Add(new OpStr { Op = CffOp.Encoding });
        if (needSet) _topDictExtra.Add(new OpStr { Op = CffOp.Charset });

        if (!_acc.FdSelect.IsNull)
        {
            if (!CffFdSelectSubset.Plan(_plan, _origFdCount, _t, _acc.FdSelect, _acc.NumGlyphs, out _subsetFdCount, out _fdSelectSize,
                    out _subsetFdSelectFormat, _subsetFdSelectRanges, _fdmap))
                return false;
        }
        else
        {
            _fdmap.Clear();
            _fdmap.Add(0);
        }

        CollectSidsInDicts();
        if (_sidmap.Population > 0x8000) return false;
        if (_subsetCharset && !PlanSubsetCharset()) return false;

        if (_desubroutinize)
        {
            if (!Flatten()) return false;
        }
        else
        {
            if (!SubsetSubrs()) return false;
        }

        if (_subsetEncoding) PlanSubsetEncoding();

        if (!_acc.IsCid)
        {
            _fontDictsMod.Add((null, Cff1Accelerator.UndefSid));
        }
        else
        {
            for (int i = 0; i < _acc.FontDicts.Count; i++)
                if (_fdmap.Has((uint)i)) _fontDictsMod.Add((_acc.FontDicts[i], _sidmap[_acc.FontDicts[i].FontName]));
        }
        _fontDictPrivateInfo = new (uint, int)[_fontDictsMod.Count];

        return !_plan.InError && _subsetCharstrings.Count == _plan.NumOutputGlyphs && _fontDictsMod.Count == _subsetFdCount;
    }

    private bool Flatten()
    {
        uint count = _plan.NumOutputGlyphs;
        byte[][] flat = new byte[count][];
        ref long budget = ref _plan.CffBudget(Cff1CsOpset.GetSubsetBudget(_t.Length));
        StrBuff buff = new();
        for (uint i = 0; i < count; i++)
        {
            if (!_plan.OldGidForNewGid(i, out uint glyph))
            {
                flat[i] = [(byte)CffOp.EndChar];
                continue;
            }
            (int s, int l) = _acc.CharStrings[_t, glyph];
            int fd = FdOf(glyph);
            if (fd >= _acc.FdCount) return false;
            CsEnv env = new(_t, s, l, _acc.GlobalSubrs, _acc.PrivateDicts[fd].LocalSubrs);
            buff.Reset();
            Cff1FlattenOpset op = new(env, buff, _dropHints);
            if (!op.Interpret(ref budget)) return false;
            if (i == 0 && (_plan.Flags & SubsetFlags.NotdefOutline) == 0) op.DropGlyphOutline();
            flat[i] = buff.ToArray();
        }
        _subsetCharstrings = [.. flat];
        _subsetGlobalSubrs = [];
        _subsetLocalSubrs = new List<byte[]>[_origFdCount];
        for (int fd = 0; fd < _origFdCount; fd++) _subsetLocalSubrs[fd] = [];
        return true;
    }

    private bool SubsetSubrs()
    {
        List<(uint New, uint Old)> list = _plan.NewToOldGidList;
        // Font DICTs can share one Subrs INDEX, so the table does not bound the sum of the subroutine
        // counts; over HarfBuzz's limit (sizeof (parsed_cs_str_t) = 40 per subroutine, at most 256
        // bytes per table byte) the subset fails.
        ulong numSubrs = _acc.GlobalSubrs.IsNull ? 0u : (ulong)_acc.GlobalSubrs.Count;
        for (int i = 0; i < _acc.FdCount; i++)
            numSubrs += _acc.PrivateDicts[i].LocalSubrs.IsNull ? 0u : (ulong)_acc.PrivateDicts[i].LocalSubrs.Count;
        if (numSubrs * 40 > (ulong)_t.Length * 256) return false;
        SubrSubsetter ss = new(_plan, _t, (int)_acc.FdCount);
        ss.ParsedCharstrings = new ParsedCsStr[list.Count];
        ss.ParsedGlobalSubrs = NewParsed(_acc.GlobalSubrs);
        ss.ParsedLocalSubrs = new ParsedCsStr[_acc.FdCount][];
        for (int i = 0; i < _acc.FdCount; i++) ss.ParsedLocalSubrs[i] = NewParsed(_acc.PrivateDicts[i].LocalSubrs);

        bool noHinting = (_plan.Flags & SubsetFlags.NoHinting) != 0;
        List<(int, ParsedCsOp)> pendingVsindex = [];
        ref long budget = ref _plan.CffBudget(Cff1CsOpset.GetSubsetBudget(_t.Length));
        for (int i = 0; i < list.Count; i++)
        {
            uint oldGlyph = list[i].Old;
            (int s, int l) = _acc.CharStrings[_t, oldGlyph];
            int fd = FdOf(oldGlyph);
            if (fd >= _acc.FdCount) return false;
            CsEnv env = new(_t, s, l, _acc.GlobalSubrs, _acc.PrivateDicts[fd].LocalSubrs);
            ParsedCsStr cs = ss.ParsedCharstrings[i] = new ParsedCsStr();
            // Tokens coalesce when hints are not analyzed (not dropping hints, not populating the accelerator).
            SubrSubsetParam param = new(cs, ss.ParsedGlobalSubrs, ss.ParsedLocalSubrs[fd], ss.GlobalClosure, ss.LocalClosures[fd], noHinting,
                coalesce: !noHinting && !_plan.AttachAcceleratorData);
            Cff1SubrSubsetOpset op = new(env, param);
            if (!op.Interpret(ref budget)) return false;
            op.CompleteParsedStr(cs);
            if (noHinting) ss.DropHintsForGlyph(cs, param, pendingVsindex, i);
        }
        foreach ((int g, ParsedCsOp o) in pendingVsindex)
            if (o.Hinting) ss.ParsedCharstrings[g].PrefixDropped = true;

        if (noHinting) ss.ClosureSubroutines(FdOf);
        ss.CreateRemaps();

        bool copy = CanCopyPrograms() && ss.GlobalRemap.Map.Population == _acc.GlobalSubrs.Count;
        if (copy)
        {
            for (uint fd = 0; fd < _origFdCount; fd++)
            {
                if (_fdmap.Has(fd) && ss.LocalRemaps[fd].Map.Population != (_acc.PrivateDicts[fd].LocalSubrs.IsNull ? 0 : _acc.PrivateDicts[fd].LocalSubrs.Count))
                {
                    copy = false;
                    break;
                }
            }
        }
        if (copy) return CopyPrograms();

        if (!EncodeCharstrings(ss)) return false;
        _subsetGlobalSubrs = [];
        if (!ss.EncodeSubrs(ss.ParsedGlobalSubrs, ss.GlobalRemap, 0, _subsetGlobalSubrs)) return false;
        _subsetLocalSubrs = new List<byte[]>[_origFdCount];
        for (int fd = 0; fd < _origFdCount; fd++)
        {
            _subsetLocalSubrs[fd] = [];
            if (_fdmap.Has((uint)fd) && !ss.EncodeSubrs(ss.ParsedLocalSubrs[fd], ss.LocalRemaps[fd], fd, _subsetLocalSubrs[fd])) return false;
        }
        return true;
    }

    private static ParsedCsStr[] NewParsed(CffIndex subrs)
    {
        int n = subrs.IsNull ? 0 : (int)subrs.Count;
        ParsedCsStr[] r = new ParsedCsStr[n];
        for (int i = 0; i < n; i++) r[i] = new ParsedCsStr();
        return r;
    }

    private bool EncodeCharstrings(SubrSubsetter ss)
    {
        uint numGlyphs = _plan.NumOutputGlyphs;
        byte[][] buff = new byte[numGlyphs][];
        byte[] endchar = [(byte)CffOp.EndChar];
        uint last = 0;
        List<(uint New, uint Old)> list = _plan.NewToOldGidList;
        StrBuff b = new();
        for (int i = 0; i < list.Count; i++)
        {
            (uint gid, uint oldGlyph) = list[i];
            for (; last < gid; last++) buff[last] = endchar;
            last++;
            if (gid == 0 && (_plan.Flags & SubsetFlags.NotdefOutline) == 0)
            {
                b.Reset();
                ParsedCsStr str = ss.ParsedCharstrings[i];
                if (str.HasPrefix) b.EncodeNumCs(str.PrefixNum);
                b.EncodeOp(CffOp.EndChar);
                buff[gid] = b.ToArray();
                continue;
            }
            int fd = FdOf(oldGlyph);
            if (fd >= _acc.FdCount) return false;
            if (!ss.EncodeStr(ss.ParsedCharstrings[i], fd, b)) return false;
            buff[gid] = b.ToArray();
        }
        for (; last < numGlyphs; last++) buff[last] = endchar;
        _subsetCharstrings = [.. buff];
        return true;
    }

    private bool CanCopyPrograms()
    {
        List<(uint New, uint Old)> list = _plan.NewToOldGidList;
        if (_dropHints || _desubroutinize || (_plan.Flags & SubsetFlags.NotdefOutline) == 0 || _numGlyphs != _acc.NumGlyphs ||
            list.Count != _numGlyphs)
            return false;
        foreach ((uint n, uint o) in list)
            if (n != o) return false;
        return true;
    }

    private List<byte[]> CopyIndex(CffIndex index)
    {
        List<byte[]> r = [];
        if (index.IsNull) return r;
        for (uint i = 0; i < index.Count; i++)
        {
            (int s, int l) = index[_t, i];
            r.Add(_t.AsSpan(s, l).ToArray());
        }
        return r;
    }

    private bool CopyPrograms()
    {
        _subsetCharstrings = CopyIndex(_acc.CharStrings);
        _subsetGlobalSubrs = CopyIndex(_acc.GlobalSubrs);
        _subsetLocalSubrs = new List<byte[]>[_origFdCount];
        for (uint fd = 0; fd < _origFdCount; fd++)
            _subsetLocalSubrs[fd] = _fdmap.Has(fd) ? CopyIndex(_acc.PrivateDicts[fd].LocalSubrs) : [];
        return true;
    }

    // ---- serialization ----

    private bool Serialize(Serializer c)
    {
        // CharStrings first so that it packs last.
        c.Push();
        long total = CffDict.IndexTotalSize(_subsetCharstrings, 2, _minCharstringsOffSize);
        if (!c.StartZerocopy((int)Math.Min(total, int.MaxValue))) return false;
        if (!CffDict.SerializeIndex(c, _subsetCharstrings, 2, _minCharstringsOffSize))
        {
            c.PopDiscard();
            return false;
        }
        _charStringsLink = c.PopPack(false);

        for (int i = _acc.PrivateDicts.Length - 1; i >= 0; i--)
        {
            if (!_fdmap.Has((uint)i)) continue;
            int subrsLink = 0;
            if (_subsetLocalSubrs[i].Count > 0)
            {
                c.Push();
                if (CffDict.SerializeIndex(c, _subsetLocalSubrs[i])) subrsLink = c.PopPack();
                else
                {
                    c.PopDiscard();
                    return false;
                }
            }
            c.Push();
            int start = c.Head;
            if (SerializePrivate(c, _acc.PrivateDicts[i], subrsLink))
            {
                uint fd = _fdmap[(uint)i];
                uint size = (uint)(c.Head - start);
                _fontDictPrivateInfo[fd] = (size, c.PopPack());
            }
            else
            {
                c.PopDiscard();
                return false;
            }
        }

        if (!_acc.IsCid) _privateDictInfo = _fontDictPrivateInfo[0];

        if (!_acc.FdArray.IsNull)
        {
            c.Push();
            if (SerializeFdArray(c)) _fdArrayLink = c.PopPack(false);
            else
            {
                c.PopDiscard();
                return false;
            }
        }

        if (!_acc.FdSelect.IsNull)
        {
            c.Push();
            if (CffFdSelectSubset.Serialize(c, _numGlyphs, _subsetFdSelectFormat, _fdSelectSize, _subsetFdSelectRanges)) _fdSelectLink = c.PopPack();
            else
            {
                c.PopDiscard();
                return false;
            }
        }

        if (_subsetCharset)
        {
            c.Push();
            if (SerializeCharset(c)) _charsetLink = c.PopPack();
            else
            {
                c.PopDiscard();
                return false;
            }
        }

        if (_subsetEncoding)
        {
            c.Push();
            if (SerializeEncoding(c)) _encodingLink = c.PopPack();
            else
            {
                c.PopDiscard();
                return false;
            }
        }

        c.Push();
        if (CffDict.SerializeIndex(c, _subsetGlobalSubrs)) c.PopPack(false);
        else
        {
            c.PopDiscard();
            return false;
        }

        c.Push();
        if (SerializeStringIndex(c)) c.PopPack();
        else
        {
            c.PopDiscard();
            return false;
        }

        int hdr = c.AllocateSize(4);
        if (hdr < 0) return false;
        c.PutU8(hdr, 1);
        c.PutU8(hdr + 1, 0);
        c.PutU8(hdr + 2, 4);
        c.PutU8(hdr + 3, 4);

        int nameSize = _acc.NameIndex.Size(_t);
        if (c.Embed(_t.AsSpan(_acc.NameIndex.Offset, nameSize)) < 0) return false;

        c.Push();
        int topStart = c.Head;
        int topSize;
        if (SerializeTopDict(c))
        {
            topSize = c.Head - topStart;
            c.PopPack(false);
        }
        else
        {
            c.PopDiscard();
            return false;
        }
        return CffDict.SerializeIndexHeader(c, [topSize], topSize);
    }

    private bool SerializePrivate(Serializer c, Cff1PrivateDict priv, int subrsLink)
    {
        foreach (OpStr op in priv.Dict.Values)
        {
            if (_dropHints && CffOp.IsHintOp(op.Op)) continue;
            if (op.Op == CffOp.Subrs)
            {
                if (_desubroutinize || subrsLink == 0) continue;
                if (!CffDict.SerializeLink2Op(c, op.Op, subrsLink)) return false;
                continue;
            }
            if (!CffDict.CopyOpStr(c, _t, op)) return false;
        }
        return true;
    }

    private bool SerializeFdArray(Serializer c)
    {
        List<int> sizes = [];
        c.Push();
        int dataBase = c.Head;
        for (int fd = 0; fd < _fontDictsMod.Count; fd++)
        {
            int start = c.Head;
            (Cff1FontDict? b, uint fontName) = _fontDictsMod[fd];
            if (b is not null)
            {
                foreach (OpStr op in b.Dict.Values)
                {
                    if (op.Op == CffOp.FontName)
                    {
                        CffDict.SerializeInt2Op(c, op.Op, fontName);
                    }
                    else if (op.Op == CffOp.Private)
                    {
                        (uint size, int link) = _fontDictPrivateInfo[fd];
                        if (CffDict.SerializeInt2(c, size)) CffDict.SerializeLink4Op(c, op.Op, link, Whence.Absolute);
                    }
                    else
                    {
                        CffDict.CopyOpStr(c, _t, op);
                    }
                }
            }
            sizes.Add(c.Head - start);
        }
        int dataSize = c.Head - dataBase;
        c.PopPack(false);
        return CffDict.SerializeIndexHeader(c, sizes, dataSize);
    }

    private bool SerializeCharset(Serializer c)
    {
        int p = c.AllocateSize(1);
        if (p < 0) return false;
        c.PutU8(p, _subsetCharsetFormat);
        switch (_subsetCharsetFormat)
        {
            case 0:
            {
                int q = c.AllocateSize((_numGlyphs - 1) * 2L, false);
                if (q < 0) return false;
                int glyph = 0;
                foreach ((uint code, uint nLeft) in _subsetCharsetRanges)
                {
                    uint sid = code;
                    for (int left = (int)nLeft; left >= 0; left--) c.PutU16(q + (glyph++ * 2), sid++);
                }
                break;
            }
            case 1:
            {
                uint n = 0;
                foreach ((_, uint g) in _subsetCharsetRanges) n += (g / 0x100) + 1;
                int q = c.AllocateSize(n * 3L, false);
                if (q < 0) return false;
                foreach ((uint code, uint nLeft) in _subsetCharsetRanges)
                {
                    uint sid = code, left = nLeft;
                    while (true)
                    {
                        uint chunk = Math.Min(left, 0xFFu);
                        c.PutU16(q, sid);
                        c.PutU8(q + 2, chunk);
                        q += 3;
                        if (left <= 0xFF) break;
                        sid += 0x100;
                        left -= 0x100;
                    }
                }
                break;
            }
            case 2:
            {
                int q = c.AllocateSize(_subsetCharsetRanges.Count * 4L, false);
                if (q < 0) return false;
                uint all = 0;
                foreach ((uint code, uint nLeft) in _subsetCharsetRanges)
                {
                    all |= nLeft;
                    c.PutU16(q, code);
                    c.PutU16(q + 2, nLeft);
                    q += 4;
                }
                if (all > 0xFFFF) return false;
                break;
            }
        }
        return true;
    }

    private bool SerializeEncoding(Serializer c)
    {
        int p = c.AllocateSize(1);
        if (p < 0) return false;
        c.PutU8(p, _subsetEncFormat | (_subsetEncSuppCodes.Count > 0 ? 0x80u : 0));
        if (_subsetEncFormat == 0)
        {
            int q = c.AllocateSize(1 + _subsetEncNumCodes);
            if (q < 0) return false;
            c.PutU8(q, _subsetEncNumCodes);
            uint glyph = 0;
            foreach ((uint code0, uint nLeft) in _subsetEncCodeRanges)
            {
                uint code = code0;
                for (int left = (int)nLeft; left >= 0; left--) c.PutU8(q + 1 + (int)glyph++, code++);
                if (!(glyph <= 0x100 && code <= 0x100)) return false;
            }
        }
        else
        {
            if (_subsetEncCodeRanges.Count > 0xFF)
            {
                c.Err(SerializeError.Other);
                return false;
            }
            int q = c.AllocateSize(1 + (2 * _subsetEncCodeRanges.Count));
            if (q < 0) return false;
            c.PutU8(q, (uint)_subsetEncCodeRanges.Count);
            int r = q + 1;
            foreach ((uint code, uint nLeft) in _subsetEncCodeRanges)
            {
                if (!(code <= 0xFF && nLeft <= 0xFF)) return false;
                c.PutU8(r, code);
                c.PutU8(r + 1, nLeft);
                r += 2;
            }
        }
        if (_subsetEncSuppCodes.Count > 0)
        {
            int s = c.AllocateSize(1 + (3 * _subsetEncSuppCodes.Count));
            if (s < 0) return false;
            c.PutU8(s, (uint)_subsetEncSuppCodes.Count);
            int r = s + 1;
            foreach ((uint code, uint sid) in _subsetEncSuppCodes)
            {
                c.PutU8(r, code);
                c.PutU16(r + 1, sid);
                r += 3;
            }
        }
        return true;
    }

    private bool SerializeStringIndex(Serializer c)
    {
        if (_acc.StringIndex.Count == 0 || _sidmap.Vector.Count == 0)
        {
            int p = c.AllocateSize(2);
            if (p < 0) return false;
            c.PutU16(p, 0);
            return true;
        }
        List<byte[]> items = [];
        foreach (uint sid in _sidmap.Vector)
        {
            (int s, int l) = _acc.StringIndex[_t, sid];
            items.Add(_t.AsSpan(s, l).ToArray());
        }
        return CffDict.SerializeIndex(c, items);
    }

    private bool SerializeTopDict(Serializer c)
    {
        int count = _acc.TopDict.Values.Count + _topDictExtra.Count;
        for (int i = 0; i < count; i++)
        {
            OpStr op = i < _acc.TopDict.Values.Count ? _acc.TopDict.Values[i] : _topDictExtra[i - _acc.TopDict.Values.Count];
            if (!SerializeTopDictOp(c, op)) return false;
        }
        return true;
    }

    private bool SerializeTopDictOp(Serializer c, OpStr op)
    {
        uint o = op.Op;
        if (o == CffOp.Charset && _charsetLink != 0) return CffDict.SerializeLink4Op(c, o, _charsetLink, Whence.Absolute);
        if (o == CffOp.Encoding && _encodingLink != 0) return CffDict.SerializeLink4Op(c, o, _encodingLink, Whence.Absolute);
        if (o == CffOp.Charset || o == CffOp.Encoding) return FallBack(c, op);
        if (o == CffOp.Private)
            return CffDict.SerializeInt2(c, _privateDictInfo.Size) && CffDict.SerializeLink4Op(c, o, _privateDictInfo.Link, Whence.Absolute);
        if (o == CffOp.Version || o == CffOp.Notice || o == CffOp.Copyright || o == CffOp.FullName || o == CffOp.FamilyName ||
            o == CffOp.Weight || o == CffOp.PostScript || o == CffOp.BaseFontName || o == CffOp.FontName)
            return CffDict.SerializeInt2Op(c, o, _topDictModSids[Cff1Accelerator.NameOpToIndex(o)]);
        if (o == CffOp.Ros)
        {
            if (!(op.Length >= op.LastArgOffset + 3)) return false;
            OpStr supp = new() { Op = o, Start = op.Start + op.LastArgOffset, Length = op.Length - op.LastArgOffset };
            return CffDict.SerializeInt2(c, _topDictModSids[Cff1Accelerator.Registry]) &&
                   CffDict.SerializeInt2(c, _topDictModSids[Cff1Accelerator.Ordering]) &&
                   CffDict.CopyOpStr(c, _t, supp);
        }
        return FallBack(c, op);
    }

    private bool FallBack(Serializer c, OpStr op)
    {
        if (op.Op == CffOp.CharStrings) return CffDict.SerializeLink4Op(c, op.Op, _charStringsLink, Whence.Absolute);
        if (op.Op == CffOp.FdArray) return CffDict.SerializeLink4Op(c, op.Op, _fdArrayLink, Whence.Absolute);
        if (op.Op == CffOp.FdSelect) return CffDict.SerializeLink4Op(c, op.Op, _fdSelectLink, Whence.Absolute);
        return CffDict.CopyOpStr(c, _t, op);
    }
}
