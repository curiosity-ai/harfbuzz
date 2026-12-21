// Port of test/api/test-ot-nullable-output.c: the paged list getters with an empty output span
// (C: a NULL array with a non-NULL count) return the total and write nothing.
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class OtNullableOutputTests
{
    [Fact]
    public void test_nullable_output_cpal_colors()
    {
        Face face = hb_test_open_font_file("fonts/cpal-v0.ttf");
        Assert.Equal(2, OtColor.GetPaletteColors(face, 0, 0, [], out int count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_colr_layers()
    {
        Face face = hb_test_open_font_file("fonts/cpal-v1.ttf");
        Assert.Equal(2, OtColor.GetGlyphLayers(face, 2, 0, [], out int count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_meta_entries()
    {
        Face face = hb_test_open_font_file("fonts/meta.ttf");
        Assert.True(OtMeta.GetEntryTags(face, 0, [], out int count) > 0);
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_aat_feature_types()
    {
        Face face = hb_test_open_font_file("fonts/aat-feat.ttf");
        Assert.Equal(11, AatLayoutInfo.GetFeatureTypes(face, 0, [], out int count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_aat_selector_infos()
    {
        Face face = hb_test_open_font_file("fonts/aat-feat.ttf");
        const uint HB_AAT_LAYOUT_FEATURE_TYPE_DESIGN_COMPLEXITY_TYPE = 18;
        Assert.Equal(4, AatLayoutInfo.FeatureTypeGetSelectorInfos(face, HB_AAT_LAYOUT_FEATURE_TYPE_DESIGN_COMPLEXITY_TYPE, 0, [], out int count, out _));
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_cv_characters()
    {
        Face face = hb_test_open_font_file("fonts/cv01.otf");
        Assert.True(OtLayoutInfo.LanguageFindFeature(face, HB_OT_TAG_GSUB, 0, OtLayoutInfo.DefaultLanguageIndex, Tag.Create("cv01"), out int featureIndex));
        Assert.Equal(2, OtLayoutInfo.GetFeatureCharacters(face, HB_OT_TAG_GSUB, featureIndex, 0, [], out int count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_gsub_alternates()
    {
        Face face = hb_test_open_font_file("fonts/SourceSansPro-Regular.otf");
        Assert.Equal(7, OtLayoutInfo.GetGlyphAlternates(face, 1, 1091, 0, [], out int count));
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_table_tags()
    {
        Face face = hb_test_open_font_file("fonts/cpal-v0.ttf");
        Assert.True(face.GetTableTags(0, [], out int count) > 0);
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_var_axis_infos()
    {
        Face face = hb_test_open_font_file("fonts/AdobeVFPrototype.abc.otf");
        Assert.True(OtVar.GetAxisInfos(face, 0, [], out int count) > 0);
        Assert.Equal(0, count);
    }

    [Fact]
    public void test_nullable_output_math_kernings()
    {
        Face face = hb_test_open_font_file("fonts/MathTestFontFull.otf");
        Font font = hb_font_create(face);
        Assert.True(font.TryGetGlyphFromName("I", out uint glyph));
        Assert.Equal(10, OtMath.GetGlyphKernings(font, glyph, MathKern.TopRight, 0, [], out int count));
        Assert.Equal(0, count);
    }
}
