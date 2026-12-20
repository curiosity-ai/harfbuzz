// Port of hb-raster-draw.cc: hb_raster_draw_t, the outline rasterizer of hb-raster. Outlines are
// flattened on the fly (FreeType's flatness tests, de Casteljau at t = 0.5, clipped curves replaced
// by their chord, a work budget per subdivision) into fixed-point (24.8) edges, and rendered by an
// analytic area/cover scanline sweep into an A8 mask, with 64-bit accumulators once more edges are
// active than the 32/16-bit ones can hold exactly.
using System.Numerics;
using System.Runtime.CompilerServices;

namespace HarfBuzz.Raster;

/// <summary>The work-budget values of the raster and vector draw and paint objects (<c>HB_BUDGET_*</c>).</summary>
public static class RasterBudget
{
    /// <summary><c>HB_BUDGET_DEFAULT</c>: the per-glyph default, <see cref="Glyph"/>.</summary>
    public const long Default = long.MinValue;

    /// <summary><c>HB_BUDGET_UNLIMITED</c>.</summary>
    public const long Unlimited = long.MaxValue;

    /// <summary><c>HB_BUDGET_GLYPH</c>.</summary>
    public const long Glyph = 1L << 24;

    /// <summary><c>HB_BUDGET_RASTER_PIXELS</c>.</summary>
    internal const long RasterPixels = 1L << 26;

    /// <summary><c>HB_BUDGET_RASTER_PAINT_PASSES</c>.</summary>
    internal const long RasterPaintPasses = 512;

    /// <summary><c>HB_BUDGET_RASTER_DRAW_PASSES</c>.</summary>
    internal const long RasterDrawPasses = 4;

    /// <summary><c>hb_draw_funcs_t::set_budget</c>: a negative budget other than <see cref="Default"/> is 0.</summary>
    internal static long Normalize(long budget) => budget < 0 && budget != Default ? 0 : budget;

    /// <summary><c>hb_budget_spend</c>.</summary>
    internal static bool Spend(ref long budget, long cost, long mult = 1)
    {
        budget -= cost * mult;
        return budget >= 0;
    }
}

/// <summary>
/// The outline rasterizer of hb-raster (<c>hb_raster_draw_t</c>): accumulates outlines, as
/// <see cref="IGlyphOutlineSink"/> calls (with HarfBuzz's draw-state semantics: <see cref="Close"/>
/// draws the closing line) or glyphs, and renders them into an A8 <see cref="RasterImage"/>.
/// Coordinates go through the transform and are divided by the scale factors to give pixels, y up.
/// </summary>
public sealed class RasterDraw : IGlyphOutlineSink, IDrawEmitter
{
    private const int PixelBits = 8;
    private const int OnePixel = 1 << PixelBits;
    private const int PixelMask = OnePixel - 1;
    private const int FullCoverage = 2 * OnePixel * OnePixel;

    /// <summary><c>HB_RASTER_MAX_AUTO_DIMENSION</c>.</summary>
    internal const int MaxAutoDimension = 4096;

    /// <summary><c>HB_RASTER_MAX_DRAW_EDGES</c>.</summary>
    private const long MaxDrawEdges = 1L << 20;

    /// <summary><c>HB_RASTER_MAX_FLATTEN_DEPTH</c>.</summary>
    private const int MaxFlattenDepth = 12;

    private const int NarrowMaxActiveEdges = short.MaxValue / OnePixel;

    private struct Edge
    {
        public int XL, YL, XH, YH;
        public long Slope;
        public int Wind;
        public uint Next;
    }

    private PaintTransform _transform = PaintTransform.Identity;
    private float _xScaleFactor = 1f, _yScaleFactor = 1f;
    private RasterExtents _fixedExtents;
    private bool _hasExtents;

    private bool _hasClipBox;
    private float _clipX0, _clipY0, _clipX1, _clipY1;
    private bool _flattenClipActive;
    private float _flattenClipX0, _flattenClipY0, _flattenClipX1, _flattenClipY1;

    private long _budget = RasterBudget.Default;
    internal long _budgetRemaining = RasterBudget.Glyph;

    private long _edgesLeft = MaxDrawEdges;
    private Edge[] _edges = [];
    private int _edgeCount;

    private int[] _rowArea = [];
    private short[] _rowCover = [];
    private long[] _rowAreaWide = [];
    private long[] _rowCoverWide = [];
    private uint[] _firstEdge = [];
    private uint[] _activeEdges = [];

    private RasterImage? _recycledImage;

    private DrawState _st;

    /// <summary><c>hb_raster_draw_create_or_fail</c>.</summary>
    public static RasterDraw? CreateOrFail() => new();

    // ---- Budget (hb_draw_funcs_t set_budget / get_budget / get_budget_remaining).

    /// <summary>Sets the outline work budget of a draw session (<see cref="RasterBudget"/>); returns true.</summary>
    public bool SetBudget(long budget)
    {
        _budget = RasterBudget.Normalize(budget);
        RechargeBudget();
        return true;
    }

    /// <summary>The budget policy set with <see cref="SetBudget"/>.</summary>
    public long Budget => _budget;

