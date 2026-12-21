// Port of hb-ot-cff1-table.{hh,cc} (accelerator_t: sanitize-time checks, charset, FDSelect, private
// DICTs, std_code_to_glyph, glyph names, get_extents and get_path with seac) and hb-cff1-interp-cs.hh.
// The charstrings run on the shared interpreter in Cff2.cs in its CFF mode.
using HarfBuzz.OT.Var;

namespace HarfBuzz.OT;

internal sealed class Cff1
{
    private const long GlyphBudget = 1L << 24; // HB_BUDGET_GLYPH
    private const int MaxCallLimit = 10; // kMaxCallLimit
    private const int ArgStackSize = 513;
    private const uint UndefSid = 0xFFFFFFFF; // CFF_UNDEF_SID
    private const int StdStringCount = 391; // cff1_std_strings_length
    private const int IsoAdobeCharset = 0, ExpertCharset = 1, ExpertSubsetCharset = 2;

    private readonly ReadOnlyMemory<byte> _table;
    private readonly int _charStrings, _globalSubrs, _stringIndex, _charset, _fdSelect;
    private readonly int _charsetOffset;
    private readonly int[] _localSubrs = [];
    private ushort[]? _stdCodeToGlyph;
    private Dictionary<string, uint>? _names;

    /// <summary><c>num_glyphs</c>: the CharStrings count (equal to the face's glyph count).</summary>
    public int GlyphCount { get; }

    /// <summary><c>is_valid</c>: the table passed the accelerator's checks.</summary>
    public bool IsValid { get; }

    /// <summary><c>is_CID</c>: the Top DICT has a ROS operator.</summary>
    public bool IsCid { get; }

    public Cff1(Face face)
    {
        _table = face.ReferenceTable(new Tag(OtTags.Cff));
        ReadOnlySpan<byte> t = _table.Span;
        uint numGlyphs = (uint)face.GlyphCount;
        // cff1::sanitize: the header (4 bytes), major version 1.
        if (t.Length < 4 || t[0] != 1)
        {
            return;
        }
        int nameIndex = t[2];
        if (IndexOrNull(t, nameIndex) == 0)
        {
            return;
        }
        int topDictIndex = IndexOrNull(t, nameIndex + IndexSize(t, nameIndex));
        if (topDictIndex == 0 || R.U16(t, topDictIndex) == 0)
        {
            return;
        }
        var top = new TopDict();
        if (!Cff2.TryIndexItem(t, topDictIndex, 0, out int topStart, out int topLength, 2)
            || !Cff2.ParseDict(t.Slice(topStart, topLength), ref top) || top.Error)
        {
            return;
        }
        IsCid = top.IsCid;
        _charsetOffset = top.Charset;
        if (top.Charset > ExpertSubsetCharset)
        {
            // Charset::sanitize
            _charset = top.Charset;
            if (!SanitizeCharset(t, _charset, numGlyphs))
            {
                return;
            }
        }
        int fdCount = 1;
        int fdArray = 0;
        if (IsCid)
        {
            fdArray = IndexOrNull(t, top.FdArray);
            uint fds = fdArray != 0 ? R.U16(t, fdArray) : 0u;
            _fdSelect = top.FdSelect > 0 && SanitizeFdSelect(t, top.FdSelect, fds, numGlyphs) ? top.FdSelect : 0;
            if (fdArray == 0 || _fdSelect == 0)
            {
                return;
            }
            fdCount = (int)fds;
            if (_charset == 0)
            {
                return;
            }
        }
        else if (top.Encoding > 1 && !SanitizeEncoding(t, top.Encoding))
        {
            return;
        }
        _stringIndex = IndexOrNull(t, topDictIndex + IndexSize(t, topDictIndex));
        if (_stringIndex == 0)
        {
            return;
        }
        _globalSubrs = IndexOrNull(t, _stringIndex + IndexSize(t, _stringIndex));
        _charStrings = IndexOrNull(t, top.CharStrings);
        if (_charStrings == 0)
        {
            return;
        }
        GlyphCount = R.U16(t, _charStrings);
        if ((uint)GlyphCount != numGlyphs)
        {
            return;
        }
        _localSubrs = new int[fdCount];
        for (int i = 0; i < fdCount; i++)
        {
            long privOffset, privSize;
            if (IsCid)
            {
                var font = new FontDict();
                if (!Cff2.TryIndexItem(t, fdArray, (uint)i, out int start, out int length, 2)
                    || !Cff2.ParseDict(t.Slice(start, length), ref font) || font.Error)
                {
                    return;
                }
                (privOffset, privSize) = (font.PrivateOffset, font.PrivateSize);
            }
            else
            {
                (privOffset, privSize) = (top.PrivateOffset, top.PrivateSize);
            }
            // StructAtOffsetOrNull<UnsizedByteStr> (cff, offset, sc, size)
            bool havePriv = privOffset != 0 && privOffset > 0 && privOffset <= t.Length && privOffset + privSize <= t.Length;
            if (privSize != 0 && !havePriv)
            {
                return;
            }
            ReadOnlySpan<byte> priv = havePriv ? t.Slice((int)privOffset, (int)privSize) : default;
            var pd = new PrivDict();
            if (!Cff2.ParseDict(priv, ref pd) || pd.Error)
            {
                return;
            }
            // localSubrs: StructAtOffsetOrNull<CFF1Subrs> (&privDictStr, subrsOffset)
            _localSubrs[i] = havePriv && pd.Subrs != 0 ? IndexOrNull(t, privOffset + pd.Subrs) : 0;
        }
        IsValid = true;
    }

