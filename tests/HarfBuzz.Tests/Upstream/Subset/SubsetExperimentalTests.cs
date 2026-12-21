// Port of test/api/test-subset.c's HB_EXPERIMENTAL_API tests (hb_subset_input_to_string_or_fail and the raw CFF/CFF2
// charstring accessors), against the experimental API in SubsetExperimental.
#pragma warning disable HBEXP001
using HarfBuzz.Subset;
using Xunit;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream.Subset;

public sealed class SubsetExperimentalTests
{
    // From https://learn.microsoft.com/en-us/typography/opentype/spec/cff2
    private static readonly byte[] CFF2 =
    [
        0x02, 0x00, 0x05, 0x00, 0x07, 0xCF, 0x0C, 0x24, 0xC3, 0x11, 0x9B, 0x18, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x26, 0x00, 0x01, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x01, 0x00, 0x00, 0x00, 0x1C, 0x00, 0x01,
        0x00, 0x02, 0xC0, 0x00, 0xE0, 0x00, 0x00, 0x00, 0xC0, 0x00, 0xC0, 0x00, 0xE0, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x01, 0x01, 0x03, 0x05,
        0x20, 0x0A, 0x20, 0x0A, 0x00, 0x00, 0x00, 0x01, 0x01, 0x01, 0x05, 0xF7, 0x06, 0xDA, 0x12, 0x77,
        0x9F, 0xF8, 0x6C, 0x9D, 0xAE, 0x9A, 0xF4, 0x9A, 0x95, 0x9F, 0xB3, 0x9F, 0x8B, 0x8B, 0x8B, 0x8B,
        0x85, 0x9A, 0x8B, 0x8B, 0x97, 0x73, 0x8B, 0x8B, 0x8C, 0x80, 0x8B, 0x8B, 0x8B, 0x8D, 0x8B, 0x8B,
        0x8C, 0x8A, 0x8B, 0x8B, 0x97, 0x17, 0x06, 0xFB, 0x8E, 0x95, 0x86, 0x9D, 0x8B, 0x8B, 0x8D, 0x17,
        0x07, 0x77, 0x9F, 0xF8, 0x6D, 0x9D, 0xAD, 0x9A, 0xF3, 0x9A, 0x95, 0x9F, 0xB3, 0x9F, 0x08, 0xFB,
        0x8D, 0x95, 0x09, 0x1E, 0xA0, 0x37, 0x5F, 0x0C, 0x09, 0x8B, 0x0C, 0x0B, 0xC2, 0x6E, 0x9E, 0x8C,
        0x17, 0x0A, 0xDB, 0x57, 0xF7, 0x02, 0x8C, 0x17, 0x0B, 0xB3, 0x9A, 0x77, 0x9F, 0x82, 0x8A, 0x8D,
        0x17, 0x0C, 0x0C, 0xDB, 0x95, 0x57, 0xF7, 0x02, 0x85, 0x8B, 0x8D, 0x17, 0x0C, 0x0D, 0xF7, 0x06,
        0x13, 0x00, 0x00, 0x00, 0x01, 0x01, 0x01, 0x1B, 0xBD, 0xBD, 0xEF, 0x8C, 0x10, 0x8B, 0x15, 0xF8,
        0x88, 0x27, 0xFB, 0x5C, 0x8C, 0x10, 0x06, 0xF8, 0x88, 0x07, 0xFC, 0x88, 0xEF, 0xF7, 0x5C, 0x8C,
        0x10, 0x06,
    ];

    private static readonly byte[] CFF2_ONLY_CHARSTRINGS = [0x00, 0x00, 0x00, 0x02, 0x01, 0x01, 0x03, 0x05, 0x20, 0x0A, 0x20, 0x0A];

