// Port of hb-vector-paint.{hh,cc}: hb_vector_paint_t, the color-glyph painter of hb-vector, which
// writes paint calls (COLRv0/v1, sbix and CBDT glyphs) as an SVG or PDF document. This file has
// the state both formats share (groups, the transforms and clips open in them, their bounds,
// budgets) and the public API; the formats are in VectorPaint.Svg.cs and VectorPaint.Pdf.cs.
using HarfBuzz.Raster;

namespace HarfBuzz.Vector;

/// <summary>A transform or clip open in a paint group (<c>hb_vector_paint_scope_t</c>).</summary>
internal struct VectorPaintScope
{
    public uint Start;
    public uint Length;
    public PaintTransform Ctm;
    public VectorBounds Clip;
}

/// <summary>A paint group being collected (<c>hb_vector_paint_group_t</c>).</summary>
internal sealed class VectorPaintGroup : VectorBuffer
{
    public int ScopeBase;
    public ulong Referred;
    public bool Blended;
    public VectorBounds Bounds = VectorBounds.Empty;

    public VectorPaintGroup(int capacity = 0)
        : base(capacity)
    {
    }

    public ulong Work => (ulong)(uint)Length + Referred;

    /// <summary>
    /// <c>std::move</c> out of this group: a group with its content and the same metadata, this one
    /// left without content (but keeping its metadata, as a moved-from group does).
    /// </summary>
    public VectorPaintGroup MoveOut()
    {
        var g = new VectorPaintGroup();
        CopyMetaTo(g);
        g.SwapStorage(this);
        return g;
    }

    public void CopyMetaTo(VectorPaintGroup g)
    {
        g.Precision = Precision;
        g.Overflowed = Overflowed;
        g.Base = Base;
        g.ScopeBase = ScopeBase;
        g.Referred = Referred;
        g.Blended = Blended;
        g.Bounds = Bounds;
    }
}

/// <summary>
/// The vector color-glyph painter of hb-vector (<c>hb_vector_paint_t</c>): paint funcs (pass it to
/// <see cref="Font.PaintGlyph{TPaint}"/>, or use <see cref="PaintGlyph"/>) that write an SVG or PDF document.
/// </summary>
public sealed partial class VectorPaint : IPaintFuncs, IPaintFillGlyph, IPaintBudget, IVectorBudgetOwner
{
    private readonly VectorFormat _format;
    private PaintTransform _transform = PaintTransform.Identity;
    private float _xScaleFactor = 1f, _yScaleFactor = 1f;
    private VectorExtents _extents;
    private bool _hasExtents;
    private Color _foreground = HarfBuzz.Color.FromBgra(0, 0, 0, 255);
    private Color _background = HarfBuzz.Color.FromBgra(0, 0, 0, 0);
    private int _palette;
    private readonly Dictionary<uint, Color> _customPaletteColors = [];
    private byte[] _idPrefix = [];

    private readonly VectorBuffer _defs = new(4096);
    private readonly VectorBuffer _path = new(2048);
    private readonly List<VectorPaintGroup> _groupStack = [];
    private readonly List<VectorPaintScope> _scopes = [];
    private ulong _transformGroupOpenMask;
    private uint _transformGroupDepth;
    private uint _transformGroupOverflowDepth;

    private uint _clipRectCounter;
    private uint _clipPathCounter;
    private long _budget = RasterBudget.Default;
    private long _budgetRemaining = RasterBudget.Glyph;
    private readonly VectorPathSink _clipPathSink = new();
    private bool _clipPathSinkHasExtents;
    private uint _gradientCounter;
    private uint _pathDefCount;
    private uint _groupDefCount;
    private uint _maskCounter;
    private readonly ColorStopList _colorStopsScratch = new();
    private readonly VectorPathSink _glyphSink = new();

    private VectorPaint(VectorFormat format) => _format = format;

    /// <summary><c>hb_vector_paint_create_or_fail</c>: null for <see cref="VectorFormat.Invalid"/>.</summary>
    public static VectorPaint? CreateOrFail(VectorFormat format) => format is VectorFormat.Svg or VectorFormat.Pdf ? new VectorPaint(format) : null;

    /// <summary><c>hb_vector_paint_get_format</c>.</summary>
    public VectorFormat Format => _format;

    // ---- Budget.

