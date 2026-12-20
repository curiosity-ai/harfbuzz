// Port of test/api/test-subset-hmtx.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetHmtxTests
{
    /* Unit tests for hmtx subsetting */

    private static void check_num_hmetrics(Face face, uint expected_num_hmetrics){
      Blob hhea_blob = hb_face_reference_table (face, HB_TAG ('h','h','e','a'));
      Blob hmtx_blob = hb_face_reference_table (face, HB_TAG ('h','m','t','x'));

      // TODO I sure wish I could just use the hmtx table struct!
      uint hhea_len = default;
      byte[] raw_hhea = hb_blob_get_data(hhea_blob, ref hhea_len);
      uint num_hmetrics = (uint)((raw_hhea[hhea_len - 2] << 8) + raw_hhea[hhea_len - 1]);
      g_assert_cmpuint(expected_num_hmetrics, "==", num_hmetrics);

      hb_blob_destroy (hhea_blob);
      hb_blob_destroy (hmtx_blob);
    }

    [Fact]
        public void test_subset_hmtx_simple_subset(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Roboto-Regular.ac.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_num_hmetrics(face_abc_subset, 3); /* nothing has same width */
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('h','m','t','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }


    [Fact]
        public void test_subset_hmtx_monospace(){
      Face face_abc = hb_test_open_font_file ("fonts/Inconsolata-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Inconsolata-Regular.ac.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_num_hmetrics(face_abc_subset, 1); /* everything has same width */
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('h','m','t','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }


    [Fact]
        public void test_subset_hmtx_keep_num_metrics(){
      Face face_abc = hb_test_open_font_file ("fonts/Inconsolata-Regular.abc.widerc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Inconsolata-Regular.ac.widerc.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_num_hmetrics(face_abc_subset, 3); /* c is wider */
      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('h','m','t','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_hmtx_decrease_num_metrics(){
      Face face_abc = hb_test_open_font_file ("fonts/Inconsolata-Regular.abc.widerc.ttf");
      Face face_ab = hb_test_open_font_file ("fonts/Inconsolata-Regular.ab.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_num_hmetrics(face_abc_subset, 1); /* everything left has same width */
      hb_subset_test_check (face_ab, face_abc_subset, HB_TAG ('h','m','t','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ab);
    }

    [Fact]
        public void test_subset_hmtx_noop(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_num_hmetrics(face_abc_subset, 4); /* nothing has same width */
      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('h','m','t','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_invalid_hmtx(){
      Face face = hb_test_open_font_file ("../fuzzing/fonts/crash-e4e0bb1458a91b692eba492c907ae1f94e635480");
      Face subset;

      SubsetInput input = hb_subset_input_create_or_fail ();
      Set codepoints = hb_subset_input_unicode_set (input);
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');

      subset = hb_subset_or_fail (face, input);
      g_assert_null (subset);

      hb_subset_input_destroy (input);
      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    private static uint read_uint(Face face, uint tag, uint offset, uint size){
      Blob blob = hb_face_reference_table (face, tag);
      uint length = default;
      byte[] data = hb_blob_get_data (blob, ref length);
      g_assert_cmpuint (offset + size, "<=", length);

      uint value = 0;
      for (uint i = 0; i < size; i++)
        value = (value << 8) | data[offset + i];

      hb_blob_destroy (blob);
      return value;
    }

    [Fact(Skip = "beyond-64k HHEA/HMTX/VHEA/VMTX tables are not subset yet")]
        public void test_subset_hybrid_hmtx(){
      byte[] maxp_data = [0x00, 0x00, 0x50, 0x00, 0x00, 0x03, 0];
      byte[] MAXP_data = [0x00, 0x00, 0x50, 0x00, 0x00, 0x00, 0x03, 0];
      byte[] hhea_data = new byte[36]; hhea_data[1] = 1; hhea_data[35] = 3;
      byte[] HHEA_data = new byte[38]; HHEA_data[1] = 1; HHEA_data[37] = 3;
      byte[] vhea_data = new byte[36]; vhea_data[1] = 1; vhea_data[35] = 3;
      byte[] VHEA_data = new byte[38]; VHEA_data[1] = 1; VHEA_data[37] = 3;
      byte[] hmtx_data = [
        0, 10, 0, 1,
        0, 20, 0, 2,
        0, 30, 0, 3,
      ];
      byte[] HMTX_data = [
        0, 100, 0, 4,
        0, 200, 0, 5,
        1, 44, 0, 6,
      ];
      byte[] vmtx_data = [
        0, 40, 0, 7,
        0, 50, 0, 8,
        0, 60, 0, 9,
      ];
      byte[] VMTX_data = [
        1, 144, 0, 10,
        1, 244, 0, 11,
        2, 88, 0, 12,
      ];

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face, "MAXP", MAXP_data);
      HB_FACE_ADD_TABLE (face, "hhea", hhea_data);
      HB_FACE_ADD_TABLE (face, "HHEA", HHEA_data);
      HB_FACE_ADD_TABLE (face, "hmtx", hmtx_data);
      HB_FACE_ADD_TABLE (face, "HMTX", HMTX_data);
      HB_FACE_ADD_TABLE (face, "vhea", vhea_data);
      HB_FACE_ADD_TABLE (face, "VHEA", VHEA_data);
      HB_FACE_ADD_TABLE (face, "vmtx", vmtx_data);
      HB_FACE_ADD_TABLE (face, "VMTX", VMTX_data);

      Set glyphs = hb_set_create ();
      hb_set_add (glyphs, 0);
      hb_set_add (glyphs, 2);
      Face subset = hb_subset_test_create_subset (face,
    						    hb_subset_test_create_input_from_glyphs (glyphs));
      hb_set_destroy (glyphs);

      g_assert_cmpuint (read_uint (subset, HB_TAG ('h','h','e','a'), 34, 2), "==", 2);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('H','H','E','A'), 34, 4), "==", 2);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('h','m','t','x'), 0, 2), "==", 10);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('h','m','t','x'), 4, 2), "==", 30);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('H','M','T','X'), 0, 2), "==", 100);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('H','M','T','X'), 4, 2), "==", 300);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('v','h','e','a'), 34, 2), "==", 2);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('V','H','E','A'), 34, 4), "==", 2);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('v','m','t','x'), 0, 2), "==", 40);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('v','m','t','x'), 4, 2), "==", 60);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('V','M','T','X'), 0, 2), "==", 400);
      g_assert_cmpuint (read_uint (subset, HB_TAG ('V','M','T','X'), 4, 2), "==", 600);

      Font font = hb_font_create (subset);
      g_assert_cmpint (hb_font_get_glyph_h_advance (font, 0), "==", 100);
      g_assert_cmpint (hb_font_get_glyph_h_advance (font, 1), "==", 300);
      hb_font_destroy (font);

      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    private static Face create_upper_metrics_face(Face source){
      Face face = hb_face_builder_create ();
      uint count = 64;
      uint[] tags = new uint[count];
      uint total = hb_face_get_table_tags (source, 0, ref count, tags);
      g_assert_cmpuint (count, "==", total);

      for (uint i = 0; i < count; i++)
      {
        if (tags[i] == HB_TAG ('h','h','e','a') ||
    	tags[i] == HB_TAG ('h','m','t','x'))
          continue;

        Blob blob = hb_face_reference_table (source, tags[i]);
        g_assert_true (hb_face_builder_add_table (face, tags[i], blob));
      }

      Blob hhea = hb_face_reference_table (source, HB_TAG ('h','h','e','a'));
      uint hhea_length = default;
      byte[] hhea_data = hb_blob_get_data (hhea, ref hhea_length);
      g_assert_cmpuint (hhea_length, ">=", 36);
      byte[] HHEA_data = new byte[hhea_length + 2];
      hhea_data.AsSpan (0, 34).CopyTo (HHEA_data);
      hhea_data.AsSpan (34).CopyTo (HHEA_data.AsSpan (36));
      Blob HHEA = hb_blob_create (HHEA_data, hhea_length + 2,
    				    HB_MEMORY_MODE_WRITABLE, null, null);
      g_assert_true (hb_face_builder_add_table (face, HB_TAG ('H','H','E','A'), HHEA));

      Blob hmtx = hb_face_reference_table (source, HB_TAG ('h','m','t','x'));
      g_assert_true (hb_face_builder_add_table (face, HB_TAG ('H','M','T','X'), hmtx));
      hb_blob_destroy (hmtx);

      return face;
    }

    private static Face instance_face(Face face){
      SubsetInput input = hb_subset_input_create_or_fail ();
      g_assert_true (hb_subset_input_pin_axis_location (input, face,
    						    HB_TAG ('w','g','h','t'),
    						    900));
      Face? instance = hb_subset_or_fail (face, input);
      g_assert_nonnull (instance);
      hb_subset_input_destroy (input);
      return instance!;
    }

    [Fact(Skip = "beyond-64k HHEA/HMTX tables are not subset yet")]
        public void test_subset_upper_hmtx_after_glyf(){
      Face source = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.abc.ttf");
      Face upper_source = create_upper_metrics_face (source);
      Face expected = instance_face (source);
      Face actual = instance_face (upper_source);

      Font expected_font = hb_font_create (expected);
      Font actual_font = hb_font_create (actual);
      for (uint glyph = 0; glyph < hb_face_get_glyph_count (expected); glyph++)
        g_assert_cmpint (hb_font_get_glyph_h_advance (actual_font, glyph), "==",
    		     hb_font_get_glyph_h_advance (expected_font, glyph));

      hb_font_destroy (actual_font);
      hb_font_destroy (expected_font);
      hb_face_destroy (actual);
      hb_face_destroy (expected);
      hb_face_destroy (upper_source);
      hb_face_destroy (source);
    }
}
