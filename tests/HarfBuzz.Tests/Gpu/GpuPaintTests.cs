using HarfBuzz.Gpu;
using static HarfBuzz.Tests.Gpu.GpuDrawTests;

namespace HarfBuzz.Tests.Gpu;

/// <summary>Port of the paint-encoder tests of <c>test/api/test-gpu.cc</c>.</summary>
public sealed class GpuPaintTests
{
    private static readonly Color Black = Color.FromBgra(0, 0, 0, 255);
    private static readonly Color Blue = Color.FromBgra(255, 0, 0, 255);
    private static readonly Color Red = Color.FromBgra(0, 0, 255, 255);

    // repro_color_stops / repro_color_extend: two stops, red to blue, padded.
    private static readonly ColorStop[] s_stops = [new(0f, false, Red), new(1f, false, Blue)];

    private static ColorLine Line => new(s_stops, PaintExtend.Pad);

    [Fact]
    public void CreateDestroy() => Assert.NotNull(new GpuPaint());

    [Fact]
    public void ShaderSources()
    {
        foreach (GpuShaderLanguage lang in new[] { GpuShaderLanguage.Glsl, GpuShaderLanguage.Msl, GpuShaderLanguage.Hlsl, GpuShaderLanguage.Wgsl })
        {
            Assert.NotNull(GpuShaders.GetPaintSource(GpuShaderStage.Fragment, lang));
            Assert.Equal("", GpuShaders.GetPaintSource(GpuShaderStage.Vertex, lang));
        }
    }

    [Fact]
    public void EmptyEncode()
    {
        GpuBlob? blob = new GpuPaint().Encode();
        Assert.NotNull(blob);
        Assert.Equal(0, blob.Length);
    }

    [Fact]
    public void EncodeMonochrome()
    {
        Font font = Roboto();
        var p = new GpuPaint();
        p.PaintGlyph(font, Glyph(font, 'a'));
        GpuBlob? blob = p.Encode(out GlyphExtents ext);
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
        Assert.Equal(0, blob.Length % 8);
        Assert.True(ext.Width > 0);
        Assert.True(ext.Height < 0);
        Assert.False(p.TryPaintGlyph(font, Glyph(font, 'a')));
    }

    [Fact]
    public void EncodeColor()
    {
        var face = Face.FromFile(ApiFont("test_glyphs-glyf_colr_1.ttf"));
        var font = new Font(face);
        var p = new GpuPaint();
        int painted = 0;
        for (uint i = 0; i < face.GlyphCount; i++)
        {
            if (!p.TryPaintGlyph(font, i))
            {
                p.Clear();
                continue;
            }
            painted++;
            GpuBlob? blob = p.Encode();
            Assert.NotNull(blob);
            Assert.Equal(0, blob.Length % 8);
        }
        Assert.True(painted > 100);
    }

    [Fact]
    public void AutoClearOnEncode()
    {
        Font font = Roboto();
        var p = new GpuPaint { Palette = 3 };
        Assert.Equal(3u, p.Palette);
        p.PaintGlyph(font, Glyph(font, 'a'));
        Assert.NotNull(p.Encode());
        GpuBlob? empty = p.Encode();
        Assert.NotNull(empty);
        Assert.Equal(0, empty.Length);
        Assert.Equal(3u, p.Palette);
        p.PaintGlyph(font, Glyph(font, 'b'));
        Assert.NotNull(p.Encode());
    }

    [Fact]
    public void Reset()
    {
        var p = new GpuPaint { Palette = 5 };
        p.Reset();
        Assert.Equal(0u, p.Palette);
    }

