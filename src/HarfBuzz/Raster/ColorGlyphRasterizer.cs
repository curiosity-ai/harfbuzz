// A simplified port of hb-raster-paint.cc: rasterizes the paint of a color glyph (COLRv0/v1,
// sbix, CBDT) into premultiplied BGRA, and of hb-paint-extents.cc: the device-space bounds.
using System.Numerics;

namespace HarfBuzz.Raster;

/// <summary>Decodes embedded glyph images (PNG for sbix/CBDT); HarfBuzz itself has no image codecs.</summary>
public interface IPaintImageDecoder
{
    /// <summary>Decodes <paramref name="data"/> to premultiplied BGRA, rows top to bottom, 4 bytes per pixel.</summary>
    bool TryDecode(ReadOnlySpan<byte> data, Tag format, out int width, out int height, out byte[] premultipliedBgra);
}

/// <summary>
/// Rasterizes color glyphs to premultiplied BGRA (B, G, R, A bytes per pixel). Paint comes from
/// <see cref="Font.TryPaintGlyph{TPaint}"/>; outlines for clips come from the
/// <see cref="FontFace"/>; PNG images go through <see cref="ImageDecoder"/>. The glyph is scaled
/// to <c>pixelSize</c> pixels per em and shifted by a subpixel offset, as in
/// <see cref="GlyphRasterizer"/>. Not thread-safe; use <see cref="Shared"/> for a per-thread instance.
/// </summary>
public sealed partial class ColorGlyphRasterizer : IDisposable
{
    [ThreadStatic]
    private static ColorGlyphRasterizer? t_shared;

    private readonly CoverageRasterizer _coverage = new();

    public static ColorGlyphRasterizer Shared => t_shared ??= new ColorGlyphRasterizer();

    /// <summary>Decoder for PNG glyph images; without one, bitmap glyphs paint nothing.</summary>
    public static IPaintImageDecoder? ImageDecoder { get; set; }

    /// <summary>A font for painting at <paramref name="pixelSize"/>: bitmap strikes are chosen by its ppem.</summary>
    private static Font FontFor(FontFace face, float pixelSize, ReadOnlySpan<Variation> variations)
    {
        var font = new Font(face.HbFont.Face);
        uint ppem = (uint)Math.Max(1, MathF.Round(pixelSize));
        font.XPpem = font.YPpem = ppem;
        if (!variations.IsEmpty)
        {
            font.SetVariations(variations);
        }
        return font;
    }

    private static PaintTransform DeviceTransform(FontFace face, float pixelSize, Vector2 offset, float dx, float dy)
    {
        float s = pixelSize / face.UnitsPerEm;
        return new PaintTransform(s, 0, 0, -s, offset.X + dx, offset.Y + dy);
    }

