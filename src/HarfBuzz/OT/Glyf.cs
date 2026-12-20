// Port of OT/glyf/{glyf,Glyph,SimpleGlyph,CompositeGlyph}.hh point loading (get_points), used for
// contour points, phantom points (advances and vertical origins with variations) and extents.
namespace HarfBuzz.OT;

internal struct ContourPoint
{
    public float X;
    public float Y;
    public bool OnCurve;
    public bool IsEndPoint;

    /// <summary><c>FLAG_CUBIC</c> of a beyond-64k GLYF point (always false in glyf, where the bit is masked off).</summary>
    public bool Cubic;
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
    public static bool LoadPoints(Font font, uint gid, List<ContourPoint> all, bool phantomOnly = false) =>
        LoadPoints(font, gid, all, font.HasNonzeroCoords ? font.Coords : default, phantomOnly);

    /// <summary><see cref="LoadPoints(Font, uint, List{ContourPoint}, bool)"/> at <paramref name="coords"/> (<c>get_points</c> with coords).</summary>
    public static bool LoadPoints(Font font, uint gid, List<ContourPoint> all, ReadOnlySpan<int> coords, bool phantomOnly = false)
    {
        long budget = GlyphBudget;
        return LoadPoints(font, gid, all, coords, phantomOnly, ref budget);
    }

