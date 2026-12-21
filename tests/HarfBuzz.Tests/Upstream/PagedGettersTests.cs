// Port of test/api/test-paged-getters.c. A paged getter writes at most the output span's length,
// reports how many it wrote, and returns the total. C's "count with a NULL array" is an empty span
// here: nothing is written, the count comes back zero, and the total is unchanged. Each getter is
// called where it has something to return and where it has nothing; a span of the full size then
// receives every item.
using HarfBuzz.Shaping;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class PagedGettersTests
{
    private delegate int Paged<T>(Span<T> items, out int count);

    private static int Check<T>(Paged<T> getter)
    {
        int total = getter([], out int count);
        Assert.Equal(0, count);
        var all = new T[total + 1];
        Assert.Equal(total, getter(all, out count));
        Assert.Equal(total, count);
        return total;
    }

    private static void Populated<T>(Paged<T> getter) => Assert.True(Check(getter) > 0);

    private static void Empty<T>(Paged<T> getter) => Assert.Equal(0, Check(getter));

    private static readonly Face s_empty = hb_face_get_empty();
    private static readonly Font s_emptyFont = hb_font_get_empty();
    private const uint DesignComplexityType = 18;

    [Fact]
    public void test_paged_getters_aat_feature_types()
    {
        Face face = hb_test_open_font_file("fonts/aat-feat.ttf");
        Populated((Span<uint> s, out int c) => AatLayoutInfo.GetFeatureTypes(face, 0, s, out c));
        Empty((Span<uint> s, out int c) => AatLayoutInfo.GetFeatureTypes(s_empty, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_aat_selector_infos()
    {
        Face face = hb_test_open_font_file("fonts/aat-feat.ttf");
        int total = AatLayoutInfo.FeatureTypeGetSelectorInfos(face, DesignComplexityType, 0, [], out int count, out uint defaultIndex);
        Assert.True(total > 0);
        Assert.Equal(0, count);
        /* The other output is still filled in. */
        Assert.Equal(0u, defaultIndex);
        Populated((Span<AatFeatureSelectorInfo> s, out int c) => AatLayoutInfo.FeatureTypeGetSelectorInfos(face, DesignComplexityType, 0, s, out c, out _));
        Empty((Span<AatFeatureSelectorInfo> s, out int c) => AatLayoutInfo.FeatureTypeGetSelectorInfos(s_empty, DesignComplexityType, 0, s, out c, out _));
    }

    [Fact]
    public void test_paged_getters_face_table_tags()
    {
        Face face = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        Populated((Span<Tag> s, out int c) => face.GetTableTags(0, s, out c));
        Empty((Span<Tag> s, out int c) => s_empty.GetTableTags(0, s, out c));
    }

    [Fact]
    public void test_paged_getters_face_builder_table_tags()
    {
        Face face = Face.CreateBuilder();
        byte[] blob = "test"u8.ToArray();
        Empty((Span<Tag> s, out int c) => face.GetTableTags(0, s, out c));
        Assert.True(face.BuilderAddTable(Tag.Create('h', 'e', 'a', 'd'), blob));
        Assert.True(face.BuilderAddTable(Tag.Create('m', 'a', 'x', 'p'), blob));
        Populated((Span<Tag> s, out int c) => face.GetTableTags(0, s, out c));
    }

    [Fact]
    public void test_paged_getters_face_callback_table_tags()
    {
        // hb_face_set_get_table_tags_func: the C# face for tables takes its tag list up front.
        Face face = Face.CreateForTables(_ => ReadOnlyMemory<byte>.Empty, [Tag.Create("tag0"), Tag.Create("tag1")]);
        Populated((Span<Tag> s, out int c) => face.GetTableTags(0, s, out c));
    }

    [Fact]
    public void test_paged_getters_color_palette_colors()
    {
        Face face = hb_test_open_font_file("fonts/cpal-v0.ttf");
        Populated((Span<Color> s, out int c) => OtColor.GetPaletteColors(face, 0, 0, s, out c));
        Empty((Span<Color> s, out int c) => OtColor.GetPaletteColors(s_empty, 0, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_color_glyph_layers()
    {
        Face face = hb_test_open_font_file("fonts/cpal-v1.ttf");
        Populated((Span<ColorLayer> s, out int c) => OtColor.GetGlyphLayers(face, 2, 0, s, out c));
        Empty((Span<ColorLayer> s, out int c) => OtColor.GetGlyphLayers(s_empty, 2, 0, s, out c));
    }

    private struct CheckColorStops() : IPaintFuncs
    {
        public int Gradients;

        public void LinearGradient(ColorLine colorLine, float x0, float y0, float x1, float y1, float x2, float y2)
        {
            int total = colorLine.GetColorStops(0, [], out int count);
            Assert.True(total > 0);
            Assert.Equal(0, count);
            Span<ColorStop> all = new ColorStop[total + 1];
            Assert.Equal(total, colorLine.GetColorStops(0, all, out count));
            Assert.Equal(total, count);
            Gradients++;
        }

        public readonly void PushTransform(float xx, float yx, float xy, float yy, float dx, float dy) { }
        public readonly void PopTransform() { }
        public readonly bool ColorGlyph(uint glyph, Font font) => false;
        public readonly void PushClipGlyph(uint glyph, Font font) { }
        public readonly void PushClipRectangle(float xMin, float yMin, float xMax, float yMax) { }
        public readonly void PopClip() { }
        public readonly void Color(bool isForeground, Color color) { }
        public readonly bool Image(ReadOnlySpan<byte> data, uint width, uint height, Tag format, float slant, GlyphExtents? extents) => false;
        public readonly void RadialGradient(ColorLine colorLine, float x0, float y0, float r0, float x1, float y1, float r1) { }
        public readonly void SweepGradient(ColorLine colorLine, float x0, float y0, float startAngle, float endAngle) { }
        public readonly void PushGroup() { }
        public readonly void PopGroup(CompositeMode mode) { }
        public readonly bool CustomPaletteColor(uint colorIndex, out Color color)
        {
            color = default;
            return false;
        }
    }

    [Fact]
    public void test_paged_getters_color_line_color_stops()
    {
        Face face = hb_test_open_font_file("fonts/noto_handwriting-cff2_colr_1.otf");
        Font font = hb_font_create(face);
        var funcs = new CheckColorStops();
        font.PaintGlyph(10, ref funcs, 0, Color.Black);
        Assert.True(funcs.Gradients > 0);
    }

    [Fact]
    public void test_paged_getters_color_line_callback_color_stops()
    {
        // A caller-made color line (C: its own get_color_stops callback).
        ReadOnlySpan<ColorStop> stops = [new(0, false, Color.Black), new(1, false, Color.Black)];
        var line = new ColorLine(stops, PaintExtend.Pad);
        Assert.Equal(2, line.GetColorStops(0, [], out int count));
        Assert.Equal(0, count);
        Span<ColorStop> all = new ColorStop[3];
        Assert.Equal(2, line.GetColorStops(0, all, out count));
        Assert.Equal(2, count);
        Assert.Equal(1f, all[1].Offset);
    }

    [Fact]
    public void test_paged_getters_var_axis_infos()
    {
        Face face = hb_test_open_font_file("fonts/AdobeVFPrototype.abc.otf");
        Populated((Span<OtVarAxisInfo> s, out int c) => OtVar.GetAxisInfos(face, 0, s, out c));
        Empty((Span<OtVarAxisInfo> s, out int c) => OtVar.GetAxisInfos(s_empty, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_var_named_instance_design_coords()
    {
        Face face = hb_test_open_font_file("fonts/AdobeVFPrototype.abc.otf");
        Populated((Span<float> s, out int c) => OtVar.GetNamedInstanceDesignCoords(face, 0, s, out c));
        Empty((Span<float> s, out int c) => OtVar.GetNamedInstanceDesignCoords(s_empty, 0, s, out c));
    }

    /* Returns nothing, and has two count/array pairs: each is on its own. */
    [Fact]
    public void test_paged_getters_tags_from_script_and_language()
    {
        Script script = Script.Devanagari;
        Language language = Language.FromString("en");
        Span<Tag> scriptTags = new Tag[OtLayoutInfo.MaxTagsPerScript];
        Span<Tag> languageTags = new Tag[OtLayoutInfo.MaxTagsPerLanguage];

        OtLayoutInfo.TagsFromScriptAndLanguage(script, language, scriptTags, out int scriptCount, languageTags, out int languageCount);
        Assert.Equal(3, scriptCount);
        Assert.Equal(1, languageCount);

        OtLayoutInfo.TagsFromScriptAndLanguage(script, language, [], out scriptCount, [], out languageCount);
        Assert.Equal(0, scriptCount);
        Assert.Equal(0, languageCount);

        languageTags[0] = default;
        OtLayoutInfo.TagsFromScriptAndLanguage(script, language, [], out scriptCount, languageTags, out languageCount);
        Assert.Equal(0, scriptCount);
        Assert.Equal(1, languageCount);
        Assert.Equal(Tag.Create("ENG "), languageTags[0]);

        scriptTags[0] = default;
        OtLayoutInfo.TagsFromScriptAndLanguage(script, language, scriptTags, out scriptCount, [], out languageCount);
        Assert.Equal(3, scriptCount);
        Assert.Equal(Tag.Create("dev3"), scriptTags[0]);
        Assert.Equal(0, languageCount);

        /* Tags given in private-use subtags. */
        OtLayoutInfo.TagsFromScriptAndLanguage(script, Language.FromString("x-hbscabcd-hbotefgh"), [], out scriptCount, [], out languageCount);
        Assert.Equal(0, scriptCount);
        Assert.Equal(0, languageCount);

        /* Nothing to return. */
        OtLayoutInfo.TagsFromScriptAndLanguage(Script.Invalid, Language.Invalid, [], out scriptCount, [], out languageCount);
        Assert.Equal(0, scriptCount);
        Assert.Equal(0, languageCount);
    }

    private const string Nastaliq = "fonts/NotoNastaliqUrdu-Regular.ttf";

    [Fact]
    public void test_paged_getters_layout_attach_points()
    {
        Face face = hb_test_open_font_file(Nastaliq);
        Populated((Span<uint> s, out int c) => OtLayoutInfo.GetAttachPoints(face, 15, 0, s, out c));
        Empty((Span<uint> s, out int c) => OtLayoutInfo.GetAttachPoints(s_empty, 15, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_ligature_carets()
    {
        Font font = hb_font_create(hb_test_open_font_file(Nastaliq));
        Populated((Span<int> s, out int c) => OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, 1020, 0, s, out c));
        Empty((Span<int> s, out int c) => OtLayoutInfo.GetLigatureCarets(s_emptyFont, Direction.LeftToRight, 1020, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_script_tags()
    {
        Face face = hb_test_open_font_file(Nastaliq);
        Populated((Span<Tag> s, out int c) => OtLayoutInfo.GetScriptTags(face, HB_OT_TAG_GSUB, 0, s, out c));
        Empty((Span<Tag> s, out int c) => OtLayoutInfo.GetScriptTags(s_empty, HB_OT_TAG_GSUB, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_feature_tags()
    {
        Face face = hb_test_open_font_file(Nastaliq);
        Populated((Span<Tag> s, out int c) => OtLayoutInfo.GetFeatureTags(face, HB_OT_TAG_GSUB, 0, s, out c));
        Empty((Span<Tag> s, out int c) => OtLayoutInfo.GetFeatureTags(s_empty, HB_OT_TAG_GSUB, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_language_tags()
    {
        Face face = hb_test_open_font_file(Nastaliq);
        Populated((Span<Tag> s, out int c) => OtLayoutInfo.GetLanguageTags(face, HB_OT_TAG_GSUB, 0, 0, s, out c));
        Empty((Span<Tag> s, out int c) => OtLayoutInfo.GetLanguageTags(s_empty, HB_OT_TAG_GSUB, 0, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_language_feature_indexes()
    {
        Face face = hb_test_open_font_file(Nastaliq);
        const int dflt = OtLayoutInfo.DefaultLanguageIndex;
        Populated((Span<int> s, out int c) => OtLayoutInfo.GetFeatureIndexes(face, HB_OT_TAG_GSUB, 0, dflt, 0, s, out c));
        Empty((Span<int> s, out int c) => OtLayoutInfo.GetFeatureIndexes(s_empty, HB_OT_TAG_GSUB, 0, dflt, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_language_feature_tags()
    {
        Face face = hb_test_open_font_file(Nastaliq);
        const int dflt = OtLayoutInfo.DefaultLanguageIndex;
        Populated((Span<Tag> s, out int c) => OtLayoutInfo.GetFeatureTags(face, HB_OT_TAG_GSUB, 0, dflt, 0, s, out c));
        Empty((Span<Tag> s, out int c) => OtLayoutInfo.GetFeatureTags(s_empty, HB_OT_TAG_GSUB, 0, dflt, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_feature_lookups()
    {
        Face face = hb_test_open_font_file(Nastaliq);
        Populated((Span<int> s, out int c) => OtLayoutInfo.GetFeatureLookups(face, HB_OT_TAG_GSUB, 0, 0, s, out c));
        Empty((Span<int> s, out int c) => OtLayoutInfo.GetFeatureLookups(s_empty, HB_OT_TAG_GSUB, 0, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_feature_with_variations_lookups()
    {
        Face face = hb_test_open_font_file("fonts/feature-variation-conditions.ttf");
        /* The first FeatureVariations record replaces the first feature. */
        Populated((Span<int> s, out int c) => OtLayoutInfo.GetFeatureWithVariationsLookups(face, HB_OT_TAG_GSUB, 0, 0, 0, s, out c));
        Populated((Span<int> s, out int c) => OtLayoutInfo.GetFeatureWithVariationsLookups(face, HB_OT_TAG_GSUB, 0, OtLayoutInfo.NoVariationsIndex, 0, s, out c));
        Empty((Span<int> s, out int c) => OtLayoutInfo.GetFeatureWithVariationsLookups(s_empty, HB_OT_TAG_GSUB, 0, 0, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_glyph_alternates()
    {
        Face face = hb_test_open_font_file("fonts/SourceSansPro-Regular.otf");
        /* An AlternateSubst lookup, and a SingleSubst one. */
        Populated((Span<uint> s, out int c) => OtLayoutInfo.GetGlyphAlternates(face, 1, 1091, 0, s, out c));
        Populated((Span<uint> s, out int c) => OtLayoutInfo.GetGlyphAlternates(face, 0, 54, 0, s, out c));
        Empty((Span<uint> s, out int c) => OtLayoutInfo.GetGlyphAlternates(face, 1, 0, 0, s, out c));
        Empty((Span<uint> s, out int c) => OtLayoutInfo.GetGlyphAlternates(s_empty, 1, 1091, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_feature_characters()
    {
        Face face = hb_test_open_font_file("fonts/cv01.otf");
        Assert.True(OtLayoutInfo.LanguageFindFeature(face, HB_OT_TAG_GSUB, 0, OtLayoutInfo.DefaultLanguageIndex, Tag.Create("cv01"), out int featureIndex));
        Populated((Span<uint> s, out int c) => OtLayoutInfo.GetFeatureCharacters(face, HB_OT_TAG_GSUB, featureIndex, 0, s, out c));
        Empty((Span<uint> s, out int c) => OtLayoutInfo.GetFeatureCharacters(s_empty, HB_OT_TAG_GSUB, featureIndex, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_layout_extender_glyphs()
    {
        Face face = hb_test_open_font_file("fonts/jstf.ttf");
        Populated((Span<uint> s, out int c) => OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 0, s, out c));
        Empty((Span<uint> s, out int c) => OtLayoutInfo.GetExtenderGlyphs(s_empty, Script.Arabic, Language.Invalid, 0, s, out c));
    }

    private static uint GlyphNamed(Font font, string name)
    {
        Assert.True(font.TryGetGlyphFromName(name, out uint glyph));
        return glyph;
    }

    [Fact]
    public void test_paged_getters_math_glyph_kernings()
    {
        Font font = hb_font_create(hb_test_open_font_file("fonts/MathTestFontFull.otf"));
        uint glyph = GlyphNamed(font, "I");
        Populated((Span<MathKernEntry> s, out int c) => OtMath.GetGlyphKernings(font, glyph, MathKern.TopRight, 0, s, out c));
        Empty((Span<MathKernEntry> s, out int c) => OtMath.GetGlyphKernings(s_emptyFont, glyph, MathKern.TopRight, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_math_glyph_variants()
    {
        Font font = hb_font_create(hb_test_open_font_file("fonts/MathTestFontFull.otf"));
        uint glyph = GlyphNamed(font, "arrowup");
        Populated((Span<MathGlyphVariant> s, out int c) => OtMath.GetGlyphVariants(font, glyph, Direction.BottomToTop, 0, s, out c));
        Empty((Span<MathGlyphVariant> s, out int c) => OtMath.GetGlyphVariants(s_emptyFont, glyph, Direction.BottomToTop, 0, s, out c));
    }

    [Fact]
    public void test_paged_getters_math_glyph_assembly()
    {
        Font font = hb_font_create(hb_test_open_font_file("fonts/MathTestFontFull.otf"));
        uint glyph = GlyphNamed(font, "arrowup");
        int total = OtMath.GetGlyphAssembly(font, glyph, Direction.BottomToTop, 0, [], out int count, out int expectedItalicsCorrection);
        Assert.True(total > 0);
        Assert.NotEqual(0, expectedItalicsCorrection);
        Assert.Equal(0, count);
        Populated((Span<MathGlyphPart> s, out int c) => OtMath.GetGlyphAssembly(font, glyph, Direction.BottomToTop, 0, s, out c, out int italics));
        /* The other output is still filled in. */
        OtMath.GetGlyphAssembly(font, glyph, Direction.BottomToTop, 0, [], out _, out int italicsCorrection);
        Assert.Equal(expectedItalicsCorrection, italicsCorrection);
        Empty((Span<MathGlyphPart> s, out int c) => OtMath.GetGlyphAssembly(s_emptyFont, glyph, Direction.BottomToTop, 0, s, out c, out _));
    }

    [Fact]
    public void test_paged_getters_meta_entry_tags()
    {
        Face face = hb_test_open_font_file("fonts/meta.ttf");
        Populated((Span<OtMetaTag> s, out int c) => OtMeta.GetEntryTags(face, 0, s, out c));
        Empty((Span<OtMetaTag> s, out int c) => OtMeta.GetEntryTags(s_empty, 0, s, out c));
    }

    /* The span is the text buffer (with room for a NUL), and the return value the full length of the name. */
    [Fact]
    public void test_paged_getters_name_utf8()
    {
        Face face = hb_test_open_font_file("fonts/cv01.otf");
        Language language = Language.FromString("en");
        Populated((Span<byte> s, out int c) => OtName.GetUtf8(face, OtNameId.FontFamily, language, s, out c));
        Empty((Span<byte> s, out int c) => OtName.GetUtf8(s_empty, OtNameId.FontFamily, language, s, out c));
    }

    [Fact]
    public void test_paged_getters_name_utf16()
    {
        Face face = hb_test_open_font_file("fonts/cv01.otf");
        Language language = Language.FromString("en");
        Populated((Span<char> s, out int c) => OtName.GetUtf16(face, OtNameId.FontFamily, language, s, out c));
        Empty((Span<char> s, out int c) => OtName.GetUtf16(s_empty, OtNameId.FontFamily, language, s, out c));
    }

    [Fact]
    public void test_paged_getters_name_utf32()
    {
        Face face = hb_test_open_font_file("fonts/cv01.otf");
        Language language = Language.FromString("en");
        Populated((Span<uint> s, out int c) => OtName.GetUtf32(face, OtNameId.FontFamily, language, s, out c));
        Empty((Span<uint> s, out int c) => OtName.GetUtf32(s_empty, OtNameId.FontFamily, language, s, out c));
    }

    [Fact]
    public void test_paged_getters_shape_plan_feature_tags()
    {
        Face face = hb_test_open_font_file("fonts/NotoSans-Bold.ttf");
        SegmentProperties props = default;
        props = props with { Script = Script.Arabic, Direction = Direction.RightToLeft };
        ShapePlan plan = ShapePlan.Create(face, props);
        Populated((Span<Tag> s, out int c) => plan.GetFeatureTags(0, s, out c));
        Empty((Span<Tag> s, out int c) => ShapePlan.Empty.GetFeatureTags(0, s, out c));
    }
}
