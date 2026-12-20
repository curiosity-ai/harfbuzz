// Port of test/api/test-subset-glyf.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetGlyfTests
{
    /* Unit tests for hb-subset-glyf.h */

    private static void check_maxp_field(byte[] raw_maxp, uint offset, ushort expected_value){
      ushort actual_value = (ushort)((raw_maxp[offset] << 8) + raw_maxp[offset + 1]);
      g_assert_cmpuint(expected_value, "==", actual_value);
    }

    private static void check_maxp_num_glyphs(Face face, ushort expected_num_glyphs, bool hints){
      Blob maxp_blob = hb_face_reference_table (face, HB_TAG ('m','a','x', 'p'));

      uint maxp_len = default;
      byte[] raw_maxp = hb_blob_get_data(maxp_blob, ref maxp_len);

      check_maxp_field (raw_maxp, 4, expected_num_glyphs); // numGlyphs
      if (!hints)
      {
        check_maxp_field (raw_maxp, 14, 1); // maxZones
        check_maxp_field (raw_maxp, 16, 0); // maxTwilightPoints
        check_maxp_field (raw_maxp, 18, 0); // maxStorage
        check_maxp_field (raw_maxp, 20, 0); // maxFunctionDefs
        check_maxp_field (raw_maxp, 22, 0); // maxInstructionDefs
        check_maxp_field (raw_maxp, 24, 0); // maxStackElements
        check_maxp_field (raw_maxp, 26, 0); // maxSizeOfInstructions
      }

      hb_blob_destroy (maxp_blob);
    }
    [Fact]
        public void test_subset_GLYF(){
      byte[] maxp_data = [0, 0, 80, 0, 0, 1, 0];
      byte[] head_data = CBytes(54, [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 95, 15, 60, 245, 0, 0, 3, 232, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0]);
      byte[] loca_data = CBytes(8, [0, 0, 0, 0, 0, 0, 0, 1]);
      byte[] glyf_data = [0, 0];

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face, "head", head_data);
      HB_FACE_ADD_TABLE (face, "glyf", glyf_data);
      HB_FACE_ADD_TABLE (face, "loca", loca_data);
      HB_FACE_ADD_TABLE (face, "GLYF", glyf_data);
      HB_FACE_ADD_TABLE (face, "LOCA", loca_data);

      Set glyphs = hb_set_create ();
      hb_set_add (glyphs, 0);
      SubsetInput input = hb_subset_test_create_input_from_glyphs (glyphs);
      hb_set_add (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG),
    	      HB_TAG ('g','l','y','f'));
      hb_set_add (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG),
    	      HB_TAG ('l','o','c','a'));
      Face subset = hb_subset_test_create_subset (face,
    						    input);
      hb_set_destroy (glyphs);

      Blob blob = hb_face_reference_table (subset, HB_TAG ('G','L','Y','F'));
      g_assert_cmpuint (hb_blob_get_length (blob), ">", 0);
      hb_blob_destroy (blob);
      blob = hb_face_reference_table (subset, HB_TAG ('L','O','C','A'));
      g_assert_cmpuint (hb_blob_get_length (blob), ">", 0);
      hb_blob_destroy (blob);
      blob = hb_face_reference_table (subset, HB_TAG ('g','l','y','f'));
      g_assert_cmpuint (hb_blob_get_length (blob), "==", 0);
      hb_blob_destroy (blob);
      blob = hb_face_reference_table (subset, HB_TAG ('l','o','c','a'));
      g_assert_cmpuint (hb_blob_get_length (blob), "==", 0);
      hb_blob_destroy (blob);
      blob = hb_face_reference_table (subset, HB_TAG ('h','e','a','d'));
      uint length = default;
      byte[] data = hb_blob_get_data (blob, ref length);
      g_assert_cmpuint (length, ">=", 52);
      g_assert_cmpuint (data[50], "==", 0);
      g_assert_cmpuint (data[51], "==", 0);
      hb_blob_destroy (blob);

      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    [Fact(Skip = "beyond-64k MAXP/GLYF/LOCA are not supported yet")]
        public void test_subset_GLYF_high_gid(){
      byte[] MAXP_data = [0, 0, 80, 0, 1, 0, 2, 0];
      byte[] head_data = CBytes(54, [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 95, 15, 60, 245, 0, 0, 3, 232, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0]);
      byte[] GLYF_data = CBytes(21, [0, 1, 0, 1, 0, 2, 0, 4, 0, 6, 0, 2, 0, 0, 49, 182, 150, 10, 10, 10, 10]);

      const uint num_glyphs = 0x10002;
      const uint loca_length = (num_glyphs + 1) * 4;
      byte[] LOCA_data = new byte[loca_length];
      LOCA_data[loca_length - 1] = (byte)GLYF_data.Length;

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "MAXP", MAXP_data);
      HB_FACE_ADD_TABLE (face, "head", head_data);
      HB_FACE_ADD_TABLE (face, "GLYF", GLYF_data);
      Blob blob = hb_blob_create (LOCA_data, loca_length,
    				    HB_MEMORY_MODE_WRITABLE, null, null);
      g_assert_true (hb_face_builder_add_table (face, HB_TAG ('L','O','C','A'), blob));
      hb_blob_destroy (blob);

      g_assert_cmpuint (hb_face_get_glyph_count (face), "==", num_glyphs);
      Font font = hb_font_create (face);
      GlyphExtents extents = default;
      g_assert_true (hb_font_get_glyph_extents (font, 0x10001, ref extents));
      g_assert_cmpint (extents.Width, "==", 3);
      hb_font_destroy (font);

      Set glyphs = hb_set_create ();
      hb_set_add (glyphs, 0x10001);
      Face subset = hb_subset_test_create_subset (
          face, hb_subset_test_create_input_from_glyphs (glyphs));
      hb_set_destroy (glyphs);

      g_assert_cmpuint (hb_face_get_glyph_count (subset), "==", 2);
      font = hb_font_create (subset);
      g_assert_true (hb_font_get_glyph_extents (font, 1, ref extents));
      g_assert_cmpint (extents.Width, "==", 3);
      hb_font_destroy (font);

      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_glyf(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Roboto-Regular.ac.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 99);
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_maxp_num_glyphs(face_abc_subset, 3, true);
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('g','l','y','f'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_glyf_set_overlaps_flag(){
      Face face_abcAE = hb_test_open_font_file ("fonts/Roboto-Regular.abcAE.ttf");
      Face face_bAE = hb_test_open_font_file ("fonts/Roboto-Regular.bAE.ttf");

      Set codepoints = hb_set_create();
      Face face_abcAE_subset;
      hb_set_add (codepoints, 32);
      hb_set_add (codepoints, 98);
      hb_set_add (codepoints, 508);

      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_SET_OVERLAPS_FLAG);
      face_abcAE_subset = hb_subset_test_create_subset (face_abcAE, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_bAE, face_abcAE_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_bAE, face_abcAE_subset, HB_TAG ('g','l','y','f'));

      hb_face_destroy (face_abcAE_subset);
      hb_face_destroy (face_abcAE);
      hb_face_destroy (face_bAE);
    }

    [Fact]
        public void test_subset_glyf_with_input_glyphs(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Roboto-Regular.ac.ttf");

      Set glyphs = hb_set_create();
      Face face_abc_subset;
      hb_set_add (glyphs, 1);
      hb_set_add (glyphs, 3);
      face_abc_subset =
          hb_subset_test_create_subset (face_abc, hb_subset_test_create_input_from_glyphs (glyphs));
      hb_set_destroy (glyphs);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('g','l','y','f'));
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('l','o','c', 'a'));
      check_maxp_num_glyphs(face_abc_subset, 3, true);

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_glyf_with_components(){
      Face face_components = hb_test_open_font_file ("fonts/Roboto-Regular.components.ttf");
      Face face_subset = hb_test_open_font_file ("fonts/Roboto-Regular.components.subset.ttf");

      Set codepoints = hb_set_create();
      Face face_generated_subset;
      hb_set_add (codepoints, 0x1fc);
      face_generated_subset = hb_subset_test_create_subset (face_components, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_subset, face_generated_subset, HB_TAG ('g','l','y','f'));
      hb_subset_test_check (face_subset, face_generated_subset, HB_TAG ('l','o','c', 'a'));
      check_maxp_num_glyphs(face_generated_subset, 4, true);

      hb_face_destroy (face_generated_subset);
      hb_face_destroy (face_subset);
      hb_face_destroy (face_components);
    }

    [Fact]
        public void test_subset_glyf_with_gsub(){
      Face face_fil = hb_test_open_font_file ("fonts/Roboto-Regular.gsub.fil.ttf");
      Face face_fi = hb_test_open_font_file ("fonts/Roboto-Regular.gsub.fi.ttf");
      SubsetInput input;
      Face face_subset;

      Set codepoints = hb_set_create();
      hb_set_add (codepoints, 102); // f
      hb_set_add (codepoints, 105); // i

      input = hb_subset_test_create_input (codepoints);
      hb_set_destroy (codepoints);
      hb_set_del (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG('G', 'S', 'U', 'B'));
      hb_set_del (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG('G', 'P', 'O', 'S'));
      hb_set_del (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG('G', 'D', 'E', 'F'));

      face_subset = hb_subset_test_create_subset (face_fil, input);

      hb_subset_test_check (face_fi, face_subset, HB_TAG ('g','l','y','f'));
      hb_subset_test_check (face_fi, face_subset, HB_TAG ('l','o','c', 'a'));
      check_maxp_num_glyphs(face_subset, 5, true);

      hb_face_destroy (face_subset);
      hb_face_destroy (face_fi);
      hb_face_destroy (face_fil);
    }

    [Fact]
        public void test_subset_glyf_without_gsub(){
      Face face_fil = hb_test_open_font_file ("fonts/Roboto-Regular.gsub.fil.ttf");
      Face face_fi = hb_test_open_font_file ("fonts/Roboto-Regular.nogsub.fi.ttf");
      SubsetInput input;
      Face face_subset;

      Set codepoints = hb_set_create();
      hb_set_add (codepoints, 102); // f
      hb_set_add (codepoints, 105); // i

      input = hb_subset_test_create_input (codepoints);
      hb_set_destroy (codepoints);
      hb_set_add (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG('G', 'S', 'U', 'B'));
      hb_set_add (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG('G', 'P', 'O', 'S'));
      hb_set_add (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG('G', 'D', 'E', 'F'));

      face_subset = hb_subset_test_create_subset (face_fil, input);

      hb_subset_test_check (face_fi, face_subset, HB_TAG ('g','l','y','f'));
      hb_subset_test_check (face_fi, face_subset, HB_TAG ('l','o','c', 'a'));
      check_maxp_num_glyphs(face_subset, 3, true);

      hb_face_destroy (face_subset);
      hb_face_destroy (face_fi);
      hb_face_destroy (face_fil);
    }

    [Fact]
        public void test_subset_glyf_noop(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 98);
      hb_set_add (codepoints, 99);
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_maxp_num_glyphs(face_abc_subset, 4, true);
      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('g','l','y','f'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_glyf_strip_hints_simple(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Roboto-Regular.ac.nohints.ttf");

      Set codepoints = hb_set_create();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      face_abc_subset = hb_subset_test_create_subset (face_abc, input);
      hb_set_destroy (codepoints);

      check_maxp_num_glyphs(face_abc_subset, 3, false);
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('g','l','y','f'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_glyf_strip_hints_composite(){
      Face face_components = hb_test_open_font_file ("fonts/Roboto-Regular.components.ttf");
      Face face_subset = hb_test_open_font_file ("fonts/Roboto-Regular.components.1fc.nohints.ttf");

      Set codepoints = hb_set_create();
      SubsetInput input;
      Face face_generated_subset;
      hb_set_add (codepoints, 0x1fc);
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);

      face_generated_subset = hb_subset_test_create_subset (face_components, input);
      hb_set_destroy (codepoints);

      check_maxp_num_glyphs(face_generated_subset, 4, false);
      hb_subset_test_check (face_subset, face_generated_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_subset, face_generated_subset, HB_TAG ('g','l','y','f'));

      hb_face_destroy (face_generated_subset);
      hb_face_destroy (face_subset);
      hb_face_destroy (face_components);
    }

    [Fact]
        public void test_subset_glyf_strip_hints_invalid(){
      Face face = hb_test_open_font_file ("../fuzzing/fonts/oom-ccc61c92d589f895174cdef6ff2e3b20e9999a1a");

      Set codepoints = hb_set_create();
      uint[] text = [
        'A', 'B', 'C', 'D', 'E', 'X', 'Y', 'Z', '1', '2',
        '3', '@', '_', '%', '&', ')', '*', '$', '!'
      ];
      uint i = default;
      SubsetInput input;
      Face face_subset;

      for (i = 0; i < text.Length; i++)
      {
        hb_set_add (codepoints, text[i]);
      }

      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      hb_set_destroy (codepoints);

      face_subset = hb_subset_or_fail (face, input);
      g_assert_null (face_subset);

      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_glyf_retain_gids(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Roboto-Regular.ac.retaingids.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 99);

      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_abc_subset = hb_subset_test_create_subset (face_abc, input);
      hb_set_destroy (codepoints);

      check_maxp_num_glyphs(face_abc_subset, 4, true);
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('g','l','y','f'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_glyf_retain_gids_truncates(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_a = hb_test_open_font_file ("fonts/Roboto-Regular.a.retaingids.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);

      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_abc_subset = hb_subset_test_create_subset (face_abc, input);
      hb_set_destroy (codepoints);

      check_maxp_num_glyphs(face_abc_subset, 2, true);
      hb_subset_test_check (face_a, face_abc_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_a, face_abc_subset, HB_TAG ('g','l','y','f'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_a);
    }
    [Fact]
        public void test_subset_glyf_iftb_requirements(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Variable.abc.ttf");
      Face face_long_loca = hb_test_open_font_file ("fonts/Roboto-Variable.abc.long_loca.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 98);
      hb_set_add (codepoints, 99);

      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_IFTB_REQUIREMENTS);
      face_abc_subset = hb_subset_test_create_subset (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_long_loca, face_abc_subset, HB_TAG ('l','o','c', 'a'));
      hb_subset_test_check (face_long_loca, face_abc_subset, HB_TAG ('g','l','y','f'));
      hb_subset_test_check (face_long_loca, face_abc_subset, HB_TAG ('g','v','a','r'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_long_loca);

    }

    // TODO(grieger): test for long loca generation.

    [Fact(Skip = "needs the instancer")]
        public void test_subset_glyf_zero_contour_instructions(){
      Face face = hb_test_open_font_file ("fonts/empty-hinted.ttf");
      /* No instance, partial instance, full instance, and pinning at default. */
      for (uint instance = 0; instance < 4; instance++)
        for (uint no_hinting = 0; no_hinting < 2; no_hinting++)
        {
          SubsetInput input = hb_subset_input_create_or_fail ();
          hb_set_add (hb_subset_input_glyph_set (input), 1);
          hb_subset_input_set_flags (input, no_hinting != 0 ? HB_SUBSET_FLAGS_NO_HINTING : HB_SUBSET_FLAGS_DEFAULT);
          if (instance != 0)
            g_assert_true (hb_subset_input_pin_axis_location (input, face,
                          HB_TAG ('w','g','h','t'), instance == 3 ? 0f : 1f));
          if (instance >= 2)
            g_assert_true (hb_subset_input_pin_axis_location (input, face,
                          HB_TAG ('w','d','t','h'), 0f));
          Face subset = hb_subset_test_create_subset (face, input);
          uint length = default;
          byte[] data;
          if (instance != 0)
          {
            Blob head = hb_face_reference_table (subset, HB_TAG ('h','e','a','d'));
            length = default;
            data = hb_blob_get_data (head, ref length);
            byte[] zero_bounds = new byte[8]; new byte[] {0}.CopyTo(zero_bounds, 0);
            g_assert_cmpuint (length, ">=", 44);
            g_assert_cmpmem (data.AsSpan (36), 8, zero_bounds, 8);
            hb_blob_destroy (head);
          }
          Blob blob = hb_face_reference_table (subset, HB_TAG ('g','l','y','f'));
          data = hb_blob_get_data (blob, ref length);
          if (no_hinting == 0)
          {
            byte[] instructions = [0xb0, 1, 0x21];
            g_assert_cmpuint (length, ">=", 15);
            g_assert_cmpuint (data[0], "==", 0);
            g_assert_cmpuint (data[1], "==", 0);
            g_assert_cmpuint (data[10], "==", 0);
            g_assert_cmpuint (data[11], "==", (uint)instructions.Length);
            g_assert_cmpmem (data.AsSpan (12), instructions.Length, instructions, instructions.Length);
          }
          else if (length >= 12)
          {
            g_assert_cmpuint (data[10], "==", 0);
            g_assert_cmpuint (data[11], "==", 0);
          }
          hb_blob_destroy (blob);
          Font font = hb_font_create (subset);
          hb_ot_font_set_funcs (font);
          g_assert_cmpint (hb_font_get_glyph_h_advance (font, 1), "==",
                          instance == 1 || instance == 2 ? 550 : 500);
          hb_font_destroy (font);
          hb_face_destroy (subset);
        }
      hb_face_destroy (face);
    }

    [Fact(Skip = "needs the instancer")]
        public void test_subset_glyf_recompute_default_instance_bounds(){
      Face source = hb_test_open_font_file ("fonts/glyf-default-instance-bounds.ttf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_glyph_set (input), 0, 2);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      g_assert_true (hb_subset_input_pin_axis_location (input, source,
                      HB_TAG ('w','g','h','t'), 0.5f));
      Face partial = hb_subset_test_create_subset (source, input);

      Font font = hb_font_create (partial);
      hb_ot_font_set_funcs (font);
      GlyphExtents extents = default;
      g_assert_true (hb_font_get_glyph_extents (font, 2, ref extents));
      g_assert_cmpint (extents.XBearing + extents.Width, "==", 11);
      hb_font_destroy (font);

      input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_glyph_set (input), 0, 2);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      g_assert_true (hb_subset_input_pin_all_axes_to_default (input, partial));
      Face full = hb_subset_test_create_subset (partial, input);
      font = hb_font_create (full);
      hb_ot_font_set_funcs (font);
      /* Partial instancing stores the child's xMax 10.5 as 11 and the component
       * offset 0.5 as 1. Recomputing at the new default must therefore give 12. */
      g_assert_true (hb_font_get_glyph_extents (font, 2, ref extents));
      g_assert_cmpint (extents.XBearing + extents.Width, "==", 12);
      hb_font_destroy (font);
      hb_face_destroy (full);
      hb_face_destroy (partial);
      hb_face_destroy (source);
    }

    [Fact(Skip = "needs the instancer")]
        public void test_subset_glyf_instance_coord_overflow(){
      /* gvar deltas push instanced coordinates, component offsets and phantom
       * advances past the integer ranges the glyf instancer narrows them to.
       * Without a clamp this is an out-of-range float-to-int conversion (UB).
       * The fixture triggers every narrowing site in one pin: compW the WORD
       * component-offset int16 cast, compB the byte-branch int cast, simp a
       * contour point, simpP the sidebearing/advance math in update_mtx. */
      Face source = hb_test_open_font_file ("fonts/glyf-instance-coord-overflow.ttf");

      /* The int16/int narrowing sites still produce a valid instance; the
       * component offset is clamped into range rather than wrapping. */
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_glyph_set (input), 0, 3);
      g_assert_true (hb_subset_input_pin_axis_location (input, source,
                      HB_TAG ('w','g','h','t'), 1000.0f));
      Face subset = hb_subset_test_create_subset (source, input);
      Blob glyf = hb_face_reference_table (subset, HB_TAG ('g','l','y','f'));
      uint length = 0;
      hb_blob_get_data (glyf, ref length);
      g_assert_cmpuint (length, ">", 0);
      hb_blob_destroy (glyf);
      hb_face_destroy (subset);

      /* Including the phantom-advance glyph exercises update_mtx. The absurd
       * advance may make the instance fail to build, which is fine; it must not
       * invoke undefined behavior on the way (caught by the CI UBSan job). */
      input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_glyph_set (input), 0, 5);
      g_assert_true (hb_subset_input_pin_axis_location (input, source,
                      HB_TAG ('w','g','h','t'), 1000.0f));
      Face full = hb_subset_or_fail (source, input);
      if (full is not null)
        hb_face_destroy (full);
      hb_subset_input_destroy (input);

      hb_face_destroy (source);
    }

    [Fact]
        public void test_subset_glyf_aliased_loca(){
      /* A loca of 0, 16, 0, 16, ...: every even glyph is the same 16 bytes and
       * every odd one starts after its end, so reads as empty. */
      const int  num_glyphs = 101 ;
      byte[] maxp_data = [0x00, 0x00, 0x50, 0x00, 0x00, num_glyphs];
      byte[] head_data = new byte[54]; new byte[] {
        0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x5F, 0x0F, 0x3C, 0xF5, 0x00, 0x00, 0x03, 0xE8,
      }.CopyTo(head_data, 0);
      byte[] glyf_data = new byte[16]; new byte[] {
        0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x31,
      }.CopyTo(glyf_data, 0);
      byte[] loca_data = new byte[2 * (num_glyphs + 1)];
      for (uint i = 1; i <= num_glyphs; i += 2)
        loca_data[2 * i + 1] = (byte)(glyf_data.Length / 2);

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face, "head", head_data);
      HB_FACE_ADD_TABLE (face, "glyf", glyf_data);
      HB_FACE_ADD_TABLE (face, "loca", loca_data);

      /* A few glyphs sharing the same bytes are each copied out. */
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_glyph_set (input), 0, 4);
      Face subset = hb_subset_test_create_subset (face, input);
      Blob blob = hb_face_reference_table (subset, HB_TAG ('g','l','y','f'));
      g_assert_cmpuint (hb_blob_get_length (blob), "==", (uint)(2 * glyf_data.Length));
      hb_blob_destroy (blob);
      hb_face_destroy (subset);

      /* Enough of them to add up to many times the table are rejected. */
      input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_glyph_set (input), 0, num_glyphs - 1);
      g_assert_null (hb_subset_plan_create_or_fail (face, input));
      g_assert_null (hb_subset_or_fail (face, input));
      hb_subset_input_destroy (input);

      hb_face_destroy (face);
    }

    private static uint add_composite_glyph(Span<byte> p, uint count, uint component){
      p[..10].Clear ();
      p[0] = p[1] = 0xFF; /* numberOfContours -1 */
      for (uint i = 0; i < count; i++)
      {
        Span<byte> r = p[(int)(10 + i * 6)..];
        r[0] = 0;
        r[1] = (byte)(0x02 | (i + 1 < count ? 0x20 : 0)); /* ARGS_ARE_XY_VALUES [| MORE_COMPONENTS] */
        r[2] = (byte)(component >> 8);
        r[3] = (byte)(component & 0xFF);
        r[4] = r[5] = 1;
      }
      return 10 + count * 6;
    }

    [Fact(Skip = "needs the instancer")]
        public void test_subset_glyf_instancing_budget(){
      /* gid 1 is a simple glyph of 4 or 4096 points, gid 2
       * uses it three times, gid 3..64 each wrap the previous glyph, and 1000
       * top-level glyphs wrap gid 64.  No glyph exceeds a per-glyph limit, but
       * instancing loads the shared chain again for every top-level glyph, so
       * the table as a whole must be bounded by one work budget. */
      byte[] maxp_data = [0, 0, 80, 0, 4, 41, 0];
      byte[] head_data = CBytes(54, [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 95, 15, 60, 245, 0, 0, 3, 232, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0]);
      byte[] fvar_data = [0, 1, 0, 0, 0, 16, 0, 2, 0, 1, 0, 20, 0, 0, 0, 8, 119, 103, 104, 116, 0, 100, 0, 0, 1, 144, 0, 0, 3, 132, 0, 0, 0, 0, 1, 0, 0];
      const uint num_glyphs = 1065;

      for (uint heavy = 0; heavy < 2; heavy++)
      {
        uint flag_pairs = heavy != 0 ? 16u : 1u;
        byte[] glyf_data = new byte[14 + 2 * flag_pairs + 28 + 62 * 16 + 1000 * 16];
        byte[] loca_data = new byte[4 * (num_glyphs + 1)];
        uint offset = 0;
        for (uint gid = 0; gid < num_glyphs; gid++)
        {
          Span<byte> p = glyf_data.AsSpan ((int)offset);
          loca_data[gid * 4 + 2] = (byte)(offset >> 8);
          loca_data[gid * 4 + 3] = (byte)(offset & 0xFF);
          if (gid == 1)
          {
    	p[1] = 1; /* numberOfContours */
    	p[10] = (byte)((flag_pairs * 256 - 1) >> 8); /* endPtsOfContours[0] */
    	p[11] = (byte)(heavy != 0 ? 0xFF : 0x03);
    	for (uint i = 0; i < flag_pairs; i++)
    	{
    	  p[(int)(14 + i * 2)] = 0x39; /* ON_CURVE | X_SAME | Y_SAME | REPEAT */
    	  p[(int)(15 + i * 2)] = (byte)(heavy != 0 ? 0xFF : 0x03);
    	}
    	offset += 14 + 2 * flag_pairs;
          }
          else if (gid == 2)
    	offset += add_composite_glyph (p, 3, 1);
          else if (gid >= 3)
    	offset += add_composite_glyph (p, 1, gid <= 64 ? gid - 1 : 64);
        }
        loca_data[num_glyphs * 4 + 1] = (byte)(offset >> 16);
        loca_data[num_glyphs * 4 + 2] = (byte)(offset >> 8);
        loca_data[num_glyphs * 4 + 3] = (byte)(offset & 0xFF);

        Face face = hb_face_builder_create ();
        HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
        HB_FACE_ADD_TABLE (face, "head", head_data);
        HB_FACE_ADD_TABLE (face, "fvar", fvar_data);
        Blob blob = hb_blob_create_or_fail (glyf_data, offset,
    					      HB_MEMORY_MODE_WRITABLE, null, null);
        hb_face_builder_add_table (face, HB_TAG ('g','l','y','f'), blob);
        hb_blob_destroy (blob);
        blob = hb_blob_create_or_fail (loca_data, 4 * (num_glyphs + 1),
    				   HB_MEMORY_MODE_WRITABLE, null, null);
        hb_face_builder_add_table (face, HB_TAG ('l','o','c','a'), blob);
        hb_blob_destroy (blob);

        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_set_add_range (hb_subset_input_glyph_set (input), 0, num_glyphs - 1);
        g_assert_true (hb_subset_input_pin_axis_location (input, face, HB_TAG ('w','g','h','t'), 500f));
        Face subset = hb_subset_test_create_subset (face, input);

        /* Both valid instances fit; exhaustion is tested with a controlled
         * budget in test-subset-glyf-budget. */
        blob = hb_face_reference_table (subset, HB_TAG ('g','l','y','f'));
        g_assert_cmpuint (hb_blob_get_length (blob), ">", 0);
        hb_blob_destroy (blob);

        hb_face_destroy (subset);
        hb_face_destroy (face);
      }
    }


    [Fact]
        public void test_subset_glyf_missing_component(){
      /* A closure limit may retain a composite without visiting its children.
       * Leaving an old component ID in a compacted subset can point at an
       * unrelated glyph, or even turn an acyclic source into a cycle. */
      for (uint extra_roots = 0; extra_roots < 2; extra_roots++)
        for (uint chain = 8; chain <= 80; chain += 72)
        {
          byte[] maxp_data = new byte[6]; new byte[] {0, 0, 0x50, 0, 0, 100}.CopyTo(maxp_data, 0);
          byte[] head_data = new byte[54]; new byte[] {0}.CopyTo(head_data, 0);
          head_data[0] = 0; head_data[1] = 1;
          head_data[12] = 0x5F; head_data[13] = 0x0F;
          head_data[14] = 0x3C; head_data[15] = 0xF5;
          head_data[18] = 3; head_data[19] = 0xE8;
          head_data[51] = 1; /* long loca */
          byte[] glyf_data = new byte[80 * 16];
          byte[] loca_data = new byte[101 * 4];
          uint offset = 0;
          for (uint gid = 0; gid < 100; gid++)
          {
            loca_data[gid * 4 + 2] = (byte)(offset >> 8);
            loca_data[gid * 4 + 3] = (byte)(offset & 0xFF);
            if (gid != 0 && gid <= chain)
              offset += add_composite_glyph (glyf_data.AsSpan ((int)offset), 1, gid - 1);
          }
          loca_data[402] = (byte)(offset >> 8);
          loca_data[403] = (byte)(offset & 0xFF);
          Face face = hb_face_builder_create ();
          byte[][] data = [maxp_data, head_data,
                                glyf_data, loca_data];
          int[] sizes = [maxp_data.Length, head_data.Length,
                              glyf_data.Length, loca_data.Length];
          uint[] tags = [HB_TAG ('m','a','x','p'), HB_TAG ('h','e','a','d'),
                             HB_TAG ('g','l','y','f'), HB_TAG ('l','o','c','a')];
          for (uint i = 0; i < 4; i++)
          {
            Blob blob = hb_blob_create (data[i], sizes[i], HB_MEMORY_MODE_READONLY, null, null);
            hb_face_builder_add_table (face, tags[i], blob);
            hb_blob_destroy (blob);
          }

          SubsetInput input = hb_subset_input_create_or_fail ();
          hb_set_add (hb_subset_input_glyph_set (input), chain);
          /* Raise the operation allowance to isolate the nesting limit. */
          if (extra_roots != 0)
            hb_set_add_range (hb_subset_input_glyph_set (input), 81, 99);
          Face subset = hb_subset_or_fail (face, input);
          if (chain == 8)
            g_assert_nonnull (subset);
          else
            g_assert_null (subset);
          hb_face_destroy (subset);
          hb_subset_input_destroy (input);
          hb_face_destroy (face);
        }
    }
}
