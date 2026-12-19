// Port of skrifa 0.40 outline/autohint/topo/edges.rs (edge detection, edge properties, blue edges).
namespace HarfBuzz.Raster.Hinting.AutoHint;

internal static class AhEdges
{
    /// <summary>Groups segments into edges (FreeType's <c>af_latin_hints_compute_edges</c> / <c>af_cjk_hints_compute_edges</c>).</summary>
    public static void ComputeEdges(AhAxis axis, ScaledAxisMetrics metrics, bool topToBottomHinting, int yScale, ScriptGroup group)
    {
        axis.EdgeCount = 0;
        int scale = metrics.Scale;
        // CJK always passes 0 for the hinting direction.
        if (axis.Dim == AhAxis.Horizontal || group != ScriptGroup.Default)
        {
            topToBottomHinting = false;
        }
        // Ignore horizontal segments less than 1 pixel in length.
        int segmentLengthThreshold = axis.Dim == AhAxis.Horizontal ? HintMath.Div(64, yScale) : 0;
        // Also ignore segments with a width delta larger than 0.5 pixels.
        int segmentWidthThreshold = HintMath.Div(32, scale);
        // The edge distance threshold is at most 0.25 pixels.
        int initialThreshold = metrics.WidthMetrics.EdgeDistanceThreshold;
        const int EdgeDistanceThresholdMax = 64 / 4;
        int edgeDistanceThreshold;
        if (group == ScriptGroup.Default)
        {
            edgeDistanceThreshold = HintMath.Div(Math.Min(HintMath.Mul(initialThreshold, scale), EdgeDistanceThresholdMax), scale);
        }
        else
        {
            int threshold = HintMath.Mul(initialThreshold, scale);
            edgeDistanceThreshold = threshold > EdgeDistanceThresholdMax ? HintMath.Div(EdgeDistanceThresholdMax, scale) : initialThreshold;
        }
        for (int segmentIx = 0; segmentIx < axis.SegmentCount; segmentIx++)
        {
            AhSegment segment = axis.Segments[segmentIx];
            if (group == ScriptGroup.Default)
            {
                // Ignore segments that are too short, too wide or direction-less.
                if (segment.Height < segmentLengthThreshold || segment.Delta > segmentWidthThreshold || segment.Dir == AhDirection.None)
                {
                    continue;
                }
                // Ignore serif edges smaller than 1.5 pixels.
                if (segment.SerifIx >= 0 && 2 * segment.Height < 3 * segmentLengthThreshold)
                {
                    continue;
                }
            }
            // Look for a corresponding edge for this segment.
            int bestDist = int.MaxValue;
            int bestEdgeIx = -1;
            for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
            {
                AhEdge edge = axis.Edges[edgeIx];
                int dist = Math.Abs(segment.Pos - edge.Fpos);
                if (dist < edgeDistanceThreshold && edge.Dir == segment.Dir && dist < bestDist)
                {
                    if (group == ScriptGroup.Default)
                    {
                        bestEdgeIx = edgeIx;
                        break;
                    }
                    // CJK: check whether all linked segments of the candidate edge can make a single edge.
                    if (segment.LinkIx >= 0)
                    {
                        AhSegment link = axis.Segments[segment.LinkIx];
                        int firstIx = edge.FirstIx;
                        int seg1Ix = firstIx;
                        int dist2 = 0;
                        while (true)
                        {
                            AhSegment seg1 = axis.Segments[seg1Ix];
                            if (seg1.LinkIx >= 0)
                            {
                                AhSegment link1 = axis.Segments[seg1.LinkIx];
                                dist2 = Math.Abs(link.Pos - link1.Pos);
                                if (dist2 >= edgeDistanceThreshold)
                                {
                                    break;
                                }
                            }
                            if (seg1.EdgeNextIx == firstIx)
                            {
                                break;
                            }
                            if (seg1.EdgeNextIx >= 0)
                            {
                                seg1Ix = seg1.EdgeNextIx;
                            }
                            else
                            {
                                break;
                            }
                        }
                        if (dist2 >= edgeDistanceThreshold)
                        {
                            continue;
                        }
                    }
                    bestDist = dist;
                    bestEdgeIx = edgeIx;
                }
            }
            if (bestEdgeIx >= 0)
            {
                axis.AppendSegmentToEdge(segmentIx, bestEdgeIx);
            }
            else
            {
                // No edge found: add a new one for this segment.
                int opos = HintMath.Mul(segment.Pos, scale);
                var edge = new AhEdge
                {
                    Fpos = segment.Pos,
                    Opos = opos,
                    Pos = opos,
                    Dir = segment.Dir,
                    FirstIx = (ushort)segmentIx,
                    LastIx = (ushort)segmentIx,
                    LinkIx = -1,
                    SerifIx = -1,
                };
                axis.InsertEdge(edge, topToBottomHinting);
                axis.Segments[segmentIx].EdgeNextIx = segmentIx;
            }
        }
        if (group == ScriptGroup.Default)
        {
            // Associate single point segments without a direction with an existing edge if possible.
            for (int segmentIx = 0; segmentIx < axis.SegmentCount; segmentIx++)
            {
                AhSegment segment = axis.Segments[segmentIx];
                if (segment.Dir != AhDirection.None)
                {
                    continue;
                }
                for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
                {
                    if (Math.Abs(segment.Pos - axis.Edges[edgeIx].Fpos) < edgeDistanceThreshold)
                    {
                        axis.AppendSegmentToEdge(segmentIx, edgeIx);
                        break;
                    }
                }
            }
        }
        LinkSegmentsToEdges(axis);
        ComputeEdgeProperties(axis);
    }

