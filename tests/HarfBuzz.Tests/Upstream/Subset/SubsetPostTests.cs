// Port of test/api/test-subset-post.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetPostTests
{
    /* Unit tests for hmtx subsetting */

    [Fact]
        public void test_post_drops_glyph_names(){
      Face face_full = hb_test_open_font_file ("fonts/Mplus1p-Regular.660E,6975,73E0,5EA6,8F38,6E05.ttf");
      Face face_subset = hb_test_open_font_file ("fonts/Mplus1p-Regular.660E.ttf");
      Face face_full_subset;

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 0x660E);

      face_full_subset = hb_subset_test_create_subset (face_full, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_subset, face_full_subset, HB_TAG ('p','o','s','t'));

      hb_face_destroy (face_full_subset);
      hb_face_destroy (face_full);
      hb_face_destroy (face_subset);
    }
}
