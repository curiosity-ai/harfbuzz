// Port of test/api/test-ot-collect-glyphs.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtCollectGlyphsTests
{
    [Fact]
        public void test_ot_layout_lookup_collect_glyphs_source_sans(){
      Face face = hb_test_open_font_file ("fonts/SourceSansPro-Regular.otf");

      Set before = hb_set_create();
      Set input = hb_set_create();
      Set after = hb_set_create();
      Set output = hb_set_create();
      uint g = HB_SET_VALUE_INVALID;

      /* SingleSubst */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 0, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));
      g_assert_cmpuint (684, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (54, "==", g);
      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (372, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (574, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* AlternateSubst */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 1, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (143, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (2, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (319, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (519, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* MultipleSubst */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 7, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (10, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (92, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (9, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (6, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* LigatureSubst */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 10, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (14, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (1823, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (22, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (1897, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ChainContextSubstFormat3 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 8, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (10, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (92, "==", g);

      g_assert_cmpuint (2, "==", hb_set_get_population (after));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (after, ref g));
      g_assert_cmpuint (1826, "==", g);
      g_assert_true (hb_set_next (after, ref g));
      g_assert_cmpuint (1837, "==", g);

      g_assert_cmpuint (9, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (6, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ChainContextSubstFormat3 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 13, before, input, after, output);
      g_assert_cmpuint (771, "==", hb_set_get_population (before));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (before, ref g));
      g_assert_cmpuint (2, "==", g);

      g_assert_cmpuint (28, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (1823, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (48, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (325, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* MarkBasePos */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GPOS, 0, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (179, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (28, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (0, "==", hb_set_get_population (output));
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* MarkMarkPos */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GPOS, 9, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (48, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (1823, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (0, "==", hb_set_get_population (output));
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* PairPos */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GPOS, 10, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (1426, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (2, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (0, "==", hb_set_get_population (output));
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      hb_face_destroy (face);
      face = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");

      /* SinglePosFormat2 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GPOS, 1, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (1, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (4, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (0, "==", hb_set_get_population (output));
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      hb_face_destroy (face);
      hb_set_destroy (before);
      hb_set_destroy (input);
      hb_set_destroy (after);
      hb_set_destroy (output);
    }

    [Fact]
        public void test_ot_layout_lookup_collect_glyphs_noto_nastaliq(){
      Face face = hb_test_open_font_file ("fonts/NotoNastaliqUrdu-Regular.ttf");

      Set before = hb_set_create();
      Set input = hb_set_create();
      Set after = hb_set_create();
      Set output = hb_set_create();
      uint g = HB_SET_VALUE_INVALID;

      /* ExtensionSubst -> ContextSubstFormat1 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 9, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (3, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (228, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (416, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (441, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (3, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (267, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (268, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (279, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ExtensionSubst -> SingleSubst */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 10, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (3, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (228, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (416, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (441, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (3, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (267, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (268, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (279, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ExtensionSubst -> ChainContextSubstFormat2 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 16, before, input, after, output);
      g_assert_cmpuint (16, "==", hb_set_get_population (before));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (before, ref g));
      g_assert_cmpuint (74, "==", g);

      g_assert_cmpuint (27, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (276, "==", g);

      g_assert_cmpuint (14, "==", hb_set_get_population (after));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (after, ref g));
      g_assert_cmpuint (252, "==", g);

      g_assert_cmpuint (43, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (74, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ExtensionSubst -> ContextSubstFormat2 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 39, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (246, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (252, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (258, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (74, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);


      /* CursivePos */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GPOS, 0, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (616, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (228, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (0, "==", hb_set_get_population (output));
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ExtensionSubst -> MarkLigPos */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GPOS, 13, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (46, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (1004, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (0, "==", hb_set_get_population (output));
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ExtensionSubst -> SinglePosFormat1 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GPOS, 17, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (242, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (257, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));
      g_assert_cmpuint (0, "==", hb_set_get_population (output));
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      hb_face_destroy (face);
      hb_set_destroy (before);
      hb_set_destroy (input);
      hb_set_destroy (after);
      hb_set_destroy (output);
    }

    [Fact]
        public void test_ot_layout_lookup_collect_glyphs_qahiri(){
      Face face = hb_test_open_font_file ("fonts/Qahiri-Regular.ttf");

      Set before = hb_set_create();
      Set input = hb_set_create();
      Set after = hb_set_create();
      Set output = hb_set_create();
      uint g = HB_SET_VALUE_INVALID;

      /* SingleSubstFormat1 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 0, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (4, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (52, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (60, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (62, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (159, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (4, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (53, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (61, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (63, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (160, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ChainContextSubstFormat1 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 11, before, input, after, output);
      g_assert_cmpuint (1, "==", hb_set_get_population (before));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (before, ref g));
      g_assert_cmpuint (39, "==", g);

      g_assert_cmpuint (2, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (154, "==", g);
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (159, "==", g);

      g_assert_cmpuint (1, "==", hb_set_get_population (after));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (after, ref g));
      g_assert_cmpuint (179, "==", g);

      g_assert_cmpuint (2, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (155, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (162, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ContextSubstFormat3 */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 31, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (4, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (53, "==", g);

      g_assert_cmpuint (0, "==", hb_set_get_population (after));

      g_assert_cmpuint (4, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (52, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (60, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (62, "==", g);
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (159, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      /* ReverseChainSingleSubst */
      hb_ot_layout_lookup_collect_glyphs (face, HB_OT_TAG_GSUB, 32, before, input, after, output);
      g_assert_cmpuint (0, "==", hb_set_get_population (before));

      g_assert_cmpuint (42, "==", hb_set_get_population (input));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (input, ref g));
      g_assert_cmpuint (47, "==", g);

      g_assert_cmpuint (46, "==", hb_set_get_population (after));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (after, ref g));
      g_assert_cmpuint (61, "==", g);

      g_assert_cmpuint (42, "==", hb_set_get_population (output));
      g = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (output, ref g));
      g_assert_cmpuint (463, "==", g);
      hb_set_clear (before); hb_set_clear (input); hb_set_clear (after); hb_set_clear (output);

      hb_face_destroy (face);
      hb_set_destroy (before);
      hb_set_destroy (input);
      hb_set_destroy (after);
      hb_set_destroy (output);
    }

    [Fact]
    public void test_ot_layout_lookup_collect_glyphs_shared_class_rules()
    {
        /* A ContextSubstFormat2 whose RuleSet offsets all point at one RuleSet,
         * whose Rule offsets all point at one Rule with 64 class values, over a
         * 65535-entry ClassDef.  The ClassDef must be walked once per subtable,
         * not once per class value of every Rule visited. */
        const int RULESETS = 16, RULES = 1000, CLASSES = 64, GLYPHS = 65535;
        int rule_len = 4 + 2 * CLASSES;
        int ruleset_len = 2 + 2 * RULES + rule_len;
        int coverage_len = 6;
        int classdef_len = 6 + 2 * GLYPHS;
        int ruleset_offset = 8 + 2 * RULESETS;
        int coverage_offset = ruleset_offset + ruleset_len;
        int classdef_offset = coverage_offset + coverage_len;
        int gsub_len = 10 + 2 + 2 + 4 + 8 + classdef_offset + classdef_len;
        byte[] gsub = new byte[gsub_len];
        int p = 0;
        void put16(int v)
        {
            gsub[p++] = (byte)(v >> 8);
            gsub[p++] = (byte)v;
        }

        /* GSUB header, empty ScriptList and FeatureList, LookupList with one lookup. */
        put16(1); put16(0);
        put16(10); put16(12); put16(14);
        put16(0);
        put16(0);
        put16(1); put16(4);
        /* Lookup: type 5 (Context), one subtable right after. */
        put16(5); put16(0); put16(1); put16(8);
        /* ContextSubstFormat2 */
        put16(2); put16(coverage_offset); put16(classdef_offset);
        put16(RULESETS);
        for (int i = 0; i < RULESETS; i++)
        {
            put16(ruleset_offset);
        }
        /* RuleSet */
        put16(RULES);
        for (int i = 0; i < RULES; i++)
        {
            put16(2 + 2 * RULES);
        }
        /* Rule: classes 1 and 2, alternating. */
        put16(CLASSES + 1); put16(0);
        for (int i = 0; i < CLASSES; i++)
        {
            put16(1 + (i & 1));
        }
        /* Coverage: glyph 1. */
        put16(1); put16(1); put16(1);
        /* ClassDefFormat1: glyph i has class i % 3. */
        put16(1); put16(0); put16(GLYPHS);
        for (int i = 0; i < GLYPHS; i++)
        {
            put16(i % 3);
        }
        Assert.Equal(gsub_len, p);

        Face builder = Face.CreateBuilder();
        Assert.True(builder.BuilderAddTable(HB_OT_TAG_GSUB, gsub));
        Face face = new(builder.Data);

        Set before = hb_set_create();
        Set input = hb_set_create();
        Set after = hb_set_create();
        Set output = hb_set_create();
        uint g;

        Assert.Equal(1, OtLayoutInfo.GetLookupCount(face, HB_OT_TAG_GSUB));

        hb_ot_layout_lookup_collect_glyphs(face, HB_OT_TAG_GSUB, 0, before, input, after, output);
        g_assert_cmpuint(0, "==", hb_set_get_population(before));

        /* Glyph 1 from the coverage, and every glyph of class 1 or 2. */
        g_assert_cmpuint(2 * (GLYPHS / 3), "==", hb_set_get_population(input));
        g = HB_SET_VALUE_INVALID;
        g_assert_true(hb_set_next(input, ref g));
        g_assert_cmpuint(1, "==", g);
        g_assert_true(hb_set_next(input, ref g));
        g_assert_cmpuint(2, "==", g);
        g_assert_true(hb_set_next(input, ref g));
        g_assert_cmpuint(4, "==", g);
        g_assert_false(hb_set_has(input, 0));
        g_assert_true(hb_set_has(input, GLYPHS - 1));

        g_assert_cmpuint(0, "==", hb_set_get_population(after));
        g_assert_cmpuint(0, "==", hb_set_get_population(output));
    }

}
