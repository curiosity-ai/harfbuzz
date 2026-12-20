// Port of test/api/test-ot-extents-cff.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtExtentsCffTests
{
    /* Unit tests for CFF/CFF2 glyph extents */

    [Fact]
        public void test_extents_cff1(){
      Face face = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      bool result = hb_font_get_glyph_extents (font, 1, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 52);
      g_assert_cmpint (extents.YBearing, "==", 498);
      g_assert_cmpint (extents.Width, "==", 381);
      g_assert_cmpint (extents.Height, "==", -510);

      hb_font_destroy (font);

      Face face_j = hb_test_open_font_file ("fonts/SourceHanSans-Regular.41,3041,4C2E.otf");
      g_assert_true (face_j);
      Font font_j = hb_font_create (face_j);
      hb_face_destroy (face_j);
      g_assert_true (font_j);

      bool result_j = hb_font_get_glyph_extents (font_j, 3, ref extents);
      g_assert_true (result_j);

      g_assert_cmpint (extents.XBearing, "==", 34);
      g_assert_cmpint (extents.YBearing, "==", 840);
      g_assert_cmpint (extents.Width, "==", 920);
      g_assert_cmpint (extents.Height, "==", -907);

      hb_font_destroy (font_j);
    }

    [Fact]
        public void test_extents_cff1_flex(){
      Face face = hb_test_open_font_file ("fonts/cff1_flex.otf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      bool result = hb_font_get_glyph_extents (font, 1, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", -20);
      g_assert_cmpint (extents.YBearing, "==", 520);
      g_assert_cmpint (extents.Width, "==", 540);
      g_assert_cmpint (extents.Height, "==", -540);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_extents_cff1_seac(){
      Face face = hb_test_open_font_file ("fonts/cff1_seac.otf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      bool result = hb_font_get_glyph_extents (font, 3, ref extents); /* Agrave */
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 3);
      g_assert_cmpint (extents.YBearing, "==", 861);
      g_assert_cmpint (extents.Width, "==", 538);
      g_assert_cmpint (extents.Height, "==", -861);

      result = hb_font_get_glyph_extents (font, 4, ref extents); /* Udieresis */
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 87);
      g_assert_cmpint (extents.YBearing, "==", 827);
      g_assert_cmpint (extents.Width, "==", 471);
      g_assert_cmpint (extents.Height, "==", -839);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_extents_cff2(){
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      bool result = hb_font_get_glyph_extents (font, 1, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 46);
      g_assert_cmpint (extents.YBearing, "==", 487);
      g_assert_cmpint (extents.Width, "==", 455);
      g_assert_cmpint (extents.Height, "==", -500);

      float[] coords = [600.0f, 50.0f];
      hb_font_set_var_coords_design (font, coords, 2);
      result = hb_font_get_glyph_extents (font, 1, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 38);
      g_assert_cmpint (extents.YBearing, "==", 493);
      g_assert_cmpint (extents.Width, "==", 481);
      g_assert_cmpint (extents.Height, "==", -508);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_extents_cff2_vsindex(){
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype_vsindex.otf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      float[] coords = [800.0f, 50.0f];
      hb_font_set_var_coords_design (font, coords, 2);
      bool result = hb_font_get_glyph_extents (font, 1, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 11);
      g_assert_cmpint (extents.YBearing, "==", 656);
      g_assert_cmpint (extents.Width, "==", 653);
      g_assert_cmpint (extents.Height, "==", -656);

      result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 7);
      g_assert_cmpint (extents.YBearing, "==", 669);
      g_assert_cmpint (extents.Width, "==", 650);
      g_assert_cmpint (extents.Height, "==", -669);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_extents_cff2_vsindex_named_instance(){
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype_vsindex.otf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      hb_font_set_var_named_instance (font, 6); // 6 (BlackMediumContrast): 900, 50
      GlyphExtents extents = default;
      bool result = hb_font_get_glyph_extents (font, 1, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 12);
      g_assert_cmpint (extents.YBearing, "==", 652);
      g_assert_cmpint (extents.Width, "==", 653);
      g_assert_cmpint (extents.Height, "==", -652);

      result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 6);
      g_assert_cmpint (extents.YBearing, "==", 675);
      g_assert_cmpint (extents.Width, "==", 647);
      g_assert_cmpint (extents.Height, "==", -675);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_extents_cff2_private_blend_groups(){
      Face face = hb_test_open_font_file ("fonts/cff2-private-blend-groups.otf");
      Font font = hb_font_create (face);
      hb_face_destroy (face);

      for (uint i = 0; i < 2; i++)
      {
        float coordinate = i * 0.5f;
        hb_font_set_var_coords_design (font, [coordinate], 1);
        GlyphExtents extents = default;
        g_assert_true (hb_font_get_glyph_extents (font, 1, ref extents));
        g_assert_cmpint (extents.XBearing, "==", 10);
        g_assert_cmpint (extents.YBearing, "==", 110);
        g_assert_cmpint (extents.Width, "==", 40);
        g_assert_cmpint (extents.Height, "==", -90);
      }
      hb_font_destroy (font);
    }
}
