// Port of OT/glyf/{glyf,Glyph,SimpleGlyph,CompositeGlyph}.hh point loading (get_points), used for
// contour points, phantom points (advances and vertical origins with variations) and extents.
namespace HarfBuzz.OT;

internal struct ContourPoint
{
    public float X;
    public float Y;
    public bool OnCurve;
    public bool IsEndPoint;
}

internal static class Glyf
{
    public const int PhantomCount = 4;
    private const int PhantomLeft = 0, PhantomRight = 1, PhantomTop = 2, PhantomBottom = 3;
    private const int MaxNesting = 64;
    private const int MaxPoints = 200000;

    [ThreadStatic]
    private static List<ContourPoint>? t_points;

    /// <summary>Loads all points of <paramref name="gid"/> (plus 4 phantom points), shifted so xMin = lsb.</summary>
    public static bool LoadPoints(Font font, uint gid, List<ContourPoint> all, bool phantomOnly = false)
    {
        all.Clear();
        OtFace ot = font.Ot;
        if (!ot.HasGlyf || gid >= ot.GlyfGlyphCount)
        {
            return false;
        }
        ReadOnlySpan<int> coords = font.HasNonzeroCoords ? font.Coords : default;
        int edges = 0;
        if (!GetPoints(font, ot, gid, all, coords, phantomOnly, 0, ref edges, out float shift))
        {
            return false;
        }
        if (shift != 0)
        {
            var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(all);
            int start = phantomOnly && all.Count >= PhantomCount ? all.Count - PhantomCount : 0;
            for (int i = start; i < span.Length; i++)
            {
                span[i].X -= shift;
            }
        }
        return true;
    }

    private static bool GetPoints(Font font, OtFace ot, uint gid, List<ContourPoint> all, ReadOnlySpan<int> coords,
        bool phantomOnly, int depth, ref int edges, out float shift)
    {
        shift = 0;
        if (depth > MaxNesting || ++edges > 16384)
        {
            return false;
        }
        ReadOnlySpan<byte> g = ot.GlyphData(gid);
        int numContours = g.Length >= 10 ? R.I16(g, 0) : 0;
        int type = numContours > 0 ? 1 : numContours <= -1 ? 2 : 0; // 0 empty, 1 simple, 2 composite
        int xMin = R.I16(g, 2), yMax = R.I16(g, 8);
        int oldLength = all.Count;
        var comp = type == 2 ? new List<ContourPoint>() : null;
        if (type == 1)
        {
            if (!ReadSimple(g, numContours, all, phantomOnly))
            {
                return false;
            }
        }
        else if (type == 2)
        {
            foreach (var item in Components(g))
            {
                comp!.Add(new ContourPoint { X = item.Trans.X, Y = item.Trans.Y });
            }
        }

        // Phantom points.
        int lsb = 0;
        ot.Hmtx.TryGetLeadingBearing(gid, ref lsb);
        int hDelta = (type == 0 ? 0 : xMin) - lsb;
        int tsb = 0;
        ot.Vmtx.TryGetLeadingBearing(gid, ref tsb);
        int vOrig = (type == 0 ? 0 : yMax) + tsb;
        int hAdv = ot.Hmtx.GetAdvance(gid);
        int vAdv = ot.Vmtx.GetAdvance(gid);
        var target = type == 2 ? comp! : all;
        int phantomBase = target.Count;
        target.Add(new ContourPoint { X = hDelta });
        target.Add(new ContourPoint { X = hAdv + hDelta });
        target.Add(new ContourPoint { Y = vOrig });
        target.Add(new ContourPoint { Y = vOrig - vAdv });

        if (!coords.IsEmpty)
        {
            int baseIndex = type == 2 ? 0 : oldLength;
            if (!Gvar.ApplyDeltasToPoints(font, gid, coords, target, baseIndex, phantomOnly && type == 1))
            {
                return false;
            }
        }

        switch (type)
        {
            case 1:
                shift = all[phantomBase + PhantomLeft].X;
                break;
            case 2:
            {
                int startPoint = all.Count;
                int compIndex = 0;
                ContourPoint[] phantoms = [comp![phantomBase], comp[phantomBase + 1], comp[phantomBase + 2], comp[phantomBase + 3]];
                foreach (var item in Components(g))
                {
                    int oldCount = all.Count;
                    if (!GetPoints(font, ot, item.Glyph, all, coords, phantomOnly, depth + 1, ref edges, out _))
                    {
                        return false;
                    }
                    int compStart = oldCount;
                    int compLen = all.Count - oldCount;
                    if ((item.Flags & UseMyMetrics) != 0)
                    {
                        for (int i = 0; i < PhantomCount; i++)
                        {
                            phantoms[i] = all[all.Count - PhantomCount + i];
                        }
                    }
                    if (!phantomOnly)
                    {
                        ContourPoint trans = comp[compIndex];
                        bool scaledOffsets = (item.Flags & (ScaledComponentOffset | UnscaledComponentOffset)) == ScaledComponentOffset;
                        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(all).Slice(compStart, compLen);
                        for (int i = 0; i < span.Length; i++)
                        {
                            float x = span[i].X, y = span[i].Y;
                            if (scaledOffsets)
                            {
                                x += trans.X;
                                y += trans.Y;
                                (x, y) = ((x * item.M0) + (y * item.M2), (x * item.M1) + (y * item.M3));
                            }
                            else
                            {
                                (x, y) = ((x * item.M0) + (y * item.M2), (x * item.M1) + (y * item.M3));
                                x += trans.X;
                                y += trans.Y;
                            }
                            span[i].X = x;
                            span[i].Y = y;
                        }
                        if ((item.Flags & ArgsAreXyValues) == 0)
                        {
                            int p1 = item.P1, p2 = item.P2;
                            if (p1 < all.Count - startPoint && p2 < compLen)
                            {
                                float dx = all[startPoint + p1].X - span[p2].X;
                                float dy = all[startPoint + p1].Y - span[p2].Y;
                                for (int i = 0; i < span.Length; i++)
                                {
                                    span[i].X += dx;
                                    span[i].Y += dy;
                                }
                            }
                        }
                    }
                    all.RemoveRange(phantomOnly ? oldCount : all.Count - PhantomCount, phantomOnly ? all.Count - oldCount : PhantomCount);
                    if (all.Count > MaxPoints)
                    {
                        return false;
                    }
                    compIndex++;
                }
                all.AddRange(phantoms);
                shift = phantoms[PhantomLeft].X;
                break;
            }
            default:
                shift = all[phantomBase + PhantomLeft].X;
                break;
        }
        return true;
    }

