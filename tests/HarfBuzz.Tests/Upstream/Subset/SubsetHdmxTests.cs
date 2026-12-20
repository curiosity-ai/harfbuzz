// Port of test/api/test-subset-hdmx.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetHdmxTests
{
    /* Unit tests for hdmx subsetting */


    [Fact]
        public void test_subset_hdmx_simple_subset(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Roboto-Regular.ac.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('h','d','m','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_hdmx_multiple_device_records(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.multihdmx.abc.ttf");
      Face face_a = hb_test_open_font_file ("fonts/Roboto-Regular.multihdmx.a.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_a, face_abc_subset, HB_TAG ('h','d','m','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_a);
    }

    [Fact]
        public void test_subset_hdmx_invalid(){
      Face face = hb_test_open_font_file ("../fuzzing/fonts/crash-ccc61c92d589f895174cdef6ff2e3b20e9999a1a");

      SubsetInput input = hb_subset_input_create_or_fail ();
      Set codepoints = hb_subset_input_unicode_set (input);
      Face subset;

      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');

      subset = hb_subset_or_fail (face, input);
      g_assert_null (subset);

      hb_subset_input_destroy (input);
      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_hdmx_noop(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('h','d','m','x'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }
}
