// Port of test/api/test-subset-drop-tables.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetDropTablesTests
{
    /* Unit tests for hb-subset.cc drop tables functionality */

    [Fact]
        public void test_subset_drop_tables(){
      Face face = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");

      Set codepoints = hb_set_create();
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 99);
      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_set_add (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG ('h', 'd', 'm', 'x'));
      hb_set_add (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG), HB_TAG ('h', 'm', 't', 'x'));
      hb_set_destroy (codepoints);

      Face  subset = hb_subset_or_fail (face, input);
      g_assert_nonnull (subset);

      Blob hdmx = hb_face_reference_table (subset, HB_TAG ('h', 'd', 'm', 'x'));
      Blob hmtx = hb_face_reference_table (subset, HB_TAG ('h', 'm', 't', 'x'));
      Blob cmap = hb_face_reference_table (subset, HB_TAG ('c', 'm', 'a', 'p'));
      g_assert_cmpuint (hb_blob_get_length (hdmx), "==", 0);
      g_assert_cmpuint (hb_blob_get_length (hmtx), "==", 0);
      g_assert_cmpuint (hb_blob_get_length (cmap), ">", 0);
      hb_blob_destroy (hdmx);
      hb_blob_destroy (hmtx);
      hb_blob_destroy (cmap);

      hb_face_destroy (subset);
      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }
}