    /// <summary>Edges are reordered as they are built, so segments get their edge indices in a second pass.</summary>
    private static void LinkSegmentsToEdges(AhAxis axis)
    {
        var segments = axis.Segments;
        for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
        {
            AhEdge edge = axis.Edges[edgeIx];
            int ix = edge.FirstIx;
            int lastIx = edge.LastIx;
            while (true)
            {
                ref AhSegment segment = ref segments[ix];
                segment.EdgeIx = edgeIx;
                if (ix == lastIx)
                {
                    break;
                }
                ix = segment.EdgeNextIx >= 0 ? segment.EdgeNextIx : lastIx;
            }
        }
    }

    /// <summary>Computes edge properties from their segments (FreeType: aflatin.c, after the edge loop).</summary>
    private static void ComputeEdgeProperties(AhAxis axis)
    {
        var edges = axis.Edges;
        var segments = axis.Segments;
        for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
        {
            int roundness = 0;
            int straightness = 0;
            int segmentIx = edges[edgeIx].FirstIx;
            int lastSegmentIx = edges[edgeIx].LastIx;
            while (true)
            {
                // This loop can modify the current edge: reload it.
                AhEdge edge = edges[edgeIx];
                AhSegment segment = segments[segmentIx];
                int nextSegmentIx = segment.EdgeNextIx;
                if ((segment.Flags & AhSegment.Round) != 0)
                {
                    roundness++;
                }
                else
                {
                    straightness++;
                }
                // Check for serifs.
                bool isSerif = false;
                if (segment.SerifIx >= 0)
                {
                    AhSegment serif = segments[segment.SerifIx];
                    isSerif = serif.EdgeIx >= 0 && serif.EdgeIx != edgeIx;
                }
                // Check for links.
                if (isSerif || (segment.LinkIx >= 0 && segments[segment.LinkIx].EdgeIx >= 0))
                {
                    (int edge2Ix, int segment2Ix) = isSerif ? (edge.SerifIx, segment.SerifIx) : (edge.LinkIx, segment.LinkIx);
                    if (edge2Ix >= 0 && segment2Ix >= 0)
                    {
                        AhEdge edge2 = edges[edge2Ix];
                        int edgeDelta = Math.Abs(edge.Fpos - edge2.Fpos);
                        AhSegment segment2 = segments[segment2Ix];
                        int segmentDelta = Math.Abs(segment.Pos - segment2.Pos);
                        if (segmentDelta < edgeDelta)
                        {
                            edge2Ix = segment2.EdgeIx;
                        }
                    }
                    else if (segment2Ix >= 0)
                    {
                        edge2Ix = segments[segment2Ix].EdgeIx;
                    }
                    if (isSerif)
                    {
                        edges[edgeIx].SerifIx = edge2Ix;
                        if (edge2Ix >= 0)
                        {
                            edges[edge2Ix].Flags |= AhEdge.Serif;
                        }
                    }
                    else
                    {
                        edges[edgeIx].LinkIx = edge2Ix;
                    }
                }
                if (segmentIx == lastSegmentIx)
                {
                    break;
                }
                segmentIx = nextSegmentIx >= 0 ? nextSegmentIx : lastSegmentIx;
            }
            ref AhEdge e = ref edges[edgeIx];
            e.Flags = AhEdge.Normal;
            if (roundness > 0 && roundness >= straightness)
            {
                e.Flags |= AhEdge.Round;
            }
            // Drop serifs for linked edges.
            if (e.SerifIx >= 0 && e.LinkIx >= 0)
            {
                e.SerifIx = -1;
            }
        }
    }