    /// <summary><c>load_points</c> charging the caller's live <paramref name="budget"/> (a VARC or paint session's).</summary>
    public static bool LoadPoints(Font font, uint gid, List<ContourPoint> all, ReadOnlySpan<int> coords, bool phantomOnly, ref long budget)
    {
        all.Clear();
        OtFace ot = font.Ot;
        if (!ot.HasGlyf || gid >= ot.GlyfGlyphCount)
        {
            return false;
        }
        Span<uint> path = stackalloc uint[MaxNesting + 2];
        path.Clear();
        var lc = new LoadContext { Budget = budget, Decycler = new Color.Colr.Decycler(path) };
        bool ok = GetPoints(font, ot, gid, all, coords, phantomOnly, 0, ref lc, out float shift);
        // load_points: the loaded points are charged once more.
        budget = ok ? lc.Budget - all.Count : lc.Budget;
        if (!ok || budget < 0)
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

    internal const long GlyphBudget = 1L << 24; // HB_BUDGET_GLYPH
    private const int MaxGraphEdgeCount = 16384; // HB_MAX_GRAPH_EDGE_COUNT

    /// <summary>The state one <c>load_points</c> shares down the component graph: edges, budget, decycler.</summary>
    private ref struct LoadContext
    {
        public int Edges;
        public long Budget;
        public Color.Colr.Decycler Decycler;
    }

    /// <summary>
    /// <c>Glyph::get_points</c>. The budget charges follow HarfBuzz's except for gvar's own (point numbers
    /// and tuples), which this port does not count.
    /// </summary>
    private static bool GetPoints(Font font, OtFace ot, uint gid, List<ContourPoint> all, ReadOnlySpan<int> coords,
        bool phantomOnly, int depth, ref LoadContext lc, out float shift)
    {
        shift = 0;
        if (depth > MaxNesting || lc.Edges > MaxGraphEdgeCount)
        {
            return false;
        }
        lc.Edges++;
        if ((lc.Budget -= 16) < 0)
        {
            return false;
        }
        if (depth == 0)
        {
            // The coords are the same for the whole component tree: resolved once at the top,
            // dropping all-zero ones (after charging the walk over them).
            if ((lc.Budget -= coords.Length) < 0)
            {
                return false;
            }
            if (!coords.ContainsAnyExcept(0))
            {
                coords = default;
            }
        }
        ReadOnlySpan<byte> g = ot.GlyphData(gid, out bool valid);
        // A glyph shorter than its header reads as the Null GlyphHeader; the default Glyph () has gid -1.
        bool hasHeader = g.Length >= 10;
        int numContours = hasHeader ? R.I16(g, 0) : 0;
        int type = numContours > 0 ? 1 : numContours <= -1 ? 2 : 0; // 0 empty, 1 simple, 2 composite
        int xMin = hasHeader ? R.I16(g, 2) : 0, yMax = hasHeader ? R.I16(g, 8) : 0;
        uint metricsGid = valid ? gid : uint.MaxValue;
        int oldLength = all.Count;
        var comp = type == 2 ? new List<ContourPoint>() : null;
        if (type == 1)
        {
            if (!ReadSimple(g, numContours, all, phantomOnly, ot.GlyfExtended, ref lc.Budget))
            {
                return false;
            }
        }
        else if (type == 2)
        {
            foreach (var item in Components(g, ot.GlyfExtended))
            {
                if ((lc.Budget -= 16) < 0)
                {
                    return false;
                }
                comp!.Add(new ContourPoint { X = item.Trans.X, Y = item.Trans.Y });
            }
        }

        // Phantom points.
        int lsb = 0;
        ot.Hmtx.TryGetLeadingBearing(metricsGid, ref lsb);
        int hDelta = xMin - lsb;
        int tsb = 0;
        ot.Vmtx.TryGetLeadingBearing(metricsGid, ref tsb);
        int vOrig = yMax + tsb;
        int hAdv = ot.Hmtx.GetAdvance(metricsGid);
        int vAdv = ot.Vmtx.GetAdvance(metricsGid);
        var target = type == 2 ? comp! : all;
        int phantomBase = target.Count;
        target.Add(new ContourPoint { X = hDelta });
        target.Add(new ContourPoint { X = hAdv + hDelta });
        target.Add(new ContourPoint { Y = vOrig });
        target.Add(new ContourPoint { Y = vOrig - vAdv });

        if (!coords.IsEmpty)
        {
            int baseIndex = type == 2 ? 0 : oldLength;
            if (!Gvar.ApplyDeltasToPoints(font, metricsGid, coords, target, baseIndex, phantomOnly && type == 1, ref lc.Budget))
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
                List<Component> components = Components(g, ot.GlyfExtended);
                int node = lc.Decycler.Enter();
                // With phantoms only, the last USE_MY_METRICS component the decycler lets through is
                // the only one worth descending into.
                int metricsItem = -1;
                if (phantomOnly)
                {
                    for (int k = 0; k < components.Count; k++)
                    {
                        if ((components[k].Flags & UseMyMetrics) != 0 && lc.Decycler.Visit(node, components[k].Glyph))
                        {
                            metricsItem = k;
                        }
                    }
                }
                for (int k = 0; k < components.Count; k++, compIndex++)
                {
                    Component item = components[k];
                    if (!lc.Decycler.Visit(node, item.Glyph))
                    {
                        continue;
                    }
                    bool copyMetrics = (item.Flags & UseMyMetrics) != 0 && (!phantomOnly || k == metricsItem);
                    if (phantomOnly && !copyMetrics)
                    {
                        continue;
                    }
                    int oldCount = all.Count;
                    if (!GetPoints(font, ot, item.Glyph, all, coords, phantomOnly, depth + 1, ref lc, out _))
                    {
                        lc.Decycler.Leave();
                        return false;
                    }
                    int compStart = oldCount;
                    int compLen = all.Count - oldCount;
                    if (copyMetrics)
                    {
                        for (int i = 0; i < PhantomCount; i++)
                        {
                            phantoms[i] = all[all.Count - PhantomCount + i];
                        }
                    }
                    // Each composite level transforms the whole subtree below it.
                    if ((lc.Budget -= compLen) < 0)
                    {
                        lc.Decycler.Leave();
                        return false;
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
                        lc.Decycler.Leave();
                        return false;
                    }
                }
                lc.Decycler.Leave();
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

    private static bool ReadSimple(ReadOnlySpan<byte> g, int numContours, List<ContourPoint> points, bool phantomOnly, bool extended, ref long budget)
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
        // Charged before reading, so glyphs that fail later still pay for the work.
        if ((budget -= numPoints) < 0)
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
            if (!extended)
            {
                f &= unchecked((byte)~0x80); // FLAG_CUBIC is only read from GLYF
            }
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
        int v = 0; // read_points accumulates in int, as HarfBuzz does (floats lose precision past 2^24)
        for (int i = 0; i < numPoints; i++)
        {
            byte f = flags[i];
            pts[i].OnCurve = (f & 1) != 0;
            pts[i].Cubic = (f & 0x80) != 0;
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

    /// <summary>
    /// <c>composite_iter_t</c>: the component records; iteration stops at the first record that does not
    /// fit in the glyph (<c>CompositeGlyphRecord::get_size</c>). 24-bit glyph ids only in GLYF.
    /// </summary>
    internal static List<Component> Components(ReadOnlySpan<byte> g, bool extended)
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
            bool gid24 = extended && (flags & GidIs24Bit) != 0;
            int size = 4 + (gid24 ? 1 : 0) + ((flags & ArgsAreWords) != 0 ? 4 : 2) +
                ((flags & WeHaveAScale) != 0 ? 2 : (flags & WeHaveAnXAndYScale) != 0 ? 4 : (flags & WeHaveATwoByTwo) != 0 ? 8 : 0);
            if (!R.Has(g, p, size))
            {
                break;
            }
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

    /// <summary>
    /// Draws a glyf outline with the font's variations applied (<c>glyf::get_path</c> with
    /// <c>path_builder_t</c>; quadratic contours only). Points are passed through <paramref name="transform"/>.
    /// </summary>
    public static bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform)
        where TSink : IGlyphOutlineSink =>
        Draw(font, glyph, ref sink, transform, font.HasNonzeroCoords ? font.Coords : default);

    /// <summary><c>get_path_at</c>: the outline at <paramref name="coords"/>.</summary>
    public static bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform, ReadOnlySpan<int> coords)
        where TSink : IGlyphOutlineSink
    {
        long budget = GlyphBudget;
        return Draw(font, glyph, ref sink, transform, coords, ref budget);
    }

    /// <summary><c>get_path_at</c> charging the draw session's live <paramref name="budget"/>.</summary>
    public static bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform, ReadOnlySpan<int> coords, ref long budget)
        where TSink : IGlyphOutlineSink
    {
        var pts = Scratch;
        if (!LoadPoints(font, glyph, pts, coords, phantomOnly: false, ref budget))
        {
            return false;
        }
        int count = pts.Count - PhantomCount;
        var builder = new PathBuilder<TSink>(transform);
        for (int i = 0; i < count; i++)
        {
            if (pts[i].OnCurve)
            {
                // First point is on-curve: draw the contour.
                for (; i < count; i++)
                {
                    builder.Consume(ref sink, pts[i]);
                    if (pts[i].IsEndPoint)
                    {
                        builder.ContourEnd(ref sink);
                        break;
                    }
                }
            }
            else
            {
                // Start the contour at its last point, as FreeType and CoreText do.
                int start = i;
                for (; i < count; i++)
                {
                    if (pts[i].IsEndPoint)
                    {
                        break;
                    }
                }
                int end = i;
                int limit = end;
                // Rotating by one control point changes cubic pairing: keep the original order when the
                // contour starts and ends off-curve with cubic controls, including all-off-curve contours.
                if (end < count && pts[start].Cubic && !pts[end].OnCurve && pts[end].Cubic)
                {
                    limit++;
                }
                else if (end < count)
                {
                    builder.Consume(ref sink, pts[end]);
                }
                for (i = start; i < limit; i++)
                {
                    builder.Consume(ref sink, pts[i]);
                }
                i = end;
                builder.ContourEnd(ref sink);
            }
        }
        return true;
    }

    /// <summary>Port of OT/glyf/path-builder.hh (quadratic, and cubic for GLYF's FLAG_CUBIC points).</summary>
    private struct PathBuilder<TSink>(OutlineTransform transform)
        where TSink : IGlyphOutlineSink
    {
        private (float X, float Y)? _firstOn, _firstOff, _firstOff2, _lastOff, _lastOff2;

        private readonly (float, float) P(in ContourPoint c)
        {
            System.Numerics.Vector2 v = transform.Apply(c.X, c.Y);
            return (v.X, v.Y);
        }

        private static (float, float) Mid((float X, float Y) a, (float X, float Y) b) => ((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f);

        public void Consume(ref TSink sink, in ContourPoint point)
        {
            bool onCurve = point.OnCurve;
            bool cubic = !onCurve && point.Cubic;
            (float X, float Y) p = P(point);
            if (_firstOn is null)
            {
                if (onCurve)
                {
                    _firstOn = p;
                    sink.MoveTo(p.X, p.Y);
                }
                else if (cubic && _firstOff2 is null)
                {
                    _firstOff2 = _firstOff;
                    _firstOff = p;
                }
                else if (_firstOff is { } fo)
                {
                    (float X, float Y) mid = Mid(fo, p);
                    _firstOn = mid;
                    _lastOff = p;
                    sink.MoveTo(mid.X, mid.Y);
                }
                else
                {
                    _firstOff = p;
                }
            }
            else if (_lastOff is { } lo)
            {
                if (onCurve)
                {
                    if (_lastOff2 is { } lo2)
                    {
                        sink.CubicTo(lo2.X, lo2.Y, lo.X, lo.Y, p.X, p.Y);
                        _lastOff2 = null;
                    }
                    else
                    {
                        sink.QuadraticTo(lo.X, lo.Y, p.X, p.Y);
                    }
                    _lastOff = null;
                }
                else if (cubic && _lastOff2 is null)
                {
                    _lastOff2 = lo;
                    _lastOff = p;
                }
                else
                {
                    (float X, float Y) mid = Mid(lo, p);
                    if (cubic)
                    {
                        (float X, float Y) lo2 = _lastOff2!.Value;
                        sink.CubicTo(lo2.X, lo2.Y, lo.X, lo.Y, mid.X, mid.Y);
                        _lastOff2 = null;
                    }
                    else
                    {
                        sink.QuadraticTo(lo.X, lo.Y, mid.X, mid.Y);
                    }
                    _lastOff = p;
                }
            }
            else if (onCurve)
            {
                sink.LineTo(p.X, p.Y);
            }
            else
            {
                _lastOff = p;
            }
        }

        public void ContourEnd(ref TSink sink)
        {
            if (_firstOff is { } fo && _lastOff is { } lo)
            {
                (float X, float Y) mid = Mid(lo, _firstOff2 ?? fo);
                if (_lastOff2 is { } lo2)
                {
                    sink.CubicTo(lo2.X, lo2.Y, lo.X, lo.Y, mid.X, mid.Y);
                }
                else
                {
                    sink.QuadraticTo(lo.X, lo.Y, mid.X, mid.Y);
                }
                _lastOff = null;
            }
            if (_firstOff is { } f && _firstOn is { } on)
            {
                if (_firstOff2 is { } f2)
                {
                    sink.CubicTo(f2.X, f2.Y, f.X, f.Y, on.X, on.Y);
                }
                else
                {
                    sink.QuadraticTo(f.X, f.Y, on.X, on.Y);
                }
            }
            else if (_lastOff is { } l && _firstOn is { } on2)
            {
                if (_lastOff2 is { } l2)
                {
                    sink.CubicTo(l2.X, l2.Y, l.X, l.Y, on2.X, on2.Y);
                }
                else
                {
                    sink.QuadraticTo(l.X, l.Y, on2.X, on2.Y);
                }
            }
            else if (_firstOn is { } on3)
            {
                sink.LineTo(on3.X, on3.Y);
            }
            else if (_firstOff2 is { } c2)
            {
                // A contour with just two cubic controls closes at their midpoint.
                (float X, float Y) c1 = _firstOff!.Value;
                (float X, float Y) mid = Mid(c2, c1);
                sink.MoveTo(mid.X, mid.Y);
                sink.CubicTo(c2.X, c2.Y, c1.X, c1.Y, mid.X, mid.Y);
            }
            else if (_firstOff is { } f3)
            {
                sink.MoveTo(f3.X, f3.Y);
                sink.QuadraticTo(f3.X, f3.Y, f3.X, f3.Y);
            }
            _firstOn = _firstOff = _firstOff2 = _lastOff = _lastOff2 = null;
            sink.Close();
        }
    }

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
        // hb_clamp (roundf (result), 0.f, (float) UINT_MAX / 2) returned as unsigned and read as an hb_position_t:
        // the upper bound, 2^31, wraps to INT32_MIN.
        return unchecked((int)(uint)Math.Clamp(HbMath.RoundF(result), 0f, uint.MaxValue / 2f));
    }

    public static bool TryGetExtentsWithVariations(Font font, uint glyph, out GlyphExtents extents) =>
        TryGetExtentsWithVariations(font, glyph, out extents, font.HasNonzeroCoords ? font.Coords : default);

    /// <summary>Extents from the points at <paramref name="coords"/> (<c>get_extents_at</c> with coords).</summary>
    public static bool TryGetExtentsWithVariations(Font font, uint glyph, out GlyphExtents extents, ReadOnlySpan<int> coords)
    {
        long budget = GlyphBudget;
        return TryGetExtentsWithVariations(font, glyph, out extents, coords, ref budget);
    }

    /// <summary><c>get_extents_at</c> with points, charging the caller's live <paramref name="budget"/>.</summary>
    public static bool TryGetExtentsWithVariations(Font font, uint glyph, out GlyphExtents extents, ReadOnlySpan<int> coords, ref long budget)
    {
        extents = default;
        var pts = Scratch;
        if (glyph >= font.Ot.GlyfGlyphCount || !LoadPoints(font, glyph, pts, coords, phantomOnly: false, ref budget))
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
        if (minX >= maxX || minY >= maxY)
        {
            return true;
        }
        font.ScaleGlyphBounds(minX, minY, maxX, maxY, ref extents);
        return true;
    }
}

/// <summary>Port of hb-ot-var-gvar-table.hh <c>apply_deltas_to_points</c>: glyph variation deltas with IUP.</summary>
internal static class Gvar
{
    private const int SharedPointNumbers = 0x8000, CountMask = 0x0FFF;
    private const int EmbeddedPeakTuple = 0x8000, IntermediateRegion = 0x4000, PrivatePointNumbers = 0x2000, TupleIndexMask = 0x0FFF;

