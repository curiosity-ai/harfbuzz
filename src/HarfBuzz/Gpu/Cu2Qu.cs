// Port of hb-gpu-cu2qu.hh: cubic-to-quadratic Bézier conversion for the hb-gpu draw encoder
// (after fonttools' cu2qu).
namespace HarfBuzz.Gpu;

internal static class Cu2Qu
{
    /// <summary><c>HB_GPU_CU2QU_MAX_N</c>: most quadratics one cubic is converted to.</summary>
    public const int MaxN = 64;

    public readonly record struct Point(double X, double Y);

    private static Point Lerp(Point a, Point b, double t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));

    /// <summary>
    /// <c>hb_gpu_cubic_approx_quadratic</c>: the quadratic whose control point is where the cubic's end
    /// tangents meet, when the two curves are within <paramref name="tolerance"/> of each other as sets.
    /// </summary>
    public static bool ApproxQuadratic(Point c0, Point c1, Point c2, Point c3, double tolerance, out Point q1)
    {
        double ax = c1.X - c0.X, ay = c1.Y - c0.Y;
        double dx = c3.X - c2.X, dy = c3.Y - c2.Y;
        // A control point on its end point: take the direction from the other control point.
        if (ax == 0 && ay == 0)
        {
            ax = c2.X - c0.X;
            ay = c2.Y - c0.Y;
        }
        if (dx == 0 && dy == 0)
        {
            dx = c3.X - c1.X;
            dy = c3.Y - c1.Y;
        }
        double px = -ay, py = ax;
        double denom = (px * dx) + (py * dy);
        if (Math.Abs(denom) < 1e-12)
        {
            q1 = default;
            return false;
        }
        double h = ((px * (c0.X - c2.X)) + (py * (c0.Y - c2.Y))) / denom;
        q1 = new Point(c2.X + (dx * h), c2.Y + (dy * h));

        // The two legs of the quadratic, and how far along them the cubic's control points are.
        // Written so that NaN gives up.
        var a = new Point(q1.X - c0.X, q1.Y - c0.Y);
        var z = new Point(c3.X - q1.X, c3.Y - q1.Y);
        double aa = (a.X * a.X) + (a.Y * a.Y);
        double zz = (z.X * z.X) + (z.Y * z.Y);
        if (!(aa > 0 && zz > 0))
        {
            return false;
        }
        double l1 = (((c1.X - c0.X) * a.X) + ((c1.Y - c0.Y) * a.Y)) / aa;
        double l2 = (((c3.X - c2.X) * z.X) + ((c3.Y - c2.Y) * z.Y)) / zz;
        if (!(l1 >= 0 && l1 <= 2 && l2 >= 0 && l2 <= 2))
        {
            return false;
        }
        double p = (l1 * .5) - (1.0 / 3.0), r = (1.0 / 3.0) - (l2 * .5);
        double e2Max = GpuDraw.HbMax(p * p, r * r);
        double e2Min = p * r <= 0 ? 0.0 : GpuDraw.HbMin(p * p, r * r);
        double g = l1 + l2 - (4.0 / 3.0);
        double m = GpuDraw.HbMax(Math.Abs(g + (3 * e2Max)), Math.Abs(g + (3 * e2Min)));
        return 3.0 / 16.0 * m * Hypot(a.X - z.X, a.Y - z.Y) <= tolerance;
    }

    /// <summary>
    /// C's <c>hypot</c> as glibc computes it (sysdeps/ieee754/dbl-64/e_hypot.c, without FMA): within an
    /// ulp but not correctly rounded, so cu2qu's tolerance tests decide like HarfBuzz's.
    /// </summary>
    private static readonly double s_scale = Math.ScaleB(1.0, -600);
    private static readonly double s_largeVal = Math.ScaleB(1.0, 511);
    private static readonly double s_tinyVal = Math.ScaleB(1.0, -511);
    private static readonly double s_eps = Math.ScaleB(1.0, -54);

    internal static double Hypot(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
        {
            return double.IsInfinity(x) || double.IsInfinity(y) ? double.PositiveInfinity : x + y;
        }
        x = Math.Abs(x);
        y = Math.Abs(y);
        double ax = x < y ? y : x;
        double ay = x < y ? x : y;
        if (ax > s_largeVal)
        {
            if (ay <= ax * s_eps)
            {
                return ax + ay;
            }
            return HypotKernel(ax * s_scale, ay * s_scale) / s_scale;
        }
        if (ay < s_tinyVal)
        {
            if (ax >= ay / s_eps)
            {
                return ax + ay;
            }
            return HypotKernel(ax / s_scale, ay / s_scale) * s_scale;
        }
        if (ay <= ax * s_eps)
        {
            return ax + ay;
        }
        return HypotKernel(ax, ay);
    }

    private static double HypotKernel(double ax, double ay)
    {
        double t1, t2;
        double h = Math.Sqrt((ax * ax) + (ay * ay));
        if (h <= 2.0 * ay)
        {
            double delta = h - ay;
            t1 = ax * ((2.0 * delta) - ax);
            t2 = (delta - (2.0 * (ax - ay))) * delta;
        }
        else
        {
            double delta = h - ax;
            t1 = 2.0 * delta * (ax - (2.0 * ay));
            t2 = (((4.0 * delta) - ay) * ay) + (delta * delta);
        }
        h -= (t1 + t2) / (2.0 * h);
        return h;
    }

    /// <summary>A cubic in the power basis, to cut pieces out of (<c>hb_gpu_cu2qu_cubic_t</c>).</summary>
    private readonly struct Cubic(Point c0, Point c1, Point c2, Point c3)
    {
        public readonly Point C0 = c0, C3 = c3;
        public readonly Point B1 = new(3 * (c1.X - c0.X), 3 * (c1.Y - c0.Y));
        public readonly Point B2 = new(3 * (c0.X - (2 * c1.X) + c2.X), 3 * (c0.Y - (2 * c1.Y) + c2.Y));
        public readonly Point B3 = new(c3.X - (3 * c2.X) + (3 * c1.X) - c0.X, c3.Y - (3 * c2.Y) + (3 * c1.Y) - c0.Y);

        public Point At(double t) =>
            new(C0.X + (t * (B1.X + (t * (B2.X + (t * B3.X))))), C0.Y + (t * (B1.Y + (t * (B2.Y + (t * B3.Y))))));

        public Point DerivativeAt(double t) =>
            new(B1.X + (t * ((2 * B2.X) + (t * 3 * B3.X))), B1.Y + (t * ((2 * B2.Y) + (t * 3 * B3.Y))));

        /// <summary>Control points of the k-th of n equal pieces.</summary>
        public void Piece(int k, int n, Span<Point> output)
        {
            double t0 = (double)k / n, t1 = (double)(k + 1) / n;
            double third = (t1 - t0) / 3;
            Point d0 = DerivativeAt(t0), d1 = DerivativeAt(t1);
            output[0] = k != 0 ? At(t0) : C0;
            output[3] = k + 1 < n ? At(t1) : C3;
            output[1] = new Point(output[0].X + (d0.X * third), output[0].Y + (d0.Y * third));
            output[2] = new Point(output[3].X - (d1.X * third), output[3].Y - (d1.Y * third));
        }
    }

    /// <summary><c>hb_gpu_cubic_spline_control</c>: the off-curve point for the k-th of n pieces.</summary>
    private static Point SplineControl(ReadOnlySpan<Point> p, int k, int n)
    {
        var q0 = new Point(p[0].X + ((p[1].X - p[0].X) * 1.5), p[0].Y + ((p[1].Y - p[0].Y) * 1.5));
        var q1 = new Point(p[3].X + ((p[2].X - p[3].X) * 1.5), p[3].Y + ((p[2].Y - p[3].Y) * 1.5));
        return Lerp(q0, q1, (double)k / (n - 1));
    }

    /// <summary><c>hb_gpu_cubic_spline_error</c>: how far the spline of n &gt; 1 quadratics gets from its cubic.</summary>
    private static double SplineError(int n)
    {
        if (n == 2)
        {
            return 4.0 / 27.0;
        }
        double g = (n - 2) / (4.0 * (n - 1));
        double first = 4.0 / 27.0 * (1 + g) * (1 + g) * (1 + g);
        double w2 = (.25 - (.5 / (n - 1))) / 3;
        double second = ((n - 3) / (4.0 * (n - 1))) + (2 * w2 * Math.Sqrt(w2));
        return GpuDraw.HbMax(first, second);
    }

    /// <summary><c>hb_gpu_cubic_to_quadratics</c>: converts a cubic into quadratic segments of <paramref name="g"/>.</summary>
    public static void CubicToQuadratics(GpuDraw g, Point c0, Point c1, Point c2, Point c3, double tolerance)
    {
        // Charge a unit for the fit test and one for each quadratic computed.
        ref long budget = ref g.BudgetRemainingRef;
        if (!g.Success || !GpuBudget.Spend(ref budget, 1))
        {
            return;
        }
        if (ApproxQuadratic(c0, c1, c2, c3, tolerance, out Point q))
        {
            g.AccConicTo(q.X, q.Y, c3.X, c3.Y);
            return;
        }
        var cubic = new Cubic(c0, c1, c2, c3);

        // The least n whose spline is within tolerance; NaN goes past the last.
        double d3 = Hypot(cubic.B3.X, cubic.B3.Y);
        int n = 2;
        while (n <= MaxN && !(d3 * SplineError(n) <= tolerance * n * n * n))
        {
            n++;
        }
        if (n > MaxN)
        {
            // Far beyond what the encoder can store: emit the control polygon.
            g.AccLineTo(c1.X, c1.Y);
            g.AccLineTo(c2.X, c2.Y);
            g.AccLineTo(c3.X, c3.Y);
            return;
        }
        if (!GpuBudget.Spend(ref budget, 1, (uint)n))
        {
            return;
        }
        Span<Point> piece = stackalloc Point[4];
        cubic.Piece(0, n, piece);
        Point off = SplineControl(piece, 0, n);
        for (int k = 1; k < n; k++)
        {
            cubic.Piece(k, n, piece);
            Point nextOff = SplineControl(piece, k, n);
            Point on = Lerp(off, nextOff, 0.5);
            g.AccConicTo(off.X, off.Y, on.X, on.Y);
            off = nextOff;
        }
        g.AccConicTo(off.X, off.Y, c3.X, c3.Y);
    }
}
