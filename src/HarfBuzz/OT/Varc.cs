// Port of OT/Var/VARC/{VARC.hh,VARC.cc,coord-setter.hh} (variable composites) with the
// MultiItemVariationStore, SparseVarRegionList, TupleList and TupleValues decoding of
// hb-ot-layout-common.hh / hb-open-type.hh that it uses.
// https://github.com/harfbuzz/boring-expansion-spec/blob/main/VARC.md
using System.Buffers;
using HarfBuzz.OT.Layout;
using HarfBuzz.OT.Var;

namespace HarfBuzz.OT;

internal static class Varc
{
    private const int MaxNestingLevel = 64; // HB_MAX_NESTING_LEVEL
    private const int MaxGraphEdgeCount = 16384; // HB_MAX_GRAPH_EDGE_COUNT
    private const long GlyphBudget = 1L << 24; // HB_BUDGET_GLYPH
    private const int MaxAxes = 4096; // HB_VAR_COMPOSITE_MAX_AXES
    private const uint NoVariation = 0xFFFFFFFF;
    private const uint NotCovered = 0xFFFFFFFF;

    [Flags]
    private enum ComponentFlags : uint
    {
        ResetUnspecifiedAxes = 1u << 0,
        HaveAxes = 1u << 1,
        AxisValuesHaveVariation = 1u << 2,
        TransformHasVariation = 1u << 3,
        HaveTranslateX = 1u << 4,
        HaveTranslateY = 1u << 5,
        HaveRotation = 1u << 6,
        HaveCondition = 1u << 7,
        HaveScaleX = 1u << 8,
        HaveScaleY = 1u << 9,
        HaveTCenterX = 1u << 10,
        HaveTCenterY = 1u << 11,
        GidIs24Bit = 1u << 12,
        HaveSkewX = 1u << 13,
        HaveSkewY = 1u << 14,
        ReservedMask = ~((1u << 15) - 1),
    }

    // The transform components in record order: flag and fraction bits (FWORD 0, F4DOT12 12, F6DOT10 10).
    private static ReadOnlySpan<byte> TransformShifts => [0, 0, 12, 10, 10, 12, 12, 0, 0];

    private static ComponentFlags TransformFlag(int i) => i switch
    {
        0 => ComponentFlags.HaveTranslateX,
        1 => ComponentFlags.HaveTranslateY,
        2 => ComponentFlags.HaveRotation,
        3 => ComponentFlags.HaveScaleX,
        4 => ComponentFlags.HaveScaleY,
        5 => ComponentFlags.HaveSkewX,
        6 => ComponentFlags.HaveSkewY,
        7 => ComponentFlags.HaveTCenterX,
        _ => ComponentFlags.HaveTCenterY,
    };