    /// <summary>True when the glyph has color paint (COLR, sbix or CBDT).</summary>
    public static bool HasColorGlyph(FontFace face, GlyphId glyph)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (!face.HasColorGlyphs)
        {
            return false;
        }
        var probe = new ProbePaint();
        return face.HbFont.TryPaintGlyph(glyph.Value, ref probe, 0, Color.Black);
    }

    /// <summary>The device pixel bounds of the glyph's paint (y down, relative to the pen position); empty if none.</summary>
    public RasterBounds GetRasterBounds(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, ReadOnlySpan<Variation> variations = default)
    {
        ArgumentNullException.ThrowIfNull(face);
        Font font = FontFor(face, pixelSize, variations);
        var extents = new ExtentsPaint(face, DeviceTransform(face, pixelSize, subpixelOffset, 0, 0));
        if (!font.TryPaintGlyph(glyph.Value, ref extents, 0, Color.Black) || !extents.Any)
        {
            return default;
        }
        int left = (int)MathF.Floor(extents.XMin), top = (int)MathF.Floor(extents.YMin);
        int right = (int)MathF.Ceiling(extents.XMax), bottom = (int)MathF.Ceiling(extents.YMax);
        // Fonts are untrusted: keep tiles to a sane size.
        if (right <= left || bottom <= top || (long)(right - left) * (bottom - top) > 4096L * 4096)
        {
            return default;
        }
        return new RasterBounds(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Paints the glyph into <paramref name="destination"/> (premultiplied BGRA, rows
    /// <paramref name="stride"/> bytes apart) for <paramref name="bounds"/> from <see cref="GetRasterBounds"/>.
    /// </summary>
    /// <param name="palette">CPAL palette index.</param>
    /// <param name="foreground">Color of layers that use the text color.</param>
    public bool Rasterize(FontFace face, GlyphId glyph, float pixelSize, Vector2 subpixelOffset, RasterBounds bounds, Span<byte> destination, int stride,
        uint palette = 0, Color foreground = default, ReadOnlySpan<Variation> variations = default)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (bounds.IsEmpty)
        {
            return false;
        }
        if (foreground == default)
        {
            foreground = Color.Black;
        }
        Font font = FontFor(face, pixelSize, variations);
        var paint = new RasterPaint(face, _coverage, bounds.Width, bounds.Height, DeviceTransform(face, pixelSize, subpixelOffset, -bounds.X, -bounds.Y));
        bool ok = font.TryPaintGlyph(glyph.Value, ref paint, palette, foreground);
        paint.WriteTo(destination, stride);
        return ok;
    }

    public void Dispose() => _coverage.Dispose();

    /// <summary>Answers whether anything is painted, without painting.</summary>
    private struct ProbePaint : IPaintFuncs
    {
        public readonly void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) { }

        public readonly void PopTransform() { }

        public readonly bool ColorGlyph(uint glyph, Font font) => false;

        public readonly void PushClipGlyph(uint glyph, Font font) { }

        public readonly void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) { }

        public readonly void PopClip() { }

        public readonly void Color(bool isForeground, Color color) { }

        // SVG documents are not rendered: refusing them lets painting fall through to sbix/CBDT, as
        // hb_ot_paint_glyph_or_fail does when the image callback fails.
        public readonly bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => format != PaintImageFormat.Svg;

        public readonly void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) { }

        public readonly void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) { }

        public readonly void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) { }

        public readonly void PushGroup() { }

        public readonly void PopGroup(CompositeMode mode) { }

        public readonly bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    private static OutlineTransform ToOutline(in PaintTransform t) => new(t.XX, t.YX, t.XY, t.YY, t.X0, t.Y0);

    /// <summary>The image's placement: from image pixels (u right, v down) to glyph space.</summary>
    private static PaintTransform ImageTransform(uint width, uint height, GlyphExtents? extents)
    {
        GlyphExtents e = extents ?? new GlyphExtents(0, (int)height, (int)width, -(int)height);
        return new PaintTransform(e.Width / (float)width, 0, 0, e.Height / (float)height, e.XBearing, e.YBearing);
    }

    /// <summary>Device-space bounds of everything painted (<c>hb_paint_extents</c>, groups ignored).</summary>
    private sealed class ExtentsPaint(FontFace face, PaintTransform device) : IPaintFuncs
    {
        private readonly Stack<PaintTransform> _transforms = new([device]);
        private readonly Stack<(float X0, float Y0, float X1, float Y1)> _clips = new();

        public float XMin = float.MaxValue, YMin = float.MaxValue, XMax = float.MinValue, YMax = float.MinValue;

        public bool Any => XMax > XMin && YMax > YMin;

        private PaintTransform Current => _transforms.Peek();

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) =>
            _transforms.Push(Current.Multiply(new PaintTransform(xx, yx, xy, yy, dx, dy)));

        public void PopTransform()
        {
            if (_transforms.Count > 1)
            {
                _transforms.Pop();
            }
        }

        public bool ColorGlyph(uint glyph, Font font) => false;

        private void PushClip(float x0, float y0, float x1, float y1)
        {
            if (_clips.TryPeek(out var c))
            {
                (x0, y0, x1, y1) = (MathF.Max(x0, c.X0), MathF.Max(y0, c.Y0), MathF.Min(x1, c.X1), MathF.Min(y1, c.Y1));
            }
            _clips.Push((x0, y0, x1, y1));
        }

        public void PushClipGlyph(uint glyph, Font font)
        {
            var sink = new CurveBounds(ToOutline(Current));
            face.GetGlyphOutline(new GlyphId((ushort)glyph), ref sink);
            if (sink.Any)
            {
                PushClip(sink.Min.X, sink.Min.Y, sink.Max.X, sink.Max.Y);
            }
            else
            {
                PushClip(0, 0, 0, 0);
            }
        }

        private (float, float, float, float) TransformRect(in PaintTransform t, float xMin, float yMin, float xMax, float yMax)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach ((float x, float y) in (ReadOnlySpan<(float, float)>)[(xMin, yMin), (xMin, yMax), (xMax, yMin), (xMax, yMax)])
            {
                (float px, float py) = t.Apply(x, y);
                x0 = MathF.Min(x0, px);
                y0 = MathF.Min(y0, py);
                x1 = MathF.Max(x1, px);
                y1 = MathF.Max(y1, py);
            }
            return (x0, y0, x1, y1);
        }

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
        {
            (float x0, float y0, float x1, float y1) = TransformRect(Current, xMin, yMin, xMax, yMax);
            PushClip(x0, y0, x1, y1);
        }

        public void PopClip() => _clips.TryPop(out _);

        private void Paint(float x0, float y0, float x1, float y1)
        {
            if (_clips.TryPeek(out var c))
            {
                (x0, y0, x1, y1) = (MathF.Max(x0, c.X0), MathF.Max(y0, c.Y0), MathF.Min(x1, c.X1), MathF.Min(y1, c.Y1));
            }
            if (x1 <= x0 || y1 <= y0 || !float.IsFinite(x0 + y0 + x1 + y1))
            {
                return;
            }
            XMin = MathF.Min(XMin, x0);
            YMin = MathF.Min(YMin, y0);
            XMax = MathF.Max(XMax, x1);
            YMax = MathF.Max(YMax, y1);
        }

        // An unclipped fill covers everything; only clipped fills have bounds.
        private void PaintClip() => Paint(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue);

        public void Color(bool isForeground, Color color) => PaintClip();

        public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
        {
            if (width == 0 || height == 0 || format == PaintImageFormat.Svg)
            {
                return false;
            }
            (float x0, float y0, float x1, float y1) = TransformRect(Current.Multiply(ImageTransform(width, height, extents)), 0, 0, width, height);
            Paint(x0, y0, x1, y1);
            return true;
        }

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) => PaintClip();

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) => PaintClip();

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) => PaintClip();

        public void PushGroup() { }

        public void PopGroup(CompositeMode mode) { }

        public bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    /// <summary>The raster painter: float premultiplied RGBA surfaces (one per group) and coverage clip masks.</summary>
    private sealed class RasterPaint(FontFace face, CoverageRasterizer coverage, int width, int height, PaintTransform device) : IPaintFuncs
    {
        private readonly Stack<PaintTransform> _transforms = new([device]);
        private readonly Stack<byte[]?> _clips = new();
        private readonly Stack<float[]> _surfaces = new([new float[width * height * 4]]);

        private PaintTransform Current => _transforms.Peek();

        private byte[]? Clip => _clips.TryPeek(out byte[]? c) ? c : null;

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) =>
            _transforms.Push(Current.Multiply(new PaintTransform(xx, yx, xy, yy, dx, dy)));

        public void PopTransform()
        {
            if (_transforms.Count > 1)
            {
                _transforms.Pop();
            }
        }

        public bool ColorGlyph(uint glyph, Font font) => false;

        private void PushMask(byte[] mask)
        {
            if (Clip is { } previous)
            {
                for (int i = 0; i < mask.Length; i++)
                {
                    mask[i] = (byte)((mask[i] * previous[i] + 127) / 255);
                }
            }
            _clips.Push(mask);
        }

        public void PushClipGlyph(uint glyph, Font font)
        {
            var mask = new byte[width * height];
            coverage.Reset(width, height);
            var sink = new FlatteningSink<CoverageLines>(new CoverageLines(coverage), ToOutline(Current));
            face.GetGlyphOutline(new GlyphId((ushort)glyph), ref sink);
            sink.Close();
            coverage.Resolve(mask, width);
            PushMask(mask);
        }

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax)
        {
            var mask = new byte[width * height];
            coverage.Reset(width, height);
            var sink = new FlatteningSink<CoverageLines>(new CoverageLines(coverage), ToOutline(Current));
            sink.MoveTo(xMin, yMin);
            sink.LineTo(xMax, yMin);
            sink.LineTo(xMax, yMax);
            sink.LineTo(xMin, yMax);
            sink.Close();
            coverage.Resolve(mask, width);
            PushMask(mask);
        }

        public void PopClip() => _clips.TryPop(out _);

        /// <summary>Source-over of a premultiplied color at pixel i, scaled by the clip.</summary>
        private static void Over(float[] s, int i, float r, float g, float b, float a, float coverage)
        {
            r *= coverage;
            g *= coverage;
            b *= coverage;
            a *= coverage;
            float k = 1 - a;
            int o = i * 4;
            s[o] = r + (s[o] * k);
            s[o + 1] = g + (s[o + 1] * k);
            s[o + 2] = b + (s[o + 2] * k);
            s[o + 3] = a + (s[o + 3] * k);
        }

        private static (float R, float G, float B, float A) Premultiply(Color c)
        {
            float a = c.Alpha / 255f;
            return (c.Red / 255f * a, c.Green / 255f * a, c.Blue / 255f * a, a);
        }

        public void Color(bool isForeground, Color color)
        {
            (float r, float g, float b, float a) = Premultiply(color);
            float[] s = _surfaces.Peek();
            byte[]? clip = Clip;
            for (int i = 0; i < width * height; i++)
            {
                float cov = clip is null ? 1f : clip[i] / 255f;
                if (cov > 0)
                {
                    Over(s, i, r, g, b, a, cov);
                }
            }
        }

        /// <summary>Calls <paramref name="shade"/> with the glyph-space point of every pixel center inside the clip.</summary>
        private void Shade<TShader>(ref TShader shader)
            where TShader : struct, IShader
        {
            if (Current.Invert() is not { } inverse)
            {
                return;
            }
            float[] s = _surfaces.Peek();
            byte[]? clip = Clip;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width) + x;
                    float cov = clip is null ? 1f : clip[i] / 255f;
                    if (cov <= 0)
                    {
                        continue;
                    }
                    (float gx, float gy) = inverse.Apply(x + 0.5f, y + 0.5f);
                    if (shader.Sample(gx, gy, out float r, out float g, out float b, out float a))
                    {
                        Over(s, i, r, g, b, a, cov);
                    }
                }
            }
        }

        private interface IShader
        {
            bool Sample(float x, float y, out float r, out float g, out float b, out float a);
        }

        /// <summary>Stops sorted and normalized to [0, 1] (<c>hb_paint_normalize_color_line</c>), premultiplied.</summary>
        private readonly struct Line
        {
            private readonly float[] _offsets;
            private readonly (float R, float G, float B, float A)[] _colors;
            public readonly PaintExtend Extend;
            public readonly float Min, Max;

            public Line(ColorLine line, bool giveLength)
            {
                Extend = line.Extend;
                var stops = line.Stops.ToArray();
                // hb_paint_color_line_give_length: a color line without length gets one around its offset.
                if (giveLength && stops.Length > 0 && stops.All(s => s.Offset == stops[0].Offset) && line.Extend == PaintExtend.Pad)
                {
                    ColorStop first = stops[0], last = stops[^1];
                    float o = first.Offset;
                    stops = stops.Length > 1
                        ? [first with { Offset = o - 0.5f }, first with { Offset = o }, last with { Offset = o }, last with { Offset = o + 0.5f }]
                        : [first with { Offset = o - 0.5f }, first with { Offset = o + 0.5f }];
                }
                // Stable sort by offset (hb_color_stops_sort).
                stops = [.. stops.Select((s, i) => (s, i)).OrderBy(p => p.s.Offset).ThenBy(p => p.i).Select(p => p.s)];
                Min = stops.Length > 0 ? stops[0].Offset : 0;
                Max = stops.Length > 0 ? stops[^1].Offset : 0;
                _offsets = new float[stops.Length];
                _colors = new (float, float, float, float)[stops.Length];
                for (int i = 0; i < stops.Length; i++)
                {
                    _offsets[i] = Max != Min ? (stops[i].Offset - Min) / (Max - Min) : stops[i].Offset;
                    _colors[i] = Premultiply(stops[i].Color);
                }
            }

            public bool IsEmpty => _offsets.Length == 0;

            /// <summary><c>evaluate_color_line</c>: interpolates in premultiplied space.</summary>
            public (float R, float G, float B, float A) At(float t)
            {
                int n = _offsets.Length;
                if (n == 1)
                {
                    return _colors[0];
                }
                if (!float.IsFinite(t))
                {
                    t = 0;
                }
                t = Extend switch
                {
                    PaintExtend.Pad => Math.Clamp(t, 0f, 1f),
                    PaintExtend.Repeat => t - MathF.Floor(t),
                    PaintExtend.Reflect => Reflect(t),
                };
                if (t <= _offsets[0])
                {
                    return _colors[0];
                }
                if (t >= _offsets[n - 1])
                {
                    return _colors[n - 1];
                }
                int i = 0;
                while (i < n - 1 && t >= _offsets[i + 1])
                {
                    i++;
                }
                float range = _offsets[i + 1] - _offsets[i];
                float k = range > 0 ? (t - _offsets[i]) / range : 0;
                var c0 = _colors[i];
                var c1 = _colors[i + 1];
                return (c0.R + (k * (c1.R - c0.R)), c0.G + (k * (c1.G - c0.G)), c0.B + (k * (c1.B - c0.B)), c0.A + (k * (c1.A - c0.A)));
            }

            private static float Reflect(float t)
            {
                t = MathF.Abs(t) % 2f;
                return t > 1f ? 2f - t : t;
            }
        }

        private struct LinearShader(Line line, float x0, float y0, float dx, float dy, float invDenom) : IShader
        {
            public readonly bool Sample(float x, float y, out float r, out float g, out float b, out float a)
            {
                (r, g, b, a) = line.At((((x - x0) * dx) + ((y - y0) * dy)) * invDenom);
                return true;
            }
        }

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
        {
            var line = new Line(colorLine, giveLength: true);
            if (line.IsEmpty)
            {
                return;
            }
            // hb_paint_reduce_linear_anchors: the 3-point anchor to a 2-point axis.
            float q2x = x2 - x0, q2y = y2 - y0;
            float s = (q2x * q2x) + (q2y * q2y);
            float lx1 = x1, ly1 = y1;
            if (s >= 1e-6f)
            {
                float q1x = x1 - x0, q1y = y1 - y0;
                if (q1x * q2y == q1y * q2x)
                {
                    lx1 = x0;
                    ly1 = y0;
                }
                else
                {
                    float k = ((q2x * q1x) + (q2y * q1y)) / s;
                    lx1 = x1 - (k * q2x);
                    ly1 = y1 - (k * q2y);
                }
            }
            float gx0 = x0 + (line.Min * (lx1 - x0)), gy0 = y0 + (line.Min * (ly1 - y0));
            float gx1 = x0 + (line.Max * (lx1 - x0)), gy1 = y0 + (line.Max * (ly1 - y0));
            float dx = gx1 - gx0, dy = gy1 - gy0;
            float denom = (dx * dx) + (dy * dy);
            if (denom < 1e-10f)
            {
                return;
            }
            var shader = new LinearShader(line, gx0, gy0, dx, dy, 1f / denom);
            Shade(ref shader);
        }

        private struct RadialShader(Line line, float cx0, float cy0, float cr0, float cdx, float cdy, float dr) : IShader
        {
            private readonly float _a = (cdx * cdx) + (cdy * cdy) - (dr * dr);

            public readonly bool Sample(float x, float y, out float r, out float g, out float b, out float a)
            {
                (r, g, b, a) = (0, 0, 0, 0);
                float dpx = x - cx0, dpy = y - cy0;
                float bq = -2f * ((dpx * cdx) + (dpy * cdy) + (cr0 * dr));
                float cq = (dpx * dpx) + (dpy * dpy) - (cr0 * cr0);
                float t;
                // hb_raster_radial_gradient_t: the circle furthest along the line with a radius >= 0.
                if (MathF.Abs(_a) > 1e-10f)
                {
                    float disc = (bq * bq) - (4f * _a * cq);
                    if (disc < 0)
                    {
                        return false;
                    }
                    float sq = MathF.Sqrt(disc);
                    float t1 = (-bq + sq) / (2f * _a), t2 = (-bq - sq) / (2f * _a);
                    if (t1 < t2)
                    {
                        (t1, t2) = (t2, t1);
                    }
                    if (cr0 + (t1 * dr) >= 0)
                    {
                        t = t1;
                    }
                    else if (cr0 + (t2 * dr) >= 0)
                    {
                        t = t2;
                    }
                    else
                    {
                        return false;
                    }
                }
                else
                {
                    if (MathF.Abs(bq) < 1e-10f)
                    {
                        return false;
                    }
                    t = -cq / bq;
                    if (cr0 + (t * dr) < 0)
                    {
                        return false;
                    }
                }
                (r, g, b, a) = line.At(t);
                return true;
            }
        }

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1)
        {
            var line = new Line(colorLine, giveLength: true);
            if (line.IsEmpty)
            {
                return;
            }
            float cx0 = x0 + (line.Min * (x1 - x0)), cy0 = y0 + (line.Min * (y1 - y0)), cr0 = r0 + (line.Min * (r1 - r0));
            float cx1 = x0 + (line.Max * (x1 - x0)), cy1 = y0 + (line.Max * (y1 - y0)), cr1 = r0 + (line.Max * (r1 - r0));
            float dr = cr1 - cr0;
            if (cr0 == 0 && dr == 0)
            {
                return;
            }
            var shader = new RadialShader(line, cx0, cy0, cr0, cx1 - cx0, cy1 - cy0, dr);
            Shade(ref shader);
        }

        private struct SweepShader(Line line, float cx, float cy, float a0, float invRange) : IShader
        {
            public readonly bool Sample(float x, float y, out float r, out float g, out float b, out float a)
            {
                float angle = MathF.Atan2(y - cy, x - cx);
                if (angle < 0)
                {
                    angle += 2 * MathF.PI;
                }
                (r, g, b, a) = line.At((angle - a0) * invRange);
                return true;
            }
        }

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle)
        {
            var line = new Line(colorLine, giveLength: false);
            if (line.IsEmpty)
            {
                return;
            }
            float a0 = startAngle + (line.Min * (endAngle - startAngle));
            float a1 = startAngle + (line.Max * (endAngle - startAngle));
            float range = a1 - a0;
            if (MathF.Abs(range) < 1e-10f)
            {
                // No length: padding draws the first color up to the angle and the last from it on.
                if (line.Extend != PaintExtend.Pad)
                {
                    return;
                }
                ReadOnlySpan<ColorStop> stops = colorLine.Stops;
                ColorStop first = stops[0], last = stops[^1];
                bool reversed = endAngle < startAngle;
                line = new Line(new ColorLine([new ColorStop(0, false, reversed ? last.Color : first.Color), new ColorStop(1, false, reversed ? first.Color : last.Color)],
                    PaintExtend.Pad), giveLength: false);
                range = 1e-6f;
            }
            var shader = new SweepShader(line, x0, y0, a0, 1f / range);
            Shade(ref shader);
        }

        public bool Image(ReadOnlySpan<byte> data, uint w, uint h, Tag format, float slant, GlyphExtents? extents)
        {
            if (format == PaintImageFormat.Svg)
            {
                return false;
            }
            int iw, ih;
            byte[] pixels;
            if (format == PaintImageFormat.Bgra)
            {
                if ((long)w * h * 4 > data.Length)
                {
                    return false;
                }
                (iw, ih, pixels) = ((int)w, (int)h, data[..(int)(w * h * 4)].ToArray());
            }
            else if (ImageDecoder is not { } decoder || !decoder.TryDecode(data, format, out iw, out ih, out pixels) || iw <= 0 || ih <= 0)
            {
                return false;
            }
            if (w == 0 || h == 0)
            {
                (w, h) = ((uint)iw, (uint)ih);
            }
            // Image pixels → glyph space → device; then device → image pixels by the inverse.
            PaintTransform toDevice = Current.Multiply(ImageTransform(w, h, extents)).Multiply(PaintTransform.Scaling(w / (float)iw, h / (float)ih));
            if (toDevice.Invert() is not { } inverse)
            {
                return false;
            }
            float[] s = _surfaces.Peek();
            byte[]? clip = Clip;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width) + x;
                    float cov = clip is null ? 1f : clip[i] / 255f;
                    if (cov <= 0)
                    {
                        continue;
                    }
                    (float u, float v) = inverse.Apply(x + 0.5f, y + 0.5f);
                    if (u < 0 || v < 0 || u >= iw || v >= ih)
                    {
                        continue;
                    }
                    (float r, float g, float b, float a) = Bilinear(pixels, iw, ih, u - 0.5f, v - 0.5f);
                    Over(s, i, r, g, b, a, cov);
                }
            }
            return true;
        }

        private static (float, float, float, float) Bilinear(byte[] p, int w, int h, float u, float v)
        {
            int x0 = (int)MathF.Floor(u), y0 = (int)MathF.Floor(v);
            float fx = u - x0, fy = v - y0;
            float r = 0, g = 0, b = 0, a = 0;
            for (int dy = 0; dy <= 1; dy++)
            {
                for (int dx = 0; dx <= 1; dx++)
                {
                    int sx = Math.Clamp(x0 + dx, 0, w - 1), sy = Math.Clamp(y0 + dy, 0, h - 1);
                    float wgt = (dx == 0 ? 1 - fx : fx) * (dy == 0 ? 1 - fy : fy);
                    int o = ((sy * w) + sx) * 4;
                    b += p[o] * wgt;
                    g += p[o + 1] * wgt;
                    r += p[o + 2] * wgt;
                    a += p[o + 3] * wgt;
                }
            }
            return (r / 255f, g / 255f, b / 255f, a / 255f);
        }

        public void PushGroup() => _surfaces.Push(new float[width * height * 4]);

        public void PopGroup(CompositeMode mode)
        {
            if (_surfaces.Count < 2)
            {
                return;
            }
            float[] src = _surfaces.Pop();
            float[] dst = _surfaces.Peek();
            for (int o = 0; o < dst.Length; o += 4)
            {
                Composite.Apply(mode, src.AsSpan(o, 4), dst.AsSpan(o, 4));
            }
        }

        public bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }

        /// <summary>Converts the base surface to premultiplied BGRA bytes.</summary>
        public void WriteTo(Span<byte> destination, int stride)
        {
            float[] s = _surfaces.ToArray()[^1];
            for (int y = 0; y < height; y++)
            {
                Span<byte> row = destination.Slice(y * stride, width * 4);
                for (int x = 0; x < width; x++)
                {
                    int o = ((y * width) + x) * 4;
                    float a = Math.Clamp(s[o + 3], 0f, 1f);
                    row[(x * 4) + 0] = ToByte(MathF.Min(s[o + 2], a));
                    row[(x * 4) + 1] = ToByte(MathF.Min(s[o + 1], a));
                    row[(x * 4) + 2] = ToByte(MathF.Min(s[o], a));
                    row[(x * 4) + 3] = ToByte(a);
                }
            }
        }

        private static byte ToByte(float v) => (byte)Math.Clamp((int)((v * 255f) + 0.5f), 0, 255);
    }
}