    private static readonly byte[] MaxpData = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02];

    private static Face Cff2Face(bool withMaxp)
    {
        Face builder = Face.CreateBuilder();
        builder.BuilderAddTable(new Tag(OtTagsT("CFF2")), CFF2);
        if (withMaxp) builder.BuilderAddTable(new Tag(OtTagsT("maxp")), MaxpData);
        return new Face(builder.ReferenceBlob());
    }

    private static uint OtTagsT(string s) => Tag.Create(s).Value;

    [Fact]
    public void test_subset_cff2_get_charstring_data()
    {
        Face face = Cff2Face(withMaxp: true);
        Assert.Equal(new byte[] { 0x20, 0x0A }, SubsetExperimental.Cff2GetCharstringData(face, 0).ToArray());
        Assert.Equal(new byte[] { 0x20, 0x0A }, SubsetExperimental.Cff2GetCharstringData(face, 1).ToArray());
        Assert.Equal(0, SubsetExperimental.Cff2GetCharstringData(face, 2).Length);
    }

    [Fact]
    public void test_subset_cff2_get_all_charstrings_data()
    {
        Face face = Cff2Face(withMaxp: true);
        Assert.Equal(CFF2_ONLY_CHARSTRINGS, SubsetExperimental.Cff2GetCharstringsIndex(face).ToArray());
    }

    [Fact]
    public void test_subset_cff2_get_charstring_data_no_cff()
    {
        Face face = new(Face.CreateBuilder().ReferenceBlob());
        Assert.Equal(0, SubsetExperimental.Cff2GetCharstringData(face, 0).Length);
    }

    [Fact]
    public void test_subset_cff2_get_charstring_data_invalid_cff2()
    {
        // The CFF2 is invalid: its CharStrings count does not match the glyph count (there is no maxp).
        Face face = Cff2Face(withMaxp: false);
        Assert.Equal(0, SubsetExperimental.Cff2GetCharstringData(face, 0).Length);
    }

    [Fact]
    public void test_subset_cff2_get_charstring_data_lifetime()
    {
        ReadOnlyMemory<byte> cs0 = SubsetExperimental.Cff2GetCharstringData(Cff2Face(withMaxp: true), 0);
        GC.Collect();
        Assert.Equal(new byte[] { 0x20, 0x0A }, cs0.ToArray());
    }

    [Fact]
    public void test_subset_cff_get_charstring_data_then_extents()
    {
        Face face = hb_test_open_font_file("fonts/SourceSansPro-Regular.otf");
        Face freshFace = hb_test_open_font_file("fonts/SourceSansPro-Regular.otf");
        Font font = hb_font_create(face);
        Font freshFont = hb_font_create(freshFace);
        const uint gid = 700;
        Assert.True(SubsetExperimental.CffGetCharstringData(face, gid).Length > 0);
        Assert.True(freshFont.TryGetGlyphExtents(gid, out GlyphExtents expected));
        Assert.True(font.TryGetGlyphExtents(gid, out GlyphExtents extents));
        Assert.Equal(expected, extents);
    }

    [Fact]
    public void test_subset_cff_get_charstring_data_then_glyph_name()
    {
        Face face = hb_test_open_font_file("fonts/cff1_expert.otf");
        Font font = hb_font_create(face);
        Assert.True(SubsetExperimental.CffGetCharstringData(face, 5).Length > 0);
        Assert.True(font.TryGetGlyphName(5, out string name));
        Assert.Equal("parenrightsuperior", name);
    }

    [Fact]
    public void test_subset_input_to_string()
    {
        Assert.Null(SubsetExperimental.InputToStringOrFail(null));

        Assert.Equal("", SubsetExperimental.InputToStringOrFail(new SubsetInput()));

        {
            SubsetInput input = new();
            foreach (uint u in (uint[])[0x41, 0x42, 0x43, 0x45, 0x61, 0x62, 0x63]) input.Unicodes.Add(u);
            Assert.Equal("--unicodes=41-43,45,61-63", SubsetExperimental.InputToStringOrFail(input));
        }
        {
            SubsetInput input = new();
            foreach (uint g in (uint[])[1, 2, 3, 5, 10, 11]) input.Glyphs.Add(g);
            input.Flags = SubsetFlags.NoHinting | SubsetFlags.RetainGids;
            Assert.Equal("--no-hinting --retain-gids --gids=1-3,5,10-11", SubsetExperimental.InputToStringOrFail(input));
        }
        {
            SubsetInput input = new();
            input.KeepEverything();
            Assert.Equal("--name-legacy --passthrough-tables --notdef-outline --glyph-names --no-prune-unicode-ranges --unicodes=* --gids=* --name-IDs=* --name-languages=* --layout-features=* --drop-tables-=*",
                SubsetExperimental.InputToStringOrFail(input));
        }
        {
            SubsetInput input = new();
            Set unicodes = input.GetSet(SubsetSets.Unicode);
            unicodes.Invert();
            foreach (uint u in (uint[])[0x20, 0x41, 0x42, 0x43]) unicodes.Remove(u);
            Set gids = input.GetSet(SubsetSets.GlyphIndex);
            gids.Invert();
            foreach (uint g in (uint[])[5, 6, 7]) gids.Remove(g);
            Set features = input.GetSet(SubsetSets.LayoutFeatureTag);
            features.Clear();
            features.Invert();
            features.Remove(OtTagsT("kern"));
            Assert.Equal("--unicodes=* --unicodes-=20,41-43 --gids=* --gids-=5-7 --layout-features=* --layout-features-=kern",
                SubsetExperimental.InputToStringOrFail(input));
        }
        {
            SubsetInput input = new();
            input.GetSet(SubsetSets.NameId).Clear();
            input.GetSet(SubsetSets.NameLangId).Clear();
            Assert.Equal("--name-IDs-=* --name-languages-=*", SubsetExperimental.InputToStringOrFail(input));
        }
        {
            SubsetInput input = new();
            Set features = input.GetSet(SubsetSets.LayoutFeatureTag);
            features.Clear();
            features.Add(OtTagsT("liga"));
            features.Add(OtTagsT("kern"));
            Set scripts = input.GetSet(SubsetSets.LayoutScriptTag);
            scripts.Clear();
            scripts.Add(OtTagsT("latn"));
            Set dropTables = input.GetSet(SubsetSets.DropTableTag);
            dropTables.Clear();
            dropTables.Add(OtTagsT("GSUB"));
            Assert.Equal("--layout-features=kern,liga --layout-scripts=latn --drop-tables=GSUB", SubsetExperimental.InputToStringOrFail(input));
        }
        {
            SubsetInput input = new();
            Set features = input.GetSet(SubsetSets.LayoutFeatureTag);
            features.Clear();
            // Tag with space, newline, and single-quote: 'a \n''
            features.Add(('a' << 24) | (' ' << 16) | ('\n' << 8) | '\'');
            Assert.Equal("--layout-features=a___", SubsetExperimental.InputToStringOrFail(input));
        }
        {
            SubsetInput input = new();
            Set dropTables = input.GetSet(SubsetSets.DropTableTag);
            dropTables.Clear();
            dropTables.Add(OtTagsT("cvt "));
            Set features = input.GetSet(SubsetSets.LayoutFeatureTag);
            features.Clear();
            features.Add(OtTagsT("    "));
            features.Add(OtTagsT("foo "));
            Assert.Equal("--layout-features=,foo --drop-tables=cvt", SubsetExperimental.InputToStringOrFail(input));
        }
    }

    // Beyond test-subset.c: the glyph map and axis locations (hb-subset-input.cc's _format_glyph_map_arg and
    // _format_axes_location_arg, with C's %g).
    [Fact]
    public void InputToStringGlyphMapAndVariations()
    {
        SubsetInput input = new();
        input.GlyphMap[5] = 2;
        input.GlyphMap[1] = 1;
        input.AxesLocation[OtTagsT("wght")] = new AxisRange(100, 400, 900);
        input.AxesLocation[OtTagsT("wdth")] = AxisRange.Pin(87.5f);
        input.AxesLocation[OtTagsT("opsz")] = new AxisRange(float.NaN, float.NaN, float.NaN);
        input.AxesLocation[OtTagsT("XTRA")] = new AxisRange(0.0001f, 1234567, 1e-5f);
        Assert.Equal("--gid-map=1:1,5:2 --variations=XTRA=0.0001:1.23457e+06:1e-05,opsz=drop,wdth=87.5,wght=100:400:900",
            SubsetExperimental.InputToStringOrFail(input));
    }
}