    [ThreadStatic]
    private static Scratch? t_scratch;

    private sealed class Scratch
    {
        public readonly List<int> SharedIndices = [];
        public readonly List<int> PrivateIndices = [];
        public float[] XDeltas = [];
        public float[] YDeltas = [];
        public (float X, float Y, bool Flag)[] Deltas = [];
        public ContourPoint[] Orig = [];
    }

    /// <summary>The GlyphVariationData bytes of a glyph (<c>get_glyph_var_data_bytes</c>).</summary>
    /// <summary><c>gvar::get_offset</c>.</summary>
    private static long GvarOffset(ReadOnlySpan<byte> t, int glyphCount, uint i, int w) =>
        i > (uint)glyphCount ? 0 : (R.U16(t, 14 + w) & 1) != 0 ? R.U32(t, 20 + w + (int)(i * 4)) : R.U16(t, 20 + w + (int)(i * 2)) * 2L;

    /// <summary>
    /// <c>gvar::get_glyph_var_data_bytes</c>: the bytes between the glyph's offsets, clamped to the table
    /// (the sanitizer checked only the offset array); empty below <c>GlyphVariationData::min_size</c>.
    /// </summary>
    private static ReadOnlySpan<byte> GlyphData(ReadOnlySpan<byte> t, uint glyph, int glyphCount, int w)
    {
        long start = GvarOffset(t, glyphCount, glyph, w), end = GvarOffset(t, glyphCount, glyph + 1, w);
        if (end < start)
        {
            return default;
        }
        long arrayOffset = R.U32(t, 16 + w);
        ReadOnlySpan<byte> array = arrayOffset >= t.Length ? default : t[(int)arrayOffset..];
        if (start >= array.Length)
        {
            return default;
        }
        ReadOnlySpan<byte> data = array.Slice((int)start, (int)Math.Min(end - start, array.Length - start));
        return data.Length >= 4 + w ? data : default;
    }