    /// <summary>Sets the work budget of a paint session; returns true.</summary>
    public bool SetBudget(long budget)
    {
        _budget = RasterBudget.Normalize(budget);
        RechargeBudget();
        return true;
    }

    public long Budget => _budget;

    public long BudgetRemaining => _budgetRemaining;

    ref long IPaintBudget.PaintBudgetRemaining() => ref _budgetRemaining;

    ref long IVectorBudgetOwner.BudgetRemainingRef => ref _budgetRemaining;

    private void RechargeBudget() => _budgetRemaining = _budget == RasterBudget.Default ? RasterBudget.Glyph : _budget;

    // ---- Configuration.

    /// <summary><c>hb_vector_paint_set_transform</c>.</summary>
    public void SetTransform(float xx, float yx, float xy, float yy, float dx, float dy) => _transform = new PaintTransform(xx, yx, xy, yy, dx, dy);

    /// <summary><c>hb_vector_paint_get_transform</c>.</summary>
    public PaintTransform Transform => _transform;

    /// <summary><c>hb_vector_paint_set_scale_factor</c>.</summary>
    public void SetScaleFactor(float xScaleFactor, float yScaleFactor)
    {
        _xScaleFactor = xScaleFactor > 0f ? xScaleFactor : 1f;
        _yScaleFactor = yScaleFactor > 0f ? yScaleFactor : 1f;
    }

    /// <summary><c>hb_vector_paint_get_scale_factor</c>.</summary>
    public (float X, float Y) ScaleFactor => (_xScaleFactor, _yScaleFactor);

    /// <summary><c>hb_vector_paint_set_extents</c>: grows the document extents (input space); null clears them.</summary>
    public void SetExtents(VectorExtents? extents) => VectorInternal.SetExtents(extents, _xScaleFactor, _yScaleFactor, ref _extents, ref _hasExtents);

    /// <summary><c>hb_vector_paint_get_extents</c>.</summary>
    public bool TryGetExtents(out VectorExtents extents)
    {
        extents = _extents;
        return _hasExtents;
    }

    /// <summary><c>hb_vector_paint_set_glyph_extents</c>.</summary>
    public bool SetGlyphExtents(in GlyphExtents glyphExtents) =>
        VectorInternal.SetGlyphExtentsCommon(_transform, _xScaleFactor, _yScaleFactor, glyphExtents, ref _extents, ref _hasExtents);

    /// <summary><c>hb_vector_paint_set_foreground</c> / <c>get_foreground</c>.</summary>
    public Color Foreground
    {
        get => _foreground;
        set => _foreground = value;
    }

    /// <summary><c>hb_vector_paint_set_background</c> / <c>get_background</c>.</summary>
    public Color Background
    {
        get => _background;
        set => _background = value;
    }

    /// <summary><c>hb_vector_paint_set_palette</c> / <c>get_palette</c>.</summary>
    public int Palette
    {
        get => _palette;
        set => _palette = value;
    }

    /// <summary><c>hb_vector_paint_set_custom_palette_color</c>.</summary>
    public void SetCustomPaletteColor(uint colorIndex, Color color) => _customPaletteColors[colorIndex] = color;

    /// <summary><c>hb_vector_paint_clear_custom_palette_colors</c>.</summary>
    public void ClearCustomPaletteColors() => _customPaletteColors.Clear();

    /// <summary><c>hb_vector_paint_set_precision</c> / <c>get_precision</c>: decimals of coordinates (at most 12).</summary>
    public uint Precision
    {
        get => _path.Precision;
        set
        {
            uint p = Math.Min(value, 12u);
            _defs.Precision = p;
            _path.Precision = p;
        }
    }

    /// <summary>
    /// <c>hb_vector_paint_set_svg_prefix</c>: a prefix for the SVG ids (to put several documents in one),
    /// escaped to a valid XML name; null or empty for none.
    /// </summary>
    public string SvgPrefix
    {
        get => System.Text.Encoding.UTF8.GetString(_idPrefix);
        set => SetSvgPrefix(value);
    }