/// <summary>W3C compositing and blending of premultiplied RGBA (<c>hb_paint_composite_mode_t</c>).</summary>
internal static class Composite
{
    /// <summary>Composites premultiplied <paramref name="s"/> onto <paramref name="d"/> in place (both R, G, B, A).</summary>
    public static void Apply(CompositeMode mode, ReadOnlySpan<float> s, Span<float> d)
    {
        float sa = s[3], da = d[3];
        switch (mode)
        {
            case CompositeMode.Clear: PorterDuff(s, d, 0, 0); return;
            case CompositeMode.Src: PorterDuff(s, d, 1, 0); return;
            case CompositeMode.Dest: return;
            case CompositeMode.SrcOver: PorterDuff(s, d, 1, 1 - sa); return;
            case CompositeMode.DestOver: PorterDuff(s, d, 1 - da, 1); return;
            case CompositeMode.SrcIn: PorterDuff(s, d, da, 0); return;
            case CompositeMode.DestIn: PorterDuff(s, d, 0, sa); return;
            case CompositeMode.SrcOut: PorterDuff(s, d, 1 - da, 0); return;
            case CompositeMode.DestOut: PorterDuff(s, d, 0, 1 - sa); return;
            case CompositeMode.SrcAtop: PorterDuff(s, d, da, 1 - sa); return;
            case CompositeMode.DestAtop: PorterDuff(s, d, 1 - da, sa); return;
            case CompositeMode.Xor: PorterDuff(s, d, 1 - da, 1 - sa); return;
            case CompositeMode.Plus:
                for (int i = 0; i < 4; i++)
                {
                    d[i] = MathF.Min(1, s[i] + d[i]);
                }
                return;
            case CompositeMode.Screen:
            case CompositeMode.Overlay:
            case CompositeMode.Darken:
            case CompositeMode.Lighten:
            case CompositeMode.ColorDodge:
            case CompositeMode.ColorBurn:
            case CompositeMode.HardLight:
            case CompositeMode.SoftLight:
            case CompositeMode.Difference:
            case CompositeMode.Exclusion:
            case CompositeMode.Multiply:
            case CompositeMode.HslHue:
            case CompositeMode.HslSaturation:
            case CompositeMode.HslColor:
            case CompositeMode.HslLuminosity:
                Blend(mode, s, d);
                return;
        }
    }

