namespace HarfBuzz.Tests.Gpu;

/// <summary>
/// The public draw helpers of hb-draw.cc that test-gpu.cc drives the encoders with: <c>hb_draw_move_to</c>
/// and friends over an <c>hb_draw_state_t</c> (a path opens at its first segment, closing it draws a line
/// back to its start), and the <c>hb_draw_line</c> / <c>hb_draw_rectangle</c> / <c>hb_draw_circle</c> shapes.
/// </summary>
internal sealed class HbDrawState(IGlyphOutlineSink sink)
{
    private bool _open;
    private float _startX, _startY, _x, _y;

    public void Reset()
    {
        _open = false;
        _startX = _startY = _x = _y = 0;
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
        sink.MoveTo(_x, _y);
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
        sink.LineTo(x, y);
        _x = x;
        _y = y;
    }

    public void QuadraticTo(float cx, float cy, float x, float y)
    {
        if (!_open)
        {
            StartPath();
        }
        sink.QuadraticTo(cx, cy, x, y);
        _x = x;
        _y = y;
    }

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        if (!_open)
        {
            StartPath();
        }
        sink.CubicTo(c1x, c1y, c2x, c2y, x, y);
        _x = x;
        _y = y;
    }

    public void ClosePath()
    {
        if (_open)
        {
            if (_startX != _x || _startY != _y)
            {
                sink.LineTo(_startX, _startY);
            }
            sink.Close();
        }
        _open = false;
        _startX = _x = _startY = _y = 0;
    }

    public enum LineCap
    {
        Butt,
        Square,
    }

    /// <summary><c>hb_draw_line</c>: a tapered line as a closed trapezoid.</summary>
    public void Line(float x0, float y0, float w0, float x1, float y1, float w1, LineCap cap)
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
        float tx = dx / len, ty = dy / len;
        float nx = -ty, ny = tx;
        float h0 = 0.5f * w0, h1 = 0.5f * w1;
        if (cap == LineCap.Square)
        {
            x0 -= tx * h0;
            y0 -= ty * h0;
            x1 += tx * h1;
            y1 += ty * h1;
        }
        MoveTo(x0 + (nx * h0), y0 + (ny * h0));
        LineTo(x1 + (nx * h1), y1 + (ny * h1));
        LineTo(x1 - (nx * h1), y1 - (ny * h1));
        LineTo(x0 - (nx * h0), y0 - (ny * h0));
        ClosePath();
    }

    private void RectContour(float x, float y, float w, float h, bool ccw)
    {
        MoveTo(x, y);
        if (ccw)
        {
            LineTo(x + w, y);
            LineTo(x + w, y + h);
            LineTo(x, y + h);
        }
        else
        {
            LineTo(x, y + h);
            LineTo(x + w, y + h);
            LineTo(x + w, y);
        }
        ClosePath();
    }

    /// <summary><c>hb_draw_rectangle</c>: filled when <paramref name="strokeWidth"/> is NaN, else stroked.</summary>
    public void Rectangle(float x, float y, float w, float h, float strokeWidth)
    {
        if (float.IsNaN(strokeWidth))
        {
            if (w == 0f || h == 0f)
            {
                return;
            }
            RectContour(x, y, w, h, ccw: true);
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
        RectContour(x - s, y - s, w + strokeWidth, h + strokeWidth, ccw: true);
        float iw = w - strokeWidth, ih = h - strokeWidth;
        if (iw > 0f && ih > 0f)
        {
            RectContour(x + s, y + s, iw, ih, ccw: false);
        }
    }

    private void CircleContour(float cx, float cy, float r, bool ccw)
    {
        const float K = 0.5522847498307936f;
        float ck = r * K;
        MoveTo(cx + r, cy);
        if (ccw)
        {
            CubicTo(cx + r, cy + ck, cx + ck, cy + r, cx, cy + r);
            CubicTo(cx - ck, cy + r, cx - r, cy + ck, cx - r, cy);
            CubicTo(cx - r, cy - ck, cx - ck, cy - r, cx, cy - r);
            CubicTo(cx + ck, cy - r, cx + r, cy - ck, cx + r, cy);
        }
        else
        {
            CubicTo(cx + r, cy - ck, cx + ck, cy - r, cx, cy - r);
            CubicTo(cx - ck, cy - r, cx - r, cy - ck, cx - r, cy);
            CubicTo(cx - r, cy + ck, cx - ck, cy + r, cx, cy + r);
            CubicTo(cx + ck, cy + r, cx + r, cy + ck, cx + r, cy);
        }
        ClosePath();
    }

    /// <summary><c>hb_draw_circle</c>: filled when <paramref name="strokeWidth"/> is NaN, else stroked.</summary>
    public void Circle(float cx, float cy, float r, float strokeWidth)
    {
        if (r <= 0f)
        {
            return;
        }
        if (float.IsNaN(strokeWidth))
        {
            CircleContour(cx, cy, r, ccw: true);
            return;
        }
        if (strokeWidth <= 0f || !float.IsFinite(strokeWidth))
        {
            return;
        }
        float s = 0.5f * strokeWidth;
        CircleContour(cx, cy, r + s, ccw: true);
        float ir = r - s;
        if (ir > 0f)
        {
            CircleContour(cx, cy, ir, ccw: false);
        }
    }
}