    /// <summary><c>TupleVariationHeader::calculate_scalar</c>.</summary>
    private static float Scalar(ReadOnlySpan<byte> peak, ReadOnlySpan<byte> start, ReadOnlySpan<byte> end, bool intermediate, ReadOnlySpan<int> coords, int axisCount)
    {
        float scalar = 1f;
        for (int i = 0; i < axisCount; i++)
        {
            int v = i < coords.Length ? coords[i] : 0;
            int p = R.I16(peak, i * 2);
            if (p == 0)
            {
                continue;
            }
            // A zero coordinate on a peaked axis zeroes the tuple, before the intermediate region is looked at.
            if (v == 0)
            {
                return 0f;
            }
            if (v == p)
            {
                continue;
            }
            if (intermediate)
            {
                int s = R.I16(start, i * 2), e = R.I16(end, i * 2);
                if (s > p || p > e || (s < 0 && e > 0 && p != 0))
                {
                    continue;
                }
                if (v < s || v > e)
                {
                    return 0f;
                }
                if (v < p)
                {
                    if (p != s)
                    {
                        scalar *= (float)(v - s) / (p - s);
                    }
                }
                else if (p != e)
                {
                    scalar *= (float)(e - v) / (e - p);
                }
            }
            else if (v < Math.Min(0, p) || v > Math.Max(0, p))
            {
                return 0f;
            }
            else
            {
                scalar *= (float)v / p;
            }
        }
        return scalar;
    }

