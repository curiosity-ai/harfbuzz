using System.Numerics;
using HarfBuzz.Raster;
using HarfBuzz.Shaping;
using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>Variable font instances: gvar outlines, varied advances and the fvar axis API.</summary>
public class VariableFontTests
{
    private static FontFace NotoSansVf() =>
        FontFace.Load(File.ReadAllBytes(Path.Combine(ShapeTestFiles.ReferenceRoot, "in-house", "fonts", "NotoSans-VF.abc.ttf")));

    // VARC (variable composites) extents; expected values from HarfBuzz 15.2 (scripts/hbref.cc --metrics).
    [Theory]
    [InlineData("varc-ac00-ac01.ttf", 1u, "", 50, 803, 837, -885)]
    [InlineData("varc-ac00-ac01.ttf", 1u, "wght=700", 27, 818, 875, -915)]
    [InlineData("varc-ac00-ac01.ttf", 2u, "wght=700", 39, 818, 870, -926)]
    [InlineData("varc-6868.ttf", 1u, "", 43, 850, 915, -934)]
    [InlineData("varc-6868.ttf", 1u, "wght=700", 33, 864, 937, -956)]
    [InlineData("varc-ac01-conditional.ttf", 1u, "", 58, 746, 692, -840)]
    [InlineData("varc-ac01-conditional.ttf", 1u, "wght=700", 39, 818, 870, -926)]
    [InlineData("varc-short-cff2.otf", 3u, "", 600, 200, 200, -200)]
    public void VarcExtents(string file, uint glyph, string variations, int xBearing, int yBearing, int width, int height) =>
        Cff2ExtentsAtInstances(file, glyph, variations, xBearing, yBearing, width, height);

