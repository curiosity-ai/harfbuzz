// Port of test/api/test-subset-vmtx.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetVmtxTests
{
    /* Unit tests for hmtx subsetting */

    private static void check_num_vmetrics(Face face, uint expected_num_vmetrics){
      Blob vhea_blob = hb_face_reference_table (face, HB_TAG ('v','h','e','a'));
      Blob vmtx_blob = hb_face_reference_table (face, HB_TAG ('v','m','t','x'));

      uint vhea_len = default;
      byte[] raw_vhea = hb_blob_get_data(vhea_blob, ref vhea_len);
      uint num_vmetrics = (uint)((raw_vhea[vhea_len - 2] << 8) + raw_vhea[vhea_len - 1]);
      g_assert_cmpuint(expected_num_vmetrics, "==", num_vmetrics);

      hb_blob_destroy (vhea_blob);
      hb_blob_destroy (vmtx_blob);
    }

    [Fact]
        public void test_subset_vmtx_simple_subset(){
      Face face_full = hb_test_open_font_file ("fonts/Mplus1p-Regular.660E,6975,73E0,5EA6,8F38,6E05.ttf");
      Face face_subset = hb_test_open_font_file ("fonts/Mplus1p-Regular.660E.ttf");
      Face face_full_subset;

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 0x660E);

      face_full_subset = hb_subset_test_create_subset (face_full, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_num_vmetrics(face_full_subset, 1); /* nothing has same width */
      hb_subset_test_check (face_subset, face_full_subset, HB_TAG ('v','m','t','x'));

      hb_face_destroy (face_full_subset);
      hb_face_destroy (face_full);
      hb_face_destroy (face_subset);
    }

    [Fact]
        public void test_subset_vmtx_noop(){
      Face face_full = hb_test_open_font_file ("fonts/Mplus1p-Regular.660E,6975,73E0,5EA6,8F38,6E05.ttf");
      Face face_full_subset;

      Set codepoints = hb_set_create();
      hb_set_add (codepoints, 0x660E);
      hb_set_add (codepoints, 0x6975);
      hb_set_add (codepoints, 0x73E0);
      hb_set_add (codepoints, 0x5EA6);
      hb_set_add (codepoints, 0x8F38);
      hb_set_add (codepoints, 0x6E05);
      face_full_subset = hb_subset_test_create_subset (face_full, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      check_num_vmetrics(face_full_subset, 1); /* all have the same width */
      hb_subset_test_check (face_full, face_full_subset, HB_TAG ('v','m','t','x'));

      hb_face_destroy (face_full_subset);
      hb_face_destroy (face_full);
    }
}