    /// <summary>
    /// <c>get_charstrings_data</c> (hb-subset-table-cff.cc): the raw charstring of <paramref name="glyph"/>, empty when
    /// the accelerator is invalid or the glyph has none.
    /// </summary>
    internal ReadOnlyMemory<byte> CharStringData(uint glyph) =>
        IsValid && Cff2.TryIndexItem(_table.Span, _charStrings, glyph, out int start, out int length, 2) && length > 0
            ? _table.Slice(start, length)
            : default;

    /// <summary><c>get_charstrings_index</c>: the raw CharStrings INDEX, empty when the accelerator is invalid.</summary>
    internal ReadOnlyMemory<byte> CharStringsIndex() =>
        IsValid ? _table.Slice(_charStrings, Math.Min(IndexSize(_table.Span, _charStrings), _table.Length - _charStrings)) : default;

    // ---- INDEX (CFF1Index: 16-bit count).

    /// <summary><c>StructAtOffsetOrNull&lt;CFF1Index&gt;</c>: the INDEX at <paramref name="o"/> if it sanitizes, else 0.</summary>
    private static int IndexOrNull(ReadOnlySpan<byte> t, long o)
    {
        if (o <= 0 || o > int.MaxValue || !R.Has(t, (int)o, 2))
        {
            return 0;
        }
        int at = (int)o;
        uint count = R.U16(t, at);
        if (count == 0)
        {
            return at;
        }
        if (!R.Has(t, at + 2, 1))
        {
            return 0;
        }
        int offSize = t[at + 2];
        if (offSize is < 1 or > 4 || !R.Has(t, at + 3, (long)offSize * (count + 1)))
        {
            return 0;
        }
        long dataBase = at + 2 + ((long)offSize * (count + 1));
        return dataBase + LastOffset(t, at) <= t.Length ? at : 0;
    }

    private static uint LastOffset(ReadOnlySpan<byte> t, int index)
    {
        uint count = R.U16(t, index);
        int offSize = t[index + 2];
        int p = index + 3 + (int)(count * (uint)offSize);
        return offSize switch
        {
            1 => R.U8(t, p),
            2 => R.U16(t, p),
            3 => R.U24(t, p),
            _ => R.U32(t, p),
        };
    }

    /// <summary><c>CFFIndex::get_size</c>.</summary>
    private static int IndexSize(ReadOnlySpan<byte> t, int index)
    {
        uint count = R.U16(t, index);
        if (count == 0)
        {
            return 2;
        }
        // offset_at (count) - 1 is unsigned: a last offset of 0 makes the size wrap past the table (as on 64-bit).
        long size = 2 + 1 + ((long)t[index + 2] * (count + 1)) + (uint)(LastOffset(t, index) - 1);
        return (int)Math.Min(size, int.MaxValue / 2);
    }

    // ---- Charset, Encoding, FDSelect.

