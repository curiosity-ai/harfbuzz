// Port of skrifa 0.40 outline/autohint/topo/segments.rs (segment computation and linking, latin and cjk).
namespace HarfBuzz.Raster.Hinting.AutoHint;

internal static class AhSegments
{
    // Bounds for score, position and coordinate values.
    private const int MaxScore = 32000;
    private const int MinScore = -32000;

    /// <summary>Computes the segments of one dimension (FreeType's <c>af_latin_hints_compute_segments</c>).</summary>
    public static bool ComputeSegments(AhOutline outline, AhAxis axis, ScriptGroup group)
    {
        _ = group;
        AssignPointUvs(outline, axis.Dim);
        if (!BuildSegments(outline, axis))
        {
            return false;
        }
        AdjustSegmentHeights(outline, axis);
        // FreeType's cjk round segment detection never runs (fontations issue 1129, point 2).
        return true;
    }

    /// <summary>Links segments into stems and serifs; <paramref name="maxWidth"/> refines the latin score.</summary>
    public static void LinkSegments(AhOutline outline, AhAxis axis, int scale, ScriptGroup group, int? maxWidth)
    {
        if (group == ScriptGroup.Default)
        {
            LinkSegmentsDefault(outline, axis, maxWidth);
        }
        else
        {
            LinkSegmentsCjk(outline, axis, scale);
        }
    }

    private static void LinkSegmentsDefault(AhOutline outline, AhAxis axis, int? maxWidthOpt)
    {
        int maxWidth = maxWidthOpt ?? 0;
        int lenThreshold = Math.Max(AhMath.DerivedConstant(outline.UnitsPerEm, 8), 1);
        int lenScore = AhMath.DerivedConstant(outline.UnitsPerEm, 6000);
        const int DistScore = 3000;
        var segments = axis.SegmentSpan;
        for (int ix1 = 0; ix1 < segments.Length; ix1++)
        {
            if (segments[ix1].Dir != axis.MajorDir)
            {
                continue;
            }
            int pos1 = segments[ix1].Pos;
            // Search for stems having opposite directions, with seg1 to the "left" of seg2.
            for (int ix2 = 0; ix2 < segments.Length; ix2++)
            {
                AhSegment seg1 = segments[ix1];
                AhSegment seg2 = segments[ix2];
                int pos2 = seg2.Pos;
                if (seg1.Dir.IsOpposite(seg2.Dir) && pos2 > pos1)
                {
                    // The min/max choices here are intentional.
                    int min = Math.Max(seg1.MinCoord, seg2.MinCoord);
                    int max = Math.Min(seg1.MaxCoord, seg2.MaxCoord);
                    int len = max - min;
                    if (len >= lenThreshold)
                    {
                        int dist = pos2 - pos1;
                        int distDemerit;
                        if (maxWidth != 0)
                        {
                            // Distance demerits are based on multiples of max_width.
                            int delta = (dist << 10) / maxWidth - (1 << 10);
                            distDemerit = delta > 10_000 ? MaxScore : delta > 0 ? delta * delta / DistScore : 0;
                        }
                        else
                        {
                            distDemerit = dist;
                        }
                        int score = distDemerit + lenScore / len;
                        if (score < seg1.Score)
                        {
                            segments[ix1].Score = score;
                            segments[ix1].LinkIx = ix2;
                        }
                        if (score < seg2.Score)
                        {
                            segments[ix2].Score = score;
                            segments[ix2].LinkIx = ix1;
                        }
                    }
                }
            }
        }
        // Now compute "serif" segments.
        for (int ix1 = 0; ix1 < segments.Length; ix1++)
        {
            int ix2 = segments[ix1].LinkIx;
            if (ix2 < 0)
            {
                continue;
            }
            int seg2Link = segments[ix2].LinkIx;
            if (seg2Link != ix1)
            {
                segments[ix1].LinkIx = -1;
                segments[ix1].SerifIx = seg2Link;
            }
        }
    }

