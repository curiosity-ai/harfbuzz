// Port of hb-paint-extents.{hh,cc}, hb-paint-bounded.{hh,cc} and the parts of hb-geometry.hh they
// use (hb_extents_t, hb_bounds_t, hb_transform_t::transform_extents): the paint funcs that compute
// the extents of a color glyph and whether its paint is bounded.
// https://learn.microsoft.com/en-us/typography/opentype/spec/colr#glyph-metrics-and-boundedness
using System.Runtime.CompilerServices;

namespace HarfBuzz;

/// <summary><c>hb_extents_t&lt;float&gt;</c>: a box; the default (min 0, max -1) is void.</summary>
internal struct HbExtents(float xMin, float yMin, float xMax, float yMax)
{
    public float XMin = xMin, YMin = yMin, XMax = xMax, YMax = yMax;

    public static HbExtents Void => new(0, 0, -1, -1);

    public readonly bool IsEmpty => XMin >= XMax || YMin >= YMax;

    public readonly bool IsVoid => XMin > XMax;

    public void Union(in HbExtents o)
    {
        if (o.IsEmpty)
        {
            return;
        }
        if (IsEmpty)
        {
            this = o;
            return;
        }
        XMin = HbMin(XMin, o.XMin);
        YMin = HbMin(YMin, o.YMin);
        XMax = HbMax(XMax, o.XMax);
        YMax = HbMax(YMax, o.YMax);
    }

    public void Intersect(in HbExtents o)
    {
        if (o.IsEmpty || IsEmpty)
        {
            this = Void;
            return;
        }
        XMin = HbMax(XMin, o.XMin);
        YMin = HbMax(YMin, o.YMin);
        XMax = HbMin(XMax, o.XMax);
        YMax = HbMin(YMax, o.YMax);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddPoint(float x, float y)
    {
        if (IsVoid)
        {
            XMin = XMax = x;
            YMin = YMax = y;
        }
        else
        {
            XMin = HbMin(XMin, x);
            YMin = HbMin(YMin, y);
            XMax = HbMax(XMax, x);
            YMax = HbMax(YMax, y);
        }
    }

    /// <summary><c>hb_min (a, b)</c>: <c>a &lt;= b ? a : b</c>, so a NaN on either side gives <paramref name="b"/> (not MathF.Min).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float HbMin(float a, float b) => a <= b ? a : b;

    /// <summary><c>hb_max (a, b)</c>: <c>a &gt;= b ? a : b</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float HbMax(float a, float b) => a >= b ? a : b;

    /// <summary><c>to_glyph_extents</c>: rounded (half away from zero), y down from the top.</summary>
    public readonly GlyphExtents ToGlyphExtents()
    {
        if (IsVoid)
        {
            return default;
        }
        double x0 = Math.Round((double)XMin, MidpointRounding.AwayFromZero);
        double y0 = Math.Round((double)YMin, MidpointRounding.AwayFromZero);
        double x1 = Math.Round((double)XMax, MidpointRounding.AwayFromZero);
        double y1 = Math.Round((double)YMax, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(x0) || !double.IsFinite(y0) || !double.IsFinite(x1) || !double.IsFinite(y1))
        {
            return default;
        }
        return new GlyphExtents(Clamp(x0), Clamp(y1), Clamp(x1 - x0), Clamp(y0 - y1));
    }

    private static int Clamp(double v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);

    /// <summary><c>hb_transform_t::transform_extents</c>: the box around the four transformed corners.</summary>
    public void Transform(in PaintTransform t)
    {
        // Transforming a void box's sentinel corners would give it area.
        if (IsVoid)
        {
            return;
        }
        float x0 = XMin, y0 = YMin, x1 = XMax, y1 = YMax;
        this = Void;
        AddTransformed(t, x0, y0);
        AddTransformed(t, x0, y1);
        AddTransformed(t, x1, y0);
        AddTransformed(t, x1, y1);
    }

    private void AddTransformed(in PaintTransform t, float x, float y) =>
        AddPoint(t.X0 + (t.XX * x) + (t.XY * y), t.Y0 + (t.YX * x) + (t.YY * y));
}

/// <summary><c>hb_bounds_t&lt;float&gt;</c>.</summary>
internal struct HbBounds
{
    public enum BoundsStatus : byte
    {
        Unbounded,
        Bounded,
        Empty,
    }

