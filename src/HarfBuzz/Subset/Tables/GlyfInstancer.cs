// Port of the instancing half of glyf subsetting: Glyph::compile_bytes_with_deltas, Glyph::get_points with
// points_with_deltas and head_maxp_info (OT/glyf/Glyph.hh), SimpleGlyph::compile_bytes_with_deltas,
// CompositeGlyph::compile_bytes_with_deltas / compile_with_point and glyf::_create_font_for_instancing.
using System.Runtime.InteropServices;
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

internal sealed class GlyfInstancer
{
    private const int PhantomCount = 4;
    private const int MaxNesting = 64; // HB_MAX_NESTING_LEVEL
    private const int MaxGraphEdgeCount = 16384; // HB_MAX_GRAPH_EDGE_COUNT
    private const int MaxPoints = 200000; // HB_GLYF_MAX_POINTS
    private const long BudgetGlyph = 1L << 24; // HB_BUDGET_GLYPH

    private const int FlagOnCurve = 0x01, FlagXShort = 0x02, FlagYShort = 0x04, FlagRepeat = 0x08, FlagXSame = 0x10, FlagYSame = 0x20,
        FlagOverlapSimple = 0x40, FlagCubic = 0x80;

    private readonly SubsetPlan _plan;
    private readonly Font _font;
    private readonly OtFace _ot;
    private readonly int[] _coords;

    private GlyfInstancer(SubsetPlan plan, Font font)
    {
        _plan = plan;
        _font = font;
        _ot = font.Ot;
        _coords = font.Coords.ToArray();
    }

    /// <summary><c>glyf::_create_font_for_instancing</c>.</summary>
    public static GlyfInstancer? Create(SubsetPlan plan)
    {
        Font font = new(plan.Source);
        if (plan.HasAvar2)
        {
            // Under avar2 only the self-contained pins are instanced, at the plan's final coordinates.
            font.SetVariationCoordsNormalized(plan.NormalizedCoords);
        }
        else
        {
            Variation[] vars = new Variation[plan.UserAxesLocation.Count];
            int i = 0;
            foreach (KeyValuePair<uint, AxisRange> kv in plan.UserAxesLocation) vars[i++] = new Variation(new Tag(kv.Key), kv.Value.Middle);
            font.SetVariations(vars);
        }
        return new GlyfInstancer(plan, font);
    }

    private sealed class Walk
    {
        public long Budget;
        public int Edges;
        public readonly List<uint> Path = [];
        public HeadMaxpInfo? Info;

        // hb_decycler_t (scratch.decycler): Floyd's tortoise and hare over the component path, so a cycle is only
        // found once the tortoise reaches a repeated glyph, and the walk goes round it a few times first.
        private int _tortoise = -1;
        private bool _awake;

        /// <summary><c>hb_decycler_node_t</c>'s constructor: a node for the composite being walked.</summary>
        public int Enter()
        {
            _awake = !_awake;
            if (_tortoise < 0) _tortoise = 0;
            else if (_awake) _tortoise++;
            Path.Add(0);
            return Path.Count - 1;
        }

        /// <summary><c>hb_decycler_node_t</c>'s destructor.</summary>
        public void Leave()
        {
            Path.RemoveAt(Path.Count - 1);
            if (Path.Count == 0) _tortoise = -1;
            else if (_awake) _tortoise--;
            _awake = !_awake;
        }

        /// <summary><c>hb_decycler_node_t::visit</c>.</summary>
        public bool Visit(int node, uint gid)
        {
            Path[node] = gid;
            return _tortoise == node || Path[_tortoise] != gid;
        }
        public uint CompositeContours;
        public bool CountCompositeContours;
        public List<ContourPoint>? PointsWithDeltas;
    }

