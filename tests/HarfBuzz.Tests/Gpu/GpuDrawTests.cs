using HarfBuzz.Gpu;
using static HarfBuzz.Tests.Gpu.HbDrawState;

namespace HarfBuzz.Tests.Gpu;

/// <summary>Port of the draw-encoder tests of <c>test/api/test-gpu.cc</c>.</summary>
public sealed class GpuDrawTests
{
    internal static string ApiFont(string name) =>
        Path.Combine(HintingOracleTests.RepositoryRoot, ".references", "harfbuzz", "test", "api", "fonts", name);

    internal static Font Roboto() => new(Face.FromFile(ApiFont("Roboto-Regular.abc.ttf")));

    internal static uint Glyph(Font font, char c)
    {
        Assert.True(font.TryGetNominalGlyph(c, out uint gid));
        return gid;
    }

    [Fact]
    public void CreateDestroy() => Assert.NotNull(new GpuDraw());

    [Fact]
    public void EmptyEncode()
    {
        var draw = new GpuDraw();
        GpuBlob? blob = draw.Encode(out GlyphExtents ext);
        Assert.NotNull(blob);
        Assert.Same(GpuBlob.Empty, blob);
        Assert.Equal(0, blob.Length);
        Assert.Equal(default, ext);
    }

    [Fact]
    public void EncodeGlyph()
    {
        Font font = Roboto();
        var draw = new GpuDraw();
        draw.DrawGlyph(font, Glyph(font, 'a'));
        GpuBlob? blob = draw.Encode(out GlyphExtents ext);
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
        Assert.Equal(0, blob.Length % 8);
        Assert.True(ext.Width > 0);
        Assert.True(ext.Height < 0);
    }

    [Fact]
    public void Reset()
    {
        Font font = Roboto();
        uint gid = Glyph(font, 'a');
        var draw = new GpuDraw();
        draw.DrawGlyph(font, gid);
        Assert.True(draw.Encode()!.Length > 0);
        draw.Reset();
        Assert.Equal(0, draw.Encode()!.Length);
        draw.DrawGlyph(font, gid);
        Assert.True(draw.Encode()!.Length > 0);
    }

    [Fact]
    public void Budget()
    {
        Font font = Roboto();
        uint gid = Glyph(font, 'a');

        var draw = new GpuDraw();
        Assert.Equal(GpuBudget.Default, draw.Budget);
        Assert.True(draw.BudgetRemaining > 0);
        Assert.True(draw.BudgetRemaining < GpuBudget.Unlimited);

        draw.SetBudget(1);
        draw.DrawGlyph(font, gid);
        Assert.True(draw.BudgetRemaining < 0);
        draw.Clear();
        Assert.Equal(1, draw.Budget);
        Assert.Equal(1, draw.BudgetRemaining);

        var st = new HbDrawState(draw);
        st.MoveTo(0, 0);
        st.LineTo(1, 0);
        Assert.Equal(0, draw.BudgetRemaining);
        st.LineTo(2, 0);
        Assert.True(draw.BudgetRemaining < 0);

        draw.Clear();
        Assert.Equal(1, draw.BudgetRemaining);
        draw.Reset();
        Assert.Equal(GpuBudget.Default, draw.Budget);
        Assert.True(draw.BudgetRemaining > 0);

        var paint = new GpuPaint();
        Assert.Equal(GpuBudget.Default, paint.Budget);
        Assert.True(paint.BudgetRemaining > 0);
        Assert.True(paint.BudgetRemaining < GpuBudget.Unlimited);

        // Identity clip extraction must borrow the paint session counter.
        paint.SetBudget(1);
        paint.PushClipGlyph(gid, font);
        paint.Color(false, Color.FromBgra(0, 0, 0, 255));
        paint.PopClip();
        Assert.True(paint.BudgetRemaining < 0);

        paint.Clear();
        Assert.Equal(1, paint.Budget);
        Assert.Equal(1, paint.BudgetRemaining);

        // The transforming pen must expose that same live counter.
        paint.PushTransform(2, 0, 0, 2, 0, 0);
        paint.PushClipGlyph(gid, font);
        paint.PopTransform();
        paint.Color(false, Color.FromBgra(0, 0, 0, 255));
        paint.PopClip();
        Assert.True(paint.BudgetRemaining < 0);

        paint.Reset();
        Assert.Equal(GpuBudget.Default, paint.Budget);
        Assert.True(paint.BudgetRemaining > 0);

        draw.SetBudget(GpuBudget.Unlimited);
        Assert.Equal(GpuBudget.Unlimited, draw.BudgetRemaining);
        paint.SetBudget(GpuBudget.Unlimited);
        Assert.Equal(GpuBudget.Unlimited, paint.BudgetRemaining);
    }

