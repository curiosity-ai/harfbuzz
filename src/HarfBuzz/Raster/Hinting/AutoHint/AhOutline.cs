// Port of skrifa 0.40 outline/autohint/outline.rs (the autohinter's outline: points with directions and
// weak/near markers, contours, orientation) and of outline/unscaled.rs (the unscaled glyf outline it is
// filled from, and find_last_contour).
using HarfBuzz.Raster.Hinting.TrueType;

namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>Hinting directions; opposite directions sum to zero (FreeType's <c>AF_Direction</c>).</summary>
internal enum AhDirection : sbyte
{
    None = 4,
    Right = 1,
    Left = -1,
    Up = 2,
    Down = -2,
}

internal static class DirectionOps
{
    /// <summary>The direction of a vector, or <see cref="AhDirection.None"/> when its arms do not differ enough.</summary>
    public static AhDirection FromVector(int dx, int dy)
    {
        AhDirection dir;
        int longArm, shortArm;
        if (dy >= dx)
        {
            if (dy >= -dx)
            {
                (dir, longArm, shortArm) = (AhDirection.Up, dy, dx);
            }
            else
            {
                (dir, longArm, shortArm) = (AhDirection.Left, -dx, dy);
            }
        }
        else if (dy >= -dx)
        {
            (dir, longArm, shortArm) = (AhDirection.Right, dx, dy);
        }
        else
        {
            (dir, longArm, shortArm) = (AhDirection.Down, -dy, dx);
        }
        return longArm <= 14 * Math.Abs(shortArm) ? AhDirection.None : dir;
    }

    public static bool IsOpposite(this AhDirection a, AhDirection b) => (sbyte)a + (sbyte)b == 0;

    public static bool IsSameAxis(this AhDirection a, AhDirection b) => Math.Abs((int)(sbyte)a) == Math.Abs((int)(sbyte)b);

    public static AhDirection Normalize(this AhDirection d) => d switch
    {
        AhDirection.Left => AhDirection.Right,
        AhDirection.Down => AhDirection.Up,
        AhDirection.None or AhDirection.Right or AhDirection.Up => d,
        _ => d,
    };
}

/// <summary>The overall winding of an outline.</summary>
internal enum Orientation : byte
{
    None,
    Clockwise,
    CounterClockwise,
}

/// <summary>Point flags and markers (read-fonts' <c>PointFlags</c> / <c>PointMarker</c> bits).</summary>
internal static class AhFlags
{
    public const byte OnCurve = 0x01;
    public const byte WeakInterpolation = 0x02;
    public const byte Near = 0x08;
    public const byte TouchedX = 0x10;
    public const byte TouchedY = 0x20;
}

/// <summary>An outline point with its hinting context (FreeType's <c>AF_PointRec</c>).</summary>
internal struct AhPoint
{
    public byte Flags;

    /// <summary>Coordinates in font units.</summary>
    public int Fx, Fy;

    /// <summary>Scaled coordinates (26.6).</summary>
    public int Ox, Oy;

    /// <summary>Hinted coordinates (26.6).</summary>
    public int X, Y;

    /// <summary>Directions of the inward and outward vectors.</summary>
    public AhDirection InDir, OutDir;

    /// <summary>Context dependent coordinates.</summary>
    public int U, V;

    public ushort NextIx, PrevIx;

    public readonly bool IsOnCurve => (Flags & AhFlags.OnCurve) != 0;

    public readonly bool Has(byte marker) => (Flags & marker) != 0;
}

/// <summary>A contour's first and last point indices (inclusive).</summary>
internal readonly record struct AhContour(int First, int Last)
{
    public int Next(int index) => index >= Last ? First : index + 1;

    public int Prev(int index) => index <= First ? Last : index - 1;

    public int Length => Last - First + 1;
}

/// <summary>skrifa's autohinter <c>Outline</c>. Buffers are reused.</summary>
internal sealed class AhOutline
{
    public AhPoint[] Points = new AhPoint[96];
    public int PointCount;
    public AhContour[] Contours = new AhContour[8];
    public int ContourCount;
    public int UnitsPerEm;
    public Orientation Orientation;
    public int Advance;

    public Span<AhPoint> PointSpan => Points.AsSpan(0, PointCount);

    public ReadOnlySpan<AhContour> ContourSpan => Contours.AsSpan(0, ContourCount);

    public void Clear()
    {
        UnitsPerEm = 0;
        PointCount = 0;
        ContourCount = 0;
        Advance = 0;
    }

    /// <summary>
    /// skrifa's <c>draw_unscaled</c> into this outline (points in font units, curve flags only, contours that skrifa
    /// would emit); no analysis. Returns false when the glyph cannot be loaded.
    /// </summary>
    public bool LoadUnscaled(TtGlyphLoader loader, TtOutlines outlines, short[] coords, int glyph)
    {
        Clear();
        if (!loader.LoadUnscaled(outlines, glyph, coords, out int pointCount, out int contourCount, out int advance))
        {
            return false;
        }
        var scratch = loader.Scratch;
        var points = scratch.Scaled;
        var flags = scratch.Flags;
        var contours = scratch.Contours;
        EnsurePoints(pointCount);
        int contourStart = 0;
        for (int c = 0; c < contourCount; c++)
        {
            int contourEnd = contours[c];
            if (contourEnd >= contourStart && contourEnd < pointCount)
            {
                for (int i = contourStart; i <= contourEnd; i++)
                {
                    if (PointCount > ushort.MaxValue)
                    {
                        // try_into::<u16>() fails: DrawError::InsufficientMemory.
                        return false;
                    }
                    // UnscaledPoint::from_glyf_point: (26.6 bits >> 6) as i16.
                    Push((short)(points[i].X >> 6), (short)(points[i].Y >> 6), (byte)(flags[i] & AhFlags.OnCurve), i == contourStart);
                }
            }
            contourStart = contourEnd + 1;
        }
        Advance = advance;
        UnitsPerEm = outlines.UnitsPerEm;
        return true;
    }

    private void EnsurePoints(int count)
    {
        if (Points.Length < count)
        {
            Array.Resize(ref Points, Math.Max(count, Points.Length * 2));
        }
    }

    private void Push(int x, int y, byte flags, bool isContourStart)
    {
        int ix = PointCount;
        EnsurePoints(ix + 1);
        Points[ix] = new AhPoint { Flags = flags, Fx = x, Fy = y, InDir = AhDirection.None, OutDir = AhDirection.None };
        if (isContourStart || ContourCount == 0)
        {
            if (ContourCount == Contours.Length)
            {
                Array.Resize(ref Contours, Contours.Length * 2);
            }
            Contours[ContourCount++] = new AhContour(ix, ix);
        }
        else
        {
            ref AhContour last = ref Contours[ContourCount - 1];
            last = last with { Last = last.Last + 1 };
        }
        PointCount++;
    }

    /// <summary><c>Outline::fill</c>: loads the unscaled outline and analyzes its topology.</summary>
    public bool Fill(TtGlyphLoader loader, TtOutlines outlines, short[] coords, int glyph)
    {
        if (!LoadUnscaled(loader, outlines, coords, glyph))
        {
            return false;
        }
        int nearLimit = 20 * UnitsPerEm / 2048;
        LinkPoints();
        MarkNearPoints(nearLimit);
        ComputeDirections(nearLimit);
        SimplifyTopology();
        CheckRemainingWeakPoints();
        ComputeOrientation();
        return true;
    }

    /// <summary>Applies the per-dimension scales and deltas.</summary>
    public void Scale(in AhScale scale)
    {
        foreach (ref AhPoint p in PointSpan)
        {
            int x = HintMath.Mul(p.Fx, scale.XScale) + scale.XDelta;
            int y = HintMath.Mul(p.Fy, scale.YScale) + scale.YDelta;
            p.Ox = x;
            p.X = x;
            p.Oy = y;
            p.Y = y;
        }
    }

    private void LinkPoints()
    {
        var points = Points;
        foreach (var contour in ContourSpan)
        {
            int prev = contour.Last;
            for (int ix = contour.First; ix <= contour.Last; ix++)
            {
                points[ix].PrevIx = (ushort)prev;
                prev = ix;
                points[ix].NextIx = (ushort)(ix + 1);
            }
            points[contour.Last].NextIx = (ushort)contour.First;
        }
    }

    private void MarkNearPoints(int nearLimit)
    {
        var points = Points;
        foreach (var contour in ContourSpan)
        {
            int prevIx = contour.Last;
            for (int ix = contour.First; ix <= contour.Last; ix++)
            {
                AhPoint point = points[ix];
                ref AhPoint prev = ref points[prevIx];
                int outX = point.Fx - prev.Fx;
                int outY = point.Fy - prev.Fy;
                if (Math.Abs(outX) + Math.Abs(outY) < nearLimit)
                {
                    prev.Flags |= AhFlags.Near;
                }
                prevIx = ix;
            }
        }
    }

    private void ComputeDirections(int nearLimit)
    {
        int nearLimit2 = 2 * nearLimit - 1;
        var points = Points;
        foreach (var contour in ContourSpan)
        {
            // Walk backward to find the first non-near point.
            int firstIx = contour.First;
            int ix = firstIx;
            int prevIx = contour.Prev(firstIx);
            AhPoint point = points[firstIx];
            while (prevIx != firstIx)
            {
                AhPoint prev = points[prevIx];
                int dx = point.Fx - prev.Fx;
                int dy = point.Fy - prev.Fy;
                if (Math.Abs(dx) + Math.Abs(dy) >= nearLimit2)
                {
                    break;
                }
                point = prev;
                ix = prevIx;
                prevIx = contour.Prev(prevIx);
            }
            firstIx = ix;
            // u and v hold the indices of the next and previous non-near points.
            points[firstIx].U = firstIx;
            points[firstIx].V = firstIx;
            int nextIx = firstIx;
            ix = firstIx;
            int outX = 0, outY = 0;
            while (true)
            {
                int pointIx = nextIx;
                nextIx = contour.Next(pointIx);
                AhPoint p = points[pointIx];
                ref AhPoint next = ref points[nextIx];
                outX += next.Fx - p.Fx;
                outY += next.Fy - p.Fy;
                if (Math.Abs(outX) + Math.Abs(outY) < nearLimit)
                {
                    next.Flags |= AhFlags.WeakInterpolation;
                    if (nextIx == firstIx)
                    {
                        break;
                    }
                    continue;
                }
                AhDirection outDir = DirectionOps.FromVector(outX, outY);
                next.InDir = outDir;
                next.V = ix;
                points[ix].U = nextIx;
                points[ix].OutDir = outDir;
                int interIx = contour.Next(ix);
                while (interIx != nextIx)
                {
                    points[interIx].InDir = outDir;
                    points[interIx].OutDir = outDir;
                    interIx = contour.Next(interIx);
                }
                ix = nextIx;
                points[ix].U = firstIx;
                points[firstIx].V = ix;
                outX = 0;
                outY = 0;
                if (nextIx == firstIx)
                {
                    break;
                }
            }
        }
    }

    private void SimplifyTopology()
    {
        var points = Points;
        for (int i = 0; i < PointCount; i++)
        {
            AhPoint point = points[i];
            if (point.Has(AhFlags.WeakInterpolation))
            {
                continue;
            }
            if (point.InDir == AhDirection.None && point.OutDir == AhDirection.None)
            {
                int uIndex = point.U, vIndex = point.V;
                AhPoint nextU = points[uIndex], prevV = points[vIndex];
                int inX = point.Fx - prevV.Fx;
                int inY = point.Fy - prevV.Fy;
                int outX = nextU.Fx - point.Fx;
                int outY = nextU.Fy - point.Fy;
                if ((inX ^ outX) >= 0 && (inY ^ outY) >= 0)
                {
                    // Both vectors point into the same quadrant.
                    points[i].Flags |= AhFlags.WeakInterpolation;
                    points[vIndex].U = uIndex;
                    points[uIndex].V = vIndex;
                }
            }
        }
    }

    private void CheckRemainingWeakPoints()
    {
        var points = Points;
        for (int i = 0; i < PointCount; i++)
        {
            AhPoint point = points[i];
            bool makeWeak = false;
            if (point.Has(AhFlags.WeakInterpolation))
            {
                continue;
            }
            if (!point.IsOnCurve)
            {
                // Control points are always weak.
                makeWeak = true;
            }
            else if (point.OutDir == point.InDir)
            {
                if (point.OutDir != AhDirection.None)
                {
                    // On a vertical or horizontal segment but not at its start or end.
                    makeWeak = true;
                }
                else
                {
                    int uIndex = point.U, vIndex = point.V;
                    AhPoint nextU = points[uIndex], prevV = points[vIndex];
                    if (IsCornerFlat(point.Fx - prevV.Fx, point.Fy - prevV.Fy, nextU.Fx - point.Fx, nextU.Fy - point.Fy))
                    {
                        makeWeak = true;
                        points[vIndex].U = uIndex;
                        points[uIndex].V = vIndex;
                    }
                }
            }
            else if (point.InDir.IsOpposite(point.OutDir))
            {
                // A spike.
                makeWeak = true;
            }
            if (makeWeak)
            {
                points[i].Flags |= AhFlags.WeakInterpolation;
            }
        }
    }

    /// <summary>FreeType's <c>FT_Outline_Get_Orientation</c>.</summary>
    private void ComputeOrientation()
    {
        Orientation = Orientation.None;
        if (PointCount == 0)
        {
            return;
        }
        var points = Points;
        long area = 0;
        foreach (var contour in ContourSpan)
        {
            long prevX = points[contour.Last].Fx, prevY = points[contour.Last].Fy;
            for (int i = contour.First; i <= contour.Last; i++)
            {
                long x = points[i].Fx, y = points[i].Fy;
                area += (y - prevY) * (x + prevX);
                (prevX, prevY) = (x, y);
            }
        }
        Orientation = area < 0 ? Orientation.CounterClockwise : area > 0 ? Orientation.Clockwise : Orientation.None;
    }

    /// <summary>FreeType's <c>ft_corner_is_flat</c>.</summary>
    private static bool IsCornerFlat(int inX, int inY, int outX, int outY)
    {
        int ax = inX + outX;
        int ay = inY + outY;
        static int Hypot(int x, int y)
        {
            x = Math.Abs(x);
            y = Math.Abs(y);
            return x > y ? x + ((3 * y) >> 3) : y + ((3 * x) >> 3);
        }
        int dIn = Hypot(inX, inY);
        int dOut = Hypot(outX, outY);
        int dHypot = Hypot(ax, ay);
        return dIn + dOut - dHypot < (dHypot >> 4);
    }

    /// <summary>
    /// <c>UnscaledOutlineRef::find_last_contour</c>: the contour (first, length) and the index within it of the last
    /// point for which <paramref name="f"/> returns true, skipping single point contours.
    /// </summary>
    public bool FindLastContour<TPredicate>(ref TPredicate f, out int contourFirst, out int contourLength, out int bestPoint)
        where TPredicate : struct, IPointPredicate
    {
        contourFirst = 0;
        contourLength = 0;
        bestPoint = 0;
        if (PointCount == 0)
        {
            return false;
        }
        int bestStart = 0, bestEnd = 0;
        int curStart = 0, curEnd = 0;
        bool foundInCurrent = false;
        var points = Points;
        int c = 0;
        for (int i = 0; i < PointCount; i++)
        {
            bool isContourStart = c < ContourCount && Contours[c].First == i;
            if (isContourStart)
            {
                c++;
                if (foundInCurrent)
                {
                    (bestStart, bestEnd) = (curStart, curEnd);
                }
                curStart = i;
                curEnd = i;
                foundInCurrent = false;
                // Ignore single point contours.
                bool nextIsStart = i + 1 >= PointCount || (c < ContourCount && Contours[c].First == i + 1);
                if (nextIsStart)
                {
                    continue;
                }
            }
            curEnd++;
            if (f.Test(points[i]))
            {
                bestPoint = i - curStart;
                foundInCurrent = true;
            }
        }
        if (foundInCurrent)
        {
            (bestStart, bestEnd) = (curStart, curEnd);
        }
        if (bestEnd > bestStart)
        {
            contourFirst = bestStart;
            contourLength = bestEnd - bestStart;
            return true;
        }
        return false;
    }

    /// <summary><c>Outline::to_path</c>: the hinted points (26.6) as path elements in pixels.</summary>
    public void ToPath(HintedOutline output, ref TtPoint[] pointBuffer, ref byte[] flagBuffer)
    {
        if (pointBuffer.Length < PointCount)
        {
            pointBuffer = new TtPoint[Math.Max(PointCount, pointBuffer.Length * 2)];
            flagBuffer = new byte[pointBuffer.Length];
        }
        var points = Points;
        for (int i = 0; i < PointCount; i++)
        {
            pointBuffer[i] = new TtPoint(points[i].X, points[i].Y);
            flagBuffer[i] = (byte)(points[i].Flags & AhFlags.OnCurve);
        }
        foreach (var contour in ContourSpan)
        {
            TtGlyphLoader.ContourToPath(pointBuffer, flagBuffer, contour.First, contour.Last, output);
        }
    }
}

/// <summary>A test on a point for <see cref="AhOutline.FindLastContour"/> (a struct closure).</summary>
internal interface IPointPredicate
{
    bool Test(in AhPoint point);
}
