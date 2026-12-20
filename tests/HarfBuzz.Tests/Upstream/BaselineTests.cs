// Port of test/api/test-baseline.c and test/api/test-base-minmax.c.
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class BaselineTests
{
    [Fact]
    public void test_ot_layout_horizontal_baseline_tag()
    {
        Assert.Equal(LayoutBaselineTag.IdeoFaceBottomOrLeft, OtLayoutInfo.GetHorizontalBaselineTagForScript(Script.FromIso("Jurc")));
        Assert.Equal(LayoutBaselineTag.IdeoFaceBottomOrLeft, OtLayoutInfo.GetHorizontalBaselineTagForScript(Script.FromIso("Seal")));
        Assert.Equal(LayoutBaselineTag.Roman, OtLayoutInfo.GetHorizontalBaselineTagForScript(Script.FromIso("Pcun")));
    }

    [Fact]
    public void test_ot_layout_base()
    {
        Font font = Font("fonts/base.ttf");
        Assert.True(OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.IdeoFaceBottomOrLeft, Direction.TopToBottom, Tag.Create("hani"), Tag.Create("ENG "), out int position));
        Assert.Equal(46, position);
        Assert.True(OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.IdeoFaceBottomOrLeft, Direction.TopToBottom, Script.Han, Language.FromString("en"), out position));
        Assert.Equal(46, position);
        Assert.False(OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.IdeoEmboxTopOrRight, Direction.TopToBottom, Tag.Create("hani"), Tag.Create("ENG "), out _));
    }

    [Fact]
    public void test_ot_layout_base_with_fallback()
    {
        Font font = Font("fonts/base.ttf");
        Assert.Equal(46, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.IdeoFaceBottomOrLeft, Direction.TopToBottom, Tag.Create("hani"), Tag.Create("ENG ")));
        Assert.Equal(46, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.IdeoFaceBottomOrLeft, Direction.TopToBottom, Script.Han, Language.FromString("en")));
        Assert.Equal(1000, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.IdeoEmboxTopOrRight, Direction.TopToBottom, Tag.Create("hani"), Tag.Create("ENG ")));
        Assert.Equal(271, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.Math, Direction.LeftToRight, Tag.Create("hani"), Tag.Create("ENG ")));

        font = Font("fonts/base2.ttf");
        Assert.Equal(622, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.Hanging, Direction.LeftToRight, Tag.Create("beng"), Tag.Create("ENG ")));
        Assert.Equal(622, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.Hanging, Direction.LeftToRight, Tag.Create("bng2"), Tag.Create("ENG ")));
        Assert.Equal(622, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.Hanging, Direction.LeftToRight, Script.Bengali, Language.FromString("bn")));
        Assert.Equal(600, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.Hanging, Direction.LeftToRight, Tag.Create("tibt"), Tag.Create("ENG ")));
    }

    [Fact]
    public void test_ot_layout_base_format4()
    {
        byte[] baseData =
        [
            0, 1, 0, 0, 0, 8, 0, 0, 0, 4, 0, 10, 0, 1, (byte)'r', (byte)'o', (byte)'m', (byte)'n',
            0, 1, (byte)'l', (byte)'a', (byte)'t', (byte)'n', 0, 8, 0, 6, 0, 0, 0, 0, 0, 0, 0, 1, 0, 6,
            0, 4, 0, 123, 0, 0, 0, 0, 0,
        ];
        Face face = Face.CreateBuilder();
        face.BuilderAddTable("BASE", baseData);
        var font = new Font(face);
        Assert.True(OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.Roman, Direction.LeftToRight, Tag.Create("latn"), default, out int position));
        Assert.Equal(123, position);
    }

    [Fact]
    public void test_ot_layout_base_script_versions()
    {
        byte[] baseData =
        [
            0, 1, 0, 0, 0, 8, 0, 64,
            0, 4, 0, 10, 0, 1, (byte)'r', (byte)'o', (byte)'m', (byte)'n',
            0, 2, (byte)'D', (byte)'F', (byte)'L', (byte)'T', 0, 14, (byte)'d', (byte)'e', (byte)'v', (byte)'2', 0, 30,
            0, 6, 0, 0, 0, 0, 0, 0, 0, 1, 0, 6, 0, 1, 0, 11,
            0, 6, 0, 0, 0, 0, 0, 0, 0, 1, 0, 6, 0, 1, 0, 123,
            0, 4, 0, 10, 0, 1, (byte)'r', (byte)'o', (byte)'m', (byte)'n',
            0, 2, (byte)'D', (byte)'F', (byte)'L', (byte)'T', 0, 14, (byte)'d', (byte)'e', (byte)'v', (byte)'a', 0, 30,
            0, 6, 0, 0, 0, 0, 0, 0, 0, 1, 0, 6, 0, 1, 0, 22,
            0, 6, 0, 0, 0, 0, 0, 0, 0, 1, 0, 6, 0, 1, 0, 124,
        ];
        byte[] minmax = [0, 6, 0, 10, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0];
        int[] scripts = [32, 48, 88, 104];
        byte[] values = [11, 123, 22, 124];
        for (int version = 0; version < 4; version++)
        {
            byte[] data = new byte[baseData.Length + (4 * minmax.Length)];
            baseData.CopyTo(data, 0);
            for (int i = 0; i < 4; i++)
            {
                int offset = baseData.Length + (i * minmax.Length);
                data[scripts[i] + 3] = (byte)(offset - scripts[i]);
                minmax.CopyTo(data, offset);
                data[offset + minmax.Length - 1] = values[i];
            }
            data[29] = (byte)"23aa"[version];
            if (version == 3)
            {
                "dev2"u8.CopyTo(data.AsSpan(20));
            }
            Face face = Face.CreateBuilder();
            face.BuilderAddTable("BASE", data);
            var font = new Font(face);
            for (int vertical = 0; vertical < 2; vertical++)
            {
                Direction direction = vertical != 0 ? Direction.TopToBottom : Direction.LeftToRight;
                int expected = vertical != 0 ? 124 : version == 3 ? 11 : 123;
                Assert.True(OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.Roman, direction, Script.Devanagari, Language.Invalid, out int position));
                Assert.Equal(expected, position);
                Assert.Equal(expected, OtLayoutInfo.GetBaselineWithFallback(font, LayoutBaselineTag.Roman, direction, Script.Devanagari, Language.Invalid));
                Assert.True(OtLayoutInfo.GetFontExtents(font, direction, Script.Devanagari, Language.Invalid, out FontExtents extents));
                Assert.Equal(expected, extents.Ascender);
                Assert.Equal(0, extents.Descender);
                if (version != 3 || vertical != 0)
                {
                    Assert.True(OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.Roman, direction, Script.Latin, Language.Invalid, out position));
                    Assert.Equal(vertical != 0 ? 22 : 11, position);
                }
            }
        }
    }

    [Fact]
    public void test_ot_layout_font_extents()
    {
        Font font = Font("fonts/base-minmax.ttf");
        Assert.True(OtLayoutInfo.GetFontExtents(font, Direction.LeftToRight, Script.Latin, Language.Invalid, out FontExtents extents));
        Assert.Equal(2000, extents.Ascender);
        Assert.True(OtLayoutInfo.GetFontExtents(font, Direction.LeftToRight, Script.Latin, Language.FromString("xx"), out extents));
        Assert.Equal(2000, extents.Ascender);
        Assert.False(OtLayoutInfo.GetFontExtents(font, Direction.LeftToRight, Script.Arabic, Language.Invalid, out extents));
        Assert.Equal(3000, extents.Ascender);
    }

    [Fact]
    public void test_ot_layout_missing_font_extents()
    {
        Font font = Font("fonts/base-missing-minmax.ttf");
        (Script Script, string? Language, bool Found, int Asc, int Desc, int Gap)[] cases =
        [
            (Script.Latin, null, false, 800, -200, 50),
            (Script.Latin, "fr", false, 800, -200, 50),
            (Script.Latin, "en", true, 950, -150, 0),
            (Script.Arabic, null, false, 800, -200, 50),
            (Script.Cyrillic, null, false, 800, -200, 50),
            (Script.Devanagari, null, true, 900, -100, 0),
            (Script.Devanagari, "en", true, 900, -100, 0),
            (Script.Devanagari, "fr", true, 1100, -100, 0),
            (Script.Devanagari, "ru", true, 900, 0, 0),
            (Script.Greek, null, true, 0, 0, 0),
            (Script.Hebrew, null, false, 800, -200, 50),
        ];
        for (int scale = 1; scale <= 2; scale++)
        {
            font.SetScale(scale * 1000, scale * 1000);
            foreach (var c in cases)
            {
                Language language = c.Language is null ? Language.Invalid : Language.FromString(c.Language);
                Assert.Equal(c.Found, OtLayoutInfo.GetFontExtents(font, Direction.LeftToRight, c.Script, language, out FontExtents e));
                Assert.Equal(c.Asc * scale, e.Ascender);
                Assert.Equal(c.Desc * scale, e.Descender);
                Assert.Equal(c.Gap * scale, e.LineGap);
            }
        }
    }
}
