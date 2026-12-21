// Port of hb-gpu-draw.cc / hb-gpu-draw.hh: the Slug outline encoder of hb-gpu.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HarfBuzz.Gpu;

/// <summary>
/// The GPU outline encoder (<c>hb_gpu_draw_t</c>): accumulates outlines through its
/// <see cref="IGlyphOutlineSink"/> callbacks and encodes them with <see cref="Encode(out GlyphExtents)"/>
/// into a blob of RGBA16I texels that the fragment shader of <see cref="GpuShaders.GetDrawSource"/>
/// renders as an antialiased coverage mask (Eric Lengyel's Slug algorithm), with no atlas bitmap.
/// </summary>
/// <remarks>
/// Create the encoder once and reuse it across glyphs: <see cref="Encode(out GlyphExtents)"/> clears the
/// accumulated outline (keeping the font scale), and <see cref="RecycleBlob"/> hands the uploaded blob
/// back for its memory to be reused. Coordinates are quantized to quarters of a unit in 16 bits, so the
/// outline must stay within about ±8000 units; font units of a 1000- or 2048-unit em fit comfortably.
/// </remarks>
public sealed class GpuDraw : IGlyphOutlineSink
{
    /// <summary><c>HB_GPU_UNITS_PER_EM</c>: quantization steps per coordinate unit.</summary>
    internal const int UnitsPerEm = 4;

    /// <summary><c>HB_GPU_DRAW_MAX_CURVES</c>.</summary>
    internal const int MaxCurves = 65536;

    /// <summary><c>HB_GPU_CU2QU_TOLERANCE</c>.</summary>
    internal const double Cu2QuTolerance = 0.5;

    private struct Curve
    {
        public double P1X, P1Y, P2X, P2Y, P3X, P3Y;
        public bool ContourStart;
    }

    private struct CurveInfo
    {
        public double MinX, MaxX, MinY, MaxY;
        public bool IsHorizontal, IsVertical;
        public int HBandLo, HBandHi, VBandLo, VBandHi;
    }

    // Accumulator state.
    private double _startX, _startY;
    private double _currentX, _currentY;
    private bool _needMoveTo = true;
    private int _numCurves;
    private bool _success = true;
    private Curve[] _curves = [];

    private double _extMinX = double.PositiveInfinity;
    private double _extMinY = double.PositiveInfinity;
    private double _extMaxX = double.NegativeInfinity;
    private double _extMaxY = double.NegativeInfinity;

    private int _xScale, _yScale;

    private long _budget = GpuBudget.Default;
    private long _budgetRemaining = GpuBudget.Glyph;

    // Encode scratch, reused across calls.
    private CurveInfo[] _infos = [];
    private uint[] _hbandCounts = [], _vbandCounts = [];
    private uint[] _hbandOffsets = [], _vbandOffsets = [];
    private uint[] _hbandCurves = [], _hbandCurvesAsc = [], _vbandCurves = [], _vbandCurvesAsc = [];
    private uint[] _hbandCursors = [], _vbandCursors = [];
    private uint[] _curveTexelOffset = [];

    private GpuBlob? _recycled;

    /// <summary>Creates an encoder (<c>hb_gpu_draw_create_or_fail</c>).</summary>
    public GpuDraw()
    {
    }

    // ---- Configuration.

    /// <summary>
    /// The font scale embedded in the blob for the shader's pixels-per-em (<c>hb_gpu_draw_set_scale</c>);
    /// <see cref="DrawGlyph"/> sets it from the font.
    /// </summary>
    public void SetScale(int xScale, int yScale)
    {
        _xScale = xScale;
        _yScale = yScale;
    }

    /// <summary><c>hb_gpu_draw_get_scale</c>.</summary>
    public (int X, int Y) Scale => (_xScale, _yScale);

    /// <summary>
    /// The work budget of one encode (<c>hb_draw_set_budget</c>): <see cref="GpuBudget.Default"/>,
    /// <see cref="GpuBudget.Unlimited"/> or a non-negative cost; other negative values mean 0.
    /// Outline traversal and every curve generated spend it, and once it is spent further work is skipped.
    /// </summary>
    public void SetBudget(long budget)
    {
        if (budget < 0 && budget != GpuBudget.Default)
        {
            budget = 0;
        }
        _budget = budget;
        RechargeBudget();
    }

