// Port of skrifa 0.40 outline/autohint/metrics/widths.rs, metrics/blues.rs (compute_unscaled_blues) and
// metrics/scale.rs: the per-style metrics (standard widths, blue zones) computed from the style's
// characters, and their scaling.
using HarfBuzz.Raster.Hinting.TrueType;

namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>The font data the metrics computations read, and their scratch buffers (owned by one hinter).</summary>
internal sealed class AhFont(TtOutlines outlines, AhCharmap charmap, short[] coords, AhShaper? shaper = null)
{
    /// <summary>The best-effort shaper (<see cref="AutohintShaping.BestEffort"/>), or null for the nominal mode.</summary>
    public readonly AhShaper? Shaper = shaper;

    private readonly int[]?[] _featureLookups = new int[AhTables.StyleClasses.Length][];
    private readonly bool[] _featureLookupsDone = new bool[AhTables.StyleClasses.Length];

    public readonly TtOutlines Outlines = outlines;
    public readonly AhCharmap Charmap = charmap;

    /// <summary>The instance's normalized coordinates (empty at the default location): outlines and metrics are varied.</summary>
    public readonly short[] Coords = coords;

    /// <summary>
    /// <c>ClusterShaper::shape</c>: the nominal glyph of each character (0 when unmapped). The nominal mode rejects
    /// clusters of several characters; in best-effort mode a style with a feature applies the feature's single
    /// substitutions and rejects a cluster they do not change.
    /// </summary>
    public void ShapeCluster(StyleClass style, int[] cluster, List<uint> output)
    {
        output.Clear();
        foreach (int ch in cluster)
        {
            output.Add(Charmap.Map((uint)ch));
        }
        if (Shaper is null)
        {
            if (output.Count > 1)
            {
                output.Clear();
            }
            return;
        }
        int[]? lookups = FeatureLookups(style);
        if (lookups is null)
        {
            return;
        }
        bool didSubst = false;
        foreach (int lookup in lookups)
        {
            for (int i = 0; i < output.Count; i++)
            {
                uint glyph = output[i];
                if (Shaper.ApplySingle(lookup, ref glyph))
                {
                    output[i] = glyph;
                    didSubst = true;
                }
            }
        }
        if (!didSubst)
        {
            output.Clear();
        }
    }

    private int[]? FeatureLookups(StyleClass style)
    {
        if (!_featureLookupsDone[style.Index])
        {
            _featureLookups[style.Index] = Shaper!.FeatureLookups(style);
            _featureLookupsDone[style.Index] = true;
        }
        return _featureLookups[style.Index];
    }

    /// <summary><c>OutlineGlyphCollection::get</c> for glyf.</summary>
    public bool HasGlyph(uint glyph) => glyph < Outlines.GlyphCount && Outlines.TryGetGlyphData((int)glyph, out _);
}

internal sealed class AhScratch
{
    public readonly TtGlyphLoader Loader = new();
    public readonly AhOutline Outline = new();
    public readonly AhAxis Axis = new();
    public readonly int[] Values1 = new int[BlueStringMaxLen];
    public readonly int[] Values2 = new int[BlueStringMaxLen];
    public readonly int[] SortedIndices = new int[UnscaledAxisMetrics.MaxBlues];

    /// <summary>The glyphs of a shaped cluster.</summary>
    public readonly List<uint> Shaped = [];

    // FreeType's AF_BLUE_STRING_MAX_LEN.
    public const int BlueStringMaxLen = 51;
}