    [Fact]
    public void BudgetCubic()
    {
        // A cubic that no quadratic fits must not be worked on once the budget is spent; the
        // attempts themselves are charged.
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        draw.SetBudget(0);
        st.MoveTo(0, 0);
        st.CubicTo(1e9f, 3e8f, 1e9f, -7e8f, 3f, 3e9f);
        Assert.Equal(-1, draw.BudgetRemaining);
    }

    [Fact]
    public void CubicUnencodable()
    {
        // A cubic far beyond the encodable coordinates is emitted as its control polygon, for a few units.
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        draw.SetBudget(64);
        st.MoveTo(0, 0);
        st.CubicTo(1e9f, 3e8f, 1e9f, -7e8f, 3f, 3e9f);
        Assert.True(draw.BudgetRemaining >= 0);
        Assert.Null(draw.Encode());

        // Likewise when both ends are within reach.
        draw.SetBudget(64);
        st.Reset();
        st.MoveTo(0, 0);
        st.CubicTo(1e9f, 3e8f, 1e9f, -7e8f, 3f, 3f);
        Assert.True(draw.BudgetRemaining >= 0);
        Assert.Null(draw.Encode());

        // And when its middle is too: the control points cancel there.
        draw.SetBudget(64);
        st.Reset();
        st.MoveTo(0, 0);
        st.CubicTo(0f, 3e9f, 0f, -3e9f, 8f, 0f);
        Assert.True(draw.BudgetRemaining >= 0);
        Assert.Null(draw.Encode());

        // And for coordinates that are not numbers at all.
        draw.SetBudget(64);
        st.Reset();
        st.MoveTo(0, 0);
        st.CubicTo(1f, 2f, 3f, 4f, float.NaN, float.NaN);
        Assert.True(draw.BudgetRemaining >= 0);
    }

    [Theory]
    [InlineData(0f, 0f, 0f, 100f, 100f, 100f, 100f, 100f)]
    [InlineData(0f, 0f, 0f, 0f, 0f, 100f, 100f, 100f)]
    public void CubicControlOnEnd(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3)
    {
        // No tangent at one end: still a few quadratics, not worked on to the limit.
        var draw = new GpuDraw();
        draw.SetBudget(32);
        var st = new HbDrawState(draw);
        st.MoveTo(x0, y0);
        st.CubicTo(x1, y1, x2, y2, x3, y3);
        st.ClosePath();
        Assert.True(draw.BudgetRemaining >= 0);
        GpuBlob? blob = draw.Encode();
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
    }

    private static byte[] EncodeOneCurve(GpuDraw draw, float[] c)
    {
        draw.Reset();
        var st = new HbDrawState(draw);
        st.MoveTo(c[0], c[1]);
        if (c.Length == 8)
        {
            st.CubicTo(c[2], c[3], c[4], c[5], c[6], c[7]);
        }
        else
        {
            st.QuadraticTo(c[2], c[3], c[4], c[5]);
        }
        st.ClosePath();
        GpuBlob? blob = draw.Encode();
        Assert.NotNull(blob);
        return blob.ToArray();
    }

    public static TheoryData<float[], float[], bool> SingleQuadraticCases => new()
    {
        // Handles all the way and a third of the way to (12,12).
        { [0, 0, 12, 12, 20, 4, 24, 0], [0, 0, 12, 12, 24, 0], true },
        // A control point on its end point: the cubic leaves toward the other control point.
        { [0, 0, 0, 0, 4, 4, 8, 0], [0, 0, 4, 4, 8, 0], true },
        // The first one eight times the size is too far from its quadratic.
        { [0, 0, 96, 96, 160, 32, 192, 0], [0, 0, 96, 96, 192, 0], false },
    };

    [Theory]
    [MemberData(nameof(SingleQuadraticCases))]
    public void CubicSingleQuadratic(float[] cubic, float[] quadratic, bool same)
    {
        var draw = new GpuDraw();
        byte[] c = EncodeOneCurve(draw, cubic);
        byte[] q = EncodeOneCurve(draw, quadratic);
        Assert.NotEmpty(c);
        Assert.Equal(same, c.AsSpan().SequenceEqual(q));
    }

