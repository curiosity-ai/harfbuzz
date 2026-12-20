// Port of hb-vector-draw.{hh,cc} and hb-vector-internal.hh: hb_vector_draw_t, which writes glyph
// outlines as SVG paths or PDF path operators, one path per foreground color, and renders an SVG or
// PDF document of the accumulated extents.
using System.Globalization;
using HarfBuzz.Raster;

namespace HarfBuzz.Vector;

/// <summary>Helpers of hb-vector-internal.hh.</summary>
internal static class VectorInternal
{
    /// <summary>The PDF header, with a comment of four bytes over 127 that marks the file as binary.</summary>
    public static ReadOnlySpan<byte> PdfHeader => [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A, 0x25, 0xC0, 0xC1, 0xC2, 0xC3, 0x0A];

    /// <summary><c>hb_vector_transform_point</c>.</summary>
    public static (float X, float Y) TransformPoint(in PaintTransform t, float xScale, float yScale, float x, float y)
    {
        (float tx, float ty) = VectorGeometry.TransformPoint(t, x, y);
        return (tx / xScale, ty / yScale);
    }

    /// <summary><c>hb_vector_set_glyph_extents_common</c>: grows <paramref name="extents"/> by the transformed glyph box.</summary>
    public static bool SetGlyphExtentsCommon(in PaintTransform t, float xScale, float yScale, in GlyphExtents ge,
        ref VectorExtents extents, ref bool hasExtents)
    {
        float x0 = ge.XBearing;
        float y0 = ge.YBearing;
        float x1 = x0 + ge.Width;
        float y1 = y0 + ge.Height;
        Span<float> px = [x0, x0, x1, x1];
        Span<float> py = [y0, y1, y0, y1];
        (float tx, float ty) = TransformPoint(t, xScale, yScale, px[0], py[0]);
        float txMin = tx, txMax = tx, tyMin = ty, tyMax = ty;
        for (int i = 1; i < 4; i++)
        {
            (tx, ty) = TransformPoint(t, xScale, yScale, px[i], py[i]);
            txMin = HbFloat.Min(txMin, tx);
            txMax = HbFloat.Max(txMax, tx);
            tyMin = HbFloat.Min(tyMin, ty);
            tyMax = HbFloat.Max(tyMax, ty);
        }
        if (txMax <= txMin || tyMax <= tyMin)
        {
            return false;
        }
        if (hasExtents)
        {
            float ex0 = HbFloat.Min(extents.X, txMin);
            float ey0 = HbFloat.Min(extents.Y, tyMin);
            float ex1 = HbFloat.Max(extents.X + extents.Width, txMax);
            float ey1 = HbFloat.Max(extents.Y + extents.Height, tyMax);
            extents = new VectorExtents(ex0, ey0, ex1 - ex0, ey1 - ey0);
        }
        else
        {
            extents = new VectorExtents(txMin, tyMin, txMax - txMin, tyMax - tyMin);
            hasExtents = true;
        }
        return true;
    }

    /// <summary><c>hb_vector_draw_set_extents</c> / <c>hb_vector_paint_set_extents</c>.</summary>
    public static void SetExtents(in VectorExtents? extents, float xScale, float yScale, ref VectorExtents current, ref bool hasExtents)
    {
        if (extents is not { } x)
        {
            current = default;
            hasExtents = false;
            return;
        }
        if (x.Width == 0f || x.Height == 0f)
        {
            return;
        }
        float x0 = x.X / xScale;
        float y0 = x.Y / yScale;
        float x1 = x0 + (x.Width / xScale);
        float y1 = y0 + (x.Height / yScale);
        var e = new VectorExtents(HbFloat.Min(x0, x1), HbFloat.Min(y0, y1), MathF.Abs(x1 - x0), MathF.Abs(y1 - y0));
        if (hasExtents)
        {
            float ex0 = HbFloat.Min(current.X, e.X);
            float ey0 = HbFloat.Min(current.Y, e.Y);
            float ex1 = HbFloat.Max(current.X + current.Width, e.X + e.Width);
            float ey1 = HbFloat.Max(current.Y + current.Height, e.Y + e.Height);
            current = new VectorExtents(ex0, ey0, ex1 - ex0, ey1 - ey0);
        }
        else
        {
            current = e;
            hasExtents = true;
        }
    }