    // CFF2 extents (hb-ot-cff2 blend) at instances; expected values from HarfBuzz 15.2 (scripts/hbref.cc --metrics).
    [Theory]
    [InlineData("AdobeVFPrototype-Subset.otf", 1u, "", 51, 731, 472, -846)]
    [InlineData("AdobeVFPrototype-Subset.otf", 1u, "wght=500", 51, 747, 423, -862)]
    [InlineData("AdobeVFPrototype-Subset.otf", 2u, "wght=200,xxxx=50", 51, 756, 395, -871)]
    [InlineData("TestCFF2VF.otf", 1u, "wght=700", 8, 652, 584, -652)]
    [InlineData("TestCFF2VF.otf", 2u, "wght=700", 30, 652, 540, -652)]
    public void Cff2ExtentsAtInstances(string file, uint glyph, string variations, int xBearing, int yBearing, int width, int height)
    {
        string path = Path.Combine(ShapeTestFiles.ReferenceRoot, "..", "..", "api", "fonts", file);
        var font = new Font(new Face(File.ReadAllBytes(path), 0));
        if (variations.Length > 0)
        {
            font.SetVariations([.. variations.Split(',').Select(v => Variation.TryParse(v, out Variation x) ? x : throw new FormatException(v))]);
        }
        Assert.True(font.TryGetGlyphExtents(glyph, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(xBearing, yBearing, width, height), e);
        var bounds = new BoundsSink();
        Assert.True(font.DrawGlyph(glyph, ref bounds));
        Assert.False(bounds.IsEmpty);
    }

    [Fact]
    public void AxesComeFromFvar()
    {
        FontFace face = NotoSansVf();
        Assert.True(face.IsVariable);
        Assert.Contains(new VariationAxis(Tag.Create("wght"), 100, 400, 900), face.VariationAxes);
        Assert.Contains(new VariationAxis(Tag.Create("wdth"), 62.5f, 100, 100), face.VariationAxes);
    }

    [Fact]
    public void InstancesVaryOutlinesAdvancesAndWeight()
    {
        FontFace regular = NotoSansVf();
        FontFace black = regular.WithVariations([new Variation(Tag.Create("wght"), 900)]);
        Assert.NotSame(regular, black);
        Assert.Equal(400, regular.Weight.Value);
        Assert.Equal(900, black.Weight.Value);
        Assert.Equal(900, black.Variations[0].Value);
        GlyphId a = regular.GetGlyphIndex('a');
        Assert.True(black.GetAdvanceWidth(a) > regular.GetAdvanceWidth(a));
        Assert.True(regular.TryGetGlyphBounds(a, out GlyphBounds rb));
        Assert.True(black.TryGetGlyphBounds(a, out GlyphBounds bb));
        Assert.True(bb.XMax - bb.XMin > rb.XMax - rb.XMin);
        // Shaping sees the instance's advances.
        float regularWidth = TextShaper.Shared.Shape("abc", regular, 100)[0].XAdvance;
        float blackWidth = TextShaper.Shared.Shape("abc", black, 100)[0].XAdvance;
        Assert.Equal(black.GetAdvanceWidth(a) / (float)black.UnitsPerEm * 100, blackWidth, 2);
        Assert.True(blackWidth > regularWidth);
        // And the rasterizer the instance's outline: a bolder 'a' covers more pixels.
        byte[] rm = GlyphRasterizer.Shared.Rasterize(regular, a, 64, Vector2.Zero, out _);
        byte[] bm = GlyphRasterizer.Shared.Rasterize(black, a, 64, Vector2.Zero, out _);
        Assert.True(bm.Sum(b => (long)b) > rm.Sum(b => (long)b) * 1.2);
    }

    [Fact]
    public void DefaultInstanceOutlinesMatchTheStaticPath()
    {
        FontFace regular = NotoSansVf();
        FontFace atDefault = regular.WithVariations([new Variation(Tag.Create("wght"), 400)]);
        foreach (char c in "abc")
        {
            GlyphId g = regular.GetGlyphIndex(c);
            var expected = new BoundsSink();
            var actual = new BoundsSink();
            regular.GetGlyphOutline(g, ref expected);
            atDefault.GetGlyphOutline(g, ref actual);
            Assert.Equal(expected.Bounds, actual.Bounds);
            Assert.Equal(regular.GetAdvanceWidth(g), atDefault.GetAdvanceWidth(g));
        }
    }

    [Fact]
    public void StaticFacesIgnoreVariations()
    {
        FontFace plex = TestFonts.PlexRegular;
        Assert.Same(plex, plex.WithVariations([new Variation(Tag.Create("wght"), 700)]));
        Assert.Empty(plex.VariationAxes);
    }

    private static byte[] ApiFontBytes(string name) =>
        File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeSuite.ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name));

    /// <summary>avar2 (hb-ot-var-avar-table v2): normalized coordinates as HarfBuzz 15.2 computes them.</summary>
    [Theory]
    [InlineData(new float[] { 100, 50, -200, 10, 8, 0 }, new[] { -13926, -16384, -16384, -16384, -16384, -16384 })]
    [InlineData(new float[] { 300, 87.5f, -112.5f, 47.5f, 42, 250 }, new[] { -3208, -4096, -9598, -6311, 3529, -8956 })]
    [InlineData(new float[] { 700, 162.5f, 62.5f, 122.5f, 110, 750 }, new[] { 8213, 10240, 9186, 10210, 12099, 11731 })]
    [InlineData(new float[] { 900, 200, 150, 160, 144, 1000 }, new[] { 10650, 16384, 16384, 16384, 16384, 16384 })]
    public void Avar2Normalization(float[] design, int[] expected)
    {
        var fvar = new OT.Var.Fvar(new Face(ApiFontBytes("TestAvar2Instance.ttf")));
        Assert.Equal(expected, fvar.Normalize(design));
    }

    /// <summary>An avar table that fails the sanitizer is ignored: coordinates are only fvar-normalized.</summary>
    [Fact]
    public void TruncatedAvarIsIgnored()
    {
        byte[] data = ApiFontBytes("TestAvar2Instance.ttf");
        int tables = (data[4] << 8) | data[5];
        for (int i = 0; i < tables; i++)
        {
            int record = 12 + (i * 16);
            if (data[record] == 'a' && data[record + 1] == 'v' && data[record + 2] == 'a' && data[record + 3] == 'r')
            {
                // One byte short: the avar2 ItemVariationStore at the end no longer fits.
                int length = (data[record + 12] << 24) | (data[record + 13] << 16) | (data[record + 14] << 8) | data[record + 15];
                length--;
                (data[record + 12], data[record + 13], data[record + 14], data[record + 15]) = ((byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length);
            }
        }
        var fvar = new OT.Var.Fvar(new Face(data));
        float[] design = [300, 87.5f, -112.5f, 47.5f, 42, 250];
        int[] expected = new int[design.Length];
        for (int a = 0; a < design.Length; a++)
        {
            expected[a] = ((int)MathF.Round(fvar.NormalizeAxisValue(a, design[a]) * 65536f, MidpointRounding.AwayFromZero) + 2) >> 2;
        }
        Assert.Equal(expected, fvar.Normalize(design));
    }

    /// <summary>
    /// Outlines are bit-identical to HarfBuzz 15.2's floats: gvar tuples that apply to all points (with no private
    /// point numbers anywhere) add straight onto the points one tuple at a time (<c>decompile_deltas_add_to_points</c>),
    /// and VARC leaves are scaled first and then transformed point by point (<c>hb_transforming_pen</c>) with
    /// <c>translate</c>'s <c>x0 += xx * x + xy * y</c>. Expected bits from scripts like the GPU oracle's, against 15.2.
    /// </summary>
    [Fact]
    public void OutlinesAreBitIdenticalToHarfBuzz()
    {
        var gvar = new Font(new Face(ApiFontBytes("varc-ac00-ac01.ttf")));
        gvar.SetVariationCoordsNormalized([5000, -3000, 2000, 1000, -7000]);
        Assert.Equal(["Q 43c14184 42eec988 43e10322 434e6aeb", "Q 44006260 4392b889 4408bc4f 43ca1650"], Bits(gvar, 4)[2..4]);
        var varc = new Font(new Face(ApiFontBytes("varc-6868.ttf")));
        Assert.Equal("M 43e358bf 440fa9bc", Bits(varc, 1)[0]);
    }

    private static List<string> Bits(Font font, uint glyph)
    {
        var sink = new BitsSink { Lines = [] };
        font.DrawGlyph(glyph, ref sink);
        return sink.Lines;
    }

    private struct BitsSink : IGlyphOutlineSink
    {
        public List<string> Lines;

        private static string B(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);

        public readonly void MoveTo(float x, float y) => Lines.Add($"M {B(x)} {B(y)}");

        public readonly void LineTo(float x, float y) => Lines.Add($"L {B(x)} {B(y)}");

        public readonly void QuadraticTo(float cx, float cy, float x, float y) => Lines.Add($"Q {B(cx)} {B(cy)} {B(x)} {B(y)}");

        public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => Lines.Add($"C {B(c1x)} {B(c1y)} {B(c2x)} {B(c2y)} {B(x)} {B(y)}");

        public readonly void Close() => Lines.Add("Z");
    }
}
