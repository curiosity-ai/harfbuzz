// Port of test/api/test-style.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class StyleTests
{
    private static byte[] B(params int[] v) => [.. v.Select(x => (byte)x)];

    /* Unit tests for hb-style.H */

    private static void assert_cmpfloat(float n1, double n2) => g_assert_cmpint((int)(n1 * 100f), "==", (int)(n2 * 100f));
    private static void assert_cmpfloat(float n1, float n2) => g_assert_cmpint((int)(n1 * 100f), "==", (int)(n2 * 100f));

    [Fact]
        public void test_empty_face(){
      Font empty = hb_font_get_empty ();

      assert_cmpfloat (hb_style_get_value (empty, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (empty, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (empty, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (empty, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (empty, StyleTag.Weight), 400);
    }

    [Fact]
        public void test_regular_face(){
      Face face = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Font font = hb_font_create (face);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 400);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_optical_size_os2(){
      byte[] os2_data = new byte[100];
      os2_data[1] = 5;           /* Version 5. */
      os2_data[97] = 160; /* Lower optical size: 8 points in TWIPs. */
      os2_data[98] = 1;
      os2_data[99] = 224; /* Upper optical size: 24 points in TWIPs. */

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "OS/2", os2_data);
      Font font = hb_font_create (face);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 16);
      hb_font_set_ptem (font, 10);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 10);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_bold_face(){
      Face face = hb_test_open_font_file ("fonts/NotoSans-Bold.ttf");
      Font font = hb_font_create (face);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 700);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }


    [Fact]
        public void test_face_user_setting(){
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype_vsindex.otf");
      Font font = hb_font_create (face);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 389.34f); /* its default weight */
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 0);

      hb_font_set_var_named_instance (font, 0);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 200);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 0);

      hb_font_set_var_named_instance (font, 1);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 300);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 0);

      hb_font_set_var_named_instance (font, 2);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 400);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 0);

      hb_font_set_var_named_instance (font, 3);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight),600);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 0);

      hb_font_set_var_named_instance (font, 4);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 700);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 0);

      hb_font_set_var_named_instance (font, 5);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 900);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 0);

      hb_font_set_var_named_instance (font, 6);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 900);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 50);

      hb_font_set_var_named_instance (font, 7);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.Italic), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), 0);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 100);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 900);
      assert_cmpfloat (hb_style_get_value (font, (StyleTag)HB_TAG('C','N','T','R')), 100);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_synthetic_slant(){
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype_vsindex.otf");
      Font font = hb_font_create (face);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantRatio), 0);

      hb_font_set_synthetic_slant (font, 0.2f);

      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantRatio), 0.2);

      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/notosansitalic.ttf");
      font = hb_font_create (face);

      /* We expect a negative angle for a typical italic font,
       * which should give us a positive ratio
       */
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), -12);
      assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantRatio), 0.21);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_synthetic_slant_style_tables(){
      byte[] stat = B(
        0, 1, 0, 1, 0, 8, 0, 1, 0, 0, 0, 20, 0, 1, 0, 0, 0, 28, 0, 0,
        's', 'l', 'n', 't', 1, 0, 0, 0,
        0, 2, /* Axis value offset. */
        0, 1, 0, 0, 0, 0, 1, 1, 0xFF, 0xF6, 0, 0 /* -10 degrees. */
      );
      uint sources = 1;
      byte[] fvar = B(
        0, 1, 0, 0, 0, 16, 0, 2, 0, 1, 0, 20, 0, 0, 0, 8,
        's', 'l', 'n', 't',
        0xFF, 0xE2, 0, 0, /* Minimum -30. */
        0xFF, 0xF6, 0, 0, /* Default -10. */
        0, 0, 0, 0, 0, 0, 1, 0        /* Maximum 0, flags, name ID. */
      );
      sources++;

      for (uint source = 0; source < sources; source++)
      {
        Face face = hb_face_builder_create ();
        if (source == 0)
          HB_FACE_ADD_TABLE (face, "STAT", stat);
        else
          HB_FACE_ADD_TABLE (face, "fvar", fvar);
        Font font = hb_font_create (face);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), -10);
        float ratio = hb_style_get_value (font, StyleTag.SlantRatio);
        hb_font_set_synthetic_slant (font, 0.2f);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantRatio), (ratio + 0.2f));
        g_assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), "<", -10);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 400);
        if (source != 0)
        {
          font.SetVariations([new Variation("slnt", -20)]);
          hb_font_set_synthetic_slant (font, 0);
          assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), -20);
          ratio = hb_style_get_value (font, StyleTag.SlantRatio);
          hb_font_set_synthetic_slant (font, 0.2f);
          assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantRatio), (ratio + 0.2f));
        }
        hb_font_destroy (font);
        hb_face_destroy (face);
      }
    }

    [Fact]
        public void test_stat_current_font_values(){
      (string Font, float OpticalSize, float Slant)[] cases = [
        ("fonts/stat-current-scalar.ttf", 18, -12),
        ("fonts/stat-current-combined.ttf", 18, -12),
        ("fonts/stat-current-partial.ttf", 18, 0),
        ("fonts/stat-current-unknown.ttf", 12, 0),
      ];
      for (uint i = 0; i < (uint)cases.Length; i++)
      {
        Face face = hb_test_open_font_file (cases[i].Font);
        Font font = hb_font_create (face);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.Weight), 700);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.Width), 75);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), cases[i].OpticalSize);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantAngle), cases[i].Slant);
        float ratio = hb_style_get_value (font, StyleTag.SlantRatio);
        hb_font_set_synthetic_slant (font, 0.2f);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.SlantRatio), (ratio + 0.2f));
        hb_font_set_ptem (font, 24);
        assert_cmpfloat (hb_style_get_value (font, StyleTag.OpticalSize), 24);
        hb_font_destroy (font);
        hb_face_destroy (face);
      }
    }
}
