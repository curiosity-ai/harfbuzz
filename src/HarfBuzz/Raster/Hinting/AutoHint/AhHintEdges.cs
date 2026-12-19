// Port of skrifa 0.40 outline/autohint/hint/edges.rs (grid fitting of edges: blue zones, stems, serifs; latin
// and cjk).
namespace HarfBuzz.Raster.Hinting.AutoHint;

internal static class AhHintEdges
{
    /// <summary>The main grid-fitting routine (FreeType's <c>af_latin_hint_edges</c> / <c>af_cjk_hint_edges</c>).</summary>
    public static void HintEdges(AhAxis axis, ScaledAxisMetrics metrics, ScriptGroup group, in AhScale scale, bool topToBottomHinting)
    {
        if (axis.Dim != AhAxis.Vertical)
        {
            topToBottomHinting = false;
        }
        // First align horizontal edges to blue zones if needed.
        int anchorIx = AlignEdgesToBlues(axis, metrics, group, scale);
        // Now align the stem edges.
        int serifCount = AlignStemEdges(axis, metrics, group, scale, topToBottomHinting, ref anchorIx);
        // Special case for lowercase m.
        if (axis.Dim == AhAxis.Horizontal && axis.EdgeCount is 6 or 12)
        {
            HintLowercaseM(axis.EdgeSpan, group);
        }
        // Handle serifs and single segment edges.
        if (serifCount > 0 || anchorIx < 0)
        {
            AlignRemainingEdges(axis, group, topToBottomHinting, serifCount, anchorIx);
        }
    }

    private static int AlignEdgesToBlues(AhAxis axis, ScaledAxisMetrics metrics, ScriptGroup group, in AhScale scale)
    {
        int anchorIx = -1;
        // The default script group only does vertical blues.
        if (group == ScriptGroup.Default && axis.Dim != AhAxis.Vertical)
        {
            return anchorIx;
        }
        var edges = axis.Edges;
        for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
        {
            if ((edges[edgeIx].Flags & AhEdge.Done) != 0)
            {
                continue;
            }
            int edge2Ix = edges[edgeIx].LinkIx;
            // With two neutral zones, skip one of them.
            if (edges[edgeIx].HasBlueEdge && edge2Ix >= 0 && edges[edge2Ix].HasBlueEdge)
            {
                int skipIx = (edges[edge2Ix].Flags & AhEdge.Neutral) != 0 ? edge2Ix
                    : (edges[edgeIx].Flags & AhEdge.Neutral) != 0 ? edgeIx
                    : -1;
                if (skipIx >= 0)
                {
                    edges[skipIx].HasBlueEdge = false;
                    edges[skipIx].BlueEdge = default;
                    edges[skipIx].Flags &= unchecked((byte)~AhEdge.Neutral);
                }
            }
            // Flip edges if the other is aligned to a blue zone.
            ScaledWidth blue;
            int edge1Ix;
            int otherIx;
            if (edges[edgeIx].HasBlueEdge)
            {
                (blue, edge1Ix, otherIx) = (edges[edgeIx].BlueEdge, edgeIx, edge2Ix);
            }
            else if (edge2Ix >= 0 && edges[edge2Ix].HasBlueEdge)
            {
                (blue, edge1Ix, otherIx) = (edges[edge2Ix].BlueEdge, edge2Ix, edgeIx);
            }
            else
            {
                continue;
            }
            edges[edge1Ix].Pos = blue.Fitted;
            edges[edge1Ix].Flags |= AhEdge.Done;
            if (otherIx >= 0 && !edges[otherIx].HasBlueEdge)
            {
                edges[otherIx].Flags |= AhEdge.Done;
                AlignLinkedEdge(axis, metrics, group, scale, edge1Ix, otherIx);
            }
            if (anchorIx < 0)
            {
                anchorIx = edgeIx;
            }
        }
        return anchorIx;
    }

