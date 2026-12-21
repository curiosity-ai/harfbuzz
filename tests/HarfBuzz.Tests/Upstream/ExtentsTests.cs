// Port of test/api/test-extents.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class ExtentsTests
{
    [Fact]
        public void test_glyph_extents_color_v1(){
      Face face;
      Font font;
      GlyphExtents extents = default;
      bool ret = default;

      /* This font contains COLRv1 glyphs with a ClipBox, as well as plain
       * glyphs with no COLR paint. Extents resolve from COLR when the glyph
       * has a paint, and otherwise fall back to the glyph outline. So glyph 0
       * (.notdef), which has an outline, reports its outline extents, while
       * the empty glyph 1 (.space) reports 0,0,0,0.
       */

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_extents (font, 0, ref extents);
      g_assert_true (ret);
      g_assert_true (extents.XBearing ==    51 &&
                     extents.YBearing ==   950 &&
                     extents.Width     ==   410 &&
                     extents.Height    == -1200);

      ret = hb_font_get_glyph_extents (font, 1, ref extents);
      g_assert_true (ret);
      g_assert_true (extents.XBearing == 0 &&
                     extents.YBearing == 0 &&
                     extents.Width     == 0 &&
                     extents.Height    == 0);

      ret = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (ret);
      g_assert_true (extents.XBearing ==   180 &&
                     extents.YBearing ==   960 &&
                     extents.Width     ==  1060 &&
                     extents.Height    == -1220);

      ret = hb_font_get_glyph_extents (font, 3, ref extents);
      g_assert_true (ret);
      g_assert_true (extents.XBearing ==   188 &&
                     extents.YBearing ==   950 &&
                     extents.Width     ==   900 &&
                     extents.Height    == -1200);

      ret = hb_font_get_glyph_extents (font, 4, ref extents);
      g_assert_true (ret);
      g_assert_true (extents.XBearing ==   413 &&
                     extents.YBearing ==    50 &&
                     extents.Width     ==   150 &&
                     extents.Height    ==   -75);

      ret = hb_font_get_glyph_extents (font, 5, ref extents);
      g_assert_true (ret);
      g_assert_true (extents.XBearing ==   638 &&
                     extents.YBearing ==   350 &&
                     extents.Width     ==   600 &&
                     extents.Height    ==  -600);

      ret = hb_font_get_glyph_extents (font, 1000, ref extents);
      g_assert_false (ret);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }


    [Fact]
        public void test_glyph_extents_color_v0(){
      Face face;
      Font font;
      GlyphExtents extents = default;
      bool ret = default;

      /*
       * This font contains a COLRv0 glyph with an empty default glyph
       * to make sure we are getting extents from the COLRv0 layers.
       */

      face = hb_test_open_font_file ("fonts/COLRv0.extents.ttf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_extents (font, 13, ref extents);
      g_assert_true (ret);
      g_assert_true (extents.XBearing == 192 &&
                     extents.YBearing == 574 &&
                     extents.Width     == 731 &&
                     extents.Height    == -759);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }
}