    /// <summary>The object table and trailer of a PDF of <paramref name="objects"/> bodies (objects 1 to n).</summary>
    public static void AppendXref(VectorBuffer output, ReadOnlySpan<uint> offsets, uint xrefOffset)
    {
        output.Append("xref\n0 "u8);
        output.AppendUnsigned((uint)offsets.Length + 1);
        output.Append("\n0000000000 65535 f \n"u8);
        Span<byte> tmp = stackalloc byte[20];
        foreach (uint o in offsets)
        {
            o.TryFormat(tmp, out _, "D10", CultureInfo.InvariantCulture);
            " 00000 n \n"u8.CopyTo(tmp[10..]);
            output.Append(tmp);
        }
        output.Append("trailer\n<< /Size "u8);
        output.AppendUnsigned((uint)offsets.Length + 1);
        output.Append(" /Root 1 0 R >>\nstartxref\n"u8);
        output.AppendUnsigned(xrefOffset);
        output.Append("\n%%EOF\n"u8);
    }
}

/// <summary>
/// The vector outline writer of hb-vector (<c>hb_vector_draw_t</c>): accumulates glyph outlines (or
/// <see cref="IGlyphOutlineSink"/> calls, with HarfBuzz's draw-state semantics), transformed and
/// divided by the scale factors, and renders them as an SVG or PDF document.
/// </summary>
public sealed class VectorDraw : IGlyphOutlineSink, IDrawEmitter
{
    private readonly VectorFormat _format;
    private PaintTransform _transform = PaintTransform.Identity;
    private float _xScaleFactor = 1f, _yScaleFactor = 1f;
    private VectorExtents _extents;
    private bool _hasExtents;
    private Color _foreground = Color.FromBgra(0, 0, 0, 255);
    private Color _background = Color.FromBgra(0, 0, 0, 0);

    private readonly VectorBuffer _defs = new(2048);
    private readonly VectorBuffer _body = new(8192);
    private readonly VectorBuffer _path = new(2048);
    private readonly VectorBuffer _pdfExtgstateDict = new();
    private uint _pdfExtgstateCount;

    private long _budget = RasterBudget.Default;
    private long _budgetRemaining = RasterBudget.Glyph;

    private DrawState _st;

    private VectorDraw(VectorFormat format) => _format = format;

    /// <summary><c>hb_vector_draw_create_or_fail</c>: null for <see cref="VectorFormat.Invalid"/>.</summary>
    public static VectorDraw? CreateOrFail(VectorFormat format) => format is VectorFormat.Svg or VectorFormat.Pdf ? new VectorDraw(format) : null;

    /// <summary><c>hb_vector_draw_get_format</c>.</summary>
    public VectorFormat Format => _format;

    /// <summary>Sets the outline work budget of a draw session; returns true.</summary>
    public bool SetBudget(long budget)
    {
        _budget = RasterBudget.Normalize(budget);
        RechargeBudget();
        return true;
    }

    public long Budget => _budget;

    public long BudgetRemaining => _budgetRemaining;

    private void RechargeBudget() => _budgetRemaining = _budget == RasterBudget.Default ? RasterBudget.Glyph : _budget;

    /// <summary><c>hb_vector_draw_set_transform</c>.</summary>
    public void SetTransform(float xx, float yx, float xy, float yy, float dx, float dy) => _transform = new PaintTransform(xx, yx, xy, yy, dx, dy);

    /// <summary><c>hb_vector_draw_get_transform</c>.</summary>
    public PaintTransform Transform => _transform;

    /// <summary><c>hb_vector_draw_set_scale_factor</c>.</summary>
    public void SetScaleFactor(float xScaleFactor, float yScaleFactor)
    {
        _xScaleFactor = xScaleFactor > 0f ? xScaleFactor : 1f;
        _yScaleFactor = yScaleFactor > 0f ? yScaleFactor : 1f;
    }

    /// <summary><c>hb_vector_draw_get_scale_factor</c>.</summary>
    public (float X, float Y) ScaleFactor => (_xScaleFactor, _yScaleFactor);

    /// <summary>
    /// <c>hb_vector_draw_set_extents</c>: grows the document extents by <paramref name="extents"/>, in input
    /// space (divided by the scale factors); null clears them.
    /// </summary>
    public void SetExtents(VectorExtents? extents) => VectorInternal.SetExtents(extents, _xScaleFactor, _yScaleFactor, ref _extents, ref _hasExtents);

    /// <summary><c>hb_vector_draw_get_extents</c>.</summary>
    public bool TryGetExtents(out VectorExtents extents)
    {
        extents = _extents;
        return _hasExtents;
    }

    /// <summary><c>hb_vector_draw_set_glyph_extents</c>: grows the extents by the transformed glyph box.</summary>
    public bool SetGlyphExtents(in GlyphExtents glyphExtents) =>
        VectorInternal.SetGlyphExtentsCommon(_transform, _xScaleFactor, _yScaleFactor, glyphExtents, ref _extents, ref _hasExtents);