    /// <summary>Aligns stem edges, keeping the relative order of the stems; returns the serif count.</summary>
    private static int AlignStemEdges(AhAxis axis, ScaledAxisMetrics metrics, ScriptGroup group, in AhScale scale, bool topToBottomHinting, ref int anchorIx)
    {
        int serifCount = 0;
        bool hasLastStemPos = false;
        int lastStemPos = 0;
        int delta = 0;
        var edges = axis.Edges;
        for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
        {
            AhEdge edge = edges[edgeIx];
            if ((edge.Flags & AhEdge.Done) != 0)
            {
                continue;
            }
            // Skip all non-stem edges.
            int edge2Ix = edge.LinkIx;
            if (edge2Ix < 0)
            {
                serifCount++;
                continue;
            }
            // CJK skips stems that are too close; they are dealt with later.
            if (group != ScriptGroup.Default && hasLastStemPos)
            {
                if (edge.Pos < lastStemPos + 64 || edges[edge2Ix].Pos < lastStemPos + 64)
                {
                    serifCount++;
                    continue;
                }
            }
            if (edges[edge2Ix].HasBlueEdge)
            {
                edges[edge2Ix].Flags |= AhEdge.Done;
                AlignLinkedEdge(axis, metrics, group, scale, edge2Ix, edgeIx);
                continue;
            }
            if (group == ScriptGroup.Default)
            {
                // The branches are reversed from FreeType's code.
                if (anchorIx >= 0)
                {
                    AhEdge anchor = edges[anchorIx];
                    AhEdge edge2 = edges[edge2Ix];
                    int originalPos = anchor.Pos + (edge.Opos - anchor.Opos);
                    int originalLen = edge2.Opos - edge.Opos;
                    int originalCenter = originalPos + (originalLen >> 1);
                    int curLen = StemWidth(metrics, group, scale, originalLen, 0, edge.Flags, edge2.Flags);
                    if ((edge2.Flags & AhEdge.Done) != 0)
                    {
                        edges[edgeIx].Pos = edge2.Pos - curLen;
                    }
                    else if (curLen < 96)
                    {
                        int curPos1 = AhMath.PixRound(originalCenter);
                        (int uOff, int dOff) = curLen <= 64 ? (32, 32) : (38, 26);
                        int delta1 = Math.Abs(originalCenter - (curPos1 - uOff));
                        int delta2 = Math.Abs(originalCenter - (curPos1 + dOff));
                        curPos1 = delta1 < delta2 ? curPos1 - uOff : curPos1 + dOff;
                        edges[edgeIx].Pos = curPos1 - curLen / 2;
                        edges[edge2Ix].Pos = curPos1 + curLen / 2;
                    }
                    else
                    {
                        int curPos1 = AhMath.PixRound(originalPos);
                        int delta1 = Math.Abs(curPos1 + (curLen >> 1) - originalCenter);
                        int curPos2 = AhMath.PixRound(originalPos + originalLen) - curLen;
                        int delta2 = Math.Abs(curPos2 + (curLen >> 1) - originalCenter);
                        int newPos = delta1 < delta2 ? curPos1 : curPos2;
                        edges[edgeIx].Pos = newPos;
                        edges[edge2Ix].Pos = newPos + curLen;
                    }
                    edges[edgeIx].Flags |= AhEdge.Done;
                    edges[edge2Ix].Flags |= AhEdge.Done;
                    if (edgeIx > 0)
                    {
                        AdjustLink(axis.EdgeSpan, edgeIx, LinkDir.Prev, topToBottomHinting);
                    }
                }
                else
                {
                    // No stem has been aligned yet.
                    AhEdge edge2 = edges[edge2Ix];
                    int originalLen = edge2.Opos - edge.Opos;
                    int curLen = StemWidth(metrics, group, scale, originalLen, 0, edge.Flags, edge2.Flags);
                    // Some "voodoo" to specially round edges for small stem widths.
                    (int uOff, int dOff) = curLen <= 64 ? (32, 32) : (38, 26);
                    if (curLen < 96)
                    {
                        int originalCenter = edge.Opos + (originalLen >> 1);
                        int curPos1 = AhMath.PixRound(originalCenter);
                        int error1 = Math.Abs(originalCenter - (curPos1 - uOff));
                        int error2 = Math.Abs(originalCenter - (curPos1 + dOff));
                        if (error1 < error2)
                        {
                            curPos1 -= uOff;
                        }
                        else
                        {
                            curPos1 += dOff;
                        }
                        int edgePos = curPos1 - curLen / 2;
                        edges[edgeIx].Pos = edgePos;
                        edges[edge2Ix].Pos = edgePos + curLen;
                    }
                    else
                    {
                        edges[edgeIx].Pos = AhMath.PixRound(edge.Opos);
                    }
                    edges[edgeIx].Flags |= AhEdge.Done;
                    AlignLinkedEdge(axis, metrics, group, scale, edgeIx, edge2Ix);
                    anchorIx = edgeIx;
                }
            }
            else
            {
                // More CJK divergence.
                if (edge2Ix < edgeIx)
                {
                    hasLastStemPos = true;
                    lastStemPos = edge.Pos;
                    edges[edgeIx].Flags |= AhEdge.Done;
                    AlignLinkedEdge(axis, metrics, group, scale, edge2Ix, edgeIx);
                    continue;
                }
                if (axis.Dim != AhAxis.Vertical && anchorIx < 0)
                {
                    delta = HintNormalStemCjk(axis, metrics, group, scale, edgeIx, edge2Ix, delta);
                }
                else
                {
                    HintNormalStemCjk(axis, metrics, group, scale, edgeIx, edge2Ix, delta);
                }
                anchorIx = edgeIx;
                edges[edgeIx].Flags |= AhEdge.Done;
                edges[edge2Ix].Flags |= AhEdge.Done;
                hasLastStemPos = true;
                lastStemPos = edges[edge2Ix].Pos;
            }
        }
        return serifCount;
    }

