using HarfBuzz.Gpu;

namespace HarfBuzz.Tests.Gpu;

/// <summary>
/// The encoded blobs are what the shaders expect: a CPU transcription of the fragment logic of
/// <c>hb-gpu-fragment.glsl</c> (<c>_hb_gpu_slug_single</c>) and of the LAYER_SOLID path of
/// <c>hb_gpu_paint</c> renders glyphs from their blobs, compared with an 8×8-supersampled nonzero-winding
/// rendering of the outline.
/// </summary>
public sealed class GpuShaderEvaluationTests
{
    private const float InvUnits = 1f / 4f;

    // ---- hb-gpu-fragment.glsl, single sample.

    private static uint CalcRootCode(float y1, float y2, float y3)
    {
        uint i1 = BitConverter.SingleToUInt32Bits(y1) >> 31;
        uint i2 = BitConverter.SingleToUInt32Bits(y2) >> 30;
        uint i3 = BitConverter.SingleToUInt32Bits(y3) >> 29;
        uint shift = (i2 & 2u) | (i1 & ~2u);
        shift = (i3 & 4u) | (shift & ~4u);
        return (0x2E74u >> (int)shift) & 0x0101u;
    }

    private static (float, float) SolveHoriz(float ax, float ay, float bx, float by, float px, float py)
    {
        float ra = 1f / ay, rb = 0.5f / by;
        float d = MathF.Sqrt(MathF.Max((by * by) - (ay * py), 0f));
        float t1 = (by - d) * ra, t2 = (by + d) * ra;
        if (ay == 0f)
        {
            t1 = t2 = py * rb;
        }
        return ((((ax * t1) - (bx * 2f)) * t1) + px, (((ax * t2) - (bx * 2f)) * t2) + px);
    }