    internal static bool SanitizeCharset(ReadOnlySpan<byte> t, int o, uint numGlyphs)
    {
        if (!R.Has(t, o, 1))
        {
            return false;
        }
        switch (t[o])
        {
            case 0:
                return numGlyphs != 0 && R.Has(t, o + 1, (numGlyphs - 1L) * 2);
            case 1 or 2:
            {
                int rangeSize = t[o] == 1 ? 3 : 4;
                long glyphs = (long)numGlyphs - 1;
                if (glyphs < 0)
                {
                    return false; // num_glyphs-- wraps: the ranges cannot cover it
                }
                long p = o + 1;
                while (glyphs > 0)
                {
                    if (!R.Has(t, (int)Math.Min(p, int.MaxValue), rangeSize))
                    {
                        return false;
                    }
                    long nLeft = rangeSize == 3 ? t[(int)p + 2] : R.U16(t, (int)p + 2);
                    if (glyphs < nLeft + 1)
                    {
                        return false;
                    }
                    glyphs -= nLeft + 1;
                    p += rangeSize;
                }
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary><c>Encoding::sanitize</c>.</summary>
    internal static bool SanitizeEncoding(ReadOnlySpan<byte> t, int o)
    {
        if (!R.Has(t, o, 1))
        {
            return false;
        }
        int format = t[o];
        long end;
        switch (format & 0x7F)
        {
            case 0:
            {
                if (!R.Has(t, o + 1, 1) || !R.Has(t, o + 2, t[o + 1]))
                {
                    return false;
                }
                end = o + 2L + t[o + 1];
                if ((format & 0x80) != 0 && t[o + 1] == 0)
                {
                    return false; // the supplement would follow codes[-1]
                }
                break;
            }
            case 1:
            {
                if (!R.Has(t, o + 1, 1) || !R.Has(t, o + 2, t[o + 1] * 2L))
                {
                    return false;
                }
                end = o + 2L + (t[o + 1] * 2L);
                if ((format & 0x80) != 0 && t[o + 1] == 0)
                {
                    return false;
                }
                break;
            }
            default:
                return false;
        }
        if ((format & 0x80) == 0)
        {
            return true;
        }
        // CFF1SuppEncData: count, then (code, SID) records.
        return R.Has(t, (int)end, 1) && R.Has(t, (int)end + 1, t[(int)end] * 3L);
    }

    /// <summary><c>CFF1FDSelect::sanitize</c>: formats 0 and 3.</summary>
    internal static bool SanitizeFdSelect(ReadOnlySpan<byte> t, int o, uint fdCount, uint numGlyphs)
    {
        if (!R.Has(t, o, 1))
        {
            return false;
        }
        switch (t[o])
        {
            case 0:
                return R.Has(t, o + 1, numGlyphs);
            case 3:
            {
                if (!R.Has(t, o + 1, 2))
                {
                    return false;
                }
                uint n = R.U16(t, o + 1);
                int ranges = o + 3;
                if (!R.Has(t, ranges, n * 3L))
                {
                    return false;
                }
                for (uint i = 0; i < n; i++)
                {
                    int r = ranges + (int)(i * 3);
                    if (R.U16(t, r) >= numGlyphs || t[r + 2] >= fdCount)
                    {
                        return false;
                    }
                }
                if (n == 0 || R.U16(t, ranges) != 0)
                {
                    return false;
                }
                for (uint i = 1; i < n; i++)
                {
                    int r = ranges + (int)(i * 3);
                    if (R.U16(t, r - 3) >= R.U16(t, r))
                    {
                        return false;
                    }
                }
                int sentinel = ranges + (int)(n * 3);
                if (!R.Has(t, sentinel, 2))
                {
                    return false;
                }
                uint s = R.U16(t, sentinel);
                return s > R.U16(t, sentinel - 3) && s <= numGlyphs && s >= numGlyphs;
            }
            default:
                return false;
        }
    }

    private uint GetFd(ReadOnlySpan<byte> t, uint glyph)
    {
        if (_fdSelect == 0)
        {
            return 0;
        }
        int o = _fdSelect;
        if (t[o] == 0)
        {
            return R.U8(t, o + 1 + (int)glyph);
        }
        // FDSelect3::get_fd: hb_bsearch over the first n - 1 ranges.
        uint n = R.U16(t, o + 1);
        int ranges = o + 3;
        long lo = 0, hi = (long)n - 2;
        while (lo <= hi)
        {
            long mid = (lo + hi) >>> 1;
            int r = ranges + (int)(mid * 3);
            if (glyph < R.U16(t, r))
            {
                hi = mid - 1;
            }
            else if (glyph >= R.U16(t, r + 3))
            {
                lo = mid + 1;
            }
            else
            {
                return t[r + 2];
            }
        }
        return t[ranges + (int)((n - 1) * 3) + 2];
    }

    /// <summary><c>lookup_sid</c> / <c>glyph_to_sid</c>: the glyph's SID from the charset or a predefined one.</summary>
    private uint GlyphToSid(ReadOnlySpan<byte> t, uint glyph)
    {
        if (_charset == 0)
        {
            return _charsetOffset switch
            {
                IsoAdobeCharset => glyph <= 228 ? glyph : 0u,
                ExpertCharset => glyph < (uint)ExpertCharsetToSid.Length ? ExpertCharsetToSid[(int)glyph] : 0u,
                ExpertSubsetCharset => glyph < (uint)ExpertSubsetCharsetToSid.Length ? ExpertSubsetCharsetToSid[(int)glyph] : 0u,
                _ => 0u,
            };
        }
        if (glyph >= (uint)GlyphCount || glyph == 0)
        {
            return 0;
        }
        int o = _charset;
        if (t[o] == 0)
        {
            return R.U16(t, o + 1 + (((int)glyph - 1) * 2));
        }
        int rangeSize = t[o] == 1 ? 3 : 4;
        uint g = glyph - 1;
        for (int p = o + 1; ; p += rangeSize)
        {
            uint nLeft = rangeSize == 3 ? R.U8(t, p + 2) : R.U16(t, p + 2);
            if (g <= nLeft)
            {
                return R.U16(t, p) + g;
            }
            g -= nLeft + 1;
        }
    }

    /// <summary><c>std_code_to_glyph</c>: the glyph of a StandardEncoding code (seac components).</summary>
    public uint StdCodeToGlyph(long code)
    {
        uint sid = (ulong)code < (ulong)StandardEncodingToSid.Length ? StandardEncodingToSid[(int)code] : UndefSid;
        if (sid == UndefSid)
        {
            return 0;
        }
        if (_charset != 0)
        {
            return StdCodeToGlyphTable()[(int)code];
        }
        return _charsetOffset == IsoAdobeCharset && code <= 228 ? sid : 0u;
    }

    private ushort[] StdCodeToGlyphTable()
    {
        ushort[]? table = Volatile.Read(ref _stdCodeToGlyph);
        if (table is not null)
        {
            return table;
        }
        // The first glyph carrying each StandardEncoding SID, as Charset::get_glyph () finds it.
        table = new ushort[256];
        ReadOnlySpan<byte> t = _table.Span;
        for (uint glyph = 1; glyph < (uint)GlyphCount; glyph++)
        {
            uint sid = GlyphToSid(t, glyph);
            if (sid == 0)
            {
                continue;
            }
            uint code = sid < (uint)StandardEncodingToCode.Length ? StandardEncodingToCode[(int)sid] : 0u;
            if (code != 0 && code < 256 && StandardEncodingToSid[(int)code] == sid && table[code] == 0)
            {
                table[code] = (ushort)glyph;
            }
        }
        return Interlocked.CompareExchange(ref _stdCodeToGlyph, table, null) ?? table;
    }

    // ---- Glyph names.

    /// <summary><c>cff1::accelerator_t::get_glyph_name</c>.</summary>
    public string? GetGlyphName(uint glyph)
    {
        if (!IsValid || IsCid || glyph >= (uint)GlyphCount)
        {
            return null;
        }
        ReadOnlySpan<byte> t = _table.Span;
        ReadOnlySpan<byte> name = SidName(t, GlyphToSid(t, glyph), out string? std);
        if (std is not null)
        {
            return std;
        }
        return name.IsEmpty ? null : System.Text.Encoding.Latin1.GetString(name);
    }

    private ReadOnlySpan<byte> SidName(ReadOnlySpan<byte> t, uint sid, out string? std)
    {
        std = null;
        if (sid < StdStringCount)
        {
            std = StaticTables.CffStandardStrings[sid];
            return default;
        }
        return Cff2.IndexItem(t, _stringIndex, sid - StdStringCount, 2);
    }

    /// <summary><c>cff1::accelerator_t::get_glyph_from_name</c>: the first glyph with the name.</summary>
    public bool TryGetGlyphFromName(ReadOnlySpan<char> name, out uint glyph)
    {
        glyph = 0;
        if (!IsValid || IsCid || name.IsEmpty)
        {
            return false;
        }
        Dictionary<string, uint>? names = Volatile.Read(ref _names);
        if (names is null)
        {
            names = new Dictionary<string, uint>(StringComparer.Ordinal);
            ReadOnlySpan<byte> t = _table.Span;
            for (uint g = 0; g < (uint)GlyphCount; g++)
            {
                ReadOnlySpan<byte> bytes = SidName(t, GlyphToSid(t, g), out string? std);
                names.TryAdd(std ?? System.Text.Encoding.Latin1.GetString(bytes), g);
            }
            names = Interlocked.CompareExchange(ref _names, names, null) ?? names;
        }
        return names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out glyph);
    }

    // ---- Charstrings.

    private void Setup(ref Cff2.CsEnv env, ReadOnlySpan<byte> t, uint glyph, bool inSeac)
    {
        uint fd = GetFd(t, glyph);
        int local = fd < (uint)_localSubrs.Length ? _localSubrs[fd] : 0;
        env.T = t;
        env.Cff1 = true;
        env.CountSize = 2;
        env.InSeac = inSeac;
        env.GlobalSubrs = _globalSubrs;
        env.LocalSubrs = local;
        env.GlobalBias = Cff2.Bias(Cff2.IndexCount(t, _globalSubrs, 2));
        env.LocalBias = Cff2.Bias(Cff2.IndexCount(t, local, 2));
        Cff2.TryIndexItem(t, _charStrings, glyph, out int start, out int length, 2);
        env.Str = R.Slice(t, start, length);
        env.StrStart = start;
    }

    private bool Run<TParam>(uint glyph, bool inSeac, ref TParam param, ref long budget)
        where TParam : Cff2.IPathParam, allows ref struct
    {
        ReadOnlySpan<byte> t = _table.Span;
        double[] argArray = System.Buffers.ArrayPool<double>.Shared.Rent(ArgStackSize);
        (int, int, int)[] callArray = System.Buffers.ArrayPool<(int, int, int)>.Shared.Rent(MaxCallLimit);
        try
        {
            var env = new Cff2.CsEnv { Args = argArray.AsSpan(0, ArgStackSize), Budget = budget };
            long startBudget = budget;
            Setup(ref env, t, glyph, inSeac);
            bool ok = Cff2.RunCharstring(ref env, ref param, callArray.AsSpan(0, MaxCallLimit));
            // The caller's budget is live: the outline sink may have charged it meanwhile, so apply
            // what the charstring spent rather than overwrite it.
            budget += env.Budget - startBudget;
            return ok;
        }
        finally
        {
            System.Buffers.ArrayPool<double>.Shared.Return(argArray);
            System.Buffers.ArrayPool<(int, int, int)>.Shared.Return(callArray);
        }
    }

    /// <summary><c>bounds_t</c>.</summary>
    private struct Bounds
    {
        public double MinX, MinY, MaxX, MaxY;

        public static Bounds Init() => new() { MinX = int.MaxValue, MinY = int.MaxValue, MaxX = int.MinValue, MaxY = int.MinValue };

        public void Update(double x, double y)
        {
            if (x < MinX) MinX = x;
            if (x > MaxX) MaxX = x;
            if (y < MinY) MinY = y;
            if (y > MaxY) MaxY = y;
        }

        public readonly bool Empty => MinX >= MaxX || MinY >= MaxY;

        public void Merge(in Bounds b)
        {
            if (Empty)
            {
                this = b;
            }
            else if (!b.Empty)
            {
                if (b.MinX < MinX) MinX = b.MinX;
                if (b.MaxX > MaxX) MaxX = b.MaxX;
                if (b.MinY < MinY) MinY = b.MinY;
                if (b.MaxY > MaxY) MaxY = b.MaxY;
            }
        }

        public void Offset(double dx, double dy)
        {
            if (!Empty)
            {
                MinX += dx;
                MaxX += dx;
                MinY += dy;
                MaxY += dy;
            }
        }
    }

    /// <summary><c>cff1_extents_param_t</c> with <c>cff1_path_procs_extents_t</c> and <c>cff1_cs_opset_extents_t</c>.</summary>
    private struct ExtentsParam(Cff1 cff) : Cff2.IPathParam
    {
        public Bounds Bounds = Bounds.Init();
        private bool _open;

        public void MoveTo(ref Cff2.CsEnv env, double x, double y)
        {
            _open = false;
            env.X = x;
            env.Y = y;
        }

        public void Line(ref Cff2.CsEnv env, double x, double y)
        {
            if (!_open)
            {
                _open = true;
                Bounds.Update(env.X, env.Y);
            }
            env.X = x;
            env.Y = y;
            Bounds.Update(x, y);
        }

        public void Curve(ref Cff2.CsEnv env, double x1, double y1, double x2, double y2, double x3, double y3)
        {
            if (!_open)
            {
                _open = true;
                Bounds.Update(env.X, env.Y);
            }
            // Include control points.
            Bounds.Update(x1, y1);
            Bounds.Update(x2, y2);
            env.X = x3;
            env.Y = y3;
            Bounds.Update(x3, y3);
        }

        public void Seac(ref Cff2.CsEnv env)
        {
            int n = env.ArgCount;
            double dx = env.Args[n - 4], dy = env.Args[n - 3];
            uint @base = cff.StdCodeToGlyph((long)env.Args[n - 2]);
            uint accent = cff.StdCodeToGlyph((long)env.Args[n - 1]);
            if (!env.InSeac && @base != 0 && accent != 0
                && cff.GetBounds(@base, out Bounds baseBounds, inSeac: true, ref env.Budget)
                && cff.GetBounds(accent, out Bounds accentBounds, inSeac: true, ref env.Budget))
            {
                Bounds.Merge(baseBounds);
                accentBounds.Offset(dx, dy);
                Bounds.Merge(accentBounds);
            }
            else
            {
                env.Error = true;
            }
        }
    }

    private bool GetBounds(uint glyph, out Bounds bounds, bool inSeac, ref long budget)
    {
        bounds = Bounds.Init();
        if (!IsValid || glyph >= (uint)GlyphCount)
        {
            return false;
        }
        var param = new ExtentsParam(this);
        if (!Run(glyph, inSeac, ref param, ref budget))
        {
            return false;
        }
        bounds = param.Bounds;
        return true;
    }

    /// <summary><c>cff1::accelerator_t::get_extents</c> (scaled by the font).</summary>
    public bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents)
    {
        long budget = GlyphBudget;
        return TryGetExtents(font, glyph, out extents, ref budget);
    }

    /// <summary><c>get_extents</c> charging the caller's live <paramref name="budget"/> (a VARC session's).</summary>
    public bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents, ref long budget)
    {
        extents = default;
        if (!GetBounds(glyph, out Bounds b, inSeac: false, ref budget))
        {
            return false;
        }
        // An axis with no extent collapses to the origin.
        bool hasX = b.MinX < b.MaxX, hasY = b.MinY < b.MaxY;
        font.ScaleGlyphBounds(hasX ? (float)b.MinX : 0f, hasY ? (float)b.MinY : 0f,
            hasX ? (float)b.MaxX : 0f, hasY ? (float)b.MaxY : 0f, ref extents);
        return true;
    }