    private static void LinkSegmentsCjk(AhOutline outline, AhAxis axis, int scale)
    {
        int lenThreshold = AhMath.DerivedConstant(outline.UnitsPerEm, 8);
        int distThreshold = HintMath.Div(64 * 3, scale);
        var segments = axis.SegmentSpan;
        for (int ix1 = 0; ix1 < segments.Length; ix1++)
        {
            if (segments[ix1].Dir != axis.MajorDir)
            {
                continue;
            }
            int pos1 = segments[ix1].Pos;
            for (int ix2 = 0; ix2 < segments.Length; ix2++)
            {
                AhSegment seg1 = segments[ix1];
                AhSegment seg2 = segments[ix2];
                if (ix1 == ix2 || !seg1.Dir.IsOpposite(seg2.Dir))
                {
                    continue;
                }
                int pos2 = seg2.Pos;
                int dist = pos2 - pos1;
                if (dist < 0)
                {
                    continue;
                }
                int min = Math.Max(seg1.MinCoord, seg2.MinCoord);
                int max = Math.Min(seg1.MaxCoord, seg2.MaxCoord);
                int len = max - min;
                if (len >= lenThreshold)
                {
                    if (CheckSeg(seg1, dist, len))
                    {
                        segments[ix1].Score = dist;
                        segments[ix1].Len = len;
                        segments[ix1].LinkIx = ix2;
                    }
                    if (CheckSeg(seg2, dist, len))
                    {
                        segments[ix2].Score = dist;
                        segments[ix2].Len = len;
                        segments[ix2].LinkIx = ix1;
                    }
                }
            }
        }
        // Now compute "serif" segments.
        for (int ix1 = 0; ix1 < segments.Length; ix1++)
        {
            AhSegment seg1 = segments[ix1];
            if (seg1.Score >= distThreshold)
            {
                continue;
            }
            if (seg1.LinkIx < 0)
            {
                continue;
            }
            int link1Ix = seg1.LinkIx;
            AhSegment link1 = segments[link1Ix];
            if (link1.LinkIx != ix1 || link1.Pos <= seg1.Pos)
            {
                continue;
            }
            for (int ix2 = 0; ix2 < segments.Length; ix2++)
            {
                AhSegment seg2 = segments[ix2];
                if (seg2.Pos > seg1.Pos || ix1 == ix2)
                {
                    continue;
                }
                if (seg2.LinkIx < 0)
                {
                    continue;
                }
                AhSegment link2 = segments[seg2.LinkIx];
                if (link2.LinkIx != ix2 || link2.Pos < link1.Pos)
                {
                    continue;
                }
                if (seg1.Pos == seg2.Pos && link1.Pos == link2.Pos)
                {
                    continue;
                }
                if (seg2.Score <= seg1.Score || seg1.Score * 4 <= seg2.Score)
                {
                    continue;
                }
                if (seg1.Len >= seg2.Len * 3)
                {
                    int link2Ix = seg2.LinkIx;
                    for (int k = 0; k < segments.Length; k++)
                    {
                        int linkIx = segments[k].LinkIx;
                        if (linkIx == ix2)
                        {
                            segments[k].LinkIx = -1;
                            segments[k].SerifIx = link1Ix;
                        }
                        else if (linkIx == link2Ix)
                        {
                            segments[k].LinkIx = -1;
                            segments[k].SerifIx = ix1;
                        }
                    }
                }
                else
                {
                    segments[ix1].LinkIx = -1;
                    segments[link1Ix].LinkIx = -1;
                    break;
                }
            }
        }
        for (int ix1 = 0; ix1 < segments.Length; ix1++)
        {
            AhSegment seg1 = segments[ix1];
            if (seg1.LinkIx < 0)
            {
                continue;
            }
            AhSegment seg2 = segments[seg1.LinkIx];
            if (seg2.LinkIx != ix1)
            {
                segments[ix1].LinkIx = -1;
                if (seg2.Score < distThreshold || seg1.Score < seg2.Score * 4)
                {
                    segments[ix1].SerifIx = seg2.LinkIx;
                }
            }
        }
    }

    private static bool CheckSeg(in AhSegment seg, int dist, int len) =>
        dist * 8 < seg.Score * 9 && (dist * 8 < seg.Score * 7 || seg.Len < len);

    private static void AssignPointUvs(AhOutline outline, int dim)
    {
        if (dim == AhAxis.Horizontal)
        {
            foreach (ref AhPoint p in outline.PointSpan)
            {
                p.U = p.Fx;
                p.V = p.Fy;
            }
        }
        else
        {
            foreach (ref AhPoint p in outline.PointSpan)
            {
                p.U = p.Fy;
                p.V = p.Fx;
            }
        }
    }

    /// <summary>Captured state while building segments: "coordinates" run along a segment (v), "positions" across it (u).</summary>
    private struct State
    {
        public int MinPos, MaxPos, MinCoord, MaxCoord;
        public byte MinFlags, MaxFlags;
        public int MinOnCoord, MaxOnCoord;

