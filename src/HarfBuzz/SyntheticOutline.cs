// Port of hb-outline.{hh,cc}: the recording pen hb_font_t::draw_glyph_or_fail uses for synthetic
// slant and emboldening (hb_outline_t: translate, slant, control_area, embolden, replay).
namespace HarfBuzz;

/// <summary><c>hb_outline_t</c> with <c>hb_outline_recording_pen</c>: records what the draw session emits.</summary>
internal struct OutlineRecording : IGlyphOutlineSink
{
    private enum PointType : byte
    {
        MoveTo,
        LineTo,
        QuadraticTo,
        CubicTo,
    }

    private float[] _x, _y;
    private PointType[] _types;
    private int[] _contours;
    private int _points, _contourCount;

    // The buffers of the last recording returned on this thread (drawing must not allocate in steady state).
    [ThreadStatic]
    private static OutlineRecording? t_cached;

    public static OutlineRecording Rent()
    {
        OutlineRecording r = t_cached ?? new OutlineRecording
        {
            _x = new float[64],
            _y = new float[64],
            _types = new PointType[64],
            _contours = new int[8],
        };
        t_cached = null;
        r._points = r._contourCount = 0;
        return r;
    }

    public readonly void Return() => t_cached = this;

    private void Push(float x, float y, PointType type)
    {
        if (_points == _x.Length)
        {
            int n = _points * 2;
            Array.Resize(ref _x, n);
            Array.Resize(ref _y, n);
            Array.Resize(ref _types, n);
        }
        _x[_points] = x;
        _y[_points] = y;
        _types[_points] = type;
        _points++;
    }

    public void MoveTo(float x, float y) => Push(x, y, PointType.MoveTo);

    public void LineTo(float x, float y) => Push(x, y, PointType.LineTo);