    /// <summary>The budget set (<c>hb_draw_get_budget</c>).</summary>
    public long Budget => _budget;

    /// <summary>What is left of the budget (<c>hb_draw_get_budget_remaining</c>); negative once spent.</summary>
    public long BudgetRemaining => _budgetRemaining;

    internal ref long BudgetRemainingRef => ref _budgetRemaining;

    private void RechargeBudget() =>
        _budgetRemaining = _budget == GpuBudget.Default ? GpuBudget.Glyph : _budget;

    // ---- Draw.

    /// <summary>
    /// Sets the scale from <paramref name="font"/> and draws <paramref name="glyph"/>'s outline into the
    /// encoder (<c>hb_gpu_draw_glyph_or_fail</c>); false when the font has no outline for it.
    /// </summary>
    public bool DrawGlyph(Font font, uint glyph)
    {
        ArgumentNullException.ThrowIfNull(font);
        (int xs, int ys) = font.Scale;
        SetScale(xs, ys);
        GpuDraw self = this;
        return font.DrawGlyph(glyph, ref self, ref _budgetRemaining);
    }

    /// <inheritdoc/>
    public void MoveTo(float x, float y)
    {
        AccClosePath();
        AccMoveTo(x, y);
    }

    /// <inheritdoc/>
    public void LineTo(float x, float y) => AccLineTo(x, y);

    /// <inheritdoc/>
    public void QuadraticTo(float cx, float cy, float x, float y) => AccConicTo(cx, cy, x, y);

    /// <inheritdoc/>
    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
        AccCubicTo(c1x, c1y, c2x, c2y, x, y);

    /// <inheritdoc/>
    public void Close() => AccClosePath();

    // ---- Accumulator.

    private void AccUpdateExtents(double x, double y)
    {
        _extMinX = HbMin(_extMinX, x);
        _extMinY = HbMin(_extMinY, y);
        _extMaxX = HbMax(_extMaxX, x);
        _extMaxY = HbMax(_extMaxY, y);
    }

    private void AccEmit(bool contourStart, double p1x, double p1y, double p2x, double p2y, double p3x, double p3y)
    {
        if (!GpuBudget.Spend(ref _budgetRemaining, 1))
        {
            return;
        }
        if (_numCurves >= MaxCurves)
        {
            _success = false;
            return;
        }
        // A NaN point does not show in the extents that bound every point before the int16
        // quantization; the sum is not finite if any coordinate is not.
        if (!double.IsFinite((p1x + p1y) + (p2x + p2y) + (p3x + p3y)))
        {
            _success = false;
            return;
        }
        if (_numCurves == _curves.Length)
        {
            Array.Resize(ref _curves, Math.Max(16, _curves.Length * 2));
        }
        _curves[_numCurves++] = new Curve
        {
            P1X = p1x, P1Y = p1y, P2X = p2x, P2Y = p2y, P3X = p3x, P3Y = p3y, ContourStart = contourStart,
        };
        _currentX = p3x;
        _currentY = p3y;
        AccUpdateExtents(p1x, p1y);
        AccUpdateExtents(p2x, p2y);
        AccUpdateExtents(p3x, p3y);
    }

    private void AccEmitConic(double cx, double cy, double x, double y)
    {
        if (_currentX == x && _currentY == y)
        {
            return;
        }
        bool contourStart = _needMoveTo;
        if (_needMoveTo)
        {
            _startX = _currentX;
            _startY = _currentY;
            _needMoveTo = false;
        }
        AccEmit(contourStart, _currentX, _currentY, cx, cy, x, y);
    }

    private void AccMoveTo(double x, double y)
    {
        if (!_success)
        {
            return;
        }
        _needMoveTo = true;
        _currentX = x;
        _currentY = y;
    }