    /// <summary>Packed point numbers; an empty list means all points.</summary>
    /// <summary><c>tuple_iterator_t::is_valid</c> for tuple <paramref name="k"/>: its header (with its tuples) fits.</summary>
    private static bool TupleHeaderFits(ReadOnlySpan<byte> data, int h, int k, int tuples, int axisCount)
    {
        if (k >= tuples || !R.Has(data, h, 4))
        {
            return false;
        }
        int index = R.U16(data, h + 2);
        int headerLength = 4 + ((index & EmbeddedPeakTuple) != 0 ? axisCount * 2 : 0) + ((index & IntermediateRegion) != 0 ? axisCount * 4 : 0);
        return R.Has(data, h, headerLength);
    }

    /// <summary>The point count a packed point number list declares (what <c>decompile_points</c> resizes to).</summary>
    private static int DeclaredPointCount(ReadOnlySpan<byte> d, ref int p)
    {
        if (p >= d.Length)
        {
            return 0;
        }
        int count = d[p++];
        if ((count & 0x80) != 0)
        {
            if (p >= d.Length)
            {
                return 0;
            }
            count = ((count & 0x7F) << 8) | d[p++];
        }
        return count;
    }

    private static bool DecompilePoints(ReadOnlySpan<byte> d, ref int p, List<int> points)
    {
        points.Clear();
        if (p >= d.Length)
        {
            return false;
        }
        int count = d[p++];
        if ((count & 0x80) != 0)
        {
            if (p >= d.Length)
            {
                return false;
            }
            count = ((count & 0x7F) << 8) | d[p++];
        }
        int n = 0;
        while (points.Count < count)
        {
            if (p >= d.Length)
            {
                return false;
            }
            int control = d[p++];
            int run = (control & 0x7F) + 1;
            if (points.Count + run > count)
            {
                return false; // decompile_points: a run past the point count fails.
            }
            bool words = (control & 0x80) != 0;
            for (int j = 0; j < run && points.Count < count; j++)
            {
                if (p + (words ? 2 : 1) > d.Length)
                {
                    return false;
                }
                n += words ? R.U16(d, p) : d[p];
                p += words ? 2 : 1;
                points.Add(n);
            }
        }
        return true;
    }