    [Fact]
    public void ShaderSources()
    {
        Assert.NotNull(GpuShaders.GetSource(GpuShaderStage.Fragment, GpuShaderLanguage.Glsl));
        Assert.NotNull(GpuShaders.GetSource(GpuShaderStage.Vertex, GpuShaderLanguage.Glsl));
        Assert.NotNull(GpuShaders.GetDrawSource(GpuShaderStage.Fragment, GpuShaderLanguage.Glsl));
        Assert.Equal("", GpuShaders.GetDrawSource(GpuShaderStage.Vertex, GpuShaderLanguage.Glsl));
        Assert.Null(GpuShaders.GetSource(GpuShaderStage.Fragment, GpuShaderLanguage.Invalid));
        Assert.Null(GpuShaders.GetDrawSource(GpuShaderStage.Vertex, GpuShaderLanguage.Invalid));
    }

    /// <summary>The shader strings are the C headers' strings: each source line followed by a newline.</summary>
    [Theory]
    [InlineData("hb-gpu-fragment", "shared")]
    [InlineData("hb-gpu-vertex", "shared")]
    [InlineData("hb-gpu-draw-fragment", "draw")]
    [InlineData("hb-gpu-paint-fragment", "paint")]
    public void ShaderSourcesMatchUpstream(string file, string kind)
    {
        GpuShaderStage stage = file.EndsWith("vertex", StringComparison.Ordinal) ? GpuShaderStage.Vertex : GpuShaderStage.Fragment;
        foreach ((string ext, GpuShaderLanguage lang) in new[]
        {
            ("glsl", GpuShaderLanguage.Glsl), ("wgsl", GpuShaderLanguage.Wgsl),
            ("msl", GpuShaderLanguage.Msl), ("hlsl", GpuShaderLanguage.Hlsl),
        })
        {
            string path = Path.Combine(HintingOracleTests.RepositoryRoot, ".references", "harfbuzz", "src", $"{file}.{ext}");
            string expected = string.Concat(File.ReadAllText(path).Split('\n').Select(l => l.TrimEnd('\r')).ToArray().SkipLastIfEmpty().Select(l => l + "\n"));
            string? got = kind switch
            {
                "shared" => GpuShaders.GetSource(stage, lang),
                "draw" => GpuShaders.GetDrawSource(stage, lang),
                _ => GpuShaders.GetPaintSource(stage, lang),
            };
            Assert.Equal(expected, got);
        }
    }

    [Fact]
    public void EncodeQuantizesExtentsOutward()
    {
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        st.MoveTo(0.24f, 0.24f);
        st.LineTo(0.76f, 0.24f);
        st.LineTo(0.76f, 0.76f);
        st.ClosePath();
        GpuBlob? blob = draw.Encode();
        Assert.NotNull(blob);
        Assert.Equal(new GpuTexel(0, 0, 4, 4), blob.Texels[0]);
    }

    [Fact]
    public void EncodePreservesTouchingContours()
    {
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        st.MoveTo(0, 0);
        st.LineTo(1, 0);
        st.LineTo(0, 1);
        st.ClosePath();
        st.MoveTo(0, 0);
        st.QuadraticTo(-0.75f, 0.25f, -0.25f, -1f);
        st.ClosePath();
        GpuBlob? blob = draw.Encode();
        Assert.NotNull(blob);
        Assert.Contains(new GpuTexel(0, 0, -3, 1), blob.Texels.ToArray());
    }

    [Fact]
    public void RecycleBlob()
    {
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        st.MoveTo(0, 0);
        st.LineTo(1, 0);
        st.LineTo(0, 1);
        st.ClosePath();
        GpuBlob? blob = draw.Encode();
        Assert.NotNull(blob);
        int firstLength = blob.Length;
        Assert.True(firstLength > 0);
        draw.RecycleBlob(blob);
        draw.Reset();

        st.MoveTo(0, 0);
        st.LineTo(2, 0);
        st.LineTo(2, 2);
        st.LineTo(0, 2);
        st.ClosePath();
        st.MoveTo(0.25f, 0.25f);
        st.QuadraticTo(1, 1.75f, 1.75f, 0.25f);
        st.QuadraticTo(1, -0.5f, 0.25f, 0.25f);
        st.ClosePath();
        GpuBlob? blob2 = draw.Encode();
        Assert.NotNull(blob2);
        Assert.Same(blob, blob2);
        Assert.True(blob2.Length > firstLength);

        // Recycling the empty singleton is ignored and leaves it empty.
        draw.RecycleBlob(GpuBlob.Empty);
        st.MoveTo(0, 0);
        st.LineTo(1, 0);
        st.LineTo(0, 1);
        st.ClosePath();
        Assert.True(draw.Encode()!.Length > 0);
        Assert.Equal(0, GpuBlob.Empty.Length);
    }