    /// <summary><c>hb_vector_paint_set_svg_prefix</c> with the prefix's bytes.</summary>
    public void SetSvgPrefix(ReadOnlySpan<byte> prefix)
    {
        if (prefix.IsEmpty)
        {
            _idPrefix = [];
            return;
        }
        int nul = prefix.IndexOf((byte)0);
        if (nul >= 0)
        {
            prefix = prefix[..nul];
        }
        var b = new List<byte>(prefix.Length * 3);
        ReadOnlySpan<byte> hex = "0123456789ABCDEF"u8;
        for (int i = 0; i < prefix.Length; i++)
        {
            byte c = prefix[i];
            bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
            bool keep = letter || c == ':' || (i != 0 && ((c >= '0' && c <= '9') || c == '.' || c == '-'));
            if (keep)
            {
                b.Add(c);
            }
            else
            {
                b.Add((byte)'_');
                b.Add(hex[c >> 4]);
                b.Add(hex[c & 0xF]);
            }
        }
        _idPrefix = [.. b];
    }

    private void SetSvgPrefix(string? prefix) => SetSvgPrefix(prefix is null ? default : System.Text.Encoding.UTF8.GetBytes(prefix));

    private float Sx(float v) => v / _xScaleFactor;

    private float Sy(float v) => v / _yScaleFactor;

    // ---- Groups and scopes (hb_vector_paint_t members).

    private VectorPaintGroup CurrentGroup => _groupStack[^1];

    private VectorBuffer CurrentBody => _groupStack[^1];

    private bool EnsureInitialized()
    {
        if (_groupStack.Count != 0)
        {
            return !_groupStack[^1].InError;
        }
        _groupStack.Add(new VectorPaintGroup(4096));
        return true;
    }

    private void PushGroupState()
    {
        var group = new VectorPaintGroup
        {
            Precision = CurrentBody.Precision,
            Base = CurrentBody.Base + (uint)CurrentBody.Length,
            ScopeBase = _scopes.Count,
        };
        _groupStack.Add(group);
    }

    private PaintTransform CurrentCtm => _scopes.Count != 0 ? _scopes[^1].Ctm : PaintTransform.Identity;

    private void ScopeOpened(uint start) => ScopeOpened(start, CurrentCtm, VectorBounds.Unbounded);

    private void TransformOpened(uint start, in PaintTransform t) =>
        ScopeOpened(start, CurrentCtm.Multiply(t), VectorBounds.Unbounded);

    private void ClipOpened(uint start, HbExtents e) => ScopeOpened(start, CurrentCtm, ClipBounds(e));

    private VectorBounds ClipBounds(HbExtents e)
    {
        if (e.IsEmpty)
        {
            return VectorBounds.Empty;
        }
        VectorGeometry.TransformExtents(CurrentCtm, ref e);
        return VectorBounds.From(e);
    }

    private void ScopeOpened(uint start, in PaintTransform ctm, in VectorBounds clip)
    {
        VectorPaintGroup group = CurrentGroup;
        _scopes.Add(new VectorPaintScope { Start = start, Length = (uint)group.Length - start, Ctm = ctm, Clip = clip });
    }

    private bool ScopeClosed()
    {
        if (_scopes.Count <= CurrentGroup.ScopeBase)
        {
            return false;
        }
        _scopes.RemoveAt(_scopes.Count - 1);
        return true;
    }

    private int OpenScopesStart => CurrentGroup.ScopeBase;

    private int OpenScopesCount => Math.Max(0, _scopes.Count - CurrentGroup.ScopeBase);

    private void ScopeExtended(in HbExtents e)
    {
        if (OpenScopesCount == 0)
        {
            return;
        }
        VectorPaintGroup group = CurrentGroup;
        VectorPaintScope scope = _scopes[^1];
        if (scope.Start <= (uint)group.Length)
        {
            scope.Length = (uint)group.Length - scope.Start;
        }
        scope.Clip = ClipBounds(e);
        _scopes[^1] = scope;
    }

    private PaintTransform GroupCtm
    {
        get
        {
            int b = CurrentGroup.ScopeBase;
            if (b != 0 && b <= _scopes.Count)
            {
                return _scopes[b - 1].Ctm;
            }
            return PaintTransform.Identity;
        }
    }

    private VectorBounds OpenClips
    {
        get
        {
            VectorBounds bounds = VectorBounds.Unbounded;
            foreach (VectorPaintScope s in _scopes)
            {
                bounds.Intersect(s.Clip);
            }
            return bounds;
        }
    }

    private void Painted() => Painted(VectorBounds.Unbounded);

    private void Painted(VectorBounds bounds)
    {
        bounds.Intersect(OpenClips);
        CurrentGroup.Bounds.Union(bounds);
    }