    /// <summary>Packed deltas; values before <paramref name="start"/> are decoded but not stored.</summary>
    private static bool DecompileDeltas(ReadOnlySpan<byte> d, ref int p, Span<float> deltas, int start)
    {
        int i = 0;
        while (i < deltas.Length)
        {
            if (p >= d.Length)
            {
                return false;
            }
            int control = d[p++];
            int run = (control & 0x3F) + 1;
            // TupleValues::decompile: a run past the expected count fails the glyph.
            if (i + run > deltas.Length)
            {
                return false;
            }
            int size = (control & 0xC0) switch
            {
                0x80 => 0,
                0x40 => 2,
                0xC0 => 4,
                _ => 1,
            };
            if (p + ((long)run * size) > d.Length)
            {
                return false;
            }
            for (int j = 0; j < run && i < deltas.Length; j++, i++)
            {
                float v = size switch
                {
                    0 => 0,
                    1 => (sbyte)d[p],
                    2 => R.I16(d, p),
                    _ => R.I32(d, p),
                };
                p += size;
                if (i >= start)
                {
                    deltas[i] = v;
                }
            }
        }
        return true;
    }

    private static float InferDelta(float target, float prev, float next, float prevDelta, float nextDelta)
    {
        if (prev == next)
        {
            return prevDelta == nextDelta ? prevDelta : 0f;
        }
        if (target <= Math.Min(prev, next))
        {
            return prev < next ? prevDelta : nextDelta;
        }
        if (target >= Math.Max(prev, next))
        {
            return prev > next ? prevDelta : nextDelta;
        }
        float r = (target - prev) / (next - prev);
        return prevDelta + (r * (nextDelta - prevDelta));
    }

    private static int NextIndex(int i, int start, int end) => i >= end ? start : i + 1;

    public static bool ApplyDeltasToPoints(Font font, uint gid, ReadOnlySpan<int> coords, List<ContourPoint> pointList, int first, bool phantomOnly)
    {
        long budget = Glyf.GlyphBudget;
        return ApplyDeltasToPoints(font, gid, coords, pointList, first, phantomOnly, ref budget);
    }

    /// <summary><c>apply_deltas_to_points</c> charging <paramref name="budget"/> as HarfBuzz does.</summary>
    public static bool ApplyDeltasToPoints(Font font, uint gid, ReadOnlySpan<int> coords, List<ContourPoint> pointList, int first, bool phantomOnly, ref long budget)
    {
        // gvar::accelerator_t: glyphCount is the face's glyph count, or 0 when the sanitizer rejected gvar.
        ReadOnlySpan<byte> t = font.Face.Ot.Gvar;
        int glyphCount = t.IsEmpty ? 0 : font.Face.GlyphCount;
        if (gid >= glyphCount)
        {
            return true;
        }
        int axisCount = R.U16(t, 4);
        // GVAR: 24-bit glyph count in the header and 24-bit serialized-data offsets in GlyphVariationData.
        int w = font.Face.Ot.GvarWide ? 1 : 0;
        ReadOnlySpan<byte> data = GlyphData(t, gid, glyphCount, w);
        if (data.Length < 4 + w)
        {
            return true;
        }
        Span<ContourPoint> points = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pointList)[first..];
        int count = points.Length;
        Scratch scratch = t_scratch ??= new Scratch();
        ReadOnlySpan<byte> sharedTuples = R.From(t, (int)R.U32(t, 8));

