// Port of test/api/test-font-scale.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class FontScaleTests
{
    /* test for https://github.com/harfbuzz/harfbuzz/issues/3274 */

    [Fact]
        public void test_hb_scale(){
      Face face = hb_test_open_font_file ("fonts/Cantarell.A.otf");
      Font font1 = hb_font_create (face);
      Font font2 = hb_font_create (face);

      double scale = 64 * 1024 * 96.0/72.0;
      hb_font_set_scale (font1, scale, scale);
      hb_font_set_scale (font2, - scale, - scale);

      g_assert_cmpint (hb_font_get_glyph_h_advance (font1, 1), "==", - hb_font_get_glyph_h_advance (font2, 1));

      hb_font_destroy (font1);
      hb_font_destroy (font2);
      hb_face_destroy (face);
    }
}
