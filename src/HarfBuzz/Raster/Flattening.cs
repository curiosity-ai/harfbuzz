using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace HarfBuzz.Raster;

/// <summary>Receives straight line segments in device space.</summary>
public interface ILineSink
{
    void AddLine(float x0, float y0, float x1, float y1);
}

/// <summary>
/// An outline sink that applies an affine transform and flattens quadratic and cubic curves into
/// line segments within <see cref="Tolerance"/> device pixels, forwarding them to <see cref="Lines"/>.
/// </summary>
public struct FlatteningSink<TLines> : IGlyphOutlineSink
    where TLines : ILineSink
{
    /// <summary>Maximum distance between a curve and its flattened chords, in device pixels.</summary>
    public const float Tolerance = 0.01f;
    private const int MaxSegments = 128;

    public TLines Lines;
    private readonly OutlineTransform _t;
    private float _x, _y, _startX, _startY;
    private bool _open;

    public FlatteningSink(TLines lines, in OutlineTransform transform)
    {
        Lines = lines;
        _t = transform;
    }

    public void MoveTo(float x, float y)
    {
        Close();
        var p = _t.Apply(x, y);
        _x = _startX = p.X;
        _y = _startY = p.Y;
        _open = true;
    }

    public void LineTo(float x, float y)
    {
        var p = _t.Apply(x, y);
        Line(p.X, p.Y);
    }

    /// <summary>
    /// <c>Math.Clamp((int)MathF.Ceiling(estimate), 1, MaxSegments)</c> (a NaN estimate gives 1, as the saturating cast
    /// of NaN is 0), clamped before converting so that the cheaper native conversion only sees values in range.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int SegmentCount(float estimate)
    {
        float segments = MathF.Ceiling(estimate);
        return segments >= MaxSegments ? MaxSegments : segments >= 1 ? float.ConvertToIntegerNative<int>(segments) : 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Line(float x, float y)
    {
        Lines.AddLine(_x, _y, x, y);
        _x = x;
        _y = y;
    }

    public void QuadraticTo(float cx, float cy, float x, float y)
    {
        var c = _t.Apply(cx, cy);
        var p = _t.Apply(x, y);
        float x0 = _x, y0 = _y;
        float ddx = x0 - 2 * c.X + p.X;
        float ddy = y0 - 2 * c.Y + p.Y;
        float dd = MathF.Sqrt(ddx * ddx + ddy * ddy);
        int n = SegmentCount(MathF.Sqrt(dd / (4 * Tolerance)));
        float step = 1f / n;
        int i = 1;
        if (Vector128.IsHardwareAccelerated)
        {
            // Four points at a time, lane for lane the same operations as the scalar loop (no contraction), so
            // the points are bit-identical; the lines still go to the sink in order.
            var stepV = Vector128.Create(step);
            var oneV = Vector128<float>.One;
            var twoV = Vector128.Create(2f);
            var lanes = Vector128.Create(0f, 1f, 2f, 3f);
            for (; i + 3 < n; i += 4)
            {
                var t = (Vector128.Create((float)i) + lanes) * stepV;
                var mt = oneV - t;
                var a = mt * mt;
                var b = twoV * mt * t;
                var d = t * t;
                var px = a * Vector128.Create(x0) + b * Vector128.Create(c.X) + d * Vector128.Create(p.X);
                var py = a * Vector128.Create(y0) + b * Vector128.Create(c.Y) + d * Vector128.Create(p.Y);
                Line(px.GetElement(0), py.GetElement(0));
                Line(px.GetElement(1), py.GetElement(1));
                Line(px.GetElement(2), py.GetElement(2));
                Line(px.GetElement(3), py.GetElement(3));
            }
        }
        for (; i < n; i++)
        {
            float t = i * step;
            float mt = 1 - t;
            float a = mt * mt, b = 2 * mt * t, d = t * t;
            Line(a * x0 + b * c.X + d * p.X, a * y0 + b * c.Y + d * p.Y);
        }
        Line(p.X, p.Y);
    }

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        var c1 = _t.Apply(c1x, c1y);
        var c2 = _t.Apply(c2x, c2y);
        var p = _t.Apply(x, y);
        float x0 = _x, y0 = _y;
        float ax = x0 - 2 * c1.X + c2.X, ay = y0 - 2 * c1.Y + c2.Y;
        float bx = c1.X - 2 * c2.X + p.X, by = c1.Y - 2 * c2.Y + p.Y;
        float dd = MathF.Sqrt(MathF.Max(ax * ax + ay * ay, bx * bx + by * by));
        int n = SegmentCount(MathF.Sqrt(0.75f * dd / Tolerance));
        float step = 1f / n;
        int i = 1;
        if (Vector128.IsHardwareAccelerated)
        {
            // As in QuadraticTo: the same operations lane for lane.
            var stepV = Vector128.Create(step);
            var oneV = Vector128<float>.One;
            var threeV = Vector128.Create(3f);
            var lanes = Vector128.Create(0f, 1f, 2f, 3f);
            for (; i + 3 < n; i += 4)
            {
                var t = (Vector128.Create((float)i) + lanes) * stepV;
                var mt = oneV - t;
                var a = mt * mt * mt;
                var b = threeV * mt * mt * t;
                var c = threeV * mt * t * t;
                var d = t * t * t;
                var px = a * Vector128.Create(x0) + b * Vector128.Create(c1.X) + c * Vector128.Create(c2.X) + d * Vector128.Create(p.X);
                var py = a * Vector128.Create(y0) + b * Vector128.Create(c1.Y) + c * Vector128.Create(c2.Y) + d * Vector128.Create(p.Y);
                Line(px.GetElement(0), py.GetElement(0));
                Line(px.GetElement(1), py.GetElement(1));
                Line(px.GetElement(2), py.GetElement(2));
                Line(px.GetElement(3), py.GetElement(3));
            }
        }
        for (; i < n; i++)
        {
            float t = i * step;
            float mt = 1 - t;
            float a = mt * mt * mt, b = 3 * mt * mt * t, c = 3 * mt * t * t, d = t * t * t;
            Line(a * x0 + b * c1.X + c * c2.X + d * p.X, a * y0 + b * c1.Y + c * c2.Y + d * p.Y);
        }
        Line(p.X, p.Y);
    }

    public void Close()
    {
        if (!_open)
        {
            return;
        }
        if (_x != _startX || _y != _startY)
        {
            Line(_startX, _startY);
        }
        _open = false;
    }
}

/// <summary>Tracks the bounding box of flattened lines.</summary>
public struct LineBounds : ILineSink
{
    public float XMin, YMin, XMax, YMax;
    public bool Any;

    public void AddLine(float x0, float y0, float x1, float y1)
    {
        if (!Any)
        {
            XMin = XMax = x0;
            YMin = YMax = y0;
            Any = true;
        }
        XMin = MathF.Min(XMin, MathF.Min(x0, x1));
        XMax = MathF.Max(XMax, MathF.Max(x0, x1));
        YMin = MathF.Min(YMin, MathF.Min(y0, y1));
        YMax = MathF.Max(YMax, MathF.Max(y0, y1));
    }
}
