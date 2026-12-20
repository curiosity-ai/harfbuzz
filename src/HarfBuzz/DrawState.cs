// Port of hb_draw_state_t and the path state machine of hb_draw_funcs_t (hb-draw.hh): move_to only
// records the point, the first segment emits it, close_path emits the closing line when the path
// does not end where it started, and a missing quadratic_to is promoted to a cubic in double
// precision (hb_draw_quadratic_to_nil). Also hb_draw_line / hb_draw_rectangle / hb_draw_circle.
using System.Runtime.CompilerServices;

namespace HarfBuzz;

/// <summary><c>hb_draw_state_t</c>.</summary>
internal struct DrawState
{
    public bool PathOpen;
    public float PathStartX, PathStartY;
    public float CurrentX, CurrentY;
}

/// <summary>
/// The emit callbacks of a <c>hb_draw_funcs_t</c> (<c>emit_move_to</c>, ...), called by
/// <see cref="DrawStateMachine"/> with the state before the segment.
/// </summary>
internal interface IDrawEmitter
{
    void EmitMoveTo(ref DrawState st, float x, float y);

    void EmitLineTo(ref DrawState st, float x, float y);

    void EmitQuadraticTo(ref DrawState st, float cx, float cy, float x, float y);

    void EmitCubicTo(ref DrawState st, float c1x, float c1y, float c2x, float c2y, float x, float y);

    void EmitClosePath(ref DrawState st);
}

/// <summary>The <c>hb_draw_funcs_t</c> state machine over an <see cref="IDrawEmitter"/>.</summary>
internal static class DrawStateMachine
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MoveTo<T>(T f, ref DrawState st, float x, float y)
        where T : IDrawEmitter
    {
        if (st.PathOpen)
        {
            ClosePath(f, ref st);
        }
        st.CurrentX = x;
        st.CurrentY = y;
    }

    private static void StartPath<T>(T f, ref DrawState st)
        where T : IDrawEmitter
    {
        f.EmitMoveTo(ref st, st.CurrentX, st.CurrentY);
        st.PathOpen = true;
        st.PathStartX = st.CurrentX;
        st.PathStartY = st.CurrentY;
    }

    public static void LineTo<T>(T f, ref DrawState st, float x, float y)
        where T : IDrawEmitter
    {
        if (!st.PathOpen)
        {
            StartPath(f, ref st);
        }
        f.EmitLineTo(ref st, x, y);
        st.CurrentX = x;
        st.CurrentY = y;
    }

    public static void QuadraticTo<T>(T f, ref DrawState st, float cx, float cy, float x, float y)
        where T : IDrawEmitter
    {
        if (!st.PathOpen)
        {
            StartPath(f, ref st);
        }
        f.EmitQuadraticTo(ref st, cx, cy, x, y);
        st.CurrentX = x;
        st.CurrentY = y;
    }

    public static void CubicTo<T>(T f, ref DrawState st, float c1x, float c1y, float c2x, float c2y, float x, float y)
        where T : IDrawEmitter
    {
        if (!st.PathOpen)
        {
            StartPath(f, ref st);
        }
        f.EmitCubicTo(ref st, c1x, c1y, c2x, c2y, x, y);
        st.CurrentX = x;
        st.CurrentY = y;
    }

    public static void ClosePath<T>(T f, ref DrawState st)
        where T : IDrawEmitter
    {
        if (st.PathOpen)
        {
            if (st.PathStartX != st.CurrentX || st.PathStartY != st.CurrentY)
            {
                f.EmitLineTo(ref st, st.PathStartX, st.PathStartY);
            }
            f.EmitClosePath(ref st);
        }
        st.PathOpen = false;
        st.PathStartX = st.CurrentX = st.PathStartY = st.CurrentY = 0;
    }

    /// <summary><c>hb_draw_quadratic_to_nil</c>: the quadratic as a cubic, computed in double precision.</summary>
    public static void QuadraticAsCubic<T>(T f, ref DrawState st, float cx, float cy, float x, float y)
        where T : IDrawEmitter
    {
        const double TwoThird = 0.66666666666666666666666667;
        double currentX = st.CurrentX, currentY = st.CurrentY;
        double dcx = cx, dcy = cy, tx = x, ty = y;
        f.EmitCubicTo(ref st,
            (float)(currentX + ((dcx - currentX) * TwoThird)),
            (float)(currentY + ((dcy - currentY) * TwoThird)),
            (float)(tx + ((dcx - tx) * TwoThird)),
            (float)(ty + ((dcy - ty) * TwoThird)),
            x, y);
    }
}

/// <summary>
/// <c>hb_draw_session_t</c>: an <see cref="IGlyphOutlineSink"/> for <see cref="Font.DrawGlyph{TSink}(uint, ref TSink)"/>
/// that runs the state machine with a fresh state, closing the path at <see cref="End"/>.
/// </summary>
internal struct DrawSession<T>(T funcs) : IGlyphOutlineSink
    where T : IDrawEmitter
{
    private DrawState _st;

    public void MoveTo(float x, float y) => DrawStateMachine.MoveTo(funcs, ref _st, x, y);

    public void LineTo(float x, float y) => DrawStateMachine.LineTo(funcs, ref _st, x, y);

    public void QuadraticTo(float cx, float cy, float x, float y) => DrawStateMachine.QuadraticTo(funcs, ref _st, cx, cy, x, y);

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
        DrawStateMachine.CubicTo(funcs, ref _st, c1x, c1y, c2x, c2y, x, y);

    public void Close() => DrawStateMachine.ClosePath(funcs, ref _st);

    public void End() => DrawStateMachine.ClosePath(funcs, ref _st);
}

