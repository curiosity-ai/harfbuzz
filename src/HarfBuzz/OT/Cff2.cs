// Port of hb-ot-cff2-table.{hh,cc} (accelerator, get_extents, get_path), hb-cff2-interp-cs.hh
// (blend, vsindex) and the charstring interpreter of hb-cff-interp-cs-common.hh /
// hb-cff-interp-common.hh it runs on: variable CFF2 outlines and extents.
using System.Runtime.CompilerServices;
using HarfBuzz.OT.Var;

namespace HarfBuzz.OT;

internal sealed class Cff2
{
    private const int MaxOps = 200000; // HB_CFF_MAX_OPS
    private const long GlyphBudget = 1L << 24; // HB_BUDGET_GLYPH
    private const int MaxCallLimit = 10; // kMaxCallLimit
    private const int ArgStackSize = 513;
    private const int MaxPrivateDictOpsMin = 16384; // HB_CFF_MAX_PRIVATE_DICT_OPS_MIN

    private readonly ReadOnlyMemory<byte> _table;
    private readonly int _charStrings, _globalSubrs, _fdSelect, _varStore, _varStoreSize;
    private readonly PrivateDict[] _privates = [];

    private readonly record struct PrivateDict(int LocalSubrs, uint Ivs);

    public int GlyphCount { get; }

    public bool IsValid { get; }

    public Cff2(Face face)
    {
        _table = face.ReferenceTable(new Tag(OtTags.Cff2));
        ReadOnlySpan<byte> t = _table.Span;
        // cff2::sanitize: the header, major version 2.
        if (t.Length < 5 || t[0] != 2)
        {
            return;
        }
        int headerSize = t[2];
        int topDictSize = R.U16(t, 3);
        if (!R.Has(t, headerSize, topDictSize))
        {
            return;
        }
        var top = new TopDict();
        if (!ParseDict(t.Slice(headerSize, topDictSize), ref top))
        {
            return;
        }
        _globalSubrs = IndexOrNull(t, headerSize + topDictSize);
        _charStrings = IndexOrNull(t, top.CharStrings);
        int fdArray = IndexOrNull(t, top.FdArray);
        if (top.VarStore > 0 && SanitizeVarStore(t, top.VarStore))
        {
            // CFF2ItemVariationStore: a 16-bit size, then the ItemVariationStore. One that does not sanitize is the
            // Null store (StructAtOffsetOrNull): no regions, so blends take no deltas.
            _varStore = top.VarStore + 2;
            _varStoreSize = R.U16(t, top.VarStore);
        }
        if (_charStrings == 0 || _globalSubrs == 0 || fdArray == 0)
        {
            return;
        }
        uint numGlyphs = R.U32(t, _charStrings);
        if (numGlyphs != (uint)face.GlyphCount)
        {
            // VARC can define glyphs beyond the CFF2 CharStrings INDEX.
            if (!(numGlyphs < (uint)face.GlyphCount && face.Table(OtTags.T("VARC")).Length > 0))
            {
                return;
            }
        }
        GlyphCount = (int)numGlyphs;
        uint fdCount = R.U32(t, fdArray);
        if (top.FdSelect != 0)
        {
            if (!SanitizeFdSelect(t, top.FdSelect, fdCount, numGlyphs, (uint)face.GlyphCount))
            {
                return;
            }
            _fdSelect = top.FdSelect;
        }
        if (fdCount > (uint)t.Length)
        {
            return;
        }
        _privates = new PrivateDict[fdCount];
        long privateOps = 0;
        for (uint i = 0; i < fdCount; i++)
        {
            if (!TryIndexItem(t, fdArray, i, out int start, out int length))
            {
                return;
            }
            var font = new FontDict();
            if (!ParseDict(t.Slice(start, length), ref font))
            {
                return;
            }
            ReadOnlySpan<byte> priv = default;
            int privStart = 0;
            if (font.PrivateSize != 0)
            {
                if (font.PrivateOffset == 0 || !R.Has(t, (int)font.PrivateOffset, font.PrivateSize))
                {
                    return;
                }
                privStart = (int)font.PrivateOffset;
                priv = t.Slice(privStart, (int)font.PrivateSize);
            }
            var pd = new PrivDict();
            if (!ParseDict(priv, ref pd))
            {
                return;
            }
            // Font DICTs can share a Private DICT, so bound the total work by the table size.
            privateOps += pd.Ops;
            if (privateOps > Math.Max(t.Length, MaxPrivateDictOpsMin))
            {
                return;
            }
            int subrs = pd.Subrs != 0 && privStart != 0 ? IndexOrNull(t, privStart + pd.Subrs) : 0;
            _privates[i] = new PrivateDict(subrs, pd.Ivs);
        }
        IsValid = true;
    }

    /// <summary>
    /// <c>get_charstrings_data</c> (hb-subset-table-cff.cc): the raw charstring of <paramref name="glyph"/>, empty when
    /// the accelerator is invalid or the glyph has none.
    /// </summary>
    internal ReadOnlyMemory<byte> CharStringData(uint glyph) =>
        IsValid && TryIndexItem(_table.Span, _charStrings, glyph, out int start, out int length) && length > 0
            ? _table.Slice(start, length)
            : default;

    /// <summary><c>get_charstrings_index</c>: the raw CharStrings INDEX (<c>CFFIndex::get_size</c>), empty when invalid.</summary>
    internal ReadOnlyMemory<byte> CharStringsIndex()
    {
        if (!IsValid)
        {
            return default;
        }
        ReadOnlySpan<byte> t = _table.Span;
        uint count = R.U32(t, _charStrings);
        long size = count == 0 ? 4 : 4 + 1 + ((long)t[_charStrings + 4] * (count + 1)) + (uint)(OffsetAt(t, _charStrings, count) - 1);
        return _table.Slice(_charStrings, (int)Math.Min(size, t.Length - _charStrings));
    }

    // ---- INDEX (CFF2Index: 32-bit count).

    /// <summary><c>StructAtOffsetOrNull&lt;CFF2Index&gt;</c>: the INDEX at <paramref name="o"/> if it sanitizes, else 0.</summary>
    internal static int IndexOrNull(ReadOnlySpan<byte> t, long o)
    {
        if (o <= 0 || o > int.MaxValue || !R.Has(t, (int)o, 4))
        {
            return 0;
        }
        int at = (int)o;
        uint count = R.U32(t, at);
        if (count == 0)
        {
            return at;
        }
        if (count == uint.MaxValue || !R.Has(t, at + 4, 1))
        {
            return 0;
        }
        int offSize = t[at + 4];
        if (offSize is < 1 or > 4 || !R.Has(t, at + 5, (long)offSize * (count + 1)))
        {
            return 0;
        }
        long dataBase = at + 4 + 1 - 1 + ((long)offSize * (count + 1));
        return dataBase + OffsetAt(t, at, count) <= t.Length ? at : 0;
    }

