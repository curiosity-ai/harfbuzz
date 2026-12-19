using System.Globalization;
using System.Text;
using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>test-draw.c's string sink: commands with coordinates rounded like <c>_hb_itoa</c>.</summary>
internal struct DrawStringSink() : IGlyphOutlineSink
{
    public StringBuilder Text = new();

    private readonly void P(float x, float y) =>
        Text.Append(((int)MathF.Floor(x + .5f)).ToString(CultureInfo.InvariantCulture)).Append(',')
            .Append(((int)MathF.Floor(y + .5f)).ToString(CultureInfo.InvariantCulture));

    public readonly void MoveTo(float x, float y)
    {
        Text.Append('M');
        P(x, y);
    }

    public readonly void LineTo(float x, float y)
    {
        Text.Append('L');
        P(x, y);
    }

    public readonly void QuadraticTo(float cx, float cy, float x, float y)
    {
        Text.Append('Q');
        P(cx, cy);
        Text.Append(' ');
        P(x, y);
    }

    public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y)
    {
        Text.Append('C');
        P(c1x, c1y);
        Text.Append(' ');
        P(c2x, c2y);
        Text.Append(' ');
        P(x, y);
    }

    public readonly void Close() => Text.Append('Z');
}

/// <summary>CFF (version 1) outlines, extents and names through the hb-ot-cff1 port.</summary>
public sealed class CffTests
{
    private static Font ApiFont(string name) =>
        new(new Face(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name))));

    private static string Draw(Font font, uint glyph)
    {
        var sink = new DrawStringSink();
        Assert.True(font.DrawGlyph(glyph, ref sink));
        return sink.Text.ToString();
    }

    /// <summary>test-draw.c test_hb_draw_cff1: a seac glyph draws its base and its shifted accent.</summary>
    [Fact]
    public void SeacDrawsBaseAndAccent() =>
        Assert.Equal(
            "M203,367C227,440 248,512 268,588L272,588C293,512 314,440 338,367L369,267L172,267L203,367Z"
            + "M3,0L88,0L151,200L390,200L452,0L541,0L319,656L225,656L3,0Z"
            + "M300,653L342,694L201,861L143,806L300,653Z",
            Draw(ApiFont("cff1_seac.otf"), 3));

    /// <summary>test-draw.c test_hb_draw_cff1_rline.</summary>
    [Fact]
    public void RlineCurve() =>
        Assert.Equal(
            "M775,400C705,400 650,343 650,274L650,250L391,250L713,572L392,893"
            + "L287,1000C311,942 296,869 250,823C250,823 286,858 321,823L571,572"
            + "L150,150L750,150L750,276C750,289 761,300 775,300C789,300 800,289 800,276"
            + "L800,100L150,100C100,100 100,150 100,150C100,85 58,23 0,0L900,0L900,274"
            + "C900,343 844,400 775,400Z",
            Draw(ApiFont("RanaKufi-Regular.subset.otf"), 1));

    /// <summary>Extents as HarfBuzz 15.2 (scripts/hbref.cc --metrics) reports them; glyph 3 is a seac whose base and accent are lines.</summary>
    [Theory]
    [InlineData("cff1_seac_dotsection.otf", 1u, 0, 0, 100, 0)]
    [InlineData("cff1_seac_dotsection.otf", 2u, 0, 100, 0, -100)]
    [InlineData("cff1_seac_dotsection.otf", 3u, 0, 100, 0, -100)]
    public void ExtentsMatchHarfBuzz(string font, uint glyph, int xBearing, int yBearing, int width, int height)
    {
        Assert.True(ApiFont(font).TryGetGlyphExtents(glyph, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(xBearing, yBearing, width, height), e);
    }

    [Fact]
    public void GlyphNamesComeFromTheCharset()
    {
        Font font = ApiFont("cff1_seac.otf");
        Assert.True(font.TryGetGlyphName(3, out string name));
        Assert.True(font.TryGetGlyphFromName(name, out uint glyph));
        Assert.Equal(3u, glyph);
    }
}
