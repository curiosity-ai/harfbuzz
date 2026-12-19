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