    /// <summary>Unscaled control-box extents in font units (used where no font is at hand).</summary>
    public bool TryGetBounds(uint glyph, out GlyphBounds bounds)
    {
        bounds = default;
        long budget = GlyphBudget;
        if (!GetBounds(glyph, out Bounds b, inSeac: false, ref budget))
        {
            return false;
        }
        bool hasX = b.MinX < b.MaxX, hasY = b.MinY < b.MaxY;
        bounds = new GlyphBounds(hasX ? (float)b.MinX : 0f, hasY ? (float)b.MinY : 0f, hasX ? (float)b.MaxX : 0f, hasY ? (float)b.MaxY : 0f);
        return true;
    }

    /// <summary><c>cff1_path_param_t</c> with <c>cff1_path_procs_path_t</c> and <c>cff1_cs_opset_path_t</c>.</summary>
    private ref struct PathParam<TSink>(Cff1 cff, ref TSink sink, OutlineTransform transform, double dx, double dy) : Cff2.IPathParam
        where TSink : IGlyphOutlineSink
    {
        private ref TSink _sink = ref sink;
        public DrawSession<TSink> Session = new(ref sink, transform);

        public void MoveTo(ref Cff2.CsEnv env, double x, double y)
        {
            Session.MoveTo((float)(x + dx), (float)(y + dy));
            env.X = x;
            env.Y = y;
        }

        public void Line(ref Cff2.CsEnv env, double x, double y)
        {
            Session.LineTo((float)(x + dx), (float)(y + dy));
            env.X = x;
            env.Y = y;
        }

        public void Curve(ref Cff2.CsEnv env, double x1, double y1, double x2, double y2, double x3, double y3)
        {
            Session.CubicTo((float)(x1 + dx), (float)(y1 + dy), (float)(x2 + dx), (float)(y2 + dy), (float)(x3 + dx), (float)(y3 + dy));
            env.X = x3;
            env.Y = y3;
        }

        public void Seac(ref Cff2.CsEnv env)
        {
            // End the previous path, then draw both components into the same session (a closed session
            // is stateless, so each component gets its own over the same sink).
            Session.ClosePath();
            int n = env.ArgCount;
            double sdx = env.Args[n - 4], sdy = env.Args[n - 3];
            uint @base = cff.StdCodeToGlyph((long)env.Args[n - 2]);
            uint accent = cff.StdCodeToGlyph((long)env.Args[n - 1]);
            if (!(!env.InSeac && @base != 0 && accent != 0
                && cff.GetPath(@base, ref _sink, transform, inSeac: true, 0, 0, ref env.Budget)
                && cff.GetPath(accent, ref _sink, transform, inSeac: true, sdx, sdy, ref env.Budget)))
            {
                env.Error = true;
            }
        }
    }

