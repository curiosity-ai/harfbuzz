// Port of test/api/test-subset-os2.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetOs2Tests
{
    [Fact]
        public void test_subset_os2(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_b = hb_test_open_font_file ("fonts/Roboto-Regular.b.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 98);
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_b, face_abc_subset, HB_TAG ('O','S','/','2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_b);
    }
}
