// Port of hb-subset-instancer-iup.cc (itself a port of fontTools' varLib/iup.py): picks the points whose
// deltas must be kept so that interpolation (IUP) reproduces the others within the tolerance.
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Instancer;

internal static class Iup
{
    private const int MaxLookback = 8;
    private const int PageBits = 512; // hb_bit_page_t::PAGE_BITS

    private static void BoundForcedSet(ReadOnlySpan<ContourPoint> pts, ReadOnlySpan<int> xd, ReadOnlySpan<int> yd, bool[] forced, double tolerance)
    {
        int len = pts.Length;
        int nextI = 0;
        for (int i = len - 1; i >= 0; i--)
        {
            int lastI = (len + i - 1) % len;
            for (int j = 0; j < 2; j++)
            {
                double cj, lcj, ncj, dj, ldj, ndj;
                if (j == 0)
                {
                    cj = pts[i].X; dj = xd[i];
                    lcj = pts[lastI].X; ldj = xd[lastI];
                    ncj = pts[nextI].X; ndj = xd[nextI];
                }
                else
                {
                    cj = pts[i].Y; dj = yd[i];
                    lcj = pts[lastI].Y; ldj = yd[lastI];
                    ncj = pts[nextI].Y; ndj = yd[nextI];
                }
                double c1, c2, d1, d2;
                if (lcj <= ncj)
                {
                    c1 = lcj; c2 = ncj; d1 = ldj; d2 = ndj;
                }
                else
                {
                    c1 = ncj; c2 = lcj; d1 = ndj; d2 = ldj;
                }
                bool force = false;
                if (c1 == c2)
                {
                    if (Math.Abs(d1 - d2) > tolerance && Math.Abs(dj) > tolerance) force = true;
                }
                else if (c1 <= cj && cj <= c2)
                {
                    if (!(Math.Min(d1, d2) - tolerance <= dj && dj <= Math.Max(d1, d2) + tolerance)) force = true;
                }
                else if (d1 != d2)
                {
                    if (cj < c1)
                    {
                        if (Math.Abs(dj) > tolerance && Math.Abs(dj - d1) > tolerance && ((dj - tolerance < d1) != (d1 < d2))) force = true;
                    }
                    else if (Math.Abs(dj) > tolerance && Math.Abs(dj - d2) > tolerance && ((d2 < dj + tolerance) != (d1 < d2)))
                    {
                        force = true;
                    }
                }
                if (force)
                {
                    forced[i] = true;
                    break;
                }
            }
            nextI = i;
        }
    }

    private static T[] Rotate<T>(ReadOnlySpan<T> a, int k)
    {
        int n = a.Length;
        T[] o = new T[n];
        if (n == 0) return o;
        k = k < 0 ? n - ((-k) % n) : k % n;
        a.Slice(n - k, k).CopyTo(o);
        a[..(n - k)].CopyTo(o.AsSpan(k));
        return o;
    }

    private static bool IupSegment(ReadOnlySpan<ContourPoint> pts, ReadOnlySpan<int> xd, ReadOnlySpan<int> yd, ContourPoint p1, ContourPoint p2,
        int p1dx, int p2dx, int p1dy, int p2dy, double toleranceSq, double[] ix, double[] iy)
    {
        int n = pts.Length;
        for (int j = 0; j < 2; j++)
        {
            double x1, x2, d1, d2;
            ReadOnlySpan<int> input;
            double[] output;
            if (j == 0)
            {
                x1 = p1.X; x2 = p2.X; d1 = p1dx; d2 = p2dx; input = xd; output = ix;
            }
            else
            {
                x1 = p1.Y; x2 = p2.Y; d1 = p1dy; d2 = p2dy; input = yd; output = iy;
            }
            if (x1 == x2)
            {
                double v = d1 == d2 ? d1 : 0.0;
                for (int i = 0; i < n; i++) output[i] = v;
                continue;
            }
            if (x1 > x2)
            {
                (x1, x2) = (x2, x1);
                (d1, d2) = (d2, d1);
            }
            double scale = (d2 - d1) / (x2 - x1);
            for (int i = 0; i < n; i++)
            {
                double x = j == 0 ? pts[i].X : pts[i].Y;
                double d = x <= x1 ? d1 : x >= x2 ? d2 : d1 + ((x - x1) * scale);
                output[i] = d;
                double err = d - input[i];
                if (err * err > toleranceSq) return false;
            }
        }
        return true;
    }