    internal void AccLineTo(double x, double y)
    {
        if (!_success)
        {
            return;
        }
        AccEmitConic(_currentX, _currentY, x, y);
    }

    internal void AccConicTo(double cx, double cy, double x, double y)
    {
        if (!_success)
        {
            return;
        }
        AccEmitConic(cx, cy, x, y);
    }

    private void AccClosePath()
    {
        if (!_success)
        {
            return;
        }
        if (!_needMoveTo && (_currentX != _startX || _currentY != _startY))
        {
            AccLineTo(_startX, _startY);
        }
    }

    private void AccCubicTo(double c1x, double c1y, double c2x, double c2y, double x, double y)
    {
        if (!_success)
        {
            return;
        }
        double c0x = _currentX, c0y = _currentY;
        if (c0x == x && c0y == y && c1x == x && c1y == y && c2x == x && c2y == y)
        {
            return;
        }
        // Degenerate cubic: all control points collinear; emit as a line.
        double dx = x - c0x, dy = y - c0y;
        double lenSq = (dx * dx) + (dy * dy);
        if (lenSq > 0.0)
        {
            double inv = 1.0 / lenSq;
            double cross1 = ((c1x - c0x) * dy) - ((c1y - c0y) * dx);
            double cross2 = ((c2x - c0x) * dy) - ((c2y - c0y) * dx);
            if (cross1 * cross1 * inv <= Cu2QuTolerance * Cu2QuTolerance &&
                cross2 * cross2 * inv <= Cu2QuTolerance * Cu2QuTolerance)
            {
                AccLineTo(x, y);
                return;
            }
        }
        Cu2Qu.CubicToQuadratics(this, new(c0x, c0y), new(c1x, c1y), new(c2x, c2y), new(x, y), Cu2QuTolerance);
    }

    internal bool Success => _success;

    // hb_min / hb_max.
    internal static double HbMin(double a, double b) => a <= b ? a : b;

    internal static double HbMax(double a, double b) => a >= b ? a : b;

    // ---- Encode.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static short Quantize(double v) => (short)Math.Round(v * UnitsPerEm, MidpointRounding.AwayFromZero);

    private static short QuantizeDown(double v) => (short)Math.Floor(v * UnitsPerEm);

    private static short QuantizeUp(double v) => (short)Math.Ceiling(v * UnitsPerEm);

    private static double Dequantize(int v) => (double)v / UnitsPerEm;

    private static bool QuantizeDownFitsI16(double v)
    {
        double q = Math.Floor(v * UnitsPerEm);
        return q >= short.MinValue && q <= short.MaxValue;
    }

    private static bool QuantizeUpFitsI16(double v)
    {
        double q = Math.Ceiling(v * UnitsPerEm);
        return q >= short.MinValue && q <= short.MaxValue;
    }

    private static short EncodeOffset(uint offset) => unchecked((short)(offset - 32768u));

    private static int ClampToPosition(double v) => (int)HbMin(HbMax(v, int.MinValue), int.MaxValue);

    // The bounds come from the quantized control points, which is what the shader sees: band
    // membership from unquantized bounds can miss a band its quantized extent reaches into.
    private static CurveInfo EncodeCurveInfo(in Curve c)
    {
        int p1x = Quantize(c.P1X), p2x = Quantize(c.P2X), p3x = Quantize(c.P3X);
        int p1y = Quantize(c.P1Y), p2y = Quantize(c.P2Y), p3y = Quantize(c.P3Y);
        return new CurveInfo
        {
            MinX = Dequantize(Math.Min(Math.Min(p1x, p2x), p3x)),
            MaxX = Dequantize(Math.Max(Math.Max(p1x, p2x), p3x)),
            MinY = Dequantize(Math.Min(Math.Min(p1y, p2y), p3y)),
            MaxY = Dequantize(Math.Max(Math.Max(p1y, p2y), p3y)),
            IsHorizontal = p1y == p2y && p2y == p3y,
            IsVertical = p1x == p2x && p2x == p3x,
            HBandLo = 0,
            HBandHi = -1,
            VBandLo = 0,
            VBandHi = -1,
        };
    }