    private void Painted(in HbExtents e) => Painted(ClipBounds(e));

    private HbBounds.BoundsStatus ClipCorners(Span<float> x, Span<float> y) => Corners(OpenClips, CurrentCtm, x, y);

    private static HbBounds.BoundsStatus Corners(in VectorBounds bounds, in PaintTransform t, Span<float> x, Span<float> y)
    {
        if (bounds.Status != HbBounds.BoundsStatus.Bounded)
        {
            return bounds.Status;
        }
        float det = (t.XX * t.YY) - (t.XY * t.YX);
        if (!(MathF.Abs(det) > 1e-12f))
        {
            return HbBounds.BoundsStatus.Unbounded;
        }
        HbExtents e = bounds.Extents;
        Span<float> xs = [e.XMin, e.XMax, e.XMax, e.XMin];
        Span<float> ys = [e.YMin, e.YMin, e.YMax, e.YMax];
        for (int i = 0; i < 4; i++)
        {
            float dx = xs[i] - t.X0, dy = ys[i] - t.Y0;
            x[i] = ((t.YY * dx) - (t.XY * dy)) / det;
            y[i] = ((-t.YX * dx) + (t.XX * dy)) / det;
        }
        return HbBounds.BoundsStatus.Bounded;
    }

    private static bool BoxAround(in VectorBounds bounds, in PaintTransform t, ref HbExtents box)
    {
        Span<float> x = stackalloc float[4];
        Span<float> y = stackalloc float[4];
        if (Corners(bounds, t, x, y) != HbBounds.BoundsStatus.Bounded)
        {
            return false;
        }
        HbExtents e = HbExtents.Void;
        for (int i = 0; i < 4; i++)
        {
            VectorGeometry.AddPoint(ref e, x[i], y[i]);
        }
        float dx = ((e.XMax - e.XMin) / 2f) + 1f, dy = ((e.YMax - e.YMin) / 2f) + 1f;
        float xmin = MathF.Floor(e.XMin - dx), ymin = MathF.Floor(e.YMin - dy);
        float xmax = MathF.Ceiling(e.XMax + dx), ymax = MathF.Ceiling(e.YMax + dy);
        if (!(float.IsFinite(xmin) && float.IsFinite(ymin) && float.IsFinite(xmax - xmin) && float.IsFinite(ymax - ymin)))
        {
            return false;
        }
        box = new HbExtents(xmin, ymin, xmax, ymax);
        return true;
    }

    private float SweepRadius(float cx, float cy, float maxRadius)
    {
        Span<float> x = stackalloc float[4];
        Span<float> y = stackalloc float[4];
        switch (ClipCorners(x, y))
        {
            case HbBounds.BoundsStatus.Empty:
                return 0f;
            case HbBounds.BoundsStatus.Unbounded:
                return maxRadius;
            case HbBounds.BoundsStatus.Bounded:
                break;
        }
        float r2 = 0f;
        for (int i = 0; i < 4; i++)
        {
            float dx = x[i] - cx, dy = y[i] - cy;
            r2 = HbFloat.Max(r2, (dx * dx) + (dy * dy));
        }
        float r = MathF.Ceiling(MathF.Sqrt(r2)) + 1f;
        if (!(r <= maxRadius))
        {
            return maxRadius;
        }
        return r;
    }

    /// <summary><c>close_scopes</c>: closes the scopes open in the current group, copying their opening text.</summary>
    private uint CloseScopes(ReadOnlySpan<byte> closer, VectorBuffer opening)
    {
        VectorPaintGroup group = CurrentGroup;
        int first = OpenScopesStart;
        int count = OpenScopesCount;
        for (int i = 0; i < count; i++)
        {
            VectorPaintScope scope = _scopes[first + i];
            if (scope.Start > (uint)group.Length || scope.Length > (uint)group.Length - scope.Start)
            {
                group.Overflowed = true;
                return 0;
            }
            opening.Append(group.Span.Slice((int)scope.Start, (int)scope.Length));
        }
        for (int i = 0; i < count; i++)
        {
            group.Append(closer);
        }
        return (uint)count;
    }

