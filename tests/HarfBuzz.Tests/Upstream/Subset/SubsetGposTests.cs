// Port of test/api/test-subset-gpos.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetGposTests
{
    /* Unit tests for GPOS subsetting */

    [Fact]
        public void test_subset_gpos_lookup_subtable(){
      Face face_pwa = hb_test_open_font_file ("fonts/Roboto-Regular-gpos-.aw.ttf");
      Face face_wa = hb_test_open_font_file ("fonts/Roboto-Regular-gpos-aw.ttf");

      Set codepoints = hb_set_create ();
      Face face_pwa_subset;
      hb_set_add (codepoints, 'a');
      hb_set_add (codepoints, 'w');

      SubsetInput input = hb_subset_test_create_input (codepoints);

      hb_set_del (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG),
                  HB_TAG ('G', 'P', 'O', 'S'));

      face_pwa_subset = hb_subset_test_create_subset (face_pwa, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_wa, face_pwa_subset, HB_TAG ('G','P','O','S'));

      hb_face_destroy (face_pwa_subset);
      hb_face_destroy (face_pwa);
      hb_face_destroy (face_wa);
    }

    [Fact]
        public void test_subset_gpos_pairpos1_vf(){
      Face face_wav = hb_test_open_font_file ("fonts/AdobeVFPrototype.WAV.gpos.otf");
      Face face_wa = hb_test_open_font_file ("fonts/AdobeVFPrototype.WA.gpos.otf");

      Set codepoints = hb_set_create ();
      Face face_wav_subset;
      hb_set_add (codepoints, 'W');
      hb_set_add (codepoints, 'A');

      SubsetInput input = hb_subset_test_create_input (codepoints);

      hb_set_del (hb_subset_input_set (input, HB_SUBSET_SETS_DROP_TABLE_TAG),
                  HB_TAG ('G', 'P', 'O', 'S'));

      face_wav_subset = hb_subset_test_create_subset (face_wav, input);
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_wa, face_wav_subset, HB_TAG ('G','P','O','S'));

      hb_face_destroy (face_wav_subset);
      hb_face_destroy (face_wav);
      hb_face_destroy (face_wa);
    }

    [Fact]
        public void test_subset_gpos_device_only_pairpos(){
      string[] filenames = ["fonts/device-only-pairpos1.ttf",
                                 "fonts/device-only-pairpos2.ttf"];
      for (uint f = 0; f < (uint)filenames.Length; f++)
      {
        Face face = hb_test_open_font_file (filenames[f]);
        SubsetInput input = hb_subset_input_create_or_fail ();
        hb_subset_input_set_flags (input, HB_SUBSET_FLAGS_RETAIN_GIDS);
        hb_set_add_range (hb_subset_input_unicode_set (input), 'A', 'D');
        g_assert_true (hb_subset_input_pin_axis_location (
            input, face, HB_TAG ('T', 'E', 'S', 'T'), .25f));
        Face subset = hb_subset_or_fail (face, input);
        g_assert_nonnull (subset);
        int[] remaining = [0, 8192, 16384];
        for (int j = 0; j < remaining.Length; j++)
        {
          Font[] fonts = [hb_font_create (face), hb_font_create (subset!)];
          fonts[0].SetVariationCoordsNormalized ([4096, remaining[j]]);
          fonts[1].SetVariationCoordsNormalized ([remaining[j]]);
          Buffer[] buffers = [new Buffer (), new Buffer ()];
          for (int i = 0; i < 2; i++)
          {
            buffers[i].AddString ("ABCD");
            buffers[i].GuessSegmentProperties ();
            Shaper.Shape (fonts[i], buffers[i]);
          }
          Span<GlyphPosition> pos = buffers[0].GlyphPositions;
          Span<GlyphPosition> subset_pos = buffers[1].GlyphPositions;
          g_assert_cmpuint ((uint)pos.Length, "==", 4);
          g_assert_cmpuint ((uint)subset_pos.Length, "==", (uint)pos.Length);
          for (int i = 0; i < pos.Length; i++)
          {
            g_assert_cmpint (subset_pos[i].XAdvance, "==", pos[i].XAdvance);
            g_assert_cmpint (subset_pos[i].XOffset, "==", pos[i].XOffset);
          }
        }
        hb_face_destroy (subset);
        hb_subset_input_destroy (input);
        hb_face_destroy (face);
      }
    }

    [Fact(Skip = "LayoutSanitize always sanitizes GPOS lazily (no non-lazy mode for subsetting yet)")]
        public void test_subset_gpos_full_sanitization(){
      Face source = hb_test_open_font_file ("fonts/device-only-pairpos1.ttf");
      Face face = hb_face_builder_create ();
      Blob gpos = hb_face_reference_table (source, HB_TAG ('G','P','O','S'));
      /* Truncate the final Device table. Lazy shaping sanitization skips it. */
      Blob truncated = hb_blob_create_sub_blob (gpos, 0, hb_blob_get_length (gpos) - 1);
      g_assert_true (hb_face_builder_add_table (face, HB_TAG ('G','P','O','S'), truncated));
      Blob maxp = hb_face_reference_table (source, HB_TAG ('m','a','x','p'));
      g_assert_true (hb_face_builder_add_table (face, HB_TAG ('m','a','x','p'), maxp));
      hb_blob_destroy (maxp);
      hb_blob_destroy (truncated);
      hb_blob_destroy (gpos);

      g_assert_true (hb_face_reference_table (face, HB_TAG ('G','P','O','S')).Data.Length > 0);
      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_invert (hb_subset_input_glyph_set (input));
      for (uint i = 0; i < 2; i++)
      {
        Face subset = hb_subset_or_fail (face, input);
        g_assert_null (subset);
        g_assert_true (hb_face_reference_table (face, HB_TAG ('G','P','O','S')).Data.Length > 0);
      }

      hb_subset_input_destroy (input);
      hb_face_destroy (face);
      hb_face_destroy (source);
    }
}
