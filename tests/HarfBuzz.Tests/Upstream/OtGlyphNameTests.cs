// Port of test/api/test-ot-glyphname.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtGlyphNameTests
{
    private static void test_one_glyph(Font font,  uint gid, string name){
      char[] buf = new char[64];
      uint glyph = default;

      g_assert_true(hb_font_get_glyph_name (font, gid, buf, (uint)buf.Length));
      g_assert_cmpstr(buf, "==", name);
      g_assert_true(hb_font_get_glyph_from_name (font, name, -1, ref glyph));
      g_assert_cmpint(glyph, "==", gid);
    }

    /* Unit tests for CFF glyph names  */

    [Fact]
        public void test_standard_names(){
      Face face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      Font font = hb_font_create (face);

      test_one_glyph (font, 0,   ".notdef");
      test_one_glyph (font, 27,  "Z");

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_non_standard_names(){
      Face face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      Font font = hb_font_create (face);

      test_one_glyph (font, 46,  "arrowdblright");
      test_one_glyph (font, 138, "uni21E7_size5");

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_predef_charset_names(){
      Face face = hb_test_open_font_file ("fonts/cff1_expert.otf");
      Font font = hb_font_create (face);

      test_one_glyph (font, 0,   ".notdef");
      test_one_glyph (font, 29,  "centsuperior");
      test_one_glyph (font, 86,  "commainferior");

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_range_charset_names(){
      for (uint format = 1; format <= 2; format++)
      for (uint overflow = 0; overflow <= 1; overflow++)
      {
        byte[] cff = [(byte)1, (byte)0, (byte)4, (byte)4, (byte)0, (byte)1, (byte)1, (byte)1, (byte)2, (byte)'T', (byte)0, (byte)1, (byte)1, (byte)1, (byte)5, (byte)162, (byte)15, (byte)167, (byte)17, (byte)0, (byte)0, (byte)0, (byte)0, (byte)2, (byte)0, (byte)1, (byte)0, (byte)1, (byte)0, (byte)3, (byte)1, (byte)1, (byte)2, (byte)3, (byte)4, (byte)14, (byte)14, (byte)14];
        cff[23] = (byte) format;
        if (format == 1)
          cff[26] = 1; /* Card8 nLeft; the following byte is padding. */
        if (overflow != 0)
          cff[24] = cff[25] = 255;

        Face face = hb_face_builder_create ();
        HB_FACE_ADD_TABLE (face, "CFF ", cff);
        hb_face_set_glyph_count (face, 3);
        Font font = hb_font_create (face);

        if (overflow != 0)
        {
          /* SID 65536 must not wrap to SID 0 (.notdef) in a cached lookup. */
          char[] name = new char[64];
          for (uint i = 0; i < 2; i++)
          {
            g_assert_false (hb_font_get_glyph_name (font, 1, name, (uint)name.Length));
            g_assert_false (hb_font_get_glyph_name (font, 2, name, (uint)name.Length));
          }
        }
        else
        {
          test_one_glyph (font, 2, "exclam");
          test_one_glyph (font, 1, "space");
        }
        test_one_glyph (font, 0, ".notdef");

        hb_font_destroy (font);
        hb_face_destroy (face);
      }
    }

    [Fact]
        public void test_shared_names(){
      byte[] cff = [(byte)1, (byte)0, (byte)4, (byte)4, (byte)0, (byte)1, (byte)1, (byte)1, (byte)2, (byte)'T', (byte)0, (byte)1, (byte)1, (byte)1, (byte)5, (byte)162, (byte)15, (byte)171, (byte)17, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)0, (byte)1, (byte)0, (byte)1, (byte)0, (byte)2, (byte)0, (byte)1, (byte)0, (byte)5, (byte)1, (byte)1, (byte)2, (byte)3, (byte)4, (byte)5, (byte)6, (byte)14, (byte)14, (byte)14, (byte)14, (byte)14];

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "CFF ", cff);
      hb_face_set_glyph_count (face, 5);
      Font font = hb_font_create (face);

      /* A name shared by several glyphs resolves to the first of them. */
      char[] name = new char[64];
      uint glyph = default;
      for (uint gid = 1; gid <= 4; gid++)
      {
        g_assert_true (hb_font_get_glyph_name (font, gid, name, (uint)name.Length));
        g_assert_cmpstr (name, "==", gid == 3 ? "exclam" : "space");
      }
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (glyph, "==", 1);
      test_one_glyph (font, 3, "exclam");
      test_one_glyph (font, 0, ".notdef");
      g_assert_false (hb_font_get_glyph_from_name (font, "A", -1, ref glyph));

      hb_font_destroy (font);
      hb_face_destroy (face);
    }
}
