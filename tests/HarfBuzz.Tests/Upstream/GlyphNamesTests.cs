// Port of test/api/test-glyph-names.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class GlyphNamesTests
{
    [Fact]
        public void test_glyph_names_post(){
      Face face;
      Font font;
      bool ret = default;
      char[] name = new char[64];

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_name (font, 0, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", ".notdef");

      ret = hb_font_get_glyph_name (font, 1, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", ".space");

      ret = hb_font_get_glyph_name (font, 2, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", "icon0");

      ret = hb_font_get_glyph_name (font, 3, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", "icon0.0");

      ret = hb_font_get_glyph_name (font, 4, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", "icon0.1");

      ret = hb_font_get_glyph_name (font, 5, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", "icon0.2");

      /* beyond last glyph */
      ret = hb_font_get_glyph_name (font, 100, name, 64);
      g_assert_false (ret);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_cff(){
      Face face;
      Font font;
      bool ret = default;
      char[] name = new char[64];

      face = hb_test_open_font_file ("fonts/SourceSansPro-Regular.otf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_name (font, 0, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", ".notdef");

      ret = hb_font_get_glyph_name (font, 1, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", "space");

      ret = hb_font_get_glyph_name (font, 2, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", "A");

      /* beyond last glyph */
      ret = hb_font_get_glyph_name (font, 2000, name, 64);
      g_assert_false (ret);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    /* Regression tests for issue #5946: hb_font_get_glyph_name (..., size=0)
     * must not underflow and write past a zero-capacity buffer, while preserving
     * the long-standing "return value only" probe behavior. */

    [Fact]
        public void test_glyph_names_zero_size(){
      Face face;
      Font font;
      char[] guard = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      /* size == 0 must not write to the buffer. */
      g_assert_true (hb_font_get_glyph_name (font, 1, guard, 0));
      g_assert_cmpint (guard[0], "==", 0x7f);
      g_assert_cmpint (guard[1], "==", 0x7f);
      g_assert_cmpint (guard[2], "==", 0x7f);
      g_assert_cmpint (guard[3], "==", 0x7f);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_zero_size_post(){
      Face face;
      Font font;
      bool ret = default;
      char[] guard = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];
      uint i = default;

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      /* Named glyph, size == 0: keep the old return-value-only probe behavior
       * and leave the buffer untouched. */
      ret = hb_font_get_glyph_name (font, 1, guard, 0);
      g_assert_true (ret);
      for (i = 0; i < 8; i++)
        g_assert_cmpint (guard[i], "==", 0x7f);

      /* .notdef, size == 0: same invariant. Confirms it is not glyph-specific. */
      ret = hb_font_get_glyph_name (font, 0, guard, 0);
      g_assert_true (ret);
      for (i = 0; i < 8; i++)
        g_assert_cmpint (guard[i], "==", 0x7f);

      /* Perform a successful sized lookup first, then retry with size == 0.
       * Confirms no residual state corrupts the zero-size path. */
      {
        char[] name = new char[64];
        ret = hb_font_get_glyph_name (font, 2, name, 64);
        g_assert_true (ret);
        g_assert_cmpstr (name, "==", "icon0");
      }
      ret = hb_font_get_glyph_name (font, 2, guard, 0);
      g_assert_true (ret);
      for (i = 0; i < 8; i++)
        g_assert_cmpint (guard[i], "==", 0x7f);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_zero_size_cff(){
      Face face;
      Font font;
      bool ret = default;
      char[] guard = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];
      uint i = default;

      face = hb_test_open_font_file ("fonts/SourceSansPro-Regular.otf");
      font = hb_font_create (face);

      /* CFF-backed named glyph, size == 0: preserve the return-value-only probe
       * behavior without writing into the buffer. */
      ret = hb_font_get_glyph_name (font, 2, guard, 0);
      g_assert_true (ret);
      for (i = 0; i < 8; i++)
        g_assert_cmpint (guard[i], "==", 0x7f);

      /* .notdef on CFF. */
      ret = hb_font_get_glyph_name (font, 0, guard, 0);
      g_assert_true (ret);
      for (i = 0; i < 8; i++)
        g_assert_cmpint (guard[i], "==", 0x7f);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_zero_size_unnamed_glyph(){
      /* size == 0 on a glyph beyond the font's range must also return false
       * and must not write. */
      Face face;
      Font font;
      bool ret = default;
      char[] guard = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];
      uint i = default;

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_name (font, 100, guard, 0);
      g_assert_false (ret);
      for (i = 0; i < 4; i++)
        g_assert_cmpint (guard[i], "==", 0x7f);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_zero_size_null_buffer(){
      /* name == null with size == 0 is a valid return-value-only probe. */
      Face face;
      Font font;
      bool ret = default;

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      /* Glyph with a name. */
      ret = hb_font_get_glyph_name (font, 1, null, 0);
      g_assert_true (ret);

      /* Glyph beyond the font's range. */
      ret = hb_font_get_glyph_name (font, 100, null, 0);
      g_assert_false (ret);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_size_one(){
      /* Boundary: size == 1. The backend must produce exactly a trailing NUL
       * at name[0] (len = min(|name|, size-1) = 0 bytes of name copied) and
       * must not touch any byte past name[0]. */
      Face face;
      Font font;
      bool ret = default;
      char[] buf = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_name (font, 1, buf, 1);
      g_assert_true (ret);
      g_assert_cmpint (buf[0], "==", 0);
      /* Bytes beyond the caller-declared capacity must remain intact. */
      g_assert_cmpint (buf[1], "==", 0x7f);
      g_assert_cmpint (buf[2], "==", 0x7f);
      g_assert_cmpint (buf[3], "==", 0x7f);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_small_buffer_truncation(){
      /* Non-regression sanity: a small-but-nonzero buffer must truncate to
       * size-1 bytes of the name plus a trailing NUL. */
      Face face;
      Font font;
      bool ret = default;
      char[] buf = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      /* ".notdef" truncated to capacity 4 -> ".no\0". */
      ret = hb_font_get_glyph_name (font, 0, buf, 4);
      g_assert_true (ret);
      g_assert_cmpint (buf[0], "==", '.');
      g_assert_cmpint (buf[1], "==", 'n');
      g_assert_cmpint (buf[2], "==", 'o');
      g_assert_cmpint (buf[3], "==", 0);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_exact_fit_buffer(){
      /* Non-regression sanity: a buffer exactly sized to fit the full name
       * (including the trailing NUL) must hold the full name. For ".notdef"
       * that is 8 bytes. */
      Face face;
      Font font;
      bool ret = default;
      char[] buf = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_name (font, 0, buf, 8);
      g_assert_true (ret);
      g_assert_cmpstr (buf, "==", ".notdef");
      g_assert_cmpint (buf[7], "==", 0);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_nonzero_sizes_unchanged(){
      /* Non-regression sanity: the existing behaviour at typical sizes must
       * be preserved by the fix. */
      Face face;
      Font font;
      bool ret = default;
      char[] name = new char[64];

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      font = hb_font_create (face);

      ret = hb_font_get_glyph_name (font, 0, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", ".notdef");

      ret = hb_font_get_glyph_name (font, 1, name, 64);
      g_assert_true (ret);
      g_assert_cmpstr (name, "==", ".space");

      /* Beyond last glyph still returns false. */
      ret = hb_font_get_glyph_name (font, 100, name, 64);
      g_assert_false (ret);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_glyph_names_zero_size_sub_font(){
      /* Sub-fonts delegate to the parent's glyph-name funcs. Preserve the
       * return-value-only probe behavior through the parent chain as well. */
      Face face;
      Font parent;
      Font font;
      bool ret = default;
      char[] guard = [(char)0x7f, (char)0x7f, (char)0x7f, (char)0x7f];
      uint i = default;

      face = hb_test_open_font_file ("fonts/adwaita.ttf");
      parent = hb_font_create (face);
      font = hb_font_create_sub_font (parent);

      ret = hb_font_get_glyph_name (font, 1, guard, 0);
      g_assert_true (ret);
      for (i = 0; i < 4; i++)
        g_assert_cmpint (guard[i], "==", 0x7f);

      hb_font_destroy (font);
      hb_font_destroy (parent);
      hb_face_destroy (face);
    }
}
