// Port of test/api/test-subset-hvar.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetHvarTests
{
    /* Unit tests for HVAR subsetting */

    [Fact]
        public void test_subset_map_HVAR_noop(){
      Face face_abc = hb_test_open_font_file("fonts/AdobeVFPrototype.abc.otf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('H','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_map_HVAR(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/AdobeVFPrototype.ac.otf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('H','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_map_HVAR_retaingids(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/AdobeVFPrototype.ac.retaingids.otf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_abc_subset = hb_subset_test_create_subset (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('H','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_map_modHVAR(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansVariable-Roman-modHVAR.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansVariable-Roman-modHVAR.ac.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('H','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_identity_HVAR_noop(){
      Face face_abc = hb_test_open_font_file("fonts/SourceSansVariable-Roman.abc.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('H','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_identity_HVAR(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.ac.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('H','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_identity_HVAR_retaingids(){
      Face face_abc = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.ac.retaingids.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_abc_subset = hb_subset_test_create_subset (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('H','V','A','R'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }
}
