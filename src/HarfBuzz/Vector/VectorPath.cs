// Port of hb-vector-path.{hh,cc} and the public types of hb-vector.h: the path sink that serializes
// draw calls as SVG path data or PDF path operators, used by the paint backends for glyph outlines
// and clip paths.
namespace HarfBuzz.Vector;

/// <summary>Output formats of hb-vector (<c>hb_vector_format_t</c>, their tags).</summary>
public enum VectorFormat : uint
{
    Invalid = 0,

    /// <summary><c>HB_VECTOR_FORMAT_SVG</c> ('svg ').</summary>
    Svg = 0x73766720,

    /// <summary><c>HB_VECTOR_FORMAT_PDF</c> ('pdf ').</summary>
    Pdf = 0x70646620,
}

/// <summary>A rectangle in output space (<c>hb_vector_extents_t</c>), y up.</summary>
public record struct VectorExtents(float X, float Y, float Width, float Height);

/// <summary>Whether drawing a glyph grows the document's extents (<c>hb_vector_extents_mode_t</c>).</summary>
public enum VectorExtentsMode
{
    None = 0,
    Expand = 1,
}

/// <summary>Who owns the live budget a <see cref="VectorPathSink"/> charges.</summary>
internal interface IVectorBudgetOwner
{
    ref long BudgetRemainingRef { get; }
}

/// <summary>
/// <c>hb_vector_path_sink_t</c> with the SVG and PDF path draw funcs: an outline sink, with HarfBuzz's
/// draw-state semantics, that appends path data to <see cref="Path"/>. Coordinates are divided by the
/// scale factors; PDF has no quadratic segments, so they are written as cubics.
/// </summary>
internal sealed class VectorPathSink : IGlyphOutlineSink, IDrawEmitter
{
    public VectorFormat Format;
    public VectorBuffer Path = null!;
    public uint Precision;
    public float XScale = 1f, YScale = 1f;

    /// <summary>The budget charged (<c>budget</c>), or null for none.</summary>
    public IVectorBudgetOwner? BudgetOwner;

    /// <summary>Whether <see cref="Extents"/> is grown with the points written (<c>extents</c> not null).</summary>
    public bool TrackExtents;

    public HbExtents Extents = HbExtents.Void;

    private DrawState _st;

    public void Set(VectorFormat format, VectorBuffer path, uint precision, float xScale, float yScale, IVectorBudgetOwner? budget, bool trackExtents)
    {
        Format = format;
        Path = path;
        Precision = precision;
        XScale = xScale;
        YScale = yScale;
        BudgetOwner = budget;
        TrackExtents = trackExtents;
        Extents = HbExtents.Void;
        _st = default;
    }

    private bool BeginCommand() => !Path.InError && !(BudgetOwner is not null && BudgetOwner.BudgetRemainingRef < 0);

    private void EndCommand()
    {
        if (BudgetOwner is null)
        {
            return;
        }
        if (Path.InError)
        {
            BudgetOwner.BudgetRemainingRef = 0;
        }
    }

    private void AppendXy(float x, float y)
    {
        Path.AppendNum(x / XScale, Precision);
        Path.AppendC(Format == VectorFormat.Pdf ? ' ' : ',');
        Path.AppendNum(y / YScale, Precision);
        if (TrackExtents)
        {
            VectorGeometry.AddPoint(ref Extents, x / XScale, y / YScale);
        }
    }

    // ---- IGlyphOutlineSink: hb_draw_* with the sink's own draw state.

    public void MoveTo(float x, float y) => DrawStateMachine.MoveTo(this, ref _st, x, y);

    public void LineTo(float x, float y) => DrawStateMachine.LineTo(this, ref _st, x, y);

    public void QuadraticTo(float cx, float cy, float x, float y) => DrawStateMachine.QuadraticTo(this, ref _st, cx, cy, x, y);

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
        DrawStateMachine.CubicTo(this, ref _st, c1x, c1y, c2x, c2y, x, y);