    [Fact]
    public void RecycleBlob()
    {
        Font font = Roboto();
        uint gid = Glyph(font, 'a');
        var p = new GpuPaint();
        p.PaintGlyph(font, gid);
        GpuBlob? blob = p.Encode();
        Assert.NotNull(blob);
        byte[] first = blob.ToArray();
        p.RecycleBlob(blob);
        p.PaintGlyph(font, gid);
        GpuBlob? blob2 = p.Encode();
        Assert.NotNull(blob2);
        Assert.Same(blob, blob2);
        Assert.Equal(first, blob2.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void GroupDepthReset(int mode)
    {
        // Groups left open by an abandoned paint must not count against the next encode's limit.
        Font font = Roboto();
        uint gid = Glyph(font, 'a');
        var p = new GpuPaint();
        for (int i = 0; i < 3; i++)
        {
            p.PushGroup();
        }
        p.PaintGlyph(font, gid);
        switch (mode)
        {
            case 0:
                p.Reset();
                break;
            case 1:
                p.Clear();
                break;
            default:
                p.Encode();
                break;
        }
        for (int i = 0; i < 2; i++)
        {
            p.PushGroup();
        }
        p.PaintGlyph(font, gid);
        for (int i = 0; i < 2; i++)
        {
            p.PopGroup(CompositeMode.SrcOver);
        }
        GpuBlob? blob = p.Encode();
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);
    }

    [Fact]
    public void ClipPathDepthOverflow()
    {
        var p = new GpuPaint();
        p.SetScale(1000, 1000);
        Font font = Roboto();
        IGlyphOutlineSink? df = p.PushClipPathStart();
        Assert.NotNull(df);
        var st = new HbDrawState(df);
        st.MoveTo(0, 0);
        st.LineTo(100, 0);
        st.LineTo(100, 100);
        st.ClosePath();
        // More clips than the stack holds before the path is closed.
        for (uint i = 0; i < 4; i++)
        {
            p.PushClipGlyph(i, font);
        }
        p.PushClipPathEnd();
        Assert.Null(p.Encode());
    }

    [Fact]
    public void ClipRectangleOnly()
    {
        // A layer whose only clip is a rectangle takes its shape from it.
        var p = new GpuPaint();
        p.SetScale(1000, 1000);
        p.PushClipRectangle(100, 200, 600, 800);
        p.Color(false, Blue);
        p.PopClip();
        // Outside every clip: still dropped.
        p.Color(false, Red);
        GpuBlob? blob = p.Encode(out GlyphExtents extents);
        Assert.NotNull(blob);
        Assert.True(blob.TexelCount > 1);
        Assert.Equal(1, blob.Texels[1].R);
        Assert.Equal(100, extents.XBearing);
        Assert.Equal(600, extents.XBearing + extents.Width);
        Assert.Equal(200, Math.Min(extents.YBearing, extents.YBearing + extents.Height));
        Assert.Equal(800, Math.Max(extents.YBearing, extents.YBearing + extents.Height));
    }

    [Fact]
    public void ClipRectanglePopBalance()
    {
        // A rectangle clip's pop must not pop the glyph clip below it.
        Font font = Roboto();
        var p = new GpuPaint();
        p.SetScale(1000, 1000);
        p.PushClipGlyph(Glyph(font, 'a'), font);
        p.PushClipRectangle(0, 0, 100, 100);
        p.PopClip();
        p.Color(false, Blue);   // still inside the glyph clip: emitted
        p.PopClip();
        p.Color(false, Red);    // outside every clip: dropped
        GpuBlob? blob = p.Encode();
        Assert.NotNull(blob);
        // Header texel 1: num_ops, ops offset, and the font scale where a draw blob has it.
        Assert.Equal(new GpuTexel(1, 2, 1000, 1000), blob.Texels[1]);
    }

    [Fact]
    public void LayersUnderSharedClip()
    {
        // The encoder bounds the product of layers and clip size, not just each factor.
        Font font = Roboto();
        uint gid = Glyph(font, 'a');
        var p = new GpuPaint();
        for (int i = 0; i < 3; i++)
        {
            p.PushClipGlyph(gid, font);
        }
        for (int i = 0; i < 100; i++)
        {
            p.Color(false, Black);
        }
        for (int i = 0; i < 3; i++)
        {
            p.PopClip();
        }
        GpuBlob? blob = p.Encode();
        Assert.NotNull(blob);
        Assert.True(blob.Length > 0);

        for (int i = 0; i < 3; i++)
        {
            p.PushClipGlyph(gid, font);
        }
        for (int i = 0; i < 0x7fff; i++)
        {
            p.Color(false, Black);
        }
        for (int i = 0; i < 3; i++)
        {
            p.PopClip();
        }
        Assert.Null(p.Encode());
    }

    [Fact]
    public void GradientOverflowTransform()
    {
        // Composed scales overflow the transform to inf; inverting it must not cast NaN to int16.
        var p = new GpuPaint();
        p.SetScale(1000, 1000);
        IGlyphOutlineSink? df = p.PushClipPathStart();
        Assert.NotNull(df);
        var st = new HbDrawState(df);
        st.MoveTo(0, 0);
        st.LineTo(100, 0);
        st.LineTo(100, 100);
        st.ClosePath();
        p.PushClipPathEnd();
        for (int i = 0; i < 4; i++)
        {
            p.PushTransform(1e19f, 0, 0, 1e19f, 0, 0);
        }
        p.LinearGradient(Line, 0, 0, 1, 0, 0, 1);
        GpuBlob? blob = p.Encode();
        Assert.NotNull(blob);
        // The overflowed inverse is zero (its NaN entries clamp to 0).
        ReadOnlySpan<GpuTexel> t = blob.Texels;
        int grad = (ushort)t[2 + 2].G;
        Assert.Equal(new GpuTexel(0, 0, 0, 0), t[grad + 1]);
    }

    [Fact]
    public void EmptyClip()
    {
        // A clip glyph without ink encodes to the empty blob: no layer may be emitted under it.
        var face = Face.FromFile(ApiFont("OpenSans-Regular.ttf"));
        var font = new Font(face);
        uint space = Glyph(font, ' '), a = Glyph(font, 'a');
        var p = new GpuPaint();

        // No ink at all: the empty blob and zero extents.
        p.PaintGlyph(font, space);
        GpuBlob? blob = p.Encode(out GlyphExtents ext);
        Assert.NotNull(blob);
        Assert.Equal(0, blob.Length);
        Assert.Equal(default, ext);

        // Same when only group ops are left after the layers are skipped.
        p.PushGroup();
        p.PushClipGlyph(space, font);
        p.Color(false, Blue);
        p.PopClip();
        p.PopGroup(CompositeMode.SrcOver);
        blob = p.Encode(out ext);
        Assert.NotNull(blob);
        Assert.Equal(0, blob.Length);
        Assert.Equal(0, ext.Width);
        Assert.Equal(0, ext.Height);

        // Next to a layer with ink, only that layer is encoded.
        p.PushClipGlyph(space, font);
        p.Color(false, Blue);
        p.LinearGradient(Line, 0, 0, 1, 0, 0, 1);
        p.RadialGradient(Line, 0, 0, 1, 0, 0, 2);
        p.SweepGradient(Line, 0, 0, 0, 1);
        p.PopClip();

        // A path clip with nothing drawn into it is empty too.
        Assert.NotNull(p.PushClipPathStart());
        p.PushClipPathEnd();
        p.Color(false, Blue);
        p.LinearGradient(Line, 0, 0, 1, 0, 0, 1);
        p.PopClip();

        // Popping an empty clip leaves the slot usable for ink.
        p.PushClipGlyph(a, font);
        p.Color(false, Red);
        p.PopClip();

        Assert.True(font.TryGetGlyphExtents(a, out GlyphExtents aExt));
        blob = p.Encode(out ext);
        Assert.NotNull(blob);
        ReadOnlySpan<GpuTexel> t = blob.Texels;
        Assert.True(t.Length > 5);
        Assert.Equal(1, t[1].R);  // num_ops
        Assert.Equal(2, t[1].G);  // ops offset
        Assert.Equal(0, t[2].R);  // LAYER_SOLID
        int clipOffset = (ushort)t[2].A;
        Assert.Equal(5, clipOffset);
        Assert.True(clipOffset + 2 < t.Length);
        Assert.True(t[clipOffset + 1].R > 0);
        Assert.True(t[clipOffset + 1].G > 0);
        AssertBandMembership(t[clipOffset..]);
        Assert.Equal(aExt, ext);
    }

    [Fact]
    public void CustomPaletteColorIsBaked()
    {
        var p = new GpuPaint();
        p.SetCustomPaletteColor(7, Red);
        Assert.True(p.CustomPaletteColor(7, out Color c));
        Assert.Equal(Red, c);
        Assert.False(p.CustomPaletteColor(6, out _));
        p.ClearCustomPaletteColors();
        Assert.False(p.CustomPaletteColor(7, out _));
    }

    [Fact]
    public void ImageIsUnsupported()
    {
        var p = new GpuPaint();
        p.PushClipRectangle(0, 0, 10, 10);
        p.Color(false, Red);
        Assert.False(p.Image([], 1, 1, PaintImageFormat.Png, 0, null));
        p.PopClip();
        Assert.Null(p.Encode());
    }
}