    /// <summary>
    /// <c>VARC::sanitize</c>: version 1.x, then the coverage, the MultiItemVariationStore, the condition list, the
    /// axis-indices TupleList and the glyph records' CFF2Index (the records themselves are decoded with checks).
    /// </summary>
    public static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        return c.CheckStruct(0, 4) && c.U16(0) == 1
            && LayoutSanitize.Offset32(ref c, 4, 0, static (ref Sanitizer c, long p) => LayoutSanitize.Coverage(ref c, p))
            && LayoutSanitize.Offset32(ref c, 8, 0, static (ref Sanitizer c, long p) => SanitizeMultiItemVariationStore(ref c, p))
            && LayoutSanitize.Offset32(ref c, 12, 0, static (ref Sanitizer c, long p) => SanitizeConditionList(ref c, p))
            && LayoutSanitize.Offset32(ref c, 16, 0, static (ref Sanitizer c, long p) => SanitizeCff2Index(ref c, p))
            && LayoutSanitize.Offset32(ref c, 20, 0, static (ref Sanitizer c, long p) => SanitizeCff2Index(ref c, p));
    }

    /// <summary><c>MultiItemVariationStore::sanitize</c>: format 1, the SparseVarRegionList and every MultiVarData.</summary>
    private static bool SanitizeMultiItemVariationStore(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 8) && c.U16(p) == 1
        && LayoutSanitize.Offset32(ref c, p + 2, p, static (ref Sanitizer c, long list) =>
            // SparseVarRegionList: Array32Of<Offset32To<SparseVariationRegion>>.
            Offset32Array32(ref c, list, list, static (ref Sanitizer c, long region) =>
                // SparseVariationRegion: Array16Of<Offset32To<SparseVarRegionAxis>> (8-byte axis records).
                LayoutSanitize.Offset32Array16(ref c, region, region, static (ref Sanitizer c, long axis) => c.CheckStruct(axis, 8))))
        && LayoutSanitize.Offset32Array16(ref c, p + 6, p, static (ref Sanitizer c, long data) =>
            // MultiVarData: format 1, regionIndices, then the Offset32To<TupleList> of its delta sets.
            c.CheckStruct(data, 1) && c.U8(data) == 1
            && LayoutSanitize.Array16(ref c, data + 1, 2)
            && LayoutSanitize.Offset32(ref c, data + 3 + (c.U16(data + 1) * 2L), data, static (ref Sanitizer c, long d) => SanitizeCff2Index(ref c, d)));

    /// <summary><c>ConditionList::sanitize</c>: <c>Array32OfOffset32To&lt;Condition&gt;</c>.</summary>
    private static bool SanitizeConditionList(ref Sanitizer c, long p) =>
        Offset32Array32(ref c, p, p, static (ref Sanitizer c, long cd) => LayoutSanitize.Condition(ref c, cd));

    private static bool Offset32Array32(ref Sanitizer c, long p, long @base, LayoutSanitize.Check check)
    {
        if (!LayoutSanitize.Array32(ref c, p, 4))
        {
            return false;
        }
        uint count = c.U32(p);
        for (uint i = 0; i < count; i++)
        {
            if (!LayoutSanitize.Offset32(ref c, p + 4 + (i * 4L), @base, check))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>CFFIndex&lt;HBUINT32&gt;::sanitize</c> (CFF2Index, TupleList).</summary>
    private static bool SanitizeCff2Index(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 4))
        {
            return false;
        }
        uint count = c.U32(p);
        if (count == 0)
        {
            return true;
        }
        if (count == uint.MaxValue || !c.CheckStruct(p + 4, 1))
        {
            return false;
        }
        int offSize = c.U8(p + 4);
        if (offSize is < 1 or > 4 || !c.CheckArray(p + 5, count + 1L, offSize))
        {
            return false;
        }
        long last = p + 5 + ((long)offSize * count);
        uint lastOffset = offSize switch
        {
            1 => c.U8(last),
            2 => c.U16(last),
            3 => c.U24(last),
            _ => c.U32(last),
        };
        // data_base () is one byte before the data: offsets are 1-based.
        return c.CheckRange(p + 4 + ((long)offSize * (count + 1L)), lastOffset);
    }

    /// <summary><c>VARC::has_data</c> of the sanitized table: version 1.</summary>
    private static bool HasData(ReadOnlySpan<byte> t) => t.Length >= 24 && R.U16(t, 0) == 1;

    private interface ILeaf
    {
        /// <summary>Draws or measures a non-composite glyph; false when it has no outline.</summary>
        bool Leaf<TSink>(scoped ref Context c, ref TSink sink, uint glyph, scoped ReadOnlySpan<int> coords, scoped in PaintTransform transform)
            where TSink : IGlyphOutlineSink;
    }

    private ref struct Context
    {
        public Font Font;
        public ReadOnlySpan<byte> T;
        public long Budget;
        public int EdgesLeft;
        public int DepthLeft;
        public Color.Colr.Decycler Decycler;

        public bool Spend(long cost, long mult = 1)
        {
            Budget -= cost * mult;
            return Budget >= 0;
        }
    }

    /// <summary><c>VARC::accelerator_t::get_path</c>; false when the font has no VARC data or the glyph no outline.</summary>
    public static bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform)
        where TSink : IGlyphOutlineSink
    {
        long budget = GlyphBudget;
        return Draw(font, glyph, ref sink, transform, ref budget);
    }

    /// <summary>
    /// <c>VARC::get_path</c>: the context's budget is the draw session's, shared by the VARC records and
    /// every glyf, CFF2 and CFF leaf.
    /// </summary>
    public static bool Draw<TSink>(Font font, uint glyph, ref TSink sink, in OutlineTransform transform, ref long budget)
        where TSink : IGlyphOutlineSink
    {
        ReadOnlySpan<byte> t = font.Ot.Varc;
        if (!HasData(t))
        {
            return false;
        }
        uint[] pathArray = ArrayPool<uint>.Shared.Rent(MaxNestingLevel + 2);
        Span<uint> path = pathArray.AsSpan(0, MaxNestingLevel + 2);
        path.Clear();
        var c = new Context
        {
            Font = font,
            T = t,
            Budget = budget,
            EdgesLeft = MaxGraphEdgeCount,
            DepthLeft = MaxNestingLevel,
            Decycler = new Color.Colr.Decycler(path),
        };
        var leaf = new DrawLeaf(transform);
        long startBudget = budget;
        try
        {
            return GetPathAt(ref c, ref leaf, ref sink, glyph, font.Coords, PaintTransform.Identity, NotCovered);
        }
        finally
        {
            // The session's budget is live: the outline sink may have charged it meanwhile (hb-raster's
            // flattening does), so apply what the records and leaves spent rather than overwrite it.
            budget += c.Budget - startBudget;
            ArrayPool<uint>.Shared.Return(pathArray);
        }
    }

    /// <summary><c>VARC::accelerator_t::get_extents</c>.</summary>
    public static bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents)
    {
        extents = default;
        ReadOnlySpan<byte> t = font.Ot.Varc;
        if (!HasData(t))
        {
            return false;
        }
        uint[] pathArray = ArrayPool<uint>.Shared.Rent(MaxNestingLevel + 2);
        Span<uint> path = pathArray.AsSpan(0, MaxNestingLevel + 2);
        path.Clear();
        var c = new Context
        {
            Font = font,
            T = t,
            Budget = GlyphBudget,
            EdgesLeft = MaxGraphEdgeCount,
            DepthLeft = MaxNestingLevel,
            Decycler = new Color.Colr.Decycler(path),
        };
        var leaf = new ExtentsLeaf { Extents = HbExtents.Void };
        var unused = new BoundsSink();
        bool ret = GetPathAt(ref c, ref leaf, ref unused, glyph, font.Coords, PaintTransform.Identity, NotCovered);
        ArrayPool<uint>.Shared.Return(pathArray);
        if (ret)
        {
            extents = ToGlyphExtents(leaf.Extents, font.XScale < 0, font.YScale < 0);
        }
        return ret;
    }

    /// <summary><c>hb_extents_t::to_glyph_extents (xneg, yneg)</c>.</summary>
    private static GlyphExtents ToGlyphExtents(in HbExtents e, bool xneg, bool yneg)
    {
        if (e.IsVoid)
        {
            return default;
        }
        double x0 = Math.Round((double)e.XMin, MidpointRounding.AwayFromZero);
        double y0 = Math.Round((double)e.YMin, MidpointRounding.AwayFromZero);
        double x1 = Math.Round((double)e.XMax, MidpointRounding.AwayFromZero);
        double y1 = Math.Round((double)e.YMax, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(x0) || !double.IsFinite(y0) || !double.IsFinite(x1) || !double.IsFinite(y1))
        {
            return default;
        }
        static int Clamp(double v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);
        return new GlyphExtents(Clamp(xneg ? x1 : x0), Clamp(yneg ? y0 : y1), Clamp(xneg ? x0 - x1 : x1 - x0), Clamp(yneg ? y1 - y0 : y0 - y1));
    }

    /// <summary>The leaf transform: the component transform with its translation scaled by the font.</summary>
    private static PaintTransform LeafTransform(Font font, in PaintTransform t) =>
        t with { X0 = t.X0 * font.XMultF, Y0 = t.Y0 * font.YMultF };

    private readonly struct DrawLeaf(OutlineTransform transform) : ILeaf
    {
        private readonly OutlineTransform _transform = transform;

        public bool Leaf<TSink>(scoped ref Context c, ref TSink sink, uint glyph, scoped ReadOnlySpan<int> coords, scoped in PaintTransform transform)
            where TSink : IGlyphOutlineSink
        {
            // Out of budget: draw nothing, but signal success so remaining leaves are skipped.
            if (!c.Spend(1))
            {
                return true;
            }
            Font font = c.Font;
            PaintTransform l = LeafTransform(font, transform);
            // The leaf is drawn scaled by the font, then transformed point by point (hb_transforming_pen, skipped
            // for an identity transform), in that order so the float results are HarfBuzz's.
            if (l == PaintTransform.Identity)
            {
                return DrawOutline(c.Font, glyph, ref sink, coords, ref c.Budget);
            }
            var pen = new TransformingPen<TSink>(l, sink);
            bool ret = DrawOutline(c.Font, glyph, ref pen, coords, ref c.Budget);
            sink = pen.Inner;
            return ret;
        }

        private readonly bool DrawOutline<TOut>(Font font, uint glyph, ref TOut sink, scoped ReadOnlySpan<int> coords, ref long budget)
            where TOut : IGlyphOutlineSink
        {
            // Every leaf charges the context's budget (the draw session's).
            if (font.Ot.HasGlyf && Glyf.Draw(font, glyph, ref sink, _transform, coords, ref budget))
            {
                return true;
            }
            if (font.Ot.Cff2.IsValid && font.Ot.Cff2.Draw(font, glyph, ref sink, _transform, coords, ref budget))
            {
                return true;
            }
            // CFF has no variations.
            return font.Ot.Cff1.Draw(glyph, ref sink, _transform, ref budget);
        }
    }

    /// <summary><c>hb_transforming_pen</c>: <c>transform_point</c> (<c>x0 + xx * x + xy * y</c>) on every point.</summary>
    private struct TransformingPen<TSink>(PaintTransform t, TSink inner) : IGlyphOutlineSink
        where TSink : IGlyphOutlineSink
    {
        public TSink Inner = inner;
        private readonly PaintTransform _t = t;

        private readonly float X(float x, float y) => _t.X0 + (_t.XX * x) + (_t.XY * y);

        private readonly float Y(float x, float y) => _t.Y0 + (_t.YX * x) + (_t.YY * y);

        public void MoveTo(float x, float y) => Inner.MoveTo(X(x, y), Y(x, y));

        public void LineTo(float x, float y) => Inner.LineTo(X(x, y), Y(x, y));

        public void QuadraticTo(float cx, float cy, float x, float y) => Inner.QuadraticTo(X(cx, cy), Y(cx, cy), X(x, y), Y(x, y));

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
            Inner.CubicTo(X(c1x, c1y), Y(c1x, c1y), X(c2x, c2y), Y(c2x, c2y), X(x, y), Y(x, y));

        public void Close() => Inner.Close();
    }

    private struct ExtentsLeaf : ILeaf
    {
        public HbExtents Extents;

        public bool Leaf<TSink>(scoped ref Context c, ref TSink sink, uint glyph, scoped ReadOnlySpan<int> coords, scoped in PaintTransform transform)
            where TSink : IGlyphOutlineSink
        {
            if (!c.Spend(1))
            {
                return true;
            }
            Font font = c.Font;
            if (!GlyfExtentsAt(font, glyph, coords, out GlyphExtents e, ref c.Budget) &&
                !(font.Ot.Cff2.IsValid && font.Ot.Cff2.TryGetExtents(font, glyph, out e, coords, ref c.Budget)) &&
                !font.Ot.Cff1.TryGetExtents(font, glyph, out e, ref c.Budget))
            {
                return false;
            }
            // hb_extents_t (const hb_glyph_extents_t &).
            double x0 = e.XBearing, y0 = e.YBearing, x1 = x0 + e.Width, y1 = y0 + e.Height;
            var comp = new HbExtents((float)Math.Min(x0, x1), (float)Math.Min(y0, y1), (float)Math.Max(x0, x1), (float)Math.Max(y0, y1));
            comp.Transform(LeafTransform(font, transform));
            Extents.Union(comp);
            return true;
        }

        /// <summary><c>glyf::get_extents_at</c>: from the points with coordinates, else the glyph header.</summary>
        private static bool GlyfExtentsAt(Font font, uint glyph, ReadOnlySpan<int> coords, out GlyphExtents e, ref long budget)
        {
            e = default;
            OtFace ot = font.Ot;
            if (!ot.HasGlyf || glyph >= ot.GlyfGlyphCount)
            {
                return false;
            }
            if (!coords.IsEmpty)
            {
                return Glyf.TryGetExtentsWithVariations(font, glyph, out e, coords, ref budget);
            }
            if (ot.TryGetGlyfExtents(glyph, out int xb, out int yb, out int w, out int h))
            {
                e = new GlyphExtents(xb, yb, w, h);
                font.ScaleGlyphExtents(ref e);
                return true;
            }
            return false;
        }
    }

    /// <summary><c>VARC::get_path_at</c>.</summary>
    private static bool GetPathAt<TLeaf, TSink>(scoped ref Context c, ref TLeaf leaf, ref TSink sink, uint glyph, scoped ReadOnlySpan<int> coords, scoped in PaintTransform transform, uint parentGlyph)
        where TLeaf : struct, ILeaf
        where TSink : IGlyphOutlineSink =>
        GetPathAt(ref c, ref leaf, ref sink, glyph, coords, transform, parentGlyph, default, hasParentCache: false);

    private const int StaticCacheLength = 128; // hb_scalar_cache_t::STATIC_LENGTH

    /// <summary>
    /// <c>VARC::get_path_at</c>. A covered glyph evaluates its regions through a scalar cache: its
    /// parent's when the coordinates are the same, else a fresh one (<c>varStore.create_cache</c>);
    /// cached regions are not charged again.
    /// </summary>
    private static bool GetPathAt<TLeaf, TSink>(scoped ref Context c, ref TLeaf leaf, ref TSink sink, uint glyph, scoped ReadOnlySpan<int> coords,
        scoped in PaintTransform transform, uint parentGlyph, scoped Span<float> parentCache, bool hasParentCache)
        where TLeaf : struct, ILeaf
        where TSink : IGlyphOutlineSink
    {
        ReadOnlySpan<byte> t = c.T;
        int coverage = (int)R.U32(t, 4);
        int idx = glyph == parentGlyph ? -1 : Coverage.Get(t, coverage, glyph);
        if (idx < 0)
        {
            return leaf.Leaf(ref c, ref sink, glyph, coords, transform);
        }
        // No font needs composites nested this deep, or this many in one glyph: spend the budget.
        if (c.DepthLeft <= 0 || c.EdgesLeft <= 0)
        {
            c.Budget = -1;
            return true;
        }
        c.EdgesLeft--;
        int node = c.Decycler.Enter();
        if (node < 0)
        {
            return true;
        }
        if (c.Decycler.Visit(node, glyph))
        {
            int records = Cff2.IndexOrNull(t, R.U32(t, 20));
            ReadOnlySpan<byte> record = records != 0 ? Cff2.IndexItem(t, records, (uint)idx) : default;
            float[]? rented = null;
            Span<float> cache = parentCache;
            if (!hasParentCache)
            {
                int regionCount = RegionCount(t);
                cache = regionCount <= StaticCacheLength ? stackalloc float[StaticCacheLength] : (rented = ArrayPool<float>.Shared.Rent(regionCount));
                cache = cache[..regionCount];
                cache.Fill(float.NaN);
            }
            while (!record.IsEmpty)
            {
                record = ComponentGetPathAt(ref c, ref leaf, ref sink, glyph, coords, transform, record, cache);
            }
            if (rented is not null)
            {
                ArrayPool<float>.Shared.Return(rented);
            }
        }
        c.Decycler.Leave();
        return true;
    }

    /// <summary>The region count of the VARC variation store (<c>MultiItemVariationStore::create_cache</c>).</summary>
    private static int RegionCount(ReadOnlySpan<byte> t)
    {
        uint store = R.U32(t, 8);
        if (store == 0 || R.U16(t, (int)store) != 1)
        {
            return 0;
        }
        uint regions = R.U32(t, (int)store + 2);
        return regions == 0 ? 0 : (int)Math.Min(R.U32(t, (int)(store + regions)), 1u << 20);
    }

    /// <summary>A decoded VarComponent record (<c>VarComponent::record_t</c>).</summary>
    private ref struct Component
    {
        public ComponentFlags Flags;
        public uint Gid;
        public uint ConditionIndex;
        public uint AxisIndicesIndex;
        public uint AxisValuesVarIdx;
        public uint TransformVarIdx;
        public InlineTransform Transform;
        public int Size;
        public int AxisCount;
    }

    [System.Runtime.CompilerServices.InlineArray(9)]
    private struct InlineTransform
    {
        private float _element0;
    }

    internal static bool ReadUInt32Var(ReadOnlySpan<byte> r, ref int p, out uint value)
    {
        value = 0;
        if (p >= r.Length)
        {
            return false;
        }
        uint b0 = r[p];
        int size = b0 < 0x80 ? 1 : b0 < 0xC0 ? 2 : b0 < 0xE0 ? 3 : b0 < 0xF0 ? 4 : 5;
        if (r.Length - p < size)
        {
            return false;
        }
        value = size switch
        {
            1 => b0,
            2 => ((b0 & 0x3F) << 8) | r[p + 1],
            3 => ((b0 & 0x1F) << 16) | ((uint)r[p + 1] << 8) | r[p + 2],
            4 => ((b0 & 0x0F) << 24) | ((uint)r[p + 1] << 16) | ((uint)r[p + 2] << 8) | r[p + 3],
            _ => ((uint)r[p + 1] << 24) | ((uint)r[p + 2] << 16) | ((uint)r[p + 3] << 8) | r[p + 4],
        };
        p += size;
        return true;
    }

    /// <summary><c>TupleValues::count_values</c>.</summary>
    internal static bool CountTupleValues(ReadOnlySpan<byte> p, out int count)
    {
        count = 0;
        long total = 0;
        int i = 0;
        while (i < p.Length)
        {
            int control = p[i++];
            int run = (control & 0x3F) + 1;
            int width = TupleWidth(control);
            if ((long)(p.Length - i) < (long)run * width)
            {
                return false;
            }
            i += run * width;
            total += run;
            if (total > int.MaxValue)
            {
                return false;
            }
        }
        count = (int)total;
        return true;
    }

    private static int TupleWidth(int control) => (control & 0xC0) switch
    {
        0x80 => 0,
        0x00 => 1,
        0x40 => 2,
        _ => 4,
    };

    /// <summary><c>TupleValues::decompile</c> of exactly <c>values.Length</c> values.</summary>
    internal static bool DecompileTupleValues<T>(ReadOnlySpan<byte> d, ref int p, Span<T> values)
        where T : struct, System.Numerics.INumberBase<T>
    {
        int i = 0, count = values.Length;
        while (i < count)
        {
            if (p >= d.Length)
            {
                return false;
            }
            int control = d[p++];
            int run = (control & 0x3F) + 1;
            int stop = i + run;
            if (stop > count)
            {
                return false;
            }
            int width = TupleWidth(control);
            if (d.Length - p < run * width)
            {
                return false;
            }
            for (; i < stop; i++)
            {
                int v = width switch
                {
                    0 => 0,
                    1 => (sbyte)d[p],
                    2 => (short)((d[p] << 8) | d[p + 1]),
                    _ => (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3],
                };
                p += width;
                values[i] = T.CreateTruncating(v);
            }
        }
        return true;
    }

    /// <summary><c>TupleValues::skip</c>.</summary>
    internal static bool SkipTupleValues(ReadOnlySpan<byte> d, ref int p, int count)
    {
        int seen = 0;
        while (seen < count)
        {
            if (p >= d.Length)
            {
                return false;
            }
            int control = d[p++];
            int run = (control & 0x3F) + 1;
            if (run > count - seen)
            {
                return false;
            }
            int width = TupleWidth(control);
            if (d.Length - p < run * width)
            {
                return false;
            }
            p += run * width;
            seen += run;
        }
        return true;
    }

    /// <summary><c>VarComponent::decompile_record</c>; the axis indices and values go to the given spans when large enough.</summary>
    private static bool DecompileRecord(ReadOnlySpan<byte> t, ReadOnlySpan<byte> r, ref Component d, ref long budget, Span<uint> axisIndices, Span<double> axisValues, bool readAxes)
    {
        int p = 0;
        if (!ReadUInt32Var(r, ref p, out uint flags))
        {
            return false;
        }
        d.Flags = (ComponentFlags)flags;
        if ((d.Flags & ComponentFlags.GidIs24Bit) != 0)
        {
            if (r.Length - p < 3)
            {
                return false;
            }
            d.Gid = (uint)((r[p] << 16) | (r[p + 1] << 8) | r[p + 2]);
            p += 3;
        }
        else
        {
            if (r.Length - p < 2)
            {
                return false;
            }
            d.Gid = (uint)((r[p] << 8) | r[p + 1]);
            p += 2;
        }
        if ((d.Flags & ComponentFlags.HaveCondition) != 0 && !ReadUInt32Var(r, ref p, out d.ConditionIndex))
        {
            return false;
        }
        d.AxisCount = 0;
        if ((d.Flags & ComponentFlags.HaveAxes) != 0)
        {
            if (!ReadUInt32Var(r, ref p, out d.AxisIndicesIndex))
            {
                return false;
            }
            int list = Cff2.IndexOrNull(t, R.U32(t, 16));
            ReadOnlySpan<byte> indices = list != 0 ? Cff2.IndexItem(t, list, d.AxisIndicesIndex) : default;
            // Counting walks the whole encoded list: charge the walk before doing it.
            budget -= indices.Length;
            if (budget < 0 || !CountTupleValues(indices, out int axisCount))
            {
                return false;
            }
            if (axisCount != 0)
            {
                budget -= axisCount;
                if (budget < 0)
                {
                    return false;
                }
            }
            d.AxisCount = axisCount;
            if (readAxes)
            {
                int q = 0;
                if (!DecompileTupleValues(indices, ref q, axisIndices[..axisCount]))
                {
                    return false;
                }
                if (!DecompileTupleValues(r, ref p, axisValues[..axisCount]))
                {
                    return false;
                }
            }
            else if (!SkipTupleValues(r, ref p, axisCount))
            {
                return false;
            }
        }
        d.AxisValuesVarIdx = NoVariation;
        if ((d.Flags & ComponentFlags.AxisValuesHaveVariation) != 0 && !ReadUInt32Var(r, ref p, out d.AxisValuesVarIdx))
        {
            return false;
        }
        d.TransformVarIdx = NoVariation;
        if ((d.Flags & ComponentFlags.TransformHasVariation) != 0 && !ReadUInt32Var(r, ref p, out d.TransformVarIdx))
        {
            return false;
        }
        // hb_transform_decomposed_t defaults: scales 1, the rest 0.
        for (int i = 0; i < 9; i++)
        {
            d.Transform[i] = i is 3 or 4 ? 1 : 0;
        }
        for (int i = 0; i < 9; i++)
        {
            if ((d.Flags & TransformFlag(i)) != 0)
            {
                if (r.Length - p < 2)
                {
                    return false;
                }
                d.Transform[i] = (short)((r[p] << 8) | r[p + 1]);
                p += 2;
            }
        }
        uint reserved = flags & (uint)ComponentFlags.ReservedMask;
        while (reserved != 0)
        {
            if (!ReadUInt32Var(r, ref p, out _))
            {
                return false;
            }
            reserved &= reserved - 1;
        }
        d.Size = p;
        return true;
    }

    /// <summary><c>VarComponent::get_path_at</c>: handles one component; returns the rest of the record.</summary>
    private static ReadOnlySpan<byte> ComponentGetPathAt<TLeaf, TSink>(scoped ref Context c, scoped ref TLeaf leaf, scoped ref TSink sink, uint parentGlyph, scoped ReadOnlySpan<int> coords,
        scoped in PaintTransform totalTransform, ReadOnlySpan<byte> record, scoped Span<float> cache)
        where TLeaf : struct, ILeaf
        where TSink : IGlyphOutlineSink
    {
        if (!c.Spend(4))
        {
            return default;
        }
        ReadOnlySpan<byte> t = c.T;
        var component = default(Component);
        // First pass: the axis count, to size the buffers.
        if (!DecompileRecord(t, record, ref component, ref c.Budget, default, default, readAxes: false))
        {
            return default;
        }
        int axisCount = component.AxisCount;
        uint[] indicesArray = ArrayPool<uint>.Shared.Rent(Math.Max(1, axisCount));
        double[] valuesArray = ArrayPool<double>.Shared.Rent(Math.Max(1, axisCount));
        int[]? coordsArray = null;
        try
        {
            Span<uint> axisIndices = indicesArray.AsSpan(0, axisCount);
            Span<double> axisValues = valuesArray.AsSpan(0, axisCount);
            // The first pass charged the walks already; a second does not charge again.
            long scratchBudget = long.MaxValue;
            if (!DecompileRecord(t, record, ref component, ref scratchBudget, axisIndices, axisValues, readAxes: true))
            {
                return default;
            }
            ComponentFlags flags = component.Flags;
            ReadOnlySpan<byte> rest = record[component.Size..];
            int varStore = (int)R.U32(t, 8);
            int store = varStore != 0 ? varStore : 0;

            bool show = true;
            if ((flags & ComponentFlags.HaveCondition) != 0)
            {
                int list = (int)R.U32(t, 12);
                int condition = 0;
                if (list != 0 && component.ConditionIndex < R.U32(t, list))
                {
                    uint o = R.U32(t, list + 4 + (int)(component.ConditionIndex * 4));
                    condition = o == 0 ? 0 : list + (int)o;
                }
                else
                {
                    // ConditionList::operator[] out of range is the Null Condition, true.
                    condition = 0;
                }
                var deltas = new MultiStoreDeltas(t, store, coords, cache, ref c.Budget);
                show = Conditions.Evaluate(t, condition, coords, ref deltas, 0);
                if (c.Budget < 0)
                {
                    return default;
                }
            }
            if ((flags & ComponentFlags.AxisValuesHaveVariation) != 0 && show)
            {
                MultiItemVariationStore.AddDeltas(t, store, component.AxisValuesVarIdx, coords, axisValues, cache, ref c.Budget);
                if (c.Budget < 0)
                {
                    return default;
                }
            }
            ReadOnlySpan<int> componentCoords = coords;
            if ((flags & ComponentFlags.ResetUnspecifiedAxes) != 0 || coords.Length > MaxAxes)
            {
                componentCoords = c.Font.Coords;
            }
            if (show)
            {
                if (axisCount != 0 && !c.Spend(1, componentCoords.Length))
                {
                    return default;
                }
                if (axisCount != 0)
                {
                    // coord_setter_t: unset axes stay as they are, new ones start at 0.
                    int length = componentCoords.Length;
                    for (int i = 0; i < axisCount; i++)
                    {
                        if (axisIndices[i] < MaxAxes)
                        {
                            length = Math.Max(length, (int)axisIndices[i] + 1);
                        }
                    }
                    coordsArray = ArrayPool<int>.Shared.Rent(Math.Max(1, length));
                    Span<int> setter = coordsArray.AsSpan(0, length);
                    setter.Clear();
                    componentCoords.CopyTo(setter);
                    for (int i = 0; i < axisCount; i++)
                    {
                        if (axisIndices[i] < MaxAxes)
                        {
                            setter[(int)axisIndices[i]] = ClampToInt(Math.Round(axisValues[i], MidpointRounding.AwayFromZero));
                        }
                    }
                    componentCoords = setter;
                }
                Span<float> transform = stackalloc float[9];
                for (int i = 0; i < 9; i++)
                {
                    transform[i] = component.Transform[i];
                }
                if (component.TransformVarIdx != NoVariation)
                {
                    Span<double> values = stackalloc double[9];
                    int n = 0;
                    for (int i = 0; i < 9; i++)
                    {
                        if ((flags & TransformFlag(i)) != 0)
                        {
                            values[n++] = transform[i];
                        }
                    }
                    MultiItemVariationStore.AddDeltas(t, store, component.TransformVarIdx, coords, values[..n], cache, ref c.Budget);
                    if (c.Budget < 0)
                    {
                        return default;
                    }
                    n = 0;
                    for (int i = 0; i < 9; i++)
                    {
                        if ((flags & TransformFlag(i)) != 0)
                        {
                            transform[i] = (float)values[n++];
                        }
                    }
                }
                for (int i = 0; i < 9; i++)
                {
                    if (TransformShifts[i] != 0 && (flags & TransformFlag(i)) != 0)
                    {
                        transform[i] *= 1f / (1 << TransformShifts[i]);
                    }
                }
                if ((flags & ComponentFlags.HaveScaleY) == 0)
                {
                    transform[4] = transform[3];
                }
                transform[2] *= MathF.PI;
                transform[5] *= MathF.PI;
                transform[6] *= MathF.PI;
                PaintTransform total = totalTransform.Multiply(Decomposed(transform));
                c.DepthLeft--;
                // The child shares the scalar cache only at the same coordinates.
                bool sameCoords = componentCoords == coords;
                GetPathAt(ref c, ref leaf, ref sink, component.Gid, componentCoords, total, parentGlyph, sameCoords ? cache : default, sameCoords);
                c.DepthLeft++;
            }
            return rest;
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(indicesArray);
            ArrayPool<double>.Shared.Return(valuesArray);
            if (coordsArray is not null)
            {
                ArrayPool<int>.Shared.Return(coordsArray);
            }
        }
    }

    private static int ClampToInt(double v) => v >= int.MaxValue ? int.MaxValue : v <= int.MinValue ? int.MinValue : double.IsNaN(v) ? 0 : (int)v;

    /// <summary>
    /// <c>hb_transform_decomposed_t::to_transform</c> of (translateX, translateY, rotation, scaleX,
    /// scaleY, skewX, skewY, tCenterX, tCenterY).
    /// </summary>
    private static PaintTransform Decomposed(ReadOnlySpan<float> d)
    {
        float translateX = d[0], translateY = d[1], rotation = d[2], scaleX = d[3], scaleY = d[4];
        float skewX = d[5], skewY = d[6], tCenterX = d[7], tCenterY = d[8];
        PaintTransform t = PaintTransform.Identity;
        t = Translate(t, translateX + tCenterX, translateY + tCenterY);
        if (rotation != 0)
        {
            t = t.Multiply(PaintTransform.Rotation(rotation));
        }
        if (scaleX != 1 || scaleY != 1)
        {
            t = new PaintTransform(t.XX * scaleX, t.YX * scaleX, t.XY * scaleY, t.YY * scaleY, t.X0, t.Y0);
        }
        if (skewX != 0 || skewY != 0)
        {
            t = t.Multiply(PaintTransform.Skewing(-skewX, skewY));
        }
        return Translate(t, -tCenterX, -tCenterY);
    }

    /// <summary><c>hb_transform_t::translate</c> (after).</summary>
    private static PaintTransform Translate(in PaintTransform t, float x, float y) =>
        x == 0 && y == 0 ? t : t with { X0 = t.X0 + ((t.XX * x) + (t.XY * y)), Y0 = t.Y0 + ((t.YX * x) + (t.YY * y)) }; // x0 += xx * x + xy * y

    /// <summary><c>MultiItemVarStoreInstancer</c> as a condition delta source.</summary>
    private ref struct MultiStoreDeltas(ReadOnlySpan<byte> t, int store, ReadOnlySpan<int> coords, Span<float> cache, ref long budget) : IConditionDeltas
    {
        private readonly ReadOnlySpan<byte> _t = t;
        private readonly int _store = store;
        private readonly ReadOnlySpan<int> _coords = coords;
        private readonly Span<float> _cache = cache;
        private ref long _budget = ref budget;

        public double ConditionDelta(uint varIdx)
        {
            // Static VARC fonts can have constant deltas even with empty coordinates.
            Span<double> v = [0];
            if (varIdx != NoVariation)
            {
                MultiItemVariationStore.AddDeltas(_t, _store, varIdx, _coords, v, _cache, ref _budget);
            }
            return v[0];
        }

        public bool ChargeCondition()
        {
            _budget -= 1;
            return _budget >= 0;
        }
    }
}