    private void ReopenScopes(VectorBuffer opening)
    {
        VectorPaintGroup group = CurrentGroup;
        int offset = 0;
        int first = OpenScopesStart;
        int count = OpenScopesCount;
        for (int i = 0; i < count; i++)
        {
            VectorPaintScope scope = _scopes[first + i];
            if (opening.InError || scope.Length > (uint)(opening.Length - offset))
            {
                group.Overflowed = true;
                return;
            }
            scope.Start = (uint)group.Length;
            group.Append(opening.Span.Slice(offset, (int)scope.Length));
            offset += (int)scope.Length;
            _scopes[first + i] = scope;
        }
    }

    private bool Affords(ulong more)
    {
        foreach (VectorPaintGroup g in _groupStack)
        {
            more += g.Work;
        }
        return more <= VectorBuffer.MaxDocumentSize;
    }

    private bool FetchColorStops(ColorLine colorLine)
    {
        if (colorLine.Stops.Length == 0)
        {
            _colorStopsScratch.Clear();
            return false;
        }
        _colorStopsScratch.CopyFrom(colorLine.Stops);
        return true;
    }

    private void PremultiplyColorStops()
    {
        var output = new ColorStopList();
        if (PaintHelpers.PremultiplyColorStops(_colorStopsScratch.Span, output))
        {
            _colorStopsScratch.Swap(output);
        }
    }

    private void PremultiplySweepColorStops(PaintExtend extend, float span)
    {
        var output = new ColorStopList();
        if (PaintHelpers.PremultiplySweepColorStops(_colorStopsScratch.Span, extend, span, output))
        {
            _colorStopsScratch.Swap(output);
        }
    }

    /// <summary>Draws a glyph outline into <see cref="_path"/> (cleared first) as the paint's path sink does.</summary>
    private HbExtents DrawGlyphPath(Font font, uint glyph)
    {
        _path.Clear();
        if (_budgetRemaining < 0)
        {
            return HbExtents.Void;
        }
        _glyphSink.Set(_format, _path, Precision, _xScaleFactor, _yScaleFactor, this, trackExtents: true);
        var session = new DrawSession<VectorPathSink>(_glyphSink);
        font.DrawGlyph(glyph, ref session, ref _budgetRemaining);
        session.End();
        return _glyphSink.Extents;
    }

    // ---- Public API.

    private bool PaintGlyphImpl(Font font, uint glyph, VectorExtentsMode extentsMode, bool fallible)
    {
        if (extentsMode == VectorExtentsMode.Expand && font.TryGetGlyphExtents(glyph, out GlyphExtents ge))
        {
            VectorInternal.SetGlyphExtentsCommon(_transform, _xScaleFactor, _yScaleFactor, ge, ref _extents, ref _hasExtents);
        }
        PushTransform(_transform.XX, _transform.YX, _transform.XY, _transform.YY, _transform.X0, _transform.Y0);
        VectorPaint self = this;
        bool ret = true;
        if (fallible)
        {
            ret = font.TryPaintGlyph(glyph, ref self, (uint)_palette, _foreground);
        }
        else
        {
            font.PaintGlyph(glyph, ref self, (uint)_palette, _foreground);
        }
        PopTransform();
        return ret;
    }

    /// <summary><c>hb_vector_paint_glyph_or_fail</c>: false if the glyph has no color paint.</summary>
    public bool PaintGlyphOrFail(Font font, uint glyph, VectorExtentsMode extentsMode) => PaintGlyphImpl(font, glyph, extentsMode, true);

    /// <summary><c>hb_vector_paint_glyph</c>: paints the glyph, an outline glyph in the foreground.</summary>
    public void PaintGlyph(Font font, uint glyph, VectorExtentsMode extentsMode) => PaintGlyphImpl(font, glyph, extentsMode, false);

    /// <summary><c>hb_vector_paint_render</c>: the SVG or PDF document, or null; clears the session.</summary>
    public byte[]? Render()
    {
        try
        {
            return _format switch
            {
                VectorFormat.Svg => RenderSvg(),
                VectorFormat.Pdf => RenderPdf(),
                _ => null,
            };
        }
        finally
        {
            Clear();
        }
    }

    /// <summary><c>hb_vector_paint_clear</c>: drops what was painted and the extents.</summary>
    public void Clear()
    {
        _extents = default;
        _hasExtents = false;
        _pdfResources = null;
        _defs.Clear();
        _path.Clear();
        _groupStack.Clear();
        _scopes.Clear();
        _transformGroupOpenMask = 0;
        _transformGroupDepth = 0;
        _transformGroupOverflowDepth = 0;
        _clipRectCounter = 0;
        _clipPathCounter = 0;
        RechargeBudget();
        _gradientCounter = 0;
        _pathDefCount = 0;
        _groupDefCount = 0;
        _maskCounter = 0;
        _colorStopsScratch.Clear();
    }

