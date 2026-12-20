// Ports of test/api/test-be-glyph-advance.c and test_maxp_and_loca of test-be-num-glyphs.c. The other
// test-be-num-glyphs cases (extended TTC, MAXP, GLYF/LOCA) need beyond-64k support, which HarfBuzz.Net does not
// implement (it reads the layout tables' 24-bit formats only as far as sanitizing them).
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class BeyondGlyphCountTests
{
    private static readonly byte[] s_maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x05];

    [Fact]
    public void test_maxp_and_loca()
    {
        Face face = Face.CreateBuilder();
        Assert.Equal(0, face.GlyphCount);

        face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Tag.Create("maxp"), s_maxp));
        Assert.Equal(5, face.GlyphCount);
    }

    [Fact]
    public void test_maxp_and_hmtx()
    {
        byte[] loca = new byte[18];
        byte[] hhea = new byte[36];
        hhea[1] = 1; // version 1.0
        hhea[4] = 0x02; // ascender 0x200
        hhea[7] = 0x10; // descender 0x10
        hhea[16] = 0x01; // maxExtent 0x100
        hhea[35] = 0x02; // numberOfLongMetrics
        byte[] hmtx = [0, 1, 0, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0, 7, 0, 8, 0, 9, 0];
        Face face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Tag.Create("maxp"), s_maxp));
        Assert.True(face.BuilderAddTable(Tag.Create("loca"), loca));
        Assert.True(face.BuilderAddTable(Tag.Create("hhea"), hhea));
        Assert.True(face.BuilderAddTable(Tag.Create("hmtx"), hmtx));
        var font = new Font(face);
        Assert.Equal(1, font.GetGlyphHAdvance(0));
        Assert.Equal(3, font.GetGlyphHAdvance(1));
        Assert.Equal(3, font.GetGlyphHAdvance(2));
        Assert.Equal(3, font.GetGlyphHAdvance(3));
        Assert.Equal(3, font.GetGlyphHAdvance(4));
        Assert.Equal(0, font.GetGlyphHAdvance(8));
        Assert.Equal(0, font.GetGlyphHAdvance(9));
        Assert.Equal(0, font.GetGlyphHAdvance(10));
        Assert.Equal(0, font.GetGlyphHAdvance(11));
    }
}