    private bool GetPath<TSink>(uint glyph, ref TSink sink, in OutlineTransform transform, bool inSeac, double dx, double dy, ref long budget)
        where TSink : IGlyphOutlineSink
    {
        if (!IsValid || glyph >= (uint)GlyphCount)
        {
            return false;
        }
        var param = new PathParam<TSink>(this, ref sink, transform, dx, dy);
        bool ok = Run(glyph, inSeac, ref param, ref budget);
        // _get_path ends the path on success; on failure the caller's draw session closes it.
        param.Session.ClosePath();
        return ok;
    }

    /// <summary>
    /// <c>cff1::accelerator_t::get_path</c>: draws the outline in font units through
    /// <paramref name="transform"/>; false when the glyph is missing or its charstring fails
    /// (what was drawn before the failure stays drawn).
    /// </summary>
    public bool Draw<TSink>(uint glyph, ref TSink sink, in OutlineTransform transform)
        where TSink : IGlyphOutlineSink
    {
        long budget = GlyphBudget;
        return Draw(glyph, ref sink, transform, ref budget);
    }

    /// <summary><c>get_path</c> charging the draw session's live <paramref name="budget"/>.</summary>
    public bool Draw<TSink>(uint glyph, ref TSink sink, in OutlineTransform transform, ref long budget)
        where TSink : IGlyphOutlineSink =>
        GetPath(glyph, ref sink, transform, inSeac: false, 0, 0, ref budget);