    private static uint OffsetAt(ReadOnlySpan<byte> t, int index, uint i, int countSize = 4)
    {
        int offSize = t[index + countSize];
        int p = index + countSize + 1 + (int)(i * (uint)offSize);
        return offSize switch
        {
            1 => R.U8(t, p),
            2 => R.U16(t, p),
            3 => R.U24(t, p),
            _ => R.U32(t, p),
        };
    }

    /// <summary>The count of the INDEX at <paramref name="index"/> (0 for none): 32-bit in CFF2, 16-bit in CFF.</summary>
    internal static uint IndexCount(ReadOnlySpan<byte> t, int index, int countSize = 4) =>
        index == 0 ? 0u : countSize == 4 ? R.U32(t, index) : R.U16(t, index);

    /// <summary><c>CFFIndex::operator []</c>: empty when out of range.</summary>
    internal static bool TryIndexItem(ReadOnlySpan<byte> t, int index, uint i, out int start, out int length, int countSize = 4)
    {
        start = length = 0;
        if (index == 0)
        {
            return false;
        }
        uint count = IndexCount(t, index, countSize);
        if (i >= count)
        {
            return false;
        }
        uint o0 = OffsetAt(t, index, i, countSize), o1 = OffsetAt(t, index, i + 1, countSize);
        if (o1 < o0 || o1 > OffsetAt(t, index, count, countSize))
        {
            return false;
        }
        long dataBase = index + countSize + (long)t[index + countSize] * (count + 1);
        start = (int)(dataBase + o0);
        length = (int)(o1 - o0);
        return true;
    }

    internal static ReadOnlySpan<byte> IndexItem(ReadOnlySpan<byte> t, int index, uint i, int countSize = 4) =>
        TryIndexItem(t, index, i, out int start, out int length, countSize) ? R.Slice(t, start, length) : default;

    // ---- FDSelect (formats 0, 3, 4).

    /// <summary><c>CFF2ItemVariationStore::sanitize</c>: the size, the bytes it covers and the ItemVariationStore.</summary>
    private static bool SanitizeVarStore(ReadOnlySpan<byte> t, int o)
    {
        var c = new Sanitizer(t);
        return c.CheckStruct(o, 2 + 8) && c.CheckRange(o + 2, R.U16(t, o)) && Layout.LayoutSanitize.ItemVariationStore(ref c, o + 2);
    }

    internal static bool SanitizeFdSelect(ReadOnlySpan<byte> t, int o, uint fdCount, uint numGlyphs, uint faceGlyphs)
    {
        if (!R.Has(t, o, 1))
        {
            return false;
        }
        switch (t[o])
        {
            case 0:
                return R.Has(t, o + 1, numGlyphs);
            case 3 or 4:
            {
                bool f4 = t[o] == 4;
                int gidSize = f4 ? 4 : 2, rangeSize = f4 ? 6 : 3;
                if (!R.Has(t, o + 1, gidSize))
                {
                    return false;
                }
                uint n = f4 ? R.U32(t, o + 1) : R.U16(t, o + 1);
                int ranges = o + 1 + gidSize;
                if (n == 0 || !R.Has(t, ranges, (long)n * rangeSize))
                {
                    return false;
                }
                for (uint i = 0; i < n; i++)
                {
                    int r = ranges + (int)(i * (uint)rangeSize);
                    uint first = f4 ? R.U32(t, r) : R.U16(t, r);
                    uint fd = f4 ? R.U16(t, r + 4) : R.U8(t, r + 2);
                    if (first >= faceGlyphs || fd >= fdCount)
                    {
                        return false;
                    }
                    if (i == 0 ? first != 0 : (f4 ? R.U32(t, r - rangeSize) : R.U16(t, r - rangeSize)) >= first)
                    {
                        return false;
                    }
                }
                int sentinel = ranges + (int)(n * (uint)rangeSize);
                if (!R.Has(t, sentinel, gidSize))
                {
                    return false;
                }
                uint s = f4 ? R.U32(t, sentinel) : R.U16(t, sentinel);
                int last = sentinel - rangeSize;
                uint lastFirst = f4 ? R.U32(t, last) : R.U16(t, last);
                return s > lastFirst && s <= faceGlyphs && s >= numGlyphs;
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
        switch (t[o])
        {
            case 0:
                return R.U8(t, o + 1 + (int)glyph);
            case 3 or 4:
            {
                bool f4 = t[o] == 4;
                int gidSize = f4 ? 4 : 2, rangeSize = f4 ? 6 : 3;
                uint n = f4 ? R.U32(t, o + 1) : R.U16(t, o + 1);
                int ranges = o + 1 + gidSize;
                // hb_bsearch over the first n - 1 ranges (each compared with the next one's first).
                long lo = 0, hi = (long)n - 2;
                while (lo <= hi)
                {
                    long mid = (lo + hi) >>> 1;
                    int r = ranges + (int)(mid * rangeSize);
                    uint first = f4 ? R.U32(t, r) : R.U16(t, r);
                    uint next = f4 ? R.U32(t, r + rangeSize) : R.U16(t, r + rangeSize);
                    if (glyph < first)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph >= next)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return f4 ? R.U16(t, r + 4) : R.U8(t, r + 2);
                    }
                }
                int lastRange = ranges + (int)((n - 1) * (uint)rangeSize);
                return f4 ? R.U16(t, lastRange + 4) : R.U8(t, lastRange + 2);
            }
            default:
                return 0;
        }
    }

    // ---- DICTs.

    internal interface IDictOps
    {
        /// <summary>Handles an operator; false to fail the DICT.</summary>
        bool Op(int op, ref DictStack s);
    }

