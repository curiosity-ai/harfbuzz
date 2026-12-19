// Port of read-fonts 0.37 tables/postscript/charstring.rs and stack.rs: the Type 2 (and CFF2) charstring
// evaluator in 16.16 fixed point, emitting commands to a sink (skrifa's CommandSink).
namespace HarfBuzz.Raster.Hinting.Cff;

/// <summary>Receives charstring commands in 16.16 font units (read-fonts' <c>CommandSink</c>).</summary>
internal interface ICffSink
{
    void MoveTo(int x, int y);

    void LineTo(int x, int y);

    void CurveTo(int cx0, int cy0, int cx1, int cy1, int x, int y);

    void Close();

    void HStem(int y, int dy);

    void VStem(int x, int dx);

    void HintMask(ReadOnlySpan<byte> mask);

    void CounterMask(ReadOnlySpan<byte> mask);

    void ClearHints();
}

/// <summary>The charstring evaluator; one instance is reused for every glyph.</summary>
internal sealed class CffCharstringEvaluator
{
    private const int MaxStack = 513;
    private const int NestingDepthLimit = 10;

    private readonly int[] _values = new int[MaxStack];
    private readonly bool[] _isFixed = new bool[MaxStack];
    private int _top;
    private int _stackIx;
    private bool _isOpen, _haveReadWidth;
    private int _stemCount;
    private int _x, _y;

    private CffIndex _globalSubrs, _subrs, _charstrings;
    private bool _hasSubrs;
    private int _seacCharset;
    private CffBlendState? _blend;
    private ICffSink _sink = null!;

    private static readonly PointMode[] S_DxDy_DxDy_DxDy_DxDy_DxDy_DxDy = [PointMode.DxDy, PointMode.DxDy, PointMode.DxDy, PointMode.DxDy, PointMode.DxDy, PointMode.DxDy];
    private static readonly PointMode[] S_DxY_DxDy_DxY_DxY_DxInitialY_DxY = [PointMode.DxY, PointMode.DxDy, PointMode.DxY, PointMode.DxY, PointMode.DxInitialY, PointMode.DxY];
    private static readonly PointMode[] S_DxDy_DxDy_DxY_DxY_DxDy_DxInitialY = [PointMode.DxDy, PointMode.DxDy, PointMode.DxY, PointMode.DxY, PointMode.DxDy, PointMode.DxInitialY];
    private static readonly PointMode[] S_DxDy_DxDy_DxDy_DxDy_DxDy_DLargerCoordDist = [PointMode.DxDy, PointMode.DxDy, PointMode.DxDy, PointMode.DxDy, PointMode.DxDy, PointMode.DLargerCoordDist];
    private static readonly PointMode[] S_DxY_DxDy_DxY = [PointMode.DxY, PointMode.DxDy, PointMode.DxY];
    private static readonly PointMode[] S_DxY_DxDy_MaybeDxDy = [PointMode.DxY, PointMode.DxDy, PointMode.MaybeDxDy];
    private static readonly PointMode[] S_XDy_DxDy_DxMaybeDy = [PointMode.XDy, PointMode.DxDy, PointMode.DxMaybeDy];
    private static readonly PointMode[] S_DxDy_DxDy_DxDy = [PointMode.DxDy, PointMode.DxDy, PointMode.DxDy];
    private static readonly PointMode[] S_XDy_DxDy_XDy = [PointMode.XDy, PointMode.DxDy, PointMode.XDy];

    private enum PointMode : byte
    {
        DxDy,
        XDy,
        DxY,
        DxInitialY,
        DLargerCoordDist,
        DxMaybeDy,
        MaybeDxDy,
    }

    /// <summary>Evaluates a charstring without implied seac or blend support.</summary>
    public void Evaluate(ReadOnlySpan<byte> table, CffIndex globalSubrs, CffIndex subrs, bool hasSubrs, ReadOnlySpan<byte> charstring, ICffSink sink) =>
        Evaluate(table, CffIndex.Empty, globalSubrs, subrs, hasSubrs, -1, null, charstring, sink);

