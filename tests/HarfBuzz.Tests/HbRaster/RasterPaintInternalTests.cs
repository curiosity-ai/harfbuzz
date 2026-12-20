using HarfBuzz.Raster;

namespace HarfBuzz.Tests.HbRaster;

/// <summary>Port of HarfBuzz's <c>src/test-raster-paint.cc</c>: storage limits, surface and clip caches, pixel budget charges.</summary>
public sealed class RasterPaintInternalTests
{
    private static readonly Color White = Color.FromBgra(255, 255, 255, 255);

    private static void PushBoxClip(RasterPaint paint, float x0, float y0, float x1, float y1)
    {
        IGlyphOutlineSink draw = paint.PushClipPathStart()!;
        draw.MoveTo(x0, y0);
        draw.LineTo(x1, y0);
        draw.LineTo(x1, y1);
        draw.LineTo(x0, y1);
        draw.Close();
        paint.PushClipPathEnd();
    }

    [Fact]
    public void StorageLimit()
    {
        var paint = RasterPaint.CreateOrFail()!;
        var ext = new RasterExtents(0, 0, 16, 16, 0);
        paint.StorageLimit = ext.Width * ext.Height * (4 + 4 + 1);
        paint.SetExtents(ext);
        paint.PushGroup();
        PushBoxClip(paint, 1, 1, 12, 12);
        paint.PopClip();
        paint.PopGroup(CompositeMode.SrcOver);
        Assert.NotEmpty(paint.SurfaceCache);
        Assert.NotEmpty(paint.ClipCache);
        ulong cachedBytes = paint.StorageBytes;
        for (int i = 0; i < 3; i++)
        {
            RasterImage image = paint.Render()!;
            Assert.Equal(cachedBytes - (ulong)image.Capacity, paint.StorageBytes);
            paint.RecycleImage(image);
            Assert.Equal(cachedBytes, paint.StorageBytes);
            paint.SetExtents(ext);
            paint.PushGroup();
            paint.PopGroup(CompositeMode.SrcOver);
        }
        paint.Color(false, Color.FromBgra(0, 0, 255, 255));
        paint.PushGroup();
        PushBoxClip(paint, 1, 1, 12, 12);
        Assert.False(paint.ClipStack[^1].IsEmpty);
        PushBoxClip(paint, 2, 2, 10, 10);
        Assert.True(paint.ClipStack[^1].IsEmpty);
        paint.PopClip();
        paint.PopClip();

        paint.PushGroup();
        Assert.Empty(paint.ClipCache);
        Assert.Equal(2, paint.SurfaceStack.Count);
        paint.Color(false, Color.FromBgra(255, 0, 0, 255));
        paint.PopGroup(CompositeMode.Src);
        paint.PopGroup(CompositeMode.Src);

        RasterImage img = paint.Render()!;
        ReadOnlySpan<byte> pixels = img.Buffer;
        for (int i = 0; i < ext.Width * ext.Height; i++)
        {
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels.Slice(i * 4, 4).ToArray());
        }

