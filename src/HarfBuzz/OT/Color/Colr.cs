// Port of OT/Color/COLR/COLR.hh: COLRv0 layers and the COLRv1 paint graph (hb_paint_context_t,
// Paint formats 1–33, ClipList, BaseGlyphList, LayerList, variable paints via the
// ItemVariationStore and DeltaSetIndexMap).
using System.Buffers;
using System.Runtime.CompilerServices;
using HarfBuzz.OT.Var;

namespace HarfBuzz.OT.Color;

internal static class Colr
{
    private const uint NoVariation = 0xFFFFFFFF;
    private const int MaxNestingLevel = 64; // HB_MAX_NESTING_LEVEL
    private const int MaxGraphEdgeCount = 16384; // HB_MAX_GRAPH_EDGE_COUNT

    public static bool HasData(ReadOnlySpan<byte> t) => R.U16(t, 2) != 0 || R.U16(t, 0) != 0;

    public static bool HasV0Data(ReadOnlySpan<byte> t) => R.U16(t, 2) != 0;

    public static bool HasV1Data(ReadOnlySpan<byte> t) => R.U16(t, 0) >= 1 && BaseGlyphListOffset(t) != 0 && R.U32(t, BaseGlyphListOffset(t)) > 0;

    private static int BaseGlyphListOffset(ReadOnlySpan<byte> t) => R.U16(t, 0) >= 1 ? (int)R.U32(t, 14) : 0;