    /// <summary>
    /// Evaluates a glyph's charstring (read-fonts' <c>evaluate</c>); throws <see cref="CffException"/> on errors.
    /// <paramref name="seacCharset"/> is the Top DICT's charset offset for implied seac, or &lt; 0 when there is none
    /// (CID-keyed fonts, CFF2). <paramref name="blend"/> serves <c>vsindex</c> and <c>blend</c> (CFF2 with a variation
    /// store); without it those operators fail.
    /// </summary>
    public void Evaluate(ReadOnlySpan<byte> table, CffIndex charstrings, CffIndex globalSubrs, CffIndex subrs, bool hasSubrs, int seacCharset, CffBlendState? blend, ReadOnlySpan<byte> charstring, ICffSink sink)
    {
        _charstrings = charstrings;
        _seacCharset = seacCharset;
        _blend = blend;
        Array.Clear(_values);
        Array.Clear(_isFixed);
        _top = 0;
        _stackIx = 0;
        _isOpen = false;
        _haveReadWidth = false;
        _stemCount = 0;
        _x = _y = 0;
        _globalSubrs = globalSubrs;
        _subrs = subrs;
        _hasSubrs = hasSubrs;
        _sink = sink;
        Run(table, charstring, 0);
    }

    private static CffException Error => CffIndex.Error;

    private void Run(ReadOnlySpan<byte> table, ReadOnlySpan<byte> code, int nestingDepth)
    {
        if (nestingDepth > NestingDepthLimit)
        {
            throw Error;
        }
        int p = 0;
        while (p < code.Length)
        {
            byte b0 = code[p++];
            if (b0 == 28 || b0 >= 32 && b0 <= 254)
            {
                Push(CffDictParser.ParseInt(code, ref p, b0), false);
            }
            else if (b0 == 255)
            {
                if (p + 4 > code.Length)
                {
                    throw Error;
                }
                Push((int)BigEndian.U32(code, p), true);
                p += 4;
            }
            else
            {
                int op;
                if (b0 == 12)
                {
                    if (p >= code.Length)
                    {
                        // read-fonts: the operator read fails and is ignored; the loop then ends.
                        continue;
                    }
                    byte b1 = code[p++];
                    op = b1 is >= 34 and <= 37 ? 1200 + b1 : -1;
                }
                else
                {
                    op = b0 switch
                    {
                        1 or 3 or 4 or 5 or 6 or 7 or 8 or 10 or 11 or 14 or 15 or 16 or 18 or 19 or 20 or 21 or 22 or 23
                            or 24 or 25 or 26 or 27 or 29 or 30 or 31 => b0,
                        _ => -1,
                    };
                }
                if (op < 0)
                {
                    continue;
                }
                if (!Operator(table, op, code, ref p, nestingDepth))
                {
                    break;
                }
            }
        }
    }

    // ------------------------------------------------------------------ stack (read-fonts' Stack)

    private void Push(int value, bool isFixed)
    {
        if (_top == MaxStack)
        {
            throw Error;
        }
        _values[_top] = value;
        _isFixed[_top] = isFixed;
        _top++;
    }

    private int PopIndex()
    {
        if (_top > 0)
        {
            _top--;
            return _top;
        }
        return 0;
    }

    private int GetI32(int index)
    {
        if ((uint)index >= MaxStack)
        {
            return 0;
        }
        if (_isFixed[index])
        {
            throw Error;
        }
        return _values[index];
    }

    private int GetFixed(int index)
    {
        if ((uint)index >= MaxStack)
        {
            return 0;
        }
        return _isFixed[index] ? _values[index] : _values[index] << 16;
    }

    private int PopI32() => GetI32(PopIndex());

    private int PopFixed() => GetFixed(PopIndex());

    /// <summary><c>fixed_array::&lt;2&gt;</c>: values past the top read as zero.</summary>
    private (int, int) Pair(int first)
    {
        int a = first < _top ? GetFixed(first) : 0;
        int b = first + 1 < _top ? GetFixed(first + 1) : 0;
        return (a, b);
    }

    private void ResetStack()
    {
        _top = 0;
        _stackIx = 0;
    }

