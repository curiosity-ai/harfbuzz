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
}