    public void QuadraticTo(float cx, float cy, float x, float y)
    {
        Push(cx, cy, PointType.QuadraticTo);
        Push(x, y, PointType.QuadraticTo);
    }

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        Push(c1x, c1y, PointType.CubicTo);
        Push(c2x, c2y, PointType.CubicTo);
        Push(x, y, PointType.CubicTo);
    }

    public void Close()
    {
        if (_contourCount == _contours.Length)
        {
            Array.Resize(ref _contours, _contourCount * 2);
        }
        _contours[_contourCount++] = _points;
    }

    /// <summary><c>hb_outline_t::replay</c> through a draw session (move_to records, close_path closes).</summary>
    public readonly void Replay<TSink>(ref TSink sink)
        where TSink : IGlyphOutlineSink
    {
        var session = new OT.DrawSession<TSink>(ref sink, OutlineTransform.Identity);
        int first = 0;
        for (int c = 0; c < _contourCount; c++)
        {
            int end = _contours[c];
            int i = first;
            while (i < end)
            {
                switch (_types[i])
                {
                    case PointType.MoveTo:
                        session.MoveTo(_x[i], _y[i]);
                        i++;
                        break;
                    case PointType.LineTo:
                        session.LineTo(_x[i], _y[i]);
                        i++;
                        break;
                    case PointType.QuadraticTo:
                        // The draw session has no quadratic entry; emit through the same state machine.
                        session.QuadraticTo(_x[i], _y[i], i + 1 < end ? _x[i + 1] : 0, i + 1 < end ? _y[i + 1] : 0);
                        i += 2;
                        break;
                    case PointType.CubicTo:
                        session.CubicTo(_x[i], _y[i], i + 1 < end ? _x[i + 1] : 0, i + 1 < end ? _y[i + 1] : 0,
                            i + 2 < end ? _x[i + 2] : 0, i + 2 < end ? _y[i + 2] : 0);
                        i += 3;
                        break;
                }
            }
            session.ClosePath();
            first = end;
        }
    }

    public readonly void Translate(float dx, float dy)
    {
        for (int i = 0; i < _points; i++)
        {
            _x[i] += dx;
            _y[i] += dy;
        }
    }

    public readonly void Scale(float sx, float sy)
    {
        for (int i = 0; i < _points; i++)
        {
            _x[i] *= sx;
            _y[i] *= sy;
        }
    }

    public readonly void Slant(float slantXY)
    {
        for (int i = 0; i < _points; i++)
        {
            _x[i] += slantXY * _y[i];
        }
    }

    private readonly float ControlArea()
    {
        float a = 0;
        int first = 0;
        for (int c = 0; c < _contourCount; c++)
        {
            int contour = _contours[c];
            for (int i = first; i < contour; i++)
            {
                int j = i + 1 < contour ? i + 1 : first;
                a += (_x[i] * _y[j]) - (_y[i] * _x[j]);
            }
            first = contour;
        }
        return a * .5f;
    }

    private static float NormalizeLen(ref float x, ref float y)
    {
        float len = float.Hypot(x, y);
        if (len != 0)
        {
            x /= len;
            y /= len;
        }
        return len;
    }

    /// <summary><c>hb_outline_t::embolden</c>, FreeType's <c>FT_Outline_EmboldenXY</c>.</summary>
    public readonly void Embolden(float xStrength, float yStrength, float xShift, float yShift)
    {
        if ((xStrength == 0 && yStrength == 0) || _points == 0)
        {
            return;
        }
        xStrength /= 2f;
        yStrength /= 2f;
        bool orientationNegative = ControlArea() < 0;
        int first = 0;
        for (int c = 0; c < _contourCount; c++)
        {
            float inX = 0, inY = 0, outX = 0, outY = 0, anchorX = 0, anchorY = 0;
            float lIn = 0, lOut = 0, lAnchor = 0;
            int last = _contours[c] - 1;
            // The loop below does not terminate on an empty contour.
            if (last < first)
            {
                continue;
            }
            // Counter j cycles though the points; counter i advances only when points are moved;
            // anchor k marks the first moved point.
            for (int i = last, j = first, k = -1; j != i && i != k; j = j < last ? j + 1 : first)
            {
                if (j != k)
                {
                    outX = _x[j] - _x[i];
                    outY = _y[j] - _y[i];
                    lOut = NormalizeLen(ref outX, ref outY);
                    if (lOut == 0)
                    {
                        continue;
                    }
                }
                else
                {
                    outX = anchorX;
                    outY = anchorY;
                    lOut = lAnchor;
                }
                if (lIn != 0)
                {
                    if (k < 0)
                    {
                        k = i;
                        anchorX = inX;
                        anchorY = inY;
                        lAnchor = lIn;
                    }
                    float d = (inX * outX) + (inY * outY);
                    float shiftX, shiftY;
                    // Shift only if the turn is less than ~160 degrees.
                    if (d > -15f / 16f)
                    {
                        d += 1f;
                        // Shift components along the lateral bisector in proper orientation.
                        shiftX = inY + outY;
                        shiftY = inX + outX;
                        if (orientationNegative)
                        {
                            shiftX = -shiftX;
                        }
                        else
                        {
                            shiftY = -shiftY;
                        }
                        // Restrict the shift magnitude to better handle collapsing segments.
                        float q = (outX * inY) - (outY * inX);
                        if (orientationNegative)
                        {
                            q = -q;
                        }
                        float l = lIn < lOut ? lIn : lOut;
                        // Non-strict inequalities avoid divide-by-zero when q == l == 0.
                        shiftX = xStrength * q <= l * d ? shiftX * xStrength / d : shiftX * l / q;
                        shiftY = yStrength * q <= l * d ? shiftY * yStrength / d : shiftY * l / q;
                    }
                    else
                    {
                        shiftX = shiftY = 0;
                    }
                    for (; i != j; i = i < last ? i + 1 : first)
                    {
                        _x[i] += xShift + shiftX;
                        _y[i] += yShift + shiftY;
                    }
                }
                else
                {
                    i = j;
                }
                inX = outX;
                inY = outY;
                lIn = lOut;
            }
            first = last + 1;
        }
    }
}

/// <summary><c>hb_draw_extents_get_funcs</c>: every point, control points included.</summary>
internal struct DrawExtentsSink() : IGlyphOutlineSink
{
    public HbExtents Extents = HbExtents.Void;

    public void MoveTo(float x, float y) => Extents.AddPoint(x, y);

    public void LineTo(float x, float y) => Extents.AddPoint(x, y);

    public void QuadraticTo(float cx, float cy, float x, float y)
    {
        Extents.AddPoint(cx, cy);
        Extents.AddPoint(x, y);
    }

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        Extents.AddPoint(c1x, c1y);
        Extents.AddPoint(c2x, c2y);
        Extents.AddPoint(x, y);
    }

    public readonly void Close()
    {
    }
}