    public void Close() => DrawStateMachine.ClosePath(this, ref _st);

    // ---- The draw funcs.

    void IDrawEmitter.EmitMoveTo(ref DrawState st, float x, float y)
    {
        if (!BeginCommand())
        {
            return;
        }
        if (Format == VectorFormat.Pdf)
        {
            AppendXy(x, y);
            Path.Append(" m\n"u8);
        }
        else
        {
            Path.AppendC('M');
            AppendXy(x, y);
        }
        EndCommand();
    }

    void IDrawEmitter.EmitLineTo(ref DrawState st, float x, float y)
    {
        if (!BeginCommand())
        {
            return;
        }
        if (Format == VectorFormat.Pdf)
        {
            AppendXy(x, y);
            Path.Append(" l\n"u8);
        }
        else
        {
            Path.AppendC('L');
            AppendXy(x, y);
        }
        EndCommand();
    }

    void IDrawEmitter.EmitQuadraticTo(ref DrawState st, float cx, float cy, float x, float y)
    {
        if (Format == VectorFormat.Pdf)
        {
            DrawStateMachine.QuadraticAsCubic(this, ref st, cx, cy, x, y);
            return;
        }
        if (!BeginCommand())
        {
            return;
        }
        Path.AppendC('Q');
        AppendXy(cx, cy);
        Path.AppendC(' ');
        AppendXy(x, y);
        EndCommand();
    }

    void IDrawEmitter.EmitCubicTo(ref DrawState st, float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        if (!BeginCommand())
        {
            return;
        }
        if (Format == VectorFormat.Pdf)
        {
            AppendXy(c1x, c1y);
            Path.AppendC(' ');
            AppendXy(c2x, c2y);
            Path.AppendC(' ');
            AppendXy(x, y);
            Path.Append(" c\n"u8);
        }
        else
        {
            Path.AppendC('C');
            AppendXy(c1x, c1y);
            Path.AppendC(' ');
            AppendXy(c2x, c2y);
            Path.AppendC(' ');
            AppendXy(x, y);
        }
        EndCommand();
    }

    void IDrawEmitter.EmitClosePath(ref DrawState st)
    {
        if (!BeginCommand())
        {
            return;
        }
        if (Format == VectorFormat.Pdf)
        {
            Path.Append("h\n"u8);
        }
        else
        {
            Path.AppendC('Z');
        }
        EndCommand();
    }
}

/// <summary>The hb-geometry.hh operations hb-vector uses, with <c>hb_min</c>/<c>hb_max</c>'s NaN behavior.</summary>
internal static class VectorGeometry
{
    /// <summary><c>hb_extents_t::add_point</c>.</summary>
    public static void AddPoint(ref HbExtents e, float x, float y)
    {
        if (e.IsVoid)
        {
            e.XMin = e.XMax = x;
            e.YMin = e.YMax = y;
        }
        else
        {
            e.XMin = HbFloat.Min(e.XMin, x);
            e.YMin = HbFloat.Min(e.YMin, y);
            e.XMax = HbFloat.Max(e.XMax, x);
            e.YMax = HbFloat.Max(e.YMax, y);
        }
    }

    /// <summary><c>hb_extents_t::union_</c>.</summary>
    public static void Union(ref HbExtents e, in HbExtents o)
    {
        if (o.IsEmpty)
        {
            return;
        }
        if (e.IsEmpty)
        {
            e = o;
            return;
        }
        e.XMin = HbFloat.Min(e.XMin, o.XMin);
        e.YMin = HbFloat.Min(e.YMin, o.YMin);
        e.XMax = HbFloat.Max(e.XMax, o.XMax);
        e.YMax = HbFloat.Max(e.YMax, o.YMax);
    }