    public BoundsStatus Status;
    public HbExtents Extents;

    public HbBounds(BoundsStatus status)
    {
        Status = status;
        Extents = HbExtents.Void;
    }

    public HbBounds(in HbExtents extents)
    {
        Status = extents.IsEmpty ? BoundsStatus.Empty : BoundsStatus.Bounded;
        Extents = extents;
    }

    public void Union(in HbBounds o)
    {
        if (o.Status == BoundsStatus.Unbounded)
        {
            Status = BoundsStatus.Unbounded;
        }
        else if (o.Status == BoundsStatus.Bounded)
        {
            if (Status == BoundsStatus.Empty)
            {
                this = o;
            }
            else if (Status == BoundsStatus.Bounded)
            {
                Extents.Union(o.Extents);
            }
        }
    }

    public void Intersect(in HbBounds o)
    {
        if (o.Status == BoundsStatus.Empty)
        {
            Status = BoundsStatus.Empty;
        }
        else if (o.Status == BoundsStatus.Bounded)
        {
            if (Status == BoundsStatus.Unbounded)
            {
                this = o;
            }
            else if (Status == BoundsStatus.Bounded)
            {
                Extents.Intersect(o.Extents);
                if (Extents.IsEmpty)
                {
                    Status = BoundsStatus.Empty;
                }
            }
        }
    }
}

/// <summary>
/// <c>hb_paint_extents_context_t</c> with the <c>hb_paint_extents_get_funcs</c> callbacks: a stack of
/// transforms, clips and groups whose root group ends up with the painted area.
/// </summary>
internal struct PaintExtentsContext : IPaintFuncs
{
    /// <summary><c>HB_BUDGET_GLYPH</c>: outline segments the glyph clips may consume.</summary>
    public const long GlyphBudget = 1L << 24;

    private PaintTransform[] _transforms;
    private HbBounds[] _clips;
    private HbBounds[] _groups;
    private int _transformCount, _clipCount, _groupCount;

    public long BudgetRemaining;

    // The stacks of the last context returned on this thread (COLR extents feed shaping, which
    // must not allocate in steady state).
    [ThreadStatic]
    private static PaintTransform[]? t_transforms;
    [ThreadStatic]
    private static HbBounds[]? t_clips;
    [ThreadStatic]
    private static HbBounds[]? t_groups;

    /// <summary>A cleared context; give it back with <see cref="Return"/>.</summary>
    public static PaintExtentsContext Rent()
    {
        var c = new PaintExtentsContext
        {
            _transforms = t_transforms ?? new PaintTransform[8],
            _clips = t_clips ?? new HbBounds[8],
            _groups = t_groups ?? new HbBounds[8],
        };
        t_transforms = null;
        t_clips = null;
        t_groups = null;
        c.Clear();
        return c;
    }

    public readonly void Return()
    {
        t_transforms = _transforms;
        t_clips = _clips;
        t_groups = _groups;
    }

    public void Clear()
    {
        _transformCount = _clipCount = _groupCount = 0;
        BudgetRemaining = GlyphBudget;
        Push(ref _transforms, ref _transformCount, PaintTransform.Identity);
        Push(ref _clips, ref _clipCount, new HbBounds(HbBounds.BoundsStatus.Unbounded));
        Push(ref _groups, ref _groupCount, new HbBounds(HbBounds.BoundsStatus.Empty));
    }

    private static void Push<T>(ref T[] stack, ref int count, in T value)
    {
        if (count == stack.Length)
        {
            Array.Resize(ref stack, stack.Length * 2);
        }
        stack[count++] = value;
    }

    // hb_vector_t::pop on an empty vector returns a Null object and tail () is then the Crap
    // object; unbalanced pops cannot happen with HarfBuzz's own paint code, so keep the root.
    private static void Pop(ref int count)
    {
        if (count > 1)
        {
            count--;
        }
    }