    /// <summary>Keeps lowercase m symmetric.</summary>
    private static void HintLowercaseM(Span<AhEdge> edges, ScriptGroup group)
    {
        (int edge1Ix, int edge2Ix, int edge3Ix) = edges.Length == 6 ? (0, 2, 4) : (1, 5, 9);
        AhEdge edge1 = edges[edge1Ix];
        AhEdge edge2 = edges[edge2Ix];
        AhEdge edge3 = edges[edge3Ix];
        int dist1 = edge2.Opos - edge1.Opos;
        int dist2 = edge3.Opos - edge2.Opos;
        int span = Math.Abs(dist1 - dist2);
        if (group != ScriptGroup.Default)
        {
            // CJK has additional conditions.
            if (edge1.LinkIx != edge1Ix + 1 || edge2.LinkIx != edge2Ix + 1 || edge3.LinkIx != edge3Ix + 1)
            {
                return;
            }
        }
        if (span < 8)
        {
            int delta = edge3.Pos - (2 * edge2.Pos - edge1.Pos);
            int linkIx = edge3.LinkIx;
            ref AhEdge e3 = ref edges[edge3Ix];
            e3.Pos -= delta;
            e3.Flags |= AhEdge.Done;
            if (linkIx >= 0)
            {
                ref AhEdge link = ref edges[linkIx];
                link.Pos -= delta;
                link.Flags |= AhEdge.Done;
            }
            // Move serifs along with the stem.
            if (edges.Length == 12)
            {
                ref AhEdge serif1 = ref edges[8];
                serif1.Pos -= delta;
                ref AhEdge serif2 = ref edges[11];
                serif2.Pos -= delta;
            }
        }
    }