internal static class AhStyleMetrics
{
    /// <summary>Computes the unscaled metrics of a style (FreeType's <c>af_latin_metrics_init</c>).</summary>
    public static UnscaledStyleMetrics ComputeUnscaled(AhFont font, StyleClass style, AhScratch scratch)
    {
        var metrics = new UnscaledStyleMetrics { ClassIndex = style.Index };
        // No metrics without a Unicode cmap.
        if (font.Charmap.IsSymbol)
        {
            return metrics;
        }
        ComputeWidths(font, style, scratch, metrics);
        ComputeUnscaledBlues(font, style, scratch, metrics);
        bool hasDigitAdvance = false;
        int digitAdvance = 0;
        bool digitsHaveSameWidth = true;
        for (int ch = '0'; ch <= '9'; ch++)
        {
            uint gid = font.Charmap.Map((uint)ch);
            if (gid == 0 || gid >= font.Outlines.GlyphCount)
            {
                continue;
            }
            int advance = font.Outlines.AdvanceWidth((int)gid);
            if (hasDigitAdvance && digitAdvance != advance)
            {
                digitsHaveSameWidth = false;
                break;
            }
            hasDigitAdvance = true;
            digitAdvance = advance;
        }
        metrics.DigitsHaveSameWidth = digitsHaveSameWidth;
        return metrics;
    }

    /// <summary>The standard widths of both axes from the style's standard characters (widths.rs).</summary>
    private static void ComputeWidths(AhFont font, StyleClass style, AhScratch scratch, UnscaledStyleMetrics metrics)
    {
        int unitsPerEm = font.Outlines.UnitsPerEm;
        var outline = scratch.Outline;
        var axis = scratch.Axis;
        uint glyph = 0;
        bool found = false;
        var shaped = scratch.Shaped;
        foreach (var cluster in style.Script.StdChars)
        {
            // The first cluster that maps to exactly one existing glyph.
            font.ShapeCluster(style, cluster, shaped);
            if (shaped.Count == 1 && shaped[0] is var gid && gid != 0 && font.HasGlyph(gid))
            {
                glyph = gid;
                found = true;
                break;
            }
        }
        if (found && outline.Fill(scratch.Loader, font.Outlines, font.Coords, (int)glyph) && outline.PointCount > 0)
        {
            for (int dim = 0; dim < 2; dim++)
            {
                var axisMetrics = metrics.Axes[dim];
                var widths = axisMetrics.Widths;
                int count = 0;
                axis.Reset(dim, outline.Orientation);
                AhSegments.ComputeSegments(outline, axis, ScriptGroup.Default);
                AhSegments.LinkSegments(outline, axis, 0, ScriptGroup.Default, null);
                var segments = axis.SegmentSpan;
                for (int segmentIx = 0; segmentIx < segments.Length; segmentIx++)
                {
                    int linkIx = segments[segmentIx].LinkIx;
                    if (linkIx < 0)
                    {
                        continue;
                    }
                    AhSegment link = segments[linkIx];
                    if (linkIx > segmentIx && link.LinkIx == segmentIx)
                    {
                        int dist = Math.Abs(segments[segmentIx].Pos - link.Pos);
                        if (count < UnscaledAxisMetrics.MaxWidths)
                        {
                            widths[count++] = dist;
                        }
                        else
                        {
                            break;
                        }
                    }
                }
                if (count == 0)
                {
                    widths[count++] = 0;
                }
                axisMetrics.WidthCount = AhMath.SortAndQuantizeWidths(widths.AsSpan(0, count), unitsPerEm / 100);
            }
        }
        foreach (var axisMetrics in metrics.Axes)
        {
            int stdw = axisMetrics.WidthCount > 0 ? axisMetrics.Widths[0] : AhMath.DerivedConstant(unitsPerEm, 50);
            axisMetrics.WidthMetrics = new WidthMetrics { EdgeDistanceThreshold = stdw / 5, StandardWidth = stdw, IsExtraLight = false };
        }
    }

    private static void ComputeUnscaledBlues(AhFont font, StyleClass style, AhScratch scratch, UnscaledStyleMetrics metrics)
    {
        switch (style.Script.Group)
        {
            case ScriptGroup.Default:
                // The default group has no horizontal blues.
                ComputeDefaultBlues(font, style, scratch, metrics.Axes[AhAxis.Vertical]);
                break;
            case ScriptGroup.Cjk:
                ComputeCjkBlues(font, style, scratch, metrics.Axes);
                break;
            case ScriptGroup.Indic:
                // The indic group doesn't use blue values (yet).
                break;
        }
    }