    private GlyphExtents ComputeExtents()
    {
        if (!_success || _numCurves == 0 || _extMinX == double.PositiveInfinity)
        {
            return default;
        }
        double minX = Math.Floor(_extMinX);
        double minY = Math.Floor(_extMinY);
        double maxX = Math.Ceiling(_extMaxX);
        double maxY = Math.Ceiling(_extMaxY);
        if (!double.IsFinite(minX) || !double.IsFinite(minY) || !double.IsFinite(maxX) || !double.IsFinite(maxY))
        {
            return default;
        }
        return new GlyphExtents(
            ClampToPosition(minX),
            ClampToPosition(maxY),
            ClampToPosition(maxX - minX),
            ClampToPosition(minY - maxY));
    }

    private readonly struct DescendingBy(CurveInfo[] infos, bool y) : HarfBuzz.HbSort.IComparer<uint>
    {
        public int Compare(in uint a, in uint b)
        {
            double av = y ? infos[a].MaxY : infos[a].MaxX, bv = y ? infos[b].MaxY : infos[b].MaxX;
            return (av < bv ? 1 : 0) - (av > bv ? 1 : 0);
        }
    }

    private readonly struct AscendingBy(CurveInfo[] infos, bool y) : HarfBuzz.HbSort.IComparer<uint>
    {
        public int Compare(in uint a, in uint b)
        {
            double av = y ? infos[a].MinY : infos[a].MinX, bv = y ? infos[b].MinY : infos[b].MinX;
            return (av > bv ? 1 : 0) - (av < bv ? 1 : 0);
        }
    }

    private static void EnsureLength<T>(ref T[] array, int length)
    {
        if (array.Length < length)
        {
            array = new T[Math.Max(length, array.Length * 2)];
        }
    }

    /// <summary>
    /// Encodes the accumulated outline (<c>hb_gpu_draw_encode</c>) and clears the encoder, whether or not
    /// it succeeds (the scale and budget setting are kept).
    /// </summary>
    /// <param name="extents">The outline's extents in its units, y up (height negative); zero when empty or failed.</param>
    /// <returns>
    /// The encoded blob; <see cref="GpuBlob.Empty"/> when nothing was drawn (a glyph without ink, like a
    /// space); null when encoding failed (the outline is out of the encodable range, has a non-finite
    /// point, too many curves, or ran out of budget).
    /// </returns>
    public GpuBlob? Encode(out GlyphExtents extents)
    {
        extents = ComputeExtents();
        try
        {
            return EncodeCore();
        }
        finally
        {
            Clear();
        }
    }

    /// <summary><see cref="Encode(out GlyphExtents)"/> without the extents.</summary>
    public GpuBlob? Encode() => Encode(out _);