    private int CoordsRemaining => Math.Max(_top - _stackIx, 0);

    // ------------------------------------------------------------------ operators

    private bool Operator(ReadOnlySpan<byte> table, int op, ReadOnlySpan<byte> code, ref int p, int nestingDepth)
    {
        switch (op)
        {
            case 1235: // flex
                EmitCurves(S_DxDy_DxDy_DxDy_DxDy_DxDy_DxDy, false);
                ResetStack();
                break;
            case 1234: // hflex
                EmitCurves(S_DxY_DxDy_DxY_DxY_DxInitialY_DxY, false);
                ResetStack();
                break;
            case 1236: // hflex1
                EmitCurves(S_DxDy_DxDy_DxY_DxY_DxDy_DxInitialY, false);
                ResetStack();
                break;
            case 1237: // flex1
                EmitCurves(S_DxDy_DxDy_DxDy_DxDy_DxDy_DLargerCoordDist, false);
                ResetStack();
                break;
            case 15: // vsindex
                if (_blend is null)
                {
                    throw Error;
                }
                _blend.SetStoreIndex((ushort)PopI32());
                break;
            case 16: // blend
                if (_blend is null)
                {
                    throw Error;
                }
                _blend.ApplyBlend(_values, _isFixed, ref _top);
                break;
            case 11: // return
                return false;
            case 14: // endchar
                if (_top == 4 || (_top == 5 && !_haveReadWidth))
                {
                    HandleSeac(table, nestingDepth);
                }
                else if (_top != 0 && !_haveReadWidth)
                {
                    _haveReadWidth = true;
                    _top = 0;
                }
                if (_isOpen)
                {
                    _isOpen = false;
                    _sink.Close();
                }
                return false;
            case 1 or 3 or 18 or 23: // hstem vstem hstemhm vstemhm
                {
                    int i = 0;
                    int len;
                    if ((_top & 1) != 0 && !_haveReadWidth)
                    {
                        _haveReadWidth = true;
                        i = 1;
                        len = _top - 1;
                    }
                    else
                    {
                        len = _top;
                    }
                    bool horizontal = op is 1 or 18;
                    int u = 0;
                    while (i < _top)
                    {
                        var (a0, a1) = Pair(i);
                        u = unchecked(u + a0);
                        int v = unchecked(u + a1);
                        if (horizontal)
                        {
                            _sink.HStem(u, v);
                        }
                        else
                        {
                            _sink.VStem(u, v);
                        }
                        u = v;
                        i += 2;
                    }
                    _stemCount += len / 2;
                    ResetStack();
                }
                break;
            case 19 or 20: // hintmask cntrmask
                {
                    int i = 0;
                    int len;
                    if ((_top & 1) != 0 && !_haveReadWidth)
                    {
                        _haveReadWidth = true;
                        i = 1;
                        len = _top - 1;
                    }
                    else
                    {
                        len = _top;
                    }
                    int u = 0;
                    while (i < _top)
                    {
                        var (a0, a1) = Pair(i);
                        u = unchecked(u + a0);
                        int v = unchecked(u + a1);
                        _sink.VStem(u, v);
                        u = v;
                        i += 2;
                    }
                    _stemCount += len / 2;
                    int count = (_stemCount + 7) / 8;
                    if (p + count > code.Length)
                    {
                        throw Error;
                    }
                    ReadOnlySpan<byte> mask = code.Slice(p, count);
                    p += count;
                    if (op == 19)
                    {
                        _sink.HintMask(mask);
                    }
                    else
                    {
                        _sink.CounterMask(mask);
                    }
                    ResetStack();
                }
                break;
            case 21: // rmoveto
                {
                    int i = 0;
                    if (_top == 3 && !_haveReadWidth)
                    {
                        _haveReadWidth = true;
                        i = 1;
                    }
                    if (!_isOpen)
                    {
                        _isOpen = true;
                    }
                    else
                    {
                        _sink.Close();
                    }
                    var (dx, dy) = Pair(i);
                    _x = unchecked(_x + dx);
                    _y = unchecked(_y + dy);
                    _sink.MoveTo(_x, _y);
                    ResetStack();
                }
                break;
            case 22 or 4: // hmoveto vmoveto
                {
                    int i = 0;
                    if (_top == 2 && !_haveReadWidth)
                    {
                        _haveReadWidth = true;
                        i = 1;
                    }
                    if (!_isOpen)
                    {
                        _isOpen = true;
                    }
                    else
                    {
                        _sink.Close();
                    }
                    int delta = GetFixed(i);
                    if (op == 22)
                    {
                        _x = unchecked(_x + delta);
                    }
                    else
                    {
                        _y = unchecked(_y + delta);
                    }
                    _sink.MoveTo(_x, _y);
                    ResetStack();
                }
                break;
            case 5: // rlineto
                for (int i = 0; i < _top; i += 2)
                {
                    var (dx, dy) = Pair(i);
                    _x = unchecked(_x + dx);
                    _y = unchecked(_y + dy);
                    _sink.LineTo(_x, _y);
                }
                ResetStack();
                break;
            case 6 or 7: // hlineto vlineto
                {
                    bool isX = op == 6;
                    for (int i = 0; i < _top; i++)
                    {
                        int delta = GetFixed(i);
                        if (isX)
                        {
                            _x = unchecked(_x + delta);
                        }
                        else
                        {
                            _y = unchecked(_y + delta);
                        }
                        isX = !isX;
                        _sink.LineTo(_x, _y);
                    }
                    ResetStack();
                }
                break;
            case 27: // hhcurveto
                if ((_top & 1) != 0)
                {
                    _y = unchecked(_y + GetFixed(0));
                    _stackIx = 1;
                }
                while (CoordsRemaining >= 4)
                {
                    EmitCurves(S_DxY_DxDy_DxY, false);
                }
                ResetStack();
                break;
            case 31 or 30: // hvcurveto vhcurveto
                {
                    int count1 = _top;
                    int count = count1 & ~2;
                    bool horizontal = op == 31;
                    _stackIx = count1 - count;
                    while (_stackIx < count)
                    {
                        bool doLastDelta = count - _stackIx == 5;
                        if (horizontal)
                        {
                            EmitCurves(S_DxY_DxDy_MaybeDxDy, doLastDelta);
                        }
                        else
                        {
                            EmitCurves(S_XDy_DxDy_DxMaybeDy, doLastDelta);
                        }
                        horizontal = !horizontal;
                    }
                    ResetStack();
                }
                break;
            case 8 or 24: // rrcurveto rcurveline
                while (CoordsRemaining >= 6)
                {
                    EmitCurves(S_DxDy_DxDy_DxDy, false);
                }
                if (op == 24)
                {
                    var (dx, dy) = Pair(_stackIx);
                    _x = unchecked(_x + dx);
                    _y = unchecked(_y + dy);
                    _sink.LineTo(_x, _y);
                }
                ResetStack();
                break;
            case 25: // rlinecurve
                while (CoordsRemaining > 6)
                {
                    var (dx, dy) = Pair(_stackIx);
                    _x = unchecked(_x + dx);
                    _y = unchecked(_y + dy);
                    _sink.LineTo(_x, _y);
                    _stackIx += 2;
                }
                EmitCurves(S_DxDy_DxDy_DxDy, false);
                ResetStack();
                break;
            case 26: // vvcurveto
                if ((_top & 1) != 0)
                {
                    _x = unchecked(_x + GetFixed(0));
                    _stackIx = 1;
                }
                while (CoordsRemaining > 0)
                {
                    EmitCurves(S_XDy_DxDy_XDy, false);
                }
                ResetStack();
                break;
            case 10 or 29: // callsubr callgsubr
                {
                    if (op == 10 && !_hasSubrs)
                    {
                        throw Error;
                    }
                    CffIndex index = op == 10 ? _subrs : _globalSubrs;
                    long biased = (long)PopI32() + index.SubrBias;
                    if (biased < 0 || biased > int.MaxValue)
                    {
                        throw Error;
                    }
                    var (start, length) = index.Get(table, (int)biased);
                    Run(table, table.Slice(start, length), nestingDepth + 1);
                }
                break;
        }
        return true;
    }