    // ---- DICTs.

    private struct TopDict : Cff2.IDictOps
    {
        public int CharStrings, FdArray, FdSelect, Charset, Encoding;
        public long PrivateOffset, PrivateSize;
        public bool IsCid, Error;

        public bool Op(int op, ref Cff2.DictStack s)
        {
            switch (op)
            {
                case 0 or 1 or 2 or 3 or 4 or 0x0C00 or 0x0C15 or 0x0C16 or 0x0C26: // name SIDs
                case 0x0C22: // CIDCount
                    s.PopUInt();
                    break;
                case 0x0C1E: // ROS
                    s.PopUInt();
                    s.PopUInt();
                    s.PopUInt();
                    IsCid = true;
                    break;
                case 16: Encoding = s.PopInt(); break;
                case 15: Charset = s.PopInt(); break;
                case 0x0C25: FdSelect = s.PopInt(); break;
                case 17: CharStrings = s.PopInt(); break; // CharStrings
                case 0x0C24: FdArray = s.PopInt(); break; // FDArray
                case 18: // Private: size offset
                    PrivateOffset = s.PopInt();
                    PrivateSize = s.PopUInt();
                    break;
                default:
                    break;
            }
            Error |= s.Error;
            s.Clear();
            return true;
        }
    }

    private struct FontDict : Cff2.IDictOps
    {
        public long PrivateOffset, PrivateSize;
        public bool Error;