    internal ref struct DictStack
    {
        public Span<double> Values;
        public int Count;
        public bool Error;

        public void Push(double v)
        {
            if (Count < Values.Length)
            {
                Values[Count++] = v;
            }
            else
            {
                Error = true;
            }
        }

        public double Pop()
        {
            if (Count > 0)
            {
                return Values[--Count];
            }
            Error = true;
            return 0;
        }

        public int PopInt()
        {
            double v = Pop();
            if (!(v >= int.MinValue && v <= int.MaxValue))
            {
                Error = true;
                return 0;
            }
            return (int)v;
        }

        public uint PopUInt()
        {
            int i = PopInt();
            if (i < 0)
            {
                Error = true;
                return 0;
            }
            return (uint)i;
        }

        public void Clear() => Count = 0;
    }

    private struct TopDict : IDictOps
    {
        public int CharStrings, FdArray, FdSelect, VarStore;

        public bool Op(int op, ref DictStack s)
        {
            switch (op)
            {
                case 17: CharStrings = (int)s.PopUInt(); break; // CharStrings
                case 0x0C24: FdArray = (int)s.PopUInt(); break; // FDArray
                case 0x0C25: FdSelect = s.PopInt(); break; // FDSelect
                case 24: VarStore = s.PopInt(); break; // vstore
                default: break;
            }
            s.Clear();
            return true;
        }
    }

    private struct FontDict : IDictOps
    {
        public uint PrivateOffset, PrivateSize;

        public bool Op(int op, ref DictStack s)
        {
            if (op == 18)
            {
                PrivateOffset = s.PopUInt();
                PrivateSize = s.PopUInt();
            }
            s.Clear();
            return true;
        }
    }

    private struct PrivDict : IDictOps
    {
        public int Subrs;
        public uint Ivs;
        public long Ops;
        private bool _seenVsindex;

        public bool Op(int op, ref DictStack s)
        {
            switch (op)
            {
                case 19: Subrs = s.PopInt(); break; // Subrs
                case 22: // vsindex
                    if (!_seenVsindex)
                    {
                        Ivs = s.PopUInt();
                    }
                    _seenVsindex = true;
                    break;
                default:
                    break;
            }
            Ops++;
            s.Clear();
            return true;
        }
    }

    /// <summary><c>dict_interpreter_t::interpret</c> with <c>dict_opset_t</c> number parsing.</summary>
    internal static bool ParseDict<TOps>(ReadOnlySpan<byte> d, ref TOps ops)
        where TOps : struct, IDictOps
    {
        Span<double> values = stackalloc double[ArgStackSize];
        var s = new DictStack { Values = values };
        int p = 0;
        while (p < d.Length)
        {
            int b0 = d[p++];
            switch (b0)
            {
                case 28:
                    if (p + 2 > d.Length)
                    {
                        return false;
                    }
                    s.Push((short)((d[p] << 8) | d[p + 1]));
                    p += 2;
                    break;
                case 29:
                    if (p + 4 > d.Length)
                    {
                        return false;
                    }
                    s.Push((int)((uint)(d[p] << 24) | (uint)(d[p + 1] << 16) | (uint)(d[p + 2] << 8) | d[p + 3]));
                    p += 4;
                    break;
                case 30:
                    if (!HbNumberParser.ParseCffBcd(d, ref p, out double real))
                    {
                        return false;
                    }
                    s.Push(real);
                    break;
                case >= 32 and <= 246:
                    s.Push(b0 - 139);
                    break;
                case >= 247 and <= 250:
                    if (p >= d.Length)
                    {
                        return false;
                    }
                    s.Push(((b0 - 247) * 256) + d[p++] + 108);
                    break;
                case >= 251 and <= 254:
                    if (p >= d.Length)
                    {
                        return false;
                    }
                    s.Push((-(b0 - 251) * 256) - d[p++] - 108);
                    break;
                case 12:
                    if (p >= d.Length)
                    {
                        return false;
                    }
                    ops.Op(0x0C00 | d[p++], ref s);
                    break;
                case <= 24:
                    ops.Op(b0, ref s);
                    break;
                default:
                    // Unknown operator: clear the arguments.
                    s.Clear();
                    break;
            }
            if (s.Error)
            {
                return false;
            }
        }
        return true;
    }

    // ---- Charstrings.