    private GpuBlob? EncodeCore()
    {
        if (!_success)
        {
            return null;
        }
        int numCurves = _numCurves;
        if (numCurves == 0)
        {
            return GpuBlob.Empty;
        }
        ReadOnlySpan<Curve> curves = _curves.AsSpan(0, numCurves);

        // The extents must fit in i16 before quantizing; every curve point is bounded by them.
        if (!QuantizeDownFitsI16(_extMinX) || !QuantizeDownFitsI16(_extMinY) ||
            !QuantizeUpFitsI16(_extMaxX) || !QuantizeUpFitsI16(_extMaxY))
        {
            return null;
        }
        short minXQ = QuantizeDown(_extMinX);
        short minYQ = QuantizeDown(_extMinY);
        short maxXQ = QuantizeUp(_extMaxX);
        short maxYQ = QuantizeUp(_extMaxY);
        double minX = Dequantize(minXQ);
        double minY = Dequantize(minYQ);
        double maxX = Dequantize(maxXQ);
        double maxY = Dequantize(maxYQ);

        EnsureLength(ref _infos, numCurves);
        CurveInfo[] infos = _infos;
        for (int i = 0; i < numCurves; i++)
        {
            infos[i] = EncodeCurveInfo(curves[i]);
        }

        // Number of bands, capped at 16 per the Slug paper.
        int numHBands = Math.Max(Math.Min(numCurves, 16), 1);
        int numVBands = numHBands;
        double height = maxY - minY;
        double width = maxX - minX;
        if (height <= 0)
        {
            numHBands = 1;
        }
        if (width <= 0)
        {
            numVBands = 1;
        }
        double hbandSize = height / numHBands;
        double vbandSize = width / numVBands;

        // The shader recomputes the band index in float32; widen each curve's range by a hair.
        const double BandEpsilon = 1.0 / 1024;

        EnsureLength(ref _hbandCounts, numHBands);
        EnsureLength(ref _vbandCounts, numVBands);
        Span<uint> hbandCounts = _hbandCounts.AsSpan(0, numHBands);
        Span<uint> vbandCounts = _vbandCounts.AsSpan(0, numVBands);
        hbandCounts.Clear();
        vbandCounts.Clear();

        for (int i = 0; i < numCurves; i++)
        {
            ref CurveInfo info = ref infos[i];
            if (!info.IsHorizontal)
            {
                if (height > 0)
                {
                    info.HBandLo = (int)Math.Floor(((info.MinY - minY) / hbandSize) - BandEpsilon);
                    info.HBandHi = (int)Math.Floor(((info.MaxY - minY) / hbandSize) + BandEpsilon);
                    info.HBandLo = Math.Max(info.HBandLo, 0);
                    info.HBandHi = Math.Min(info.HBandHi, numHBands - 1);
                    for (int b = info.HBandLo; b <= info.HBandHi; b++)
                    {
                        hbandCounts[b]++;
                    }
                }
                else
                {
                    info.HBandLo = 0;
                    info.HBandHi = 0;
                    hbandCounts[0]++;
                }
            }
            if (!info.IsVertical)
            {
                if (width > 0)
                {
                    info.VBandLo = (int)Math.Floor(((info.MinX - minX) / vbandSize) - BandEpsilon);
                    info.VBandHi = (int)Math.Floor(((info.MaxX - minX) / vbandSize) + BandEpsilon);
                    info.VBandLo = Math.Max(info.VBandLo, 0);
                    info.VBandHi = Math.Min(info.VBandHi, numVBands - 1);
                    for (int b = info.VBandLo; b <= info.VBandHi; b++)
                    {
                        vbandCounts[b]++;
                    }
                }
                else
                {
                    info.VBandLo = 0;
                    info.VBandHi = 0;
                    vbandCounts[0]++;
                }
            }
        }

        EnsureLength(ref _hbandOffsets, numHBands);
        EnsureLength(ref _vbandOffsets, numVBands);
        Span<uint> hbandOffsets = _hbandOffsets.AsSpan(0, numHBands);
        Span<uint> vbandOffsets = _vbandOffsets.AsSpan(0, numVBands);
        uint totalH = 0, totalV = 0;
        for (int b = 0; b < numHBands; b++)
        {
            hbandOffsets[b] = totalH;
            totalH += hbandCounts[b];
        }
        for (int b = 0; b < numVBands; b++)
        {
            vbandOffsets[b] = totalV;
            totalV += vbandCounts[b];
        }

        // Assign curves to bands.
        EnsureLength(ref _hbandCurves, (int)totalH);
        EnsureLength(ref _hbandCurvesAsc, (int)totalH);
        EnsureLength(ref _vbandCurves, (int)totalV);
        EnsureLength(ref _vbandCurvesAsc, (int)totalV);
        EnsureLength(ref _hbandCursors, numHBands);
        EnsureLength(ref _vbandCursors, numVBands);
        uint[] hCurves = _hbandCurves, hCurvesAsc = _hbandCurvesAsc, vCurves = _vbandCurves, vCurvesAsc = _vbandCurvesAsc;
        Span<uint> hCursors = _hbandCursors.AsSpan(0, numHBands);
        Span<uint> vCursors = _vbandCursors.AsSpan(0, numVBands);
        hbandOffsets.CopyTo(hCursors);
        vbandOffsets.CopyTo(vCursors);
        for (int i = 0; i < numCurves; i++)
        {
            ref readonly CurveInfo info = ref infos[i];
            for (int b = info.HBandLo; b <= info.HBandHi; b++)
            {
                uint idx = hCursors[b]++;
                hCurves[idx] = (uint)i;
                hCurvesAsc[idx] = (uint)i;
            }
            for (int b = info.VBandLo; b <= info.VBandHi; b++)
            {
                uint idx = vCursors[b]++;
                vCurves[idx] = (uint)i;
                vCurvesAsc[idx] = (uint)i;
            }
        }

        // Sort: descending by max, ascending by min.
        for (int b = 0; b < numHBands; b++)
        {
            int off = (int)hbandOffsets[b], count = (int)hbandCounts[b];
            HarfBuzz.HbSort.Sort(hCurves.AsSpan(off, count), new DescendingBy(infos, false));
            HarfBuzz.HbSort.Sort(hCurvesAsc.AsSpan(off, count), new AscendingBy(infos, false));
        }
        for (int b = 0; b < numVBands; b++)
        {
            int off = (int)vbandOffsets[b], count = (int)vbandCounts[b];
            HarfBuzz.HbSort.Sort(vCurves.AsSpan(off, count), new DescendingBy(infos, true));
            HarfBuzz.HbSort.Sort(vCurvesAsc.AsSpan(off, count), new AscendingBy(infos, true));
        }

        // Sizes.
        ulong totalCurveIndices = ((ulong)totalH + totalV) * 2;
        const uint HeaderLen = 2;
        uint numContourBreaks = 0;
        for (int i = 0; i + 1 < numCurves; i++)
        {
            if (curves[i + 1].ContourStart)
            {
                numContourBreaks++;
            }
        }
        ulong curveDataLen = (ulong)numCurves + numContourBreaks + 1;
        ulong bandHeadersLen = (ulong)numHBands + (ulong)numVBands;
        ulong totalLen = HeaderLen + bandHeadersLen + totalCurveIndices + curveDataLen;
        // Offsets are stored as int16 with a bias: they must fit in uint16.
        if (totalLen > ushort.MaxValue + 1u)
        {
            return null;
        }
        int neededBytes = (int)totalLen * 8;
        byte[] raw = GpuBlob.Acquire(_recycled, neededBytes);
        Span<GpuTexel> buf = MemoryMarshal.Cast<byte, GpuTexel>(raw.AsSpan(0, neededBytes));

        uint curveDataOffset = HeaderLen + (uint)bandHeadersLen + (uint)totalCurveIndices;

        // Header.
        buf[0] = new GpuTexel(minXQ, minYQ, maxXQ, maxYQ);
        buf[1] = new GpuTexel(
            (short)numHBands,
            (short)numVBands,
            (short)Math.Clamp(_xScale, -32768, 32767),
            (short)Math.Clamp(_yScale, -32768, 32767));

        // Curve data with shared endpoints.
        EnsureLength(ref _curveTexelOffset, numCurves);
        uint[] curveTexelOffset = _curveTexelOffset;
        uint texel = curveDataOffset;
        for (int i = 0; i < numCurves; i++)
        {
            ref readonly Curve c = ref curves[i];
            if (c.ContourStart)
            {
                curveTexelOffset[i] = texel;
                buf[(int)texel] = new GpuTexel(Quantize(c.P1X), Quantize(c.P1Y), Quantize(c.P2X), Quantize(c.P2Y));
                texel++;
            }
            else
            {
                curveTexelOffset[i] = texel - 1;
            }
            bool hasNext = i + 1 < numCurves && !curves[i + 1].ContourStart;
            buf[(int)texel] = hasNext
                ? new GpuTexel(Quantize(c.P3X), Quantize(c.P3Y), Quantize(curves[i + 1].P2X), Quantize(curves[i + 1].P2Y))
                : new GpuTexel(Quantize(c.P3X), Quantize(c.P3Y), 0, 0);
            texel++;
        }

        // Band headers and curve indices.
        uint indexOffset = HeaderLen + (uint)bandHeadersLen;
        for (int b = 0; b < numHBands; b++)
        {
            short split = BestSplit(infos, hCurves, hCurvesAsc, (int)hbandOffsets[b], (int)hbandCounts[b], (minX + maxX) * 0.5, y: false);
            WriteBand(buf, HeaderLen + (uint)b, hCurves, hCurvesAsc, (int)hbandOffsets[b], (int)hbandCounts[b], curveTexelOffset, ref indexOffset, split);
        }
        for (int b = 0; b < numVBands; b++)
        {
            short split = BestSplit(infos, vCurves, vCurvesAsc, (int)vbandOffsets[b], (int)vbandCounts[b], (minY + maxY) * 0.5, y: true);
            WriteBand(buf, HeaderLen + (uint)numHBands + (uint)b, vCurves, vCurvesAsc, (int)vbandOffsets[b], (int)vbandCounts[b], curveTexelOffset, ref indexOffset, split);
        }

        GpuBlob? recycled = _recycled;
        _recycled = null;
        return GpuBlob.Finalize(raw, neededBytes, recycled);
    }