    /// <summary><c>hb_vector_draw_set_precision</c>: decimals of coordinates (at most 12).</summary>
    public uint Precision
    {
        get => _path.Precision;
        set
        {
            uint p = Math.Min(value, 12u);
            _defs.Precision = p;
            _body.Precision = p;
            _path.Precision = p;
        }
    }

    /// <summary><c>hb_vector_draw_set_foreground</c>: ends the current path, which keeps its color.</summary>
    public Color Foreground
    {
        get => _foreground;
        set
        {
            FlushPath();
            _foreground = value;
        }
    }

    /// <summary><c>hb_vector_draw_set_background</c>.</summary>
    public Color Background
    {
        get => _background;
        set => _background = value;
    }

    /// <summary><c>hb_vector_draw_new_path</c>: ends the current path.</summary>
    public void NewPath() => FlushPath();

    private void FlushPath()
    {
        if (_path.Length == 0)
        {
            return;
        }
        if (_format == VectorFormat.Pdf)
        {
            FlushPathPdf();
        }
        else if (_format == VectorFormat.Svg)
        {
            FlushPathSvg();
        }
        _path.Shrink(0);
    }

    private uint AddPdfExtgstateAlpha(float alpha)
    {
        uint gsIdx = _pdfExtgstateCount++;
        _pdfExtgstateDict.Append("/GS"u8);
        _pdfExtgstateDict.AppendUnsigned(gsIdx);
        _pdfExtgstateDict.Append(" << /Type /ExtGState /ca "u8);
        _pdfExtgstateDict.AppendNum(alpha, 4);
        _pdfExtgstateDict.Append(" >> "u8);
        return gsIdx;
    }

    private void FlushPathPdf()
    {
        uint a = _foreground.Alpha;
        if (a < 255)
        {
            _body.Append("q\n/GS"u8);
            _body.AppendUnsigned(AddPdfExtgstateAlpha(a / 255f));
            _body.Append(" gs\n"u8);
        }
        _body.AppendNum(_foreground.Red / 255f, 4);
        _body.AppendC(' ');
        _body.AppendNum(_foreground.Green / 255f, 4);
        _body.AppendC(' ');
        _body.AppendNum(_foreground.Blue / 255f, 4);
        _body.Append(" rg\n"u8);
        _body.Append(_path);
        _body.Append("f\n"u8);
        if (a < 255)
        {
            _body.Append("Q\n"u8);
        }
    }

    private void FlushPathSvg()
    {
        _body.Append("<path d=\""u8);
        _body.Append(_path);
        _body.Append("\" fill=\""u8);
        _body.AppendSvgColor(_foreground, true);
        _body.Append("\"/>\n"u8);
    }

    /// <summary><c>hb_vector_draw_glyph_or_fail</c>: draws a glyph as a new path; false if it has no outline.</summary>
    public bool DrawGlyphOrFail(Font font, uint glyph, VectorExtentsMode extentsMode)
    {
        if (extentsMode == VectorExtentsMode.Expand && font.TryGetGlyphExtents(glyph, out GlyphExtents ge))
        {
            VectorInternal.SetGlyphExtentsCommon(_transform, _xScaleFactor, _yScaleFactor, ge, ref _extents, ref _hasExtents);
        }
        NewPath();
        var session = new DrawSession<VectorDraw>(this);
        bool ret = font.DrawGlyph(glyph, ref session, ref _budgetRemaining);
        session.End();
        return ret;
    }

    /// <summary><c>hb_vector_draw_glyph</c>.</summary>
    public void DrawGlyph(Font font, uint glyph, VectorExtentsMode extentsMode) => DrawGlyphOrFail(font, glyph, extentsMode);

    // ---- Draw funcs.

    public void MoveTo(float x, float y) => DrawStateMachine.MoveTo(this, ref _st, x, y);

    public void LineTo(float x, float y) => DrawStateMachine.LineTo(this, ref _st, x, y);

    public void QuadraticTo(float cx, float cy, float x, float y) => DrawStateMachine.QuadraticTo(this, ref _st, cx, cy, x, y);