    /// <summary><c>hb_extents_t::intersect</c>.</summary>
    public static void Intersect(ref HbExtents e, in HbExtents o)
    {
        if (o.IsEmpty || e.IsEmpty)
        {
            e = HbExtents.Void;
            return;
        }
        e.XMin = HbFloat.Max(e.XMin, o.XMin);
        e.YMin = HbFloat.Max(e.YMin, o.YMin);
        e.XMax = HbFloat.Min(e.XMax, o.XMax);
        e.YMax = HbFloat.Min(e.YMax, o.YMax);
    }

    /// <summary><c>hb_transform_t::transform_point</c>: <c>x0 + xx * x + xy * y</c>.</summary>
    public static (float X, float Y) TransformPoint(in PaintTransform t, float x, float y) =>
        (t.X0 + (t.XX * x) + (t.XY * y), t.Y0 + (t.YX * x) + (t.YY * y));

    /// <summary><c>hb_transform_t::transform_extents</c>.</summary>
    public static void TransformExtents(in PaintTransform t, ref HbExtents e)
    {
        if (e.IsVoid)
        {
            return;
        }
        float x0 = e.XMin, y0 = e.YMin, x1 = e.XMax, y1 = e.YMax;
        e = HbExtents.Void;
        (float X, float Y) p = TransformPoint(t, x0, y0);
        AddPoint(ref e, p.X, p.Y);
        p = TransformPoint(t, x0, y1);
        AddPoint(ref e, p.X, p.Y);
        p = TransformPoint(t, x1, y0);
        AddPoint(ref e, p.X, p.Y);
        p = TransformPoint(t, x1, y1);
        AddPoint(ref e, p.X, p.Y);
    }

    /// <summary><c>hb_extents_t (const hb_glyph_extents_t &amp;)</c>.</summary>
    public static HbExtents FromGlyphExtents(in GlyphExtents g)
    {
        double x0 = g.XBearing, y0 = g.YBearing;
        double x1 = x0 + g.Width, y1 = y0 + g.Height;
        return new HbExtents((float)HbFloat.Min(x0, x1), (float)HbFloat.Min(y0, y1), (float)HbFloat.Max(x0, x1), (float)HbFloat.Max(y0, y1));
    }
}

/// <summary><c>hb_bounds_t&lt;float&gt;</c> with <see cref="VectorGeometry"/>'s exact extents arithmetic.</summary>
internal struct VectorBounds
{
    public HbBounds.BoundsStatus Status;
    public HbExtents Extents;

    public static VectorBounds Unbounded => new() { Status = HbBounds.BoundsStatus.Unbounded, Extents = HbExtents.Void };

    public static VectorBounds Empty => new() { Status = HbBounds.BoundsStatus.Empty, Extents = HbExtents.Void };

    public static VectorBounds From(in HbExtents e) => new()
    {
        Status = e.IsEmpty ? HbBounds.BoundsStatus.Empty : HbBounds.BoundsStatus.Bounded,
        Extents = e,
    };

    public void Union(in VectorBounds o)
    {
        if (o.Status == HbBounds.BoundsStatus.Unbounded)
        {
            Status = HbBounds.BoundsStatus.Unbounded;
        }
        else if (o.Status == HbBounds.BoundsStatus.Bounded)
        {
            if (Status == HbBounds.BoundsStatus.Empty)
            {
                this = o;
            }
            else if (Status == HbBounds.BoundsStatus.Bounded)
            {
                VectorGeometry.Union(ref Extents, o.Extents);
            }
        }
    }

    public void Intersect(in VectorBounds o)
    {
        if (o.Status == HbBounds.BoundsStatus.Empty)
        {
            Status = HbBounds.BoundsStatus.Empty;
        }
        else if (o.Status == HbBounds.BoundsStatus.Bounded)
        {
            if (Status == HbBounds.BoundsStatus.Unbounded)
            {
                this = o;
            }
            else if (Status == HbBounds.BoundsStatus.Bounded)
            {
                VectorGeometry.Intersect(ref Extents, o.Extents);
                if (Extents.IsEmpty)
                {
                    Status = HbBounds.BoundsStatus.Empty;
                }
            }
        }
    }
}