    private static void PorterDuff(ReadOnlySpan<float> s, Span<float> d, float fa, float fb)
    {
        for (int i = 0; i < 4; i++)
        {
            d[i] = (s[i] * fa) + (d[i] * fb);
        }
    }

    private static void Blend(CompositeMode mode, ReadOnlySpan<float> s, Span<float> d)
    {
        float sa = s[3], da = d[3];
        Span<float> cs = stackalloc float[3];
        Span<float> cb = stackalloc float[3];
        Span<float> b = stackalloc float[3];
        for (int i = 0; i < 3; i++)
        {
            cs[i] = sa > 0 ? Math.Clamp(s[i] / sa, 0, 1) : 0;
            cb[i] = da > 0 ? Math.Clamp(d[i] / da, 0, 1) : 0;
        }
        switch (mode)
        {
            case CompositeMode.HslHue: SetLum(SetSat(cs, Sat(cb), b), Lum(cb), b); break;
            case CompositeMode.HslSaturation: SetLum(SetSat(cb, Sat(cs), b), Lum(cb), b); break;
            case CompositeMode.HslColor: cs.CopyTo(b); SetLum(b, Lum(cb), b); break;
            case CompositeMode.HslLuminosity: cb.CopyTo(b); SetLum(b, Lum(cs), b); break;
            default:
                for (int i = 0; i < 3; i++)
                {
                    b[i] = Separable(mode, cb[i], cs[i]);
                }
                break;
        }
        for (int i = 0; i < 3; i++)
        {
            d[i] = (s[i] * (1 - da)) + (d[i] * (1 - sa)) + (sa * da * b[i]);
        }
        d[3] = sa + da - (sa * da);
    }