        int tupleCount = R.U16(data, 0);
        if (tupleCount == 0)
        {
            return true; // GlyphVariationData::has_data
        }
        int dataOffset = w != 0 ? (int)R.U24(data, 2) : R.U16(data, 2);
        int serialized = dataOffset;
        List<int> sharedIndices = scratch.SharedIndices;
        sharedIndices.Clear();
        // get_tuple_iterator: the shared point numbers (charged as decoded, even when they fail), then
        // the first tuple header must fit.
        // A null data offset is HarfBuzz's Null object, outside the glyph's bytes: the shared point numbers fail to
        // decode there (nothing is applied) and every tuple's serialized data is out of range.
        bool nullData = dataOffset == 0;
        bool hasTuples = (tupleCount & SharedPointNumbers) == 0 || (!nullData && DecompilePoints(data, ref serialized, sharedIndices));
        int sharedCharge = sharedIndices.Count;
        if (!hasTuples && !nullData)
        {
            int q = dataOffset;
            sharedCharge = DeclaredPointCount(data, ref q);
        }
        int tuples = tupleCount & CountMask;
        int h = 4 + w;
        if ((budget -= sharedCharge) < 0)
        {
            return false;
        }
        if (!hasTuples || !TupleHeaderFits(data, h, 0, tuples, axisCount))
        {
            return true;
        }
        int sharedTupleCount = R.U16(t, 6);

        if (scratch.Deltas.Length < count)
        {
            scratch.Deltas = new (float, float, bool)[count];
            scratch.Orig = new ContourPoint[count];
        }
        Span<(float X, float Y, bool Flag)> deltas = scratch.Deltas.AsSpan(0, count);
        int clearFrom = phantomOnly ? Math.Max(0, count - 4) : 0;
        deltas[clearFrom..].Clear();
        bool haveOrig = false;
        bool flush = false;
        bool privatePointsChecked = false, anyPrivatePoints = false;