    /// <summary><c>Glyph::compile_bytes_with_deltas</c>.</summary>
    public bool CompileBytesWithDeltas(GlyfGlyph source, ref ReadOnlyMemory<byte> destStart, ref ReadOnlyMemory<byte> destEnd, ref long budget)
    {
        SubsetPlan plan = _plan;
        uint gid = source.Gid;
        GlyfGlyphType type = source.Type;
        bool notdefWithoutOutline = gid == 0 && (plan.Flags & SubsetFlags.NotdefOutline) == 0;
        Walk walk = new() { Budget = budget };
        if (!(type == GlyfGlyphType.Empty || notdefWithoutOutline))
        {
            walk.Info = plan.HeadMaxpInfo;
            walk.CountCompositeContours = true;
        }
        List<ContourPoint> allPoints = [];
        List<ContourPoint> pointsWithDeltas = [];
        walk.PointsWithDeltas = pointsWithDeltas;
        byte[]? topFlags = null;
        bool ok = GetPoints(source.Bytes.Span, gid, source.Extended, allPoints, walk, 0, ref topFlags);
        budget = walk.Budget;
        if (!ok) return false;

        if (notdefWithoutOutline)
        {
            type = GlyfGlyphType.Empty;
            destStart = ReadOnlyMemory<byte>.Empty;
            destEnd = ReadOnlyMemory<byte>.Empty;
        }

        ReadOnlySpan<byte> bytes = source.Bytes.Span;
        bool noHinting = (plan.Flags & SubsetFlags.NoHinting) != 0;
        switch (type)
        {
            case GlyfGlyphType.Composite:
                if (!CompileComposite(destStart.Span, source.Extended, pointsWithDeltas, out destEnd)) return false;
                break;
            case GlyfGlyphType.Simple:
                destEnd = CompileSimple(bytes, allPoints, topFlags, noHinting);
                break;
            default:
                destStart = ReadOnlyMemory<byte>.Empty;
                destEnd = ReadOnlyMemory<byte>.Empty;
                // Zero-contour glyphs may carry instructions for phantom points.
                if (!noHinting && bytes.Length >= 10 && R.I16(bytes, 0) == 0 && bytes.Length >= 12)
                {
                    int length = R.U16(bytes, 10);
                    if (length != 0)
                    {
                        length = Math.Min(bytes.Length, 10 + 2 + length);
                        destStart = bytes[..length].ToArray();
                    }
                }
                break;
        }

        CompileHeaderBytes(source, type, allPoints, ref destStart);
        return true;
    }