    /// <summary>
    /// read-fonts' <c>handle_seac</c> (<c>endchar</c> with four operands, Type 2 appendix C): draws the accent at
    /// (adx, ady), then the base at the current point, each with fresh stem hints.
    /// </summary>
    private void HandleSeac(ReadOnlySpan<byte> table, int nestingDepth)
    {
        if (_seacCharset < 0)
        {
            throw Error;
        }
        int accentCode = PopI32();
        if (!CffCharset.TryGetSeacGlyph(table, _seacCharset, accentCode, out int accentGlyph))
        {
            throw Error;
        }
        int baseCode = PopI32();
        if (!CffCharset.TryGetSeacGlyph(table, _seacCharset, baseCode, out int baseGlyph))
        {
            throw Error;
        }
        int dy = PopFixed();
        int dx = PopFixed();
        if (_top != 0 && !_haveReadWidth)
        {
            PopI32();
            _haveReadWidth = true;
        }
        // The accent is evaluated first (as FreeType does) but the base goes at the current point.
        int x = _x, y = _y;
        _x = dx;
        _y = dy;
        var (start, length) = _charstrings.Get(table, accentGlyph);
        _sink.ClearHints();
        _stemCount = 0;
        Run(table, table.Slice(start, length), nestingDepth + 1);
        _x = x;
        _y = y;
        (start, length) = _charstrings.Get(table, baseGlyph);
        _sink.ClearHints();
        _stemCount = 0;
        Run(table, table.Slice(start, length), nestingDepth + 1);
    }