    public readonly HbExtents Extents => _groups[_groupCount - 1].Extents;

    public readonly bool IsBounded => _groups[_groupCount - 1].Status != HbBounds.BoundsStatus.Unbounded;

    public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
        PaintTransform t = _transforms[_transformCount - 1].Multiply(new PaintTransform(xx, yx, xy, yy, dx, dy));
        Push(ref _transforms, ref _transformCount, t);
    }

    public void PopTransform() => Pop(ref _transformCount);

    public readonly bool ColorGlyph(uint glyph, Font font) => false;

    private void PushClip(HbExtents extents)
    {
        extents.Transform(_transforms[_transformCount - 1]);
        var bounds = new HbBounds(extents);
        bounds.Intersect(_clips[_clipCount - 1]);
        Push(ref _clips, ref _clipCount, bounds);
    }

    public void PushClipGlyph(uint glyph, Font font)
    {
        var sink = new ExtentsSink { Extents = HbExtents.Void, BudgetRemaining = BudgetRemaining };
        // Skip the outline extraction when the work budget is spent; an empty clip clips everything out.
        // The outline's loading (glyf points, CFF operators, VARC records) spends the same budget as
        // its segments (hb_paint_extents_get_budget_remaining).
        if (BudgetRemaining >= 0)
        {
            font.DrawGlyph(glyph, ref sink, ref sink.BudgetRemaining);
        }
        BudgetRemaining = sink.BudgetRemaining;
        PushClip(sink.Extents);
    }

    public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => PushClip(new HbExtents(xMin, yMin, xMax, yMax));

    public void PopClip() => Pop(ref _clipCount);

    private readonly void Paint()
    {
        _groups[_groupCount - 1].Union(_clips[_clipCount - 1]);
    }

    public readonly void Color(bool isForeground, HarfBuzz.Color color) => Paint();

    public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
    {
        if (extents is not GlyphExtents e)
        {
            return false; // Happens with SVG images.
        }
        PushClip(new HbExtents(e.XBearing, e.YBearing + e.Height, e.XBearing + e.Width, e.YBearing));
        Paint();
        PopClip();
        return true;
    }

    public readonly void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) => Paint();

    public readonly void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) => Paint();

    public readonly void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) => Paint();

    public void PushGroup() => Push(ref _groups, ref _groupCount, new HbBounds(HbBounds.BoundsStatus.Empty));

    public void PopGroup(CompositeMode mode)
    {
        if (_groupCount < 2)
        {
            return;
        }
        HbBounds src = _groups[--_groupCount];
        ref HbBounds backdrop = ref _groups[_groupCount - 1];
        switch (mode)
        {
            case CompositeMode.Clear:
                backdrop.Status = HbBounds.BoundsStatus.Empty;
                break;
            case CompositeMode.Src or CompositeMode.SrcOut:
                backdrop = src;
                break;
            case CompositeMode.Dest or CompositeMode.DestOut:
                break;
            case CompositeMode.SrcIn or CompositeMode.DestIn:
                backdrop.Intersect(src);
                break;
            case CompositeMode.SrcOver or CompositeMode.DestOver or CompositeMode.SrcAtop or CompositeMode.DestAtop or CompositeMode.Xor
                or CompositeMode.Plus or CompositeMode.Screen or CompositeMode.Overlay or CompositeMode.Darken or CompositeMode.Lighten
                or CompositeMode.ColorDodge or CompositeMode.ColorBurn or CompositeMode.HardLight or CompositeMode.SoftLight
                or CompositeMode.Difference or CompositeMode.Exclusion or CompositeMode.Multiply or CompositeMode.HslHue
                or CompositeMode.HslSaturation or CompositeMode.HslColor or CompositeMode.HslLuminosity:
                backdrop.Union(src);
                break;
        }
    }

    public readonly bool CustomPaletteColor(uint colorIndex, out HarfBuzz.Color color)
    {
        color = default;
        return false;
    }

    /// <summary><c>hb_paint_extents_sink_t</c>: control-point extents, one budget unit per segment.</summary>
    private struct ExtentsSink : IGlyphOutlineSink
    {
        public HbExtents Extents;
        public long BudgetRemaining;

        private bool Consume() => --BudgetRemaining >= 0;

        public void MoveTo(float x, float y)
        {
            if (Consume())
            {
                Extents.AddPoint(x, y);
            }
        }

        public void LineTo(float x, float y)
        {
            if (Consume())
            {
                Extents.AddPoint(x, y);
            }
        }

        public void QuadraticTo(float cx, float cy, float x, float y)
        {
            if (Consume())
            {
                Extents.AddPoint(cx, cy);
                Extents.AddPoint(x, y);
            }
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
        {
            if (Consume())
            {
                Extents.AddPoint(c1x, c1y);
                Extents.AddPoint(c2x, c2y);
                Extents.AddPoint(x, y);
            }
        }

        public readonly void Close()
        {
        }
    }
}

