// Port of skrifa 0.40 outline/autohint/hint/outline.rs: applies the edge hints to the outline points (edge
// points, then strong points like IP, then weak points like IUP).
namespace HarfBuzz.Raster.Hinting.AutoHint;

internal static class AhHintOutline
{
    /// <summary>Aligns all the points of each edge to the edge's position (FreeType's <c>af_glyph_hints_align_edge_points</c>).</summary>
    public static void AlignEdgePoints(AhOutline outline, AhAxis axis, ScriptGroup group, in AhScale scale)
    {
        var edges = axis.Edges;
        var points = outline.Points;
        int pointCount = outline.PointCount;
        // Snapping is configurable for CJK.
        bool snap = group == ScriptGroup.Default
            || (axis.Dim == AhAxis.Horizontal && (scale.Flags & AhScale.HorizontalSnap) != 0)
            || (axis.Dim == AhAxis.Vertical && (scale.Flags & AhScale.VerticalSnap) != 0);
        foreach (ref readonly AhSegment segment in axis.SegmentSpan)
        {
            if ((uint)segment.EdgeIx >= (uint)axis.EdgeCount)
            {
                continue;
            }
            AhEdge edge = edges[segment.EdgeIx];
            int delta = edge.Pos - edge.Opos;
            int pointIx = segment.FirstIx;
            int lastIx = segment.LastIx;
            while (true)
            {
                if ((uint)pointIx >= (uint)pointCount)
                {
                    return;
                }
                ref AhPoint point = ref points[pointIx];
                if (axis.Dim == AhAxis.Horizontal)
                {
                    point.X = snap ? edge.Pos : point.X + delta;
                    point.Flags |= AhFlags.TouchedX;
                }
                else
                {
                    point.Y = snap ? edge.Pos : point.Y + delta;
                    point.Flags |= AhFlags.TouchedY;
                }
                if (pointIx == lastIx)
                {
                    break;
                }
                pointIx = point.NextIx;
            }
        }
    }

    /// <summary>Aligns the strong points, like TrueType's <c>IP</c> (FreeType's <c>af_glyph_hints_align_strong_points</c>).</summary>
    public static void AlignStrongPoints(AhOutline outline, AhAxis axis)
    {
        if (axis.EdgeCount == 0)
        {
            return;
        }
        int dim = axis.Dim;
        byte touchFlag = dim == AhAxis.Horizontal ? AhFlags.TouchedX : AhFlags.TouchedY;
        var edges = axis.EdgeSpan;
        foreach (ref AhPoint point in outline.PointSpan)
        {
            // Skip touched points; weak points are interpolated in the next pass.
            if ((point.Flags & (touchFlag | AhFlags.WeakInterpolation)) != 0)
            {
                continue;
            }
            (int u, int ou) = dim == AhAxis.Vertical ? (point.Fy, point.Oy) : (point.Fx, point.Ox);
            // Is the point before the first edge?
            ref AhEdge first = ref edges[0];
            if (first.Fpos - u >= 0)
            {
                StorePoint(ref point, dim, first.Pos - (first.Opos - ou));
                continue;
            }
            // Is the point after the last edge?
            ref AhEdge last = ref edges[^1];
            if (u - last.Fpos >= 0)
            {
                StorePoint(ref point, dim, last.Pos + (ou - last.Opos));
                continue;
            }
            // Find the enclosing edges. A linear search for few edges is needed to match FreeType when several
            // edges share an fpos.
            int minIx;
            if (edges.Length <= 8)
            {
                minIx = 0;
                bool onEdge = false;
                for (int i = 0; i < edges.Length; i++)
                {
                    if (edges[i].Fpos >= u)
                    {
                        if (edges[i].Fpos == u)
                        {
                            StorePoint(ref point, dim, edges[i].Pos);
                            onEdge = true;
                        }
                        minIx = i;
                        break;
                    }
                }
                if (onEdge)
                {
                    continue;
                }
            }
            else
            {
                minIx = 0;
                int maxIx = edges.Length;
                bool onEdge = false;
                while (minIx < maxIx)
                {
                    int midIx = (minIx + maxIx) >> 1;
                    int fpos = edges[midIx].Fpos;
                    if (u < fpos)
                    {
                        maxIx = midIx;
                    }
                    else if (u > fpos)
                    {
                        minIx = midIx + 1;
                    }
                    else
                    {
                        // On an edge.
                        StorePoint(ref point, dim, edges[midIx].Pos);
                        onEdge = true;
                        break;
                    }
                }
                if (onEdge)
                {
                    continue;
                }
            }
            // The point is not on an edge.
            if (minIx > 0)
            {
                ref AhEdge before = ref edges[minIx - 1];
                int scale = before.Scale;
                if (scale == 0)
                {
                    if (minIx >= edges.Length)
                    {
                        // edges.get(min_ix)? returns from the whole pass.
                        return;
                    }
                    ref AhEdge after = ref edges[minIx];
                    scale = HintMath.Div(after.Pos - before.Pos, after.Fpos - before.Fpos);
                    before.Scale = scale;
                }
                StorePoint(ref point, dim, before.Pos + HintMath.Mul(u - before.Fpos, scale));
            }
        }
    }