        // do { ... } while (iterator.move_to_next ()): a header that does not fit ends the tuples.
        for (int k = 0; TupleHeaderFits(data, h, k, tuples, axisCount); k++)
        {
            int size = R.U16(data, h);
            int index = R.U16(data, h + 2);
            int headerLength = 4 + ((index & EmbeddedPeakTuple) != 0 ? axisCount * 2 : 0) + ((index & IntermediateRegion) != 0 ? axisCount * 4 : 0);
            // A shared tuple index past the shared tuples has a zero scalar.
            // ((index + 1) * coord_count > shared_tuples.length): never with no axes.
            bool sharedPeakMissing = (index & EmbeddedPeakTuple) == 0 && ((long)(index & TupleIndexMask) + 1) * axisCount > (long)sharedTupleCount * axisCount;
            ReadOnlySpan<byte> peak = (index & EmbeddedPeakTuple) != 0
                ? data.Slice(h + 4, axisCount * 2)
                : sharedPeakMissing ? default : R.Slice(sharedTuples, (index & TupleIndexMask) * axisCount * 2, axisCount * 2);
            ReadOnlySpan<byte> start = default, end = default;
            bool intermediate = (index & IntermediateRegion) != 0;
            if (intermediate)
            {
                int o = h + 4 + ((index & EmbeddedPeakTuple) != 0 ? axisCount * 2 : 0);
                start = data.Slice(o, axisCount * 2);
                end = data.Slice(o + (axisCount * 2), axisCount * 2);
            }
            int tupleData = serialized;
            int header = h;
            serialized += size;
            h += headerLength;
            // Evaluating a tuple's region walks the axes, whether or not the tuple applies.
            if ((budget -= 1 + axisCount) < 0)
            {
                return false;
            }
            float scalar = sharedPeakMissing ? 0f : Scalar(peak, start, end, intermediate, coords, axisCount);
            if (scalar == 0f)
            {
                continue;
            }
            if ((budget -= phantomOnly && count >= 4 ? 4 : count) < 0)
            {
                return false;
            }
            if (!privatePointsChecked)
            {
                // Whether this or a later tuple has private point numbers (scanned once, from the first tuple
                // that applies): without any, apply-to-all tuples add straight to the points.
                for (int kk = k, hh = header; TupleHeaderFits(data, hh, kk, tuples, axisCount); kk++)
                {
                    int ix = R.U16(data, hh + 2);
                    if ((ix & PrivatePointNumbers) != 0)
                    {
                        anyPrivatePoints = true;
                        break;
                    }
                    hh += 4 + ((ix & EmbeddedPeakTuple) != 0 ? axisCount * 2 : 0) + ((ix & IntermediateRegion) != 0 ? axisCount * 4 : 0);
                }
                privatePointsChecked = true;
            }
            if (nullData || !R.Has(data, tupleData, size))
            {
                return false;
            }
            ReadOnlySpan<byte> d = data[..(tupleData + size)];
            int p = tupleData;
            bool hasPrivate = (index & PrivatePointNumbers) != 0;
            if (hasPrivate && !DecompilePoints(d, ref p, scratch.PrivateIndices))
            {
                return false;
            }
            List<int> indices = hasPrivate ? scratch.PrivateIndices : sharedIndices;
            if ((budget -= indices.Count) < 0)
            {
                return false;
            }
            bool applyToAll = indices.Count == 0;
            int numDeltas = applyToAll ? count : indices.Count;
            int startDeltas = applyToAll && phantomOnly && numDeltas >= 4 ? numDeltas - 4 : 0;
            if (scratch.XDeltas.Length < numDeltas)
            {
                scratch.XDeltas = new float[numDeltas];
                scratch.YDeltas = new float[numDeltas];
            }
            Span<float> xd = scratch.XDeltas.AsSpan(0, numDeltas), yd = scratch.YDeltas.AsSpan(0, numDeltas);
            if (!DecompileDeltas(d, ref p, xd, startDeltas) || !DecompileDeltas(d, ref p, yd, startDeltas))
            {
                return false;
            }
            if (applyToAll && !anyPrivatePoints)
            {
                // decompile_deltas_add_to_points: each tuple's scaled deltas go straight onto the points (the float
                // sums then round as HarfBuzz's do), with no inference and nothing to flush.
                for (int i = startDeltas; i < count; i++)
                {
                    points[i].X += xd[i] * scalar;
                    points[i].Y += yd[i] * scalar;
                }
                continue;
            }

            if (!applyToAll)
            {
                if (!haveOrig && !phantomOnly)
                {
                    points.CopyTo(scratch.Orig);
                    haveOrig = true;
                }
                if (flush)
                {
                    for (int i = clearFrom; i < count; i++)
                    {
                        points[i].X += deltas[i].X;
                        points[i].Y += deltas[i].Y;
                    }
                }
                deltas[clearFrom..].Clear();
            }

            for (int i = applyToAll ? clearFrom : 0; i < numDeltas; i++)
            {
                int pt = applyToAll ? i : indices[i];
                if (pt >= count || (phantomOnly && pt < count - 4))
                {
                    continue;
                }
                ref var delta = ref deltas[pt];
                if (!applyToAll)
                {
                    delta.Flag = true;
                }
                delta.X += scalar == 1f ? xd[i] : xd[i] * scalar;
                delta.Y += scalar == 1f ? yd[i] : yd[i] * scalar;
            }

            // Infer deltas for unreferenced points.
            if (!applyToAll && !phantomOnly)
            {
                ReadOnlySpan<ContourPoint> orig = scratch.Orig.AsSpan(0, count);
                int startPoint = 0, endPoint = 0;
                while (true)
                {
                    while (endPoint < count && !points[endPoint].IsEndPoint)
                    {
                        endPoint++;
                    }
                    if (endPoint == count)
                    {
                        break;
                    }
                    int referenced = 0;
                    for (int i = startPoint; i <= endPoint; i++)
                    {
                        referenced += deltas[i].Flag ? 1 : 0;
                    }
                    int unref = endPoint - startPoint + 1 - referenced;
                    int j = startPoint;
                    if (unref != 0 && unref <= endPoint - startPoint)
                    {
                        while (true)
                        {
                            int i, prev, next;
                            while (true)
                            {
                                i = j;
                                j = NextIndex(i, startPoint, endPoint);
                                if (deltas[i].Flag && !deltas[j].Flag)
                                {
                                    break;
                                }
                            }
                            prev = j = i;
                            while (true)
                            {
                                i = j;
                                j = NextIndex(i, startPoint, endPoint);
                                if (!deltas[i].Flag && deltas[j].Flag)
                                {
                                    break;
                                }
                            }
                            next = j;
                            i = prev;
                            bool done = false;
                            while (true)
                            {
                                i = NextIndex(i, startPoint, endPoint);
                                if (i == next)
                                {
                                    break;
                                }
                                deltas[i].X = InferDelta(orig[i].X, orig[prev].X, orig[next].X, deltas[prev].X, deltas[next].X);
                                deltas[i].Y = InferDelta(orig[i].Y, orig[prev].Y, orig[next].Y, deltas[prev].Y, deltas[next].Y);
                                if (--unref == 0)
                                {
                                    done = true;
                                    break;
                                }
                            }
                            if (done)
                            {
                                break;
                            }
                        }
                    }
                    startPoint = endPoint = endPoint + 1;
                }
            }
            flush = true;
        }
        if (flush)
        {
            for (int i = clearFrom; i < count; i++)
            {
                points[i].X += deltas[i].X;
                points[i].Y += deltas[i].Y;
            }
        }
        return true;
    }
}