/// <summary>
/// <c>hb_paint_bounded_context_t</c> with the <c>hb_paint_bounded_get_funcs</c> callbacks: whether
/// every paint happens inside some clip.
/// </summary>
internal struct PaintBoundedContext : IPaintFuncs
{
    private bool _bounded;
    private uint _clips;
    private ulong _groups; // a stack of bits, deeper than 64 groups falls back to the list
    private int _groupDepth;
    private List<bool>? _deepGroups;

    public static PaintBoundedContext Create() => new() { _bounded = true };

    public readonly bool IsBounded => _bounded;

    public readonly void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
    }

    public readonly void PopTransform()
    {
    }

    public readonly bool ColorGlyph(uint glyph, Font font) => false;

    public void PushClipGlyph(uint glyph, Font font) => _clips++;

    public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => _clips++;

    public void PopClip()
    {
        if (_clips != 0)
        {
            _clips--;
        }
    }

    private void Paint()
    {
        if (_clips == 0)
        {
            _bounded = false;
        }
    }

    public void Color(bool isForeground, HarfBuzz.Color color) => Paint();

    public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
    {
        _clips++;
        Paint();
        PopClip();
        return true;
    }

    public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) => Paint();

    public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) => Paint();

    public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) => Paint();

    public void PushGroup()
    {
        if (_groupDepth < 64)
        {
            _groups = (_groups << 1) | (_bounded ? 1ul : 0ul);
        }
        else
        {
            (_deepGroups ??= []).Add(_bounded);
        }
        _groupDepth++;
        _bounded = true;
    }

    public void PopGroup(CompositeMode mode)
    {
        bool src = _bounded;
        // hb_vector_t::pop on an empty vector gives false (its Null object).
        bool backdrop = false;
        if (_groupDepth > 64)
        {
            backdrop = _deepGroups![^1];
            _deepGroups.RemoveAt(_deepGroups.Count - 1);
            _groupDepth--;
        }
        else if (_groupDepth > 0)
        {
            backdrop = (_groups & 1) != 0;
            _groups >>= 1;
            _groupDepth--;
        }
        _bounded = mode switch
        {
            CompositeMode.Clear => true,
            CompositeMode.Src or CompositeMode.SrcOut => src,
            CompositeMode.Dest or CompositeMode.DestOut => backdrop,
            CompositeMode.SrcIn or CompositeMode.DestIn => backdrop && src,
            CompositeMode.SrcOver or CompositeMode.DestOver or CompositeMode.SrcAtop or CompositeMode.DestAtop or CompositeMode.Xor
                or CompositeMode.Plus or CompositeMode.Screen or CompositeMode.Overlay or CompositeMode.Darken or CompositeMode.Lighten
                or CompositeMode.ColorDodge or CompositeMode.ColorBurn or CompositeMode.HardLight or CompositeMode.SoftLight
                or CompositeMode.Difference or CompositeMode.Exclusion or CompositeMode.Multiply or CompositeMode.HslHue
                or CompositeMode.HslSaturation or CompositeMode.HslColor or CompositeMode.HslLuminosity => backdrop || src,
        };
    }

    public readonly bool CustomPaletteColor(uint colorIndex, out HarfBuzz.Color color)
    {
        color = default;
        return false;
    }
}