    private void EmitCurves(ReadOnlySpan<PointMode> modes, bool maybeFlag)
    {
        int initialX = _x, initialY = _y;
        int count = 0;
        int p0x = 0, p0y = 0, p1x = 0, p1y = 0;
        foreach (PointMode mode in modes)
        {
            int used;
            switch (mode)
            {
                case PointMode.DxDy:
                    _x = unchecked(_x + GetFixed(_stackIx));
                    _y = unchecked(_y + GetFixed(_stackIx + 1));
                    used = 2;
                    break;
                case PointMode.XDy:
                    _y = unchecked(_y + GetFixed(_stackIx));
                    used = 1;
                    break;
                case PointMode.DxY:
                    _x = unchecked(_x + GetFixed(_stackIx));
                    used = 1;
                    break;
                case PointMode.DxInitialY:
                    _x = unchecked(_x + GetFixed(_stackIx));
                    _y = initialY;
                    used = 1;
                    break;
                case PointMode.DLargerCoordDist:
                    {
                        int delta = GetFixed(_stackIx);
                        if (Abs(unchecked(_x - initialX)) > Abs(unchecked(_y - initialY)))
                        {
                            _x = unchecked(_x + delta);
                            _y = initialY;
                        }
                        else
                        {
                            _y = unchecked(_y + delta);
                            _x = initialX;
                        }
                        used = 1;
                    }
                    break;
                case PointMode.DxMaybeDy:
                    _x = unchecked(_x + GetFixed(_stackIx));
                    if (maybeFlag)
                    {
                        _y = unchecked(_y + GetFixed(_stackIx + 1));
                        used = 2;
                    }
                    else
                    {
                        used = 1;
                    }
                    break;
                default: // MaybeDxDy
                    _y = unchecked(_y + GetFixed(_stackIx));
                    if (maybeFlag)
                    {
                        _x = unchecked(_x + GetFixed(_stackIx + 1));
                        used = 2;
                    }
                    else
                    {
                        used = 1;
                    }
                    break;
            }
            _stackIx += used;
            if (count == 2)
            {
                _sink.CurveTo(p0x, p0y, p1x, p1y, _x, _y);
                count = 0;
            }
            else if (count == 0)
            {
                p0x = _x;
                p0y = _y;
                count = 1;
            }
            else
            {
                p1x = _x;
                p1y = _y;
                count = 2;
            }
        }
    }

    private static int Abs(int v) => v == int.MinValue ? v : Math.Abs(v);
}