    /// <summary><c>cff2::accelerator_t::get_extents_at</c> (scaled by the font).</summary>
    public bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents) => TryGetExtents(font, glyph, out extents, font.Coords);

    public bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents, ReadOnlySpan<int> coords)
    {
        long budget = GlyphBudget;
        return TryGetExtents(font, glyph, out extents, coords, ref budget);
    }

    /// <summary><c>get_extents_at</c> charging the caller's live <paramref name="budget"/> (a VARC session's).</summary>
    public bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents, ReadOnlySpan<int> coords, ref long budget)
    {
        extents = default;
        if (!IsValid || glyph >= (uint)GlyphCount)
        {
            return false;
        }
        var param = new ExtentsParam();
        if (!Interpret(glyph, coords, ref param, ref budget))
        {
            return false;
        }
        // An axis with no extent collapses to the origin.
        bool hasX = param.MinX < param.MaxX, hasY = param.MinY < param.MaxY;
        font.ScaleGlyphBounds(hasX ? (float)param.MinX : 0f, hasY ? (float)param.MinY : 0f,
            hasX ? (float)param.MaxX : 0f, hasY ? (float)param.MaxY : 0f, ref extents);
        return true;
    }

    /// <summary>
    /// <c>get_extents_at (..., scaled: false)</c>: font units, rounded to nearest (<c>to_glyph_extents</c>), charging
    /// the caller's <paramref name="budget"/> (the subsetter's).
    /// </summary>
    internal bool TryGetExtentsUnscaled(uint glyph, ReadOnlySpan<int> coords, ref long budget, out GlyphExtents extents)
    {
        extents = default;
        if (!IsValid || glyph >= (uint)GlyphCount)
        {
            return false;
        }
        var param = new ExtentsParam();
        if (!Interpret(glyph, coords, ref param, ref budget))
        {
            return false;
        }
        bool hasX = param.MinX < param.MaxX, hasY = param.MinY < param.MaxY;
        double x0 = Math.Round((double)(hasX ? (float)param.MinX : 0f), MidpointRounding.AwayFromZero);
        double y0 = Math.Round((double)(hasY ? (float)param.MinY : 0f), MidpointRounding.AwayFromZero);
        double x1 = Math.Round((double)(hasX ? (float)param.MaxX : 0f), MidpointRounding.AwayFromZero);
        double y1 = Math.Round((double)(hasY ? (float)param.MaxY : 0f), MidpointRounding.AwayFromZero);
        if (!double.IsFinite(x0) || !double.IsFinite(y0) || !double.IsFinite(x1) || !double.IsFinite(y1))
        {
            return true;
        }
        static int Clamp(double v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);
        extents = new GlyphExtents(Clamp(x0), Clamp(y1), Clamp(x1 - x0), Clamp(y0 - y1));
        return true;
    }

    /// <summary>
    /// <c>cff2::accelerator_t::get_path</c>: draws the outline in font units through
    /// <paramref name="transform"/>; false when the glyph is missing or its charstring fails
    /// (what was drawn before the failure stays drawn, as with HarfBuzz's draw session).
    /// </summary>
    public bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform)
        where TSink : IGlyphOutlineSink =>
        Draw(font, glyph, ref sink, transform, font.HasNonzeroCoords ? font.Coords : default);

    /// <summary><c>get_path_at</c>: the outline at <paramref name="coords"/>.</summary>
    public bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform, ReadOnlySpan<int> coords)
        where TSink : IGlyphOutlineSink
    {
        long budget = GlyphBudget;
        return Draw(font, glyph, ref sink, transform, coords, ref budget);
    }

    /// <summary><c>get_path_at</c> charging the draw session's live <paramref name="budget"/>.</summary>
    public bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform, ReadOnlySpan<int> coords, ref long budget)
        where TSink : IGlyphOutlineSink
    {
        if (!IsValid || glyph >= (uint)GlyphCount)
        {
            return false;
        }
        var param = new PathParam<TSink>(ref sink, transform);
        bool ok = Interpret(glyph, coords, ref param, ref budget);
        param.Session.ClosePath();
        return ok;
    }

    internal interface IPathParam
    {
        void MoveTo(ref CsEnv env, double x, double y);

        void Line(ref CsEnv env, double x, double y);

        void Curve(ref CsEnv env, double x1, double y1, double x2, double y2, double x3, double y3);

        /// <summary><c>cff1_cs_opset_t::process_seac</c> (CFF only; endchar with at least four arguments).</summary>
        void Seac(ref CsEnv env);
    }

    /// <summary><c>cff2_extents_param_t</c> with <c>cff2_path_procs_extents_t</c>.</summary>
    private struct ExtentsParam() : IPathParam
    {
        public double MinX = int.MaxValue, MinY = int.MaxValue, MaxX = int.MinValue, MaxY = int.MinValue;
        private bool _open;

        public readonly void Seac(ref CsEnv env)
        {
        }

        private void Update(double x, double y)
        {
            if (x < MinX)
            {
                MinX = x;
            }
            if (x > MaxX)
            {
                MaxX = x;
            }
            if (y < MinY)
            {
                MinY = y;
            }
            if (y > MaxY)
            {
                MaxY = y;
            }
        }

        public void MoveTo(ref CsEnv env, double x, double y)
        {
            _open = false;
            env.X = x;
            env.Y = y;
        }

        public void Line(ref CsEnv env, double x, double y)
        {
            if (!_open)
            {
                _open = true;
                Update(env.X, env.Y);
            }
            env.X = x;
            env.Y = y;
            Update(x, y);
        }

        public void Curve(ref CsEnv env, double x1, double y1, double x2, double y2, double x3, double y3)
        {
            if (!_open)
            {
                _open = true;
                Update(env.X, env.Y);
            }
            // Include control points.
            Update(x1, y1);
            Update(x2, y2);
            env.X = x3;
            env.Y = y3;
            Update(x3, y3);
        }
    }

    /// <summary><c>cff2_path_param_t</c> with <c>cff2_path_procs_path_t</c>.</summary>
    private ref struct PathParam<TSink>(ref TSink sink, OutlineTransform transform) : IPathParam
        where TSink : IGlyphOutlineSink
    {
        public DrawSession<TSink> Session = new(ref sink, transform);

        public readonly void Seac(ref CsEnv env)
        {
        }

        public void MoveTo(ref CsEnv env, double x, double y)
        {
            Session.MoveTo((float)x, (float)y);
            env.X = x;
            env.Y = y;
        }

        public void Line(ref CsEnv env, double x, double y)
        {
            Session.LineTo((float)x, (float)y);
            env.X = x;
            env.Y = y;
        }

        public void Curve(ref CsEnv env, double x1, double y1, double x2, double y2, double x3, double y3)
        {
            Session.CubicTo((float)x1, (float)y1, (float)x2, (float)y2, (float)x3, (float)y3);
            env.X = x3;
            env.Y = y3;
        }
    }

    /// <summary>The argument stack, call stack and state of <c>cff2_cs_interp_env_t</c>.</summary>
    internal ref struct CsEnv
    {
        public ReadOnlySpan<byte> T;

        // CFF (version 1): 16-bit INDEX counts, no blend/vsindex, dotsection, seac endchar, and running
        // off the end of a charstring or subroutine is an error (cff1 fetch_op).
        public bool Cff1;
        public int CountSize;
        public bool InSeac;
        public Span<double> Args;
        public int ArgCount;
        public bool Error;
        public double X, Y;

        // The byte string being run and its cursor; an out-of-range cursor is an error.
        public ReadOnlySpan<byte> Str;
        public int Offset;
        public bool StrError;

        public int CallDepth;
        public int HstemCount, VstemCount, HintmaskSize;
        public bool SeenHintmask;
        public bool EndChar;

        public int GlobalSubrs, LocalSubrs;
        public int GlobalBias, LocalBias;

        // Blending.
        public ReadOnlySpan<int> Coords;
        public int VarStore;
        public bool DoBlend;
        public uint Ivs;
        public bool SeenVsindex, SeenBlend;
        public int RegionCount;
        public Span<float> Scalars;
        public float[]? RentedScalars;
        public long Budget;
        public int StrStart;

        public readonly bool InError => Error || StrError;

        public void Push(double v)
        {
            if (ArgCount < ArgStackSize)
            {
                Args[ArgCount++] = v;
            }
            else
            {
                Error = true;
            }
        }

        public double Pop()
        {
            if (ArgCount > 0)
            {
                return Args[--ArgCount];
            }
            Error = true;
            return 0;
        }

        public double Eval(int i)
        {
            if ((uint)i >= (uint)ArgCount)
            {
                Error = true;
                return 0;
            }
            return Args[i];
        }

        public int PopInt()
        {
            double v = Pop();
            if (!(v >= int.MinValue && v <= int.MaxValue))
            {
                Error = true;
                return 0;
            }
            return (int)v;
        }

        public uint PopUInt()
        {
            int i = PopInt();
            if (i < 0)
            {
                Error = true;
                return 0;
            }
            return (uint)i;
        }

        public void ClearArgs() => ArgCount = 0;

        public byte StrAt(int i)
        {
            if ((uint)(Offset + i) >= (uint)Str.Length)
            {
                StrError = true;
                return 0;
            }
            return Str[Offset + i];
        }

        public void Inc(int n)
        {
            Offset += n;
            if (Offset > Str.Length)
            {
                StrError = true;
            }
        }

        public bool SpendBudget(long cost, long mult = 1)
        {
            Budget -= cost * mult;
            return Budget >= 0;
        }

        public void DetermineHintmaskSize()
        {
            if (!SeenHintmask)
            {
                VstemCount += ArgCount / 2;
                HintmaskSize = (HstemCount + VstemCount + 7) >> 3;
                SeenHintmask = true;
            }
        }
    }

    internal static int Bias(uint count) => count < 1240 ? 107 : count < 33900 ? 1131 : 32768;

    private bool Interpret<TParam>(uint glyph, ReadOnlySpan<int> coords, ref TParam param, ref long budget)
        where TParam : IPathParam, allows ref struct
    {
        ReadOnlySpan<byte> t = _table.Span;
        uint fd = GetFd(t, glyph);
        PrivateDict pd = fd < (uint)_privates.Length ? _privates[fd] : default;
        // Pooled rather than stackalloc'ed: the environment and the path param are passed together.
        double[] argArray = System.Buffers.ArrayPool<double>.Shared.Rent(ArgStackSize);
        (int, int, int)[] callArray = System.Buffers.ArrayPool<(int, int, int)>.Shared.Rent(MaxCallLimit);
        Span<double> args = argArray.AsSpan(0, ArgStackSize);
        Span<(int Start, int Length, int Offset)> calls = callArray.AsSpan(0, MaxCallLimit);
        var env = new CsEnv
        {
            T = t,
            Args = args,
            GlobalSubrs = _globalSubrs,
            LocalSubrs = pd.LocalSubrs,
            GlobalBias = Bias(R.U32(t, _globalSubrs)),
            LocalBias = pd.LocalSubrs != 0 ? Bias(R.U32(t, pd.LocalSubrs)) : 107,
            Coords = coords,
            VarStore = _varStore,
            DoBlend = !coords.IsEmpty && _varStoreSize != 0,
            Ivs = pd.Ivs,
            Budget = budget,
        };
        long startBudget = budget;
        TryIndexItem(t, _charStrings, glyph, out int start, out int length);
        env.Str = R.Slice(t, start, length);
        env.StrStart = start;
        env.CountSize = 4;
        try
        {
            bool ok = RunCharstring(ref env, ref param, calls);
            // The caller's budget is live: the outline sink may have charged it meanwhile (hb-raster's
            // flattening does), so apply what the charstring spent rather than overwrite it.
            budget += env.Budget - startBudget;
            return ok;
        }
        finally
        {
            if (env.RentedScalars is not null)
            {
                System.Buffers.ArrayPool<float>.Shared.Return(env.RentedScalars);
            }
            System.Buffers.ArrayPool<double>.Shared.Return(argArray);
            System.Buffers.ArrayPool<(int, int, int)>.Shared.Return(callArray);
        }
    }

    /// <summary>
    /// <c>cs_interpreter_t::interpret</c>: runs the charstring in <paramref name="env"/> with the
    /// operator count capped by the remaining <see cref="CsEnv.Budget"/>, which is charged afterwards.
    /// </summary>
    internal static bool RunCharstring<TParam>(ref CsEnv env, ref TParam param, Span<(int Start, int Length, int Offset)> calls)
        where TParam : IPathParam, allows ref struct
    {
        int maxOps = (int)Math.Clamp(env.Budget, 0, MaxOps);
        int startOps = maxOps;
        bool ret = true;
        if (maxOps == 0)
        {
            return false;
        }
        for (;;)
        {
            int op;
            if (env.Offset < env.Str.Length && !env.StrError)
            {
                op = env.Str[env.Offset++];
                if (op == 12)
                {
                    if (env.Offset >= env.Str.Length)
                    {
                        env.StrError = true;
                        op = -1;
                    }
                    else
                    {
                        op = 0x100 | env.Str[env.Offset++];
                    }
                }
            }
            else if (env.Cff1)
            {
                // fetch_op: no more bytes is an error (OpCode_Invalid clears the arguments).
                env.Error = true;
                env.ClearArgs();
                op = -1;
            }
            else
            {
                // Make up a return or endchar op.
                op = env.CallDepth == 0 ? 14 : 11;
            }
            if (op >= 0)
            {
                ProcessOp(op, ref env, ref param, calls);
            }
            if (env.InError || --maxOps == 0)
            {
                ret = false;
                break;
            }
            if (env.EndChar)
            {
                break;
            }
        }
        env.Budget -= startOps - maxOps;
        return ret;
    }

    private static uint RegionIndexCount(ReadOnlySpan<byte> t, int store, uint ivs)
    {
        int dataCount = R.U16(t, store + 6);
        if (ivs >= dataCount)
        {
            return 0;
        }
        uint data = R.U32(t, store + 8 + ((int)ivs * 4));
        return data == 0 ? 0u : R.U16(t, store + (int)data + 4);
    }

    private static void ProcessOp<TParam>(int op, ref CsEnv env, ref TParam param, Span<(int Start, int Length, int Offset)> calls)
        where TParam : IPathParam, allows ref struct
    {
        switch (op)
        {
            case 11: // return
                if (env.StrError)
                {
                    env.Error = true;
                }
                if (env.CallDepth == 0)
                {
                    env.Error = true;
                    return;
                }
                (int rs, int rl, int ro) = calls[--env.CallDepth];
                env.StrStart = rs;
                env.Str = R.Slice(env.T, rs, rl);
                env.Offset = ro;
                break;
            case 14: // endchar
                if (env.Cff1 && env.ArgCount >= 4)
                {
                    param.Seac(ref env);
                }
                env.EndChar = true;
                env.ClearArgs();
                break;
            case 0x100 when env.Cff1: // dotsection: flush_op only, the arguments stay
                break;
            case 15 or 16 when env.Cff1: // not CFF operators
                env.ClearArgs();
                break;
            case 255: // fixed 16.16
                if (env.Offset + 4 <= env.Str.Length)
                {
                    ReadOnlySpan<byte> b = env.Str.Slice(env.Offset, 4);
                    env.Push((int)((uint)(b[0] << 24) | (uint)(b[1] << 16) | (uint)(b[2] << 8) | b[3]) / 65536.0);
                    env.Offset += 4;
                }
                break;
            case 10 or 29: // callsubr, callgsubr
            {
                bool local = op == 10;
                int index = local ? env.LocalSubrs : env.GlobalSubrs;
                uint count = IndexCount(env.T, index, env.CountSize);
                int n = env.PopInt() + (local ? env.LocalBias : env.GlobalBias);
                if (n < 0 || (uint)n >= count || env.CallDepth >= MaxCallLimit)
                {
                    env.StrError = true;
                    return;
                }
                calls[env.CallDepth++] = (env.StrStart, env.Str.Length, env.Offset);
                TryIndexItem(env.T, index, (uint)n, out int cs, out int cl, env.CountSize);
                env.StrStart = cs;
                env.Str = R.Slice(env.T, cs, cl);
                env.Offset = 0;
                break;
            }
            case 1 or 18: // hstem, hstemhm
                env.HstemCount += env.ArgCount / 2;
                env.ClearArgs();
                break;
            case 3 or 23: // vstem, vstemhm
                env.VstemCount += env.ArgCount / 2;
                env.ClearArgs();
                break;
            case 19 or 20: // hintmask, cntrmask
                env.DetermineHintmaskSize();
                if (env.Offset + env.HintmaskSize <= env.Str.Length)
                {
                    env.ClearArgs();
                    env.Inc(env.HintmaskSize);
                }
                break;
            case 21: // rmoveto
            {
                double dy = env.Pop(), dx = env.Pop();
                param.MoveTo(ref env, env.X + dx, env.Y + dy);
                env.ClearArgs();
                break;
            }
            case 22: // hmoveto
                param.MoveTo(ref env, env.X + env.Pop(), env.Y);
                env.ClearArgs();
                break;
            case 4: // vmoveto
                param.MoveTo(ref env, env.X, env.Y + env.Pop());
                env.ClearArgs();
                break;
            case 5: // rlineto
                for (int i = 0; i + 2 <= env.ArgCount; i += 2)
                {
                    param.Line(ref env, env.X + env.Eval(i), env.Y + env.Eval(i + 1));
                }
                env.ClearArgs();
                break;
            case 6 or 7: // hlineto, vlineto
                LineTo(ref env, ref param, op == 6);
                env.ClearArgs();
                break;
            case 8: // rrcurveto
                for (int i = 0; i + 6 <= env.ArgCount; i += 6)
                {
                    RCurve(ref env, ref param, i);
                }
                env.ClearArgs();
                break;
            case 24: // rcurveline
            {
                int argCount = env.ArgCount;
                if (argCount >= 8)
                {
                    int i = 0;
                    for (; i + 6 <= argCount - 2; i += 6)
                    {
                        RCurve(ref env, ref param, i);
                    }
                    param.Line(ref env, env.X + env.Eval(i), env.Y + env.Eval(i + 1));
                }
                env.ClearArgs();
                break;
            }
            case 25: // rlinecurve
            {
                int argCount = env.ArgCount;
                if (argCount >= 8)
                {
                    int i = 0;
                    for (; i + 2 <= argCount - 6; i += 2)
                    {
                        param.Line(ref env, env.X + env.Eval(i), env.Y + env.Eval(i + 1));
                    }
                    RCurve(ref env, ref param, i);
                }
                env.ClearArgs();
                break;
            }
            case 26 or 27: // vvcurveto, hhcurveto
            {
                bool vv = op == 26;
                int i = 0;
                double x1 = env.X, y1 = env.Y;
                if ((env.ArgCount & 1) != 0)
                {
                    if (vv)
                    {
                        x1 += env.Eval(i++);
                    }
                    else
                    {
                        y1 += env.Eval(i++);
                    }
                }
                for (; i + 4 <= env.ArgCount; i += 4)
                {
                    if (vv)
                    {
                        y1 += env.Eval(i);
                    }
                    else
                    {
                        x1 += env.Eval(i);
                    }
                    double x2 = x1 + env.Eval(i + 1), y2 = y1 + env.Eval(i + 2);
                    double x3 = vv ? x2 : x2 + env.Eval(i + 3), y3 = vv ? y2 + env.Eval(i + 3) : y2;
                    param.Curve(ref env, x1, y1, x2, y2, x3, y3);
                    (x1, y1) = (env.X, env.Y);
                }
                env.ClearArgs();
                break;
            }
            case 30 or 31: // vhcurveto, hvcurveto
                HvCurve(ref env, ref param, horizontalFirst: op == 31);
                env.ClearArgs();
                break;
            case 0x100 + 34: // hflex
            case 0x100 + 35: // flex
            case 0x100 + 36: // hflex1
            case 0x100 + 37: // flex1
                Flex(ref env, ref param, op - 0x100);
                env.ClearArgs();
                break;
            case 16: // blend
                Blend(ref env);
                break;
            case 15: // vsindex
            {
                uint index = env.PopUInt();
                if (env.SeenVsindex || env.SeenBlend)
                {
                    env.StrError = true;
                }
                else
                {
                    env.Ivs = index;
                }
                env.SeenVsindex = true;
                env.ClearArgs();
                break;
            }
            case 28: // shortint
                env.Push((short)((env.StrAt(0) << 8) | env.StrAt(1)));
                env.Inc(2);
                break;
            case >= 32 and <= 246:
                env.Push(op - 139);
                break;
            case >= 247 and <= 250:
                env.Push(((op - 247) * 256) + env.StrAt(0) + 108);
                env.Inc(1);
                break;
            case >= 251 and <= 254:
                env.Push((-(op - 251) * 256) - env.StrAt(0) - 108);
                env.Inc(1);
                break;
            default:
                // Invalid or unknown operator.
                env.ClearArgs();
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RCurve<TParam>(ref CsEnv env, ref TParam param, int i)
        where TParam : IPathParam, allows ref struct
    {
        double x1 = env.X + env.Eval(i), y1 = env.Y + env.Eval(i + 1);
        double x2 = x1 + env.Eval(i + 2), y2 = y1 + env.Eval(i + 3);
        double x3 = x2 + env.Eval(i + 4), y3 = y2 + env.Eval(i + 5);
        param.Curve(ref env, x1, y1, x2, y2, x3, y3);
    }

    /// <summary><c>path_procs_t::hlineto</c> / <c>vlineto</c>.</summary>
    private static void LineTo<TParam>(ref CsEnv env, ref TParam param, bool horizontal)
        where TParam : IPathParam, allows ref struct
    {
        int i = 0;
        for (; i + 2 <= env.ArgCount; i += 2)
        {
            double x = env.X, y = env.Y;
            if (horizontal)
            {
                x += env.Eval(i);
            }
            else
            {
                y += env.Eval(i);
            }
            param.Line(ref env, x, y);
            if (horizontal)
            {
                y += env.Eval(i + 1);
            }
            else
            {
                x += env.Eval(i + 1);
            }
            param.Line(ref env, x, y);
        }
        if (i < env.ArgCount)
        {
            double x = env.X, y = env.Y;
            if (horizontal)
            {
                x += env.Eval(i);
            }
            else
            {
                y += env.Eval(i);
            }
            param.Line(ref env, x, y);
        }
    }

    /// <summary><c>path_procs_t::hvcurveto</c> (<paramref name="horizontalFirst"/>) / <c>vhcurveto</c>.</summary>
    private static void HvCurve<TParam>(ref CsEnv env, ref TParam param, bool horizontalFirst)
        where TParam : IPathParam, allows ref struct
    {
        bool h = horizontalFirst;
        int count = env.ArgCount;
        int i = 0;
        if ((count % 8) >= 4)
        {
            double x1 = env.X, y1 = env.Y;
            if (h)
            {
                x1 += env.Eval(i);
            }
            else
            {
                y1 += env.Eval(i);
            }
            double x2 = x1 + env.Eval(i + 1), y2 = y1 + env.Eval(i + 2);
            double x3 = h ? x2 : x2 + env.Eval(i + 3), y3 = h ? y2 + env.Eval(i + 3) : y2;
            i += 4;
            for (; i + 8 <= count; i += 8)
            {
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);
                x1 = env.X;
                y1 = env.Y;
                if (h)
                {
                    y1 += env.Eval(i);
                }
                else
                {
                    x1 += env.Eval(i);
                }
                x2 = x1 + env.Eval(i + 1);
                y2 = y1 + env.Eval(i + 2);
                if (h)
                {
                    (x3, y3) = (x2 + env.Eval(i + 3), y2);
                }
                else
                {
                    (x3, y3) = (x2, y2 + env.Eval(i + 3));
                }
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);

                (x1, y1) = (x3, y3);
                if (h)
                {
                    x1 += env.Eval(i + 4);
                }
                else
                {
                    y1 += env.Eval(i + 4);
                }
                x2 = x1 + env.Eval(i + 5);
                y2 = y1 + env.Eval(i + 6);
                if (h)
                {
                    (x3, y3) = (x2, y2 + env.Eval(i + 7));
                }
                else
                {
                    (x3, y3) = (x2 + env.Eval(i + 7), y2);
                }
            }
            if (i < count)
            {
                if (h)
                {
                    x3 += env.Eval(i);
                }
                else
                {
                    y3 += env.Eval(i);
                }
            }
            param.Curve(ref env, x1, y1, x2, y2, x3, y3);
        }
        else
        {
            for (; i + 8 <= count; i += 8)
            {
                double x1 = env.X, y1 = env.Y;
                if (h)
                {
                    x1 += env.Eval(i);
                }
                else
                {
                    y1 += env.Eval(i);
                }
                double x2 = x1 + env.Eval(i + 1), y2 = y1 + env.Eval(i + 2);
                double x3 = h ? x2 : x2 + env.Eval(i + 3), y3 = h ? y2 + env.Eval(i + 3) : y2;
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);

                (x1, y1) = (x3, y3);
                if (h)
                {
                    y1 += env.Eval(i + 4);
                }
                else
                {
                    x1 += env.Eval(i + 4);
                }
                x2 = x1 + env.Eval(i + 5);
                y2 = y1 + env.Eval(i + 6);
                if (h)
                {
                    (x3, y3) = (x2 + env.Eval(i + 7), y2);
                }
                else
                {
                    (x3, y3) = (x2, y2 + env.Eval(i + 7));
                }
                if ((count - i < 16) && ((count & 1) != 0))
                {
                    if (h)
                    {
                        y3 += env.Eval(i + 8);
                    }
                    else
                    {
                        x3 += env.Eval(i + 8);
                    }
                }
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);
            }
        }
    }

    /// <summary><c>path_procs_t::hflex / flex / hflex1 / flex1</c>.</summary>
    private static void Flex<TParam>(ref CsEnv env, ref TParam param, int op)
        where TParam : IPathParam, allows ref struct
    {
        double x0 = env.X, y0 = env.Y;
        switch (op)
        {
            case 34 when env.ArgCount == 7:
            {
                double x1 = x0 + env.Eval(0), y1 = y0;
                double x2 = x1 + env.Eval(1), y2 = y1 + env.Eval(2);
                double x3 = x2 + env.Eval(3), y3 = y2;
                double x4 = x3 + env.Eval(4), y4 = y3;
                double x5 = x4 + env.Eval(5), y5 = y1;
                double x6 = x5 + env.Eval(6), y6 = y5;
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);
                param.Curve(ref env, x4, y4, x5, y5, x6, y6);
                break;
            }
            case 35 when env.ArgCount == 13:
            {
                double x1 = x0 + env.Eval(0), y1 = y0 + env.Eval(1);
                double x2 = x1 + env.Eval(2), y2 = y1 + env.Eval(3);
                double x3 = x2 + env.Eval(4), y3 = y2 + env.Eval(5);
                double x4 = x3 + env.Eval(6), y4 = y3 + env.Eval(7);
                double x5 = x4 + env.Eval(8), y5 = y4 + env.Eval(9);
                double x6 = x5 + env.Eval(10), y6 = y5 + env.Eval(11);
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);
                param.Curve(ref env, x4, y4, x5, y5, x6, y6);
                break;
            }
            case 36 when env.ArgCount == 9:
            {
                double x1 = x0 + env.Eval(0), y1 = y0 + env.Eval(1);
                double x2 = x1 + env.Eval(2), y2 = y1 + env.Eval(3);
                double x3 = x2 + env.Eval(4), y3 = y2;
                double x4 = x3 + env.Eval(5), y4 = y3;
                double x5 = x4 + env.Eval(6), y5 = y4 + env.Eval(7);
                double x6 = x5 + env.Eval(8), y6 = y0;
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);
                param.Curve(ref env, x4, y4, x5, y5, x6, y6);
                break;
            }
            case 37 when env.ArgCount == 11:
            {
                double dx = 0, dy = 0;
                for (int i = 0; i < 10; i += 2)
                {
                    dx += env.Eval(i);
                    dy += env.Eval(i + 1);
                }
                double x1 = x0 + env.Eval(0), y1 = y0 + env.Eval(1);
                double x2 = x1 + env.Eval(2), y2 = y1 + env.Eval(3);
                double x3 = x2 + env.Eval(4), y3 = y2 + env.Eval(5);
                double x4 = x3 + env.Eval(6), y4 = y3 + env.Eval(7);
                double x5 = x4 + env.Eval(8), y5 = y4 + env.Eval(9);
                double x6, y6;
                if (Math.Abs(dx) > Math.Abs(dy))
                {
                    x6 = x5 + env.Eval(10);
                    y6 = y0;
                }
                else
                {
                    x6 = x0;
                    y6 = y5 + env.Eval(10);
                }
                param.Curve(ref env, x1, y1, x2, y2, x3, y3);
                param.Curve(ref env, x4, y4, x5, y5, x6, y6);
                break;
            }
            default:
                env.Error = true;
                break;
        }
    }

    /// <summary><c>cff2_cs_opset_t::process_blend</c> for plain numbers (deltas applied in place).</summary>
    private static void Blend(ref CsEnv env)
    {
        ReadOnlySpan<byte> t = env.T;
        if (!env.SeenBlend)
        {
            env.RegionCount = (int)(env.VarStore != 0 ? RegionIndexCount(t, env.VarStore, env.Ivs) : 0);
            if (env.DoBlend)
            {
                int regionList = (int)R.U32(t, env.VarStore + 2);
                int axisCount = regionList != 0 ? R.U16(t, env.VarStore + regionList) : 0;
                // Evaluating the scalars walks up to axisCount axes for each region index.
                if (!env.SpendBudget(env.RegionCount, Math.Max(1, axisCount)))
                {
                    env.StrError = true;
                }
                else
                {
                    env.RentedScalars = System.Buffers.ArrayPool<float>.Shared.Rent(Math.Max(1, env.RegionCount));
                    env.Scalars = env.RentedScalars.AsSpan(0, env.RegionCount);
                    RegionScalars(t, env.VarStore, env.Ivs, env.Coords, env.Scalars);
                }
            }
            env.SeenBlend = true;
        }
        int k = env.RegionCount;
        uint n = env.PopUInt();
        int count = env.ArgCount;
        long total = (long)(k + 1) * n;
        if (total > count)
        {
            env.StrError = true;
            return;
        }
        // Charge the default values too: with no regions the same operands can be blended over and over.
        if (!env.SpendBudget(1, total))
        {
            env.StrError = true;
            return;
        }
        int start = count - (int)total;
        Span<float> scalars = env.Scalars;
        if (env.DoBlend && scalars.Length == k)
        {
            for (int i = 0; i < (int)n; i++)
            {
                double v = 0;
                int deltas = start + (int)n + (i * k);
                for (int j = 0; j < k; j++)
                {
                    v += (double)scalars[j] * env.Args[deltas + j];
                }
                env.Args[start + i] += v;
            }
        }
        // Pop off the deltas, leaving the (blended) default values.
        env.ArgCount -= k * (int)n;
    }

    private static void RegionScalars(ReadOnlySpan<byte> t, int store, uint ivs, ReadOnlySpan<int> coords, Span<float> scalars)
    {
        scalars.Clear();
        int dataCount = R.U16(t, store + 6);
        if (ivs >= dataCount)
        {
            return;
        }
        uint data = R.U32(t, store + 8 + ((int)ivs * 4));
        if (data == 0)
        {
            return;
        }
        int d = store + (int)data;
        int regionIndexCount = Math.Min(R.U16(t, d + 4), scalars.Length);
        int regionList = (int)R.U32(t, store + 2);
        int rl = regionList != 0 ? store + regionList : 0;
        for (int i = 0; i < regionIndexCount; i++)
        {
            scalars[i] = ItemVariationStore.EvaluateRegion(t, rl, R.U16(t, d + 6 + (i * 2)), coords);
        }
    }
}