    /// <summary>The v0 base glyph record of <paramref name="glyph"/>: (first layer, layer count), or false.</summary>
    private static bool TryGetBaseGlyphRecord(ReadOnlySpan<byte> t, uint glyph, out int firstLayer, out int layerCount)
    {
        firstLayer = layerCount = 0;
        int count = R.U16(t, 2);
        int records = (int)R.U32(t, 4);
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int r = records + (mid * 6);
            uint g = R.U16(t, r);
            if (glyph < g)
            {
                hi = mid - 1;
            }
            else if (glyph > g)
            {
                lo = mid + 1;
            }
            else
            {
                firstLayer = R.U16(t, r + 2);
                layerCount = R.U16(t, r + 4);
                return true;
            }
        }
        return false;
    }

    /// <summary><c>COLR::get_glyph_layers</c>: the glyph's v0 layers from <paramref name="start"/>; returns the total.</summary>
    public static int GetGlyphLayers(ReadOnlySpan<byte> t, uint glyph, int start, Span<ColorLayer> layers, out int count)
    {
        count = 0;
        if (!TryGetBaseGlyphRecord(t, glyph, out int first, out int n))
        {
            return 0;
        }
        int numLayers = R.U16(t, 12);
        int layerRecords = (int)R.U32(t, 8);
        // hb_array_t::sub_array clamps to the layer array.
        first = Math.Min(first, numLayers);
        n = Math.Min(n, numLayers - first);
        count = Math.Clamp(n - start, 0, layers.Length);
        for (int i = 0; i < count; i++)
        {
            int r = layerRecords + ((first + start + i) * 4);
            layers[i] = new ColorLayer(R.U16(t, r), R.U16(t, r + 2));
        }
        return n;
    }

    /// <summary>
    /// <c>COLR::get_base_glyph_paint</c>: the offset of the v1 paint of <paramref name="glyph"/> in the
    /// table, 0 for a record with a null paint offset (HarfBuzz's Null paint, which paints nothing), or
    /// -1 when the glyph has no base glyph paint record.
    /// </summary>
    public static int GetBaseGlyphPaint(ReadOnlySpan<byte> t, uint glyph)
    {
        int list = BaseGlyphListOffset(t);
        if (list == 0)
        {
            return -1;
        }
        long count = R.U32(t, list);
        long lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            long mid = (lo + hi) >>> 1;
            int r = list + 4 + (int)(mid * 6);
            uint g = R.U16(t, r);
            if (glyph < g)
            {
                hi = mid - 1;
            }
            else if (glyph > g)
            {
                lo = mid + 1;
            }
            else
            {
                uint paint = R.U32(t, r + 2);
                return paint == 0 ? 0 : list + (int)paint;
            }
        }
        return -1;
    }

    /// <summary>The glyph's clip box in font units (<c>COLR::get_clip</c>).</summary>
    public static bool TryGetClip(ReadOnlySpan<byte> t, uint glyph, in Instancer instancer, out GlyphExtents extents)
    {
        extents = default;
        int list = R.U16(t, 0) >= 1 ? (int)R.U32(t, 22) : 0;
        if (list == 0)
        {
            return false;
        }
        long count = R.U32(t, list + 1);
        long lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            long mid = (lo + hi) >>> 1;
            int r = list + 5 + (int)(mid * 7);
            uint start = R.U16(t, r), end = R.U16(t, r + 2);
            if (glyph < start)
            {
                hi = mid - 1;
            }
            else if (glyph > end)
            {
                lo = mid + 1;
            }
            else
            {
                int box = list + (int)R.U24(t, r + 4);
                int format = R.U8(t, box);
                if (format is not (1 or 2))
                {
                    return false;
                }
                int xMin = R.I16(t, box + 1), yMin = R.I16(t, box + 3), xMax = R.I16(t, box + 5), yMax = R.I16(t, box + 7);
                if (format == 2 && instancer.HasCoords)
                {
                    uint b = R.U32(t, box + 9);
                    xMin = SaturateAdd(xMin, Font.ClampToInt(MathF.Floor(instancer.Get(b, 0))));
                    yMin = SaturateAdd(yMin, Font.ClampToInt(MathF.Floor(instancer.Get(b, 1))));
                    xMax = SaturateAdd(xMax, Font.ClampToInt(MathF.Ceiling(instancer.Get(b, 2))));
                    yMax = SaturateAdd(yMax, Font.ClampToInt(MathF.Ceiling(instancer.Get(b, 3))));
                }
                extents = new GlyphExtents(xMin, yMax, Font.ClampToInt((long)xMax - xMin), Font.ClampToInt((long)yMin - yMax));
                return true;
            }
        }
        return false;
    }

    private static int SaturateAdd(int a, int b) => Font.ClampToInt((long)a + b);

    /// <summary><c>ItemVarStoreInstancer</c> over the COLR variation store and delta-set index map.</summary>
    internal readonly ref struct Instancer
    {
        private readonly ReadOnlySpan<byte> _t;
        private readonly int _store;
        private readonly int _map;
        private readonly ReadOnlySpan<int> _coords;

        public Instancer(ReadOnlySpan<byte> colr, Font font)
            : this(colr, font.HasNonzeroCoords ? font.Coords : default)
        {
        }

        public Instancer(ReadOnlySpan<byte> colr, ReadOnlySpan<int> coords)
        {
            _t = colr;
            bool v1 = R.U16(colr, 0) >= 1;
            _map = v1 ? (int)R.U32(colr, 26) : 0;
            _store = v1 ? (int)R.U32(colr, 30) : 0;
            _coords = coords;
        }

        public bool HasCoords => !_coords.IsEmpty && _store != 0;

        public float Get(uint varIdxBase, uint offset)
        {
            if (_coords.IsEmpty || varIdxBase == NoVariation)
            {
                return 0;
            }
            uint varIdx = varIdxBase + offset;
            if (_map != 0)
            {
                varIdx = DeltaSetIndexMap.Map(_t, _map, varIdx);
            }
            return ItemVariationStore.GetDelta(_t, _store, varIdx, _coords);
        }
    }

    private ref struct Context<TPaint>
        where TPaint : IPaintFuncs
    {
        public ReadOnlySpan<byte> T;
        public ref TPaint Funcs;
        public Font Font;
        public ReadOnlySpan<byte> Palette;
        public HarfBuzz.Color Foreground;
        public Instancer Instancer;
        public Decycler Glyphs;
        public Decycler Layers;
        public int DepthLeft;
        public int EdgeCount;

        /// <summary>
        /// <c>hb_paint_context_t::budget</c>: the paint funcs' live budget when they have one (the extents
        /// context's, which its glyph clips' outlines spend too), else <c>local_budget</c>.
        /// </summary>
        public ref long Budget;

        public HarfBuzz.Color GetColor(uint colorIndex, float alpha, out bool isForeground)
        {
            HarfBuzz.Color color = Foreground;
            isForeground = true;
            if (colorIndex != 0xFFFF)
            {
                if (!Funcs.CustomPaletteColor(colorIndex, out color))
                {
                    color = Cpal.ColorAt(Palette, (int)colorIndex);
                }
                isForeground = false;
            }
            // Font-supplied alpha is F2DOT14 plus deltas: clamp before scaling.
            // color_alpha: roundf (half away from zero), not banker's rounding.
            return color.WithAlpha((byte)MathF.Round(color.Alpha * Math.Clamp(alpha, 0f, 1f), MidpointRounding.AwayFromZero));
        }
    }

    /// <summary>
    /// <c>hb_decycler_t</c>: Floyd's tortoise and hare over the DFS path. Cycles are detected
    /// eventually, not immediately, exactly as HarfBuzz does (so a cycle is painted a few times).
    /// </summary>
    internal ref struct Decycler(Span<uint> values)
    {
        private readonly Span<uint> _values = values;
        private int _depth;
        private int _tortoise = -1;
        private bool _awake;

        /// <summary>The node constructor; returns the node, or -1 when the path is too deep to track.</summary>
        public int Enter()
        {
            if (_depth >= _values.Length)
            {
                return -1;
            }
            _awake = !_awake;
            if (_tortoise < 0)
            {
                _tortoise = 0;
            }
            else if (_awake)
            {
                _tortoise++;
            }
            _values[_depth] = 0;
            return _depth++;
        }

        /// <summary>The node destructor.</summary>
        public void Leave()
        {
            _depth--;
            if (_depth == 0)
            {
                _tortoise = -1;
            }
            else if (_awake)
            {
                _tortoise--;
            }
            _awake = !_awake;
        }

        public readonly bool Visit(int node, uint value)
        {
            _values[node] = value;
            return _tortoise == node || _values[_tortoise] != value;
        }
    }

    private static float F2Dot14(ReadOnlySpan<byte> t, int o, float delta) => (R.I16(t, o) + delta) / 16384f;

    private static float Fixed(ReadOnlySpan<byte> t, int o, float delta) => (R.I32(t, o) + delta) / 65536f;

    private static float FWord(ReadOnlySpan<byte> t, int o) => R.I16(t, o);

    private const long GlyphBudget = 1L << 24; // HB_BUDGET_GLYPH

    /// <summary>
    /// <c>COLR::get_extents</c>: the glyph's clip box, else the extents of its paint
    /// (<c>hb_paint_extents</c>); false if the glyph has no COLR data.
    /// </summary>
    public static bool TryGetExtents(Font font, uint glyph, out GlyphExtents extents)
    {
        extents = default;
        ReadOnlySpan<byte> t = font.Face.Ot.Colr;
        if (!HasData(t))
        {
            return false;
        }
        // COLR::get_extents builds its instancer from all the font's coordinates.
        if (TryGetClip(t, glyph, new Instancer(t, font.Coords), out extents))
        {
            font.ScaleGlyphExtents(ref extents);
            return true;
        }
        PaintExtentsContext c = PaintExtentsContext.Rent();
        try
        {
            bool ret = PaintGlyph(font, glyph, ref c, 0, default, clip: true);
            HbExtents e = c.Extents;
            extents = e.IsVoid ? default : e.ToGlyphExtents();
            return ret;
        }
        finally
        {
            c.Return();
        }
    }

    /// <summary>
    /// <c>COLR::paint_glyph</c>: paints a v1 or v0 color glyph; false if the glyph has no COLR data.
    /// A v1 glyph is clipped to its clip box; one without a clip box is painted only when
    /// <c>hb_paint_bounded</c> finds its paint bounded.
    /// </summary>
    public static bool PaintGlyph<TPaint>(Font font, uint glyph, ref TPaint funcs, uint palette, HarfBuzz.Color foreground, bool clip = true)
        where TPaint : IPaintFuncs
    {
        ReadOnlySpan<byte> t = font.Face.Ot.Colr;
        if (!HasData(t))
        {
            return false;
        }
        var cpal = new Cpal(font.Face.Ot.Cpal);
        // funcs->get_budget_remaining_ptr (data): hb_paint_extents and hb_gpu_paint have one.
        long localBudget = GlyphBudget;
        ref long budget = ref localBudget;
        if (typeof(TPaint) == typeof(PaintExtentsContext))
        {
            budget = ref Unsafe.As<TPaint, PaintExtentsContext>(ref funcs).BudgetRemaining;
        }
        else if (!typeof(TPaint).IsValueType && funcs is IPaintBudget paintBudget)
        {
            budget = ref paintBudget.PaintBudgetRemaining();
        }
        Span<uint> glyphPath = stackalloc uint[MaxNestingLevel + 2];
        Span<uint> layerPath = stackalloc uint[MaxNestingLevel + 2];
        glyphPath.Clear();
        layerPath.Clear();
        var c = new Context<TPaint>
        {
            T = t,
            Funcs = ref funcs,
            // hb_paint_context_t: a synthetic font paints through a sub-font without synthetic settings.
            Font = font.IsSynthetic ? font.Unsynthetic : font,
            // https://github.com/harfbuzz/harfbuzz/issues/5116
            Palette = cpal.PaletteColors(palette < cpal.PaletteCount ? (int)palette : 0),
            Foreground = foreground,
            Instancer = new Instancer(t, font),
            Glyphs = new Decycler(glyphPath),
            Layers = new Decycler(layerPath),
            DepthLeft = MaxNestingLevel,
            EdgeCount = MaxGraphEdgeCount,
            Budget = ref budget,
        };
        int root = c.Glyphs.Enter();
        c.Glyphs.Visit(root, glyph);

        if (R.U16(t, 0) >= 1)
        {
            int paint = GetBaseGlyphPaint(t, glyph);
            if (paint >= 0)
            {
                bool isBounded = true;
                GlyphExtents extents = default;
                if (clip)
                {
                    if (!TryGetClip(t, glyph, c.Instancer, out extents))
                    {
                        clip = false;
                        isBounded = false;
                    }
                    if (!isBounded)
                    {
                        PaintBoundedContext bounded = PaintBoundedContext.Create();
                        PaintGlyph(font, glyph, ref bounded, palette, foreground, clip: false);
                        isBounded = bounded.IsBounded;
                    }
                }
                PaintFuncsExtensions.PushFontTransform(ref funcs, font);
                if (clip)
                {
                    funcs.PushClipRectangle(extents.XBearing, extents.YBearing + extents.Height, extents.XBearing + extents.Width, extents.YBearing);
                }
                if (isBounded)
                {
                    Recurse(ref c, paint);
                }
                if (clip)
                {
                    funcs.PopClip();
                }
                funcs.PopTransform();
                return true;
            }
        }

        if (TryGetBaseGlyphRecord(t, glyph, out int first, out int count))
        {
            int numLayers = R.U16(t, 12);
            int layerRecords = (int)R.U32(t, 8);
            first = Math.Min(first, numLayers);
            count = Math.Min(count, numLayers - first);
            for (int i = 0; i < count; i++)
            {
                int r = layerRecords + ((first + i) * 4);
                HarfBuzz.Color color = c.GetColor(R.U16(t, r + 2), 1f, out bool isForeground);
                PaintFuncsExtensions.FillGlyph(ref funcs, R.U16(t, r), c.Font, isForeground, color);
            }
            return true;
        }
        return false;
    }

    private static void Recurse<TPaint>(ref Context<TPaint> c, int paint)
        where TPaint : IPaintFuncs
    {
        if (c.DepthLeft <= 0 || c.EdgeCount <= 0 || c.Budget < 0)
        {
            return;
        }
        c.DepthLeft--;
        c.EdgeCount--;
        Dispatch(ref c, paint);
        c.DepthLeft++;
    }

    private static ReadOnlySpan<byte> NullAffine => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    private static int Offset24(ReadOnlySpan<byte> t, int p, int at)
    {
        uint o = R.U24(t, p + at);
        return o == 0 ? 0 : p + (int)o;
    }

    private static void Dispatch<TPaint>(ref Context<TPaint> c, int p)
        where TPaint : IPaintFuncs
    {
        if (p == 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = c.T;
        ref TPaint f = ref c.Funcs;
        int format = R.U8(t, p);
        switch (format)
        {
            case 1:
                PaintColrLayers(ref c, R.U8(t, p + 1), R.U32(t, p + 2));
                break;
            case 2 or 3:
            {
                HarfBuzz.Color color = SolidColor(ref c, p, format == 3, out bool isForeground);
                f.Color(isForeground, color);
                break;
            }
            case 4 or 5:
            {
                uint v = format == 5 ? R.U32(t, p + 16) : NoVariation;
                float p0x = FWord(t, p + 4) + c.Instancer.Get(v, 0), p0y = FWord(t, p + 6) + c.Instancer.Get(v, 1);
                float p1x = FWord(t, p + 8) + c.Instancer.Get(v, 2), p1y = FWord(t, p + 10) + c.Instancer.Get(v, 3);
                float p2x = FWord(t, p + 12) + c.Instancer.Get(v, 4), p2y = FWord(t, p + 14) + c.Instancer.Get(v, 5);
                // A gradient whose P1 or P2 is at its P0 is ill-formed, and is not painted.
                if ((p1x == p0x && p1y == p0y) || (p2x == p0x && p2y == p0y))
                {
                    break;
                }
                WithColorLine(ref c, Offset24(t, p, 1), format == 5, new GradientArgs(0, p0x, p0y, p1x, p1y, p2x, p2y));
                break;
            }
            case 6 or 7:
            {
                uint v = format == 7 ? R.U32(t, p + 16) : NoVariation;
                WithColorLine(ref c, Offset24(t, p, 1), format == 7, new GradientArgs(1,
                    FWord(t, p + 4) + c.Instancer.Get(v, 0), FWord(t, p + 6) + c.Instancer.Get(v, 1), R.U16(t, p + 8) + c.Instancer.Get(v, 2),
                    FWord(t, p + 10) + c.Instancer.Get(v, 3), FWord(t, p + 12) + c.Instancer.Get(v, 4), R.U16(t, p + 14) + c.Instancer.Get(v, 5)));
                break;
            }
            case 8 or 9:
            {
                uint v = format == 9 ? R.U32(t, p + 12) : NoVariation;
                WithColorLine(ref c, Offset24(t, p, 1), format == 9, new GradientArgs(2,
                    FWord(t, p + 4) + c.Instancer.Get(v, 0), FWord(t, p + 6) + c.Instancer.Get(v, 1),
                    (F2Dot14(t, p + 8, c.Instancer.Get(v, 2)) + 1) * MathF.PI, (F2Dot14(t, p + 10, c.Instancer.Get(v, 3)) + 1) * MathF.PI, 0, 0));
                break;
            }
            case 10 or 33:
                PaintGlyphFormat(ref c, Offset24(t, p, 1), format == 10 ? R.U16(t, p + 4) : R.U24(t, p + 4));
                break;
            case 11:
                PaintColrGlyph(ref c, R.U16(t, p + 1));
                break;
            case 12 or 13:
            {
                int a = Offset24(t, p, 4);
                // A null offset is the Null (Var)Affine2x3: all zeros, VarIdxBase 0 included.
                ReadOnlySpan<byte> m = a == 0 ? NullAffine : t;
                uint v = format == 13 ? R.U32(m, a + 24) : NoVariation;
                f.PushTransform(Fixed(m, a, c.Instancer.Get(v, 0)), Fixed(m, a + 4, c.Instancer.Get(v, 1)), Fixed(m, a + 8, c.Instancer.Get(v, 2)),
                    Fixed(m, a + 12, c.Instancer.Get(v, 3)), Fixed(m, a + 16, c.Instancer.Get(v, 4)), Fixed(m, a + 20, c.Instancer.Get(v, 5)));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 14 or 15:
            {
                uint v = format == 15 ? R.U32(t, p + 8) : NoVariation;
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.Translation(FWord(t, p + 4) + c.Instancer.Get(v, 0), FWord(t, p + 6) + c.Instancer.Get(v, 1)));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 16 or 17:
            {
                uint v = format == 17 ? R.U32(t, p + 8) : NoVariation;
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.Scaling(F2Dot14(t, p + 4, c.Instancer.Get(v, 0)), F2Dot14(t, p + 6, c.Instancer.Get(v, 1))));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 18 or 19:
            {
                uint v = format == 19 ? R.U32(t, p + 12) : NoVariation;
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.ScalingAroundCenter(F2Dot14(t, p + 4, c.Instancer.Get(v, 0)), F2Dot14(t, p + 6, c.Instancer.Get(v, 1)),
                    FWord(t, p + 8) + c.Instancer.Get(v, 2), FWord(t, p + 10) + c.Instancer.Get(v, 3)));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 20 or 21:
            {
                uint v = format == 21 ? R.U32(t, p + 6) : NoVariation;
                float s = F2Dot14(t, p + 4, c.Instancer.Get(v, 0));
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.Scaling(s, s));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 22 or 23:
            {
                uint v = format == 23 ? R.U32(t, p + 10) : NoVariation;
                float s = F2Dot14(t, p + 4, c.Instancer.Get(v, 0));
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.ScalingAroundCenter(s, s, FWord(t, p + 6) + c.Instancer.Get(v, 1), FWord(t, p + 8) + c.Instancer.Get(v, 2)));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 24 or 25:
            {
                uint v = format == 25 ? R.U32(t, p + 6) : NoVariation;
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.Rotation(F2Dot14(t, p + 4, c.Instancer.Get(v, 0)) * MathF.PI));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 26 or 27:
            {
                uint v = format == 27 ? R.U32(t, p + 10) : NoVariation;
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.RotationAroundCenter(F2Dot14(t, p + 4, c.Instancer.Get(v, 0)) * MathF.PI,
                    FWord(t, p + 6) + c.Instancer.Get(v, 1), FWord(t, p + 8) + c.Instancer.Get(v, 2)));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 28 or 29:
            {
                uint v = format == 29 ? R.U32(t, p + 8) : NoVariation;
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.Skewing(-F2Dot14(t, p + 4, c.Instancer.Get(v, 0)) * MathF.PI,
                    F2Dot14(t, p + 6, c.Instancer.Get(v, 1)) * MathF.PI));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 30 or 31:
            {
                uint v = format == 31 ? R.U32(t, p + 12) : NoVariation;
                PaintFuncsExtensions.PushTransform(ref f, PaintTransform.SkewingAroundCenter(-F2Dot14(t, p + 4, c.Instancer.Get(v, 0)) * MathF.PI,
                    F2Dot14(t, p + 6, c.Instancer.Get(v, 1)) * MathF.PI, FWord(t, p + 8) + c.Instancer.Get(v, 2), FWord(t, p + 10) + c.Instancer.Get(v, 3)));
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopTransform();
                break;
            }
            case 32:
            {
                int mode = R.U8(t, p + 4);
                CompositeMode composite = mode <= (int)CompositeMode.HslLuminosity ? (CompositeMode)mode : CompositeMode.Clear;
                PaintFuncsExtensions.PushGroupFor(ref f, CompositeMode.SrcOver);
                Recurse(ref c, Offset24(t, p, 5));
                PaintFuncsExtensions.PushGroupFor(ref c.Funcs, composite);
                Recurse(ref c, Offset24(t, p, 1));
                c.Funcs.PopGroup(composite);
                c.Funcs.PopGroup(CompositeMode.SrcOver);
                break;
            }
            default:
                break;
        }
    }

    private static HarfBuzz.Color SolidColor<TPaint>(ref Context<TPaint> c, int p, bool variable, out bool isForeground)
        where TPaint : IPaintFuncs
    {
        uint v = variable ? R.U32(c.T, p + 5) : NoVariation;
        return c.GetColor(R.U16(c.T, p + 1), F2Dot14(c.T, p + 3, c.Instancer.Get(v, 0)), out isForeground);
    }

    private static void PaintColrLayers<TPaint>(ref Context<TPaint> c, int numLayers, uint firstLayer)
        where TPaint : IPaintFuncs
    {
        ReadOnlySpan<byte> t = c.T;
        int list = R.U16(t, 0) >= 1 ? (int)R.U32(t, 18) : 0;
        uint count = list == 0 ? 0 : R.U32(t, list);
        int node = c.Layers.Enter();
        if (node < 0)
        {
            return;
        }
        for (uint i = firstLayer; i < firstLayer + (uint)numLayers; i++)
        {
            if (!c.Layers.Visit(node, i))
            {
                break;
            }
            uint offset = i < count ? R.U32(t, list + 4 + (int)(i * 4)) : 0;
            Recurse(ref c, offset == 0 ? 0 : list + (int)offset);
        }
        c.Layers.Leave();
    }

    private static void PaintGlyphFormat<TPaint>(ref Context<TPaint> c, int paint, uint gid)
        where TPaint : IPaintFuncs
    {
        // Optimize cases that can use a simple fill-glyph operation.
        int format = paint == 0 ? 0 : R.U8(c.T, paint);
        if (c.DepthLeft > 0 && c.EdgeCount > 0 && format is 2 or 3)
        {
            HarfBuzz.Color color = SolidColor(ref c, paint, format == 3, out bool isForeground);
            c.EdgeCount--;
            PaintFuncsExtensions.PushInverseFontTransform(ref c.Funcs, c.Font);
            PaintFuncsExtensions.FillGlyph(ref c.Funcs, gid, c.Font, isForeground, color);
            c.Funcs.PopTransform();
            return;
        }
        PaintFuncsExtensions.PushInverseFontTransform(ref c.Funcs, c.Font);
        c.Funcs.PushClipGlyph(gid, c.Font);
        PaintFuncsExtensions.PushFontTransform(ref c.Funcs, c.Font);
        Recurse(ref c, paint);
        c.Funcs.PopTransform();
        c.Funcs.PopClip();
        c.Funcs.PopTransform();
    }

    private static void PaintColrGlyph<TPaint>(ref Context<TPaint> c, uint gid)
        where TPaint : IPaintFuncs
    {
        int node = c.Glyphs.Enter();
        if (node < 0)
        {
            return;
        }
        if (!c.Glyphs.Visit(node, gid))
        {
            c.Glyphs.Leave();
            return;
        }
        PaintFuncsExtensions.PushInverseFontTransform(ref c.Funcs, c.Font);
        if (c.Funcs.ColorGlyph(gid, c.Font))
        {
            c.Funcs.PopTransform();
            c.Glyphs.Leave();
            return;
        }
        c.Funcs.PopTransform();
        int paint = GetBaseGlyphPaint(c.T, gid);
        bool clip = TryGetClip(c.T, gid, c.Instancer, out GlyphExtents e);
        if (clip)
        {
            c.Funcs.PushClipRectangle(e.XBearing, e.YBearing + e.Height, e.XBearing + e.Width, e.YBearing);
        }
        if (paint >= 0)
        {
            Recurse(ref c, paint);
        }
        if (clip)
        {
            c.Funcs.PopClip();
        }
        c.Glyphs.Leave();
    }

    /// <summary>The geometry of a gradient: kind 0 linear (6 values), 1 radial, 2 sweep (x, y, start, end).</summary>
    private readonly record struct GradientArgs(int Kind, float A, float B, float C, float D, float E, float F);

    private static void WithColorLine<TPaint>(ref Context<TPaint> c, int line, bool variable, in GradientArgs g)
        where TPaint : IPaintFuncs
    {
        ReadOnlySpan<byte> t = c.T;
        int extendValue = R.U8(t, line);
        PaintExtend extend = extendValue switch
        {
            1 => PaintExtend.Repeat,
            2 => PaintExtend.Reflect,
            _ => PaintExtend.Pad,
        };
        int count = line == 0 ? 0 : R.U16(t, line + 1);
        int size = variable ? 10 : 6;
        ColorStop[]? rented = null;
        Span<ColorStop> stops = count <= 64 ? stackalloc ColorStop[count] : (rented = ArrayPool<ColorStop>.Shared.Rent(count)).AsSpan(0, count);
        for (int i = 0; i < count; i++)
        {
            int s = line + 3 + (i * size);
            uint v = variable ? R.U32(t, s + 6) : NoVariation;
            float offset = F2Dot14(t, s, c.Instancer.Get(v, 0));
            HarfBuzz.Color color = c.GetColor(R.U16(t, s + 2), F2Dot14(t, s + 4, c.Instancer.Get(v, 1)), out bool isForeground);
            stops[i] = new ColorStop(offset, isForeground, color);
        }
        // ColorLine::get_color_stops: a gradient is one graph edge however long its color line is,
        // and color lines can be shared, so each stop costs HB_BUDGET_16.
        c.Budget -= 16L * count;
        var colorLine = new ColorLine(stops, extend);
        switch (g.Kind)
        {
            case 0:
                c.Funcs.LinearGradient(colorLine, g.A, g.B, g.C, g.D, g.E, g.F);
                break;
            case 1:
                c.Funcs.RadialGradient(colorLine, g.A, g.B, g.C, g.D, g.E, g.F);
                break;
            default:
                c.Funcs.SweepGradient(colorLine, g.A, g.B, g.C, g.D);
                break;
        }
        if (rented is not null)
        {
            ArrayPool<ColorStop>.Shared.Return(rented);
        }
    }
}