    /// <summary><c>Glyph::get_points</c> with <c>shift_points_hori</c>, <c>use_my_metrics</c> and <c>phantom_only</c> false.</summary>
    private bool GetPoints(ReadOnlySpan<byte> g, uint gid, bool extended, List<ContourPoint> all, Walk walk, int depth, ref byte[]? topFlags)
    {
        if (depth > MaxNesting || walk.Edges > MaxGraphEdgeCount) return false;
        walk.Edges++;
        if ((walk.Budget -= 16) < 0) return false;
        if (walk.Info is not null) walk.Info.MaxComponentDepth = Math.Max(walk.Info.MaxComponentDepth, (uint)depth);

        ReadOnlySpan<int> coords = _coords;
        if (depth == 0 && (walk.Budget -= coords.Length) < 0) return false;
        if (!coords.ContainsAnyExcept(0)) coords = default;

        bool hasHeader = g.Length >= 10;
        int numContours = hasHeader ? R.I16(g, 0) : 0;
        GlyfGlyphType type = numContours > 0 ? GlyfGlyphType.Simple : numContours <= -1 ? GlyfGlyphType.Composite : GlyfGlyphType.Empty;
        int xMin = hasHeader ? R.I16(g, 2) : 0, yMax = hasHeader ? R.I16(g, 8) : 0;

        List<ContourPoint> points = type == GlyfGlyphType.Simple ? all : [];
        int oldLength = points.Count;
        List<Glyf.Component>? components = null;
        switch (type)
        {
            case GlyfGlyphType.Simple:
                if (depth == 0 && walk.Info is not null) walk.Info.MaxContours = Math.Max(walk.Info.MaxContours, (uint)numContours);
                if (depth > 0 && walk.CountCompositeContours) walk.CompositeContours += (uint)numContours;
                byte[]? flags = ReadSimple(g, numContours, extended, all, ref walk.Budget);
                if (flags is null) return false;
                if (depth == 0) topFlags = flags;
                break;
            case GlyfGlyphType.Composite:
                components = Glyf.Components(g, extended);
                foreach (Glyf.Component item in components)
                {
                    if ((walk.Budget -= 16) < 0) return false;
                    points.Add(new ContourPoint { X = item.Trans.X, Y = item.Trans.Y, IsEndPoint = true });
                }
                break;
        }

        // Phantom points.
        int lsb = 0;
        _ot.Hmtx.TryGetLeadingBearing(gid, ref lsb);
        int hDelta = xMin - lsb;
        int tsb = 0;
        _ot.Vmtx.TryGetLeadingBearing(gid, ref tsb);
        int vOrig = yMax + tsb;
        int hAdv = _ot.Hmtx.GetAdvance(gid);
        int vAdv = _ot.Vmtx.GetAdvance(gid);
        int phantomBase = points.Count;
        points.Add(new ContourPoint { X = hDelta });
        points.Add(new ContourPoint { X = hAdv + hDelta });
        points.Add(new ContourPoint { Y = vOrig });
        points.Add(new ContourPoint { Y = vOrig - vAdv });

        if (!coords.IsEmpty)
        {
            if (!Gvar.ApplyDeltasToPoints(_font, gid, coords, points, oldLength, false, ref walk.Budget)) return false;
        }

        if (walk.PointsWithDeltas is not null && depth == 0 && type == GlyfGlyphType.Composite)
        {
            walk.PointsWithDeltas.Clear();
            walk.PointsWithDeltas.AddRange(points);
        }

        switch (type)
        {
            case GlyfGlyphType.Simple:
                if (depth == 0 && walk.Info is not null)
                    walk.Info.MaxPoints = Math.Max(walk.Info.MaxPoints, (uint)(all.Count - oldLength - PhantomCount));
                break;
            case GlyfGlyphType.Composite:
            {
                int startPoint = all.Count;
                ContourPoint[] phantoms = [points[phantomBase], points[phantomBase + 1], points[phantomBase + 2], points[phantomBase + 3]];
                int compIndex = 0;
                int node = walk.Enter();
                foreach (Glyf.Component item in components!)
                {
                    if (!walk.Visit(node, item.Glyph))
                    {
                        compIndex++;
                        continue;
                    }
                    int oldCount = all.Count;
                    ReadOnlySpan<byte> child = _ot.GlyphData(item.Glyph, out bool valid);
                    uint childGid = valid ? item.Glyph : uint.MaxValue;
                    byte[]? unused = null;
                    if (!GetPoints(child, childGid, extended, all, walk, depth + 1, ref unused))
                    {
                        walk.Leave();
                        return false;
                    }
                    int compLen = all.Count - oldCount;
                    if ((walk.Budget -= compLen) < 0)
                    {
                        walk.Leave();
                        return false;
                    }
                    Span<ContourPoint> span = CollectionsMarshal.AsSpan(all).Slice(oldCount, compLen);
                    ContourPoint trans = points[compIndex];
                    bool scaledOffsets = (item.Flags & (GlyfComponent.ScaledComponentOffset | GlyfComponent.UnscaledComponentOffset)) ==
                                         GlyfComponent.ScaledComponentOffset;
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
                    if ((item.Flags & GlyfComponent.ArgsAreXyValues) == 0)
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
                    all.RemoveRange(all.Count - PhantomCount, PhantomCount);
                    if (all.Count > MaxPoints)
                    {
                        walk.Leave();
                        return false;
                    }
                    compIndex++;
                }
                walk.Leave();
                if (walk.Info is not null && depth == 0)
                {
                    if (walk.CountCompositeContours)
                        walk.Info.MaxCompositeContours = Math.Max(walk.Info.MaxCompositeContours, walk.CompositeContours);
                    walk.Info.MaxCompositePoints = Math.Max(walk.Info.MaxCompositePoints, (uint)all.Count);
                    walk.Info.MaxComponentElements = Math.Max(walk.Info.MaxComponentElements, (uint)compIndex);
                }
                all.AddRange(phantoms);
                break;
            }
            default:
                all.AddRange(points);
                break;
        }
        return true;
    }