    private struct TopBluePredicate : IPointPredicate
    {
        public bool HasBest;
        public int BestY, Ascender, Descender;

        public bool Test(in AhPoint point)
        {
            if (!HasBest || point.Fy > BestY)
            {
                HasBest = true;
                BestY = point.Fy;
                Ascender = Math.Max(Ascender, point.Fy);
                return true;
            }
            Descender = Math.Min(Descender, point.Fy);
            return false;
        }
    }

    private struct BottomBluePredicate : IPointPredicate
    {
        public bool HasBest;
        public int BestY, Ascender, Descender;

        public bool Test(in AhPoint point)
        {
            if (!HasBest || point.Fy < BestY)
            {
                HasBest = true;
                BestY = point.Fy;
                Descender = Math.Min(Descender, point.Fy);
                return true;
            }
            Ascender = Math.Max(Ascender, point.Fy);
            return false;
        }
    }

    /// <summary>Blue zones of the default (latin) writing system (FreeType's <c>af_latin_metrics_init_blues</c>).</summary>
    private static void ComputeDefaultBlues(AhFont font, StyleClass style, AhScratch scratch, UnscaledAxisMetrics axis)
    {
        var blues = axis.Blues;
        int blueCount = 0;
        var outline = scratch.Outline;
        var flats = scratch.Values1;
        var rounds = scratch.Values2;
        int unitsPerEm = font.Outlines.UnitsPerEm;
        int flatThreshold = unitsPerEm / 14;
        foreach (var blueString in style.Script.Blues)
        {
            BlueZones blueZones = blueString.Zones;
            int ascender = int.MinValue;
            int descender = int.MaxValue;
            int nFlats = 0, nRounds = 0;
            foreach (var cluster in blueString.Clusters)
            {
                int bestYExtremum = blueZones.IsTop() ? int.MinValue : int.MaxValue;
                bool bestIsRound = false;
                font.ShapeCluster(style, cluster, scratch.Shaped);
                foreach (uint gid in scratch.Shaped)
                {
                    if (gid == 0 || !font.HasGlyph(gid))
                    {
                        continue;
                    }
                    const int yOffset = 0;
                    if (!outline.LoadUnscaled(scratch.Loader, font.Outlines, font.Coords, (int)gid))
                    {
                        goto NextGlyph;
                    }
                    // Reject glyphs that can't produce any rendering.
                    if (outline.PointCount <= 2)
                    {
                        goto NextGlyph;
                    }
                    int contourFirst, contourLength, bestPointIx, bestY;
                    if (blueZones.IsTopLike())
                    {
                        var f = new TopBluePredicate { Ascender = ascender, Descender = descender };
                        bool hit = outline.FindLastContour(ref f, out contourFirst, out contourLength, out bestPointIx);
                        (ascender, descender) = (f.Ascender, f.Descender);
                        if (!hit)
                        {
                            goto NextGlyph;
                        }
                        bestY = f.BestY;
                    }
                    else
                    {
                        var f = new BottomBluePredicate { Ascender = ascender, Descender = descender };
                        bool hit = outline.FindLastContour(ref f, out contourFirst, out contourLength, out bestPointIx);
                        (ascender, descender) = (f.Ascender, f.Descender);
                        if (!hit)
                        {
                            goto NextGlyph;
                        }
                        bestY = f.BestY;
                    }
                    var contour = outline.PointSpan.Slice(contourFirst, contourLength);
                    int bestX = contour[bestPointIx].Fx;
                    // Does the point belong to a straight or a round segment? Examine the previous and next points.
                    int onPointFirst = contour[bestPointIx].IsOnCurve ? bestPointIx : -1;
                    int onPointLast = onPointFirst;
                    int segmentFirst = bestPointIx;
                    int segmentLast = bestPointIx;
                    int len = contour.Length;
                    // Look for the previous and next points that are not on the same Y coordinate, then threshold
                    // the "closeness".
                    for (int k = len - 1; k >= 0; k--)
                    {
                        int ix = (k + bestPointIx) % len;
                        ref readonly AhPoint prev = ref contour[ix];
                        int dist = Math.Abs(prev.Fy - bestY);
                        // Allow a small distance or angle (20 == roughly 2.9 degrees).
                        if (dist > 5 && Math.Abs(prev.Fx - bestX) <= 20 * dist)
                        {
                            break;
                        }
                        segmentFirst = ix;
                        if (prev.IsOnCurve)
                        {
                            onPointFirst = ix;
                            if (onPointLast < 0)
                            {
                                onPointLast = ix;
                            }
                        }
                    }
                    int nextIx = 0;
                    for (int k = 0; k < len; k++)
                    {
                        int ix = (k + bestPointIx + 1) % len;
                        ref readonly AhPoint next = ref contour[ix];
                        // Saved for the "long" blue computation below.
                        nextIx = ix;
                        int dist = Math.Abs(next.Fy - bestY);
                        if (dist > 5 && Math.Abs(next.Fx - bestX) <= 20 * dist)
                        {
                            break;
                        }
                        segmentLast = ix;
                        if (next.IsOnCurve)
                        {
                            onPointLast = ix;
                            if (onPointFirst < 0)
                            {
                                onPointFirst = ix;
                            }
                        }
                    }
                    if (blueZones.IsLong())
                    {
                        // FreeType: find a segment of the topmost (or bottommost) contour that is longer than a
                        // heuristic threshold, so that small bumps (e.g. Hebrew "vertical serifs") are ignored.
                        int lengthThreshold = unitsPerEm / 25;
                        int segmentDist = Math.Abs(contour[segmentLast].Fx - contour[segmentFirst].Fx);
                        if (segmentDist < lengthThreshold && SatisfiesMinLongSegmentLen(segmentFirst, segmentLast, len - 1))
                        {
                            int heightThreshold = unitsPerEm / 4;
                            // Find the previous point with a different x value.
                            int prevIx = bestPointIx;
                            for (int k = len - 1; k >= 0; k--)
                            {
                                int ix = (k + bestPointIx) % len;
                                if (contour[ix].Fx != bestX)
                                {
                                    prevIx = ix;
                                    break;
                                }
                            }
                            // Skip the degenerate case.
                            if (prevIx == bestPointIx)
                            {
                                goto NextGlyph;
                            }
                            bool isLtr = contour[prevIx].Fx < bestX;
                            int first = segmentLast;
                            int last = first;
                            int pFirst = -1;
                            int pLast = -1;
                            bool hit = false;
                            while (true)
                            {
                                if (!hit)
                                {
                                    // No hit: adjust the first point, and the first and last on-curve points.
                                    first = last;
                                    if (contour[first].IsOnCurve)
                                    {
                                        pFirst = first;
                                        pLast = first;
                                    }
                                    else
                                    {
                                        pFirst = -1;
                                        pLast = -1;
                                    }
                                    hit = true;
                                }
                                last = last < len - 1 ? last + 1 : 0;
                                if (Math.Abs(bestY - contour[first].Fy) > heightThreshold)
                                {
                                    // The vertical distance is too large.
                                    hit = false;
                                    continue;
                                }
                                int dist = Math.Abs(contour[last].Fy - contour[first].Fy);
                                if (dist > 5 && Math.Abs(contour[last].Fx - contour[first].Fx) <= 20 * dist)
                                {
                                    hit = false;
                                    if (last == segmentFirst)
                                    {
                                        break;
                                    }
                                    continue;
                                }
                                if (contour[last].IsOnCurve)
                                {
                                    pLast = last;
                                    if (pFirst < 0)
                                    {
                                        pFirst = last;
                                    }
                                }
                                int firstX = contour[first].Fx;
                                int lastX = contour[last].Fx;
                                bool isCurLtr = firstX < lastX;
                                int dx = Math.Abs(lastX - firstX);
                                if (isCurLtr == isLtr && dx >= lengthThreshold)
                                {
                                    while (true)
                                    {
                                        last = last < len - 1 ? last + 1 : 0;
                                        int dy = Math.Abs(contour[last].Fy - contour[first].Fy);
                                        // skrifa compares with `dist` (of the enclosing loop) and contour[next_ix]
                                        // here; kept as is.
                                        if (dy > 5 && Math.Abs(contour[nextIx].Fx - contour[first].Fx) <= 20 * dist)
                                        {
                                            last = last > 0 ? last - 1 : len - 1;
                                            break;
                                        }
                                        pLast = last;
                                        if (contour[last].IsOnCurve)
                                        {
                                            pLast = last;
                                            if (pFirst < 0)
                                            {
                                                pFirst = last;
                                            }
                                        }
                                        if (last == segmentFirst)
                                        {
                                            break;
                                        }
                                    }
                                    bestY = contour[first].Fy;
                                    segmentFirst = first;
                                    segmentLast = last;
                                    onPointFirst = pFirst;
                                    onPointLast = pLast;
                                    break;
                                }
                                if (last == segmentFirst)
                                {
                                    break;
                                }
                            }
                        }
                    }
                    bestY += yOffset;
                    // The segment is flat if the horizontal distance between its first and last on-curve points
                    // exceeds a threshold; otherwise it is round if its first or last point is off-curve.
                    bool isRound = onPointFirst >= 0 && onPointLast >= 0 && Math.Abs(contour[onPointLast].Fx - contour[onPointFirst].Fx) > flatThreshold
                        ? false
                        : !contour[segmentFirst].IsOnCurve || !contour[segmentLast].IsOnCurve;
                    if (isRound && blueZones.IsNeutral())
                    {
                        // Ignore round segments for neutral zones.
                        goto NextGlyph;
                    }
                    if (blueZones.IsTop())
                    {
                        if (bestY > bestYExtremum)
                        {
                            bestYExtremum = bestY;
                            bestIsRound = isRound;
                        }
                    }
                    else if (bestY < bestYExtremum)
                    {
                        bestYExtremum = bestY;
                        bestIsRound = isRound;
                    }
                NextGlyph:;
                }
                if (bestYExtremum != int.MinValue && bestYExtremum != int.MaxValue)
                {
                    if (bestIsRound)
                    {
                        rounds[nRounds++] = bestYExtremum;
                    }
                    else
                    {
                        flats[nFlats++] = bestYExtremum;
                    }
                }
            }
            if (nFlats == 0 && nRounds == 0)
            {
                continue;
            }
            rounds.AsSpan(0, nRounds).Sort();
            flats.AsSpan(0, nFlats).Sort();
            int blueRef, blueShoot;
            if (nFlats == 0)
            {
                blueRef = blueShoot = rounds[nRounds / 2];
            }
            else if (nRounds == 0)
            {
                blueRef = blueShoot = flats[nFlats / 2];
            }
            else
            {
                blueRef = flats[nFlats / 2];
                blueShoot = rounds[nRounds / 2];
            }
            if (blueShoot != blueRef)
            {
                bool overRef = blueShoot > blueRef;
                if (blueZones.IsTopLike() ^ overRef)
                {
                    int val = (blueShoot + blueRef) / 2;
                    blueRef = val;
                    blueShoot = val;
                }
            }
            var blue = new UnscaledBlue
            {
                Position = blueRef,
                Overshoot = blueShoot,
                Ascender = ascender,
                Descender = descender,
                Zones = blueZones.RetainTopLikeOrNeutral(),
            };
            if (blueZones.IsXHeight())
            {
                blue.Zones |= BlueZones.Adjustment;
            }
            if (blueCount == blues.Length)
            {
                // SmallVec would grow; FreeType's tables never have more than eight blues per script.
                break;
            }
            blues[blueCount++] = blue;
        }
        axis.BlueCount = blueCount;
        if (blueCount == 0)
        {
            return;
        }
        // Sort from bottom to top.
        var sorted = scratch.SortedIndices;
        for (int i = 0; i < sorted.Length; i++)
        {
            sorted[i] = i;
        }
        for (int i = 1; i < blueCount; i++)
        {
            for (int j = i; j >= 1; j--)
            {
                ref readonly UnscaledBlue first = ref blues[sorted[j - 1]];
                ref readonly UnscaledBlue second = ref blues[sorted[j]];
                int a = first.Zones.IsTopLike() ? first.Position : first.Overshoot;
                int b = second.Zones.IsTopLike() ? second.Position : second.Overshoot;
                if (b >= a)
                {
                    break;
                }
                (sorted[j], sorted[j - 1]) = (sorted[j - 1], sorted[j]);
            }
        }
        // And adjust the tops.
        for (int i = 0; i < blueCount - 1; i++)
        {
            int index1 = sorted[i];
            int index2 = sorted[i + 1];
            ref UnscaledBlue first = ref blues[index1];
            ref readonly UnscaledBlue second = ref blues[index2];
            int a = first.Zones.IsTopLike() ? first.Overshoot : first.Position;
            int b = second.Zones.IsTopLike() ? second.Overshoot : second.Position;
            if (a > b)
            {
                if (first.Zones.IsTopLike())
                {
                    first.Overshoot = b;
                }
                else
                {
                    first.Position = b;
                }
            }
        }
    }

