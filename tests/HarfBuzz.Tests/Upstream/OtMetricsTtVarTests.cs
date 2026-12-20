// Port of test/api/test-ot-metrics-tt-var.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtMetricsTtVarTests
{
    /* Unit tests for glyph advance widths and extents of TrueType variable fonts */

    [Fact]
        public void test_extents_tt_var(){
      Face face = hb_test_open_font_file ("fonts/SourceSansVariable-Roman-nohvar-41,C1.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      bool result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 10);
      g_assert_cmpint (extents.YBearing, "==", 846);
      g_assert_cmpint (extents.Width, "==", 500);
      g_assert_cmpint (extents.Height, "==", -846);

      float[] coords = [500.0f];
      hb_font_set_var_coords_design (font, coords, 1);
      result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 0);
      g_assert_cmpint (extents.YBearing, "==", 875);
      g_assert_cmpint (extents.Width, "==", 551);
      g_assert_cmpint (extents.Height, "==", -875);

      /* Fractional bounds are scaled before they are rounded. */
      hb_font_set_scale (font, 10000, 10000);
      result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 3);
      g_assert_cmpint (extents.YBearing, "==", 8741);
      g_assert_cmpint (extents.Width, "==", 5504);
      g_assert_cmpint (extents.Height, "==", -8741);

      hb_font_set_scale (font, -10000, -10000);
      result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", -3);
      g_assert_cmpint (extents.YBearing, "==", -8741);
      g_assert_cmpint (extents.Width, "==", -5504);
      g_assert_cmpint (extents.Height, "==", 8741);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_nohvar(){
      Face face = hb_test_open_font_file ("fonts/SourceSansVariable-Roman-nohvar-41,C1.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      int x = default, y = default;
      hb_font_get_glyph_advance_for_direction(font, 2, Direction.LeftToRight, ref x, ref y);

      g_assert_cmpint (x, "==", 520);
      g_assert_cmpint (y, "==", 0);

      hb_font_get_glyph_advance_for_direction(font, 2, Direction.TopToBottom, ref x, ref y);

      g_assert_cmpint (x, "==", 0);
      g_assert_cmpint (y, "==", -1257);

      float[] coords = [500.0f];
      hb_font_set_var_coords_design (font, coords, 1);
      hb_font_get_glyph_advance_for_direction(font, 2, Direction.LeftToRight, ref x, ref y);

      g_assert_cmpint (x, "==", 551);
      g_assert_cmpint (y, "==", 0);

      hb_font_get_glyph_advance_for_direction(font, 2, Direction.TopToBottom, ref x, ref y);

      g_assert_cmpint (x, "==", 0);
      g_assert_cmpint (y, "==", -1257);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_hvarvvar(){
      Face face = hb_test_open_font_file ("fonts/SourceSerifVariable-Roman-VVAR.abc.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      int x = default, y = default;
      hb_font_get_glyph_advance_for_direction(font, 1, Direction.LeftToRight, ref x, ref y);

      g_assert_cmpint (x, "==", 508);
      g_assert_cmpint (y, "==", 0);

      hb_font_get_glyph_advance_for_direction(font, 1, Direction.TopToBottom, ref x, ref y);

      g_assert_cmpint (x, "==", 0);
      g_assert_cmpint (y, "==", -1000);

      float[] coords = [700.0f];
      hb_font_set_var_coords_design (font, coords, 1);
      hb_font_get_glyph_advance_for_direction(font, 1, Direction.LeftToRight, ref x, ref y);

      g_assert_cmpint (x, "==", 531);
      g_assert_cmpint (y, "==", 0);

      hb_font_get_glyph_advance_for_direction(font, 1, Direction.TopToBottom, ref x, ref y);

      g_assert_cmpint (x, "==", 0);
      g_assert_cmpint (y, "==", -1012);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_anchor(){
      Face face = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.anchor.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      bool result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 56);
      g_assert_cmpint (extents.YBearing, "==", 672);
      g_assert_cmpint (extents.Width, "==", 556);
      g_assert_cmpint (extents.Height, "==", -684);

      float[] coords = [500.0f];
      hb_font_set_var_coords_design (font, coords, 1);
      result = hb_font_get_glyph_extents (font, 2, ref extents);
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 50);
      g_assert_cmpint (extents.YBearing, "==", 668);
      g_assert_cmpint (extents.Width, "==", 593);
      g_assert_cmpint (extents.Height, "==", -680);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_extents_tt_var_comp(){
      Face face = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.modcomp.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      GlyphExtents extents = default;
      float[] coords = [800.0f];
      hb_font_set_var_coords_design (font, coords, 1);

      bool result = default;
      result = hb_font_get_glyph_extents (font, 2, ref extents);	/* Ccedilla, cedilla y-scaled by 0.8, with unscaled component offset */
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 19);
      g_assert_cmpint (extents.YBearing, "==", 663);
      g_assert_cmpint (extents.Width, "==", 519);
      g_assert_cmpint (extents.Height, "==", -895);

      result = hb_font_get_glyph_extents (font, 3, ref extents);	/* Cacute, acute y-scaled by 0.8, with unscaled component offset (default) */
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 19);
      g_assert_cmpint (extents.YBearing, "==", 909);
      g_assert_cmpint (extents.Width, "==", 519);
      g_assert_cmpint (extents.Height, "==", -921);

      result = hb_font_get_glyph_extents (font, 4, ref extents);	/* Ccaron, caron y-scaled by 0.8, with scaled component offset */
      g_assert_true (result);

      g_assert_cmpint (extents.XBearing, "==", 19);
      g_assert_cmpint (extents.YBearing, "==", 866);
      g_assert_cmpint (extents.Width, "==", 519);
      g_assert_cmpint (extents.Height, "==", -878);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_comp_v(){
      Face face = hb_test_open_font_file ("fonts/SourceSansVariable-Roman.modcomp.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      float[] coords = [800.0f];
      hb_font_set_var_coords_design (font, coords, 1);

      int x = default, y = default;
      hb_font_get_glyph_advance_for_direction(font, 2, Direction.TopToBottom, ref x, ref y);	/* No VVAR; 'C' in composite Ccedilla determines metrics */

      g_assert_cmpint (x, "==", 0);
      g_assert_cmpint (y, "==", -991);

      hb_font_get_glyph_origin_for_direction(font, 2, Direction.TopToBottom, ref x, ref y);

      g_assert_cmpint (x, "==", 292);
      g_assert_cmpint (y, "==", 1013);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_gvar_infer(){
      Face face = hb_test_open_font_file ("fonts/TestGVAREight.ttf");
      Font font = hb_font_create (face);
      hb_face_destroy (face);

      int[] coords = [100, 0, 0, 0, 0, 0];
      hb_font_set_var_coords_normalized (font, coords, 6);

      GlyphExtents extents = default;
      g_assert_true (hb_font_get_glyph_extents (font, 4, ref extents));

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_hvar_long_deltas(){
      /* hvar-long-deltas.ttf has an HVAR whose item-variation store uses
       * long-word (int32) advance deltas across three regions that all peak at
       * the axis maximum.  At that location the summed advance delta is about
       * 6e9, so advance + roundf (delta) exceeds the uint range; converting
       * that float to uint in get_advance_with_var_unscaled was undefined
       * behavior.  The value is now saturated instead. */
      Face face = hb_test_open_font_file ("fonts/hvar-long-deltas.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      /* At the default location the delta is zero. */
      g_assert_cmpint (hb_font_get_glyph_h_advance (font, 1), "==", 500);

      /* At the axis extreme the summed delta overflows; the result is clamped. */
      float[] coords = [1.0f];
      hb_font_set_var_coords_design (font, coords, 1);
      g_assert_cmpint (hb_font_get_glyph_h_advance (font, 1), "==", -1);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_comp_use_my_metrics(){
      /* gid 0 is a composite of four USE_MY_METRICS copies of gid 1, a simple
       * glyph declaring 65536 points (and no coordinate data; only the point
       * count is read when fetching an advance).  Without HVAR the advance at a
       * non-default location comes from the phantom points alone, so the
       * components' unloaded contour points must not be transformed or kept
       * around, let alone add up against HB_GLYF_MAX_POINTS. */
      byte[] glyf_data = [(byte)0xFF, (byte)0xFF, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0x02, (byte)0x22, (byte)0, (byte)1, (byte)0, (byte)0, (byte)0x02, (byte)0x22, (byte)0, (byte)1, (byte)0, (byte)0, (byte)0x02, (byte)0x22, (byte)0, (byte)1, (byte)0, (byte)0, (byte)0x02, (byte)0x02, (byte)0, (byte)1, (byte)0, (byte)0, (byte)0, (byte)1, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0xFF, (byte)0xFF, (byte)0, (byte)0];
      byte[] loca_data = [(byte)0, (byte)0, (byte)0, (byte)17, (byte)0, (byte)24]; /* short offsets: 0, 34, 48 */
      byte[] hhea_data = [(byte)0, (byte)1, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0];
      hhea_data[35] = 2; /* numberOfHMetrics */
      byte[] hmtx_data = [(byte)0x02, (byte)0x58, (byte)0, (byte)0, (byte)0x02, (byte)0x58, (byte)0, (byte)0]; /* advance 600 */
      byte[] fvar_data = [(byte)0, (byte)1, (byte)0, (byte)0, (byte)0, (byte)16, (byte)0, (byte)2, (byte)0, (byte)1, (byte)0, (byte)20, (byte)0, (byte)0, (byte)0, (byte)8, (byte)'w', (byte)'g', (byte)'h', (byte)'t', (byte)0, (byte)100, (byte)0, (byte)0, (byte)0x01, (byte)0x90, (byte)0, (byte)0, (byte)0x03, (byte)0x84, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0x01, (byte)0];
      byte[] gvar_data = [(byte)0, (byte)1, (byte)0, (byte)0, (byte)0, (byte)1, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)26, (byte)0, (byte)2, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)26, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0];

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "glyf", glyf_data);
      HB_FACE_ADD_TABLE (face, "loca", loca_data);
      HB_FACE_ADD_TABLE (face, "hhea", hhea_data);
      HB_FACE_ADD_TABLE (face, "hmtx", hmtx_data);
      HB_FACE_ADD_TABLE (face, "fvar", fvar_data);
      HB_FACE_ADD_TABLE (face, "gvar", gvar_data);
      hb_face_set_glyph_count (face, 2);
      Font font = hb_font_create (face);
      hb_face_destroy (face);

      g_assert_cmpint (hb_font_get_glyph_h_advance (font, 0), "==", 600);

      float[] coords = [500.0f];
      hb_font_set_var_coords_design (font, coords, 1);
      g_assert_cmpint (hb_font_get_glyph_h_advance (font, 0), "==", 600);

      hb_font_destroy (font);
    }

    [Fact]
        public void test_advance_tt_var_comp_use_my_metrics_last(){
      /* a80ae54f...ttf has composites with several USE_MY_METRICS components;
       * each one overwrites the phantoms of the previous one, so HarfBuzz takes
       * the advance of the last such component.  Regression for
       * ANT-2026-DQGMHCLX, pinned to HarfBuzz's own glyph metrics: this cannot
       * be a shape .tests line because that suite is also run under
       * --font-funcs=fontations, which resolves these advances differently. */
      Face face = hb_test_open_font_file ("fonts/a80ae54f8ad6577653d6bd370d6a81b37bdd7e79.ttf");
      g_assert_true (face);
      Font font = hb_font_create (face);
      hb_face_destroy (face);
      g_assert_true (font);

      /* Default instance; upem is 1000 so advances are in design units. */
      int[] def_adv = [700, 300, 500, 500, 500, 800];
      for (uint gid = 1; gid <= 6; gid++)
        g_assert_cmpint (hb_font_get_glyph_h_advance (font, gid), "==", def_adv[gid - 1]);

      /* wght=900: the last USE_MY_METRICS component wins, and a component that
       * is not descended into must not strip an earlier sibling's points (glyph
       * 5's advance was 0 before the fix). */
      Variation var = new(new Tag(HB_TAG ('w','g','h','t')), 900.0f);
      hb_font_set_variations (font, ref var, 1);
      int[] adv = [700, 300, 300, 700, 700, 800];
      for (uint gid = 1; gid <= 6; gid++)
        g_assert_cmpint (hb_font_get_glyph_h_advance (font, gid), "==", adv[gid - 1]);

      hb_font_destroy (font);
    }
}
