using HarfBuzz.Gpu;

namespace HarfBuzz.Tests.Gpu;

/// <summary>Encoding a glyph with a reused encoder and recycled blobs allocates nothing in steady state.</summary>
public sealed class GpuAllocationTests
{
#if DEBUG
    private static readonly bool s_isDebug = true;
#else
    private static readonly bool s_isDebug = false;
#endif

    [Fact]
    public void SteadyStateEncodesDoNotAllocate()
    {
        Assert.SkipWhen(s_isDebug, "Debug JIT allocates for ReadOnlySpan<T> static data");
        Font roboto = GpuDrawTests.Roboto();
        var colr = new Font(Face.FromFile(GpuDrawTests.ApiFont("test_glyphs-glyf_colr_1.ttf")));
        uint[] glyphs = [GpuDrawTests.Glyph(roboto, 'a'), GpuDrawTests.Glyph(roboto, 'b'), GpuDrawTests.Glyph(roboto, 'c')];
        var draw = new GpuDraw();
        var paint = new GpuPaint();
        long total = 0;
        void EncodeAll()
        {
            foreach (uint g in glyphs)
            {
                draw.DrawGlyph(roboto, g);
                GpuBlob? b = draw.Encode(out GlyphExtents e);
                total += b!.Length + e.Width;
                draw.RecycleBlob(b);

                paint.PaintGlyph(roboto, g);
                b = paint.Encode();
                total += b!.Length;
                paint.RecycleBlob(b);
            }
            // COLRv1 glyphs: solid layers, gradients, transforms, composites.
            for (uint g = 10; g < 40; g++)
            {
                paint.PaintGlyph(colr, g);
                GpuBlob? b = paint.Encode();
                total += b?.Length ?? 0;
                paint.RecycleBlob(b);
            }
        }
        for (int i = 0; i < 4; i++)
        {
            EncodeAll();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            EncodeAll();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(total > 0);
    }
}