        public bool Op(int op, ref Cff2.DictStack s)
        {
            switch (op)
            {
                case 0x0C26: // FontName
                    s.PopUInt();
                    break;
                case 18: // Private
                    PrivateOffset = s.PopUInt();
                    PrivateSize = s.PopUInt();
                    break;
                default:
                    break;
            }
            Error |= s.Error;
            s.Clear();
            return true;
        }
    }

    private struct PrivDict : Cff2.IDictOps
    {
        public int Subrs;
        public bool Error;

        public bool Op(int op, ref Cff2.DictStack s)
        {
            if (op == 19)
            {
                Subrs = s.PopInt();
            }
            Error |= s.Error;
            s.Clear();
            return true;
        }
    }

    // ---- Tables (hb-ot-cff1-table.cc).

    internal static ReadOnlySpan<byte> StandardEncodingToCode =>
    [
        0, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46,
        47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62,
        63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78,
        79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94,
        95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110,
        111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126,
        161, 162, 163, 164, 165, 166, 167, 168, 169, 170, 171, 172, 173, 174, 175, 177,
        178, 179, 180, 182, 183, 184, 185, 186, 187, 188, 189, 191, 193, 194, 195, 196,
        197, 198, 199, 200, 202, 203, 205, 206, 207, 208, 225, 227, 232, 233, 234, 235,
        241, 245, 248, 249, 250, 251,
    ];