        public static State Initial => new()
        {
            MinPos = MaxScore,
            MaxPos = MinScore,
            MinCoord = MaxScore,
            MaxCoord = MinScore,
            MinOnCoord = MaxScore,
            MaxOnCoord = MinScore,
        };

        public readonly void ApplyToSegment(ref AhSegment segment, int flatThreshold)
        {
            segment.Pos = (short)((MinPos + MaxPos) >> 1);
            segment.Delta = (short)((MaxPos - MinPos) >> 1);
            // Round if either end point is a control point and the on-curve points in between fit in the limit.
            if (((MinFlags & AhFlags.OnCurve) == 0 || (MaxFlags & AhFlags.OnCurve) == 0) && MaxOnCoord - MinOnCoord < flatThreshold)
            {
                segment.Flags |= AhSegment.Round;
            }
            segment.MinCoord = (short)MinCoord;
            segment.MaxCoord = (short)MaxCoord;
            segment.Height = (short)(MaxCoord - MinCoord);
        }
    }

    private static bool BuildSegments(AhOutline outline, AhAxis axis)
    {
        int flatThreshold = outline.UnitsPerEm / 14;
        axis.SegmentCount = 0;
        AhDirection majorDir = axis.MajorDir.Normalize();
        AhDirection segmentDir = majorDir;
        var points = outline.Points;
        foreach (var contour in outline.ContourSpan)
        {
            bool isSinglePointContour = contour.Length == 1;
            int pointIx = contour.First;
            int lastIx = contour.Prev(pointIx);
            State state = State.Initial;
            State prevState = state;
            int prevSegmentIx = -1;
            int segmentIx = 0;
            // Check if we start on an edge and if so, find its starting point.
            if (points[pointIx].OutDir.IsSameAxis(majorDir) && points[lastIx].OutDir.IsSameAxis(majorDir))
            {
                lastIx = pointIx;
                while (true)
                {
                    pointIx = contour.Prev(pointIx);
                    if (!points[pointIx].OutDir.IsSameAxis(majorDir))
                    {
                        pointIx = contour.Next(pointIx);
                        break;
                    }
                    if (pointIx == lastIx)
                    {
                        break;
                    }
                }
            }
            lastIx = pointIx;
            bool onEdge = false;
            bool passed = false;
            while (true)
            {
                if (onEdge)
                {
                    AhPoint point = points[pointIx];
                    state.MinPos = Math.Min(state.MinPos, point.U);
                    state.MaxPos = Math.Max(state.MaxPos, point.U);
                    int v = point.V;
                    if (v < state.MinCoord)
                    {
                        state.MinCoord = v;
                        state.MinFlags = point.Flags;
                    }
                    if (v > state.MaxCoord)
                    {
                        state.MaxCoord = v;
                        state.MaxFlags = point.Flags;
                    }
                    if (point.IsOnCurve)
                    {
                        state.MinOnCoord = Math.Min(state.MinOnCoord, point.V);
                        state.MaxOnCoord = Math.Max(state.MaxOnCoord, point.V);
                    }
                    if (point.OutDir != segmentDir || pointIx == lastIx)
                    {
                        var segments = axis.Segments;
                        if (prevSegmentIx < 0 || segments[segmentIx].FirstIx != segments[prevSegmentIx].LastIx)
                        {
                            // Leaving an edge: finish the new segment.
                            ref AhSegment segment = ref segments[segmentIx];
                            segment.LastIx = (ushort)pointIx;
                            state.ApplyToSegment(ref segment, flatThreshold);
                            prevSegmentIx = segmentIx;
                            prevState = state;
                        }
                        else
                        {
                            // The points are the same, so merge the segments.
                            ref AhSegment prevSegment = ref segments[prevSegmentIx];
                            if (points[prevSegment.LastIx].InDir == point.InDir)
                            {
                                // Identical directions: unify the segments and update the constraints.
                                state.MinPos = Math.Min(prevState.MinPos, state.MinPos);
                                state.MaxPos = Math.Max(prevState.MaxPos, state.MaxPos);
                                if (prevState.MinCoord < state.MinCoord)
                                {
                                    state.MinCoord = prevState.MinCoord;
                                    state.MinFlags = prevState.MinFlags;
                                }
                                if (prevState.MaxCoord > state.MaxCoord)
                                {
                                    state.MaxCoord = prevState.MaxCoord;
                                    state.MaxFlags = prevState.MaxFlags;
                                }
                                state.MinOnCoord = Math.Min(prevState.MinOnCoord, state.MinOnCoord);
                                state.MaxOnCoord = Math.Max(prevState.MaxOnCoord, state.MaxOnCoord);
                                prevSegment.LastIx = (ushort)pointIx;
                                state.ApplyToSegment(ref prevSegment, flatThreshold);
                            }
                            else
                            {
                                // Different directions: use the properties of the longer segment.
                                if (Math.Abs(prevState.MaxCoord - prevState.MinCoord) > Math.Abs(state.MaxCoord - state.MinCoord))
                                {
                                    // Discard the current segment.
                                    prevState.MinPos = Math.Min(prevState.MinPos, state.MinPos);
                                    prevState.MaxPos = Math.Max(prevState.MaxPos, state.MaxPos);
                                    prevSegment.LastIx = (ushort)pointIx;
                                    prevSegment.Pos = (short)((prevState.MinPos + prevState.MaxPos) >> 1);
                                    prevSegment.Delta = (short)((prevState.MaxPos - prevState.MinPos) >> 1);
                                }
                                else
                                {
                                    // Discard the previous segment.
                                    state.MinPos = Math.Min(state.MinPos, prevState.MinPos);
                                    state.MaxPos = Math.Max(state.MaxPos, prevState.MaxPos);
                                    AhSegment segment = segments[segmentIx];
                                    segment.LastIx = (ushort)pointIx;
                                    state.ApplyToSegment(ref segment, flatThreshold);
                                    segments[prevSegmentIx] = segment;
                                    prevState = state;
                                }
                            }
                            axis.SegmentCount--;
                        }
                        onEdge = false;
                    }
                }
                if (pointIx == lastIx)
                {
                    if (passed)
                    {
                        break;
                    }
                    passed = true;
                }
                AhPoint p = points[pointIx];
                if (!onEdge && (p.OutDir.IsSameAxis(majorDir) || isSinglePointContour))
                {
                    if (axis.SegmentCount > 1000)
                    {
                        axis.SegmentCount = 0;
                        return false;
                    }
                    segmentIx = axis.SegmentCount;
                    segmentDir = p.OutDir;
                    var segment = AhSegment.Create(segmentDir, pointIx, MaxScore);
                    state.MinPos = p.U;
                    state.MaxPos = p.U;
                    state.MinCoord = p.V;
                    state.MaxCoord = p.V;
                    state.MinFlags = p.Flags;
                    state.MaxFlags = p.Flags;
                    if (!p.IsOnCurve)
                    {
                        state.MinOnCoord = MaxScore;
                        state.MaxOnCoord = MinScore;
                    }
                    else
                    {
                        state.MinOnCoord = p.V;
                        state.MaxOnCoord = p.V;
                    }
                    onEdge = true;
                    if (isSinglePointContour)
                    {
                        segment.Pos = (short)state.MinPos;
                        if (!p.IsOnCurve)
                        {
                            segment.Flags |= AhSegment.Round;
                        }
                        segment.MinCoord = (short)p.V;
                        segment.MaxCoord = (short)p.V;
                        segment.Height = 0;
                        onEdge = false;
                    }
                    axis.PushSegment(segment);
                }
                pointIx = contour.Next(pointIx);
            }
        }
        return true;
    }

    /// <summary>Slightly increases segment heights where it helps to detect and ignore serifs.</summary>
    private static void AdjustSegmentHeights(AhOutline outline, AhAxis axis)
    {
        var points = outline.Points;
        foreach (ref AhSegment segment in axis.SegmentSpan)
        {
            AhPoint first = points[segment.FirstIx];
            AhPoint last = points[segment.LastIx];
            AhPoint prev = points[first.PrevIx];
            AhPoint next = points[last.NextIx];
            if (first.V < last.V)
            {
                if (prev.V < first.V)
                {
                    AdjustHeight(ref segment, first.V, prev.V);
                }
                if (next.V > last.V)
                {
                    AdjustHeight(ref segment, next.V, last.V);
                }
            }
            else
            {
                if (prev.V > first.V)
                {
                    AdjustHeight(ref segment, prev.V, first.V);
                }
                if (next.V < last.V)
                {
                    AdjustHeight(ref segment, last.V, next.V);
                }
            }
        }

        static void AdjustHeight(ref AhSegment segment, int v1, int v2) =>
            segment.Height = (short)(segment.Height + ((v1 - v2) >> 1));
    }
}