    private static bool ReadSimple(ReadOnlySpan<byte> g, int numContours, List<ContourPoint> points, bool phantomOnly)
    {
        if (!R.Has(g, 10, (numContours * 2) + 2))
        {
            return false;
        }
        int numPoints = R.U16(g, 10 + ((numContours - 1) * 2)) + 1;
        if (numPoints < numContours)
        {
            return false;
        }
        int start = points.Count;
        for (int i = 0; i < numPoints; i++)
        {
            points.Add(default);
        }
        if (phantomOnly)
        {
            return true;
        }
        var pts = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(points).Slice(start, numPoints);
        for (int i = 0; i < numContours; i++)
        {
            int e = R.U16(g, 10 + (i * 2));
            if (e < numPoints)
            {
                pts[e].IsEndPoint = true;
            }
        }
        int p = 10 + (numContours * 2);
        int instructionLength = R.U16(g, p);
        p += 2 + instructionLength;
        if (p >= g.Length)
        {
            return false;
        }
        Span<byte> flags = numPoints <= 4096 ? stackalloc byte[numPoints] : new byte[numPoints];
        for (int i = 0; i < numPoints;)
        {
            if (p >= g.Length)
            {
                return false;
            }
            byte f = g[p++];
            flags[i++] = f;
            if ((f & 8) != 0)
            {
                if (p >= g.Length)
                {
                    return false;
                }
                int repeat = g[p++];
                while (repeat-- > 0 && i < numPoints)
                {
                    flags[i++] = f;
                }
            }
        }
        float v = 0;
        for (int i = 0; i < numPoints; i++)
        {
            byte f = flags[i];
            pts[i].OnCurve = (f & 1) != 0;
            if ((f & 2) != 0)
            {
                if (p >= g.Length)
                {
                    return false;
                }
                v += (f & 16) != 0 ? g[p] : -g[p];
                p++;
            }
            else if ((f & 16) == 0)
            {
                if (p + 1 >= g.Length)
                {
                    return false;
                }
                v += (short)((g[p] << 8) | g[p + 1]);
                p += 2;
            }
            pts[i].X = v;
        }
        v = 0;
        for (int i = 0; i < numPoints; i++)
        {
            byte f = flags[i];
            if ((f & 4) != 0)
            {
                if (p >= g.Length)
                {
                    return false;
                }
                v += (f & 32) != 0 ? g[p] : -g[p];
                p++;
            }
            else if ((f & 32) == 0)
            {
                if (p + 1 >= g.Length)
                {
                    return false;
                }
                v += (short)((g[p] << 8) | g[p + 1]);
                p += 2;
            }
            pts[i].Y = v;
        }
        return true;
    }

    private const int ArgsAreWords = 0x1, ArgsAreXyValues = 0x2, WeHaveAScale = 0x8, MoreComponents = 0x20,
        WeHaveAnXAndYScale = 0x40, WeHaveATwoByTwo = 0x80, UseMyMetrics = 0x200, ScaledComponentOffset = 0x800,
        UnscaledComponentOffset = 0x1000, GidIs24Bit = 0x2000;

    internal readonly record struct Component(uint Glyph, int Flags, float M0, float M1, float M2, float M3, (float X, float Y) TransXY, int P1, int P2)
    {
        public (float X, float Y) Trans => TransXY;
    }