    public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) =>
        DrawStateMachine.CubicTo(this, ref _st, c1x, c1y, c2x, c2y, x, y);

    /// <summary>Closes the path, drawing the closing line if it does not end where it started.</summary>
    public void Close() => DrawStateMachine.ClosePath(this, ref _st);

    private bool BeginPathCommand() => _budgetRemaining >= 0 && !_path.InError;

    private void EndPathCommand()
    {
        if (_path.InError)
        {
            _budgetRemaining = 0;
        }
    }

    private void AppendXy(float x, float y, char sep)
    {
        (float tx, float ty) = VectorInternal.TransformPoint(_transform, _xScaleFactor, _yScaleFactor, x, y);
        _path.AppendNum(tx, _path.Precision);
        _path.AppendC(sep);
        _path.AppendNum(ty, _path.Precision);
    }

    void IDrawEmitter.EmitMoveTo(ref DrawState st, float x, float y)
    {
        if (!BeginPathCommand())
        {
            return;
        }
        if (_format == VectorFormat.Pdf)
        {
            AppendXy(x, y, ' ');
            _path.Append(" m\n"u8);
        }
        else
        {
            _path.AppendC('M');
            AppendXy(x, y, ',');
        }
        EndPathCommand();
    }

    void IDrawEmitter.EmitLineTo(ref DrawState st, float x, float y)
    {
        if (!BeginPathCommand())
        {
            return;
        }
        if (_format == VectorFormat.Pdf)
        {
            AppendXy(x, y, ' ');
            _path.Append(" l\n"u8);
        }
        else
        {
            _path.AppendC('L');
            AppendXy(x, y, ',');
        }
        EndPathCommand();
    }

    void IDrawEmitter.EmitQuadraticTo(ref DrawState st, float cx, float cy, float x, float y)
    {
        if (_format == VectorFormat.Pdf)
        {
            DrawStateMachine.QuadraticAsCubic(this, ref st, cx, cy, x, y);
            return;
        }
        if (!BeginPathCommand())
        {
            return;
        }
        _path.AppendC('Q');
        AppendXy(cx, cy, ',');
        _path.AppendC(' ');
        AppendXy(x, y, ',');
        EndPathCommand();
    }

    void IDrawEmitter.EmitCubicTo(ref DrawState st, float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        if (!BeginPathCommand())
        {
            return;
        }
        if (_format == VectorFormat.Pdf)
        {
            AppendXy(c1x, c1y, ' ');
            _path.AppendC(' ');
            AppendXy(c2x, c2y, ' ');
            _path.AppendC(' ');
            AppendXy(x, y, ' ');
            _path.Append(" c\n"u8);
        }
        else
        {
            _path.AppendC('C');
            AppendXy(c1x, c1y, ',');
            _path.AppendC(' ');
            AppendXy(c2x, c2y, ',');
            _path.AppendC(' ');
            AppendXy(x, y, ',');
        }
        EndPathCommand();
    }

    void IDrawEmitter.EmitClosePath(ref DrawState st)
    {
        if (!BeginPathCommand())
        {
            return;
        }
        if (_format == VectorFormat.Pdf)
        {
            _path.Append("h\n"u8);
        }
        else
        {
            _path.AppendC('Z');
        }
        EndPathCommand();
    }

    // ---- Render.

    private byte[]? RenderPdf()
    {
        FlushPath();
        if (!_hasExtents)
        {
            return null;
        }
        float ex = _extents.X, ey = _extents.Y, ew = _extents.Width, eh = _extents.Height;
        var stream = new VectorBuffer(_body.Length + _path.Length + 256);
        if (_background.Alpha != 0)
        {
            float a = _background.Alpha / 255f;
            bool scoped = a < 1f - (1f / 512f);
            if (scoped)
            {
                stream.Append("q\n/GS"u8);
                stream.AppendUnsigned(AddPdfExtgstateAlpha(a));
                stream.Append(" gs\n"u8);
            }
            stream.AppendNum(_background.Red / 255f, 4);
            stream.AppendC(' ');
            stream.AppendNum(_background.Green / 255f, 4);
            stream.AppendC(' ');
            stream.AppendNum(_background.Blue / 255f, 4);
            stream.Append(" rg\n"u8);
            stream.AppendNum(ex);
            stream.AppendC(' ');
            stream.AppendNum(ey);
            stream.AppendC(' ');
            stream.AppendNum(ew);
            stream.AppendC(' ');
            stream.AppendNum(eh);
            stream.Append(" re f\n"u8);
            if (scoped)
            {
                stream.Append("Q\n"u8);
            }
        }
        FlushPath();
        if (_body.Length != 0)
        {
            stream.Append(_body);
        }

        var output = new VectorBuffer(stream.Length + 512);
        Span<uint> offsets = stackalloc uint[4];
        output.Append(VectorInternal.PdfHeader);
        offsets[0] = (uint)output.Length;
        output.Append("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n"u8);
        offsets[1] = (uint)output.Length;
        output.Append("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n"u8);
        offsets[2] = (uint)output.Length;
        output.Append("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox ["u8);
        output.AppendNum(ex);
        output.AppendC(' ');
        output.AppendNum(ey);
        output.AppendC(' ');
        output.AppendNum(ex + ew);
        output.AppendC(' ');
        output.AppendNum(ey + eh);
        output.Append("] /Contents 4 0 R"u8);
        if (_pdfExtgstateDict.Length != 0)
        {
            output.Append(" /Resources << /ExtGState << "u8);
            output.Append(_pdfExtgstateDict);
            output.Append(">> >>"u8);
        }
        output.Append(" >>\nendobj\n"u8);
        offsets[3] = (uint)output.Length;
        output.Append("4 0 obj\n<< /Length "u8);
        output.AppendUnsigned((uint)stream.Length);
        output.Append(" >>\nstream\n"u8);
        output.Append(stream);
        output.Append("endstream\nendobj\n"u8);
        uint xrefOffset = (uint)output.Length;
        VectorInternal.AppendXref(output, offsets, xrefOffset);
        return output.InError ? null : output.ToArray();
    }

    private byte[]? RenderSvg()
    {
        FlushPath();
        if (!_hasExtents)
        {
            return null;
        }
        var output = new VectorBuffer(_defs.Length + (_body.Length != 0 ? _body.Length : _path.Length) + 256);
        float vbX = _extents.X;
        float vbY = -(_extents.Y + _extents.Height);
        float vbW = _extents.Width;
        float vbH = _extents.Height;
        output.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\""u8);
        output.AppendNum(vbX);
        output.AppendC(' ');
        output.AppendNum(vbY);
        output.AppendC(' ');
        output.AppendNum(vbW);
        output.AppendC(' ');
        output.AppendNum(vbH);
        output.Append("\" width=\""u8);
        output.AppendNum(vbW);
        output.Append("\" height=\""u8);
        output.AppendNum(vbH);
        output.Append("\">\n"u8);
        if (_defs.Length != 0)
        {
            output.Append("<defs>\n"u8);
            output.Append(_defs);
            output.Append("</defs>\n"u8);
        }
        AppendSvgBackground(output, _background, vbX, vbY, vbW, vbH);
        FlushPath();
        if (_body.Length != 0)
        {
            output.Append("<g transform=\"scale(1,-1)\">\n"u8);
            output.Append(_body);
            output.Append("</g>\n"u8);
        }
        output.Append("</svg>\n"u8);
        return output.InError ? null : output.ToArray();
    }

    internal static void AppendSvgBackground(VectorBuffer output, Color background, float vbX, float vbY, float vbW, float vbH)
    {
        if (background.Alpha == 0)
        {
            return;
        }
        output.Append("<rect x=\""u8);
        output.AppendNum(vbX);
        output.Append("\" y=\""u8);
        output.AppendNum(vbY);
        output.Append("\" width=\""u8);
        output.AppendNum(vbW);
        output.Append("\" height=\""u8);
        output.AppendNum(vbH);
        output.Append("\" fill=\"rgb("u8);
        output.AppendUnsigned(background.Red);
        output.AppendC(',');
        output.AppendUnsigned(background.Green);
        output.AppendC(',');
        output.AppendUnsigned(background.Blue);
        output.Append(")\""u8);
        if (background.Alpha < 255)
        {
            output.Append(" fill-opacity=\""u8);
            output.AppendNum(background.Alpha / 255f, 4);
            output.AppendC('"');
        }
        output.Append("/>\n"u8);
    }

    /// <summary>
    /// <c>hb_vector_draw_render</c>: the SVG or PDF document, or null if no extents were set; clears
    /// what was drawn.
    /// </summary>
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

    /// <summary><c>hb_vector_draw_clear</c>: drops what was drawn and the extents.</summary>
    public void Clear()
    {
        _extents = default;
        _hasExtents = false;
        _defs.Clear();
        _body.Clear();
        _path.Clear();
        _pdfExtgstateDict.Clear();
        _pdfExtgstateCount = 0;
        RechargeBudget();
        _st = default;
    }

    /// <summary><c>hb_vector_draw_reset</c>: also resets the configuration.</summary>
    public void Reset()
    {
        _transform = PaintTransform.Identity;
        _xScaleFactor = 1f;
        _yScaleFactor = 1f;
        _foreground = Color.FromBgra(0, 0, 0, 255);
        _background = Color.FromBgra(0, 0, 0, 0);
        Precision = 2;
        _budget = RasterBudget.Default;
        Clear();
    }
}