/// <summary>The line cap of <see cref="DrawShapes.Line{TSink}"/> (<c>hb_draw_line_cap_t</c>).</summary>
public enum DrawLineCap
{
    Butt = 0,
    Square = 1,
}

/// <summary>
/// <c>hb_draw_line</c>, <c>hb_draw_rectangle</c> and <c>hb_draw_circle</c> (hb-draw.cc): shapes drawn as
/// outline contours into any sink; a NaN stroke width fills, a positive one strokes.
/// </summary>
public static class DrawShapes
{
    /// <summary><c>hb_draw_line</c>: a stroked line from width <paramref name="w0"/> to <paramref name="w1"/> (NaN: <paramref name="w0"/>).</summary>
    public static void Line<TSink>(ref TSink sink, float x0, float y0, float w0, float x1, float y1, float w1, DrawLineCap cap)
        where TSink : IGlyphOutlineSink
    {
        if (float.IsNaN(w1))
        {
            w1 = w0;
        }
        float dx = x1 - x0, dy = y1 - y0;
        float len = MathF.Sqrt((dx * dx) + (dy * dy));
        if (len <= 0f)
        {
            return;
        }
        float tx = dx / len;
        float ty = dy / len;
        float nx = -ty;
        float ny = tx;
        float h0 = 0.5f * w0;
        float h1 = 0.5f * w1;
        if (cap == DrawLineCap.Square)
        {
            x0 -= tx * h0;
            y0 -= ty * h0;
            x1 += tx * h1;
            y1 += ty * h1;
        }
        sink.MoveTo(x0 + (nx * h0), y0 + (ny * h0));
        sink.LineTo(x1 + (nx * h1), y1 + (ny * h1));
        sink.LineTo(x1 - (nx * h1), y1 - (ny * h1));
        sink.LineTo(x0 - (nx * h0), y0 - (ny * h0));
        sink.Close();
    }

    private static void RectContour<TSink>(ref TSink sink, float x, float y, float w, float h, bool ccw)
        where TSink : IGlyphOutlineSink
    {
        sink.MoveTo(x, y);
        if (ccw)
        {
            sink.LineTo(x + w, y);
            sink.LineTo(x + w, y + h);
            sink.LineTo(x, y + h);
        }
        else
        {
            sink.LineTo(x, y + h);
            sink.LineTo(x + w, y + h);
            sink.LineTo(x + w, y);
        }
        sink.Close();
    }

    /// <summary><c>hb_draw_rectangle</c>.</summary>
    public static void Rectangle<TSink>(ref TSink sink, float x, float y, float w, float h, float strokeWidth)
        where TSink : IGlyphOutlineSink
    {
        if (float.IsNaN(strokeWidth))
        {
            if (w == 0f || h == 0f)
            {
                return;
            }
            RectContour(ref sink, x, y, w, h, true);
            return;
        }
        if (strokeWidth <= 0f || !float.IsFinite(strokeWidth))
        {
            return;
        }
        if (w < 0f)
        {
            x += w;
            w = -w;
        }
        if (h < 0f)
        {
            y += h;
            h = -h;
        }
        float s = 0.5f * strokeWidth;
        RectContour(ref sink, x - s, y - s, w + strokeWidth, h + strokeWidth, true);
        float iw = w - strokeWidth;
        float ih = h - strokeWidth;
        if (iw > 0f && ih > 0f)
        {
            RectContour(ref sink, x + s, y + s, iw, ih, false);
        }
    }

    private static void CircleContour<TSink>(ref TSink sink, float cx, float cy, float r, bool ccw)
        where TSink : IGlyphOutlineSink
    {
        const float K = 0.5522847498307936f;
        float ck = r * K;
        sink.MoveTo(cx + r, cy);
        if (ccw)
        {
            sink.CubicTo(cx + r, cy + ck, cx + ck, cy + r, cx, cy + r);
            sink.CubicTo(cx - ck, cy + r, cx - r, cy + ck, cx - r, cy);
            sink.CubicTo(cx - r, cy - ck, cx - ck, cy - r, cx, cy - r);
            sink.CubicTo(cx + ck, cy - r, cx + r, cy - ck, cx + r, cy);
        }
        else
        {
            sink.CubicTo(cx + r, cy - ck, cx + ck, cy - r, cx, cy - r);
            sink.CubicTo(cx - ck, cy - r, cx - r, cy - ck, cx - r, cy);
            sink.CubicTo(cx - r, cy + ck, cx - ck, cy + r, cx, cy + r);
            sink.CubicTo(cx + ck, cy + r, cx + r, cy + ck, cx + r, cy);
        }
        sink.Close();
    }

    /// <summary><c>hb_draw_circle</c>: four cubics a contour.</summary>
    public static void Circle<TSink>(ref TSink sink, float cx, float cy, float r, float strokeWidth)
        where TSink : IGlyphOutlineSink
    {
        if (r <= 0f)
        {
            return;
        }
        if (float.IsNaN(strokeWidth))
        {
            CircleContour(ref sink, cx, cy, r, true);
            return;
        }
        if (strokeWidth <= 0f || !float.IsFinite(strokeWidth))
        {
            return;
        }
        float s = 0.5f * strokeWidth;
        CircleContour(ref sink, cx, cy, r + s, true);
        float ir = r - s;
        if (ir > 0f)
        {
            CircleContour(ref sink, cx, cy, ir, false);
        }
    }
}
