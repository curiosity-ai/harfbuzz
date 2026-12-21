// Port of test/api/test-ot-name.c.
using System.Text;
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class OtNameTests
{
    private static readonly Face s_face = Face("fonts/cv01.otf");

    [Fact]
    public void test_ot_layout_feature_get_name_ids_and_characters()
    {
        Assert.True(OtLayoutInfo.LanguageFindFeature(s_face, OtLayoutInfo.GsubTableTag, 0, OtLayoutInfo.DefaultLanguageIndex, "cv01", out int featureIndex));
        Assert.True(OtLayoutInfo.TryGetFeatureNameIds(s_face, OtLayoutInfo.GsubTableTag, featureIndex, out FeatureNameIds ids));
        Assert.Equal((OtNameId)256, ids.LabelId);
        Assert.Equal((OtNameId)257, ids.TooltipId);
        Assert.Equal((OtNameId)258, ids.SampleId);
        Assert.Equal(2u, ids.NamedParameterCount);
        Assert.Equal((OtNameId)259, ids.FirstParamId);

        uint[] characters = new uint[100];
        Assert.Equal(2, OtLayoutInfo.GetFeatureCharacters(s_face, OtLayoutInfo.GsubTableTag, featureIndex, 0, characters, out int count));
        Assert.Equal(2, count);
        Assert.Equal(10u, characters[0]);
        Assert.Equal(24030u, characters[1]);

        characters[1] = 1234;
        Assert.Equal(2, OtLayoutInfo.GetFeatureCharacters(s_face, OtLayoutInfo.GsubTableTag, featureIndex, 1, characters, out count));
        Assert.Equal(1, count);
        Assert.Equal(24030u, characters[0]);
        Assert.Equal(1234u, characters[1]);
    }

    [Fact]
    public void test_ot_name()
    {
        ReadOnlySpan<OtNameEntry> entries = OtName.ListNames(s_face);
        Assert.Equal(12, entries.Length);
        OtNameId nameId = entries[3].NameId;
        Assert.Equal((OtNameId)3, nameId);
        Language lang = entries[3].Language;
        Assert.Equal("en", lang.ToString());

        // char text[10]: room for 9 bytes and the NUL.
        byte[] text = new byte[9];
        Assert.Equal(27, OtName.GetUtf8(s_face, nameId, lang, text, out int size));
        Assert.Equal(9, size);
        Assert.Equal("FontForge", Encoding.ASCII.GetString(text, 0, size));

        Assert.Equal(27, OtName.GetUtf8(s_face, nameId, Language.FromString("en_US"), text.AsSpan(0, size - 1), out size));
        Assert.Equal(8, size);
        Assert.Equal("FontForg", Encoding.ASCII.GetString(text, 0, size));

        Assert.Equal(0, OtName.GetUtf8(s_face, nameId, Language.FromString("fa_IR"), text, out size));
        Assert.Equal(0, size);
    }

    [Fact]
    public void Utf16AndUtf32AgreeWithTheString()
    {
        foreach (OtNameEntry entry in OtName.ListNames(s_face))
        {
            string s = OtName.GetString(s_face, entry.NameId, entry.Language)!;
            char[] utf16 = new char[s.Length];
            Assert.Equal(s.Length, OtName.GetUtf16(s_face, entry.NameId, entry.Language, utf16, out int n16));
            Assert.Equal(s, new string(utf16, 0, n16));
            uint[] utf32 = new uint[s.Length];
            int total = OtName.GetUtf32(s_face, entry.NameId, entry.Language, utf32, out int n32);
            Assert.Equal(s.EnumerateRunes().Count(), total);
            Assert.Equal(total, n32);
        }
    }
}