    /// <summary>Whether a segment (inclusive indices) has enough points to test for bumps in "long" zones.</summary>
    private static bool SatisfiesMinLongSegmentLen(int firstIx, int lastIx, int contourLast)
    {
        int inclusiveDiff = firstIx <= lastIx ? lastIx - firstIx : contourLast - firstIx + 1 + lastIx;
        return inclusiveDiff + 2 <= contourLast;
    }

    /// <summary>Blue zones of the cjk writing system (FreeType's <c>af_cjk_metrics_init_blues</c>); horizontal zones are disabled.</summary>
    private static void ComputeCjkBlues(AhFont font, StyleClass style, AhScratch scratch, UnscaledAxisMetrics[] axes)
    {
        var outline = scratch.Outline;
        var flats = scratch.Values1;
        var fills = scratch.Values2;
        foreach (var blueString in style.Script.Blues)
        {
            BlueZones blueZones = blueString.Zones;
            bool isHorizontal = blueZones.IsHorizontal();
            // Horizontal blue zones have been disabled in FreeType for many years.
            if (isHorizontal)
            {
                continue;
            }
            bool isRight = blueZones.IsRight();
            bool isTop = blueZones.IsTop();
            var axis = axes[isHorizontal ? 0 : 1];
            if (axis.BlueCount >= UnscaledAxisMetrics.MaxBlues)
            {
                continue;
            }
            int nFlats = 0, nFills = 0;
            bool isFill = true;
            foreach (var cluster in blueString.Clusters)
            {
                // '|' switches to the characters that define "flat" values.
                if (cluster is [0x7C])
                {
                    isFill = false;
                    continue;
                }
                font.ShapeCluster(style, cluster, scratch.Shaped);
                foreach (uint gid in scratch.Shaped)
                {
                    if (gid == 0 || !font.HasGlyph(gid))
                    {
                        continue;
                    }
                    if (!outline.LoadUnscaled(scratch.Loader, font.Outlines, font.Coords, (int)gid) || outline.PointCount <= 2)
                    {
                        continue;
                    }
                    bool takeMax = (isHorizontal && isRight) || (!isHorizontal && isTop);
                    var points = outline.PointSpan;
                    int bestPos = isHorizontal ? points[0].Fx : points[0].Fy;
                    for (int i = 1; i < points.Length; i++)
                    {
                        int c = isHorizontal ? points[i].Fx : points[i].Fy;
                        bestPos = takeMax ? Math.Max(bestPos, c) : Math.Min(bestPos, c);
                    }
                    if (isFill)
                    {
                        fills[nFills++] = bestPos;
                    }
                    else
                    {
                        flats[nFlats++] = bestPos;
                    }
                }
            }
            if (nFlats == 0 && nFills == 0)
            {
                continue;
            }
            // The reference and overshoot are the medians.
            fills.AsSpan(0, nFills).Sort();
            flats.AsSpan(0, nFlats).Sort();
            int blueRef, blueShoot;
            if (nFlats == 0)
            {
                blueRef = blueShoot = fills[nFills / 2];
            }
            else if (nFills == 0)
            {
                blueRef = blueShoot = flats[nFlats / 2];
            }
            else
            {
                blueRef = fills[nFills / 2];
                blueShoot = flats[nFlats / 2];
            }
            // Make sure blue_ref >= blue_shoot for top/right or vice versa for bottom/left.
            if (blueShoot != blueRef)
            {
                bool underRef = blueShoot < blueRef;
                if (blueZones.IsTop() ^ underRef)
                {
                    blueRef = (blueShoot + blueRef) / 2;
                    blueShoot = blueRef;
                }
            }
            axis.Blues[axis.BlueCount++] = new UnscaledBlue
            {
                Position = blueRef,
                Overshoot = blueShoot,
                Zones = blueZones & BlueZones.Top,
            };
        }
    }

