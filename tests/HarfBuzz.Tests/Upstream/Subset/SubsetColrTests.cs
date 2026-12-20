// Port of test/api/test-subset-colr.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetColrTests
{
    /* Unit tests for COLR subsetting */

    [Fact]
        public void test_subset_colr_noop(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, '2');
      hb_set_add (codepoints, 0x3297);
      hb_set_add (codepoints, 0x3299);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_colr_keep_one_colr_glyph(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.default.3297.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x3297);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_colr_keep_mixed_glyph(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.default.32,3299.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, '2');
      hb_set_add (codepoints, 0x3299);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_colr_keep_no_colr_glyph(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.default.32.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, '2');
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    // The remaining tests of test-subset-colr.c (wide scales, clip rounding, negative radii, affine values,
    // sentinel maps, closure overflow, var overflow, layers out of range, shared layers, phantom rows,
    // overlapping palettes) are not ported yet; the subset suites cover COLRv1 instancing byte for byte.
}