    /// <summary><c>hb_vector_paint_reset</c>: also resets the configuration.</summary>
    public void Reset()
    {
        _transform = PaintTransform.Identity;
        _xScaleFactor = 1f;
        _yScaleFactor = 1f;
        _foreground = HarfBuzz.Color.FromBgra(0, 0, 0, 255);
        _background = HarfBuzz.Color.FromBgra(0, 0, 0, 0);
        _palette = 0;
        _idPrefix = [];
        ClearCustomPaletteColors();
        Precision = 2;
        _budget = RasterBudget.Default;
        Clear();
    }

    // ---- Paint funcs: dispatch to the format.

    public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfPushTransform(xx, yx, xy, yy, dx, dy);
        }
        else
        {
            SvgPushTransform(xx, yx, xy, yy, dx, dy);
        }
    }

    public void PopTransform()
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfPopTransform();
        }
        else
        {
            SvgPopTransform();
        }
    }

    /// <summary>Declines, so that nested color glyphs are painted inline under the current walk's limits.</summary>
    public bool ColorGlyph(uint glyph, Font font) => false;

    public void FillGlyph(uint glyph, Font font, bool isForeground, Color color)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfFillGlyph(glyph, font, color);
        }
        else
        {
            SvgFillGlyph(glyph, font, color);
        }
    }

    public void PushClipGlyph(uint glyph, Font font)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfPushClipGlyph(glyph, font);
        }
        else
        {
            SvgPushClipGlyph(glyph, font);
        }
    }

    public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfPushClipRectangle(xMin, yMin, xMax, yMax);
        }
        else
        {
            SvgPushClipRectangle(xMin, yMin, xMax, yMax);
        }
    }

    /// <summary>
    /// <c>hb_paint_push_clip_path_start</c>: the sink to draw a clip path into (font scale, with
    /// HarfBuzz's draw-state semantics), or null; finish with <see cref="PushClipPathEnd"/>.
    /// </summary>
    public IGlyphOutlineSink? PushClipPathStart() => _format == VectorFormat.Pdf ? PdfPushClipPathStart() : SvgPushClipPathStart();

    /// <summary><c>hb_paint_push_clip_path_end</c>.</summary>
    public void PushClipPathEnd()
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfPushClipPathEnd();
        }
        else
        {
            SvgPushClipPathEnd();
        }
    }

    public void PopClip()
    {
        if (!EnsureInitialized())
        {
            return;
        }
        if (ScopeClosed())
        {
            CurrentBody.Append(_format == VectorFormat.Pdf ? "Q\n"u8 : "</g>\n"u8);
        }
    }

    public void Color(bool isForeground, Color color)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfColor(color);
        }
        else
        {
            SvgColor(color);
        }
    }

    public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) =>
        _format == VectorFormat.Pdf ? PdfImage(data, width, height, format, extents) : SvgImage(data, width, height, format, extents);

    public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfLinearGradient(colorLine, x0, y0, x1, y1, x2, y2);
        }
        else
        {
            SvgLinearGradient(colorLine, x0, y0, x1, y1, x2, y2);
        }
    }

    public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfRadialGradient(colorLine, x0, y0, r0, x1, y1, r1);
        }
        else
        {
            SvgRadialGradient(colorLine, x0, y0, r0, x1, y1, r1);
        }
    }

    public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfSweepGradient(colorLine, x0, y0, startAngle, endAngle);
        }
        else
        {
            SvgSweepGradient(colorLine, x0, y0, startAngle, endAngle);
        }
    }

    public void PushGroup()
    {
        if (!EnsureInitialized())
        {
            return;
        }
        PushGroupState();
    }

    public void PopGroup(CompositeMode mode)
    {
        if (_format == VectorFormat.Pdf)
        {
            PdfPopGroup(mode);
        }
        else
        {
            SvgPopGroup(mode);
        }
    }

    public bool CustomPaletteColor(uint colorIndex, out Color color) => _customPaletteColors.TryGetValue(colorIndex, out color);
}