    private static short BestSplit(CurveInfo[] infos, uint[] desc, uint[] asc, int off, int n, double fallback, bool y)
    {
        int bestWorst = n;
        double bestSplit = fallback;
        int leftCount = n;
        for (int ci = 0; ci < n; ci++)
        {
            ref readonly CurveInfo d = ref infos[desc[off + ci]];
            double split = y ? d.MaxY : d.MaxX;
            int rightCount = ci + 1;
            while (leftCount != 0)
            {
                ref readonly CurveInfo a = ref infos[asc[off + leftCount - 1]];
                if (!((y ? a.MinY : a.MinX) > split))
                {
                    break;
                }
                leftCount--;
            }
            int worst = Math.Max(rightCount, leftCount);
            if (worst < bestWorst)
            {
                bestWorst = worst;
                bestSplit = split;
            }
        }
        return Quantize(bestSplit);
    }

    private static void WriteBand(Span<GpuTexel> buf, uint hdr, uint[] desc, uint[] asc, int off, int n, uint[] curveTexelOffset, ref uint indexOffset, short split)
    {
        uint descOff = indexOffset;
        for (int ci = 0; ci < n; ci++)
        {
            buf[(int)indexOffset++] = new GpuTexel(EncodeOffset(curveTexelOffset[desc[off + ci]]), 0, 0, 0);
        }
        uint ascOff = indexOffset;
        for (int ci = 0; ci < n; ci++)
        {
            buf[(int)indexOffset++] = new GpuTexel(EncodeOffset(curveTexelOffset[asc[off + ci]]), 0, 0, 0);
        }
        buf[(int)hdr] = new GpuTexel((short)n, EncodeOffset(descOff), EncodeOffset(ascOff), split);
    }

    // ---- Lifecycle.

    /// <summary>
    /// Discards the accumulated outline (<c>hb_gpu_draw_clear</c>) and recharges the budget; the scale
    /// and the budget setting are kept.
    /// </summary>
    public void Clear()
    {
        _startX = _startY = 0;
        _currentX = _currentY = 0;
        _needMoveTo = true;
        _numCurves = 0;
        _success = true;
        _extMinX = double.PositiveInfinity;
        _extMinY = double.PositiveInfinity;
        _extMaxX = double.NegativeInfinity;
        _extMaxY = double.NegativeInfinity;
        RechargeBudget();
    }

    /// <summary>Clears the encoder and resets the scale and budget to their defaults (<c>hb_gpu_draw_reset</c>).</summary>
    public void Reset()
    {
        _xScale = 0;
        _yScale = 0;
        _budget = GpuBudget.Default;
        Clear();
    }

    /// <summary>
    /// Hands back a blob this encoder returned (<c>hb_gpu_draw_recycle_blob</c>), so the next encode reuses
    /// its memory. Do not use the blob afterwards.
    /// </summary>
    public void RecycleBlob(GpuBlob? blob) => _recycled = GpuBlob.Stash(blob);
}