    /// <summary>Scales the style metrics (FreeType's <c>af_latin_metrics_scale</c> / <c>af_cjk_metrics_scale</c>).</summary>
    public static void Scale(UnscaledStyleMetrics unscaled, AhScale scale, ScaledStyleMetrics output)
    {
        bool isDefault = unscaled.StyleClass.Script.Group == ScriptGroup.Default;
        for (int dim = 0; dim < 2; dim++)
        {
            var axis = unscaled.Axes[dim];
            if (isDefault)
            {
                ScaleDefaultAxis(axis, ref scale, output.Axes[dim]);
            }
            else
            {
                ScaleCjkAxis(axis, ref scale, output.Axes[dim]);
            }
        }
        output.Scale = scale;
    }

    private static void ScaleDefaultAxis(UnscaledAxisMetrics unscaled, ref AhScale scale, ScaledAxisMetrics axis)
    {
        int dim = unscaled.Dim;
        axis.Reset(dim);
        if (dim == AhAxis.Horizontal)
        {
            axis.Scale = scale.XScale;
            axis.Delta = scale.XDelta;
        }
        else
        {
            axis.Scale = scale.YScale;
            axis.Delta = scale.YDelta;
        }
        var blues = unscaled.BlueSpan;
        // Correct the y scale to optimize the alignment.
        int adjustIx = -1;
        for (int i = 0; i < blues.Length; i++)
        {
            if ((blues[i].Zones & BlueZones.Adjustment) == BlueZones.Adjustment)
            {
                adjustIx = i;
                break;
            }
        }
        if (adjustIx >= 0)
        {
            int scaled = HintMath.Mul(axis.Scale, blues[adjustIx].Overshoot);
            int fitted = (scaled + 40) & ~63;
            if (scaled != fitted && dim == AhAxis.Vertical)
            {
                int newScale = HintMath.MulDiv(axis.Scale, fitted, scaled);
                // Scaling should not adjust by more than 2 pixels.
                int maxHeight = scale.UnitsPerEm;
                foreach (var blue in blues)
                {
                    maxHeight = Math.Max(Math.Max(maxHeight, blue.Ascender), -blue.Descender);
                }
                int dist = Math.Abs(HintMath.Mul(maxHeight, newScale - axis.Scale));
                dist &= ~127;
                if (dist == 0)
                {
                    axis.Scale = newScale;
                    scale.YScale = newScale;
                }
            }
        }
        // Now scale the widths.
        axis.WidthMetrics = unscaled.WidthMetrics;
        foreach (int width in unscaled.WidthSpan)
        {
            int s = HintMath.Mul(axis.Scale, width);
            axis.Widths[axis.WidthCount++] = new ScaledWidth(s, s);
        }
        // Extra light: a standard width of less than 5/8 pixels.
        axis.WidthMetrics.IsExtraLight = HintMath.Mul(axis.WidthMetrics.StandardWidth, axis.Scale) < 32 + 8;
        if (dim == AhAxis.Vertical)
        {
            // And scale the blue zones.
            foreach (var unscaledBlue in blues)
            {
                int position = HintMath.Mul(axis.Scale, unscaledBlue.Position) + axis.Delta;
                int overshoot = HintMath.Mul(axis.Scale, unscaledBlue.Overshoot) + axis.Delta;
                var blue = new ScaledBlue
                {
                    Position = new ScaledWidth(position, position),
                    Overshoot = new ScaledWidth(overshoot, overshoot),
                    Zones = unscaledBlue.Zones,
                };
                // Only activate blue zones less than 3/4 pixel tall.
                int dist = HintMath.Mul(unscaledBlue.Position - unscaledBlue.Overshoot, axis.Scale);
                if (dist is >= -48 and <= 48)
                {
                    int delta = Math.Abs(dist);
                    delta = delta < 32 ? 0 : delta < 48 ? 32 : 64;
                    if (dist < 0)
                    {
                        delta = -delta;
                    }
                    blue.Position.Fitted = AhMath.PixRound(blue.Position.Scaled);
                    blue.Overshoot.Fitted = blue.Position.Fitted - delta;
                    blue.IsActive = true;
                }
                axis.Blues[axis.BlueCount++] = blue;
            }
            // Use a sub-top blue zone only if it doesn't overlap with another non-sub-top blue zone.
            for (int blueIx = 0; blueIx < axis.BlueCount; blueIx++)
            {
                ScaledBlue blue = axis.Blues[blueIx];
                if (!blue.Zones.IsSubTop() || !blue.IsActive)
                {
                    continue;
                }
                for (int j = 0; j < axis.BlueCount; j++)
                {
                    ScaledBlue blue2 = axis.Blues[j];
                    if (blue2.Zones.IsSubTop() || !blue2.IsActive)
                    {
                        continue;
                    }
                    if (blue2.Position.Fitted <= blue.Overshoot.Fitted && blue2.Overshoot.Fitted >= blue.Position.Fitted)
                    {
                        axis.Blues[blueIx].IsActive = false;
                        break;
                    }
                }
            }
        }
    }