/// <summary>MultiItemVariationStore with its SparseVarRegionList (hb-ot-layout-common.hh).</summary>
internal static class MultiItemVariationStore
{
    /// <summary>
    /// <c>MultiItemVariationStore::get_delta</c>: adds the deltas of <paramref name="varIdx"/> at
    /// <paramref name="coords"/> to <paramref name="output"/>, charging <paramref name="budget"/>.
    /// </summary>
    public static void AddDeltas(ReadOnlySpan<byte> t, int store, uint varIdx, ReadOnlySpan<int> coords, Span<double> output, ref long budget) =>
        AddDeltas(t, store, varIdx, coords, output, default, ref budget);

    /// <summary>
    /// <see cref="AddDeltas(ReadOnlySpan{byte}, int, uint, ReadOnlySpan{int}, Span{double}, ref long)"/> through a
    /// scalar cache (<c>hb_scalar_cache_t</c>: one entry per region, NaN when not evaluated yet).
    /// </summary>
    public static void AddDeltas(ReadOnlySpan<byte> t, int store, uint varIdx, ReadOnlySpan<int> coords, Span<double> output, Span<float> cache, ref long budget)
    {
        if (store <= 0 || R.U16(t, store) != 1)
        {
            return;
        }
        uint outer = varIdx >> 16, inner = varIdx & 0xFFFF;
        int dataCount = R.U16(t, store + 6);
        if (outer >= dataCount)
        {
            return;
        }
        uint dataOffset = R.U32(t, store + 8 + ((int)outer * 4));
        if (dataOffset == 0)
        {
            return;
        }
        int data = store + (int)dataOffset;
        if (R.U8(t, data) != 1)
        {
            return;
        }
        int regionCount = R.U16(t, data + 1);
        uint deltaSetsOffset = R.U32(t, data + 3 + (regionCount * 2));
        int deltaSets = deltaSetsOffset == 0 ? 0 : Cff2.IndexOrNull(t, data + (long)deltaSetsOffset);
        ReadOnlySpan<byte> values = deltaSets != 0 ? Cff2.IndexItem(t, deltaSets, inner) : default;
        // Every listed region is visited, and can add to every value.
        budget -= (1L + output.Length) * regionCount;
        if (budget < 0)
        {
            return;
        }
        uint regionsOffset = R.U32(t, store + 2);
        int regions = regionsOffset == 0 ? 0 : store + (int)regionsOffset;
        var fetcher = new TupleFetcher(values);
        int skip = 0;
        for (int r = 0; r < regionCount; r++)
        {
            float scalar = EvaluateRegion(t, regions, R.U16(t, data + 3 + (r * 2)), coords, cache, ref budget);
            // Skip lazily: helps with the tail end.
            if (scalar == 0f)
            {
                skip += output.Length;
            }
            else
            {
                if (skip != 0)
                {
                    fetcher.Skip(skip);
                    skip = 0;
                }
                fetcher.AddTo(output, scalar);
            }
        }
    }