        var large = new RasterExtents(0, 0, 32, 32, 0);
        paint.SetExtents(large);
        paint.Color(false, Color.FromBgra(255, 0, 0, 255));
        img = paint.Render()!;
        Assert.Equal(255, img.Buffer[0]);
        paint.RecycleImage(img);
        Assert.Empty(paint.SurfaceCache);
    }

    private static void AssertAlpha(RasterImage image, uint width, uint height, Func<uint, uint, bool> painted, bool exact255 = true)
    {
        RasterExtents e = image.Extents;
        for (uint y = 0; y < height; y++)
        {
            for (uint x = 0; x < width; x++)
            {
                byte a = image.Buffer[(int)((y * e.Stride) + (x * 4) + 3)];
                if (exact255)
                {
                    Assert.Equal(painted(x, y) ? 255 : 0, a);
                }
                else
                {
                    Assert.Equal(painted(x, y), a != 0);
                }
            }
        }
    }

    [Fact]
    public void Main()
    {
        var paint = RasterPaint.CreateOrFail()!;
        var root = new RasterExtents(0, 0, 64, 64, 0);
        var smallExtents = new RasterExtents(0, 0, 4, 4, 0);
        var large = new RasterExtents(0, 0, 8192, 8192, 0);

        paint.SetExtents(root);
        paint.PushTransform(1, 0, 0, 1, 0, 0);
        paint.PopTransform();
        Assert.Single(paint.SurfaceStack);
        long initialBudget = paint.PixelRemaining;

        paint.SetExtents(smallExtents);
        long before;
        for (int i = 0; i < 2; i++)
        {
            before = paint.PixelRemaining;
            paint.PushGroup();
            Assert.Equal(2, paint.SurfaceStack.Count);
            Assert.Equal(root.Width, paint.SurfaceStack[1].Extents.Width);
            Assert.Equal(root.Height, paint.SurfaceStack[1].Extents.Height);
            Assert.Equal(before - (i != 0 ? 0 : (long)root.Width * root.Height), paint.PixelRemaining);
            paint.PopGroup(CompositeMode.SrcOver);
        }

        RasterImage rootImage = paint.SurfaceStack[0];
        uint rootStride = rootImage.Extents.Stride;
        paint.PushGroup();
        paint.PushClipRectangle(8, 8, 16, 16);
        paint.Color(false, White);
        paint.PopClip();
        before = paint.PixelRemaining;
        paint.PopGroup(CompositeMode.SrcOver);
        Assert.Equal(8 * 8, before - paint.PixelRemaining);
        for (uint y = 0; y < root.Height; y++)
        {
            for (uint x = 0; x < root.Width; x++)
            {
                Assert.Equal(x >= 8 && x < 16 && y >= 8 && y < 16 ? 255 : 0, rootImage.Buffer[(int)((y * rootStride) + (x * 4) + 3)]);
            }
        }
        before = paint.PixelRemaining;
        paint.PushGroup();
        Assert.Equal(8 * 8, before - paint.PixelRemaining);
        Assert.True(paint.SurfaceStack[1].Painted.IsEmpty);

        paint.PushClipRectangle(32, 32, 40, 48);
        paint.Color(false, White);
        paint.PopClip();
        before = paint.PixelRemaining;
        paint.PopGroup(CompositeMode.SrcIn);
        Assert.Equal((40 - 8) * (48 - 8), before - paint.PixelRemaining);
        for (uint y = 0; y < root.Height; y++)
        {
            Assert.True(rootImage.Buffer.Slice((int)(y * rootStride), (int)(root.Width * 4)).IndexOfAnyExcept((byte)0) < 0);
        }

        for (var mode = CompositeMode.Clear; mode <= CompositeMode.HslLuminosity; mode++)
        {
            paint.PushClipRectangle(4, 4, 60, 60);
            paint.Color(false, Color.FromBgra(10, 200, 90, 128));
            paint.PopClip();
            paint.PushClipRectangle(20, 10, 50, 30);
            paint.Color(false, Color.FromBgra(250, 20, 60, 77));
            paint.PopClip();
            byte[] under = new byte[64 * 64 * 4];
            for (uint y = 0; y < root.Height; y++)
            {
                rootImage.Buffer.Slice((int)(y * rootStride), (int)(root.Width * 4)).CopyTo(under.AsSpan((int)(y * root.Width * 4)));
            }
            paint.PushGroup();
            paint.PopGroup(mode);
            bool clears = mode is CompositeMode.Clear or CompositeMode.Src or CompositeMode.SrcIn or CompositeMode.DestIn
                or CompositeMode.SrcOut or CompositeMode.DestAtop;
            for (uint y = 0; y < root.Height; y++)
            {
                for (uint x = 0; x < root.Width * 4; x++)
                {
                    Assert.Equal(clears ? 0 : under[(y * root.Width * 4) + x], rootImage.Buffer[(int)((y * rootStride) + x)]);
                }
            }
            paint.PushGroup();
            paint.PopGroup(CompositeMode.Clear);
        }

        paint.SetExtents(large);
        Assert.True(paint.SetBudget(RasterBudget.Default));
        Assert.Equal(initialBudget, paint.PixelRemaining);

        paint.Clear();
        paint.SetExtents(root);
        PushBoxClip(paint, -10000, -10000, 10000, 10000);
        paint.Color(false, White);
        paint.PopClip();
        RasterImage image = paint.Render()!;
        RasterExtents extents = image.Extents;
        Assert.Equal(root.Width, extents.Width);
        Assert.Equal(root.Height, extents.Height);
        for (uint y = 0; y < root.Height; y++)
        {
            Assert.True(image.Buffer.Slice((int)(y * extents.Stride), (int)(root.Width * 4)).IndexOfAnyExcept((byte)255) < 0);
        }
        Assert.True(paint.PixelRemaining >= 0);

        var wide = new RasterExtents(0, 0, 1024, 1024, 0);
        paint.SetExtents(wide);
        paint.PushTransform(1, 0, 0, 1, 0, 0);
        before = paint.PixelRemaining;
        PushBoxClip(paint, 100, 100, 108, 108);
        Assert.True(before - paint.PixelRemaining < 16 * 8 * 8);
        before = paint.PixelRemaining;
        paint.PushClipRectangle(0, 0, 1024, 1024);
        Assert.Equal(8 * 8, before - paint.PixelRemaining);
        paint.PushTransform(.6f, .8f, -.8f, .6f, 0, 0);
        before = paint.PixelRemaining;
        paint.PushClipRectangle(-2048, -2048, 2048, 2048);
        Assert.Equal(8 * 8, before - paint.PixelRemaining);
        paint.PopTransform();
        paint.Color(false, White);
        for (int i = 0; i < 3; i++)
        {
            paint.PopClip();
        }
        paint.PopTransform();
        image = paint.Render()!;
        AssertAlpha(image, wide.Width, wide.Height, (x, y) => x >= 100 && x < 108 && y >= 100 && y < 108);

        Assert.Equal(3, paint.ClipCache.Count);
        foreach (RasterClip clip in paint.ClipCache)
        {
            Assert.True(clip.Alpha.AsSpan(0, clip.AlphaLength).IndexOfAnyExcept((byte)0) < 0);
        }
        paint.SetExtents(root);
        PushBoxClip(paint, 8, 8, 24, 24);
        Assert.Equal(2, paint.ClipCache.Count);
        Assert.True(paint.ClipStack[^1].AlphaLength > root.Width * root.Height);
        paint.Color(false, White);
        paint.PopClip();
        image = paint.Render()!;
        AssertAlpha(image, root.Width, root.Height, (x, y) => x >= 8 && x < 24 && y >= 8 && y < 24);

        paint.SetExtents(wide);
        PushBoxClip(paint, 100, 100, 108, 108);
        before = paint.PixelRemaining;
        PushBoxClip(paint, -4096, -4096, 4096, 4096);
        Assert.True(before - paint.PixelRemaining < 16 * 8 * 8);
        paint.Color(false, White);
        paint.PopClip();
        paint.PopClip();
        PushBoxClip(paint, 2000, 2000, 2008, 2008);
        before = paint.PixelRemaining;
        PushBoxClip(paint, -4096, -4096, 4096, 4096);
        Assert.True(before - paint.PixelRemaining < 8 * 8);
        paint.Color(false, White);
        paint.PopClip();
        paint.PopClip();
        image = paint.Render()!;
        AssertAlpha(image, wide.Width, wide.Height, (x, y) => x >= 100 && x < 108 && y >= 100 && y < 108);

        byte[] texels = new byte[2 * 2 * 4];
        texels.AsSpan().Fill(255);
        var texelsExtents = new GlyphExtents(0, 0, 128, 128);
        ColorStop[] line = [new(0, false, White), new(1, false, White)];
        for (uint kind = 0; kind < 5; kind++)
        {
            uint x0 = 8 + (4 * kind), y0 = 4 + (8 * kind);
            paint.SetExtents(root);
            paint.PushGroup();
            paint.PushClipRectangle(x0, y0, x0 + 16, y0 + 16);
            switch (kind)
            {
                case 0:
                    paint.Color(false, White);
                    break;
                case 1:
                    paint.LinearGradient(new ColorLine(line, PaintExtend.Pad), 0, 0, 64, 0, 0, 64);
                    break;
                case 2:
                    paint.RadialGradient(new ColorLine(line, PaintExtend.Pad), 16, 16, 0, 16, 16, 32);
                    break;
                case 3:
                    paint.SweepGradient(new ColorLine(line, PaintExtend.Pad), 16, 16, 0, 6);
                    break;
                default:
                    paint.Image(texels, 2, 2, PaintImageFormat.Bgra, 0, texelsExtents);
                    break;
            }
            paint.PopClip();
            before = paint.PixelRemaining;
            paint.PopGroup(CompositeMode.SrcOver);
            Assert.Equal(16 * 16, before - paint.PixelRemaining);
            image = paint.Render()!;
            AssertAlpha(image, root.Width, root.Height, (x, y) => x >= x0 && x < x0 + 16 && y >= y0 && y < y0 + 16, exact255: false);
            paint.RecycleImage(image);
        }

        paint.Background = White;
        paint.SetExtents(root);
        paint.PushGroup();
        paint.PopGroup(CompositeMode.SrcIn);
        paint.Background = Color.FromBgra(0, 0, 0, 0);
        image = paint.Render()!;
        Assert.True(image.Buffer.IndexOfAnyExcept((byte)0) < 0);

        paint.SetExtents(root);
        paint.PushClipRectangle(8, 8, 16, 16);
        paint.Color(false, White);
        paint.PopClip();
        image = paint.Render()!;
        image.WritableBuffer.Fill(0xFF);
        paint.RecycleImage(image);
        paint.SetExtents(root);
        image = paint.Render()!;
        Assert.True(image.Buffer.IndexOfAnyExcept((byte)0) < 0);

        paint.SetExtents(root);
        paint.PushGroup();
        paint.PushClipRectangle(8, 8, 16, 16);
        paint.Color(false, White);
        paint.PopClip();
        paint.PopGroup(CompositeMode.SrcOver);
        paint.Render();
        var padded = new RasterExtents(0, 0, 64, 64, (64 * 4) + 8);
        paint.SetExtents(padded);
        image = paint.Render()!;
        Assert.Equal(padded.Stride, image.Extents.Stride);
        Assert.True(image.Buffer.IndexOfAnyExcept((byte)0) < 0);

        byte[] gridTexels = new byte[32 * 32 * 4];
        gridTexels.AsSpan().Fill(0xFF);
        var wholeExtents = new GlyphExtents(0, 32, 32, -32);
        var shrunkExtents = new GlyphExtents(0, 8, 8, -8);
        paint.SetExtents(root);
        paint.PushClipRectangle(0, 0, 32, 32);
        before = paint.PixelRemaining;
        paint.Image(gridTexels, 32, 32, PaintImageFormat.Bgra, 0, wholeExtents);
        Assert.Equal((32 * 32) + (32 * 32), before - paint.PixelRemaining);
        paint.PopClip();
        paint.PushClipRectangle(0, 0, 8, 8);
        before = paint.PixelRemaining;
        paint.Image(gridTexels, 32, 32, PaintImageFormat.Bgra, 0, shrunkExtents);
        Assert.Equal((8 * 8) + (32 * 32) + (8 * 8 * 2 * 2), before - paint.PixelRemaining);
        paint.PopClip();
        paint.Render();

        paint.SetExtents(root);
        paint.PushClipRectangle(0, 0, 8, 8);
        paint.PixelRemaining = (8 * 8) + (32 * 32) + (8 * 2 * 2) + 8;
        paint.Image(gridTexels, 32, 32, PaintImageFormat.Bgra, 0, shrunkExtents);
        Assert.True(paint.PixelRemaining < 0);
        paint.PopClip();
        image = paint.Render()!;
        AssertAlpha(image, root.Width, root.Height, (x, y) => x < 8 && y < 2);
    }
}
