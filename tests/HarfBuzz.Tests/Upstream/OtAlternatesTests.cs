// Port of test/api/test-ot-alternates.c and test/api/test-ot-ligature-carets.c.
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class OtAlternatesTests
{
    private const uint Invalid = uint.MaxValue;

    [Fact]
    public void test_ot_layout_lookup_get_glyph_alternates()
    {
        Face face = Face("fonts/SourceSansPro-Regular.otf");
        uint[] alternates = new uint[3];
        Assert.Equal(7, OtLayoutInfo.GetGlyphAlternates(face, 1, 1091, 2, alternates, out int count));
        Assert.Equal(3, count);
        Assert.Equal([1606u, 1578, 1592], alternates);

        // Nothing is past the last one.
        Assert.Equal(7, OtLayoutInfo.GetGlyphAlternates(face, 1, 1091, 7, alternates, out count));
        Assert.Equal(0, count);
        Assert.Equal(1606u, alternates[0]);
    }

    [Theory]
    [InlineData(0, 54u, 1243u)]
    [InlineData(2, 36u, 1216u)]
    public void test_ot_layout_lookup_get_glyph_alternates_single_offset(int lookup, uint glyph, uint substitute)
    {
        Face face = Face("fonts/SourceSansPro-Regular.otf");
        uint[] alternates = [Invalid, Invalid];
        Assert.Equal(1, OtLayoutInfo.GetGlyphAlternates(face, lookup, glyph, 0, alternates, out int count));
        Assert.Equal(1, count);
        Assert.Equal(substitute, alternates[0]);
        Assert.Equal(Invalid, alternates[1]);
        foreach (int later in new[] { 1, 2, int.MaxValue })
        {
            alternates[0] = Invalid;
            Assert.Equal(1, OtLayoutInfo.GetGlyphAlternates(face, lookup, glyph, later, alternates, out count));
            Assert.Equal(0, count);
            Assert.Equal(Invalid, alternates[0]);
        }
        alternates[0] = Invalid;
        Assert.Equal(1, OtLayoutInfo.GetGlyphAlternates(face, lookup, glyph, 0, alternates.AsSpan(0, 0), out count));
        Assert.Equal(0, count);
        Assert.Equal(Invalid, alternates[0]);
    }

    [Fact]
    public void test_ot_layout_lookup_get_glyph_alternates_later_subtable()
    {
        Face face = Face("fonts/single-subst-three-subtables.ttf");
        uint[] substitutes = [3, 2, 1, 1];
        for (uint glyph = 0; glyph < substitutes.Length; glyph++)
        {
            uint[] alternates = [Invalid, Invalid];
            Assert.Equal(1, OtLayoutInfo.GetGlyphAlternates(face, 0, glyph, 0, alternates, out int count));
            Assert.Equal(1, count);
            Assert.Equal(substitutes[glyph], alternates[0]);
            Assert.Equal(Invalid, alternates[1]);
            alternates[0] = Invalid;
            Assert.Equal(1, OtLayoutInfo.GetGlyphAlternates(face, 0, glyph, 1, alternates, out count));
            Assert.Equal(0, count);
            Assert.Equal(Invalid, alternates[0]);
        }
        uint[] alternate = [Invalid];
        Assert.Equal(0, OtLayoutInfo.GetGlyphAlternates(face, 0, 4, 0, alternate, out int c));
        Assert.Equal(0, c);
        Assert.Equal(Invalid, alternate[0]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(18)]
    public void test_ot_layout_lookup_collect_glyph_alternates(int lookup)
    {
        Face face = Face("fonts/SourceSansPro-Regular.otf");
        var alternateCount = new Map();
        var alternateGlyphs = new Map();
        OtLayoutInfo.CollectGlyphAlternates(face, lookup, alternateCount, alternateGlyphs);
        int collected = 0, covered = 0;
        uint[] alternates = new uint[16];
        for (uint gid = 0; gid < face.GlyphCount; gid++)
        {
            int total = OtLayoutInfo.GetGlyphAlternates(face, lookup, gid, 0, alternates, out int count);
            Assert.Equal(total, count);
            if (count == 0)
            {
                Assert.False(alternateCount.Has(gid));
                continue;
            }
            Assert.Equal((uint)count, alternateCount.Get(gid));
            for (int i = 0; i < count; i++)
            {
                Assert.Equal(alternates[i], alternateGlyphs.Get(gid + ((uint)i << 24)));
            }
            collected += count;
            covered++;
        }
        Assert.Equal(collected, alternateGlyphs.Population);
        Assert.Equal(covered, alternateCount.Population);
    }

    [Fact]
    public void test_ot_layout_get_ligature_carets_ot_gdef()
    {
        Face face = Face("fonts/NotoNastaliqUrdu-Regular.ttf");
        var font = new Font(face);
        font.SetScale(face.Upem * 2, face.Upem * 4);
        int[] carets = new int[16];

        Assert.Equal(0, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 188, 0, carets, out int count));
        Assert.Equal(0, count);
        Assert.Equal(0, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 188, 10, carets, out count));
        Assert.Equal(0, count);

        Assert.Equal(3, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1020, 0, carets, out count));
        Assert.Equal(3, count);
        Assert.Equal([2718, 5438, 8156], carets[..3]);

        carets[2] = 123;
        Assert.Equal(3, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1020, 1, carets, out count));
        Assert.Equal(2, count);
        Assert.Equal([5438, 8156, 123], carets[..3]);

        Assert.Equal(3, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1020, 2, carets, out count));
        Assert.Equal(1, count);
        Assert.Equal(8156, carets[0]);

        Assert.Equal(0, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1021, 0, carets, out count));
        Assert.Equal(0, count);

        Assert.Equal(1, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1022, 0, carets, out count));
        Assert.Equal(1, count);
        Assert.Equal(3530, carets[0]);
        Assert.Equal(1, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1022, 1, carets, out count));
        Assert.Equal(0, count);

        Assert.Equal(2, OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1023, 0, carets, out count));
        Assert.Equal(2, count);
        Assert.Equal([2352, 4706], carets[..2]);
    }

    [Fact]
    public void test_ot_layout_get_ligature_carets_empty()
    {
        Face face = new(ReadOnlyMemory<byte>.Empty);
        var font = new Font(face);
        font.SetScale(face.Upem * 2, face.Upem * 4);
        int[] carets = new int[3];
        Assert.Equal(0, OtLayoutInfo.GetLigatureCarets(font, Direction.RightToLeft, 1024, 0, carets, out int count));
        Assert.Equal(0, count);
    }
}