    /// <summary>Aligns serif and single segment edges.</summary>
    private static void AlignRemainingEdges(AhAxis axis, ScriptGroup group, bool topToBottomHinting, int serifCount, int anchorIx)
    {
        var edges = axis.Edges;
        if (group == ScriptGroup.Default)
        {
            for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
            {
                AhEdge edge = edges[edgeIx];
                if ((edge.Flags & AhEdge.Done) != 0)
                {
                    continue;
                }
                int delta = 1000;
                if (edge.SerifIx >= 0)
                {
                    delta = Math.Abs(edges[edge.SerifIx].Opos - edge.Opos);
                }
                if (delta < 64 + 16)
                {
                    AlignSerifEdge(axis, edge.SerifIx, edgeIx);
                }
                else if (anchorIx >= 0)
                {
                    FindBoundingCompletedEdges(axis.EdgeSpan, edgeIx, out int beforeIx, out int afterIx);
                    if (beforeIx >= 0 && afterIx >= 0)
                    {
                        AhEdge before = edges[beforeIx];
                        AhEdge after = edges[afterIx];
                        edges[edgeIx].Pos = after.Opos == before.Opos
                            ? before.Pos
                            : before.Pos + HintMath.MulDiv(edge.Opos - before.Opos, after.Pos - before.Pos, after.Opos - before.Opos);
                    }
                    else
                    {
                        AhEdge anchor = edges[anchorIx];
                        edges[edgeIx].Pos = anchor.Pos + ((edge.Opos - anchor.Opos + 16) & ~31);
                    }
                }
                else
                {
                    anchorIx = edgeIx;
                    edges[edgeIx].Pos = AhMath.PixRound(edge.Opos);
                }
                edges[edgeIx].Flags |= AhEdge.Done;
                AdjustLink(axis.EdgeSpan, edgeIx, LinkDir.Prev, topToBottomHinting);
                AdjustLink(axis.EdgeSpan, edgeIx, LinkDir.Next, topToBottomHinting);
            }
        }
        else
        {
            for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
            {
                if ((edges[edgeIx].Flags & AhEdge.Done) != 0)
                {
                    continue;
                }
                int serifIx = edges[edgeIx].SerifIx;
                if (serifIx >= 0)
                {
                    edges[edgeIx].Flags |= AhEdge.Done;
                    AlignSerifEdge(axis, serifIx, edgeIx);
                    serifCount = Math.Max(serifCount - 1, 0);
                }
            }
            if (serifCount == 0)
            {
                return;
            }
            for (int edgeIx = 0; edgeIx < axis.EdgeCount; edgeIx++)
            {
                AhEdge edge = edges[edgeIx];
                if ((edge.Flags & AhEdge.Done) != 0)
                {
                    continue;
                }
                FindBoundingCompletedEdges(axis.EdgeSpan, edgeIx, out int beforeIx, out int afterIx);
                if (beforeIx >= 0 && afterIx < 0)
                {
                    AlignSerifEdge(axis, beforeIx, edgeIx);
                }
                else if (beforeIx < 0 && afterIx >= 0)
                {
                    AlignSerifEdge(axis, afterIx, edgeIx);
                }
                else if (beforeIx >= 0 && afterIx >= 0)
                {
                    AhEdge before = edges[beforeIx];
                    AhEdge after = edges[afterIx];
                    edges[edgeIx].Pos = after.Fpos == before.Fpos
                        ? before.Pos
                        : before.Pos + HintMath.MulDiv(edge.Fpos - before.Fpos, after.Pos - before.Pos, after.Fpos - before.Fpos);
                }
            }
        }
    }

    private enum LinkDir : byte
    {
        Prev,
        Next,
    }

