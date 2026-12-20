// Port of test/api/test-subset-vvar.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetVvarTests
{
    /* Unit tests for VVAR subsetting */

    [Fact]
        public void test_subset_VVAR_noop(){
      Face face_abc = hb_test_open_font_file("fonts/SourceSerifVariable-Roman-VVAR.abc.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('V','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_VVAR(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSerifVariable-Roman-VVAR.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSerifVariable-Roman-VVAR.ac.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('V','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_VVAR_retaingids(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSerifVariable-Roman-VVAR.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSerifVariable-Roman-VVAR.ac.retaingids.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_abc_subset = hb_subset_test_create_subset (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('V','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }
}
