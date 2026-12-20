// Port of test/api/test-subset-cff2.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetCff2Tests
{
    /* Unit tests for CFF2 subsetting */

    [Fact]
        public void test_subset_cff2_noop(){
      Face face_abc = hb_test_open_font_file("fonts/AdobeVFPrototype.abc.otf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'b');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('C','F','F','2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_cff2(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/AdobeVFPrototype.ac.otf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C','F','F','2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff2_strip_hints(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/AdobeVFPrototype.ac.nohints.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C', 'F', 'F', '2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff2_desubr(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/AdobeVFPrototype.ac.nosubrs.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_DESUBROUTINIZE);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C', 'F', 'F', '2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }
    [Fact]
        public void test_subset_cff2_desubr_vsindex(){
      /* B selects a different region list from its Private DICT. */
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype_vsindex.otf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add (hb_subset_input_unicode_set (input), 'B');
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_DESUBROUTINIZE);
      Face subset = hb_subset_test_create_subset (face, input);

      Font font = hb_font_create (subset);
      Variation[] weight = [new (new Tag (HB_TAG ('w','g','h','t')), 900)];
      hb_font_set_variations (font, weight, 1);
      uint glyph = default;
      GlyphExtents extents = default;
      g_assert_true (hb_font_get_nominal_glyph (font, 'B', ref glyph));
      g_assert_true (hb_font_get_glyph_extents (font, glyph, ref extents));
      g_assert_cmpint (extents.XBearing, "==", 5);
      g_assert_cmpint (extents.Width, "==", 648);

      hb_font_destroy (font);
      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff2_desubr_strip_hints(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/AdobeVFPrototype.ac.nosubrs.nohints.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input,
                                 HB_SUBSET_FLAGS_DESUBROUTINIZE | HB_SUBSET_FLAGS_NO_HINTING);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C', 'F', 'F', '2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    [Fact]
        public void test_subset_cff2_retaingids(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_ac = hb_test_open_font_file ("fonts/AdobeVFPrototype.ac.retaingids.otf");

      Set codepoints = hb_set_create ();
      SubsetInput input;
      Face face_abc_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'c');
      input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('C', 'F', 'F', '2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    /* Parsed charstrings are stored per retained glyph, not per output glyph ID.
     * An out-of-order mapping with holes must still pair each with its glyph. */
    [Fact]
        public void test_subset_cff2_glyph_map_holes(){
      uint[][] mapping = [[1, 7], [2, 9], [3, 4]];
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face preprocessed = hb_subset_preprocess (face);
      Font font = hb_font_create (face);

      for (uint mode = 0; mode < 4; mode++)
      {
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_subset_input_set_flags (input, (mode & 1) != 0 ? HB_SUBSET_FLAGS_NO_HINTING : HB_SUBSET_FLAGS_DEFAULT);
        for (uint i = 0; i < (uint)mapping.Length; i++)
        {
          hb_set_add (hb_subset_input_glyph_set (input), mapping[i][0]);
          hb_map_set (hb_subset_input_old_to_new_glyph_mapping (input), mapping[i][0], mapping[i][1]);
        }

        Face subset = hb_subset_or_fail ((mode & 2) != 0 ? preprocessed : face, input);
        g_assert_nonnull (subset);
        g_assert_cmpuint (hb_face_get_glyph_count (subset), "==", 10);

        Font subset_font = hb_font_create (subset);
        for (uint i = 0; i < (uint)mapping.Length; i++)
        {
          GlyphExtents expected = default, actual = default;
          g_assert_true (hb_font_get_glyph_extents (font, mapping[i][0], ref expected));
          g_assert_true (hb_font_get_glyph_extents (subset_font, mapping[i][1], ref actual));
          g_assert_cmpint (actual.XBearing, "==", expected.XBearing);
          g_assert_cmpint (actual.YBearing, "==", expected.YBearing);
          g_assert_cmpint (actual.Width, "==", expected.Width);
          g_assert_cmpint (actual.Height, "==", expected.Height);
        }

        hb_font_destroy (subset_font);
        hb_face_destroy (subset);
        hb_subset_input_destroy (input);
      }

      hb_font_destroy (font);
      hb_face_destroy (preprocessed);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff2_fdselect_format4(){
      /* Three glyphs and two Font DICTs: glyphs 0-1 use FD 0, glyph 2 uses FD 1 and
       * draws one line through FD 1's local subr 0.  The two tables differ only in
       * the FDSelect encoding: format 3, or the CFF2-only format 4. */
      byte[] maxp_data = [0, 0, 0x50, 0, 0, 3];
      byte[] cff2_fdselect3_data = [
        0x02, 0, 0x05, 0, 0x14, /* CFF2 header */
        0x1D, 0, 0, 0, 0x1D, 0x11, 0x1D, 0, 0, 0, 0x6D, 0x0C, 0x24, 0x1D, 0, 0, 0, 0x62, 0x0C, 0x25, /* Top DICT: CharStrings, FDArray, FDSelect */
        0, 0, 0, 0, /* Global Subrs INDEX (empty) */
        0, 0, 0, 0x03, 0x01, 0x01, 0x16, 0x2B, 0x3D, /* CharStrings INDEX */
        0x1C, 0, 0, 0x1C, 0, 0, 0x15, 0x1C, 0, 0x0A, 0x1C, 0, 0, 0x05, 0x1C, 0, 0, 0x1C, 0, 0x0A, 0x05, /*   .notdef */
        0x1C, 0, 0x32, 0x1C, 0, 0, 0x15, 0x1C, 0x01, 0xC2, 0x1C, 0, 0, 0x05, 0x1C, 0, 0, 0x1C, 0x02, 0xBC, 0x05, /*   glyph 1 */
        0x1C, 0, 0x64, 0x1C, 0xFF, 0x38, 0x15, 0x1C, 0xFF, 0x95, 0x0A, 0x1C, 0, 0, 0x1C, 0x01, 0x2C, 0x05, /*   glyph 2: calls FD 1's local subr 0 */
        0x03, 0, 0x02, 0, 0, 0, 0, 0x02, 0x01, 0, 0x03, /* FDSelect format 3: glyphs 0-1 -> FD 0, glyph 2 -> FD 1 */
        0, 0, 0, 0x02, 0x01, 0x01, 0x0A, 0x13, /* FDArray INDEX */
        0x1C, 0, 0x04, 0x1D, 0, 0, 0, 0x87, 0x12, /*   Font DICT 0 */
        0x1C, 0, 0x0A, 0x1D, 0, 0, 0, 0x8B, 0x12, /*   Font DICT 1 */
        0x1C, 0, 0x32, 0x0A, /* Private DICT 0 */
        0x1C, 0, 0x50, 0x0A, 0x1D, 0, 0, 0, 0x0A, 0x13, /* Private DICT 1: Subrs */
        0, 0, 0, 0x01, 0x01, 0x01, 0x08, 0x1C, 0, 0x64, 0x1C, 0, 0x64, 0x05, /* FD 1 local Subrs INDEX */
      ];
      byte[] cff2_fdselect4_data = [
        0x02, 0, 0x05, 0, 0x14, /* CFF2 header */
        0x1D, 0, 0, 0, 0x1D, 0x11, 0x1D, 0, 0, 0, 0x77, 0x0C, 0x24, 0x1D, 0, 0, 0, 0x62, 0x0C, 0x25, /* Top DICT: CharStrings, FDArray, FDSelect */
        0, 0, 0, 0, /* Global Subrs INDEX (empty) */
        0, 0, 0, 0x03, 0x01, 0x01, 0x16, 0x2B, 0x3D, /* CharStrings INDEX */
        0x1C, 0, 0, 0x1C, 0, 0, 0x15, 0x1C, 0, 0x0A, 0x1C, 0, 0, 0x05, 0x1C, 0, 0, 0x1C, 0, 0x0A, 0x05, /*   .notdef */
        0x1C, 0, 0x32, 0x1C, 0, 0, 0x15, 0x1C, 0x01, 0xC2, 0x1C, 0, 0, 0x05, 0x1C, 0, 0, 0x1C, 0x02, 0xBC, 0x05, /*   glyph 1 */
        0x1C, 0, 0x64, 0x1C, 0xFF, 0x38, 0x15, 0x1C, 0xFF, 0x95, 0x0A, 0x1C, 0, 0, 0x1C, 0x01, 0x2C, 0x05, /*   glyph 2: calls FD 1's local subr 0 */
        0x04, 0, 0, 0, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x02, 0, 0x01, 0, 0, 0, 0x03, /* FDSelect format 4: glyphs 0-1 -> FD 0, glyph 2 -> FD 1 */
        0, 0, 0, 0x02, 0x01, 0x01, 0x0A, 0x13, /* FDArray INDEX */
        0x1C, 0, 0x04, 0x1D, 0, 0, 0, 0x91, 0x12, /*   Font DICT 0 */
        0x1C, 0, 0x0A, 0x1D, 0, 0, 0, 0x95, 0x12, /*   Font DICT 1 */
        0x1C, 0, 0x32, 0x0A, /* Private DICT 0 */
        0x1C, 0, 0x50, 0x0A, 0x1D, 0, 0, 0, 0x0A, 0x13, /* Private DICT 1: Subrs */
        0, 0, 0, 0x01, 0x01, 0x01, 0x08, 0x1C, 0, 0x64, 0x1C, 0, 0x64, 0x05, /* FD 1 local Subrs INDEX */
      ];

      Face face_fdselect3 = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face_fdselect3, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face_fdselect3, "CFF2", cff2_fdselect3_data);

      Face face_fdselect4 = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face_fdselect4, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face_fdselect4, "CFF2", cff2_fdselect4_data);

      Set glyphs = hb_set_create ();
      Face face_fdselect3_subset, face_fdselect4_subset;
      hb_set_add_range (glyphs, 0, 2);
      face_fdselect3_subset = hb_subset_test_create_subset_keep_notdef (face_fdselect3, hb_subset_test_create_input_from_glyphs (glyphs));
      face_fdselect4_subset = hb_subset_test_create_subset_keep_notdef (face_fdselect4, hb_subset_test_create_input_from_glyphs (glyphs));
      hb_set_destroy (glyphs);

      /* Both retain FD 1; the format-4 source must not have been planned as FD 0 only. */
      hb_subset_test_check (face_fdselect3_subset, face_fdselect4_subset, HB_TAG ('C','F','F','2'));

      Font font = hb_font_create (face_fdselect4_subset);
      GlyphExtents extents = default;
      g_assert_true (hb_font_get_glyph_extents (font, 2, ref extents));
      g_assert_cmpint (extents.XBearing, "==", 100);
      g_assert_cmpint (extents.YBearing, "==", 200);
      g_assert_cmpint (extents.Width, "==", 100);
      g_assert_cmpint (extents.Height, "==", -400);
      hb_font_destroy (font);

      hb_face_destroy (face_fdselect4_subset);
      hb_face_destroy (face_fdselect3_subset);
      hb_face_destroy (face_fdselect4);
      hb_face_destroy (face_fdselect3);
    }
    [Fact]
        public void test_subset_cff2_iftb_requirements(){
      Face face_abc = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
      Face face_long_off = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.long_off.otf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 98);
      hb_set_add (codepoints, 99);

      SubsetInput input = hb_subset_test_create_input (codepoints);
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_IFTB_REQUIREMENTS);
      face_abc_subset = hb_subset_test_create_subset_keep_notdef (face_abc, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_long_off, face_abc_subset, HB_TAG ('C','F','F', '2'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_long_off);

    }

    /* Caller-dependent subroutine numbers cannot be remapped at a shared offset. */
    [Fact]
        public void test_subset_cff2_caller_supplied_subr(){
      Face face = hb_test_open_font_file ("fonts/cff2_caller_subr.otf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_unicode_set (input), 'A', 'B');
      for (uint i = 0; i < 2; i++)
      {
        hb_subset_input_set_flags (input, i != 0 ? HB_SUBSET_FLAGS_NO_HINTING : HB_SUBSET_FLAGS_DEFAULT);
        Face? failed = hb_subset_or_fail (face, input);
        g_assert_null (failed);
      }
      /* Explicit flattening does not remap caller-supplied operands. */
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_DESUBROUTINIZE);
      Face subset = hb_subset_or_fail (face, input);
      g_assert_nonnull (subset);
      Font font = hb_font_create (subset);
      GlyphExtents extents = default;
      g_assert_true (hb_font_get_glyph_extents (font, 1, ref extents));
      g_assert_cmpint (extents.Width, "==", 10);
      g_assert_true (hb_font_get_glyph_extents (font, 2, ref extents));
      g_assert_cmpint (extents.Width, "==", 20);
      hb_font_destroy (font);
      hb_face_destroy (subset);
      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff2_dehint_vsindex(){
      Face face = hb_test_open_font_file ("fonts/cff2_dehint_vsindex.otf");
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_NO_HINTING);
      /* With A alone the nested call supplying vsindex survives. Adding B
       * removes that call from the shared subr after A has been analyzed.
       * A second subset checks that every glyph executes exactly one selector
       * and that its blend consumes the right number of operands. */
      for (uint c = 'A'; c <= 'B'; c++)
      {
        hb_set_add (hb_subset_input_unicode_set (input), c);
        Face subset = hb_subset_or_fail (face, input);
        g_assert_nonnull (subset);
        Face again = hb_subset_or_fail (subset, input);
        g_assert_nonnull (again);
        hb_face_destroy (again);
        hb_face_destroy (subset);
      }
      hb_subset_input_destroy (input);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cff2_long_private_blends(){
      Face face = hb_test_open_font_file ("fonts/cff2_long_private_blends.otf");
      Blob source = hb_face_reference_table (face, HB_TAG ('C','F','F','2'));
      uint source_length = default;
      byte[] source_data = hb_blob_get_data (source, ref source_length);
      /* This fixture's Private DICT occupies [395, 974), including its final
       * BlueValues operator. Its live stack never exceeds 513 operands. */
      const uint private_offset = 395, private_length = 579;
      g_assert_cmpuint (private_offset + private_length, "<=", source_length);
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_add_range (hb_subset_input_unicode_set (input), 'A', 'B');
      Face subset = hb_subset_or_fail (face, input);
      g_assert_nonnull (subset);
      Blob result = hb_face_reference_table (subset, HB_TAG ('C','F','F','2'));
      uint length = default;
      byte[] data = hb_blob_get_data (result, ref length);
      bool found = false;
      for (uint i = 0; i + private_length <= length; i++)
        if (source_data.AsSpan ((int)private_offset, (int)private_length).SequenceEqual (data.AsSpan ((int)i, (int)private_length)))
        {
          found = true;
          break;
        }
      g_assert_true (found);
      hb_blob_destroy (result);
      hb_face_destroy (subset);
      hb_subset_input_destroy (input);
      hb_blob_destroy (source);
      hb_face_destroy (face);
    }

    private static bool blob_contains_bytes (Blob blob, byte[] needle, int needle_len)
    {
      return blob.Data.Span.IndexOf (needle.AsSpan (0, needle_len)) >= 0;
    }

    [Fact]
        public void test_subset_cff2_pinned_private_blend_overflow(){
      /* StdVW blend delta of 1e12; full pinning and CFF2->CFF1 downgrade flatten
       * Private DICT blends directly without a partial instancer and must clamp
       * out-of-range rounded values to INT_MAX instead of invoking float-to-int UB
       * (which produces x86 integer indefinite INT_MIN 0x80000000 in release builds). */
      /* CFF2 longint encoding of +2147483647 (clamped INT_MAX), followed by
       * OpCode_StdVW (0x0b), vs. the longint encoding of -2147483648 that
       * unpatched float-to-int UB produces on x86 (which casts the 1e12 blend
       * result to INT_MIN 0x80000000). */
      byte[] clamped_int_max = new byte[6]; new byte[] {0x1d, 0x7f, 0xff, 0xff, 0xff, 0x0b}.CopyTo(clamped_int_max, 0);
      byte[] indef_int_min = new byte[6]; new byte[] {0x1e, 0xe2, 0x14, 0x74, 0x83, 0x6b}.CopyTo(indef_int_min, 0);
      Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.huge-blend.otf");
      SubsetFlags[] modes = [
        HB_SUBSET_FLAGS_DEFAULT,
        HB_SUBSET_FLAGS_DOWNGRADE_CFF2,
      ];

      for (uint m = 0; m < (uint)modes.Length; m++)
      {
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_set_add (hb_subset_input_unicode_set (input), 0x61);
        hb_subset_input_set_flags (input, modes[m]);
        g_assert_true (hb_subset_input_pin_axis_location (input, face,
                                                          HB_TAG ('w', 'g', 'h', 't'), 600f));
        g_assert_true (hb_subset_input_pin_axis_location (input, face,
                                                          HB_TAG ('C', 'N', 'T', 'R'), 100f));

        Face? subset = hb_subset_or_fail (face, input);
        hb_subset_input_destroy (input);
        g_assert_nonnull (subset);

        Blob cff_blob = hb_face_reference_table (subset!,
                                                       modes[m] == HB_SUBSET_FLAGS_DOWNGRADE_CFF2
                                                       ? HB_TAG ('C', 'F', 'F', ' ')
                                                       : HB_TAG ('C', 'F', 'F', '2'));
        g_assert_cmpuint (hb_blob_get_length (cff_blob), ">", 0);
        g_assert_true (blob_contains_bytes (cff_blob, clamped_int_max, clamped_int_max.Length));
        g_assert_false (blob_contains_bytes (cff_blob, indef_int_min, indef_int_min.Length));
        hb_blob_destroy (cff_blob);

        Font font = hb_font_create (subset!);
        uint glyph = 0;
        GlyphExtents extents = default;
        g_assert_true (hb_font_get_nominal_glyph (font, 0x61, ref glyph));
        g_assert_true (hb_font_get_glyph_extents (font, glyph, ref extents));
        g_assert_cmpint (extents.Width, ">", 0);
        hb_font_destroy (font);

        /* Re-subsetting the produced static face must also succeed cleanly. */
        SubsetInput reinput = hb_subset_input_create_or_fail ();
        hb_set_add (hb_subset_input_unicode_set (reinput), 0x61);
        Face? resubset = hb_subset_or_fail (subset!, reinput);
        hb_subset_input_destroy (reinput);
        g_assert_nonnull (resubset);
        hb_face_destroy (resubset);
        hb_face_destroy (subset);
      }

      hb_face_destroy (face);
    }

    private static Face create_cff2_face_with_top_dict_expansion(uint matrix_count, uint short_cs_ops){
      /* Build a valid 1-glyph (.notdef) CFF2 + maxp face whose input Top DICT fits
       * within HBUINT16 (topDictSize = 8 * matrix_count + 2 * short_cs_ops + 13 <= 65535),
       * while each 2-byte short CharStrings op (0x8b 0x11, overridden by the final real
       * CharStrings offset) expands to a 6-byte link4 op during CFF2 Top DICT subset
       * serialization (+4 bytes per short_cs_ops). */
      uint top_dict_size = 8 * matrix_count + 2 * short_cs_ops + 13;
      g_assert_cmpuint (top_dict_size, "<=", 0xFFFFu);
      uint cs_off = 5 + top_dict_size + 4;
      uint fd_off = cs_off + 7;
      uint total_len = fd_off + 14;

      byte[] buf = new byte[total_len];
      uint p = 0;
      buf[p++] = 0x02;
      buf[p++] = 0x00;
      buf[p++] = 0x05;
      buf[p++] = (byte) (top_dict_size >> 8);
      buf[p++] = (byte) (top_dict_size & 0xFF);

      byte[] font_matrix_op = new byte[8]; new byte[] {
        0x8c, 0x8b, 0x8b, 0x8c, 0x8b, 0x8b, 0x0c, 0x07
      }.CopyTo(font_matrix_op, 0);
      for (uint i = 0; i < matrix_count; i++)
      {
        font_matrix_op.CopyTo (buf, p);
        p += (uint)font_matrix_op.Length;
      }
      for (uint i = 0; i < short_cs_ops; i++)
      {
        buf[p++] = 0x8b;
        buf[p++] = 0x11;
      }

      /* Final authoritative CharStrings offset (5-byte int + op 17 = 6 bytes) */
      buf[p++] = 0x1d;
      buf[p++] = (byte) (cs_off >> 24);
      buf[p++] = (byte) (cs_off >> 16);
      buf[p++] = (byte) (cs_off >> 8);
      buf[p++] = (byte) (cs_off & 0xFF);
      buf[p++] = 0x11;

      /* FDArray offset (5-byte int + op 12 36 = 7 bytes) */
      buf[p++] = 0x1d;
      buf[p++] = (byte) (fd_off >> 24);
      buf[p++] = (byte) (fd_off >> 16);
      buf[p++] = (byte) (fd_off >> 8);
      buf[p++] = (byte) (fd_off & 0xFF);
      buf[p++] = 0x0c;
      buf[p++] = 0x24;
      g_assert_cmpuint (p, "==", 5 + top_dict_size);

      /* GlobalSubrs INDEX: count = 0 (4 bytes) */
      p += 4;
      g_assert_cmpuint (p, "==", cs_off);

      /* CharStrings INDEX: 1 empty .notdef charstring (7 bytes) */
      byte[] cs_index = new byte[7]; new byte[] {0, 0, 0, 1, 1, 1, 1}.CopyTo(cs_index, 0);
      cs_index.CopyTo (buf, p);
      p += (uint)cs_index.Length;
      g_assert_cmpuint (p, "==", fd_off);

      /* FDArray INDEX: 1 Font DICT of 7 bytes with 0-byte Private at total_len */
      buf[p++] = 0x00; buf[p++] = 0x00; buf[p++] = 0x00; buf[p++] = 0x01;
      buf[p++] = 0x01;
      buf[p++] = 0x01; buf[p++] = 0x08;
      buf[p++] = 0x8b; /* Private size = 0 */
      buf[p++] = 0x1d;
      buf[p++] = (byte) (total_len >> 24);
      buf[p++] = (byte) (total_len >> 16);
      buf[p++] = (byte) (total_len >> 8);
      buf[p++] = (byte) (total_len & 0xFF);
      buf[p++] = 0x12; /* OpCode_Private */
      g_assert_cmpuint (p, "==", total_len);

      byte[] maxp_data = new byte[6]; new byte[] {0x00, 0x00, 0x50, 0x00, 0x00, 0x01}.CopyTo(maxp_data, 0);
      Face builder = hb_face_builder_create ();
      Blob cff2_blob = hb_blob_create (buf, total_len,
                                             HB_MEMORY_MODE_READONLY, null, null);
      Blob maxp_blob = hb_blob_create (maxp_data, maxp_data.Length,
                                             HB_MEMORY_MODE_READONLY, null, null);
      g_assert_true (hb_face_builder_add_table (builder, HB_TAG ('C', 'F', 'F', '2'), cff2_blob));
      g_assert_true (hb_face_builder_add_table (builder, HB_TAG ('m', 'a', 'x', 'p'), maxp_blob));
      hb_blob_destroy (cff2_blob);
      hb_blob_destroy (maxp_blob);
      return builder;
    }

    [Fact]
        public void test_subset_cff2_top_dict_size_overflow(){
      /* Positive control: input topDictSize = 32021, output topDictSize = 32037 <= 0xFFFF. */
      {
        Face face = create_cff2_face_with_top_dict_expansion (4000, 4);
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_set_add (hb_subset_input_glyph_set (input), 0);
        Face subset = hb_subset_or_fail (face, input);
        hb_subset_input_destroy (input);
        g_assert_nonnull (subset);

        Blob out_cff2 = hb_face_reference_table (subset, HB_TAG ('C', 'F', 'F', '2'));
        uint out_len = 0;
        byte[] out_data = hb_blob_get_data (out_cff2, ref out_len);
        g_assert_cmpuint (out_len, ">", 32042u);
        uint out_top_dict_size = ((uint) out_data[3] << 8) | out_data[4];
        g_assert_cmpuint (out_top_dict_size, "==", 32037u);
        hb_blob_destroy (out_cff2);
        hb_face_destroy (subset);
        hb_face_destroy (face);
      }

      /* Negative overflow case: input topDictSize = 65525 <= 0xFFFF expands during
       * CFF2 Top DICT serialization to 65541 > 0xFFFF, which must fail cleanly
       * instead of narrowing cff2->topDictSize modulo 65536 (to 5). */
      {
        Face face = create_cff2_face_with_top_dict_expansion (8188, 4);
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_set_add (hb_subset_input_glyph_set (input), 0);
        Face subset = hb_subset_or_fail (face, input);
        hb_subset_input_destroy (input);
        g_assert_null (subset);
        hb_face_destroy (face);
      }
    }

    [Fact]
        public void test_subset_cff2_notdef_outline(){
      for (uint preprocess = 0; preprocess < 2; preprocess++)
      {
        Face face = hb_test_open_font_file ("fonts/AdobeVFPrototype.abc.otf");
        if (preprocess != 0)
        {
          Face preprocessed = hb_subset_preprocess (face);
          g_assert_nonnull (preprocessed);
          hb_face_destroy (face);
          face = preprocessed;
        }
        uint pin_modes = 1;
        pin_modes = 4;
        for (uint pin = 0; pin < pin_modes; pin++)
          for (uint mode = 0; mode < 16; mode++)
          {
            SubsetInput input = hb_subset_input_create_or_fail ();
            SubsetFlags flags = ((mode & 1) != 0 ? HB_SUBSET_FLAGS_NO_HINTING : 0) |
                             ((mode & 2) != 0 ? HB_SUBSET_FLAGS_DESUBROUTINIZE : 0) |
                             ((mode & 4) != 0 ? HB_SUBSET_FLAGS_RETAIN_GIDS : 0) |
                             ((mode & 8) != 0 ? HB_SUBSET_FLAGS_NOTDEF_OUTLINE : 0);
            hb_set_add (hb_subset_input_unicode_set (input), 'a');
            if (pin == 1)
              g_assert_true (hb_subset_input_pin_axis_to_default (input, face, HB_TAG ('w','g','h','t')));
            else if (pin >= 2)
              g_assert_true (hb_subset_input_pin_all_axes_to_default (input, face));
            if (pin == 3)
              flags |= HB_SUBSET_FLAGS_DOWNGRADE_CFF2;
            hb_subset_input_set_flags (input, flags);
            hb_subset_test_check_notdef_outline (face, input);
          }
        hb_face_destroy (face);
      }
    }
}