    /// <summary>Adjusts links based on the hinting direction.</summary>
    private static void AdjustLink(Span<AhEdge> edges, int edgeIx, LinkDir linkDir, bool topToBottomHinting)
    {
        AhEdge edge = edges[edgeIx];
        AhEdge edge2, prevEdge;
        if (linkDir == LinkDir.Next)
        {
            if (edgeIx + 1 >= edges.Length)
            {
                return;
            }
            edge2 = edges[edgeIx + 1];
            // Don't adjust the next edge if it's not done yet.
            if ((edge2.Flags & AhEdge.Done) == 0)
            {
                return;
            }
            if (edgeIx == 0)
            {
                return;
            }
            prevEdge = edges[edgeIx - 1];
        }
        else
        {
            if (edgeIx == 0)
            {
                return;
            }
            edge2 = edges[edgeIx - 1];
            prevEdge = edge2;
        }
        int pos1 = edge.Pos;
        int pos2 = edge2.Pos;
        bool orderCheck = (linkDir, topToBottomHinting) switch
        {
            (LinkDir.Prev, true) or (LinkDir.Next, false) => pos1 > pos2,
            (LinkDir.Prev, false) or (LinkDir.Next, true) => pos1 < pos2,
        };
        if (!orderCheck)
        {
            return;
        }
        if ((uint)edge.LinkIx >= (uint)edges.Length)
        {
            return;
        }
        AhEdge link = edges[edge.LinkIx];
        if (Math.Abs(link.Pos - prevEdge.Pos) > 16)
        {
            ref AhEdge target = ref edges[edgeIx];
            target.Pos = edge2.Pos;
        }
    }

    /// <summary>The indices of the completed edges before and after <paramref name="ix"/>, or -1.</summary>
    private static void FindBoundingCompletedEdges(ReadOnlySpan<AhEdge> edges, int ix, out int beforeIx, out int afterIx)
    {
        beforeIx = -1;
        for (int i = Math.Min(ix, edges.Length) - 1; i >= 0; i--)
        {
            if ((edges[i].Flags & AhEdge.Done) != 0)
            {
                beforeIx = i;
                break;
            }
        }
        afterIx = -1;
        for (int i = ix + 1; i < edges.Length; i++)
        {
            if ((edges[i].Flags & AhEdge.Done) != 0)
            {
                afterIx = i;
                break;
            }
        }
    }

    /// <summary>Snaps a scaled width to one of the standard widths.</summary>
    private static int SnapWidth(ReadOnlySpan<ScaledWidth> widths, int width)
    {
        int bestDist = 64 + 32 + 2;
        int refWidth = width;
        foreach (var candidate in widths)
        {
            int dist = Math.Abs(width - candidate.Scaled);
            if (dist < bestDist)
            {
                bestDist = dist;
                refWidth = candidate.Scaled;
            }
        }
        int scaled = AhMath.PixRound(refWidth);
        if (width >= refWidth)
        {
            return width < scaled + 48 ? refWidth : width;
        }
        return width > scaled - 48 ? refWidth : width;
    }

