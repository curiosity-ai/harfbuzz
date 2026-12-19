using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>Synthetic slant and bold (<c>hb_font_set_synthetic_*</c>): outlines through hb-outline, extents, advances.</summary>
public sealed class SyntheticTests
{
    private static Font ApiFont(string name) =>
        new(new Face(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name))));

    private static string Draw(Font font, uint glyph)
    {
        var sink = new DrawStringSink();
        Assert.True(font.DrawGlyph(glyph, ref sink));
        return sink.Text.ToString();
    }

    /// <summary>test-draw.c test_hb_draw_synthetic_slant (glyf and CFF).</summary>
    [Fact]
    public void SlantedOutlines()
    {
        Font openSans = ApiFont("OpenSans-Regular.ttf");
        openSans.SetSyntheticSlant(0.2f);
        Assert.Equal(
            "M493,1462L906,1462Q1197,1462 1310,1375Q1423,1288 1385,1100"
            + "Q1359,970 1270,886Q1180,801 1036,776L1034,766Q1356,709 1297,416"
            + "Q1258,220 1104,110Q949,0 711,0L201,0L493,1462ZM538,836L818,836"
            + "Q998,836 1089,893Q1179,949 1206,1083Q1230,1206 1153,1261"
            + "Q1076,1315 884,1315L634,1315L538,836ZM509,692L400,145L705,145"
            + "Q882,145 985,214Q1088,282 1118,428Q1145,564 1066,628Q987,692 800,692L509,692Z",
            Draw(openSans, 37));

        Font sourceSans = ApiFont("SourceSansPro-Regular.otf");
        sourceSans.SetSyntheticSlant(0.2f);
        Assert.Equal(
            "M90,0L258,0C456,0 588,122 630,331C672,539 587,656 385,656L221,656L90,0Z"
            + "M187,68L291,588L366,588C519,588 577,496 544,331C511,165 415,68 262,68L187,68Z",
            Draw(sourceSans, 5));
    }

    /// <summary>Emboldened outlines, extents (from the drawn outline) and advances as HarfBuzz 15.2 gives them.</summary>
    [Fact]
    public void EmboldenedOutlinesExtentsAndAdvances()
    {
        Font cff = ApiFont("cff1_seac.otf");
        cff.SetSyntheticBold(0.02f, 0.02f, inPlace: false);
        Assert.Equal(
            "M223,374C247,447 268,519 282,593L278,593C293,519 314,447 338,374L365,287L196,287L223,374Z"
            + "M-1,0L105,0L168,200L393,200L455,0L565,0L336,676L228,676L-1,0Z",
            Draw(cff, 1));
        Assert.True(cff.TryGetGlyphExtents(1, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(-1, 676, 566, -676), e);
        Assert.Equal(564, cff.GetGlyphHAdvance(1));

        Font glyf = ApiFont("Roboto-Regular.abc.ttf");
        glyf.SetSyntheticBold(0.03f, 0f, inPlace: true);
        Assert.StartsWith("M789,0Q762,32 759,114Q666,-20 474,-20Q302,-20 191,71", Draw(glyf, 1));
        Assert.True(glyf.TryGetGlyphExtents(1, out e));
        Assert.Equal(new GlyphExtents(79, 1102, 954, -1122), e);
        Assert.Equal(1114, glyf.GetGlyphHAdvance(1));
    }
}