    /// <summary>
    /// test_recycle_blob_immutable's concern, without hb_blob_t's sub-blobs: a blob that is not handed back
    /// keeps its data however many encodes follow.
    /// </summary>
    [Fact]
    public void BlobNotRecycledKeepsItsData()
    {
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        st.MoveTo(0, 0);
        st.LineTo(1, 0);
        st.LineTo(0, 1);
        st.ClosePath();
        GpuBlob? blob = draw.Encode();
        Assert.NotNull(blob);
        byte[] copy = blob.ToArray();
        for (int i = 0; i < 8; i++)
        {
            float x = 3f * i;
            st.MoveTo(x, 0);
            st.LineTo(x + 2, 0);
            st.QuadraticTo(x + 3, 1, x + 2, 2);
            st.LineTo(x, 2);
            st.ClosePath();
        }
        GpuBlob? blob2 = draw.Encode();
        Assert.NotNull(blob2);
        Assert.NotSame(blob, blob2);
        Assert.True(blob2.Length > copy.Length);
        Assert.Equal(copy, blob.ToArray());
    }

    /// <summary>
    /// Every curve is listed in every band its quantized bounding box reaches into
    /// (https://github.com/harfbuzz/harfbuzz/issues/6131).
    /// </summary>
    internal static void AssertBandMembership(ReadOnlySpan<GpuTexel> t)
    {
        int texelCount = t.Length;
        if (texelCount < 2)
        {
            return;
        }
        double minX = t[0].R / 4.0, minY = t[0].G / 4.0;
        double maxX = t[0].B / 4.0, maxY = t[0].A / 4.0;
        int numHBands = t[1].R, numVBands = t[1].G;
        Assert.True(numHBands > 0);
        Assert.True(numVBands > 0);
        Assert.True(2 + numHBands + numVBands <= texelCount);
        double hbandSize = (maxY - minY) / numHBands;
        double vbandSize = (maxX - minX) / numVBands;
        for (int b = 0; b < numHBands + numVBands; b++)
        {
            bool horizontal = b < numHBands;
            int count = (ushort)t[2 + b].R;
            int list = t[2 + b].G + 32768;
            Assert.True(list + count <= texelCount);
            for (int ci = 0; ci < count; ci++)
            {
                int c = t[list + ci].R + 32768;
                Assert.True(c + 1 < texelCount);
                int lo, hi;
                if (horizontal)
                {
                    int q1 = t[c].G, q2 = t[c].A, q3 = t[c + 1].G;
                    if ((q1 == q2 && q2 == q3) || !(hbandSize > 0))
                    {
                        continue;
                    }
                    lo = (int)Math.Floor(((Math.Min(Math.Min(q1, q2), q3) / 4.0) - minY) / hbandSize);
                    hi = (int)Math.Floor(((Math.Max(Math.Max(q1, q2), q3) / 4.0) - minY) / hbandSize);
                    lo = Math.Max(lo, 0);
                    hi = Math.Min(hi, numHBands - 1);
                }
                else
                {
                    int q1 = t[c].R, q2 = t[c].B, q3 = t[c + 1].R;
                    if ((q1 == q2 && q2 == q3) || !(vbandSize > 0))
                    {
                        continue;
                    }
                    lo = (int)Math.Floor(((Math.Min(Math.Min(q1, q2), q3) / 4.0) - minX) / vbandSize);
                    hi = (int)Math.Floor(((Math.Max(Math.Max(q1, q2), q3) / 4.0) - minX) / vbandSize);
                    lo = Math.Max(lo, 0);
                    hi = Math.Min(hi, numVBands - 1);
                }
                for (int ob = lo; ob <= hi; ob++)
                {
                    int obb = horizontal ? ob : numHBands + ob;
                    int ocount = (ushort)t[2 + obb].R;
                    int olist = t[2 + obb].G + 32768;
                    Assert.True(olist + ocount <= texelCount);
                    bool found = false;
                    for (int oi = 0; oi < ocount && !found; oi++)
                    {
                        found = t[olist + oi].R + 32768 == c;
                    }
                    Assert.True(found);
                }
            }
        }
    }