    private static bool CanIupInBetween(ReadOnlySpan<ContourPoint> pts, ReadOnlySpan<int> xd, ReadOnlySpan<int> yd, ContourPoint p1, ContourPoint p2,
        int p1dx, int p2dx, int p1dy, int p2dy, double toleranceSq, double[] ix, double[] iy)
    {
        if (!IupSegment(pts, xd, yd, p1, p2, p1dx, p2dx, p1dy, p2dy, toleranceSq, ix, iy)) return false;
        for (int i = 0; i < pts.Length; i++)
        {
            double dx = xd[i] - ix[i];
            double dy = yd[i] - iy[i];
            if ((dx * dx) + (dy * dy) > toleranceSq) return false;
        }
        return true;
    }

    private static void OptimizeDp(ReadOnlySpan<ContourPoint> pts, ReadOnlySpan<int> xd, ReadOnlySpan<int> yd, bool[] forced, double toleranceSq,
        int lookback, int[] costs, int[] chain)
    {
        int n = pts.Length;
        lookback = Math.Min(lookback, MaxLookback);
        double[] ix = new double[n], iy = new double[n];
        for (int i = 0; i < n; i++)
        {
            int bestCost = i == 0 ? 1 : costs[i - 1] + 1;
            costs[i] = bestCost;
            chain[i] = i == 0 ? -1 : i - 1;
            if (i > 0 && Has(forced, i - 1)) continue;
            int lookbackIndex = Math.Max(i - lookback + 1, -1);
            for (int j = i - 2; j >= lookbackIndex; j--)
            {
                int cost = j == -1 ? 1 : costs[j] + 1;
                int numPoints = i - j - 1;
                int p1 = j == -1 ? n - 1 : j;
                if (cost < bestCost &&
                    CanIupInBetween(pts.Slice(j + 1, numPoints), xd.Slice(j + 1, numPoints), yd.Slice(j + 1, numPoints), pts[p1], pts[i],
                        xd[p1], xd[i], yd[p1], yd[i], toleranceSq, ix, iy))
                {
                    bestCost = cost;
                    costs[i] = bestCost;
                    chain[i] = j;
                }
                if (j > 0 && Has(forced, j)) break;
            }
        }
    }

    private static bool Has(bool[] set, int i) => (uint)i < (uint)set.Length && set[i];

