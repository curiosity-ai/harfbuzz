// Port of test/api/test-subset-cff1.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetCff1Tests
{
    /* Unit tests for CFF subsetting */

    [Fact]
        public void test_subset_cff1_noop(){
      Face face_abc = hb_test_open_font_file("fonts/SourceSansPro-Regular.abc.otf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_cff1(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansPro-Regular.ac.otf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff1_strip_hints(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansPro-Regular.ac.nohints.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C', 'F', 'F', ' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff1_desubr(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansPro-Regular.ac.nosubrs.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_DESUBROUTINIZE);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff1_desubr_strip_hints(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansPro-Regular.ac.nosubrs.nohints.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input,
                                 HB_SUBSET_FLAGS_NO_HINTING | HB_SUBSET_FLAGS_DESUBROUTINIZE);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C', 'F', 'F', ' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff1_j(){
      Face face_41_3041_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");
      Face face_41_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,4C2E.otf");

      Set codepoints = hb_set_create ();
      Face face_41_3041_4c2e_subset;
      hb_set_add (codepoints, 0x41);
      hb_set_add (codepoints, 0x4C2E);
      face_41_3041_4c2e_subset = hb_subset_test_create_subset_keep_notdef (face_41_3041_4c2e, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_41_4c2e, face_41_3041_4c2e_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_41_3041_4c2e_subset);
      hb_face_destroy (face_41_3041_4c2e);
      hb_face_destroy (face_41_4c2e);
    }

    [Fact]
        public void test_subset_cff1_j_strip_hints(){
      Face face_41_3041_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");
      Face face_41_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,4C2E.nohints.otf");

      Set codepoints = hb_set_create ();
      Face face_41_3041_4c2e_subset;
      SubsetInput input;
      hb_set_add (codepoints, 0x41);
      hb_set_add (codepoints, 0x4C2E);
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      face_41_3041_4c2e_subset = hb_subset_test_create_subset_keep_notdef (face_41_3041_4c2e, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_41_4c2e, face_41_3041_4c2e_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_41_3041_4c2e_subset);
      hb_face_destroy (face_41_3041_4c2e);
      hb_face_destroy (face_41_4c2e);
    }

    [Fact]
        public void test_subset_cff1_j_desubr(){
      Face face_41_3041_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");
      Face face_41_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,4C2E.nosubrs.otf");

      Set codepoints = hb_set_create ();
      Face face_41_3041_4c2e_subset;
      SubsetInput input;
      hb_set_add (codepoints, 0x41);
      hb_set_add (codepoints, 0x4C2E);
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_DESUBROUTINIZE);
      face_41_3041_4c2e_subset = hb_subset_test_create_subset_keep_notdef (face_41_3041_4c2e, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_41_4c2e, face_41_3041_4c2e_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_41_3041_4c2e_subset);
      hb_face_destroy (face_41_3041_4c2e);
      hb_face_destroy (face_41_4c2e);
    }

    [Fact]
        public void test_subset_cff1_j_desubr_strip_hints(){
      Face face_41_3041_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");
      Face face_41_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,4C2E.nosubrs.nohints.otf");

      Set codepoints = hb_set_create ();
      Face face_41_3041_4c2e_subset;
      SubsetInput input;
      hb_set_add (codepoints, 0x41);
      hb_set_add (codepoints, 0x4C2E);
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input,
                                 HB_SUBSET_FLAGS_NO_HINTING | HB_SUBSET_FLAGS_DESUBROUTINIZE);
      face_41_3041_4c2e_subset = hb_subset_test_create_subset_keep_notdef (face_41_3041_4c2e, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_41_4c2e, face_41_3041_4c2e_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_41_3041_4c2e_subset);
      hb_face_destroy (face_41_3041_4c2e);
      hb_face_destroy (face_41_4c2e);
    }

    [Fact]
        public void test_subset_cff1_expert(){
      Face face = hb_test_open_font_file ("fonts/cff1_expert.otf");
      Face face_subset = hb_test_open_font_file ("fonts/cff1_expert.2D,F6E9,FB00.otf");

      Set codepoints = hb_set_create ();
      Face face_test;
      hb_set_add (codepoints, 0x2D);
      hb_set_add (codepoints, 0xF6E9);
      hb_set_add (codepoints, 0xFB00);
      face_test = hb_subset_test_create_subset_keep_notdef (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_subset, face_test, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_test);
      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_seac(){
      Face face = hb_test_open_font_file ("fonts/cff1_seac.otf");
      Face face_subset = hb_test_open_font_file ("fonts/cff1_seac.C0.otf");
      Face face_test;

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 0xC0);  /* Agrave */
      face_test = hb_subset_test_create_subset_keep_notdef (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_subset, face_test, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_test);
      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_cid_seac(){
      Face face = hb_test_open_font_file ("fonts/cff1_cid_seac.otf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add (hb_subset_input_glyph_set (input), 3);

      SubsetPlan plan = hb_subset_plan_create_or_fail (face, input);
      g_assert_nonnull (plan);
      Map mapping = hb_subset_plan_old_to_new_glyph_mapping (plan);
      /* The CID charset entries 34 and 125 are not seac components. */
      g_assert_cmpuint (hb_map_get_population (mapping), "==", 2);
      g_assert_true (hb_map_has (mapping, 0));
      g_assert_true (hb_map_has (mapping, 3));
      g_assert_false (hb_map_has (mapping, 1));
      g_assert_false (hb_map_has (mapping, 2));

      hb_subset_plan_destroy (plan);
      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_seac_precheck(){
      string[] fonts = [
        "fonts/cff1_seac_dotsection.otf",
        "fonts/cff1_seac_subr_endchar.otf",
        "fonts/cff1_seac_subr_operands.otf",
      ];

      for (uint i = 0; i < (uint)fonts.Length; i++)
      {
        Face face = hb_test_open_font_file (fonts[i]);
        Set codepoints = hb_set_create ();
        hb_set_add (codepoints, 0xC1);  /* Aacute */
        Face subset = hb_subset_test_create_subset_keep_notdef (face,
                                                           hb_subset_test_create_input (codepoints));
        hb_set_destroy (codepoints);

        /* .notdef, Aacute and both seac components. */
        g_assert_cmpuint (hb_face_get_glyph_count (subset), "==", 4);

        hb_face_destroy (subset);
        hb_face_destroy (face);
      }
    }

    [Fact]
        public void test_subset_cff1_encoding_supplement(){
      /* Dropping "first" renumbers the custom glyph-name SIDs; the Encoding
       * supplement (code 98 -> "second") must follow them. */
      Face face = hb_test_open_font_file ("fonts/cff1_encoding_supplement.otf");
      Face face_subset = hb_test_open_font_file ("fonts/cff1_encoding_supplement.42,43.otf");
      Face face_test;

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 0x42);  /* B */
      hb_set_add (codepoints, 0x43);  /* C */
      face_test = hb_subset_test_create_subset_keep_notdef (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_subset, face_test, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_test);
      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_dotsection(){
      Face face = hb_test_open_font_file ("fonts/cff1_dotsect.otf");
      Face face_subset = hb_test_open_font_file ("fonts/cff1_dotsect.nohints.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_test;
      hb_set_add (codepoints, 0x69);  /* i */
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      face_test = hb_subset_test_create_subset_keep_notdef (face, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_subset, face_test, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_test);
      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_subr_loop(){
      /* CID-keyed font whose parsed subrs, shared between font dicts, form a
       * call cycle that the charstrings never execute. Dropping hints used to
       * recurse over it without end; the walks now stop at the call-depth
       * limit and the subset still succeeds. */
      Face face = hb_test_open_font_file ("fonts/cff1_subr_loop.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      face_subset = hb_subset_or_fail (face, input);
      g_assert_nonnull (face_subset);
      hb_subset_input_destroy (input);
      hb_set_destroy (codepoints);

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_retaingids(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansPro-Regular.ac.retaingids.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff1_encoding_many_codes_retaingids(){
      /* A format 1 encoding gives codes to 768 glyphs; with retain-gids
       * the subset keeps more than 255 of them, too many for format 0. */
      Face face = hb_test_open_font_file ("fonts/cff1_encoding_many_codes.otf");
      Face face_expected = hb_test_open_font_file ("fonts/cff1_encoding_many_codes.300.retaingids.otf");

      Set glyphs = hb_set_create ();
      SubsetInput input;
      Face face_subset;
      hb_set_add (glyphs, 300);
      input = hb_subset_test_create_input_from_glyphs (glyphs);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_subset = hb_subset_test_create_subset_keep_notdef (face, input);
      hb_set_destroy (glyphs);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
      hb_face_destroy (face_expected);
    }

    [Theory]
    [InlineData (0u)]
    [InlineData (1u)]
    public void test_subset_cff1_encoding_glyph_count(uint data){
      string[][] fonts = [
        ["fonts/cff1_encoding0_bounded.otf", "fonts/cff1_encoding0_excess.otf"],
        ["fonts/cff1_encoding1_bounded.otf", "fonts/cff1_encoding1_excess.otf"],
      ];
      uint format = data;
      Face bounded = hb_test_open_font_file (fonts[format][0]);
      Face excess = hb_test_open_font_file (fonts[format][1]);

      for (uint remap = 0; remap < 2; remap++)
      {
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_set_add (hb_subset_input_glyph_set (input), 2);
        /* Gaps in an explicit mapping can extend past the source glyph count.
         * Excess encoding entries must not give those new empty glyphs codes. */
        if (remap != 0)
          hb_map_set (hb_subset_input_old_to_new_glyph_mapping (input), 2, 4);

        Face expected = hb_subset_or_fail (bounded, input);
        Face actual = hb_subset_or_fail (excess, input);
        g_assert_nonnull (expected);
        g_assert_nonnull (actual);
        g_assert_cmpuint (hb_face_get_glyph_count (actual), "==", remap != 0 ? 5u : 2u);
        hb_subset_test_check (expected, actual, HB_TAG ('C','F','F',' '));

        hb_face_destroy (actual);
        hb_face_destroy (expected);
        hb_subset_input_destroy (input);
      }

      hb_face_destroy (excess);
      hb_face_destroy (bounded);
    }

    [Fact]
        public void test_subset_cff1_encoding_range_overflow(){
      Face face = hb_test_open_font_file ("fonts/cff1_encoding_many_codes.otf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      Set glyphs = hb_subset_input_glyph_set (input);

      /* Keep 256 codes in 255 ranges, the format 1 range limit. */
      for (uint i = 1; i < 511; i += 2)
        hb_set_add (glyphs, i);
      hb_set_add (glyphs, 510);
      Face subset = hb_subset_or_fail (face, input);
      g_assert_nonnull (subset);
      g_assert_cmpuint (hb_face_get_glyph_count (subset), "==", 257);
      Blob cff = hb_face_reference_table (subset, HB_TAG ('C','F','F',' '));
      g_assert_cmpuint (hb_blob_get_length (cff), ">", 0);
      hb_blob_destroy (cff);
      hb_face_destroy (subset);

      /* A 256th range must fail instead of silently dropping the CFF table. */
      hb_set_del (glyphs, 510);
      hb_set_add (glyphs, 511);
      subset = hb_subset_or_fail (face, input);
      g_assert_null (subset);

      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_j_retaingids(){
      Face face_41_3041_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");
      Face face_41_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,4C2E.retaingids.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_41_3041_4c2e_subset;
      hb_set_add (codepoints, 0x41);
      hb_set_add (codepoints, 0x4C2E);
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_41_3041_4c2e_subset = hb_subset_test_create_subset_keep_notdef (face_41_3041_4c2e, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_41_4c2e, face_41_3041_4c2e_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_41_3041_4c2e_subset);
      hb_face_destroy (face_41_3041_4c2e);
      hb_face_destroy (face_41_4c2e);
    }

    /* A custom glyph mapping makes the subsetter look up the SIDs of a range
     * charset out of glyph order. */
    [Fact]
        public void test_subset_cff1_glyph_map_charset_order(){
      Face face = hb_test_open_font_file ("fonts/SourceSansPro-Regular.otf");
      uint num_glyphs = hb_face_get_glyph_count (face);
      SubsetInput input = hb_subset_input_create_or_fail ();
      var mapping = hb_subset_input_old_to_new_glyph_mapping (input);
      for (uint gid = 1; gid < num_glyphs; gid++)
      {
        hb_set_add (hb_subset_input_glyph_set (input), gid);
        hb_map_set (mapping, gid, num_glyphs - gid);
      }

      Face subset = hb_subset_or_fail (face, input);
      g_assert_nonnull (subset);
      g_assert_cmpuint (hb_face_get_glyph_count (subset), "==", num_glyphs);

      Font font = hb_font_create (face);
      Font subset_font = hb_font_create (subset);
      for (uint gid = 1; gid < num_glyphs; gid++)
      {
        string expected = "", actual = "";
        g_assert_true (hb_font_get_glyph_name (font, gid, ref expected, 64));
        g_assert_true (hb_font_get_glyph_name (subset_font, num_glyphs - gid, ref actual, 64));
        g_assert_cmpstr (actual, "==", expected);
      }

      hb_font_destroy (subset_font);
      hb_font_destroy (font);
      hb_face_destroy (subset);
      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_identity_charset(){
      /* The flag has no effect on a name-keyed font, so this is the same output
       * as test_subset_cff1(). */
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansPro-Regular.ac.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_CFF_IDENTITY_CHARSET);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff1_j_identity_charset(){
      Face face_41_3041_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");
      Face face_41_4c2e = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,4C2E.identity.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_41_3041_4c2e_subset;
      hb_set_add (codepoints, 0x41);
      hb_set_add (codepoints, 0x4C2E);
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_CFF_IDENTITY_CHARSET);
      face_41_3041_4c2e_subset = hb_subset_test_create_subset_keep_notdef (face_41_3041_4c2e, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_41_4c2e, face_41_3041_4c2e_subset, HB_TAG ('C','F','F',' '));

      hb_face_destroy (face_41_3041_4c2e_subset);
      hb_face_destroy (face_41_3041_4c2e);
      hb_face_destroy (face_41_4c2e);
    }

    /* Subsets a CID-keyed font of 16 Font DICTs, 1000 empty local subroutines and
     * two empty glyphs, and returns whether the CFF table was subsetted. */
    private static bool subset_cff1_many_font_dicts(bool share_private_dict){
      byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02];
      byte[] prefix = [
        0x01, 0x00, 0x04, 0x04,			/*  0: header */
        0x00, 0x01, 0x01, 0x01, 0x02, (byte)'X',		/*  4: Name INDEX */
        0x00, 0x01, 0x01, 0x01, 0x18,		/* 10: Top DICT INDEX */
        0x8b, 0x8b, 0x8b, 0x0c, 0x1e,		/*     ROS */
        0x1c, 0x00, 0x2a, 0x0f,			/*     charset */
        0x1c, 0x00, 0x32, 0x11,			/*     CharStrings */
        0x1c, 0x00, 0x3e, 0x0c, 0x24,		/*     FDArray */
        0x1c, 0x00, 0x2f, 0x0c, 0x25,		/*     FDSelect */
        0x00, 0x00,					/* 38: String INDEX */
        0x00, 0x00,					/* 40: Global Subr INDEX */
        0x02, 0x00, 0x01, 0x00, 0x00,		/* 42: charset */
        0x00, 0x00, 0x00,				/* 47: FDSelect */
        0x00, 0x02, 0x01, 0x01, 0x02, 0x03, 0x0e, 0x0e, /* 50: CharStrings INDEX */
        0x1c, 0x00, 0x68, 0x13,			/* 58: Private DICT: Subrs */
        0x00, 0x10, 0x01,				/* 62: FDArray INDEX */
      ];
      byte[] cff = new byte[1166];
      int p = 0;

      prefix.CopyTo (cff, p);
      p += prefix.Length;
      for (uint i = 0; i <= 16; i++)
        cff[p++] = (byte)(1 + 5 * i);
      for (uint i = 0; i < 16; i++)
      {
        /* Private: size and offset. */
        cff[p++] = (byte)(i == 0 || share_private_dict ? 0x8f : 0x8b);
        cff[p++] = 0x1c; cff[p++] = 0x00; cff[p++] = 0x3a;
        cff[p++] = 0x12;
      }
      /* 162: Local Subr INDEX */
      cff[p++] = 0x03; cff[p++] = 0xe8; cff[p++] = 0x01;
      cff.AsSpan (p, 1001).Fill (0x01);
      p += 1001;
      g_assert_true (p == cff.Length);

      Face face = hb_face_builder_create ();
      Blob blob = hb_blob_create (maxp, maxp.Length,
    				    HB_MEMORY_MODE_READONLY, null, null);
      hb_face_builder_add_table (face, HB_TAG ('m','a','x','p'), blob);
      hb_blob_destroy (blob);
      blob = hb_blob_create (cff, cff.Length,
    			 HB_MEMORY_MODE_READONLY, null, null);
      hb_face_builder_add_table (face, HB_TAG ('C','F','F',' '), blob);
      hb_blob_destroy (blob);

      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_glyph_set (input), 0, 1);
      Face subset = hb_subset_or_fail (face, input);
      hb_subset_input_destroy (input);

      /* Whether the subset was produced with a (non-empty) CFF table. */
      bool ret = false;
      if (subset is not null)
      {
        blob = hb_face_reference_table (subset, HB_TAG ('C','F','F',' '));
        ret = hb_blob_get_length (blob) != 0;
        hb_blob_destroy (blob);
        hb_face_destroy (subset);
      }

      hb_face_destroy (face);
      return ret;
    }

    [Fact]
        public void test_subset_cff1_shared_local_subrs(){
      /* Subroutines bounded by the table subset fine. */
      g_assert_true (subset_cff1_many_font_dicts (false));
      /* With every Font DICT sharing the one Subrs INDEX, each would get its
       * own parsed copy, out of proportion to the table; the subset fails
       * instead (a planning failure, as for other unsupported CFF input). */
      g_assert_false (subset_cff1_many_font_dicts (true));
    }

    private static Face create_shared_subrs_face(uint num_glyphs, bool endchar_in_subr){
      /* Global subrs 1, 2 and 3 call the previous one ten times each, so a call
       * of subr 3 executes a little under HB_CFF_MAX_OPS operators and operands.
       * Every glyph is such a call. */
      byte[] prefix = [
        1, 0, 4, 4, /* header */
        0, 1, 1, 1, 2, (byte)'A', /* Name INDEX */
        0, 1, 1, 1, 24, /* Top DICT INDEX */
        29, 0, 0, 1, 62, 15, /* charset */
        29, 0, 0, 1, 67, 17, /* CharStrings */
        29, 0, 0, 0, 0, 29, 0, 0, 0, 4, 18, /* Private, empty */
        0, 0, /* String INDEX */
        0, 5, 2, 0, 1, 0, 198, 0, 219, 0, 240, 1, 5, 1, 8, /* Global Subr INDEX */
      ];
      const byte rlineto = 5, return_ = 11, endchar = 14, callgsubr = 29, bias = 139 - 107;
      uint charstring_length = endchar_in_subr ? 2u : 3u;
      uint length = (uint)prefix.Length + 263 + 5 + 3 + 2 * (num_glyphs + 1) + charstring_length * num_glyphs;
      byte[] cff = new byte[length];
      int p = 0;

      prefix.CopyTo (cff, p);
      p += prefix.Length;
      for (uint i = 0; i < 4; i++)
      {
        cff.AsSpan (p, 48).Fill (140);
        p += 48;
        cff[p++] = rlineto;
      }
      cff[p++] = return_;
      for (uint subr = 1; subr <= 3; subr++)
      {
        for (uint i = 0; i < 10; i++)
        {
          cff[p++] = (byte)(bias + subr - 1);
          cff[p++] = callgsubr;
        }
        cff[p++] = return_;
      }
      cff[p++] = bias + 3;
      cff[p++] = callgsubr;
      cff[p++] = endchar;

      /* charset */
      cff[p++] = 2;
      cff[p++] = 0;
      cff[p++] = 1;
      cff[p++] = (byte)((num_glyphs - 2) >> 8);
      cff[p++] = (byte)((num_glyphs - 2) & 0xFF);

      /* CharStrings INDEX */
      cff[p++] = (byte)(num_glyphs >> 8);
      cff[p++] = (byte)(num_glyphs & 0xFF);
      cff[p++] = 2;
      for (uint i = 0; i <= num_glyphs; i++)
      {
        cff[p++] = (byte)((1 + charstring_length * i) >> 8);
        cff[p++] = (byte)((1 + charstring_length * i) & 0xFF);
      }
      for (uint i = 0; i < num_glyphs; i++)
      {
        cff[p++] = (byte)(bias + (endchar_in_subr ? 4 : 3));
        cff[p++] = callgsubr;
        if (!endchar_in_subr)
          cff[p++] = endchar;
      }
      g_assert_cmpuint ((uint)p, "==", length);

      byte[] maxp = [0, 0, 0x50, 0, (byte)(num_glyphs >> 8), (byte)(num_glyphs & 0xFF)];
      Face builder = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (builder, "maxp", maxp);
      Blob blob = hb_blob_create_or_fail (cff, length,
    					    HB_MEMORY_MODE_READONLY, null, null);
      g_assert_nonnull (blob);
      hb_face_builder_add_table (builder, HB_TAG ('C','F','F',' '), blob);
      hb_blob_destroy (blob);

      /* maxp does not outlive this function. */
      blob = hb_face_reference_blob (builder);
      hb_face_destroy (builder);
      Face face = hb_face_create (blob, 0);
      hb_blob_destroy (blob);
      return face;
    }

    [Fact]
        public void test_subset_cff1_shared_subrs(){
      /* The work is limited over all glyphs, not only per glyph.  With endchar
       * in the glyph the seac closure interprets the charstrings as well. */
      for (uint endchar_in_subr = 0; endchar_in_subr < 2; endchar_in_subr++)
      {
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_subset_input_keep_everything (input);

        Face face = create_shared_subrs_face (4, endchar_in_subr != 0);
        Face subset = hb_subset_or_fail (face, input);
        g_assert_nonnull (subset);
        Blob blob = hb_face_reference_table (subset, HB_TAG ('C','F','F',' '));
        g_assert_cmpuint (hb_blob_get_length (blob), ">", 0);
        hb_blob_destroy (blob);
        hb_face_destroy (subset);
        hb_face_destroy (face);

        /* Enough of them exhaust the shared work budget; the subset fails
         * instead of interpreting num_glyphs x HB_CFF_MAX_OPS, and so does the
         * dependency builder that walks the same seac closure. */
        face = create_shared_subrs_face (256, endchar_in_subr != 0);
        subset = hb_subset_or_fail (face, input);
        g_assert_null (subset);
        // hb_subset_depend_from_face_or_fail is not ported.
        hb_face_destroy (face);

        hb_subset_input_destroy (input);
      }
    }

    [Fact]
        public void test_subset_cff1_preprocess_glyph_map_holes(){
      string[] fonts = [
        "fonts/SourceSansPro-Regular.abc.otf",
        "fonts/SourceHanSans-Regular.41,4C2E.otf",
      ];
      for (uint i = 0; i < (uint)fonts.Length; i++)
      {
        Face face = hb_test_open_font_file (fonts[i]);
        Face preprocessed = hb_subset_preprocess (face);
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_set_add (hb_subset_input_glyph_set (input), 1);
        hb_set_add (hb_subset_input_glyph_set (input), 2);
        var mapping = hb_subset_input_old_to_new_glyph_mapping (input);
        hb_map_set (mapping, 1, 7);
        hb_map_set (mapping, 2, 20);

        Face expected = hb_subset_or_fail (face, input);
        Face actual = hb_subset_or_fail (preprocessed, input);
        g_assert_nonnull (expected);
        g_assert_nonnull (actual);
        hb_subset_test_check (expected, actual, HB_TAG ('C','F','F',' '));

        hb_face_destroy (actual);
        hb_face_destroy (expected);
        hb_subset_input_destroy (input);
        hb_face_destroy (preprocessed);
        hb_face_destroy (face);
      }
    }

    [Fact]
        public void test_subset_cff1_preprocess_twice(){
      /* Preprocessing a preprocessed face subsets CFF through the accelerator
       * of that face, and must leave it as it was. */
      Face face = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face preprocessed = hb_subset_preprocess (face);
      Face again = hb_subset_preprocess (preprocessed);
      g_assert_true (preprocessed != face);
      g_assert_true (again != preprocessed);
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add (hb_subset_input_glyph_set (input), 1);

      Face expected = hb_subset_or_fail (face, input);
      g_assert_nonnull (expected);
      Face[] faces = [preprocessed, again];
      for (uint i = 0; i < (uint)faces.Length; i++)
      {
        Face actual = hb_subset_or_fail (faces[i], input);
        g_assert_nonnull (actual);
        hb_subset_test_check (expected, actual, HB_TAG ('C','F','F',' '));
        hb_face_destroy (actual);
      }

      hb_face_destroy (expected);
      hb_subset_input_destroy (input);
      hb_face_destroy (again);
      hb_face_destroy (preprocessed);
      hb_face_destroy (face);
    }
    [Fact]
        public void test_subset_cff1_iftb_requirements(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      Face face_long_off = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.long_off.otf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 98);
      hb_set_add (codepoints, 99);

      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_IFTB_REQUIREMENTS);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_long_off, face_abc_subset, HB_TAG ('C','F','F', ' '));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_long_off);

    }


    /* Caller-dependent subroutine numbers cannot be remapped at a shared offset. */
    [Fact]
        public void test_subset_cff1_caller_supplied_subr(){
      Face face = hb_test_open_font_file ("fonts/cff1_caller_subr.otf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_unicode_set (input), 'A', 'B');
      for (uint i = 0; i < 2; i++)
      {
        hb_subset_input_set_flags (input, i != 0 ? HB_SUBSET_FLAGS_NO_HINTING : HB_SUBSET_FLAGS_DEFAULT);
        Face? failed = hb_subset_or_fail (face, input);
        g_assert_null (failed);
      }
      /* Explicit flattening does not remap caller-supplied operands. */
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_DESUBROUTINIZE);
      Face subset = hb_subset_or_fail (face, input);
      g_assert_nonnull (subset);
      Font font = hb_font_create (subset);
      GlyphExtents extents = default;
      g_assert_true (hb_font_get_glyph_extents (font, 1, ref extents));
      g_assert_cmpint (extents.Width, "==", 10);
      g_assert_true (hb_font_get_glyph_extents (font, 2, ref extents));
      g_assert_cmpint (extents.Width, "==", 20);
      hb_font_destroy (font);
      hb_face_destroy (subset);
      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_index_count_overflow(){
      Face face = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,4C2E.otf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add (hb_subset_input_glyph_set (input), 1);
      /* The output CharStrings count must fit in a CFF1 INDEX. */
      hb_map_set (hb_subset_input_old_to_new_glyph_mapping (input), 1, 70000);

      g_assert_null (hb_subset_or_fail (face, input));

      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff1_notdef_outline(){
      for (uint preprocess = 0; preprocess < 2; preprocess++)
      {
        Face face = hb_test_open_font_file ("fonts/cff1-notdef-outline.otf");
        if (preprocess != 0)
        {
          Face preprocessed = hb_subset_preprocess (face);
          g_assert_nonnull (preprocessed);
          hb_face_destroy (face);
          face = preprocessed;
        }
        for (uint all = 0; all < 2; all++)
          for (uint mode = 0; mode < 16; mode++)
          {
            SubsetInput input = hb_subset_input_create_or_fail ();
            SubsetFlags flags = ((mode & 1) != 0 ? HB_SUBSET_FLAGS_NO_HINTING : 0) |
                             ((mode & 2) != 0 ? HB_SUBSET_FLAGS_DESUBROUTINIZE : 0) |
                             ((mode & 4) != 0 ? HB_SUBSET_FLAGS_RETAIN_GIDS : 0) |
                             ((mode & 8) != 0 ? HB_SUBSET_FLAGS_NOTDEF_OUTLINE : 0);
            if (all != 0)
              hb_set_invert (hb_subset_input_unicode_set (input));
            else
              hb_set_add (hb_subset_input_unicode_set (input), 'a');
            hb_subset_input_set_flags (input, flags);
            hb_subset_test_check_notdef_outline (face, input);
          }
        hb_face_destroy (face);
      }
    }
}