    /// <summary>The snapped width of a stem (FreeType's <c>af_latin_compute_stem_width</c> / <c>af_cjk_compute_stem_width</c>).</summary>
    private static int StemWidth(ScaledAxisMetrics metrics, ScriptGroup group, in AhScale scale, int width, int baseDelta, byte baseFlags, byte stemFlags)
    {
        if ((scale.Flags & AhScale.StemAdjust) == 0 || (group == ScriptGroup.Default && metrics.WidthMetrics.IsExtraLight))
        {
            return width;
        }
        bool isVertical = metrics.Dim == AhAxis.Vertical;
        int sign = width < 0 ? -1 : 1;
        int dist = Math.Abs(width);
        if ((isVertical && (scale.Flags & AhScale.VerticalSnap) == 0) || (!isVertical && (scale.Flags & AhScale.HorizontalSnap) == 0))
        {
            // Smooth hinting.
            if (group == ScriptGroup.Default)
            {
                if ((stemFlags & AhEdge.Serif) != 0 && isVertical && dist < 3 * 64)
                {
                    // Don't touch the widths of serifs.
                    return dist * sign;
                }
                else if ((baseFlags & AhEdge.Round) != 0)
                {
                    if (dist < 80)
                    {
                        dist = 64;
                    }
                }
                else if (dist < 56)
                {
                    dist = 56;
                }
            }
            if (metrics.WidthCount > 0)
            {
                // Compare to the standard width.
                int minWidth = metrics.Widths[0].Scaled;
                int delta = Math.Abs(dist - minWidth);
                if (delta < 40)
                {
                    dist = Math.Max(minWidth, 48);
                    return dist * sign;
                }
                if (group == ScriptGroup.Default)
                {
                    if (dist < 3 * 64)
                    {
                        int d = dist & 63;
                        dist &= -64;
                        if (d < 10)
                        {
                            dist += d;
                        }
                        else if (d < 32)
                        {
                            dist += 10;
                        }
                        else if (d < 54)
                        {
                            dist += 54;
                        }
                        else
                        {
                            dist += d;
                        }
                    }
                    else
                    {
                        int newBaseDelta = 0;
                        if ((width > 0 && baseDelta > 0) || (width < 0 && baseDelta < 0))
                        {
                            if (scale.Size < 10f)
                            {
                                newBaseDelta = baseDelta;
                            }
                            else if (scale.Size < 30f)
                            {
                                newBaseDelta = baseDelta * (int)(30f - scale.Size) / 20;
                            }
                        }
                        dist = (dist - Math.Abs(newBaseDelta) + 32) & ~63;
                    }
                }
            }
            if (group != ScriptGroup.Default)
            {
                // Divergent CJK behavior.
                if (dist < 54)
                {
                    dist += (54 - dist) / 2;
                }
                else if (dist < 3 * 64)
                {
                    int d = dist & 63;
                    dist &= -64;
                    if (d < 10)
                    {
                        dist += d;
                    }
                    else if (d < 22)
                    {
                        dist += 10;
                    }
                    else if (d < 42)
                    {
                        dist += d;
                    }
                    else if (d < 54)
                    {
                        dist += 54;
                    }
                    else
                    {
                        dist += d;
                    }
                }
            }
        }
        else
        {
            // Strong hinting: snap to integer pixels.
            int originalDist = dist;
            dist = SnapWidth(metrics.WidthSpan, dist);
            if (isVertical)
            {
                // Always round to integers in the vertical case.
                dist = dist >= 64 ? (dist + 16) & ~63 : 64;
            }
            else if ((scale.Flags & AhScale.Mono) != 0)
            {
                // Mono horizontal hinting: snap to integers with a different threshold.
                dist = dist < 64 ? 64 : (dist + 32) & ~63;
            }
            else
            {
                // Smooth horizontal hinting: strengthen small stems, round stems between 1 and 2 pixels.
                if (dist < 48)
                {
                    dist = (dist + 64) >> 1;
                }
                else if (dist < 128)
                {
                    // Only round to an integer if the distortion is less than 1/4 pixel.
                    dist = (dist + 22) & ~63;
                    if (group == ScriptGroup.Default)
                    {
                        int delta = Math.Abs(dist - originalDist);
                        if (delta >= 16)
                        {
                            dist = originalDist;
                            if (dist < 48)
                            {
                                dist = (dist + 64) >> 1;
                            }
                        }
                    }
                }
                else
                {
                    // Round otherwise, to prevent color fringes in LCD mode.
                    dist = (dist + 32) & ~63;
                }
            }
        }
        return dist * sign;
    }

    /// <summary>Aligns one stem edge relative to the previous stem edge.</summary>
    private static void AlignLinkedEdge(AhAxis axis, ScaledAxisMetrics metrics, ScriptGroup group, in AhScale scale, int baseEdgeIx, int stemEdgeIx)
    {
        var edges = axis.Edges;
        AhEdge baseEdge = edges[baseEdgeIx];
        AhEdge stemEdge = edges[stemEdgeIx];
        int width = stemEdge.Opos - baseEdge.Opos;
        int baseDelta = baseEdge.Pos - baseEdge.Opos;
        int fittedWidth = StemWidth(metrics, group, scale, width, baseDelta, baseEdge.Flags, stemEdge.Flags);
        edges[stemEdgeIx].Pos = baseEdge.Pos + fittedWidth;
    }