    /// <summary>Finds the edges that lie in blue zones (only the vertical axis for latin).</summary>
    public static void ComputeBlueEdges(AhAxis axis, in AhScale scale, ReadOnlySpan<UnscaledBlue> unscaledBlues, ReadOnlySpan<ScaledBlue> blues, ScriptGroup group)
    {
        if (axis.Dim != AhAxis.Vertical && group == ScriptGroup.Default)
        {
            return;
        }
        int axisScale = axis.Dim == AhAxis.Horizontal ? scale.XScale : scale.YScale;
        // Initial threshold: a fraction of the em size, at most 0.5 pixels.
        int initialBestDist = Math.Min(HintMath.Mul(scale.UnitsPerEm / 40, axisScale), 64 / 2);
        int count = Math.Min(unscaledBlues.Length, blues.Length);
        foreach (ref AhEdge edge in axis.EdgeSpan)
        {
            bool hasBest = false;
            ScaledWidth bestBlue = default;
            bool bestIsNeutral = false;
            int bestDist = initialBestDist;
            for (int i = 0; i < count; i++)
            {
                UnscaledBlue unscaledBlue = unscaledBlues[i];
                ScaledBlue blue = blues[i];
                if (!blue.IsActive)
                {
                    continue;
                }
                bool isTop = blue.Zones.IsTopLike();
                bool isNeutral = blue.Zones.IsNeutral();
                bool isMajorDir = edge.Dir == axis.MajorDir;
                // Both directions are handled for neutral blues.
                if ((isTop ^ isMajorDir) || isNeutral)
                {
                    int refPos;
                    ScaledWidth matchingBlue;
                    if (group == ScriptGroup.Default)
                    {
                        (refPos, matchingBlue) = (unscaledBlue.Position, blue.Position);
                    }
                    else if (Math.Abs(edge.Fpos - unscaledBlue.Position) > Math.Abs(edge.Fpos - unscaledBlue.Overshoot))
                    {
                        // CJK takes the blue with the smallest delta from the edge.
                        (refPos, matchingBlue) = (unscaledBlue.Overshoot, blue.Overshoot);
                    }
                    else
                    {
                        (refPos, matchingBlue) = (unscaledBlue.Position, blue.Position);
                    }
                    int dist = HintMath.Mul(Math.Abs(edge.Fpos - refPos), axisScale);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestBlue = matchingBlue;
                        hasBest = true;
                        bestIsNeutral = isNeutral;
                    }
                    if (group == ScriptGroup.Default)
                    {
                        // Now compare to the overshoot position.
                        if ((edge.Flags & AhEdge.Round) != 0 && dist != 0 && !isNeutral)
                        {
                            bool isUnderRef = edge.Fpos < unscaledBlue.Position;
                            if (isTop ^ isUnderRef)
                            {
                                int dist2 = HintMath.Mul(Math.Abs(edge.Fpos - unscaledBlue.Overshoot), axisScale);
                                if (dist2 < bestDist)
                                {
                                    bestDist = dist2;
                                    bestBlue = blue.Overshoot;
                                    hasBest = true;
                                    bestIsNeutral = isNeutral;
                                }
                            }
                        }
                    }
                }
            }
            if (hasBest)
            {
                edge.HasBlueEdge = true;
                edge.BlueEdge = bestBlue;
                if (bestIsNeutral)
                {
                    edge.Flags |= AhEdge.Neutral;
                }
            }
        }
    }
}