    /// <summary>Interpolates the weak points, like TrueType's <c>IUP</c> (FreeType's <c>af_glyph_hints_align_weak_points</c>).</summary>
    public static void AlignWeakPoints(AhOutline outline, int dim)
    {
        byte touchMarker;
        var all = outline.PointSpan;
        if (dim == AhAxis.Horizontal)
        {
            foreach (ref AhPoint p in all)
            {
                p.U = p.X;
                p.V = p.Ox;
            }
            touchMarker = AhFlags.TouchedX;
        }
        else
        {
            foreach (ref AhPoint p in all)
            {
                p.U = p.Y;
                p.V = p.Oy;
            }
            touchMarker = AhFlags.TouchedY;
        }
        foreach (var contour in outline.ContourSpan)
        {
            if (contour.Last >= all.Length || contour.First > contour.Last)
            {
                return;
            }
            var points = all[contour.First..(contour.Last + 1)];
            // Find the first touched point.
            int firstTouchedIx = -1;
            for (int i = 0; i < points.Length; i++)
            {
                if ((points[i].Flags & touchMarker) != 0)
                {
                    firstTouchedIx = i;
                    break;
                }
            }
            if (firstTouchedIx < 0)
            {
                continue;
            }
            int lastIx = points.Length - 1;
            int pointIx = firstTouchedIx;
            int lastTouchedIx;
            while (true)
            {
                // Skip any touched neighbors.
                while (pointIx < lastIx && (points[pointIx + 1].Flags & touchMarker) != 0)
                {
                    pointIx++;
                }
                lastTouchedIx = pointIx;
                // Find the next touched point.
                pointIx++;
                bool done = false;
                while (true)
                {
                    if (pointIx > lastIx)
                    {
                        done = true;
                        break;
                    }
                    if ((points[pointIx].Flags & touchMarker) != 0)
                    {
                        break;
                    }
                    pointIx++;
                }
                if (done)
                {
                    break;
                }
                IupInterpolate(points, lastTouchedIx + 1, pointIx - 1, lastTouchedIx, pointIx);
            }
            if (lastTouchedIx == firstTouchedIx)
            {
                // Special case: only one point was touched.
                IupShift(points, 0, lastIx, firstTouchedIx);
            }
            else
            {
                // Interpolate the remainder.
                if (lastTouchedIx < lastIx)
                {
                    IupInterpolate(points, lastTouchedIx + 1, lastIx, lastTouchedIx, firstTouchedIx);
                }
                if (firstTouchedIx > 0)
                {
                    IupInterpolate(points, 0, firstTouchedIx - 1, lastTouchedIx, firstTouchedIx);
                }
            }
        }
        // Save the interpolated values.
        if (dim == AhAxis.Horizontal)
        {
            foreach (ref AhPoint p in all)
            {
                p.X = p.U;
            }
        }
        else
        {
            foreach (ref AhPoint p in all)
            {
                p.Y = p.U;
            }
        }
    }

    private static void StorePoint(ref AhPoint point, int dim, int u)
    {
        if (dim == AhAxis.Horizontal)
        {
            point.X = u;
            point.Flags |= AhFlags.TouchedX;
        }
        else
        {
            point.Y = u;
            point.Flags |= AhFlags.TouchedY;
        }
    }

    /// <summary>Shifts points p1..=p2 (except the reference) by the reference point's delta; u is current, v original.</summary>
    private static void IupShift(Span<AhPoint> points, int p1Ix, int p2Ix, int refIx)
    {
        int delta = points[refIx].U - points[refIx].V;
        if (delta == 0)
        {
            return;
        }
        for (int i = p1Ix; i < refIx; i++)
        {
            ref AhPoint p = ref points[i];
            p.U = p.V + delta;
        }
        for (int i = refIx + 1; i <= p2Ix; i++)
        {
            ref AhPoint p = ref points[i];
            p.U = p.V + delta;
        }
    }

    /// <summary>Interpolates points p1..=p2 between two reference points.</summary>
    private static void IupInterpolate(Span<AhPoint> points, int p1Ix, int p2Ix, int ref1Ix, int ref2Ix)
    {
        if (p1Ix > p2Ix)
        {
            return;
        }
        AhPoint ref1 = points[ref1Ix];
        AhPoint ref2 = points[ref2Ix];
        if (ref1.V > ref2.V)
        {
            (ref1, ref2) = (ref2, ref1);
        }
        int u1 = ref1.U, v1 = ref1.V;
        int u2 = ref2.U, v2 = ref2.V;
        int d1 = u1 - v1;
        int d2 = u2 - v2;
        if (u1 == u2 || v1 == v2)
        {
            for (int i = p1Ix; i <= p2Ix; i++)
            {
                ref AhPoint p = ref points[i];
                p.U = p.V <= v1 ? p.V + d1 : p.V >= v2 ? p.V + d2 : u1;
            }
        }
        else
        {
            int scale = HintMath.Div(u2 - u1, v2 - v1);
            for (int i = p1Ix; i <= p2Ix; i++)
            {
                ref AhPoint p = ref points[i];
                p.U = p.V <= v1 ? p.V + d1 : p.V >= v2 ? p.V + d2 : u1 + HintMath.Mul(p.V - v1, scale);
            }
        }
    }
}