    private static bool ContourOptimize(ReadOnlySpan<ContourPoint> pts, ReadOnlySpan<int> xd, ReadOnlySpan<int> yd, Span<bool> opt, double tolerance)
    {
        int n = pts.Length;
        if (opt.Length != n || xd.Length != n || yd.Length != n) return false;
        if (n > PageBits)
        {
            opt.Fill(true);
            return true;
        }
        double toleranceSq = tolerance * tolerance;
        bool allWithin = true;
        for (int i = 0; i < n; i++)
        {
            double dx = xd[i], dy = yd[i];
            if ((dx * dx) + (dy * dy) > toleranceSq)
            {
                allWithin = false;
                break;
            }
        }
        if (allWithin) return true;
        if (n == 1)
        {
            opt[0] = true;
            return true;
        }
        bool allEqual = true;
        for (int i = 1; i < n; i++)
        {
            if (xd[i] != xd[0] || yd[i] != yd[0])
            {
                allEqual = false;
                break;
            }
        }
        if (allEqual)
        {
            opt[0] = true;
            return true;
        }

        bool[] forced = new bool[n];
        BoundForcedSet(pts, xd, yd, forced, tolerance);
        int forcedMax = -1, forcedPop = 0;
        for (int i = 0; i < n; i++)
        {
            if (!forced[i]) continue;
            forcedMax = i;
            forcedPop++;
        }

        if (forcedPop != 0)
        {
            int k = n - 1 - forcedMax;
            if (k < 0) return false;
            ContourPoint[] rotPoints = Rotate(pts, k);
            int[] rotX = Rotate(xd, k), rotY = Rotate(yd, k);
            bool[] rotForced = new bool[n];
            int kk = k % n;
            for (int i = 0; i < n; i++)
                if (forced[i]) rotForced[(i + kk) % n] = true;
            int[] costs = new int[n], chain = new int[n];
            OptimizeDp(rotPoints, rotX, rotY, rotForced, toleranceSq, n, costs, chain);
            bool[] solution = new bool[n];
            int solutionPop = 0;
            int index = n - 1;
            while (index != -1)
            {
                if (!solution[index])
                {
                    solution[index] = true;
                    solutionPop++;
                }
                index = chain[index];
            }
            if (solutionPop == 0 || forcedPop > solutionPop) return false;
            for (int i = 0; i < n; i++)
                if (solution[i]) opt[i] = true;
            bool[] rotIndices = Rotate<bool>(opt, -k);
            rotIndices.CopyTo(opt);
        }
        else
        {
            int len2 = n * 2;
            ContourPoint[] rp = new ContourPoint[len2];
            int[] rx = new int[len2], ry = new int[len2];
            pts.CopyTo(rp);
            pts.CopyTo(rp.AsSpan(n));
            xd.CopyTo(rx);
            xd.CopyTo(rx.AsSpan(n));
            yd.CopyTo(ry);
            yd.CopyTo(ry.AsSpan(n));
            int[] costs = new int[len2], chain = new int[len2];
            OptimizeDp(rp, rx, ry, forced, toleranceSq, n, costs, chain);

            int len = len2;
            int[] chainSizes = new int[len], chainOrder = new int[len], chainNext = new int[len];
            for (int i = len - 1; i >= 0; i--)
            {
                chainSizes[i]++;
                int parent = chain[i];
                if (parent >= 0) chainSizes[parent] += chainSizes[i];
            }
            int nextRoot = 0;
            for (int i = 0; i < len; i++)
            {
                int parent = chain[i];
                ref int next = ref parent < 0 ? ref nextRoot : ref chainNext[parent];
                chainOrder[i] = next;
                chainNext[i] = next + 1;
                next += chainSizes[i];
            }
            int bestCost = n + 1, bestStart = n - 1;
            for (int start = n - 1; start < len; start++)
            {
                int lookback = start - n;
                if (lookback >= 0 && (uint)(chainOrder[start] - chainOrder[lookback]) >= (uint)chainSizes[lookback]) continue;
                int costI = lookback < 0 ? 0 : costs[lookback];
                int cost = costs[start] - costI;
                if (cost <= bestCost)
                {
                    bestStart = start;
                    bestCost = cost;
                }
            }
            for (int i = bestStart; i > bestStart - n; i = chain[i]) opt[i % n] = true;
        }
        return true;
    }

    /// <summary><c>iup_delta_optimize</c>.</summary>
    public static bool IupDeltaOptimize(List<ContourPoint> contourPoints, int[] xDeltas, int[] yDeltas, bool[] optIndices, double tolerance)
    {
        int count = contourPoints.Count;
        if (optIndices.Length != count) return false;
        List<int> endPoints = new(count);
        if (count < 4)
        {
            for (int i = 0; i < count; i++) endPoints.Add(i);
        }
        else
        {
            for (int i = 0; i < count - 4; i++)
                if (contourPoints[i].IsEndPoint) endPoints.Add(i);
            for (int i = count - 4; i < count; i++) endPoints.Add(i);
        }
        ReadOnlySpan<ContourPoint> pts = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(contourPoints);
        int start = 0;
        foreach (int end in endPoints)
        {
            int len = end - start + 1;
            if (!ContourOptimize(pts.Slice(start, len), xDeltas.AsSpan(start, len), yDeltas.AsSpan(start, len), optIndices.AsSpan(start, len), tolerance))
                return false;
            start = end + 1;
        }
        return true;
    }
}