    /// <summary>What is left of the current session's budget; negative once spent.</summary>
    public long BudgetRemaining => _budgetRemaining;

    private void RechargeBudget() => _budgetRemaining = _budget == RasterBudget.Default ? RasterBudget.Glyph : _budget;

    // ---- Configuration.

    /// <summary><c>hb_raster_draw_set_transform</c>.</summary>
    public void SetTransform(float xx, float yx, float xy, float yy, float dx, float dy) => _transform = new PaintTransform(xx, yx, xy, yy, dx, dy);

    /// <summary><c>hb_raster_draw_get_transform</c>.</summary>
    public PaintTransform Transform => _transform;

    /// <summary><c>hb_raster_draw_set_scale_factor</c>: post-transform minification; non-positive factors are 1.</summary>
    public void SetScaleFactor(float xScaleFactor, float yScaleFactor)
    {
        _xScaleFactor = xScaleFactor > 0f ? xScaleFactor : 1f;
        _yScaleFactor = yScaleFactor > 0f ? yScaleFactor : 1f;
    }

    /// <summary><c>hb_raster_draw_get_scale_factor</c>.</summary>
    public (float X, float Y) ScaleFactor => (_xScaleFactor, _yScaleFactor);

    /// <summary><c>hb_raster_draw_set_extents</c>: the extents of the next render, instead of the outline's.</summary>
    public void SetExtents(in RasterExtents extents)
    {
        _fixedExtents = extents;
        _hasExtents = true;
        UpdateFlattenClip();
    }

