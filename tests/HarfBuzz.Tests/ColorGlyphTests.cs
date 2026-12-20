using System.Numerics;
using HarfBuzz.Raster;
using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>Color glyph paint (COLR/CPAL, CBDT, sbix) and its rasterization to premultiplied BGRA.</summary>
public class ColorGlyphTests
{
    private static string ApiFont(string name) =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name);

    private static FontFace Load(string name) => FontFace.Load(File.ReadAllBytes(ApiFont(name)));

    private static uint Named(FontFace face, string name)
    {
        Assert.True(face.HbFont.TryGetGlyphFromName(name, out uint glyph), name);
        return glyph;
    }

    private static (byte B, byte G, byte R, byte A) Pixel(byte[] bgra, RasterBounds bounds, int x, int y)
    {
        int o = (((y - bounds.Y) * bounds.Width) + (x - bounds.X)) * 4;
        return (bgra[o], bgra[o + 1], bgra[o + 2], bgra[o + 3]);
    }

    private static byte[] Render(FontFace face, uint glyph, float size, out RasterBounds bounds, uint palette = 0)
    {
        bounds = ColorGlyphRasterizer.Shared.GetRasterBounds(face, new GlyphId((ushort)glyph), size, Vector2.Zero);
        Assert.False(bounds.IsEmpty, $"glyph {glyph} has no color bounds");
        var bgra = new byte[bounds.Width * bounds.Height * 4];
        Assert.True(ColorGlyphRasterizer.Shared.Rasterize(face, new GlyphId((ushort)glyph), size, Vector2.Zero, bounds, bgra, bounds.Width * 4, palette));
        return bgra;
    }

    private sealed class Recorder : IPaintFuncs
    {
        public List<string> Calls { get; } = [];

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) => Calls.Add("transform");

        public void PopTransform() => Calls.Add("pop_transform");

        public bool ColorGlyph(uint glyph, Font font) => false;

        public void PushClipGlyph(uint glyph, Font font) => Calls.Add($"clip {glyph}");

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) => Calls.Add("clip_rect");

        public void PopClip() => Calls.Add("pop_clip");

        public void Color(bool isForeground, Color color) => Calls.Add($"color {(isForeground ? "fg" : color.ToString())}");

        public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents)
        {
            Calls.Add($"image {format} {width}x{height} {extents}");
            return true;
        }

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) => Calls.Add("linear");

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) => Calls.Add("radial");

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) => Calls.Add("sweep");

        public void PushGroup() => Calls.Add("group");

        public void PopGroup(CompositeMode mode) => Calls.Add($"pop_group {mode}");

        public bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    // hb_font_get_glyph_extents of COLR glyphs: the clip box, else the paint extents (hb-paint-extents).
    // Expected values from HarfBuzz 15.2 (scripts/hbref.cc --metrics).
    [Theory]
    [InlineData("test_glyphs-glyf_colr_1.ttf", 10u, true, 100, 950, 800, -700)]
    [InlineData("test_glyphs-glyf_colr_1.ttf", 100u, true, 131, 884, 619, -634)]
    [InlineData("test_glyphs-glyf_colr_1.ttf", 120u, true, 0, 1000, 1000, -1000)]
    [InlineData("test_glyphs-glyf_colr_1.ttf", 160u, true, 250, 750, 500, -500)]
    [InlineData("test_glyphs-glyf_colr_1.ttf", 175u, true, 200, 900, 600, -600)]
    [InlineData("COLRv0.extents.ttf", 1u, true, -4, 177, 215, -178)]
    [InlineData("COLRv0.extents.ttf", 2u, true, -9, 182, 225, -188)]
    [InlineData("COLRv0.extents.ttf", 3u, true, -605, 409, 429, -429)]
    [InlineData("COLRv0.extents.ttf", 10u, true, 197, 569, 721, -749)]
    [InlineData("COLRv0.extents.ttf", 30u, false, 0, 0, 0, 0)]
    [InlineData("colr-clip-rounding.ttf", 1u, true, 50, 500, 450, -450)]
    [InlineData("noto_handwriting-cff2_colr_1.otf", 5u, true, 0, 0, 0, 0)]
    [InlineData("noto_handwriting-cff2_colr_1.otf", 10u, true, 64, 928, 1152, -1152)]
    [InlineData("noto_handwriting-cff2_colr_1.otf", 20u, true, 187, 375, 699, -443)]
    public void ColrGlyphExtents(string font, uint glyph, bool ok, int xBearing, int yBearing, int width, int height)
    {
        var f = new Font(new Face(File.ReadAllBytes(ApiFont(font)), 0));
        Assert.Equal(ok, f.TryGetGlyphExtents(glyph, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(xBearing, yBearing, width, height), e);
    }

    [Fact]
    public void PalettesAndLayersOfACpalFont()
    {
        var face = new Face(File.ReadAllBytes(ApiFont("cpal-v1.ttf")));
        Assert.True(OtColor.HasPalettes(face));
        Assert.True(OtColor.PaletteCount(face) >= 2);
        Span<Color> colors = stackalloc Color[16];
        int total = OtColor.GetPaletteColors(face, 0, 0, colors, out int count);
        Assert.Equal(total, count);
        Assert.True(total > 0);
        Assert.True(OtColor.HasLayers(face));
    }

    [Fact]
    public void OutlineGlyphsFallBackToAForegroundFill()
    {
        var font = new Font(new Face(File.ReadAllBytes(TestFonts.PathOf("ibm-plex-sans/IBMPlexSans-Regular.ttf"))));
        var recorder = new Recorder();
        Assert.False(font.TryPaintGlyph(36, ref recorder, 0, Color.Black));
        Assert.Empty(recorder.Calls);
        font.PaintGlyph(36, ref recorder, 0, Color.Black);
        Assert.Equal(["clip 36", "color fg", "pop_clip"], recorder.Calls);
    }

    [Fact]
    public void ColrV0GlyphRastersInPaletteColors()
    {
        FontFace face = Load("chromacheck-colr.ttf");
        uint glyph = face.GetGlyphIndex('A').Value is var g && g != 0 ? g : 1u;
        var recorder = new Recorder();
        Assert.True(face.HbFont.TryPaintGlyph(glyph, ref recorder, 0, Color.Black));
        Assert.Contains(recorder.Calls, c => c.StartsWith("color #", StringComparison.Ordinal));
        byte[] bgra = Render(face, glyph, 64, out RasterBounds bounds);
        // The glyph is opaque in its middle, in a palette color, and premultiplied everywhere.
        (byte b, byte gg, byte r, byte a) = Pixel(bgra, bounds, bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        Assert.Equal(255, a);
        Span<Color> palette = stackalloc Color[64];
        OtColor.GetPaletteColors(face.HbFont.Face, 0, 0, palette, out int n);
        Assert.Contains(palette[..n].ToArray(), c => Math.Abs(c.Red - r) <= 1 && Math.Abs(c.Green - gg) <= 1 && Math.Abs(c.Blue - b) <= 1);
        for (int i = 0; i < bgra.Length; i += 4)
        {
            Assert.True(bgra[i] <= bgra[i + 3] && bgra[i + 1] <= bgra[i + 3] && bgra[i + 2] <= bgra[i + 3]);
        }
    }

    [Fact]
    public void ColrV1LinearGradientRunsFromItsFirstToItsLastStop()
    {
        // A square filled with a horizontal linear gradient.
        FontFace face = Load("test_glyphs-glyf_colr_1.ttf");
        uint glyph = Named(face, "linear_repeat_0_1");
        var recorder = new Recorder();
        Assert.True(face.HbFont.TryPaintGlyph(glyph, ref recorder, 0, Color.Black));
        Assert.Contains("linear", recorder.Calls);
        byte[] bgra = Render(face, glyph, 100, out RasterBounds bounds);
        int y = bounds.Y + (bounds.Height / 2);
        var left = Pixel(bgra, bounds, bounds.X + 2, y);
        var right = Pixel(bgra, bounds, bounds.Right - 3, y);
        Assert.Equal(255, left.A);
        Assert.Equal(255, right.A);
        Assert.NotEqual((left.B, left.G, left.R), (right.B, right.G, right.R));
    }

    [Fact]
    public void ColrV1RadialAndSweepGradientsPaint()
    {
        FontFace face = Load("test_glyphs-glyf_colr_1.ttf");
        foreach (string name in new[] { "sweep_0_360_pad_narrow", "radial_contained_gradient_extend_mode_reflect", "composite_SRC_OVER" })
        {
            uint glyph = Named(face, name);
            byte[] bgra = Render(face, glyph, 100, out RasterBounds bounds);
            int opaque = 0;
            var distinct = new HashSet<int>();
            for (int i = 0; i < bgra.Length; i += 4)
            {
                if (bgra[i + 3] == 255)
                {
                    opaque++;
                    distinct.Add((bgra[i] << 16) | (bgra[i + 1] << 8) | bgra[i + 2]);
                }
            }
            Assert.True(opaque > bounds.Width * bounds.Height / 8, $"{name}: {opaque} opaque pixels of {bounds}");
            Assert.True(distinct.Count > (name.StartsWith("composite", StringComparison.Ordinal) ? 1 : 20), $"{name}: {distinct.Count} colors");
        }
    }

    [Fact]
    public void CompositeModesFollowTheW3CFormulas()
    {
        float[] d = [0.5f, 0, 0, 0.5f];
        Composite.Apply(CompositeMode.SrcOver, [0, 0.5f, 0, 0.5f], d);
        Assert.Equal([0.25f, 0.5f, 0, 0.75f], d);
        d = [0.5f, 0, 0, 0.5f];
        Composite.Apply(CompositeMode.DestOut, [0, 0, 0, 1], d);
        Assert.Equal([0f, 0, 0, 0], d);
        d = [0.5f, 0.5f, 0.5f, 1];
        Composite.Apply(CompositeMode.Multiply, [1, 0, 0.5f, 1], d);
        Assert.Equal([0.5f, 0, 0.25f, 1], d);
        d = [0.2f, 0.4f, 0.6f, 1];
        Composite.Apply(CompositeMode.HslLuminosity, [0.2f, 0.4f, 0.6f, 1], d);
        Assert.Equal(0.2f, d[0], 4);
        Assert.Equal(0.6f, d[2], 4);
    }

    private sealed class SolidDecoder : IPaintImageDecoder
    {
        public int Calls;

        public bool TryDecode(ReadOnlySpan<byte> data, Tag format, out int width, out int height, out byte[] premultipliedBgra)
        {
            Calls++;
            Assert.Equal(PaintImageFormat.Png, format);
            Assert.True(data.Length > 8 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G');
            (width, height) = (4, 4);
            premultipliedBgra = [.. Enumerable.Repeat<byte[]>([0, 0, 255, 255], 16).SelectMany(p => p)];
            return true;
        }
    }

    [Theory]
    [InlineData("chromacheck-cbdt.ttf")]
    [InlineData("chromacheck-sbix.ttf")]
    public void BitmapGlyphsPaintTheirPngOverTheirExtents(string file)
    {
        FontFace face = Load(file);
        uint glyph = 0;
        for (uint g = 0; g < face.GlyphCount && glyph == 0; g++)
        {
            if (!OtColor.GlyphReferencePng(face.HbFont, g).IsEmpty)
            {
                glyph = g;
            }
        }
        Assert.NotEqual(0u, glyph);
        Assert.True(face.HbFont.TryGetGlyphExtents(glyph, out GlyphExtents extents));
        Assert.True(extents.Width > 0 && extents.Height < 0);
        var recorder = new Recorder();
        Assert.True(face.HbFont.TryPaintGlyph(glyph, ref recorder, 0, Color.Black));
        Assert.Single(recorder.Calls, c => c.StartsWith("image png ", StringComparison.Ordinal));

        var decoder = new SolidDecoder();
        IPaintImageDecoder? previous = ColorGlyphRasterizer.ImageDecoder;
        ColorGlyphRasterizer.ImageDecoder = decoder;
        try
        {
            float size = face.UnitsPerEm / 10f;
            byte[] bgra = Render(face, glyph, size, out RasterBounds bounds);
            Assert.True(decoder.Calls > 0);
            // The image covers the glyph extents (scaled to pixels, y down).
            float s = size / face.UnitsPerEm;
            Assert.Equal(MathF.Floor(extents.XBearing * s), bounds.X, 1f);
            Assert.Equal(MathF.Floor(-extents.YBearing * s), bounds.Y, 1f);
            Assert.Equal((0, 0, 255, 255), Pixel(bgra, bounds, bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2)));
        }
        finally
        {
            ColorGlyphRasterizer.ImageDecoder = previous;
        }
    }

    /// <summary>test-ot-color.c test_hb_ot_color_svg and the has_svg checks.</summary>
    [Fact]
    public void SvgDocuments()
    {
        var svg = new Face(File.ReadAllBytes(ApiFont("chromacheck-svg.ttf")));
        Assert.True(OtColor.HasSvg(svg));
        Assert.False(OtColor.HasSvg(new Face(File.ReadAllBytes(ApiFont("chromacheck-sbix.ttf")))));
        Assert.True(OtColor.GlyphReferenceSvg(svg, 0).IsEmpty);
        ReadOnlySpan<byte> doc = OtColor.GlyphReferenceSvg(svg, 1).Span;
        Assert.Equal(146, doc.Length);
        Assert.True(doc.StartsWith("<?xml"u8));
        Assert.True(doc[140..].StartsWith("</svg>"u8));
        Assert.True(OtColor.TryGetGlyphSvgDocumentIndex(svg, 1, out int index));
        Assert.True(OtColor.TryGetSvgDocumentGlyphRange(svg, index, out uint start, out uint end));
        Assert.True(start <= 1 && 1 <= end);
        Assert.True(OtColor.GetSvgDocumentCount(svg) > index);

        // paint_glyph hands the document to the image callback (SVG before sbix and CBDT).
        var font = new Font(svg);
        var recorder = new Recorder();
        Assert.True(font.TryPaintGlyph(1, ref recorder, 0, HarfBuzz.Color.Black));
        Assert.Contains(recorder.Calls, c => c.StartsWith("image svg  0x0", StringComparison.Ordinal));
    }

    /// <summary>
    /// Paint extents through transforms that overflow to infinity: the NaN bounds of the middle layer meet
    /// <c>hb_min</c>/<c>hb_max</c> (<c>a &lt;= b ? a : b</c>), so the union keeps the last layer's box, as HarfBuzz
    /// 15.2 does. The clip list is broken (its record's start glyph past its end) so the paint is measured.
    /// </summary>
    [Fact]
    public void NaNPaintExtentsUnionLikeHbMin()
    {
        byte[] data = File.ReadAllBytes(ApiFont("colr-transform-no-inverse.ttf"));
        int tables = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4));
        for (int i = 0; i < tables; i++)
        {
            int record = 12 + (i * 16);
            if (data.AsSpan(record, 4).SequenceEqual("COLR"u8))
            {
                data[(int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(record + 8)) + 1241] = 236;
            }
        }
        var font = new Font(new Face(data));
        Assert.True(font.TryGetGlyphExtents(7, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(750, 1000, 250, -1000), e);
    }

    /// <summary>
    /// A synthetic font paints COLR through a sub-font without synthetic settings, and painting that sub-font
    /// (here from the color_glyph callback of a nested PaintColrGlyph) goes to the parent font, whose slant
    /// applies again (<c>hb_font_paint_glyph_or_fail_default</c>). Expected trace from HarfBuzz 15.2.
    /// </summary>
    [Fact]
    public void PaintingTheSubFontAppliesTheParentSlant()
    {
        var font = new Font(new Face(File.ReadAllBytes(ApiFont("test_glyphs-glyf_colr_1.ttf"))));
        font.SetSyntheticSlant(0.25f);
        var recorder = new NestingRecorder();
        font.PaintGlyph(166, ref recorder, 0, default);
        Assert.Equal(
            "T(1.000 0.000 0.250 1.000 0.0 0.0) T(1.000 0.000 0.000 1.000 0.0 0.0) rect(100.0 100.0 900.0 900.0) T(1.000 0.000 0.000 1.000 0.0 0.0) " +
            "cg95{ T(1.000 0.000 0.000 1.000 0.0 0.0) T(1.000 0.000 0.250 1.000 0.0 0.0) T(1.000 0.000 0.000 1.000 0.0 0.0) rect(0.0 0.0 1000.0 1000.0) " +
            "T(1.000 0.000 0.000 1.000 0.0 0.0) clip2 T(1.000 0.000 0.000 1.000 0.0 0.0) P pc P pc P P P }1 P pc P P ",
            recorder.Text.ToString());
        // A PaintColrGlyph cycle: the nested paint starts a fresh decycler, the inner glyphs are refused.
        recorder = new NestingRecorder();
        font.PaintGlyph(178, ref recorder, 0, default);
        Assert.Equal(
            "T(1.000 0.000 0.250 1.000 0.0 0.0) T(1.000 0.000 0.000 1.000 0.0 0.0) rect(0.0 0.0 1000.0 1000.0) T(1.000 0.000 0.000 1.000 0.0 0.0) " +
            "cg179{ T(1.000 0.000 0.000 1.000 0.0 0.0) T(1.000 0.000 0.250 1.000 0.0 0.0) T(1.000 0.000 0.000 1.000 0.0 0.0) rect(0.0 0.0 1000.0 1000.0) " +
            "T(1.000 0.000 0.000 1.000 0.0 0.0) cg178:no P rect(0.0 0.0 1000.0 1000.0) T(1.000 0.000 0.000 1.000 0.0 0.0) cg179:no P rect(0.0 0.0 1000.0 1000.0) " +
            "pc pc pc P P P }1 P pc P P ",
            recorder.Text.ToString());
    }

    /// <summary>Records transforms and clips; color_glyph paints the glyph through the font it is handed, once.</summary>
    private sealed class NestingRecorder : IPaintFuncs
    {
        public readonly System.Text.StringBuilder Text = new();
        private int _depth;

        private static string F3(float v) => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);

        private static string F1(float v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        public void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) =>
            Text.Append($"T({F3(xx)} {F3(yx)} {F3(xy)} {F3(yy)} {F1(dx)} {F1(dy)}) ");

        public void PopTransform() => Text.Append("P ");

        public bool ColorGlyph(uint glyph, Font font)
        {
            if (_depth >= 1)
            {
                Text.Append($"cg{glyph}:no ");
                return false;
            }
            Text.Append($"cg{glyph}{{ ");
            _depth++;
            NestingRecorder self = this;
            bool ret = font.TryPaintGlyph(glyph, ref self, 0, default);
            _depth--;
            Text.Append($"}}{(ret ? 1 : 0)} ");
            return ret;
        }

        public void PushClipGlyph(uint glyph, Font font) => Text.Append($"clip{glyph} ");

        public void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) =>
            Text.Append($"rect({F1(xMin)} {F1(yMin)} {F1(xMax)} {F1(yMax)}) ");

        public void PopClip() => Text.Append("pc ");

        public void Color(bool isForeground, HarfBuzz.Color color) { }

        public bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => false;

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2) { }

        public void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) { }

        public void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) { }

        public void PushGroup() { }

        public void PopGroup(CompositeMode mode) { }

        public bool CustomPaletteColor(uint colorIndex, out HarfBuzz.Color color)
        {
            color = default;
            return false;
        }
    }
}
