// Port of test/api/test-subset-sbix.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetSbixTests
{
    /* Unit tests for sbix subsetting */

    [Fact]
        public void test_subset_sbix_noop(){
      Face face_XY = hb_test_open_font_file ("fonts/sbix.ttf");

      Set codepoints = hb_set_create ();
      Face face_XY_subset;
      hb_set_add (codepoints, 88);
      hb_set_add (codepoints, 89);
      face_XY_subset = hb_subset_test_create_subset (face_XY, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_XY, face_XY_subset, HB_TAG ('s','b','i','x'));

      hb_face_destroy (face_XY_subset);
      hb_face_destroy (face_XY);
    }

    [Fact]
        public void test_subset_sbix_keep_one(){
      Face face_XY = hb_test_open_font_file ("fonts/sbix.ttf");
      Face face_X = hb_test_open_font_file ("fonts/sbix_X.ttf");

      Set codepoints = hb_set_create ();
      Face face_X_subset;
      hb_set_add (codepoints, 88);
      face_X_subset = hb_subset_test_create_subset (face_XY, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_X, face_X_subset, HB_TAG ('s','b','i','x'));

      hb_face_destroy (face_X_subset);
      hb_face_destroy (face_XY);
      hb_face_destroy (face_X);
    }

    // TODO: add a test that doesn't use contiguous codepoints.
    // TODO: add a test that keeps no codepoints.
}
