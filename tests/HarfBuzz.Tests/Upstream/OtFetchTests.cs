// Port of test/api/test-ot-fetch.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtFetchTests
{
    /* Unit tests for hb-ot-fetch.h */

    [Fact]
        public void test_ot_bits_fs_type(){
      Face adwaita = hb_test_open_font_file ("fonts/adwaita.ttf");
      Face zycon = hb_test_open_font_file ("fonts/Zycon.ttf");
      Face abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");

      g_assert_cmpuint (hb_ot_fetch_bits (adwaita, OtBitsTag.FsType), "==",
    		    0x0004u);
      g_assert_cmpuint (hb_ot_fetch_bits (zycon, OtBitsTag.FsType), "==", 1);
      g_assert_cmpuint (hb_ot_fetch_bits (abc, OtBitsTag.FsType), "==",
    		    0x0000u);

      hb_face_destroy (abc);
      hb_face_destroy (zycon);
      hb_face_destroy (adwaita);
    }

    [Fact]
        public void test_ot_bits_fs_selection(){
      Face adwaita = hb_test_open_font_file ("fonts/adwaita.ttf");
      Face bold = hb_test_open_font_file ("fonts/NotoSans-Bold.ttf");
      Face italic = hb_test_open_font_file ("fonts/notosansitalic.ttf");
      Face abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");

      g_assert_cmpuint (hb_ot_fetch_bits (adwaita, OtBitsTag.FsSelection), "==",
    		    0x0040u | 0x0080u);
      g_assert_cmpuint (hb_ot_fetch_bits (bold, OtBitsTag.FsSelection), "==",
    		    0x0020u | 0x0080u);
      g_assert_cmpuint (hb_ot_fetch_bits (italic, OtBitsTag.FsSelection), "==",
    		    0x0001u | 0x0100u);

      /* USE_TYPO_METRICS */
      g_assert_true (hb_ot_fetch_bits (adwaita, OtBitsTag.FsSelection)
    		 & 0x0080u);
      g_assert_false (hb_ot_fetch_bits (abc, OtBitsTag.FsSelection)
    		  & 0x0080u);

      hb_face_destroy (abc);
      hb_face_destroy (italic);
      hb_face_destroy (bold);
      hb_face_destroy (adwaita);
    }

    [Fact]
        public void test_ot_bits_mac_style(){
      Face bold = hb_test_open_font_file ("fonts/NotoSans-Bold.ttf");
      Face italic = hb_test_open_font_file ("fonts/notosansitalic.ttf");
      Face adwaita = hb_test_open_font_file ("fonts/adwaita.ttf");

      g_assert_cmpuint (hb_ot_fetch_bits (bold, OtBitsTag.MacStyle), "==",
    		    0x0001u);
      g_assert_cmpuint (hb_ot_fetch_bits (italic, OtBitsTag.MacStyle), "==",
    		    0x0002u);
      g_assert_cmpuint (hb_ot_fetch_bits (adwaita, OtBitsTag.MacStyle), "==", 0);

      hb_face_destroy (adwaita);
      hb_face_destroy (italic);
      hb_face_destroy (bold);
    }

    [Fact]
        public void test_ot_bits_is_fixed_pitch(){
      Face mono = hb_test_open_font_file ("fonts/Inconsolata-Regular.abc.ttf");
      Face adwaita = hb_test_open_font_file ("fonts/adwaita.ttf");

      g_assert_cmpuint (hb_ot_fetch_bits (mono, OtBitsTag.IsFixedPitch), "!=", 0);
      g_assert_cmpuint (hb_ot_fetch_bits (adwaita, OtBitsTag.IsFixedPitch), "==", 0);

      hb_face_destroy (adwaita);
      hb_face_destroy (mono);
    }

    [Fact]
        public void test_ot_bits_ranges(){
      Face bold = hb_test_open_font_file ("fonts/NotoSans-Bold.ttf");
      Face mplus = hb_test_open_font_file ("fonts/Mplus1p-Regular.ttf");
      Face zycon = hb_test_open_font_file ("fonts/Zycon.ttf");

      g_assert_cmpuint (hb_ot_fetch_bits (bold, OtBitsTag.UnicodeRange1), "==", 0xE00002FFu);
      g_assert_cmpuint (hb_ot_fetch_bits (bold, OtBitsTag.UnicodeRange2), "==", 0x4000201Fu);
      g_assert_cmpuint (hb_ot_fetch_bits (bold, OtBitsTag.UnicodeRange3), "==", 0x08000029u);
      g_assert_cmpuint (hb_ot_fetch_bits (bold, OtBitsTag.UnicodeRange4), "==", 0x00100000u);

      g_assert_cmpuint (hb_ot_fetch_bits (mplus, OtBitsTag.CodePageRange1), "==", 0x601201BFu);
      g_assert_cmpuint (hb_ot_fetch_bits (mplus, OtBitsTag.CodePageRange2), "==", 0xDFF70000u);

      /* OS/2 v0 does not have code page ranges */
      g_assert_cmpuint (hb_ot_fetch_bits (zycon, OtBitsTag.CodePageRange1), "==", 0);
      g_assert_cmpuint (hb_ot_fetch_bits (zycon, OtBitsTag.CodePageRange2), "==", 0);

      hb_face_destroy (zycon);
      hb_face_destroy (mplus);
      hb_face_destroy (bold);
    }

    [Fact]
        public void test_ot_bits_missing_tables(){
      /* No OS/2 or post tables */
      Face face = hb_test_open_font_file ("fonts/meta.ttf");

      g_assert_cmpuint (hb_ot_fetch_bits (face, OtBitsTag.FsType), "==", 0);
      g_assert_cmpuint (hb_ot_fetch_bits (face, OtBitsTag.FsSelection), "==", 0);
      g_assert_cmpuint (hb_ot_fetch_bits (face, OtBitsTag.IsFixedPitch), "==", 0);
      g_assert_cmpuint (hb_ot_fetch_bits (face, OtBitsTag.UnicodeRange1), "==", 0);
      g_assert_cmpuint (hb_ot_fetch_bits (face, OtBitsTag.CodePageRange1), "==", 0);

      hb_face_destroy (face);
    }

    [Fact]
        public void test_ot_bits_invalid(){
      Face face = hb_test_open_font_file ("fonts/adwaita.ttf");

      g_assert_cmpuint (hb_ot_fetch_bits (face, (OtBitsTag) HB_TAG ('x','x','x','x')), "==", 0);
      g_assert_cmpuint (hb_ot_fetch_bits (hb_face_get_empty (), OtBitsTag.FsType), "==", 0);

      hb_face_destroy (face);
    }

    [Fact]
        public void test_ot_number_bounding_box(){
      Face adwaita = hb_test_open_font_file ("fonts/adwaita.ttf");
      Face abc = hb_test_open_font_file ("fonts/SourceSansPro-Regular.abc.otf");

      g_assert_cmpint (hb_ot_fetch_number (adwaita, OtNumberTag.FontXMin), "==", 51);
      g_assert_cmpint (hb_ot_fetch_number (adwaita, OtNumberTag.FontYMin), "==", -250);
      g_assert_cmpint (hb_ot_fetch_number (adwaita, OtNumberTag.FontXMax), "==", 1238);
      g_assert_cmpint (hb_ot_fetch_number (adwaita, OtNumberTag.FontYMax), "==", 950);

      g_assert_cmpint (hb_ot_fetch_number (abc, OtNumberTag.FontXMin), "==", -454);
      g_assert_cmpint (hb_ot_fetch_number (abc, OtNumberTag.FontYMin), "==", -293);
      g_assert_cmpint (hb_ot_fetch_number (abc, OtNumberTag.FontXMax), "==", 2159);
      g_assert_cmpint (hb_ot_fetch_number (abc, OtNumberTag.FontYMax), "==", 968);

      hb_face_destroy (adwaita);
      hb_face_destroy (abc);
    }

    [Fact]
        public void test_ot_number_invalid(){
      Face face = hb_test_open_font_file ("fonts/adwaita.ttf");

      g_assert_cmpint (hb_ot_fetch_number (face, (OtNumberTag) HB_TAG ('x','x','x','x')), "==", 0);
      g_assert_cmpint (hb_ot_fetch_number (hb_face_get_empty (), OtNumberTag.FontXMin), "==", 0);

      hb_face_destroy (face);
    }
}
