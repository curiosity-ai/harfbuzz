// Port of skrifa 0.40 outline/cff/mod.rs for CFF (version 1) tables: Outlines, Subfont, the private
// and font DICTs, the font matrix and scale, and the sink chain swash's hinted drawing goes through
// (HintingSink, HintedTransformingSink, NopFilteringSink, PenSink). CFF2 is not supported.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.Cff;

/// <summary>One subfont (FD) at one size: scale, font matrix, local subrs and blue zones.</summary>
internal sealed class CffSubfont
{
    public int Scale;
    public bool HasScale;
    public bool HasSubrs;
    public CffIndex Subrs;
    public bool HasMatrix;
    public FixedMatrix Matrix;
    public readonly CffHintState HintState = new();
}

/// <summary>The CFF outlines of a font (skrifa's <c>cff::Outlines</c>).</summary>
internal sealed class CffOutlines
{
    public readonly ReadOnlyMemory<byte> Table;
    private readonly CffIndex _globalSubrs;
    private readonly CffIndex _charstrings;
    private readonly CffIndex _fontDicts;
    private readonly int _fdSelect = -1;
    private readonly int _topPrivateStart, _topPrivateEnd;
    private readonly bool _hasTopMatrix;
    private readonly FixedMatrix _topMatrix;
    private readonly int _topUpem;
    public readonly int UnitsPerEm;

    /// <summary>The Top DICT's charset offset for implied seac, or -1 (no charset entry, or a CID-keyed font).</summary>
    private readonly int _seacCharset = -1;

    private CffOutlines(ReadOnlyMemory<byte> table, int upem)
    {
        Table = table;
        UnitsPerEm = upem;
        var t = table.Span;
        if (t.Length < 4)
        {
            throw CffIndex.Error;
        }
        int hdrSize = t[2];
        if (hdrSize < 4)
        {
            throw CffIndex.Error;
        }
        var names = CffIndex.Read(t, hdrSize);
        int p = hdrSize + names.SizeInBytes(t);
        var topDicts = CffIndex.Read(t, p);
        p += topDicts.SizeInBytes(t);
        var strings = CffIndex.Read(t, p);
        p += strings.SizeInBytes(t);
        _globalSubrs = CffIndex.Read(t, p);
        var (start, length) = topDicts.Get(t, 0);
        var top = new CffDictValues { CharstringsOffset = -1, FdArrayOffset = -1, FdSelectOffset = -1, Hints = CffHintParams.Default() };
        CffDictParser.Parse(t.Slice(start, length), ref top);
        _charstrings = top.CharstringsOffset >= 0 ? CffIndex.New(t, Math.Min(top.CharstringsOffset, t.Length)) : CffIndex.Empty;
        if (top.CharstringsOffset > t.Length)
        {
            throw CffIndex.Error;
        }
        _fontDicts = top.FdArrayOffset >= 0 ? CffIndex.New(t, top.FdArrayOffset <= t.Length ? top.FdArrayOffset : throw CffIndex.Error) : CffIndex.Empty;
        if (top.FdSelectOffset >= 0)
        {
            if (top.FdSelectOffset >= t.Length)
            {
                throw CffIndex.Error;
            }
            int format = t[top.FdSelectOffset];
            if (format is not (0 or 3))
            {
                throw CffIndex.Error;
            }
            _fdSelect = top.FdSelectOffset;
        }
        if (top.HasPrivate)
        {
            _topPrivateStart = top.PrivateStart;
            _topPrivateEnd = top.PrivateEnd;
        }
        if (top.HasCharset && !top.HasRos && top.CharstringsOffset >= 0)
        {
            // read-fonts' Cff::charset; a negative offset fails like an out-of-bounds one.
            _seacCharset = top.CharsetOffset >= 0 ? top.CharsetOffset : int.MaxValue;
        }
        if (top.HasFontMatrix)
        {
            _hasTopMatrix = true;
            (_topMatrix, _topUpem) = CffDictParser.Normalize(top.FontMatrix, top.FontMatrixUpem);
        }
    }