    [Fact]
    public void EncodeBandMembership()
    {
        Font font = Roboto();
        // A scale other than upem makes the coordinates fractional, so quantizing rounds.
        font.SetScale(128, 128);
        var draw = new GpuDraw();
        for (uint gid = 0; gid < font.Face.GlyphCount; gid++)
        {
            draw.Clear();
            draw.DrawGlyph(font, gid);
            GpuBlob? blob = draw.Encode();
            Assert.NotNull(blob);
            AssertBandMembership(blob.Texels);
        }
    }

    [Fact]
    public void ExtentsSaturateOverflow()
    {
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        st.MoveTo(-2147483648f, 0);
        st.LineTo(821, 0);
        st.LineTo(821, 1);
        st.ClosePath();
        draw.Encode(out GlyphExtents ext);
        Assert.Equal(new GlyphExtents(int.MinValue, 1, int.MaxValue, -1), ext);
    }

    [Fact]
    public void EncodeRejectsNanPoint()
    {
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        st.MoveTo(0, 0);
        st.LineTo(float.NaN, 500);
        st.LineTo(1, 1);
        st.ClosePath();
        Assert.Null(draw.Encode());

        // The failed encode leaves the encoder usable.
        st.Reset();
        st.MoveTo(0, 0);
        st.LineTo(1, 0);
        st.LineTo(0, 1);
        st.ClosePath();
        GpuBlob? blob = draw.Encode();
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
    }

    [Fact]
    public void EncodeNonFiniteSum()
    {
        var draw = new GpuDraw();
        var st = new HbDrawState(draw);
        st.MoveTo(0, 0);
        st.LineTo(float.PositiveInfinity, float.NegativeInfinity);
        st.LineTo(1, 1);
        st.ClosePath();
        Assert.Null(draw.Encode(out GlyphExtents ext));
        Assert.Equal(0, ext.Width);
        Assert.Equal(0, ext.Height);

        st.Reset();
        st.MoveTo(float.MaxValue, float.MaxValue);
        st.LineTo(0, float.MaxValue);
        st.LineTo(float.MaxValue, 0);
        st.ClosePath();
        Assert.Null(draw.Encode(out ext));
        Assert.Equal(new GlyphExtents(0, int.MaxValue, int.MaxValue, int.MinValue), ext);
    }

    [Fact]
    public void Shapes()
    {
        var draw = new GpuDraw();
        draw.SetScale(1000, 1000);
        var st = new HbDrawState(draw);

        // Tapered line.
        st.Line(10, 10, 4, 50, 30, 2, LineCap.Butt);
        GpuBlob? blob = draw.Encode(out GlyphExtents ext);
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
        Assert.True(ext.Width > 0);

        // A degenerate line is a no-op.
        st.Line(10, 10, 3, 10, 10, 3, LineCap.Butt);
        Assert.Equal(0, draw.Encode(out ext)!.Length);

        // NaN second width defaults to the first; square caps extend each end by half the width.
        st.Line(10, 10, 4, 50, 10, float.NaN, LineCap.Square);
        Assert.NotNull(draw.Encode(out ext));
        Assert.Equal(44, ext.Width);

        // Filled rectangle.
        st.Rectangle(0, 0, 20, 10, float.NaN);
        blob = draw.Encode(out ext);
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
        Assert.Equal(20, ext.Width);

        // Stroked rectangle: the outer edge is half the stroke beyond each side.
        st.Rectangle(0, 0, 20, 10, 2);
        blob = draw.Encode(out ext);
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
        Assert.Equal(22, ext.Width);

        // Filled and stroked circles.
        st.Circle(50, 50, 25, float.NaN);
        Assert.True(draw.Encode()!.Length > 0);
        st.Circle(50, 50, 25, 2);
        Assert.True(draw.Encode()!.Length > 0);
    }
}

internal static class EnumerableExtensions
{
    /// <summary>Drops the empty string after a trailing newline, as Python's <c>splitlines</c> does.</summary>
    public static IEnumerable<string> SkipLastIfEmpty(this string[] lines) =>
        lines.Length > 0 && lines[^1].Length == 0 ? lines.Take(lines.Length - 1) : lines;
}