    private static float Separable(CompositeMode mode, float cb, float cs) => mode switch
    {
        CompositeMode.Multiply => cb * cs,
        CompositeMode.Screen => cb + cs - (cb * cs),
        CompositeMode.Overlay => HardLight(cs: cb, cb: cs),
        CompositeMode.Darken => MathF.Min(cb, cs),
        CompositeMode.Lighten => MathF.Max(cb, cs),
        CompositeMode.ColorDodge => cb == 0 ? 0 : cs >= 1 ? 1 : MathF.Min(1, cb / (1 - cs)),
        CompositeMode.ColorBurn => cb >= 1 ? 1 : cs <= 0 ? 0 : 1 - MathF.Min(1, (1 - cb) / cs),
        CompositeMode.HardLight => HardLight(cb, cs),
        CompositeMode.SoftLight => cs <= 0.5f
            ? cb - ((1 - (2 * cs)) * cb * (1 - cb))
            : cb + (((2 * cs) - 1) * ((cb <= 0.25f ? ((((16 * cb) - 12) * cb) + 4) * cb : MathF.Sqrt(cb)) - cb)),
        CompositeMode.Difference => MathF.Abs(cb - cs),
        CompositeMode.Exclusion => cb + cs - (2 * cb * cs),
        _ => cs,
    };