    /// <summary><c>hb_raster_draw_get_extents</c>.</summary>
    public bool TryGetExtents(out RasterExtents extents)
    {
        extents = _fixedExtents;
        return _hasExtents;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TransformPoint(float x, float y, out float tx, out float ty)
    {
        tx = _transform.X0 + (_transform.XX * x) + (_transform.XY * y);
        ty = _transform.Y0 + (_transform.YX * x) + (_transform.YY * y);
        tx /= _xScaleFactor;
        ty /= _yScaleFactor;
    }

    /// <summary>
    /// <c>hb_raster_draw_set_glyph_extents</c>: sets the extents of the next render to the pixel box
    /// around the transformed glyph extents, at most 4096 pixels a side; false if that is empty.
    /// </summary>
    public bool SetGlyphExtents(in GlyphExtents glyphExtents)
    {
        float x0 = glyphExtents.XBearing;
        float y0 = glyphExtents.YBearing;
        float x1 = (float)glyphExtents.XBearing + glyphExtents.Width;
        float y1 = (float)glyphExtents.YBearing + glyphExtents.Height;
        float xmin = HbFloat.Min(x0, x1), xmax = HbFloat.Max(x0, x1);
        float ymin = HbFloat.Min(y0, y1), ymax = HbFloat.Max(y0, y1);
        Span<float> px = [xmin, xmin, xmax, xmax];
        Span<float> py = [ymin, ymax, ymin, ymax];
        TransformPoint(px[0], py[0], out float tx, out float ty);
        float txMin = tx, txMax = tx, tyMin = ty, tyMax = ty;
        for (int i = 1; i < 4; i++)
        {
            TransformPoint(px[i], py[i], out tx, out ty);
            txMin = HbFloat.Min(txMin, tx);
            txMax = HbFloat.Max(txMax, tx);
            tyMin = HbFloat.Min(tyMin, ty);
            tyMax = HbFloat.Max(tyMax, ty);
        }
        int ex0 = HbFloat.ClampToInt(MathF.Floor(txMin));
        int ey0 = HbFloat.ClampToInt(MathF.Floor(tyMin));
        int ex1 = HbFloat.ClampToInt(MathF.Ceiling(txMax));
        int ey1 = HbFloat.ClampToInt(MathF.Ceiling(tyMax));
        if (ex1 <= ex0 || ey1 <= ey0)
        {
            _fixedExtents = default;
            _hasExtents = false;
            UpdateFlattenClip();
            return false;
        }
        _fixedExtents = new RasterExtents(ex0, ey0,
            (uint)Math.Min((long)ex1 - ex0, MaxAutoDimension),
            (uint)Math.Min((long)ey1 - ey0, MaxAutoDimension), 0);
        _hasExtents = true;
        UpdateFlattenClip();
        return true;
    }

    private void UpdateFlattenClip()
    {
        if (_hasClipBox)
        {
            _flattenClipActive = true;
            _flattenClipX0 = _clipX0 - 1f;
            _flattenClipY0 = _clipY0 - 1f;
            _flattenClipX1 = _clipX1 + 1f;
            _flattenClipY1 = _clipY1 + 1f;
        }
        else if (_hasExtents)
        {
            _flattenClipActive = true;
            _flattenClipX0 = (float)_fixedExtents.XOrigin - 1f;
            _flattenClipY0 = (float)_fixedExtents.YOrigin - 1f;
            _flattenClipX1 = (float)_fixedExtents.XOrigin + (float)_fixedExtents.Width + 1f;
            _flattenClipY1 = (float)_fixedExtents.YOrigin + (float)_fixedExtents.Height + 1f;
        }
        else
        {
            _flattenClipActive = false;
        }
    }

    /// <summary><c>hb_raster_draw_set_clip_box</c> (internal): curves outside the box collapse to their chord.</summary>
    internal void SetClipBox(float x0, float y0, float x1, float y1)
    {
        _hasClipBox = true;
        _clipX0 = x0;
        _clipY0 = y0;
        _clipX1 = x1;
        _clipY1 = y1;
        UpdateFlattenClip();
    }

    /// <summary><c>hb_raster_draw_get_pixel_work</c> (internal): the estimated sweep work of the edges.</summary>
    internal long GetPixelWork()
    {
        long maxRows = MaxAutoDimension, maxCols = MaxAutoDimension;
        if (_hasExtents)
        {
            maxRows = _fixedExtents.Height;
            maxCols = _fixedExtents.Width;
        }
        else if (_hasClipBox)
        {
            maxRows = Math.Max(0, HbFloat.ClampToLong(Math.Ceiling((double)_clipY1) - Math.Floor((double)_clipY0)));
            maxCols = Math.Max(0, HbFloat.ClampToLong(Math.Ceiling((double)_clipX1) - Math.Floor((double)_clipX0)));
        }
        long work = 0;
        for (int i = 0; i < _edgeCount; i++)
        {
            ref Edge e = ref _edges[i];
            long dx = (long)e.XH - e.XL;
            if (dx < 0)
            {
                dx = -dx;
            }
            work += 1 + Math.Min(((long)e.YH - e.YL) >> PixelBits, maxRows) + Math.Min(dx >> PixelBits, maxCols);
        }
        return work;
    }

    /// <summary>For tests: the edges accumulated so far, as (xL, yL, xH, yH, slope, wind).</summary>
    internal IEnumerable<(int XL, int YL, int XH, int YH, long Slope, int Wind)> DebugEdges()
    {
        for (int i = 0; i < _edgeCount; i++)
        {
            Edge e = _edges[i];
            yield return (e.XL, e.YL, e.XH, e.YH, e.Slope, e.Wind);
        }
    }

    /// <summary><c>hb_raster_draw_clear</c>: drops the geometry and extents, keeping the configuration.</summary>
    public void Clear()
    {
        _fixedExtents = default;
        _hasExtents = false;
        _hasClipBox = false;
        _flattenClipActive = false;
        RechargeBudget();
        _edgesLeft = MaxDrawEdges;
        _edgeCount = 0;
        _st = default;
    }

    /// <summary><c>hb_raster_draw_reset</c>: also resets the transform, scale factors and budget.</summary>
    public void Reset()
    {
        _transform = PaintTransform.Identity;
        _xScaleFactor = 1f;
        _yScaleFactor = 1f;
        _budget = RasterBudget.Default;
        Clear();
    }

    /// <summary><c>hb_raster_draw_recycle_image</c>: gives back an image for the next render to reuse.</summary>
    public void RecycleImage(RasterImage? image) => _recycledImage = image;

    // ---- Drawing.

    /// <summary><c>hb_raster_draw_glyph_or_fail</c>: draws a glyph outline; false if it has none.</summary>
    public bool DrawGlyphOrFail(Font font, uint glyph)
    {
        var session = new DrawSession<RasterDraw>(this);
        bool ret = font.DrawGlyph(glyph, ref session, ref _budgetRemaining);
        session.End();
        return ret;
    }

    /// <summary><c>hb_raster_draw_glyph</c>.</summary>
    public void DrawGlyph(Font font, uint glyph) => DrawGlyphOrFail(font, glyph);

    /// <inheritdoc/>
    public void MoveTo(float x, float y) => DrawStateMachine.MoveTo(this, ref _st, x, y);

    /// <inheritdoc/>
    public void LineTo(float x, float y) => DrawStateMachine.LineTo(this, ref _st, x, y);

    /// <inheritdoc/>
    public void QuadraticTo(float cx, float cy, float x, float y) => DrawStateMachine.QuadraticTo(this, ref _st, cx, cy, x, y);

    /// <inheritdoc/>
    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
        DrawStateMachine.CubicTo(this, ref _st, c1x, c1y, c2x, c2y, x, y);

    /// <summary>Closes the path, drawing the closing line if it does not end where it started.</summary>
    public void Close() => DrawStateMachine.ClosePath(this, ref _st);

    void IDrawEmitter.EmitMoveTo(ref DrawState st, float x, float y)
    {
    }

    void IDrawEmitter.EmitLineTo(ref DrawState st, float x, float y)
    {
        if (_edgesLeft <= 0)
        {
            return;
        }
        TransformPoint(st.CurrentX, st.CurrentY, out float tx0, out float ty0);
        TransformPoint(x, y, out float tx1, out float ty1);
        EmitSegment(tx0, ty0, tx1, ty1);
    }

    void IDrawEmitter.EmitQuadraticTo(ref DrawState st, float cx, float cy, float x, float y)
    {
        if (_edgesLeft <= 0)
        {
            return;
        }
        TransformPoint(st.CurrentX, st.CurrentY, out float tx0, out float ty0);
        TransformPoint(cx, cy, out float tx1, out float ty1);
        TransformPoint(x, y, out float tx2, out float ty2);
        FlattenQuadratic(tx0, ty0, tx1, ty1, tx2, ty2);
    }

    void IDrawEmitter.EmitCubicTo(ref DrawState st, float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        if (_edgesLeft <= 0)
        {
            return;
        }
        TransformPoint(st.CurrentX, st.CurrentY, out float tx0, out float ty0);
        TransformPoint(c1x, c1y, out float tx1, out float ty1);
        TransformPoint(c2x, c2y, out float tx2, out float ty2);
        TransformPoint(x, y, out float tx3, out float ty3);
        FlattenCubic(tx0, ty0, tx1, ty1, tx2, ty2, tx3, ty3);
    }

    void IDrawEmitter.EmitClosePath(ref DrawState st)
    {
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ToFixed(float v) => HbFloat.ClampToInt(HbFloat.RoundF(v * OnePixel));

    private void EmitSegment(float x0, float y0, float x1, float y1)
    {
        if (_edgesLeft <= 0)
        {
            return;
        }
        int X0 = ToFixed(x0), Y0 = ToFixed(y0), X1 = ToFixed(x1), Y1 = ToFixed(y1);
        if (Y0 == Y1)
        {
            return;
        }
        Edge e;
        if (Y0 < Y1)
        {
            e.XL = X0;
            e.YL = Y0;
            e.XH = X1;
            e.YH = Y1;
            e.Wind = 1;
        }
        else
        {
            e.XL = X1;
            e.YL = Y1;
            e.XH = X0;
            e.YH = Y0;
            e.Wind = -1;
        }
        e.Slope = (((long)e.XH - e.XL) * 65536) / ((long)e.YH - e.YL);
        e.Next = uint.MaxValue;
        if (_edgeCount == _edges.Length)
        {
            Array.Resize(ref _edges, Math.Max(64, _edges.Length + (_edges.Length >> 1) + 8));
        }
        _edges[_edgeCount++] = e;
        _edgesLeft--;
    }

    [InlineArray(MaxFlattenDepth)]
    private struct QuadStack
    {
        private QuadNode _e;
    }

    private struct QuadNode
    {
        public float X0, Y0, X1, Y1, X2, Y2;
        public int Depth;
        public bool CheckClip;
    }

    [InlineArray(MaxFlattenDepth)]
    private struct CubicStack
    {
        private CubicNode _e;
    }

    private struct CubicNode
    {
        public float X0, Y0, X1, Y1, X2, Y2, X3, Y3;
        public int Depth;
        public bool CheckClip;
    }

    private void FlattenQuadratic(float x0, float y0, float x1, float y1, float x2, float y2)
    {
        QuadStack stack = default;
        int top = 0;
        int depth = 0;
        bool checkClip = _flattenClipActive;
        long workLeft = _budgetRemaining;
        while (true)
        {
            bool emitChord = false;
            if (checkClip)
            {
                float bx0 = HbFloat.Min(x0, HbFloat.Min(x1, x2));
                float bx1 = HbFloat.Max(x0, HbFloat.Max(x1, x2));
                float by0 = HbFloat.Min(y0, HbFloat.Min(y1, y2));
                float by1 = HbFloat.Max(y0, HbFloat.Max(y1, y2));
                if (bx1 < _flattenClipX0 || bx0 > _flattenClipX1 || by1 < _flattenClipY0 || by0 > _flattenClipY1)
                {
                    emitChord = true;
                }
                else if (bx0 >= _flattenClipX0 && bx1 <= _flattenClipX1 && by0 >= _flattenClipY0 && by1 <= _flattenClipY1)
                {
                    checkClip = false;
                }
            }
            if (!emitChord)
            {
                const float FlatThresh = 0.25f;
                float dx = x0 + x2 - (2f * x1);
                float dy = y0 + y2 - (2f * y1);
                if (dx < 0)
                {
                    dx = -dx;
                }
                if (dy < 0)
                {
                    dy = -dy;
                }
                emitChord = !(dx > FlatThresh || dy > FlatThresh);
            }
            if (!emitChord)
            {
                if (depth >= MaxFlattenDepth)
                {
                    _edgesLeft = 0;
                    _budgetRemaining = workLeft;
                    return;
                }
                if (workLeft <= 0)
                {
                    emitChord = true;
                }
                else
                {
                    workLeft--;
                }
            }
            if (emitChord)
            {
                EmitSegment(x0, y0, x2, y2);
                if (top == 0)
                {
                    _budgetRemaining = workLeft;
                    return;
                }
                ref QuadNode n = ref stack[--top];
                x0 = n.X0;
                y0 = n.Y0;
                x1 = n.X1;
                y1 = n.Y1;
                x2 = n.X2;
                y2 = n.Y2;
                depth = n.Depth;
                checkClip = n.CheckClip;
                continue;
            }
            float x01 = (x0 + x1) * 0.5f, y01 = (y0 + y1) * 0.5f;
            float x12 = (x1 + x2) * 0.5f, y12 = (y1 + y2) * 0.5f;
            float xm = (x01 + x12) * 0.5f, ym = (y01 + y12) * 0.5f;
            stack[top++] = new QuadNode { X0 = xm, Y0 = ym, X1 = x12, Y1 = y12, X2 = x2, Y2 = y2, Depth = depth + 1, CheckClip = checkClip };
            x2 = xm;
            y2 = ym;
            x1 = x01;
            y1 = y01;
            depth++;
        }
    }

    private void FlattenCubic(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3)
    {
        CubicStack stack = default;
        int top = 0;
        int depth = 0;
        bool checkClip = _flattenClipActive;
        long workLeft = _budgetRemaining;
        while (true)
        {
            bool emitChord = false;
            if (checkClip)
            {
                float bx0 = HbFloat.Min(HbFloat.Min(x0, x1), HbFloat.Min(x2, x3));
                float bx1 = HbFloat.Max(HbFloat.Max(x0, x1), HbFloat.Max(x2, x3));
                float by0 = HbFloat.Min(HbFloat.Min(y0, y1), HbFloat.Min(y2, y3));
                float by1 = HbFloat.Max(HbFloat.Max(y0, y1), HbFloat.Max(y2, y3));
                if (bx1 < _flattenClipX0 || bx0 > _flattenClipX1 || by1 < _flattenClipY0 || by0 > _flattenClipY1)
                {
                    emitChord = true;
                }
                else if (bx0 >= _flattenClipX0 && bx1 <= _flattenClipX1 && by0 >= _flattenClipY0 && by1 <= _flattenClipY1)
                {
                    checkClip = false;
                }
            }
            if (!emitChord)
            {
                const float FlatThresh = 0.5f;
                float d10x = (2f * x0) - (3f * x1) + x3;
                float d10y = (2f * y0) - (3f * y1) + y3;
                float d20x = x0 - (3f * x2) + (2f * x3);
                float d20y = y0 - (3f * y2) + (2f * y3);
                if (d10x < 0)
                {
                    d10x = -d10x;
                }
                if (d10y < 0)
                {
                    d10y = -d10y;
                }
                if (d20x < 0)
                {
                    d20x = -d20x;
                }
                if (d20y < 0)
                {
                    d20y = -d20y;
                }
                emitChord = !(d10x > FlatThresh || d10y > FlatThresh || d20x > FlatThresh || d20y > FlatThresh);
            }
            if (!emitChord)
            {
                if (depth >= MaxFlattenDepth)
                {
                    _edgesLeft = 0;
                    _budgetRemaining = workLeft;
                    return;
                }
                if (workLeft <= 0)
                {
                    emitChord = true;
                }
                else
                {
                    workLeft--;
                }
            }
            if (emitChord)
            {
                EmitSegment(x0, y0, x3, y3);
                if (top == 0)
                {
                    _budgetRemaining = workLeft;
                    return;
                }
                ref CubicNode n = ref stack[--top];
                x0 = n.X0;
                y0 = n.Y0;
                x1 = n.X1;
                y1 = n.Y1;
                x2 = n.X2;
                y2 = n.Y2;
                x3 = n.X3;
                y3 = n.Y3;
                depth = n.Depth;
                checkClip = n.CheckClip;
                continue;
            }
            float x01 = (x0 + x1) * 0.5f, y01 = (y0 + y1) * 0.5f;
            float x12 = (x1 + x2) * 0.5f, y12 = (y1 + y2) * 0.5f;
            float x23 = (x2 + x3) * 0.5f, y23 = (y2 + y3) * 0.5f;
            float x012 = (x01 + x12) * 0.5f, y012 = (y01 + y12) * 0.5f;
            float x123 = (x12 + x23) * 0.5f, y123 = (y12 + y23) * 0.5f;
            float xm = (x012 + x123) * 0.5f, ym = (y012 + y123) * 0.5f;
            stack[top++] = new CubicNode { X0 = xm, Y0 = ym, X1 = x123, Y1 = y123, X2 = x23, Y2 = y23, X3 = x3, Y3 = y3, Depth = depth + 1, CheckClip = checkClip };
            x3 = xm;
            y3 = ym;
            x2 = x012;
            y2 = y012;
            x1 = x01;
            y1 = y01;
            depth++;
        }
    }

    // ---- Analytic coverage rasterizer.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CellAdd<TArea, TCover>(Span<TArea> area, Span<TCover> cover, uint width, int col,
        int fx0, int fy0, int fx1, int fy1, int wind, ref uint xMin, ref uint xMax)
        where TArea : unmanaged, IBinaryInteger<TArea>
        where TCover : unmanaged, IBinaryInteger<TCover>
    {
        if ((uint)col >= width)
        {
            if (col < 0)
            {
                int dyl = fy1 - fy0;
                cover[0] += TCover.CreateTruncating(dyl * wind);
                xMin = Math.Min(xMin, 0u);
                xMax = Math.Max(xMax, 0u);
            }
            return;
        }
        int dy = fy1 - fy0;
        area[col] += TArea.CreateTruncating((long)(fx0 + fx1) * dy * wind);
        cover[col] += TCover.CreateTruncating(dy * wind);
        xMin = Math.Min(xMin, (uint)col);
        xMax = Math.Max(xMax, (uint)col);
    }

    private static int Clamp32(long v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);

    private static void EdgeSweepRow<TArea, TCover>(Span<TArea> area, Span<TCover> cover, uint width, int xOrg, int yTop,
        in Edge edge, ref uint xMin, ref uint xMax)
        where TArea : unmanaged, IBinaryInteger<TArea>
        where TCover : unmanaged, IBinaryInteger<TCover>
    {
        int yBot = (int)Math.Min((long)yTop + OnePixel, int.MaxValue);
        int ey0 = Math.Max(edge.YL, yTop);
        int ey1 = Math.Min(edge.YH, yBot);
        if (ey0 >= ey1)
        {
            return;
        }
        long x0_64 = edge.XL + ((((long)ey0 - edge.YL) * edge.Slope) >> 16);
        long x1_64 = edge.XL + ((((long)ey1 - edge.YL) * edge.Slope) >> 16);
        int x0 = Clamp32(x0_64);
        int x1 = Clamp32(x1_64);
        int fy0 = ey0 - yTop;
        int fy1 = ey1 - yTop;
        int cx0 = x0 >> PixelBits;
        int fx0 = x0 & PixelMask;
        int cx1 = x1 >> PixelBits;
        int fx1 = x1 & PixelMask;
        int wind = edge.Wind;

        if (cx0 == cx1)
        {
            CellAdd(area, cover, width, cx0 - xOrg, fx0, fy0, fx1, fy1, wind, ref xMin, ref xMax);
            return;
        }

        long totalDx = (long)x1 - x0;
        long totalDy = (long)fy1 - fy0;
        int deltaFy = (int)((long)OnePixel * totalDy / totalDx);

        if (totalDx > 0)
        {
            if ((uint)(cx0 - xOrg) < width && (uint)(cx1 - xOrg) < width)
            {
                int xb = Clamp32(((long)cx0 + 1) * OnePixel);
                int fyb = fy0 + (int)((((long)xb - x0) * totalDy) / totalDx);
                CellAdd(area, cover, width, cx0 - xOrg, fx0, fy0, OnePixel, fyb, wind, ref xMin, ref xMax);
                int fyPrev = fyb;
                for (int cx = cx0 + 1; cx < cx1; cx++)
                {
                    fyb = fyPrev + deltaFy;
                    CellAdd(area, cover, width, cx - xOrg, 0, fyPrev, OnePixel, fyb, wind, ref xMin, ref xMax);
                    fyPrev = fyb;
                }
                CellAdd(area, cover, width, cx1 - xOrg, 0, fyPrev, fx1, fy1, wind, ref xMin, ref xMax);
                return;
            }

            long colMin = xOrg;
            long colMax = (long)xOrg + width - 1;
            if (cx1 < colMin)
            {
                CellAdd(area, cover, width, -1, 0, fy0, 0, fy1, wind, ref xMin, ref xMax);
                return;
            }
            if (cx0 > colMax)
            {
                return;
            }
            {
                int xb = Clamp32(((long)cx0 + 1) * OnePixel);
                int fyb = fy0 + (int)((((long)xb - x0) * totalDy) / totalDx);
                int cx = cx0 + 1;
                int fyPrev = fyb;
                if (cx0 >= colMin)
                {
                    CellAdd(area, cover, width, cx0 - xOrg, fx0, fy0, OnePixel, fyb, wind, ref xMin, ref xMax);
                }
                else
                {
                    int cxSkip = (int)colMin;
                    fyPrev = fyb + (int)((long)(cxSkip - cx) * deltaFy);
                    CellAdd(area, cover, width, -1, 0, fy0, 0, fyPrev, wind, ref xMin, ref xMax);
                    cx = cxSkip;
                }
                int cxEnd = (int)Math.Min(cx1, colMax + 1);
                for (; cx < cxEnd; cx++)
                {
                    fyb = fyPrev + deltaFy;
                    CellAdd(area, cover, width, cx - xOrg, 0, fyPrev, OnePixel, fyb, wind, ref xMin, ref xMax);
                    fyPrev = fyb;
                }
                if (cx1 <= colMax)
                {
                    CellAdd(area, cover, width, cx1 - xOrg, 0, fyPrev, fx1, fy1, wind, ref xMin, ref xMax);
                }
            }
        }
        else
        {
            if ((uint)(cx0 - xOrg) < width && (uint)(cx1 - xOrg) < width)
            {
                int xb = Clamp32((long)cx0 * OnePixel);
                int fyb = fy0 + (int)((((long)xb - x0) * totalDy) / totalDx);
                CellAdd(area, cover, width, cx0 - xOrg, fx0, fy0, 0, fyb, wind, ref xMin, ref xMax);
                int fyPrev = fyb;
                for (int cx = cx0 - 1; cx > cx1; cx--)
                {
                    fyb = fyPrev - deltaFy;
                    CellAdd(area, cover, width, cx - xOrg, OnePixel, fyPrev, 0, fyb, wind, ref xMin, ref xMax);
                    fyPrev = fyb;
                }
                CellAdd(area, cover, width, cx1 - xOrg, OnePixel, fyPrev, fx1, fy1, wind, ref xMin, ref xMax);
                return;
            }

            long colMin = xOrg;
            long colMax = (long)xOrg + width - 1;
            if (cx0 < colMin)
            {
                CellAdd(area, cover, width, -1, 0, fy0, 0, fy1, wind, ref xMin, ref xMax);
                return;
            }
            if (cx1 > colMax)
            {
                return;
            }
            {
                int xb = Clamp32((long)cx0 * OnePixel);
                int fyb = fy0 + (int)((((long)xb - x0) * totalDy) / totalDx);
                CellAdd(area, cover, width, cx0 - xOrg, fx0, fy0, 0, fyb, wind, ref xMin, ref xMax);
                int cx = cx0 - 1;
                int fyPrev = fyb;
                if (cx > colMax)
                {
                    int cxSkip = (int)colMax;
                    fyPrev = fyb - (int)((long)(cx - cxSkip) * deltaFy);
                    cx = cxSkip;
                }
                int cxStop = (int)Math.Max(cx1, colMin - 1);
                for (; cx > cxStop; cx--)
                {
                    fyb = fyPrev - deltaFy;
                    CellAdd(area, cover, width, cx - xOrg, OnePixel, fyPrev, 0, fyb, wind, ref xMin, ref xMax);
                    fyPrev = fyb;
                }
                if (cx1 >= colMin)
                {
                    CellAdd(area, cover, width, cx1 - xOrg, OnePixel, fyPrev, fx1, fy1, wind, ref xMin, ref xMax);
                }
                else
                {
                    CellAdd(area, cover, width, -1, 0, fyPrev, 0, fy1, wind, ref xMin, ref xMax);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte AlphaByte(uint alpha) => (byte)(((alpha * 255) + (FullCoverage / 2)) >> ((2 * PixelBits) + 1));

    private static int SweepRowToAlpha(Span<byte> row, Span<int> area, Span<short> cover, uint xMin, uint xMax)
    {
        const int CoverScale = 2 * OnePixel;
        int coverAccum = 0;
        for (int x = (int)xMin; x <= (int)xMax; x++)
        {
            coverAccum += cover[x];
            int val = (coverAccum * CoverScale) - area[x];
            int alpha = val < 0 ? -val : val;
            if (alpha > FullCoverage)
            {
                alpha = FullCoverage;
            }
            row[x] = AlphaByte((uint)alpha);
            area[x] = 0;
            cover[x] = 0;
        }
        return coverAccum;
    }

    private static long SweepRowToAlphaWide(Span<byte> row, Span<long> area, Span<long> cover, uint xMin, uint xMax)
    {
        const int CoverScale = 2 * OnePixel;
        long coverAccum = 0;
        for (int x = (int)xMin; x <= (int)xMax; x++)
        {
            coverAccum += cover[x];
            long val = (coverAccum * CoverScale) - area[x];
            long alpha = val < 0 ? -val : val;
            if (alpha > FullCoverage)
            {
                alpha = FullCoverage;
            }
            row[x] = AlphaByte((uint)alpha);
            area[x] = 0;
            cover[x] = 0;
        }
        return coverAccum;
    }

    private static void Grow<T>(ref T[] a, uint size)
    {
        if (a.Length < size)
        {
            a = new T[size];
        }
    }

    /// <summary>
    /// <c>hb_raster_draw_render</c>: renders what was drawn into an A8 image, of the set extents or
    /// else the outline's bounding box (at most 4096 pixels a side), and clears the geometry.
    /// Null when the sweep would exceed the pixel budget.
    /// </summary>
    public RasterImage? Render()
    {
        try
        {
            return RenderCore();
        }
        finally
        {
            Clear();
        }
    }

    private RasterImage? RenderCore()
    {
        RasterExtents ext;
        if (_hasExtents)
        {
            ext = _fixedExtents;
        }
        else if (_edgeCount == 0)
        {
            ext = default;
        }
        else
        {
            int xmin = _edges[0].XL, xmax = _edges[0].XL;
            int ymin = _edges[0].YL, ymax = _edges[0].YH;
            for (int i = 0; i < _edgeCount; i++)
            {
                ref Edge e = ref _edges[i];
                xmin = Math.Min(xmin, Math.Min(e.XL, e.XH));
                xmax = Math.Max(xmax, Math.Max(e.XL, e.XH));
                ymin = Math.Min(ymin, e.YL);
                ymax = Math.Max(ymax, e.YH);
            }
            int x0 = xmin >> PixelBits;
            int y0 = ymin >> PixelBits;
            int x1 = (int)(((long)xmax + PixelMask) >> PixelBits);
            int y1 = (int)(((long)ymax + PixelMask) >> PixelBits);
            if (_hasClipBox)
            {
                x0 = Math.Max(x0, HbFloat.ClampToInt(MathF.Floor(_clipX0)));
                y0 = Math.Max(y0, HbFloat.ClampToInt(MathF.Floor(_clipY0)));
                x1 = Math.Min(x1, HbFloat.ClampToInt(MathF.Ceiling(_clipX1)));
                y1 = Math.Min(y1, HbFloat.ClampToInt(MathF.Ceiling(_clipY1)));
            }
            ext = new RasterExtents(x0, y0,
                (uint)Math.Min(Math.Max(0, (long)x1 - x0), MaxAutoDimension),
                (uint)Math.Min(Math.Max(0, (long)y1 - y0), MaxAutoDimension), 0);
        }
        if (ext.Stride == 0)
        {
            ext.Stride = (ext.Width + 3u) & ~3u;
        }

        if (_edgeCount != 0 && ext.Width != 0 && ext.Height != 0 && _budget != RasterBudget.Unlimited &&
            GetPixelWork() > Math.Max(RasterBudget.RasterPixels, RasterBudget.RasterDrawPasses * ext.Width * ext.Height))
        {
            return null;
        }

        RasterImage image = _recycledImage ?? new RasterImage();
        _recycledImage = null;
        if (!image.ConfigureCore(RasterFormat.A8, ext))
        {
            return null;
        }
        image.Clear();

        if (_edgeCount != 0 && ext.Width != 0 && ext.Height != 0)
        {
            uint width = ext.Width, height = ext.Height;
            Grow(ref _rowArea, width);
            Grow(ref _rowCover, width);
            _rowArea.AsSpan(0, (int)width).Clear();
            _rowCover.AsSpan(0, (int)width).Clear();
            Grow(ref _firstEdge, height);
            Span<uint> firstEdge = _firstEdge.AsSpan(0, (int)height);
            firstEdge.Fill(uint.MaxValue);
            for (int i = _edgeCount; i-- > 0;)
            {
                ref Edge e = ref _edges[i];
                long row = (long)(e.YL >> PixelBits) - ext.YOrigin;
                if (row < 0)
                {
                    row = 0;
                }
                if (row >= height)
                {
                    continue;
                }
                e.Next = firstEdge[(int)row];
                firstEdge[(int)row] = (uint)i;
            }

            const int XOrgMargin = 1 << (31 - PixelBits);
            int xOrg = Math.Clamp(ext.XOrigin, int.MinValue + XOrgMargin, int.MaxValue - XOrgMargin);

            int activeCount = 0;
            bool wideInitialized = false;
            Span<byte> buffer = image.WritableBuffer;
            for (uint row = 0; row < height; row++)
            {
                long yTop64 = ((long)ext.YOrigin + row) * OnePixel;
                int yTop = Clamp32(yTop64);
                for (uint i = firstEdge[(int)row]; i != uint.MaxValue; i = _edges[i].Next)
                {
                    if (activeCount == _activeEdges.Length)
                    {
                        Array.Resize(ref _activeEdges, Math.Max(64, _activeEdges.Length * 2));
                    }
                    _activeEdges[activeCount++] = i;
                }
                uint xMin = width, xMax = 0;
                int write = 0;
                bool useWide = activeCount > NarrowMaxActiveEdges;
                if (useWide && !wideInitialized)
                {
                    Grow(ref _rowAreaWide, width);
                    Grow(ref _rowCoverWide, width);
                    _rowAreaWide.AsSpan(0, (int)width).Clear();
                    _rowCoverWide.AsSpan(0, (int)width).Clear();
                    wideInitialized = true;
                }
                for (int j = 0; j < activeCount; j++)
                {
                    uint edgeIdx = _activeEdges[j];
                    ref Edge e = ref _edges[edgeIdx];
                    if (e.YH <= yTop)
                    {
                        continue;
                    }
                    if (useWide)
                    {
                        EdgeSweepRow<long, long>(_rowAreaWide, _rowCoverWide, width, xOrg, yTop, e, ref xMin, ref xMax);
                    }
                    else
                    {
                        EdgeSweepRow<int, short>(_rowArea, _rowCover, width, xOrg, yTop, e, ref xMin, ref xMax);
                    }
                    _activeEdges[write++] = edgeIdx;
                }
                activeCount = write;

                if (xMin <= xMax)
                {
                    Span<byte> rowBuf = buffer.Slice((int)(row * ext.Stride), (int)width);
                    long coverAccum = useWide
                        ? SweepRowToAlphaWide(rowBuf, _rowAreaWide, _rowCoverWide, xMin, xMax)
                        : SweepRowToAlpha(rowBuf, _rowArea, _rowCover, xMin, xMax);
                    if (coverAccum != 0)
                    {
                        long alpha = coverAccum * (2 * OnePixel);
                        alpha = alpha < 0 ? -alpha : alpha;
                        if (alpha > FullCoverage)
                        {
                            alpha = FullCoverage;
                        }
                        rowBuf[(int)(xMax + 1)..].Fill(AlphaByte((uint)alpha));
                    }
                }
            }
        }
        return image;
    }
}