    /// <summary><c>Glyph::get_all_points_without_var</c>: the points (or component offsets) and the phantom points.</summary>
    public static bool GetAllPointsWithoutVar(OtFace ot, GlyfGlyph glyph, List<ContourPoint> points)
    {
        ReadOnlySpan<byte> g = glyph.Bytes.Span;
        bool hasHeader = g.Length >= 10;
        int numContours = hasHeader ? R.I16(g, 0) : 0;
        switch (glyph.Type)
        {
            case GlyfGlyphType.Simple:
            {
                long budget = long.MaxValue;
                if (ReadSimple(g, numContours, glyph.Extended, points, ref budget) is null) return false;
                break;
            }
            case GlyfGlyphType.Composite:
                foreach (Glyf.Component item in Glyf.Components(g, glyph.Extended))
                    points.Add(new ContourPoint { X = item.Trans.X, Y = item.Trans.Y, IsEndPoint = true });
                break;
        }
        uint gid = glyph.Gid;
        int lsb = 0;
        ot.Hmtx.TryGetLeadingBearing(gid, ref lsb);
        int xMin = hasHeader ? R.I16(g, 2) : 0, yMax = hasHeader ? R.I16(g, 8) : 0;
        int hDelta = xMin - lsb;
        int tsb = 0;
        ot.Vmtx.TryGetLeadingBearing(gid, ref tsb);
        int vOrig = yMax + tsb;
        int hAdv = ot.Hmtx.GetAdvance(gid);
        int vAdv = ot.Vmtx.GetAdvance(gid);
        points.Add(new ContourPoint { X = hDelta });
        points.Add(new ContourPoint { X = hAdv + hDelta });
        points.Add(new ContourPoint { Y = vOrig });
        points.Add(new ContourPoint { Y = vOrig - vAdv });
        return true;
    }

    /// <summary><c>SimpleGlyph::get_contour_points</c> (the library's): appends the points; returns their flags (null on failure).</summary>
    private static byte[]? ReadSimple(ReadOnlySpan<byte> g, int numContours, bool extended, List<ContourPoint> points, ref long budget) =>
        Glyf.ReadSimple(g, numContours, points, phantomOnly: false, extended, ref budget, keepFlags: true, out byte[]? flags) ? flags : null;