    private static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);

    /// <summary><c>_hb_gpu_slug_single</c> at em-space <paramref name="rx"/>, <paramref name="ry"/>.</summary>
    internal static float SlugSingle(ReadOnlySpan<GpuTexel> atlas, int glyphLoc, float rx, float ry, float ppemX, float ppemY)
    {
        GpuTexel h0 = atlas[glyphLoc], h1 = atlas[glyphLoc + 1];
        float ex0 = h0.R * InvUnits, ey0 = h0.G * InvUnits, ex1 = h0.B * InvUnits, ey1 = h0.A * InvUnits;
        int numH = h1.R, numV = h1.G;
        float bsx = numV / MathF.Max(ex1 - ex0, 1f / 65536f), bsy = numH / MathF.Max(ey1 - ey0, 1f / 65536f);
        int bix = Math.Clamp((int)((rx * bsx) + (-ex0 * bsx)), 0, numV - 1);
        int biy = Math.Clamp((int)((ry * bsy) + (-ey0 * bsy)), 0, numH - 1);
        int bandBase = glyphLoc + 2;

        float xcov = 0, xwgt = 0;
        GpuTexel hb = atlas[bandBase + biy];
        bool hLeft = rx < hb.A * InvUnits;
        int hData = (hLeft ? hb.B : hb.G) + 32768;
        for (int ci = 0; ci < hb.R; ci++)
        {
            int off = atlas[glyphLoc + hData + ci].R + 32768;
            GpuTexel r12 = atlas[glyphLoc + off], r3 = atlas[glyphLoc + off + 1];
            float q1x = r12.R * InvUnits, q1y = r12.G * InvUnits, q2x = r12.B * InvUnits, q2y = r12.A * InvUnits;
            float q3x = r3.R * InvUnits, q3y = r3.G * InvUnits;
            float p1x = q1x - rx, p1y = q1y - ry, p2x = q2x - rx, p2y = q2y - ry, p3x = q3x - rx, p3y = q3y - ry;
            if (hLeft ? MathF.Min(MathF.Min(p1x, p2x), p3x) * ppemX > 0.5f : MathF.Max(MathF.Max(p1x, p2x), p3x) * ppemX < -0.5f)
            {
                break;
            }
            uint code = CalcRootCode(p1y, p2y, p3y);
            if (code != 0)
            {
                (float r0, float r1) = SolveHoriz(q1x - (q2x * 2f) + q3x, q1y - (q2y * 2f) + q3y, q1x - q2x, q1y - q2y, p1x, p1y);
                r0 *= ppemX;
                r1 *= ppemX;
                float c0 = hLeft ? Clamp01(0.5f - r0) : Clamp01(r0 + 0.5f);
                float c1 = hLeft ? Clamp01(0.5f - r1) : Clamp01(r1 + 0.5f);
                if ((code & 1u) != 0)
                {
                    xcov += c0;
                    xwgt = MathF.Max(xwgt, Clamp01(1f - (MathF.Abs(r0) * 2f)));
                }
                if (code > 1u)
                {
                    xcov -= c1;
                    xwgt = MathF.Max(xwgt, Clamp01(1f - (MathF.Abs(r1) * 2f)));
                }
            }
        }
        if (hLeft)
        {
            xcov = -xcov;
        }

        float ycov = 0, ywgt = 0;
        GpuTexel vb = atlas[bandBase + numH + bix];
        bool vLeft = ry < vb.A * InvUnits;
        int vData = (vLeft ? vb.B : vb.G) + 32768;
        for (int ci = 0; ci < vb.R; ci++)
        {
            int off = atlas[glyphLoc + vData + ci].R + 32768;
            GpuTexel r12 = atlas[glyphLoc + off], r3 = atlas[glyphLoc + off + 1];
            float q1x = r12.R * InvUnits, q1y = r12.G * InvUnits, q2x = r12.B * InvUnits, q2y = r12.A * InvUnits;
            float q3x = r3.R * InvUnits, q3y = r3.G * InvUnits;
            float p1x = q1x - rx, p1y = q1y - ry, p2x = q2x - rx, p2y = q2y - ry, p3x = q3x - rx, p3y = q3y - ry;
            if (vLeft ? MathF.Min(MathF.Min(p1y, p2y), p3y) * ppemY > 0.5f : MathF.Max(MathF.Max(p1y, p2y), p3y) * ppemY < -0.5f)
            {
                break;
            }
            uint code = CalcRootCode(p1x, p2x, p3x);
            if (code != 0)
            {
                // _hb_gpu_solve_vert_poly is the horizontal solve with x and y swapped.
                (float r0, float r1) = SolveHoriz(q1y - (q2y * 2f) + q3y, q1x - (q2x * 2f) + q3x, q1y - q2y, q1x - q2x, p1y, p1x);
                r0 *= ppemY;
                r1 *= ppemY;
                float c0 = vLeft ? Clamp01(0.5f - r0) : Clamp01(r0 + 0.5f);
                float c1 = vLeft ? Clamp01(0.5f - r1) : Clamp01(r1 + 0.5f);
                if ((code & 1u) != 0)
                {
                    ycov -= c0;
                    ywgt = MathF.Max(ywgt, Clamp01(1f - (MathF.Abs(r0) * 2f)));
                }
                if (code > 1u)
                {
                    ycov += c1;
                    ywgt = MathF.Max(ywgt, Clamp01(1f - (MathF.Abs(r1) * 2f)));
                }
            }
        }
        if (vLeft)
        {
            ycov = -ycov;
        }
        float coverage = MathF.Max(MathF.Abs((xcov * xwgt) + (ycov * ywgt)) / MathF.Max(xwgt + ywgt, 1f / 65536f),
            MathF.Min(MathF.Abs(xcov), MathF.Abs(ycov)));
        return Clamp01(coverage);
    }

    /// <summary>The LAYER_SOLID / group path of <c>hb_gpu_paint</c>: premultiplied alpha of the composited layers (src-over groups).</summary>
    private static float PaintAlpha(ReadOnlySpan<GpuTexel> atlas, float rx, float ry, float ppem)
    {
        int numOps = atlas[1].R, cursor = atlas[1].G;
        float acc = 0;
        for (int i = 0; i < numOps; i++)
        {
            GpuTexel op = atlas[cursor];
            switch (op.R)
            {
                case 0:
                {
                    int clip = (op.B << 16) | (ushort)op.A;
                    GpuTexel color = atlas[cursor + 2];
                    float a = (op.G & 1) != 0 ? color.A / 32767f : color.A / 32767f;
                    float cov = SlugSingle(atlas, clip, rx, ry, ppem, ppem);
                    acc = (a * cov) + (acc * (1 - (a * cov)));
                    cursor += 3;
                    break;
                }
                case 1:
                    cursor += 3;
                    break;
                default:
                    cursor += 1;
                    break;
            }
        }
        return acc;
    }

    // ---- Reference: supersampled nonzero winding of the flattened outline.

    private sealed class Flattener : IGlyphOutlineSink
    {
        public readonly List<(float X0, float Y0, float X1, float Y1)> Lines = [];
        private float _x, _y, _sx, _sy;

        public void MoveTo(float x, float y)
        {
            Close();
            _x = _sx = x;
            _y = _sy = y;
        }

        public void LineTo(float x, float y)
        {
            Lines.Add((_x, _y, x, y));
            _x = x;
            _y = y;
        }

        public void QuadraticTo(float cx, float cy, float x, float y)
        {
            float x0 = _x, y0 = _y;
            for (int i = 1; i <= 32; i++)
            {
                float t = i / 32f, u = 1 - t;
                LineTo((u * u * x0) + (2 * u * t * cx) + (t * t * x), (u * u * y0) + (2 * u * t * cy) + (t * t * y));
            }
        }

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
        {
            float x0 = _x, y0 = _y;
            for (int i = 1; i <= 32; i++)
            {
                float t = i / 32f, u = 1 - t;
                LineTo((u * u * u * x0) + (3 * u * u * t * c1x) + (3 * u * t * t * c2x) + (t * t * t * x),
                    (u * u * u * y0) + (3 * u * u * t * c1y) + (3 * u * t * t * c2y) + (t * t * t * y));
            }
        }

        public void Close()
        {
            if (_x != _sx || _y != _sy)
            {
                LineTo(_sx, _sy);
            }
        }

        public bool Inside(float x, float y)
        {
            int w = 0;
            foreach ((float x0, float y0, float x1, float y1) in Lines)
            {
                if ((y0 <= y && y < y1) || (y1 <= y && y < y0))
                {
                    float xi = x0 + ((y - y0) / (y1 - y0) * (x1 - x0));
                    if (xi > x)
                    {
                        w += y1 > y0 ? 1 : -1;
                    }
                }
            }
            return w != 0;
        }
    }

    private static (double Mean, double Max) Compare(Font font, uint gid, float pixelsPerEm, Func<float, float, float, float> render)
    {
        var flat = new Flattener();
        Assert.True(font.DrawGlyph(gid, ref flat));
        flat.Close();
        float s = pixelsPerEm / font.Face.Upem;  // pixels per font unit
        Assert.True(font.TryGetGlyphExtents(gid, out GlyphExtents e));
        int x0 = (int)MathF.Floor(e.XBearing * s) - 2, x1 = (int)MathF.Ceiling((e.XBearing + e.Width) * s) + 2;
        int y0 = (int)MathF.Floor((e.YBearing + e.Height) * s) - 2, y1 = (int)MathF.Ceiling(e.YBearing * s) + 2;
        double sum = 0, max = 0;
        int n = 0;
        for (int py = y0; py < y1; py++)
        {
            for (int px = x0; px < x1; px++)
            {
                int inside = 0;
                for (int sy = 0; sy < 8; sy++)
                {
                    for (int sx = 0; sx < 8; sx++)
                    {
                        if (flat.Inside((px + ((sx + 0.5f) / 8)) / s, (py + ((sy + 0.5f) / 8)) / s))
                        {
                            inside++;
                        }
                    }
                }
                float expected = inside / 64f;
                float got = render((px + 0.5f) / s, (py + 0.5f) / s, s);
                double d = Math.Abs(got - expected);
                sum += d;
                max = Math.Max(max, d);
                n++;
            }
        }
        return (sum / n, max);
    }

    [Theory]
    [InlineData("Roboto-Regular.abc.ttf", 'a', 48f)]
    [InlineData("Roboto-Regular.abc.ttf", 'b', 24f)]
    [InlineData("Roboto-Regular.abc.ttf", 'c', 96f)]
    [InlineData("OpenSans-Regular.ttf", 'g', 40f)]
    [InlineData("OpenSans-Regular.ttf", '&', 64f)]
    [InlineData("SourceSansPro-Regular.otf", 'S', 40f)]
    public void DrawBlobRendersTheGlyph(string file, char c, float pixelsPerEm)
    {
        var font = new Font(Face.FromFile(GpuDrawTests.ApiFont(file)));
        uint gid = GpuDrawTests.Glyph(font, c);
        var draw = new GpuDraw();
        Assert.True(draw.DrawGlyph(font, gid));
        GpuTexel[] atlas = draw.Encode()!.Texels.ToArray();
        (double mean, double max) = Compare(font, gid, pixelsPerEm, (x, y, s) => SlugSingle(atlas, 0, x, y, s, s));
        // Edge pixels differ by the antialiasing filter; anything else would be a wrong winding.
        Assert.True(mean < 0.03, $"mean {mean}");
        Assert.True(max < 0.75, $"max {max}");
    }

    [Fact]
    public void PaintBlobRendersTheGlyph()
    {
        var font = new Font(Face.FromFile(GpuDrawTests.ApiFont("OpenSans-Regular.ttf")));
        uint gid = GpuDrawTests.Glyph(font, 'e');
        var paint = new GpuPaint();
        paint.PushTransform(1, 0, 0, 1, 0, 0);
        paint.PaintGlyph(font, gid);
        paint.PopTransform();
        GpuTexel[] atlas = paint.Encode()!.Texels.ToArray();
        (double mean, double max) = Compare(font, gid, 32f, (x, y, s) => PaintAlpha(atlas, x, y, s));
        Assert.True(mean < 0.03, $"mean {mean}");
        Assert.True(max < 0.75, $"max {max}");

        // A rotated clip: the pen's transform is baked into the outline.
        paint.PushTransform(0, 1, -1, 0, 0, 0);
        paint.PushClipGlyph(gid, font);
        paint.PopTransform();
        paint.Color(false, Color.FromBgra(0, 0, 0, 255));
        paint.PopClip();
        atlas = paint.Encode()!.Texels.ToArray();
        float sc = 32f / font.Face.Upem;
        var flat = new Flattener();
        font.DrawGlyph(gid, ref flat);
        flat.Close();
        int wrong = 0, total = 0;
        for (int py = -40; py < 40; py++)
        {
            for (int px = -40; px < 40; px++)
            {
                float x = (px + 0.5f) / sc, y = (py + 0.5f) / sc;
                // (x, y) = R(u, v) with R a quarter turn: u = y, v = -x.
                bool inside = flat.Inside(y, -x);
                float a = PaintAlpha(atlas, x, y, sc);
                if ((inside && a < 0.01f) || (!inside && a > 0.99f))
                {
                    wrong++;
                }
                total++;
            }
        }
        Assert.True(wrong < total / 100, $"{wrong}/{total}");
    }
}