    private static void ScaleCjkAxis(UnscaledAxisMetrics unscaled, ref AhScale scale, ScaledAxisMetrics axis)
    {
        int dim = unscaled.Dim;
        axis.Reset(dim);
        if (dim == AhAxis.Horizontal)
        {
            axis.Scale = scale.XScale;
            axis.Delta = scale.XDelta;
        }
        else
        {
            axis.Scale = scale.YScale;
            axis.Delta = scale.YDelta;
        }
        int s = axis.Scale;
        // Scale the blue zones.
        foreach (var unscaledBlue in unscaled.BlueSpan)
        {
            int position = HintMath.Mul(unscaledBlue.Position, s) + axis.Delta;
            int overshoot = HintMath.Mul(unscaledBlue.Overshoot, s) + axis.Delta;
            var blue = new ScaledBlue
            {
                Position = new ScaledWidth(position, position),
                Overshoot = new ScaledWidth(overshoot, overshoot),
                Zones = unscaledBlue.Zones,
            };
            // A blue zone is only active if it is less than 3/4 pixels tall.
            int dist = HintMath.Mul(unscaledBlue.Position - unscaledBlue.Overshoot, s);
            if (dist is >= -48 and <= 48)
            {
                blue.Position.Fitted = AhMath.PixRound(blue.Position.Scaled);
                // For CJK, the "overshoot" is actually an undershoot.
                int delta1 = HintMath.Div(blue.Position.Fitted, s) - unscaledBlue.Overshoot;
                int delta2 = HintMath.Mul(Math.Abs(delta1), s);
                delta2 = delta2 < 32 ? 0 : AhMath.PixRound(delta2);
                if (delta1 < 0)
                {
                    delta2 = -delta2;
                }
                blue.Overshoot.Fitted = blue.Position.Fitted - delta2;
                blue.IsActive = true;
            }
            axis.Blues[axis.BlueCount++] = blue;
        }
        // FreeType never computes scaled widths for CJK (fontations issue 1129).
        for (int i = 0; i < unscaled.WidthCount; i++)
        {
            axis.Widths[axis.WidthCount++] = default;
        }
        axis.WidthMetrics = unscaled.WidthMetrics;
    }
}