    private static void W16(Span<byte> o, int p, ushort v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(o[p..], v);

    private static int ClampToInt16(float v)
    {
        float r = HbMath.RoundF(v);
        return r >= short.MaxValue ? short.MaxValue : r <= short.MinValue ? short.MinValue : (int)r;
    }

    private static int ClampToInt(float v)
    {
        float r = HbMath.RoundF(v);
        return r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : (int)r;
    }

    /// <summary><c>SimpleGlyph::compile_bytes_with_deltas</c>: the glyph after its header.</summary>
    private static ReadOnlyMemory<byte> CompileSimple(ReadOnlySpan<byte> bytes, List<ContourPoint> allPoints, byte[]? flagsIn, bool noHinting)
    {
        int numContours = R.I16(bytes, 0);
        if (numContours == 0 || allPoints.Count <= PhantomCount) return ReadOnlyMemory<byte>.Empty;
        int numPoints = allPoints.Count - PhantomCount;
        List<byte> flags = new(numPoints), xs = new(2 * numPoints), ys = new(2 * numPoints);
        int lastFlag = 255, repeat = 0, prevX = 0, prevY = 0;
        for (int i = 0; i < numPoints; i++)
        {
            int flag = flagsIn is not null && i < flagsIn.Length ? flagsIn[i] : 0;
            flag &= FlagOnCurve | FlagOverlapSimple | FlagCubic;
            int curX = ClampToInt16(allPoints[i].X);
            int curY = ClampToInt16(allPoints[i].Y);
            EncodeCoord(curX - prevX, ref flag, FlagXShort, FlagXSame, xs);
            EncodeCoord(curY - prevY, ref flag, FlagYShort, FlagYSame, ys);
            // encode_flag
            if (flag == lastFlag && repeat != 255)
            {
                repeat++;
                if (repeat == 1)
                {
                    flags.Add((byte)flag);
                }
                else
                {
                    flags[^2] = (byte)(flag | FlagRepeat);
                    flags[^1] = (byte)repeat;
                }
            }
            else
            {
                repeat = 0;
                flags.Add((byte)flag);
            }
            prevX = curX;
            prevY = curY;
            lastFlag = flag;
        }

        int lenBeforeInstrs = (2 * numContours) + 2;
        int lenInstrs = R.U16(bytes, 10 + (2 * numContours));
        int total = lenBeforeInstrs + flags.Count + xs.Count + ys.Count + (noHinting ? 0 : lenInstrs);
        byte[] o = new byte[total];
        int p = 0;
        bytes.Slice(10, lenBeforeInstrs).CopyTo(o);
        p += lenBeforeInstrs;
        if (!noHinting)
        {
            bytes.Slice(10 + lenBeforeInstrs, lenInstrs).CopyTo(o.AsSpan(p));
            p += lenInstrs;
        }
        CollectionsMarshal.AsSpan(flags).CopyTo(o.AsSpan(p));
        p += flags.Count;
        CollectionsMarshal.AsSpan(xs).CopyTo(o.AsSpan(p));
        p += xs.Count;
        CollectionsMarshal.AsSpan(ys).CopyTo(o.AsSpan(p));
        return o;
    }

    private static void EncodeCoord(int value, ref int flag, int shortFlag, int sameFlag, List<byte> coords)
    {
        if (value == 0)
        {
            flag |= sameFlag;
        }
        else if (value >= -255 && value <= 255)
        {
            flag |= shortFlag;
            if (value > 0) flag |= sameFlag;
            else value = -value;
            coords.Add((byte)value);
        }
        else
        {
            short val = (short)value;
            coords.Add((byte)(val >> 8));
            coords.Add((byte)(val & 0xFF));
        }
    }

    /// <summary><c>CompositeGlyph::compile_bytes_with_deltas</c>: the component records after the header.</summary>
    private static bool CompileComposite(ReadOnlySpan<byte> source, bool extended, List<ContourPoint> pointsWithDeltas, out ReadOnlyMemory<byte> dest)
    {
        dest = ReadOnlyMemory<byte>.Empty;
        if (source.Length <= 10 || R.I16(source, 0) != -1) return true;
        int sourceLen = source.Length - 10;
        byte[] o = new byte[sourceLen * 2];
        int p = 0, i = 0, sourceCompLen = 0;
        ReadOnlySpan<byte> c = source[10..];
        int pos = 0;
        while (true)
        {
            if (!R.Has(c, pos, 4)) break;
            ushort flags = R.U16(c, pos);
            int compLen = GlyfComponent.GetSize(flags, extended);
            if (!R.Has(c, pos, compLen)) break;
            if (i >= pointsWithDeltas.Count - PhantomCount) return false;
            ReadOnlySpan<byte> comp = c.Slice(pos, compLen);
            if ((flags & GlyfComponent.ArgsAreXyValues) == 0)
            {
                comp.CopyTo(o.AsSpan(p));
                p += compLen;
            }
            else
            {
                p += CompileWithPoint(comp, flags, extended, pointsWithDeltas[i], o.AsSpan(p));
            }
            i++;
            sourceCompLen += compLen;
            pos += compLen;
            if ((flags & GlyfComponent.MoreComponents) == 0 || i > 65535) break;
        }
        if (sourceLen > sourceCompLen)
        {
            int instrLen = sourceLen - sourceCompLen;
            c.Slice(sourceCompLen, instrLen).CopyTo(o.AsSpan(p));
            p += instrLen;
        }
        dest = o.AsMemory(0, p);
        return true;
    }

    private static int CompileWithPoint(ReadOnlySpan<byte> comp, ushort flags, bool extended, ContourPoint point, Span<byte> o)
    {
        int lenBeforeVal = extended && (flags & GlyfComponent.GidIs24Bit) != 0 ? 5 : 4;
        int len = comp.Length;
        int newX = ClampToInt16(point.X);
        int newY = ClampToInt16(point.Y);
        if ((flags & GlyfComponent.Arg1And2AreWords) != 0)
        {
            comp.CopyTo(o);
            W16(o, lenBeforeVal, (ushort)(short)newX);
            W16(o, lenBeforeVal + 2, (ushort)(short)newY);
            return len;
        }
        if (newX <= 127 && newX >= -128 && newY <= 127 && newY >= -128)
        {
            comp.CopyTo(o);
            o[lenBeforeVal] = (byte)(sbyte)newX;
            o[lenBeforeVal + 1] = (byte)(sbyte)newY;
            return len;
        }
        // An int8 overflow: switch to 16-bit arguments.
        comp[..lenBeforeVal].CopyTo(o);
        W16(o, 0, (ushort)(flags | GlyfComponent.Arg1And2AreWords));
        W16(o, lenBeforeVal, (ushort)(short)newX);
        W16(o, lenBeforeVal + 2, (ushort)(short)newY);
        comp[(lenBeforeVal + 2)..].CopyTo(o[(lenBeforeVal + 4)..]);
        return len + 2;
    }

    /// <summary><c>Glyph::compile_header_bytes</c> and <c>update_mtx</c>.</summary>
    private void CompileHeaderBytes(GlyfGlyph source, GlyfGlyphType type, List<ContourPoint> allPoints, ref ReadOnlyMemory<byte> destStart)
    {
        SubsetPlan plan = _plan;
        bool header = type != GlyfGlyphType.Empty && allPoints.Count >= PhantomCount;
        float xMin = 0, xMax = 0, yMin = 0, yMax = 0;
        if (allPoints.Count > PhantomCount)
        {
            xMin = xMax = allPoints[0].X;
            yMin = yMax = allPoints[0].Y;
            int count = allPoints.Count - PhantomCount;
            for (int i = 1; i < count; i++)
            {
                float x = allPoints[i].X, y = allPoints[i].Y;
                xMin = Math.Min(xMin, x);
                xMax = Math.Max(xMax, x);
                yMin = Math.Min(yMin, y);
                yMax = Math.Max(yMax, y);
            }
        }
        int rxMin = (int)Math.Clamp(HbMath.RoundF(xMin), -32768f, 32767f);
        int rxMax = (int)Math.Clamp(HbMath.RoundF(xMax), -32768f, 32767f);
        int ryMin = (int)Math.Clamp(HbMath.RoundF(yMin), -32768f, 32767f);
        int ryMax = (int)Math.Clamp(HbMath.RoundF(yMax), -32768f, 32767f);

        UpdateMtx(source.Gid, type, rxMin, rxMax, ryMin, ryMax, allPoints);

        if (type != GlyfGlyphType.Empty)
        {
            HeadMaxpInfo info = plan.HeadMaxpInfo;
            info.XMin = Math.Min(info.XMin, rxMin);
            info.YMin = Math.Min(info.YMin, ryMin);
            info.XMax = Math.Max(info.XMax, rxMax);
            info.YMax = Math.Max(info.YMax, ryMax);
        }
        if (!header) return;

        byte[] h = new byte[10];
        W16(h, 0, (ushort)source.NumberOfContours);
        W16(h, 2, (ushort)(short)rxMin);
        W16(h, 4, (ushort)(short)ryMin);
        W16(h, 6, (ushort)(short)rxMax);
        W16(h, 8, (ushort)(short)ryMax);
        destStart = h;
    }

    private void UpdateMtx(uint gid, GlyfGlyphType type, int xMin, int xMax, int yMin, int yMax, List<ContourPoint> allPoints)
    {
        SubsetPlan plan = _plan;
        if (!plan.NewGidForOldGid(gid, out uint newGid)) return;
        if (type != GlyfGlyphType.Empty)
        {
            plan.BoundsWidthVec[newGid] = (uint)(xMax - xMin);
            plan.BoundsHeightVec[newGid] = (uint)(yMax - yMin);
        }
        int len = allPoints.Count;
        float leftSideX = allPoints[len - 4].X;
        float rightSideX = allPoints[len - 3].X;
        float topSideY = allPoints[len - 2].Y;
        float bottomSideY = allPoints[len - 1].Y;

        int horiAw = ClampToInt(rightSideX - leftSideX);
        if (horiAw < 0) horiAw = 0;
        int lsb = ClampToInt(xMin - leftSideX);
        plan.HmtxMap[newGid] = ((uint)horiAw, lsb);
        if (type != GlyfGlyphType.Empty && lsb != xMin) plan.HeadMaxpInfo.AllXMinIsLsb = false;

        int vertAw = ClampToInt(topSideY - bottomSideY);
        if (vertAw < 0) vertAw = 0;
        int tsb = ClampToInt(topSideY - yMax);
        plan.VmtxMap[newGid] = ((uint)vertAw, tsb);
    }
}
