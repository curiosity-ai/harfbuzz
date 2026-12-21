using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>
/// Port of HarfBuzz's <c>test/vector/test-vector-reset.c</c>. <c>render</c> returns a new array here,
/// so <c>recycle_blob</c> has no counterpart; its tests check that later renders leave earlier
/// documents alone and repeat themselves.
/// </summary>
public sealed class VectorResetTests
{
    private static readonly VectorExtents Extents10 = new(0, 0, 10, 10);

    public static TheoryData<VectorFormat> Formats => new() { VectorFormat.Svg, VectorFormat.Pdf };

    [Theory]
    [MemberData(nameof(Formats))]
    public void DrawReset(VectorFormat format)
    {
        VectorDraw fresh = VectorDraw.CreateOrFail(format)!, draw = VectorDraw.CreateOrFail(format)!;
        Color foreground = Color.FromBgra(0, 0, 255, 128), background = Color.FromBgra(0, 255, 0, 255);
        draw.Foreground = foreground;
        draw.Background = background;
        draw.Clear();
        Assert.Equal(foreground, draw.Foreground);
        Assert.Equal(background, draw.Background);
        draw.Reset();
        Assert.Equal(format, draw.Format);
        Assert.Equal(fresh.Foreground, draw.Foreground);
        Assert.Equal(fresh.Background, draw.Background);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void PaintReset(VectorFormat format)
    {
        VectorPaint fresh = VectorPaint.CreateOrFail(format)!, paint = VectorPaint.CreateOrFail(format)!;
        Color foreground = Color.FromBgra(0, 0, 255, 128), background = Color.FromBgra(0, 255, 0, 255), custom = Color.FromBgra(255, 0, 0, 255);
        paint.Foreground = foreground;
        paint.Background = background;
        paint.Palette = 2;
        paint.SetSvgPrefix("old-"u8);
        paint.SetCustomPaletteColor(7, custom);
        paint.Clear();
        Assert.Equal(foreground, paint.Foreground);
        Assert.Equal(background, paint.Background);
        Assert.Equal(2, paint.Palette);
        Assert.Equal("old-", paint.SvgPrefix);
        Assert.True(paint.CustomPaletteColor(7, out Color color));
        Assert.Equal(custom, color);

        paint.Reset();
        Assert.Equal(format, paint.Format);
        Assert.Equal(fresh.Foreground, paint.Foreground);
        Assert.Equal(fresh.Background, paint.Background);
        Assert.Equal(fresh.Palette, paint.Palette);
        Assert.Equal(fresh.SvgPrefix, paint.SvgPrefix);
        Assert.False(paint.CustomPaletteColor(7, out _));
    }

    private static void DrawTriangle(VectorDraw draw)
    {
        draw.SetExtents(Extents10);
        draw.MoveTo(0, 0);
        draw.LineTo(10, 0);
        draw.LineTo(0, 10);
        draw.Close();
        draw.NewPath();
    }

    private static void PaintRectangle(VectorPaint paint, Color color)
    {
        paint.PushClipRectangle(0, 0, 10, 10);
        paint.Color(false, color);
        paint.PopClip();
    }

    private static void AssertDocEqual(byte[]? output, byte[]? expected)
    {
        Assert.NotNull(output);
        Assert.NotNull(expected);
        Assert.NotEmpty(output);
        Assert.Equal(expected, output);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void DrawRenderFailure(VectorFormat format)
    {
        VectorDraw fresh = VectorDraw.CreateOrFail(format)!, draw = VectorDraw.CreateOrFail(format)!;
        Color foreground = Color.FromBgra(0, 0, 255, 128);
        fresh.Foreground = foreground;
        draw.Foreground = foreground;
        DrawTriangle(draw);
        draw.SetExtents(null);
        Assert.Null(draw.Render());
        Assert.Equal(foreground, draw.Foreground);
        DrawTriangle(draw);
        DrawTriangle(fresh);
        AssertDocEqual(draw.Render(), fresh.Render());
        Assert.False(draw.TryGetExtents(out _));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void PaintRenderFailure(VectorFormat format)
    {
        VectorPaint fresh = VectorPaint.CreateOrFail(format)!, paint = VectorPaint.CreateOrFail(format)!;
        fresh.SetSvgPrefix("kept-"u8);
        paint.SetSvgPrefix("kept-"u8);
        paint.SetExtents(Extents10);
        Assert.NotNull(paint.Render());
        Assert.False(paint.TryGetExtents(out _));

        PaintRectangle(paint, Color.FromBgra(255, 0, 0, 128));
        Assert.Null(paint.Render());
        Assert.Equal("kept-", paint.SvgPrefix);

        paint.SetExtents(Extents10);
        fresh.SetExtents(Extents10);
        PaintRectangle(paint, Color.FromBgra(0, 0, 255, 128));
        PaintRectangle(fresh, Color.FromBgra(0, 0, 255, 128));
        AssertDocEqual(paint.Render(), fresh.Render());
        Assert.False(paint.TryGetExtents(out _));
    }

    [Fact]
    public void PdfClear()
    {
        VectorDraw fresh = VectorDraw.CreateOrFail(VectorFormat.Pdf)!, draw = VectorDraw.CreateOrFail(VectorFormat.Pdf)!;
        Color foreground = Color.FromBgra(0, 0, 0, 128);
        fresh.Foreground = foreground;
        draw.Foreground = foreground;
        DrawTriangle(fresh);
        byte[]? expected = fresh.Render();
        Assert.NotNull(expected);
        Assert.NotEmpty(expected);

        DrawTriangle(draw);
        draw.Clear();
        for (int i = 0; i < 3; i++)
        {
            DrawTriangle(draw);
            AssertDocEqual(draw.Render(), expected);
        }

        DrawTriangle(draw);
        draw.Reset();
        draw.Foreground = foreground;
        DrawTriangle(draw);
        AssertDocEqual(draw.Render(), expected);
    }

    [Fact]
    public void RepeatedRendersAcrossContexts()
    {
        VectorDraw[] draw = [VectorDraw.CreateOrFail(VectorFormat.Svg)!, VectorDraw.CreateOrFail(VectorFormat.Pdf)!];
        VectorPaint[] paint = [VectorPaint.CreateOrFail(VectorFormat.Svg)!, VectorPaint.CreateOrFail(VectorFormat.Pdf)!];
        var first = new byte[2][][];
        for (int round = 0; round < 2; round++)
        {
            for (int i = 0; i < 2; i++)
            {
                DrawTriangle(draw[i]);
                byte[]? d = draw[i].Render();
                Assert.NotNull(d);
                Assert.NotEmpty(d);
                paint[i].SetExtents(Extents10);
                PaintRectangle(paint[i], Color.FromBgra(0, 0, 255, 255));
                byte[]? p = paint[i].Render();
                Assert.NotNull(p);
                Assert.NotEmpty(p);
                if (round == 0)
                {
                    first[i] = [d, p];
                }
                else
                {
                    Assert.Equal(first[i][0], d);
                    Assert.Equal(first[i][1], p);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void EarlierDocumentsAreKept(VectorFormat format)
    {
        VectorDraw draw = VectorDraw.CreateOrFail(format)!;
        VectorPaint paint = VectorPaint.CreateOrFail(format)!;
        foreach (bool usePaint in new[] { false, true })
        {
            DrawTriangle(draw);
            byte[] kept = draw.Render()!;
            byte[] copy = (byte[])kept.Clone();
            byte[]? next;
            if (usePaint)
            {
                paint.SetExtents(Extents10);
                for (byte i = 0; i < 8; i++)
                {
                    PaintRectangle(paint, Color.FromBgra(i, 0, 255, 128));
                }
                next = paint.Render();
            }
            else
            {
                for (int i = 0; i < 8; i++)
                {
                    DrawTriangle(draw);
                }
                next = draw.Render();
            }
            Assert.NotNull(next);
            Assert.True(next.Length > kept.Length);
            Assert.Equal(copy, kept);
        }
    }
}
