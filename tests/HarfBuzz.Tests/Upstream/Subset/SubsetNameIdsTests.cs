// Port of test/api/test-subset-nameids.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetNameIdsTests
{
    [Fact]
        public void test_subset_nameids(){
      Face face_origin = hb_test_open_font_file ("fonts/nameID.origin.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/nameID.expected.ttf");

      Set name_ids = hb_set_create();
      Face face_subset;
      hb_set_add (name_ids, 0);
      hb_set_add (name_ids, 9);
      face_subset = hb_subset_test_create_subset (face_origin, hb_subset_test_create_input_from_nameids (name_ids));
      hb_set_destroy (name_ids);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('n','a','m','e'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_origin);
      hb_face_destroy (face_expected);
    }

    [Fact]
        public void test_subset_nameids_with_dup_strs(){
      Face face_origin = hb_test_open_font_file ("fonts/nameID.dup.origin.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/nameID.dup.expected.ttf");

      Set name_ids = hb_set_create();
      Face face_subset;
      hb_set_add (name_ids, 1);
      hb_set_add (name_ids, 3);
      face_subset = hb_subset_test_create_subset (face_origin, hb_subset_test_create_input_from_nameids (name_ids));
      hb_set_destroy (name_ids);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('n','a','m','e'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_origin);
      hb_face_destroy (face_expected);
    }

    [Fact]
        public void test_subset_name_overrides(){
      Face face_origin = hb_test_open_font_file ("fonts/nameID.origin.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/nameID.override.expected.ttf");

      string str1 = "Roboto Test";
      string str1_3 = "Roboto Test unicode platform";
      string str2 = "Bold";
      string str6 = "Roboto-Bold";
      string str12 = "Non ascii test Ü";
      string str16 = "Roboto-test-inserting";

      Set name_ids = hb_set_create();
      Face face_subset;
      hb_set_add_range (name_ids, 0, 13);

      SubsetInput subset_input = hb_subset_test_create_input_from_nameids (name_ids);
      /* Override the same record twice; only the last string must survive (and the first must not leak). */
      hb_subset_input_override_name_table (subset_input, 1, 1, 0, 0, "Roboto Replaced", -1);
      hb_subset_input_override_name_table (subset_input, 1, 1, 0, 0, str1, -1);
      hb_subset_input_override_name_table (subset_input, 1, 3, 1, 0x409, str1_3, -1);
      hb_subset_input_override_name_table (subset_input, 2, 1, 0, 0, str2, 4);
      hb_subset_input_override_name_table (subset_input, 6, 1, 0, 0, str6, -1);
      hb_subset_input_override_name_table (subset_input, 12, 1, 0, 0, str12, -1);
      hb_subset_input_override_name_table (subset_input, 14, 1, 0, 0, null, -1);
      hb_subset_input_override_name_table (subset_input, 16, 1, 0, 0, str16, -1);

      face_subset = hb_subset_test_create_subset (face_origin, subset_input);
      hb_set_destroy (name_ids);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('n','a','m','e'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_origin);
      hb_face_destroy (face_expected);
    }
}
