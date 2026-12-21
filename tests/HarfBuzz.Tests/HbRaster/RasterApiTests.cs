using HarfBuzz.Raster;

namespace HarfBuzz.Tests.HbRaster;

/// <summary>Port of HarfBuzz's <c>test/api/test-raster.cc</c> (all 33 cases).</summary>
public sealed class RasterApiTests
{
    internal static string ApiFont(string name) =>
        Path.Combine(HintingOracleTests.RepositoryRoot, ".references", "harfbuzz", "test", "api", "fonts", name);

    internal static Font OpenFont(string name) => new(new Face(File.ReadAllBytes(ApiFont(name))));

    private static void DrawRect(IGlyphOutlineSink rdr, float x0, float y0, float x1, float y1)
    {
        rdr.MoveTo(x0, y0);
        rdr.LineTo(x1, y0);
        rdr.LineTo(x1, y1);
        rdr.LineTo(x0, y1);
        rdr.Close();
    }

    private static byte PixelAt(RasterImage img, int x, int y)
    {
        RasterExtents ext = img.Extents;
        int col = x - ext.XOrigin, row = y - ext.YOrigin;
        if (col < 0 || row < 0 || (uint)col >= ext.Width || (uint)row >= ext.Height)
        {
            return 0;
        }
        return img.Buffer[(int)(row * ext.Stride) + col];
    }

    [Fact]
    public void Rectangle()
    {
        var rdr = RasterDraw.CreateOrFail()!;
        DrawRect(rdr, 2, 2, 30, 30);
        RasterImage img = rdr.Render()!;
        Assert.Equal(new RasterExtents(2, 2, 28, 28, 28), img.Extents);
        Assert.Equal(255, PixelAt(img, 16, 16));
        Assert.Equal(0, PixelAt(img, 0, 0));
        Assert.Equal(0, PixelAt(img, 31, 31));
        Assert.Equal(255, PixelAt(img, 2, 16));
        Assert.Equal(255, PixelAt(img, 29, 16));
        Assert.Equal(0, PixelAt(img, 30, 16));
        img = rdr.Render()!;
        Assert.Equal(0u, img.Extents.Width);
        Assert.Equal(0u, img.Extents.Height);
    }

    [Fact]
    public void Accumulate()
    {
        var rdr = RasterDraw.CreateOrFail()!;
        DrawRect(rdr, 0, 0, 10, 10);
        DrawRect(rdr, 20, 0, 30, 10);
        RasterImage img = rdr.Render()!;
        Assert.Equal(255, PixelAt(img, 5, 5));
        Assert.Equal(255, PixelAt(img, 25, 5));
        Assert.Equal(0, PixelAt(img, 15, 5));
    }

    [Fact]
    public void SubpixelEdge()
    {
        var rdr = RasterDraw.CreateOrFail()!;
        DrawRect(rdr, 2.5f, 2, 30, 30);
        RasterImage img = rdr.Render()!;
        int v = PixelAt(img, 2, 16);
        Assert.InRange(v, 1, 254);
        Assert.Equal(255, PixelAt(img, 3, 16));
    }

    [Fact]
    public void ManyCoincidentEdges()
    {
        var rdr = RasterDraw.CreateOrFail()!;
        for (int i = 0; i < 16449; i++)
        {
            DrawRect(rdr, 0, 0, 255f / 256f, 1);
        }
        RasterImage img = rdr.Render()!;
        Assert.Equal(255, PixelAt(img, 0, 0));
        for (int i = 0; i < 256; i++)
        {
            DrawRect(rdr, 0, 0, 1, 1);
        }
        img = rdr.Render()!;
        Assert.Equal(255, PixelAt(img, 0, 0));
    }

    [Fact]
    public void Transform()
    {
        var rdr = RasterDraw.CreateOrFail()!;
        rdr.SetTransform(2, 0, 0, 2, 0, 0);
        DrawRect(rdr, 0, 0, 10, 10);
        RasterImage img = rdr.Render()!;
        Assert.Equal(20u, img.Extents.Width);
        Assert.Equal(20u, img.Extents.Height);
        Assert.Equal(255, PixelAt(img, 10, 10));
    }