    internal static List<Component> Components(ReadOnlySpan<byte> g)
    {
        var list = new List<Component>();
        int p = 10;
        while (true)
        {
            if (!R.Has(g, p, 4))
            {
                break;
            }
            int flags = R.U16(g, p);
            bool gid24 = (flags & GidIs24Bit) != 0;
            uint glyph = gid24 ? R.U24(g, p + 2) : R.U16(g, p + 2);
            p += gid24 ? 5 : 4;
            int a1, a2;
            if ((flags & ArgsAreWords) != 0)
            {
                if ((flags & ArgsAreXyValues) != 0)
                {
                    a1 = R.I16(g, p);
                    a2 = R.I16(g, p + 2);
                }
                else
                {
                    a1 = R.U16(g, p);
                    a2 = R.U16(g, p + 2);
                }
                p += 4;
            }
            else
            {
                if ((flags & ArgsAreXyValues) != 0)
                {
                    a1 = R.I8(g, p);
                    a2 = R.I8(g, p + 1);
                }
                else
                {
                    a1 = R.U8(g, p);
                    a2 = R.U8(g, p + 1);
                }
                p += 2;
            }
            float m0 = 1, m1 = 0, m2 = 0, m3 = 1;
            if ((flags & WeHaveAScale) != 0)
            {
                m0 = m3 = R.I16(g, p) / 16384f;
                p += 2;
            }
            else if ((flags & WeHaveAnXAndYScale) != 0)
            {
                m0 = R.I16(g, p) / 16384f;
                m3 = R.I16(g, p + 2) / 16384f;
                p += 4;
            }
            else if ((flags & WeHaveATwoByTwo) != 0)
            {
                m0 = R.I16(g, p) / 16384f;
                m1 = R.I16(g, p + 2) / 16384f;
                m2 = R.I16(g, p + 4) / 16384f;
                m3 = R.I16(g, p + 6) / 16384f;
                p += 8;
            }
            bool xy = (flags & ArgsAreXyValues) != 0;
            list.Add(new Component(glyph, flags, m0, m1, m2, m3, xy ? (a1, a2) : (0, 0), xy ? 0 : a1, xy ? 0 : a2));
            if ((flags & MoreComponents) == 0 || list.Count > 65535)
            {
                break;
            }
        }
        return list;
    }

    private static List<ContourPoint> Scratch => t_points ??= [];

    public static bool TryGetContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
    {
        x = y = 0;
        var pts = Scratch;
        if (!LoadPoints(font, glyph, pts) || pts.Count < PhantomCount || pointIndex >= pts.Count - PhantomCount)
        {
            return false;
        }
        x = font.EmScalefX(pts[(int)pointIndex].X);
        y = font.EmScalefY(pts[(int)pointIndex].Y);
        return true;
    }

    public static float GetVOriginUnscaled(Font font, uint glyph)
    {
        var pts = Scratch;
        if (glyph >= font.Ot.GlyfGlyphCount)
        {
            return 0;
        }
        if (!LoadPoints(font, glyph, pts, phantomOnly: true))
        {
            return font.Face.Upem;
        }
        return pts[^PhantomCount..][PhantomTop].Y;
    }

    public static int GetAdvanceWithVariationsUnscaled(Font font, uint glyph, bool vertical, int fallback)
    {
        _ = fallback;
        var pts = Scratch;
        if (glyph >= font.Ot.GlyfGlyphCount)
        {
            return 0;
        }
        if (!LoadPoints(font, glyph, pts, phantomOnly: true))
        {
            int upem = font.Face.Upem;
            return vertical ? upem : upem / 2;
        }
        var ph = pts[^PhantomCount..];
        float result = vertical ? ph[PhantomTop].Y - ph[PhantomBottom].Y : ph[PhantomRight].X - ph[PhantomLeft].X;
        return (int)Math.Clamp(HbMath.RoundF(result), 0f, uint.MaxValue / 2f);
    }

    public static bool TryGetExtentsWithVariations(Font font, uint glyph, out GlyphExtents extents)
    {
        extents = default;
        var pts = Scratch;
        if (glyph >= font.Ot.GlyfGlyphCount || !LoadPoints(font, glyph, pts))
        {
            return false;
        }
        int n = pts.Count - PhantomCount;
        if (n <= 0)
        {
            return true;
        }
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            minX = Math.Min(minX, pts[i].X);
            minY = Math.Min(minY, pts[i].Y);
            maxX = Math.Max(maxX, pts[i].X);
            maxY = Math.Max(maxY, pts[i].Y);
        }
        font.ScaleGlyphBounds(minX, minY, maxX, maxY, ref extents);
        return true;
    }
}

/// <summary>gvar deltas. Not ported yet: points are left unvaried.</summary>
internal static class Gvar
{
    public static bool ApplyDeltasToPoints(Font font, uint gid, ReadOnlySpan<int> coords, List<ContourPoint> points, int start, bool phantomOnly)
    {
        _ = font;
        _ = gid;
        _ = coords;
        _ = points;
        _ = start;
        _ = phantomOnly;
        return true;
    }
}