    public static CffOutlines? TryCreate(FontFace face)
    {
        var tables = new SfntTables(face);
        var cff = tables.Get("CFF ");
        var head = tables.Get("head").Span;
        if (cff.IsEmpty || head.Length < 54 || tables.Get("hmtx").IsEmpty)
        {
            return null;
        }
        try
        {
            return new CffOutlines(cff, U16(head, 18));
        }
        catch (Exception e) when (e is CffException or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public int GlyphCount => _charstrings.Count;

    public int SubfontCount => Math.Max(_fontDicts.Count, 1);

    public int SubfontIndex(int glyph)
    {
        if (_fdSelect < 0)
        {
            return 0;
        }
        var t = Table.Span;
        int at = _fdSelect;
        if (t[at] == 0)
        {
            int i = at + 1 + glyph;
            return i < t.Length ? t[i] : 0;
        }
        // Format 3: ranges of (first glyph, fd), binary searched by first glyph.
        if (at + 3 > t.Length)
        {
            return 0;
        }
        int count = U16(t, at + 1);
        int ranges = at + 3;
        count = Math.Min(count, (t.Length - ranges) / 3);
        int lo = 0, hi = count;
        int found = -1;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            int first = U16(t, ranges + mid * 3);
            if (first == glyph)
            {
                found = mid;
                break;
            }
            if (first < glyph)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        int ix = found >= 0 ? found : Math.Max(lo - 1, 0);
        return ix < count ? t[ranges + ix * 3 + 2] : 0;
    }

    /// <summary>skrifa's <c>Outlines::subfont</c>; throws <see cref="CffException"/> when the DICTs are malformed.</summary>
    public void SetupSubfont(CffSubfont subfont, int index, float? size)
    {
        var t = Table.Span;
        int privateStart, privateEnd;
        bool hasFdMatrix = false;
        FixedMatrix fdMatrix = default;
        int fdUpem = 0;
        if (_fontDicts.Count != 0)
        {
            var (start, length) = _fontDicts.Get(t, index);
            var fd = new CffDictValues { Hints = CffHintParams.Default() };
            CffDictParser.Parse(t.Slice(start, length), ref fd);
            if (!fd.HasPrivate)
            {
                throw CffIndex.Error;
            }
            privateStart = fd.PrivateStart;
            privateEnd = fd.PrivateEnd;
            hasFdMatrix = fd.HasFontMatrix;
            fdMatrix = fd.FontMatrix;
            fdUpem = fd.FontMatrixUpem;
        }
        else
        {
            privateStart = _topPrivateStart;
            privateEnd = _topPrivateEnd;
        }
        if (privateEnd > t.Length || privateStart > privateEnd)
        {
            throw CffIndex.Error;
        }
        var priv = new CffDictValues { Hints = CffHintParams.Default() };
        CffDictParser.Parse(t.Slice(privateStart, privateEnd - privateStart), ref priv);
        int upem = UnitsPerEm;
        bool hasScale = false;
        int scale = 0;
        if (size is { } ppem && upem > 0)
        {
            hasScale = true;
            scale = HintMath.Div(TrueType.TtOutlines.FloatToIntSaturating(ppem * 64f), upem);
        }
        bool hasMatrix = false;
        FixedMatrix matrix = default;
        int matrixUpem = 0;
        if (_hasTopMatrix)
        {
            if (hasFdMatrix)
            {
                int scaling = _topUpem > 1 && fdUpem > 1 ? Math.Min(_topUpem, fdUpem) : 1;
                FixedMatrix m = MatrixMulScaled(_topMatrix, fdMatrix, scaling);
                int mu = HintMath.MulDiv(fdUpem, _topUpem, scaling);
                (matrix, matrixUpem) = CffDictParser.Normalize(m, mu);
            }
            else
            {
                (matrix, matrixUpem) = (_topMatrix, _topUpem);
            }
            hasMatrix = true;
        }
        else if (hasFdMatrix)
        {
            (matrix, matrixUpem) = CffDictParser.Normalize(fdMatrix, fdUpem);
            hasMatrix = true;
        }
        if (hasMatrix && matrixUpem != upem)
        {
            int original = hasScale ? scale : 64 << 16;
            scale = HintMath.MulDiv(original, upem, matrixUpem);
            hasScale = true;
        }
        if (hasMatrix && matrix.IsIdentity)
        {
            hasMatrix = false;
        }
        subfont.HasScale = hasScale;
        subfont.Scale = scale;
        subfont.HasMatrix = hasMatrix;
        subfont.Matrix = matrix;
        subfont.HasSubrs = priv.HasSubrs;
        if (priv.HasSubrs)
        {
            long subrsOffset = (long)privateStart + priv.SubrsOffset;
            if (priv.SubrsOffset < 0 || subrsOffset > int.MaxValue)
            {
                throw CffIndex.Error;
            }
            subfont.Subrs = subrsOffset <= t.Length ? CffIndex.New(t, (int)subrsOffset) : throw CffIndex.Error;
        }
        int hintScale = (int)(Math.Min((long)(hasScale ? scale : 0x10000) + 32, int.MaxValue) / 64);
        subfont.HintState.Setup(priv.Hints, hintScale);
    }

    private static FixedMatrix MatrixMulScaled(in FixedMatrix a, in FixedMatrix b, int scaling)
    {
        int val = scaling << 16;
        return new FixedMatrix
        {
            Xx = unchecked(HintMath.MulDiv(a.Xx, b.Xx, val) + HintMath.MulDiv(a.Xy, b.Yx, val)),
            Yx = unchecked(HintMath.MulDiv(a.Yx, b.Xx, val) + HintMath.MulDiv(a.Yy, b.Yx, val)),
            Xy = unchecked(HintMath.MulDiv(a.Xx, b.Xy, val) + HintMath.MulDiv(a.Xy, b.Yy, val)),
            Yy = unchecked(HintMath.MulDiv(a.Yx, b.Xy, val) + HintMath.MulDiv(a.Yy, b.Yy, val)),
            Dx = unchecked(HintMath.MulDiv(b.Dx, a.Xx, val) + HintMath.MulDiv(b.Dy, a.Xy, val)),
            Dy = unchecked(HintMath.MulDiv(b.Dx, a.Yx, val) + HintMath.MulDiv(b.Dy, a.Yy, val)),
        };
    }

    /// <summary>Gets the charstring of <paramref name="glyph"/> as a (start, length) range of the table.</summary>
    public (int Start, int Length) Charstring(int glyph) => _charstrings.Get(Table.Span, glyph);

    public CffIndex GlobalSubrs => _globalSubrs;

    public CffIndex Charstrings => _charstrings;

    public int SeacCharset => _seacCharset;
}

/// <summary>Draws CFF glyphs through skrifa's sink chain into a <see cref="HintedOutline"/>.</summary>
internal sealed class CffGlyphDrawer
{
    private readonly CffCharstringEvaluator _evaluator = new();
    private readonly CffHintingSink _hinting = new();
    private readonly HintedTransformingSink _transform = new();
    private readonly ScalingSink _scaling = new();
    private readonly NopFilteringSink _filter = new();
    private readonly PenSink _pen = new();

    /// <summary>skrifa's <c>cff::Outlines::draw</c>. Returns false when the charstring cannot be evaluated.</summary>
    public bool Draw(CffOutlines outlines, CffSubfont subfont, int glyph, bool hint, HintedOutline output)
    {
        output.Clear();
        var table = outlines.Table.Span;
        try
        {
            var (start, length) = outlines.Charstring(glyph);
            _pen.Output = output;
            _filter.Reset(_pen);
            bool applyHinting = hint && subfont.HasScale;
            ICffSink head;
            if (subfont.HasMatrix)
            {
                if (applyHinting)
                {
                    _transform.Reset(_filter, subfont.Matrix);
                    _hinting.Reset(subfont.HintState, _transform);
                    head = _hinting;
                }
                else
                {
                    _scaling.Reset(_filter, subfont.Matrix, true, subfont.HasScale, subfont.Scale);
                    head = _scaling;
                }
            }
            else if (applyHinting)
            {
                _hinting.Reset(subfont.HintState, _filter);
                head = _hinting;
            }
            else
            {
                _scaling.Reset(_filter, default, false, subfont.HasScale, subfont.Scale);
                head = _scaling;
            }
            _evaluator.Evaluate(table, outlines.Charstrings, outlines.GlobalSubrs, subfont.Subrs, subfont.HasSubrs, outlines.SeacCharset, table.Slice(start, length), head);
            if (applyHinting)
            {
                _hinting.Finish();
            }
            _filter.Finish();
            output.MaybeClose();
            return true;
        }
        catch (Exception e) when (e is CffException or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            output.Clear();
            return false;
        }
    }

    private static (int X, int Y) Transform(in FixedMatrix m, int x, int y) =>
        (unchecked(HintMath.Mul(m.Xx, x) + HintMath.Mul(m.Xy, y) + m.Dx), unchecked(HintMath.Mul(m.Yx, x) + HintMath.Mul(m.Yy, y) + m.Dy));

    private abstract class ForwardingSink : ICffSink
    {
        protected ICffSink Inner = null!;

        public abstract void MoveTo(int x, int y);

        public abstract void LineTo(int x, int y);

        public abstract void CurveTo(int cx0, int cy0, int cx1, int cy1, int x, int y);

        public virtual void Close() => Inner.Close();

        public void HStem(int y, int dy) => Inner.HStem(y, dy);

        public void VStem(int x, int dx) => Inner.VStem(x, dx);

        public void HintMask(ReadOnlySpan<byte> mask) => Inner.HintMask(mask);

        public void CounterMask(ReadOnlySpan<byte> mask) => Inner.CounterMask(mask);

        public void ClearHints() => Inner.ClearHints();
    }

    /// <summary>Applies the font matrix to hinted 26.6-in-16.16 coordinates.</summary>
    private sealed class HintedTransformingSink : ForwardingSink
    {
        private FixedMatrix _m;

        public void Reset(ICffSink inner, in FixedMatrix m)
        {
            Inner = inner;
            _m = m;
        }

        private (int, int) T(int x, int y)
        {
            var (a, b) = Transform(_m, x >> 10, y >> 10);
            return (a << 10, b << 10);
        }

        public override void MoveTo(int x, int y)
        {
            var (a, b) = T(x, y);
            Inner.MoveTo(a, b);
        }

        public override void LineTo(int x, int y)
        {
            var (a, b) = T(x, y);
            Inner.LineTo(a, b);
        }

        public override void CurveTo(int cx0, int cy0, int cx1, int cy1, int x, int y)
        {
            var (a, b) = T(cx0, cy0);
            var (c, d) = T(cx1, cy1);
            var (e, f) = T(x, y);
            Inner.CurveTo(a, b, c, d, e, f);
        }
    }

    /// <summary>skrifa's <c>ScalingSink26Dot6</c> and <c>ScalingTransformingSink</c> (unhinted drawing).</summary>
    private sealed class ScalingSink : ForwardingSink
    {
        private FixedMatrix _m;
        private bool _hasMatrix, _hasScale;
        private int _scale;

        public void Reset(ICffSink inner, in FixedMatrix m, bool hasMatrix, bool hasScale, int scale)
        {
            Inner = inner;
            _m = m;
            _hasMatrix = hasMatrix;
            _hasScale = hasScale;
            _scale = scale;
        }

        private (int, int) T(int x, int y)
        {
            int bx = HintMath.Mul(x, 0x400) >> 10;
            int by = HintMath.Mul(y, 0x400) >> 10;
            if (_hasMatrix)
            {
                (bx, by) = Transform(_m, bx, by);
            }
            return _hasScale ? (HintMath.Mul(bx, _scale) << 10, HintMath.Mul(by, _scale) << 10) : (bx << 16, by << 16);
        }

        public override void MoveTo(int x, int y)
        {
            var (a, b) = T(x, y);
            Inner.MoveTo(a, b);
        }

        public override void LineTo(int x, int y)
        {
            var (a, b) = T(x, y);
            Inner.LineTo(a, b);
        }

        public override void CurveTo(int cx0, int cy0, int cx1, int cy1, int x, int y)
        {
            var (a, b) = T(cx0, cy0);
            var (c, d) = T(cx1, cy1);
            var (e, f) = T(x, y);
            Inner.CurveTo(a, b, c, d, e, f);
        }
    }

    /// <summary>skrifa's <c>NopFilteringSink</c>: drops degenerate lines and the closing line back to the start.</summary>
    private sealed class NopFilteringSink : ForwardingSink
    {
        private enum Pending : byte
        {
            None,
            Move,
            Line,
            Curve,
        }

        private bool _isOpen;
        private bool _hasStart;
        private int _startX, _startY;
        private Pending _pending;
        private int _p0, _p1, _p2, _p3, _p4, _p5;

        public void Reset(ICffSink inner)
        {
            Inner = inner;
            _isOpen = false;
            _hasStart = false;
            _pending = Pending.None;
        }

        private void FlushPending(bool forClose)
        {
            Pending pending = _pending;
            _pending = Pending.None;
            switch (pending)
            {
                case Pending.Move:
                    if (!forClose)
                    {
                        _isOpen = true;
                        Inner.MoveTo(_p0, _p1);
                        _hasStart = true;
                        _startX = _p0;
                        _startY = _p1;
                    }
                    break;
                case Pending.Line:
                    if (!forClose || !_hasStart || _startX != _p0 || _startY != _p1)
                    {
                        Inner.LineTo(_p0, _p1);
                    }
                    break;
                case Pending.Curve:
                    Inner.CurveTo(_p0, _p1, _p2, _p3, _p4, _p5);
                    break;
            }
        }

        public void Finish() => Close();

        public override void MoveTo(int x, int y)
        {
            _pending = Pending.Move;
            _p0 = x;
            _p1 = y;
        }

        public override void LineTo(int x, int y)
        {
            bool same = _pending switch
            {
                Pending.Move or Pending.Line => _p0 == x && _p1 == y,
                Pending.Curve => _p4 == x && _p5 == y,
                _ => false,
            };
            if (same)
            {
                return;
            }
            FlushPending(false);
            _pending = Pending.Line;
            _p0 = x;
            _p1 = y;
        }

        public override void CurveTo(int cx0, int cy0, int cx1, int cy1, int x, int y)
        {
            FlushPending(false);
            _pending = Pending.Curve;
            (_p0, _p1, _p2, _p3, _p4, _p5) = (cx0, cy0, cx1, cy1, x, y);
        }

        public override void Close()
        {
            FlushPending(true);
            if (_isOpen)
            {
                Inner.Close();
                _isOpen = false;
            }
        }
    }

    /// <summary>skrifa's <c>PenSink</c> into swash's outline: 16.16 → f32 pixels.</summary>
    private sealed class PenSink : ICffSink
    {
        public HintedOutline Output = null!;

        private static float F(int v) => v * (1f / 65536f);

        public void MoveTo(int x, int y) => Output.MoveTo(F(x), F(y));

        public void LineTo(int x, int y) => Output.LineTo(F(x), F(y));

        public void CurveTo(int cx0, int cy0, int cx1, int cy1, int x, int y) => Output.CubicTo(F(cx0), F(cy0), F(cx1), F(cy1), F(x), F(y));

        public void Close() => Output.Close();

        public void HStem(int y, int dy)
        {
        }

        public void VStem(int x, int dx)
        {
        }

        public void HintMask(ReadOnlySpan<byte> mask)
        {
        }

        public void CounterMask(ReadOnlySpan<byte> mask)
        {
        }

        public void ClearHints()
        {
        }
    }
}
