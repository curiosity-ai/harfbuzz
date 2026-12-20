// Port of test/api/test-ot-tag.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtTagTests
{
    /* Unit tests for hb-ot-tag.h */


    /* https://docs.microsoft.com/en-us/typography/opentype/spec/scripttags */

    
    private static Tag Tg(string s) => Tag.FromString(s);

    private static void test_simple_tags(string s, Script script)
    {
        Span<Tag> t = stackalloc Tag[2];
        OtLayoutInfo.TagsFromScriptAndLanguage(script, Language.Invalid, t, out int count, [], out _);
        Assert.Equal(count != 0 ? t[0] : Tg("DFLT"), Tg(s));
        Assert.Equal(script, OtLayoutInfo.TagToScript(Tg(s)));
    }

    private static void test_script_tags_from_language(string s, string langS, Script script)
    {
        Span<Tag> t = stackalloc Tag[1];
        OtLayoutInfo.TagsFromScriptAndLanguage(script, Language.FromString(langS), t, out int count, [], out _);
        if (count != 0)
        {
            Assert.Equal(1, count);
            Assert.Equal(Tg(s), t[0]);
        }
    }

    private static void test_indic_tags(string s1, string s2, string s3, Script script)
    {
        Span<Tag> t = stackalloc Tag[3];
        OtLayoutInfo.TagsFromScriptAndLanguage(script, Language.Invalid, t, out int count, [], out _);
        Assert.Equal(3, count);
        Assert.Equal(Tg(s1), t[0]);
        Assert.Equal(Tg(s2), t[1]);
        Assert.Equal(Tg(s3), t[2]);
        Assert.Equal(script, OtLayoutInfo.TagToScript(Tg(s1)));
        Assert.Equal(script, OtLayoutInfo.TagToScript(Tg(s2)));
        Assert.Equal(script, OtLayoutInfo.TagToScript(Tg(s3)));
    }

    private static void test_tag_from_language(string tagS, string langS)
    {
        Span<Tag> t = stackalloc Tag[1];
        OtLayoutInfo.TagsFromScriptAndLanguage(Script.Invalid, Language.FromString(langS), [], out _, t, out int count);
        Assert.Equal(Tg(tagS), count != 0 ? t[0] : Tg("dflt"));
    }

    private static void test_language_two_way(string tagS, string langS)
    {
        test_tag_from_language(tagS, langS);
        test_tag_to_language(tagS, langS);
    }

    private static void test_tag_to_language(string tagS, string? langS) =>
        Assert.Equal(Language.FromString(langS), OtLayoutInfo.TagToLanguage(Tg(tagS)));

    private static void test_tags_to_script_and_language(string scriptTagS, string langTagS, string scriptS, string? langS)
    {
        (Script script, Language lang) = OtLayoutInfo.TagsToScriptAndLanguage(Tg(scriptTagS), Tg(langTagS));
        Assert.Equal(Tg(scriptS).Value, script.Tag);
        Assert.Equal(langS, lang.Value);
    }

    private static void test_tags(Script script, string? langS, uint scriptCount, uint languageCount, uint expectedScriptCount, uint expectedLanguageCount, params string[] expected)
    {
        Tag[] scriptTags = new Tag[scriptCount];
        Tag[] languageTags = new Tag[languageCount];
        OtLayoutInfo.TagsFromScriptAndLanguage(script, Language.FromString(langS), scriptTags, out int sc, languageTags, out int lc);
        Assert.Equal(expectedScriptCount, (uint)sc);
        Assert.Equal(expectedLanguageCount, (uint)lc);
        for (int i = 0; i < sc + lc; i++)
        {
            Assert.Equal(Tg(expected[i]), i < sc ? scriptTags[i] : languageTags[i - sc]);
        }
    }



    [Fact]
        public void test_ot_tag_script_degenerate(){
      uint[] t = new uint[2];
      uint count = 2;
      Script hrkt = hb_script_from_string ("Hrkt", -1);

      g_assert_cmphex (HB_TAG_CHAR4 ("DFLT"), "==", HB_OT_TAG_DEFAULT_SCRIPT);

      /* HIRAGANA, KATAKANA, and their collective ISO 15924 script all map to 'kana' */
      test_simple_tags ("kana", Script.Katakana);

      hb_ot_tags_from_script_and_language (Script.Hiragana,
    				       HB_LANGUAGE_INVALID,
    				       ref count, t, null, null);

      g_assert_cmpuint (count, "==", 1);
      g_assert_cmphex (t[0], "==", HB_TAG_CHAR4 ("kana"));

      count = 2;
      hb_ot_tags_from_script_and_language (hrkt,
    				       HB_LANGUAGE_INVALID,
    				       ref count, t, null, null);

      g_assert_cmpuint (count, "==", 1);
      g_assert_cmphex (t[0], "==", HB_TAG_CHAR4 ("kana"));
      g_assert_cmphex (hb_ot_tag_to_script (HB_TAG_CHAR4 ("kana")), "==", Script.Katakana);

      test_simple_tags ("DFLT", Script.Invalid);

      /* Spaces are replaced */
      g_assert_cmphex (hb_ot_tag_to_script (HB_TAG_CHAR4 ("be  ")), "==", hb_script_from_string ("Beee", -1));
    }

    [Fact]
        public void test_ot_tag_script_simple(){
      /* Arbitrary non-existent script */
      test_simple_tags ("wwyz", hb_script_from_string ("wWyZ", -1));

      /* These we don't really care about */
      test_simple_tags ("zyyy", Script.Common);
      test_simple_tags ("zinh", Script.Inherited);
      test_simple_tags ("zzzz", Script.Unknown);

      test_simple_tags ("arab", Script.Arabic);
      test_simple_tags ("copt", Script.Coptic);
      test_simple_tags ("kana", Script.Katakana);
      test_simple_tags ("latn", Script.Latin);

      test_simple_tags ("math", Script.Math);

      /* These are trickier since their OT script tags have space. */
      test_simple_tags ("lao ", Script.Lao);
      test_simple_tags ("yi  ", Script.Yi);
      /* Unicode-5.0 additions */
      test_simple_tags ("nko ", Script.Nko);
      /* Unicode-5.1 additions */
      test_simple_tags ("vai ", Script.Vai);

      /* https://docs.microsoft.com/en-us/typography/opentype/spec/scripttags */

      /* Unicode-5.2 additions */
      test_simple_tags ("mtei", Script.MeeteiMayek);
      /* Unicode-6.0 additions */
      test_simple_tags ("mand", Script.Mandaic);
    }

    [Fact]
        public void test_ot_tag_script_from_language(){
      test_script_tags_from_language (null, null, Script.Invalid);
      test_script_tags_from_language (null, "en", Script.Invalid);
      test_script_tags_from_language ("copt", "en", Script.Coptic);
      test_script_tags_from_language (null, "x-hbsc", Script.Invalid);
      test_script_tags_from_language ("copt", "x-hbsc", Script.Coptic);
      test_script_tags_from_language (null, "x-hbsc-", Script.Invalid);
      test_script_tags_from_language (null, "x-hbsc-1", Script.Invalid);
      test_script_tags_from_language (null, "x-hbsc-1a", Script.Invalid);
      test_script_tags_from_language (null, "x-hbsc-1a2b3c4x", Script.Invalid);
      test_script_tags_from_language ("2lon", "x-hbsc-326c6f6e67", Script.Invalid);
      test_script_tags_from_language ("abc ", "x-hbscabc", Script.Invalid);
      test_script_tags_from_language ("deva", "x-hbscdeva", Script.Invalid);
      test_script_tags_from_language ("dev2", "x-hbscdev2", Script.Invalid);
      test_script_tags_from_language ("dev3", "x-hbscdev3", Script.Invalid);
      test_script_tags_from_language ("dev3", "x-hbsc-64657633", Script.Invalid);
      test_script_tags_from_language ("copt", "x-hbotpap0-hbsccopt", Script.Invalid);
      test_script_tags_from_language (null, "en-x-hbsc", Script.Invalid);
      test_script_tags_from_language ("copt", "en-x-hbsc", Script.Coptic);
      test_script_tags_from_language ("abc ", "en-x-hbscabc", Script.Invalid);
      test_script_tags_from_language ("deva", "en-x-hbscdeva", Script.Invalid);
      test_script_tags_from_language ("dev2", "en-x-hbscdev2", Script.Invalid);
      test_script_tags_from_language ("dev3", "en-x-hbscdev3", Script.Invalid);
      test_script_tags_from_language ("dev3", "en-x-hbsc-64657633", Script.Invalid);
      test_script_tags_from_language ("copt", "en-x-hbotpap0-hbsccopt", Script.Invalid);
    }

    [Fact]
        public void test_ot_tag_script_indic(){
      test_indic_tags ("bng3", "bng2", "beng", Script.Bengali);
      test_indic_tags ("dev3", "dev2", "deva", Script.Devanagari);
      test_indic_tags ("gjr3", "gjr2", "gujr", Script.Gujarati);
      test_indic_tags ("gur3", "gur2", "guru", Script.Gurmukhi);
      test_indic_tags ("knd3", "knd2", "knda", Script.Kannada);
      test_indic_tags ("mlm3", "mlm2", "mlym", Script.Malayalam);
      test_indic_tags ("ory3", "ory2", "orya", Script.Oriya);
      test_indic_tags ("tml3", "tml2", "taml", Script.Tamil);
      test_indic_tags ("tel3", "tel2", "telu", Script.Telugu);
    }



    /* https://docs.microsoft.com/en-us/typography/opentype/spec/languagetags */





    [Fact]
        public void test_ot_tags_to_script_and_language(){
      test_tags_to_script_and_language ("DFLT", "ENG", "", "en-x-hbsc-44464c54");
      test_tags_to_script_and_language ("latn", "ENG", "Latn", "en");
      test_tags_to_script_and_language ("deva", "MAR", "Deva", "mr-x-hbsc-64657661");
      test_tags_to_script_and_language ("dev2", "MAR", "Deva", "mr-x-hbsc-64657632");
      test_tags_to_script_and_language ("dev3", "MAR", "Deva", "mr");
      test_tags_to_script_and_language ("qaa", "QTZ0", "Qaaa", "x-hbot-51545a30-hbsc-71616120");
      /* Default language tag maps to a null language; the script-suffix path
       * must not dereference it. */
      test_tags_to_script_and_language ("DFLT", "dflt", "", null);
    }

    [Fact]
        public void test_ot_tag_language(){
      g_assert_cmphex (HB_TAG_CHAR4 ("dflt"), "==", HB_OT_TAG_DEFAULT_LANGUAGE);
      test_language_two_way ("dflt", null);

      test_language_two_way ("ALT", "alt");

      test_language_two_way ("ARA", "ar");

      test_language_two_way ("AZE", "az");
      test_tag_from_language ("AZE", "az-ir");
      test_tag_from_language ("AZE", "az-az");

      test_language_two_way ("ENG", "en");
      test_tag_from_language ("ENG", "en_US");

      test_language_two_way ("CJA", "cja-x-hbot-434a4120"); /* Western Cham */
      test_language_two_way ("CJM", "cjm-x-hbot-434a4d20"); /* Eastern Cham */
      test_tag_from_language ("CJM", "cjm");
      test_language_two_way ("EVN", "eve");

      test_language_two_way ("HAL", "cfm"); /* BCP47 and current ISO639-3 code for Halam/Falam Chin */
      test_tag_from_language ("HAL", "flm"); /* Retired ISO639-3 code for Halam/Falam Chin */

      test_language_two_way ("HYE0", "hy");
      test_language_two_way ("HYE", "hyw");

      test_tag_from_language ("QIN", "bgr"); /* Bawm Chin */
      test_tag_from_language ("QIN", "cbl"); /* Bualkhaw Chin */
      test_tag_from_language ("QIN", "cka"); /* Khumi Awa Chin */
      test_tag_from_language ("QIN", "cmr"); /* Mro-Khimi Chin */
      test_tag_from_language ("QIN", "cnb"); /* Chinbon Chin */
      test_tag_from_language ("QIN", "cnh"); /* Hakha Chin */
      test_tag_from_language ("QIN", "cnk"); /* Khumi Chin */
      test_tag_from_language ("QIN", "cnw"); /* Ngawn Chin */
      test_tag_from_language ("QIN", "csh"); /* Asho Chin */
      test_tag_from_language ("QIN", "csy"); /* Siyin Chin */
      test_tag_from_language ("QIN", "ctd"); /* Tedim Chin */
      test_tag_from_language ("QIN", "czt"); /* Zotung Chin */
      test_tag_from_language ("QIN", "dao"); /* Daai Chin */
      test_tag_from_language ("QIN", "hlt"); /* Matu Chin */
      test_tag_from_language ("QIN", "mrh"); /* Mara Chin */
      test_tag_from_language ("QIN", "pck"); /* Paite Chin */
      test_tag_from_language ("QIN", "sez"); /* Senthang Chin */
      test_tag_from_language ("QIN", "tcp"); /* Tawr Chin */
      test_tag_from_language ("QIN", "tcz"); /* Thado Chin */
      test_tag_from_language ("QIN", "yos"); /* Yos, deprecated by IANA in favor of Zou [zom] */
      test_tag_from_language ("QIN", "zom"); /* Zou */
      test_tag_to_language ("QIN", "bgr");   /* no single BCP47 tag for Chin; picking Bawm Chin */

      test_language_two_way ("FAR", "fa");
      test_tag_from_language ("FAR", "fa_IR");

      test_language_two_way ("MNK", "man"); /* Mandingo [macrolanguage] */

      test_language_two_way ("SWA", "aii"); /* Swadaya Aramaic */

      test_language_two_way ("SYR", "syr"); /* Syriac [macrolanguage] */
      test_tag_from_language ("SYR", "amw"); /* Western Neo-Aramaic */
      test_tag_from_language ("SYR", "cld"); /* Chaldean Neo-Aramaic */
      test_tag_from_language ("SYR", "syc"); /* Classical Syriac */

      test_language_two_way ("TUA", "tru"); /* Turoyo Aramaic */

      test_tag_from_language ("ZHS", "zh"); /* Chinese */
      test_tag_from_language ("ZHS", "zh-cn"); /* Chinese (China) */
      test_tag_from_language ("ZHS", "zh-sg"); /* Chinese (Singapore) */
      test_tag_from_language ("ZHTM", "zh-mo"); /* Chinese (Macao) */
      test_tag_from_language ("ZHTM", "zh-hant-mo"); /* Chinese (Macao) */
      test_tag_from_language ("ZHS", "zh-hans-mo"); /* Chinese (Simplified, Macao) */
      test_language_two_way ("ZHH", "zh-HK"); /* Chinese (Hong Kong) */
      test_tag_from_language ("ZHH", "zH-HanT-hK"); /* Chinese (Hong Kong) */
      test_tag_from_language ("ZHS", "zH-HanS-hK"); /* Chinese (Simplified, Hong Kong) */
      test_tag_from_language ("ZHT", "zh-tw"); /* Chinese (Taiwan) */
      test_language_two_way ("ZHS", "zh-Hans"); /* Chinese (Simplified) */
      test_language_two_way ("ZHT", "zh-Hant"); /* Chinese (Traditional) */
      test_tag_from_language ("ZHS", "zh-xx"); /* Chinese (Other) */

      test_tag_from_language ("ZHS", "zh-Hans-TW");

      test_tag_from_language ("ZHH", "yue");
      test_tag_from_language ("ZHH", "yue-Hant");
      test_tag_from_language ("ZHS", "yue-Hans");

      test_language_two_way ("ABC", "abc-x-hbot-41424320");
      test_language_two_way ("ABCD", "x-hbot-41424344");
      test_tag_from_language ("ABC", "asdf-asdf-wer-x-hbotabc-zxc");
      test_tag_from_language ("ABC", "asdf-asdf-wer-x-hbotabc");
      test_tag_from_language ("ABCD", "asdf-asdf-wer-x-hbotabcd");
      test_tag_from_language ("ABC", "asdf-asdf-wer-x-hbot-41424320-zxc");
      test_tag_from_language ("ABC", "asdf-asdf-wer-x-hbot-41424320");
      test_tag_from_language ("ABCD", "asdf-asdf-wer-x-hbot-41424344");

      test_tag_from_language ("dflt", "asdf-asdf-wer-x-hbot");
      test_tag_from_language ("dflt", "asdf-asdf-wer-x-hbot-zxc");
      test_tag_from_language ("dflt", "asdf-asdf-wer-x-hbot-zxc-414243");
      test_tag_from_language ("dflt", "asdf-asdf-wer-x-hbot-414243");
      test_tag_from_language ("dflt", "asdf-asdf-wer-x-hbot-4142432");

      test_tag_from_language ("dflt", "xy");
      test_tag_from_language ("XYZ", "xyz"); /* Unknown ISO 639-3 */
      test_tag_from_language ("XYZ", "xyz-qw"); /* Unknown ISO 639-3 */

      /*
       * Invalid input. The precise answer does not matter, as long as it
       * does not crash or get into an infinite loop.
       */
      test_tag_from_language ("IPPH", "-fonipa");

      /*
       * Tags that contain "-fonipa" as a substring but which do not contain
       * the subtag "fonipa".
       */
      test_tag_from_language ("ENG", "en-fonipax");
      test_tag_from_language ("ENG", "en-x-fonipa");
      test_tag_from_language ("ENG", "en-a-fonipa");
      test_tag_from_language ("ENG", "en-a-qwe-b-fonipa");

      /* International Phonetic Alphabet */
      test_tag_from_language ("IPPH", "en-fonipa");
      test_tag_from_language ("IPPH", "en-fonipax-fonipa");
      test_tag_from_language ("IPPH", "rm-CH-fonipa-sursilv-x-foobar");
      test_language_two_way ("IPPH", "und-fonipa");
      test_tag_from_language ("IPPH", "zh-fonipa");

      /* North American Phonetic Alphabet (Americanist Phonetic Notation) */
      test_tag_from_language ("APPH", "en-fonnapa");
      test_tag_from_language ("APPH", "chr-fonnapa");
      test_language_two_way ("APPH", "und-fonnapa");

      /* Khutsuri Georgian */
      test_tag_from_language ("KGE", "ka-Geok");
      test_language_two_way ("KGE", "und-Geok");

      /* Irish Traditional */
      test_tag_from_language ("IRT", "ga-Latg");
      test_language_two_way ("IRT", "ghc");

      /* Moldavian */
      test_language_two_way ("MOL", "ro-MD");

      /* Polytonic Greek */
      test_language_two_way ("PGR", "el-polyton");
      test_tag_from_language ("PGR", "el-CY-polyton");

      /* Estrangela Syriac */
      test_tag_from_language ("SYRE", "aii-Syre");
      test_tag_from_language ("SYRE", "de-Syre");
      test_tag_from_language ("SYRE", "syr-Syre");
      test_language_two_way ("SYRE", "und-Syre");

      /* Western Syriac */
      test_tag_from_language ("SYRJ", "aii-Syrj");
      test_tag_from_language ("SYRJ", "de-Syrj");
      test_tag_from_language ("SYRJ", "syr-Syrj");
      test_language_two_way ("SYRJ", "und-Syrj");

      /* Eastern Syriac */
      test_tag_from_language ("SYRN", "aii-Syrn");
      test_tag_from_language ("SYRN", "de-Syrn");
      test_tag_from_language ("SYRN", "syr-Syrn");
      test_language_two_way ("SYRN", "und-Syrn");

      /* Test that x-hbot overrides the base language */
      test_tag_from_language ("ABC", "fa-x-hbotabc-hbot-41686121-zxc");
      test_tag_from_language ("ABC", "fa-ir-x-hbotabc-hbot-41686121-zxc");
      test_tag_from_language ("ABC", "zh-x-hbotabc-hbot-41686121-zxc");
      test_tag_from_language ("ABC", "zh-cn-x-hbotabc-hbot-41686121-zxc");
      test_tag_from_language ("ABC", "zh-xy-x-hbotabc-hbot-41686121-zxc");
      test_tag_from_language ("ABC", "xyz-xy-x-hbotabc-hbot-41686121-zxc");

      test_tag_from_language ("Aha!", "fa-x-hbot-41686121-hbotabc-zxc");
      test_tag_from_language ("Aha!", "fa-ir-x-hbot-41686121-hbotabc-zxc");
      test_tag_from_language ("Aha!", "zh-x-hbot-41686121-hbotabc-zxc");
      test_tag_from_language ("Aha!", "zh-cn-x-hbot-41686121-hbotabc-zxc");
      test_tag_from_language ("Aha!", "zh-xy-x-hbot-41686121-hbotabc-zxc");
      test_tag_from_language ("Aha!", "xyz-xy-x-hbot-41686121-hbotabc-zxc");

      /* Invalid x-hbot */
      test_tag_from_language ("dflt", "x-hbot");
      test_tag_from_language ("dflt", "x-hbot-");
      test_tag_from_language ("dflt", "x-hbot-1");
      test_tag_from_language ("dflt", "x-hbot-1a");
      test_tag_from_language ("dflt", "x-hbot-1a2b3c4x");
      test_tag_from_language ("2lon", "x-hbot-326c6f6e67");

      /* Unnormalized BCP 47 tags */
      test_tag_from_language ("ARA", "ar-aao");
      test_tag_from_language ("JBO", "art-lojban");
      test_tag_from_language ("KOK", "kok-gom");
      test_tag_from_language ("LTZ", "i-lux");
      test_tag_from_language ("MNG", "drh");
      test_tag_from_language ("MOR", "ar-ary");
      test_tag_from_language ("MOR", "ar-ary-DZ");
      test_tag_from_language ("NOR", "no-bok");
      test_tag_from_language ("NYN", "no-nyn");
      test_tag_from_language ("ZHS", "i-hak");
      test_tag_from_language ("ZHS", "zh-guoyu");
      test_tag_from_language ("ZHS", "zh-min");
      test_tag_from_language ("ZHS", "zh-min-nan");
      test_tag_from_language ("ZHS", "zh-xiang");

      /* BCP 47 tags that look similar to unrelated language system tags */
      test_tag_from_language ("SQI", "als");
      test_tag_from_language ("dflt", "far");

      /* A UN M.49 region code, not an extended language subtag */
      test_tag_from_language ("ARA", "ar-001");

      /* An invalid tag */
      test_tag_from_language ("TRK", "tr@foo=bar");
    }


    [Fact]
        public void test_ot_tag_full(){
      test_tags (Script.Invalid, "en", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 0, 1, "ENG");
      test_tags (Script.Invalid, "en-x-hbscdflt", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 1, 1, "DFLT", "ENG");
      test_tags (Script.Latin, "en", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 1, 1, "latn", "ENG");
      test_tags (hb_script_from_string ("Hrkt", -1), "und", HB_OT_MAX_TAGS_PER_SCRIPT, 0, 1, 0, "kana");
      test_tags (Script.Latin, "en", 0, 0, 0, 0);
      test_tags (Script.Invalid, "und-fonnapa", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 0, 1, "APPH");
      test_tags (Script.Invalid, "en-fonnapa", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 0, 1, "APPH");
      test_tags (Script.Invalid, "x-hbot1234-hbsc5678", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 1, 1, "5678", "1234");
      test_tags (Script.Invalid, "x-hbsc5678-hbot1234", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 1, 1, "5678", "1234");
      test_tags (Script.Malayalam, "ml", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 3, 2, "mlm3", "mlm2", "mlym", "MAL", "MLR");
      test_tags (Script.Malayalam, "ml", 1, 1, 1, 1, "mlm3", "MAL");
      test_tags (Script.Myanmar, "und", HB_OT_MAX_TAGS_PER_SCRIPT, 0, 2, 0, "mym2", "mymr");
      test_tags (Script.Invalid, "xyz", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 0, 1, "XYZ");
      test_tags (Script.Invalid, "xy", HB_OT_MAX_TAGS_PER_SCRIPT, HB_OT_MAX_TAGS_PER_LANGUAGE, 0, 0);
    }
}