    private static float HardLight(float cb, float cs) => cs <= 0.5f ? cb * 2 * cs : cb + (2 * cs) - 1 - (cb * ((2 * cs) - 1));

    private static float Lum(ReadOnlySpan<float> c) => (0.3f * c[0]) + (0.59f * c[1]) + (0.11f * c[2]);

    private static float Sat(ReadOnlySpan<float> c) => MathF.Max(c[0], MathF.Max(c[1], c[2])) - MathF.Min(c[0], MathF.Min(c[1], c[2]));

    private static void SetLum(ReadOnlySpan<float> c, float l, Span<float> result)
    {
        float d = l - Lum(c);
        for (int i = 0; i < 3; i++)
        {
            result[i] = c[i] + d;
        }
        // ClipColor.
        float lum = Lum(result);
        float n = MathF.Min(result[0], MathF.Min(result[1], result[2]));
        float x = MathF.Max(result[0], MathF.Max(result[1], result[2]));
        for (int i = 0; i < 3; i++)
        {
            if (n < 0 && lum - n > 0)
            {
                result[i] = lum + ((result[i] - lum) * lum / (lum - n));
            }
            if (x > 1 && x - lum > 0)
            {
                result[i] = lum + ((result[i] - lum) * (1 - lum) / (x - lum));
            }
        }
    }

    private static Span<float> SetSat(ReadOnlySpan<float> c, float s, Span<float> result)
    {
        int max = c[0] >= c[1] ? (c[0] >= c[2] ? 0 : 2) : (c[1] >= c[2] ? 1 : 2);
        int min = c[0] < c[1] ? (c[0] < c[2] ? 0 : 2) : (c[1] < c[2] ? 1 : 2);
        if (max == min)
        {
            min = (max + 1) % 3;
        }
        int mid = 3 - max - min;
        float cmax = c[max], cmin = c[min], cmid = c[mid];
        if (cmax > cmin)
        {
            result[mid] = (cmid - cmin) * s / (cmax - cmin);
            result[max] = s;
        }
        else
        {
            result[mid] = result[max] = 0;
        }
        result[min] = 0;
        return result;
    }
}