    [Fact]
    public void SetGlyphExtentsWithTransform()
    {
        var rdr = RasterDraw.CreateOrFail()!;
        rdr.SetTransform(2, 0, 0, 3, 5, 7);
        var gext = new GlyphExtents(1, 4, 10, -6);
        Assert.True(rdr.SetGlyphExtents(gext));
        DrawRect(rdr, gext.XBearing, gext.YBearing + gext.Height, gext.XBearing + gext.Width, gext.YBearing);
        RasterImage img = rdr.Render()!;
        Assert.Equal(7, img.Extents.XOrigin);
        Assert.Equal(1, img.Extents.YOrigin);
        Assert.Equal(20u, img.Extents.Width);
        Assert.Equal(18u, img.Extents.Height);
    }

    [Fact]
    public void ImageNonfiniteTransform()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 32, 32, 0));
        paint.PushTransform(1e30f, 0, 0, 1e30f, 0, 0);
        paint.PushTransform(1e30f, 0, 0, 1e30f, 0, 0);
        byte[] pixels = new byte[4 * 4 * 4];
        paint.Image(pixels, 4, 4, PaintImageFormat.Bgra, 0, new GlyphExtents(0, 32, 32, -32));
        paint.PopTransform();
        paint.PopTransform();
    }

    [Fact]
    public void SetGlyphExtentsOverflow()
    {
        var gext = new GlyphExtents(-2000000000, 2000000000, 2000000000, -2000000000);
        var rdr = RasterDraw.CreateOrFail()!;
        rdr.SetTransform(1000, 0, 0, 1000, 0, 0);
        rdr.SetGlyphExtents(gext);
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetTransform(1000, 0, 0, 1000, 0, 0);
        paint.SetGlyphExtents(gext);
    }

    [Fact]
    public void ExtremeOrigins()
    {
        RasterExtents[] extents =
        [
            new(int.MaxValue, int.MinValue + 1, 1, 1, 0),
            new(int.MinValue, 2, 1, 1, 0),
            new(int.MaxValue, 2, 1, 1, 0),
            new(0, int.MaxValue, 1, 1, 0),
        ];
        foreach (RasterExtents ext in extents)
        {
            var draw = RasterDraw.CreateOrFail()!;
            DrawRect(draw, -2, 2, 2, 4);
            draw.SetExtents(ext);
            RasterImage img = draw.Render()!;
            Assert.Equal(0, img.Buffer[0]);
        }
    }

    [Fact]
    public void BudgetLifecycle()
    {
        Font font = OpenFont("glyphs.ttf");
        var draw = RasterDraw.CreateOrFail()!;
        Assert.Equal(RasterBudget.Default, draw.Budget);
        Assert.InRange(draw.BudgetRemaining, 1, RasterBudget.Unlimited - 1);
        Assert.True(draw.SetBudget(1));
        draw.DrawGlyph(font, 0);
        Assert.True(draw.BudgetRemaining < 0);
        draw.Clear();
        Assert.Equal(1, draw.Budget);
        Assert.Equal(1, draw.BudgetRemaining);
        draw.Reset();
        Assert.Equal(RasterBudget.Default, draw.Budget);
        Assert.True(draw.BudgetRemaining > 0);

        var paint = RasterPaint.CreateOrFail()!;
        Assert.Equal(RasterBudget.Default, paint.Budget);
        Assert.InRange(paint.BudgetRemaining, 1, RasterBudget.Unlimited - 1);
        paint.SetExtents(new RasterExtents(0, 0, 1, 1, 0));
        Assert.True(paint.SetBudget(2));
        paint.PaintGlyph(font, 0);
        Assert.True(paint.BudgetRemaining < 0);
        paint.Clear();
        Assert.Equal(2, paint.Budget);
        Assert.Equal(2, paint.BudgetRemaining);
        paint.Reset();
        Assert.Equal(RasterBudget.Default, paint.Budget);
        Assert.True(paint.BudgetRemaining > 0);

        Assert.True(draw.SetBudget(RasterBudget.Unlimited));
        Assert.Equal(RasterBudget.Unlimited, draw.BudgetRemaining);
        Assert.True(paint.SetBudget(RasterBudget.Unlimited));
        Assert.Equal(RasterBudget.Unlimited, paint.BudgetRemaining);
    }

    [Fact]
    public void BudgetNonfiniteCurve()
    {
        var draw = RasterDraw.CreateOrFail()!;
        for (int fixedExtents = 0; fixedExtents < 2; fixedExtents++)
        {
            draw.Reset();
            if (fixedExtents != 0)
            {
                draw.SetExtents(new RasterExtents(0, 0, 32, 32, 0));
            }
            Assert.True(draw.SetBudget(256));
            draw.MoveTo(float.NaN, float.NaN);
            draw.QuadraticTo(float.NaN, float.NaN, float.NaN, float.NaN);
            draw.CubicTo(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);
            draw.MoveTo(1, 2);
            draw.QuadraticTo(float.NaN, 3, 4, 4);
            draw.CubicTo(6, 5, 8, float.NaN, 10, 7);
            Assert.Equal(256, draw.BudgetRemaining);
            draw.MoveTo(1, 2);
            draw.QuadraticTo(3, float.PositiveInfinity, 4, 5);
            draw.QuadraticTo(6, 7, float.NegativeInfinity, 8);
            draw.CubicTo(float.PositiveInfinity, 9, 10, float.NegativeInfinity, 11, 12);
            draw.CubicTo(13, 14, 15, 16, float.PositiveInfinity, float.PositiveInfinity);
            draw.Close();
            Assert.True(draw.BudgetRemaining > 0);
            draw.Render();
        }
    }

    [Fact]
    public void BudgetCurveTooLarge()
    {
        var draw = RasterDraw.CreateOrFail()!;
        const long Budget = 1 << 20;
        for (int fixedExtents = 0; fixedExtents < 2; fixedExtents++)
        {
            void Start()
            {
                draw.Reset();
                if (fixedExtents != 0)
                {
                    draw.SetExtents(new RasterExtents(0, 0, 32, 32, 0));
                }
                Assert.True(draw.SetBudget(Budget));
            }

            Start();
            draw.MoveTo(0, 0);
            draw.QuadraticTo(1e5f, 0, 1e5f, 1e5f);
            long left = draw.BudgetRemaining;
            Assert.True(left < Budget);
            draw.MoveTo(0, 0);
            draw.CubicTo(20, 0, 30, 10, 30, 30);
            Assert.True(draw.BudgetRemaining < left);

            Start();
            draw.MoveTo(0, 0);
            draw.QuadraticTo(1e30f, 0, 1e30f, 1e30f);
            left = draw.BudgetRemaining;
            Assert.True(left >= Budget - 12);
            draw.MoveTo(0, 0);
            draw.CubicTo(20, 0, 30, 10, 30, 30);
            draw.QuadraticTo(1e30f, 0, 1e30f, 1e30f);
            Assert.Equal(left, draw.BudgetRemaining);

            Start();
            draw.MoveTo(0, 0);
            draw.CubicTo(1e30f, 0, 1e30f, 1e30f, 0, 1e30f);
            left = draw.BudgetRemaining;
            Assert.True(left >= Budget - 12);
            draw.MoveTo(0, 0);
            draw.CubicTo(20, 0, 30, 10, 30, 30);
            Assert.Equal(left, draw.BudgetRemaining);
            draw.Render();
        }
    }

    [Fact]
    public void BudgetColrOutline()
    {
        Font font = OpenFont("COLRv0.extents.ttf");
        const uint ColrGlyph = 13;
        var extents = new RasterExtents(0, 0, 1, 1, 0);
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(extents);
        Assert.True(paint.SetBudget(1 << 20));
        paint.PaintGlyph(font, ColrGlyph);
        long remaining = paint.BudgetRemaining;
        Assert.True(remaining < 1 << 20);
        Assert.True(remaining >= 0);

        paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(extents);
        Assert.True(paint.SetBudget(1));
        paint.PaintGlyph(font, ColrGlyph);
        Assert.True(paint.BudgetRemaining < 0);
    }

    [Fact]
    public void BackgroundPremultiplied()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 2, 2, 0));
        paint.Background = Color.FromBgra(0, 0, 255, 128);
        paint.PushClipRectangle(0, 0, 2, 2);
        paint.PopClip();
        RasterImage img = paint.Render()!;
        RasterExtents e = img.Extents;
        for (int y = 0; y < e.Height; y++)
        {
            for (int x = 0; x < e.Width; x++)
            {
                Assert.Equal(new byte[] { 0, 0, 0x80, 0x80 }, img.Buffer.Slice((int)(y * e.Stride) + (x * 4), 4).ToArray());
            }
        }
    }

    [Fact]
    public void BackgroundStride()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 2, 4, 9));
        paint.Background = Color.FromBgra(0, 0, 255, 255);
        paint.PushClipRectangle(0, 0, 2, 4);
        paint.PopClip();
        RasterImage img = paint.Render()!;
        RasterExtents e = img.Extents;
        for (int y = 0; y < e.Height; y++)
        {
            for (int x = 0; x < e.Width; x++)
            {
                Assert.Equal(new byte[] { 0, 0, 0xff, 0xff }, img.Buffer.Slice((int)(y * e.Stride) + (x * 4), 4).ToArray());
            }
        }
    }

    [Fact]
    public void PaintReset()
    {
        var fresh = RasterPaint.CreateOrFail()!;
        var paint = RasterPaint.CreateOrFail()!;
        Color background = Color.FromBgra(0, 255, 0, 255);
        paint.Background = background;
        paint.Palette = 7;
        paint.Clear();
        Assert.Equal(background, paint.Background);
        Assert.Equal(7u, paint.Palette);

        var ext = new RasterExtents(0, 0, 1, 1, 0);
        paint.SetExtents(ext);
        paint.PushClipRectangle(0, 0, 1, 1);
        paint.PopClip();
        RasterImage image = paint.Render()!;
        Assert.Equal(255, image.Buffer[3]);
        paint.RecycleImage(image);

        paint.Reset();
        Assert.Equal(fresh.Background, paint.Background);
        Assert.Equal(fresh.Palette, paint.Palette);
        paint.SetExtents(ext);
        paint.PushClipRectangle(0, 0, 1, 1);
        paint.PopClip();
        image = paint.Render()!;
        Assert.Equal(0, image.Buffer[3]);
    }

    [Fact]
    public void PaintRecycleNull()
    {
        var paint = RasterPaint.CreateOrFail()!;
        RasterImage? image = paint.Render();
        Assert.Null(image);
        paint.RecycleImage(image);
        paint.SetExtents(new RasterExtents(0, 0, 1, 1, 0));
        Assert.NotNull(paint.Render());
    }

    [Fact]
    public void PaintHslLuminosityWeights()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 1, 1, 0));
        paint.Color(true, Color.FromBgra(255, 0, 0, 255));
        paint.PushGroup();
        paint.Color(true, Color.FromBgra(0, 0, 255, 255));
        paint.PopGroup(CompositeMode.HslLuminosity);
        RasterImage img = paint.Render()!;
        Assert.Equal(new byte[] { 255, 54, 54, 255 }, img.Buffer[..4].ToArray());
    }

    private static readonly ColorStop[] s_twoColorStops =
    [
        new(0, false, Color.FromBgra(0, 0, 255, 255)),
        new(1, false, Color.FromBgra(255, 0, 0, 255)),
    ];

    [Fact]
    public void PaintRadialGradientTip()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 120, 100, 0));
        paint.PushClipRectangle(0, 0, 120, 100);
        paint.RadialGradient(new ColorLine(s_twoColorStops, PaintExtend.Pad), 60, 50, 10, 100, 50, 30);
        paint.PopClip();
        RasterImage img = paint.Render()!;
        RasterExtents ext = img.Extents;
        int Alpha(int x) => img.Buffer[(int)(50 * ext.Stride) + (x * 4) + 3];
        Assert.Equal(255, Alpha(110));
        Assert.Equal(255, Alpha(80));
        Assert.Equal(255, Alpha(45));
        Assert.Equal(0, Alpha(35));
        Assert.Equal(0, Alpha(10));
    }

    private static (int Middle, int Others) PaintRadialGradientRows(float x0, float r0, float x1, float r1, PaintExtend extend)
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 8, 3, 0));
        paint.PushClipRectangle(0, 0, 8, 3);
        paint.RadialGradient(new ColorLine(s_twoColorStops, extend), x0, 1.5f, r0, x1, 1.5f, r1);
        paint.PopClip();
        RasterImage img = paint.Render()!;
        RasterExtents ext = img.Extents;
        int middle = 0, others = 0;
        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                if (img.Buffer[(int)(y * ext.Stride) + (x * 4) + 3] != 0)
                {
                    if (y == 1)
                    {
                        middle++;
                    }
                    else
                    {
                        others++;
                    }
                }
            }
        }
        return (middle, others);
    }

    [Theory]
    [InlineData(PaintExtend.Pad)]
    [InlineData(PaintExtend.Repeat)]
    [InlineData(PaintExtend.Reflect)]
    public void PaintRadialGradientZeroRadii(PaintExtend extend)
    {
        Assert.Equal((0, 0), PaintRadialGradientRows(0, 0, 8, 0, extend));
        Assert.Equal((0, 0), PaintRadialGradientRows(4, 0, 4, 0, extend));
        (int middle, int others) = PaintRadialGradientRows(0.5f, 0, 7.5f, 3, extend);
        Assert.Equal(8, middle);
        Assert.True(others > 0);
        Assert.Equal((8, 16), PaintRadialGradientRows(4.5f, 0, 4.5f, 3, extend));
    }

    [Fact]
    public void SetExtentsWhilePainting()
    {
        var paint = RasterPaint.CreateOrFail()!;
        var big = new RasterExtents(0, 0, 64, 64, 0);
        var small = new RasterExtents(0, 0, 4, 4, 0);
        paint.SetExtents(big);
        paint.Color(true, Color.FromBgra(255, 0, 0, 255));
        paint.SetExtents(small);
        paint.PushGroup();
        paint.Color(true, Color.FromBgra(0, 0, 255, 255));
        paint.PopGroup(CompositeMode.SrcOver);
        RasterImage img = paint.Render()!;
        RasterExtents e = img.Extents;
        Assert.Equal(64u, e.Width);
        Assert.Equal(64u, e.Height);
        for (int y = 0; y < e.Height; y++)
        {
            for (int x = 0; x < e.Width; x++)
            {
                Assert.Equal(new byte[] { 0, 0, 0xff, 0xff }, img.Buffer.Slice((int)(y * e.Stride) + (x * 4), 4).ToArray());
            }
        }
        Assert.False(paint.TryGetExtents(out _));
        Assert.Null(paint.Render());
        paint.SetExtents(small);
        paint.Color(true, Color.FromBgra(0, 0, 255, 255));
        img = paint.Render()!;
        Assert.Equal(4u, img.Extents.Width);
        Assert.Equal(4u, img.Extents.Height);
    }

    [Theory]
    [InlineData(1f, 0f, 0.2f, 1f, 0f, 0f, 38)]
    [InlineData(1f, 0f, 0.2f, -1f, 0f, 64f, 38)]
    [InlineData(0f, 1f, -1f, 0f, 64f, 0f, 32)]
    public void ClipRectangleTransformed(float xx, float yx, float xy, float yy, float dx, float dy, int centerX)
    {
        for (int depth = 1; depth <= 2; depth++)
        {
            var paint = RasterPaint.CreateOrFail()!;
            paint.SetExtents(new RasterExtents(0, 0, 64, 64, 0));
            paint.PushTransform(xx, yx, xy, yy, dx, dy);
            for (int i = 0; i < depth; i++)
            {
                paint.PushClipRectangle(16, 16, 48, 48);
            }
            paint.Color(true, Color.FromBgra(0, 0, 0, 255));
            for (int i = 0; i < depth; i++)
            {
                paint.PopClip();
            }
            paint.PopTransform();
            RasterImage image = paint.Render()!;
            Assert.Equal(255, image.Buffer[(int)(32 * image.Extents.Stride) + (centerX * 4) + 3]);
            Assert.Equal(0, image.Buffer[3]);
        }
    }

    private static RasterImage PaintEmSquare(Font font, char unicode)
    {
        Assert.True(font.TryGetNominalGlyph(unicode, out uint glyph));
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 64, 64, 0));
        paint.PaintGlyph(font, glyph);
        return paint.Render()!;
    }

    private static char EmSquarePixel(RasterImage img, int x, int y)
    {
        ReadOnlySpan<byte> p = img.Buffer.Slice((int)(y * img.Extents.Stride) + (x * 4), 4);
        if (p[3] == 0)
        {
            return '-';
        }
        if (p[3] != 255)
        {
            return '?';
        }
        if (p[2] == 255 && p[1] == 0 && p[0] == 0)
        {
            return 'r';
        }
        if (p[2] == 0 && p[1] < 80 && p[0] == 255)
        {
            return 'b';
        }
        return '?';
    }

    private static string EmSquarePixels(RasterImage img)
    {
        (int X, int Y)[] at = [(4, 32), (21, 32), (23, 32), (32, 32), (39, 32), (42, 32), (60, 4)];
        return new string(at.Select(a => EmSquarePixel(img, a.X, a.Y)).ToArray());
    }

    [Fact]
    public void PaintColorLineNoLength()
    {
        Font font = OpenFont("colr-color-line-no-length.ttf");
        font.SetScale(64, 64);
        (char, string)[] tests =
        [
            ('a', "rrrrrrr"), ('b', "rrbbbbb"), ('c', "bbrrrbb"), ('d', "-------"), ('e', "-------"),
            ('f', "rrrrrrr"), ('g', "-------"), ('h', "-------"), ('i', "rrbbbbb"), ('j', "-------"),
            ('k', "r?????b"), ('l', "-------"),
        ];
        foreach ((char u, string pixels) in tests)
        {
            Assert.Equal(pixels, EmSquarePixels(PaintEmSquare(font, u)));
        }
        font.SetVariations([new Variation(Tag.Create('w', 'g', 'h', 't'), 1f)]);
        Assert.Equal("-------", EmSquarePixels(PaintEmSquare(font, 'k')));
        Assert.Equal("r?????b", EmSquarePixels(PaintEmSquare(font, 'l')));
    }

    [Fact]
    public void ImageBgra()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 2, 2, 9));
        paint.Background = Color.FromBgra(0, 0, 0, 255);
        byte[] pixels = [16, 32, 48, 128, 16, 32, 48, 128, 16, 32, 48, 128, 16, 32, 48, 128];
        paint.PushGroup();
        paint.Image(pixels, 2, 2, PaintImageFormat.Bgra, 0, new GlyphExtents(0, 2, 2, -2));
        paint.PopGroup(CompositeMode.SrcOver);
        RasterImage img = paint.Render()!;
        RasterExtents ext = img.Extents;
        for (int y = 0; y < ext.Height; y++)
        {
            for (int x = 0; x < ext.Width; x++)
            {
                Assert.Equal(new byte[] { 16, 32, 48, 255 }, img.Buffer.Slice((int)(y * ext.Stride) + (x * 4), 4).ToArray());
            }
        }
    }

    private static readonly byte[] s_red = [0, 0, 255, 255], s_blue = [255, 0, 0, 255];

    [Fact]
    public void ImageExtents()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 8, 8, 0));
        byte[] pixels = new byte[16];
        for (int i = 0; i < 4; i++)
        {
            (i % 2 != 0 ? s_blue : s_red).CopyTo(pixels, i * 4);
        }
        paint.Image(pixels, 2, 2, PaintImageFormat.Bgra, 0, new GlyphExtents(0, 8, 8, -8));
        RasterImage img = paint.Render()!;
        RasterExtents ext = img.Extents;
        Assert.Equal(8u, ext.Width);
        Assert.Equal(8u, ext.Height);
        for (int y = 0; y < ext.Height; y++)
        {
            ReadOnlySpan<byte> row = img.Buffer.Slice((int)(y * ext.Stride), (int)(ext.Width * 4));
            for (int x = 0; x < ext.Width; x++)
            {
                Assert.Equal(255, row[(x * 4) + 3]);
            }
            Assert.Equal(s_red, row[..4].ToArray());
            Assert.Equal(s_red, row[4..8].ToArray());
            Assert.True(row[(3 * 4) + 2] > row[(4 * 4) + 2]);
            Assert.True(row[3 * 4] < row[4 * 4]);
            Assert.Equal(s_blue, row[24..28].ToArray());
            Assert.Equal(s_blue, row[28..32].ToArray());
        }
    }

    [Fact]
    public void ImageBgraRows()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 8, 8, 0));
        byte[] pixels = new byte[16];
        for (int i = 0; i < 4; i++)
        {
            (i < 2 ? s_red : s_blue).CopyTo(pixels, i * 4);
        }
        paint.Image(pixels, 2, 2, PaintImageFormat.Bgra, 0, new GlyphExtents(0, 8, 8, -8));
        RasterImage img = paint.Render()!;
        RasterExtents ext = img.Extents;
        Assert.Equal(8u, ext.Height);
        for (int x = 0; x < ext.Width; x++)
        {
            Assert.Equal(s_red, img.Buffer.Slice((int)(7 * ext.Stride) + (x * 4), 4).ToArray());
            Assert.Equal(s_red, img.Buffer.Slice((int)(6 * ext.Stride) + (x * 4), 4).ToArray());
            Assert.Equal(s_blue, img.Buffer.Slice((int)(1 * ext.Stride) + (x * 4), 4).ToArray());
            Assert.Equal(s_blue, img.Buffer.Slice(x * 4, 4).ToArray());
        }
    }

    [Fact]
    public void ImageShrunk()
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, 2, 2, 0));
        byte[] pixels = new byte[16 * 16 * 4];
        for (int i = 0; i < 16 * 16; i++)
        {
            (i % 4 != 0 ? s_blue : s_red).CopyTo(pixels, i * 4);
        }
        paint.Image(pixels, 16, 16, PaintImageFormat.Bgra, 0, new GlyphExtents(0, 2, 2, -2));
        RasterImage img = paint.Render()!;
        RasterExtents ext = img.Extents;
        Assert.Equal(2u, ext.Width);
        Assert.Equal(2u, ext.Height);
        for (int y = 0; y < ext.Height; y++)
        {
            for (int x = 0; x < ext.Width; x++)
            {
                ReadOnlySpan<byte> p = img.Buffer.Slice((int)(y * ext.Stride) + (x * 4), 4);
                Assert.InRange(p[0], 189, 193);
                Assert.Equal(0, p[1]);
                Assert.InRange(p[2], 62, 66);
                Assert.Equal(255, p[3]);
            }
        }
    }

    private static void PaintImagesSideBySide(uint texels, int size, float shift)
    {
        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(new RasterExtents(0, 0, (2 * (uint)size) + 2, (2 * (uint)size) + 2, 0));
        byte[] color = [16, 32, 48, 128], clear = [0, 0, 0, 0];
        byte[] pixels = new byte[texels * texels * 4];
        for (int i = 0; i < texels * texels; i++)
        {
            color.CopyTo(pixels, i * 4);
        }
        paint.PushTransform(1, 0, 0, 1, shift, -shift);
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                paint.Image(pixels, texels, texels, PaintImageFormat.Bgra, 0, new GlyphExtents(x * size, (y + 1) * size, size, -size));
            }
        }
        paint.PopTransform();
        RasterImage img = paint.Render()!;
        RasterExtents ext = img.Extents;
        for (int y = 0; y < ext.Height; y++)
        {
            for (int x = 0; x < ext.Width; x++)
            {
                byte[] expected = x < 2 * size && y < 2 * size ? color : clear;
                Assert.Equal(expected, img.Buffer.Slice((int)(y * ext.Stride) + (x * 4), 4).ToArray());
            }
        }
    }

    [Fact]
    public void ImageEdges()
    {
        PaintImagesSideBySide(1, 1, .5f);
        PaintImagesSideBySide(11, 47, .5f);
        PaintImagesSideBySide(4, 1, .25f);
        PaintImagesSideBySide(7, 1, .125f);
    }

    private static readonly byte[] s_png1x1 =
    [
        0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00, 0x00, 0x00, 0x0d,
        0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1f, 0x15, 0xc4, 0x89, 0x00, 0x00, 0x00,
        0x0d, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9c, 0x63, 0x48, 0x70, 0x50, 0x68,
        0x00, 0x00, 0x03, 0x05, 0x01, 0x41, 0x9e, 0xec, 0x86, 0x30, 0x00, 0x00,
        0x00, 0x00, 0x49, 0x45, 0x4e, 0x44, 0xae, 0x42, 0x60, 0x82,
    ];

    [Fact]
    public void ImagePngByteOrder()
    {
        var img = RasterImage.CreateOrFail()!;
        Assert.True(img.TryDeserializeFromPng(s_png1x1));
        Assert.Equal(new byte[] { 16, 32, 48, 128 }, img.Buffer[..4].ToArray());
        byte[] png = img.SerializeToPngOrFail()!;
        Assert.True(img.TryDeserializeFromPng(png));
        Assert.Equal(new byte[] { 16, 32, 48, 128 }, img.Buffer[..4].ToArray());
    }

    private static int PaintPngImage(uint width)
    {
        var paint = RasterPaint.CreateOrFail()!;
        var ext = new RasterExtents(0, 0, width, 4, 0);
        paint.SetExtents(ext);
        paint.Color(false, Color.FromBgra(0, 0, 0, 255));
        RasterImage img = paint.Render()!;
        byte[] png = img.SerializeToPngOrFail()!;
        ext.Width = ext.Height = 1;
        paint.SetExtents(ext);
        paint.Image(png, width, 4, PaintImageFormat.Png, 0, new GlyphExtents(-2, 2, 4, -4));
        img = paint.Render()!;
        return img.Buffer[3];
    }

    [Fact]
    public void ImagePngSize()
    {
        Assert.Equal(255, PaintPngImage(4096));
        Assert.Equal(0, PaintPngImage(4097));
    }

    [Fact]
    public void BudgetSweep()
    {
        var extents = new RasterExtents(0, 0, 1, 1, 0);
        var rdr = RasterDraw.CreateOrFail()!;
        for (int i = 0; i < 10000; i++)
        {
            DrawRect(rdr, 0, 0, 1, 4096);
        }
        Assert.Null(rdr.Render());
        rdr.SetExtents(extents);
        for (int i = 0; i < 10000; i++)
        {
            DrawRect(rdr, 0, 0, 1, 4096);
        }
        RasterImage img = rdr.Render()!;
        Assert.Equal(255, PixelAt(img, 0, 0));

        var paint = RasterPaint.CreateOrFail()!;
        paint.SetExtents(extents);
        IGlyphOutlineSink drawData = paint.PushClipPathStart()!;
        for (int i = 0; i < 10000; i++)
        {
            DrawRect(drawData, 0, 0, 1, 4096);
        }
        paint.PushClipPathEnd();
        paint.Color(false, Color.FromBgra(0, 0, 0, 255));
        paint.PopClip();
        img = paint.Render()!;
        Assert.Equal(255, img.Buffer[3]);
    }

    private static RasterImage? PaintWithBudget(Font font, uint glyph, long budget)
    {
        var paint = RasterPaint.CreateOrFail()!;
        Assert.True(paint.SetBudget(budget));
        paint.PaintGlyph(font, glyph);
        return paint.Render();
    }

    [Fact]
    public void PaintClippedLayers()
    {
        Font font = OpenFont("BitcountInk.H.ttf");
        font.SetScale(1024, 1024);
        Assert.True(font.TryGetNominalGlyph('H', out uint glyph));
        foreach (float v in new[] { 0f, 100f })
        {
            font.SetVariations([new Variation(Tag.Create('E', 'L', 'X', 'P'), v)]);
            RasterImage img = PaintWithBudget(font, glyph, RasterBudget.Default)!;
            RasterImage full = PaintWithBudget(font, glyph, RasterBudget.Unlimited)!;
            Assert.True(img.Extents.Width > 400);
            Assert.True(img.Extents.Height > 400);
            Assert.Equal(full.Extents.Stride * full.Extents.Height, img.Extents.Stride * img.Extents.Height);
            Assert.True(img.Buffer.SequenceEqual(full.Buffer));
        }
    }

    private static (int Blue, int Red) CountBlueRed(Font font, uint unicode)
    {
        Assert.True(font.TryGetNominalGlyph(unicode, out uint glyph));
        RasterImage? img = PaintWithBudget(font, glyph, RasterBudget.Default);
        int blue = 0, red = 0;
        if (img is null)
        {
            return (0, 0);
        }
        RasterExtents ext = img.Extents;
        for (int y = 0; y < ext.Height; y++)
        {
            for (int x = 0; x < ext.Width; x++)
            {
                uint px = BitConverter.ToUInt32(img.Buffer.Slice((int)(y * ext.Stride) + (x * 4), 4));
                if (px == 0xFF0000FFu)
                {
                    blue++;
                }
                if (px == 0xFFFF0000u)
                {
                    red++;
                }
            }
        }
        return (blue, red);
    }

    [Fact]
    public void PaintSweepCoincident()
    {
        Font font = OpenFont("test_glyphs-glyf_colr_1.ttf");
        foreach (uint u in new uint[] { 0xF1300, 0xF1306, 0xF130C, 0xF1312 })
        {
            (int blue, int red) = CountBlueRed(font, u);
            Assert.True(Math.Min(blue, red) > 10000);
            Assert.True(Math.Max(blue, red) > 2 * Math.Min(blue, red));
        }
        foreach (uint u in new uint[] { 0xF1301, 0xF1302, 0xF130D, 0xF130E })
        {
            Assert.Equal((0, 0), CountBlueRed(font, u));
        }
    }
}