/// <summary>
/// <c>hb_draw_session_t</c> over a sink: move_to only records the point, a path opens at the
/// first segment, and closing a path draws a line back to its start when it is not there.
/// </summary>
internal ref struct DrawSession<TSink>
    where TSink : IGlyphOutlineSink
{
    private ref TSink _sink;
    private readonly OutlineTransform _t;
    private bool _open;
    private float _startX, _startY, _x, _y;

    public DrawSession(ref TSink sink, OutlineTransform transform)
    {
        _sink = ref sink;
        _t = transform;
    }

    public void MoveTo(float x, float y)
    {
        if (_open)
        {
            ClosePath();
        }
        _x = x;
        _y = y;
    }

    private void StartPath()
    {
        System.Numerics.Vector2 p = _t.Apply(_x, _y);
        _sink.MoveTo(p.X, p.Y);
        _open = true;
        _startX = _x;
        _startY = _y;
    }

    public void LineTo(float x, float y)
    {
        if (!_open)
        {
            StartPath();
        }
        System.Numerics.Vector2 p = _t.Apply(x, y);
        _sink.LineTo(p.X, p.Y);
        _x = x;
        _y = y;
    }

    public void QuadraticTo(float cx, float cy, float x, float y)
    {
        if (!_open)
        {
            StartPath();
        }
        System.Numerics.Vector2 c = _t.Apply(cx, cy), p = _t.Apply(x, y);
        _sink.QuadraticTo(c.X, c.Y, p.X, p.Y);
        _x = x;
        _y = y;
    }

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        if (!_open)
        {
            StartPath();
        }
        System.Numerics.Vector2 a = _t.Apply(c1x, c1y), b = _t.Apply(c2x, c2y), p = _t.Apply(x, y);
        _sink.CubicTo(a.X, a.Y, b.X, b.Y, p.X, p.Y);
        _x = x;
        _y = y;
    }

    public void ClosePath()
    {
        if (_open)
        {
            if (_startX != _x || _startY != _y)
            {
                System.Numerics.Vector2 p = _t.Apply(_startX, _startY);
                _sink.LineTo(p.X, p.Y);
            }
            _sink.Close();
        }
        _open = false;
        _startX = _x = _startY = _y = 0;
    }
}