    /// <summary><c>SparseVarRegionList::evaluate</c>.</summary>
    private static float EvaluateRegion(ReadOnlySpan<byte> t, int list, int regionIndex, ReadOnlySpan<int> coords, Span<float> cache, ref long budget)
    {
        if (list == 0 || (uint)regionIndex >= R.U32(t, list))
        {
            return 0;
        }
        if (!cache.IsEmpty)
        {
            if ((uint)regionIndex >= (uint)cache.Length)
            {
                return 0; // hb_scalar_cache_t::get past its length reads a cached zero
            }
            if (!float.IsNaN(cache[regionIndex]))
            {
                return cache[regionIndex];
            }
            float evaluated = EvaluateRegion(t, list, regionIndex, coords, default, ref budget);
            cache[regionIndex] = evaluated;
            return evaluated;
        }
        uint o = R.U32(t, list + 4 + (regionIndex * 4));
        int region = list + (int)o;
        int count = R.U16(t, region);
        // Each region is walked per uncached delta; charge its axis records.
        budget -= count;
        if (budget < 0)
        {
            return 0;
        }
        float v = 1f;
        for (int i = 0; i < count; i++)
        {
            uint ao = R.U32(t, region + 2 + (i * 4));
            int axis = region + (int)ao;
            int axisIndex = R.U16(t, axis);
            int coord = axisIndex < coords.Length ? coords[axisIndex] : 0;
            float factor = ItemVariationStore.EvaluateAxis(R.I16(t, axis + 2), R.I16(t, axis + 4), R.I16(t, axis + 6), coord);
            if (factor == 0f)
            {
                return 0;
            }
            v *= factor;
        }
        return v;
    }

