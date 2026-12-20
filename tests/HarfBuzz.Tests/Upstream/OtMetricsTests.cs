// Port of test/api/test-ot-metrics.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtMetricsTests
{
    /* Unit tests for hb-ot-metrics.h */

    [Fact]
        public void test_ot_metrics_get_no_var(){
      Face face = hb_test_open_font_file ("fonts/cpal-v0.ttf");
      Font font = hb_font_create (face);
      int value = default;
      g_assert_true (hb_ot_metrics_get_position (font, MetricsTag.HorizontalAscender, ref value));
      g_assert_cmpint (value, "==", 1000);
      g_assert_cmpint (hb_ot_metrics_get_x_variation (font, MetricsTag.HorizontalAscender), "==", 0);
      g_assert_cmpint (hb_ot_metrics_get_y_variation (font, MetricsTag.HorizontalAscender), "==", 0);
      g_assert_cmpint (hb_ot_metrics_get_x_variation (font, MetricsTag.XHeight), "==", 0);
      // g_assert_cmpint ((int) hb_ot_metrics_get_variation (font, MetricsTag.HorizontalAscender), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_ot_metrics_get_var(){
      Face face = hb_test_open_font_file ("fonts/TestCFF2VF.otf");
      Font font = hb_font_create (face);
      int value = default;
      g_assert_true (hb_ot_metrics_get_position (font, MetricsTag.XHeight, ref value));
      g_assert_cmpint (value, "==", 486);
      g_assert_cmpint (hb_ot_metrics_get_x_variation (font, MetricsTag.HorizontalAscender), "==", 0);
      g_assert_cmpint (hb_ot_metrics_get_y_variation (font, MetricsTag.HorizontalAscender), "==", 0);
      g_assert_cmpint (hb_ot_metrics_get_x_variation (font, MetricsTag.XHeight), "==", 0);
      float[] coords = [100f];
      hb_font_set_var_coords_design (font, coords, 1);
      g_assert_true (hb_ot_metrics_get_position (font, MetricsTag.XHeight, ref value));
      g_assert_cmpint (value, "==",  478);
      g_assert_cmpint (hb_ot_metrics_get_x_variation (font, MetricsTag.HorizontalAscender), "==", 0);
      g_assert_cmpint (hb_ot_metrics_get_y_variation (font, MetricsTag.HorizontalAscender), "==", 0);
      g_assert_cmpint (hb_ot_metrics_get_x_variation (font, MetricsTag.XHeight), "==", -8);
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_ot_metrics_get_with_fallback(){
      /* No vhea table: vertical metrics are synthesized. */
      Face face = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Font font = hb_font_create (face);
      FontExtents extents = default;
      int value = default;

      g_assert_false (hb_ot_metrics_get_position (font, MetricsTag.VerticalAscender, ref value));
      g_assert_false (hb_ot_metrics_get_position (font, MetricsTag.VerticalDescender, ref value));

      hb_font_get_extents_for_direction (font, Direction.TopToBottom, ref extents);
      g_assert_cmpint (extents.Ascender, "!=", extents.Descender);

      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.VerticalAscender, ref value);
      g_assert_cmpint (value, "==", extents.Ascender);
      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.VerticalDescender, ref value);
      g_assert_cmpint (value, "==", extents.Descender);
      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.VerticalLineGap, ref value);
      g_assert_cmpint (value, "==", extents.LineGap);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_ot_metrics_get_position_with_fallback_null(){
      Face face = hb_test_open_font_file ("fonts/cpal-v0.ttf");
      Font font = hb_font_create (face);
      int value = default;

      /* position may be null whether the metric is found, found but zero, or synthesized. */
      g_assert_true (hb_ot_metrics_get_position (font, MetricsTag.HorizontalAscender, null));
      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.HorizontalAscender, null);
      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.UnderlineSize, null);
      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.VerticalAscender, null);
      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.XHeight, null);

      hb_ot_metrics_get_position_with_fallback (font, MetricsTag.HorizontalAscender, ref value);
      g_assert_cmpint (value, "==", 1000);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }
}