    /// <summary>Shifts a serif edge by the adjustment made to its base edge.</summary>
    private static void AlignSerifEdge(AhAxis axis, int baseEdgeIx, int serifEdgeIx)
    {
        var edges = axis.Edges;
        edges[serifEdgeIx].Pos = edges[baseEdgeIx].Pos + (edges[serifEdgeIx].Opos - edges[baseEdgeIx].Opos);
    }

    /// <summary>Adjusts both edges of a stem and returns the delta (FreeType's <c>af_cjk_hint_normal_stem</c>).</summary>
    private static int HintNormalStemCjk(AhAxis axis, ScaledAxisMetrics metrics, ScriptGroup group, in AhScale scale, int edgeIx, int edge2Ix, int anchor)
    {
        const int MaxHorizontalGap = 9;
        const int MaxVerticalGap = 15;
        const int MaxDeltaAbs = 14;
        var edges = axis.Edges;
        AhEdge edge = edges[edgeIx];
        AhEdge edge2 = edges[edge2Ix];
        bool doStemAdjust = (scale.Flags & AhScale.StemAdjust) != 0;
        int thresholdDelta = 0;
        if (!doStemAdjust)
        {
            int d = axis.Dim == AhAxis.Vertical ? MaxHorizontalGap : MaxVerticalGap;
            thresholdDelta = (edge.Flags & AhEdge.Round) != 0 && (edge2.Flags & AhEdge.Round) != 0 ? d : d / 3;
        }
        int threshold = 64 - thresholdDelta;
        int originalLen = edge2.Opos - edge.Opos;
        int curLen = StemWidth(metrics, group, scale, originalLen, 0, edge.Flags, edge2.Flags);
        int originalCenter = (edge.Opos + edge2.Opos) / 2 + anchor;
        int curPos1 = originalCenter - curLen / 2;
        int curPos2 = curPos1 + curLen;
        int dOff1 = curPos1 - AhMath.PixFloor(curPos1);
        int dOff2 = curPos2 - AhMath.PixFloor(curPos2);
        int delta = 0;
        if (dOff1 == 0 || dOff2 == 0)
        {
            return Finish(delta);
        }
        int uOff1 = 64 - dOff1;
        int uOff2 = 64 - dOff2;
        if (curLen <= threshold)
        {
            if (dOff2 < curLen)
            {
                delta = uOff1 <= dOff2 ? uOff1 : -dOff2;
            }
            return Finish(delta);
        }
        if (threshold < 64 && (dOff1 >= threshold || uOff1 >= threshold || dOff2 >= threshold || uOff2 >= threshold))
        {
            return Finish(delta);
        }
        int offset = curLen & 63;
        if (offset < 32)
        {
            if (uOff1 <= offset || dOff2 <= offset)
            {
                return Finish(delta);
            }
        }
        else
        {
            offset = 64 - threshold;
        }
        dOff1 = threshold - uOff1;
        uOff1 -= offset;
        uOff2 = threshold - dOff2;
        dOff2 -= offset;
        if (dOff1 <= uOff1)
        {
            uOff1 = -dOff1;
        }
        if (dOff2 <= uOff2)
        {
            uOff2 = -dOff2;
        }
        delta = Math.Abs(uOff1) <= Math.Abs(uOff2) ? uOff1 : uOff2;
        return Finish(delta);

        int Finish(int d)
        {
            if (!doStemAdjust)
            {
                d = Math.Clamp(d, -MaxDeltaAbs, MaxDeltaAbs);
            }
            int adjustment = curPos1 + d;
            if (edge.Opos < edge2.Opos)
            {
                edges[edgeIx].Pos = adjustment;
                edges[edge2Ix].Pos = adjustment + curLen;
            }
            else
            {
                edges[edge2Ix].Pos = adjustment;
                edges[edgeIx].Pos = adjustment + curLen;
            }
            return d;
        }
    }
}