    /// <summary><c>TupleValues::fetcher_t</c>.</summary>
    private ref struct TupleFetcher(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _d = data;
        private int _p;
        private int _run;
        private int _width;

        private bool EnsureRun()
        {
            if (_run > 0)
            {
                return true;
            }
            if (_p >= _d.Length)
            {
                _run = 0;
                return false;
            }
            int control = _d[_p++];
            _run = (control & 0x3F) + 1;
            _width = (control & 0xC0) switch
            {
                0x80 => 0,
                0x00 => 1,
                0x40 => 2,
                _ => 4,
            };
            if (_d.Length - _p < _run * _width)
            {
                _p = _d.Length;
                _run = 0;
                return false;
            }
            return true;
        }

        public void Skip(int n)
        {
            while (n > 0)
            {
                if (!EnsureRun())
                {
                    return;
                }
                int i = Math.Min(n, _run);
                _run -= i;
                n -= i;
                _p += i * _width;
            }
        }

        public void AddTo(Span<double> output, float scale)
        {
            double s = scale;
            for (int i = 0; i < output.Length;)
            {
                if (!EnsureRun())
                {
                    break;
                }
                int count = Math.Min(output.Length - i, _run);
                for (int j = 0; j < count; j++)
                {
                    int v = _width switch
                    {
                        0 => 0,
                        1 => (sbyte)_d[_p],
                        2 => (short)((_d[_p] << 8) | _d[_p + 1]),
                        _ => (_d[_p] << 24) | (_d[_p + 1] << 16) | (_d[_p + 2] << 8) | _d[_p + 3],
                    };
                    _p += _width;
                    output[i + j] += v * s;
                }
                _run -= count;
                i += count;
            }
        }
    }
}