    internal static ReadOnlySpan<byte> StandardEncodingToSid =>
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16,
        17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32,
        33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48,
        49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64,
        65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80,
        81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110,
        0, 111, 112, 113, 114, 0, 115, 116, 117, 118, 119, 120, 121, 122, 0, 123,
        0, 124, 125, 126, 127, 128, 129, 130, 131, 0, 132, 133, 0, 134, 135, 136,
        137, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 138, 0, 139, 0, 0, 0, 0, 140, 141, 142, 143, 0, 0, 0, 0,
        0, 144, 0, 0, 0, 145, 0, 0, 146, 147, 148, 149, 0, 0, 0, 0,
    ];

    internal static ReadOnlySpan<ushort> ExpertCharsetToSid =>
    [
        0, 1, 229, 230, 231, 232, 233, 234, 235, 236, 237, 238, 13, 14, 15, 99,
        239, 240, 241, 242, 243, 244, 245, 246, 247, 248, 27, 28, 249, 250, 251, 252,
        253, 254, 255, 256, 257, 258, 259, 260, 261, 262, 263, 264, 265, 266, 109, 110,
        267, 268, 269, 270, 271, 272, 273, 274, 275, 276, 277, 278, 279, 280, 281, 282,
        283, 284, 285, 286, 287, 288, 289, 290, 291, 292, 293, 294, 295, 296, 297, 298,
        299, 300, 301, 302, 303, 304, 305, 306, 307, 308, 309, 310, 311, 312, 313, 314,
        315, 316, 317, 318, 158, 155, 163, 319, 320, 321, 322, 323, 324, 325, 326, 150,
        164, 169, 327, 328, 329, 330, 331, 332, 333, 334, 335, 336, 337, 338, 339, 340,
        341, 342, 343, 344, 345, 346, 347, 348, 349, 350, 351, 352, 353, 354, 355, 356,
        357, 358, 359, 360, 361, 362, 363, 364, 365, 366, 367, 368, 369, 370, 371, 372,
        373, 374, 375, 376, 377, 378,
    ];

    internal static ReadOnlySpan<ushort> ExpertSubsetCharsetToSid =>
    [
        0, 1, 231, 232, 235, 236, 237, 238, 13, 14, 15, 99, 239, 240, 241, 242,
        243, 244, 245, 246, 247, 248, 27, 28, 249, 250, 251, 253, 254, 255, 256, 257,
        258, 259, 260, 261, 262, 263, 264, 265, 266, 109, 110, 267, 268, 269, 270, 272,
        300, 301, 302, 305, 314, 315, 158, 155, 163, 320, 321, 322, 323, 324, 325, 326,
        150, 164, 169, 327, 328, 329, 330, 331, 332, 333, 334, 335, 336, 337, 338, 339,
        340, 341, 342, 343, 344, 345, 346,
    ];

}
