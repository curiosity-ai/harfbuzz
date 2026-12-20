// Port of test/api/test-subset-cbdt.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetCbdtTests
{
    /* Unit tests for CBDT/CBLC subsetting */

    [Fact]
        public void test_subset_cbdt_noop(){
      Face face = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x38);
      hb_set_add (codepoints, 0x39);
      hb_set_add (codepoints, 0xAE);
      hb_set_add (codepoints, 0x2049);
      hb_set_add (codepoints, 0x20E3);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face, face_subset, HB_TAG ('C','B','L','C'));
      hb_subset_test_check (face, face_subset, HB_TAG ('C','B','D','T'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cbdt_keep_one(){
      Face face = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.default.39.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x39);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','L','C'));
      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','D','T'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cbdt_keep_one_last_subtable(){
      Face face = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.default.2049.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x2049);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','L','C'));
      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','D','T'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cbdt_keep_multiple_subtables(){
      Face face = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.multiple_size_tables.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.multiple_size_tables.default.38,AE,2049.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x38);
      hb_set_add (codepoints, 0xAE);
      hb_set_add (codepoints, 0x2049);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','L','C'));
      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','D','T'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cbdt_index_format_3(){
      Face face = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.index_format3.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/NotoColorEmoji.subset.index_format3.default.38,AE,2049.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x38);
      hb_set_add (codepoints, 0xAE);
      hb_set_add (codepoints, 0x2049);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','L','C'));
      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','B','D','T'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cbdt_overlapping_images(){
      /* One format 3 subtable whose offsetArray alternates 0, CBDT_LENGTH, so
       * every even glyph claims the whole CBDT table as its image and every odd
       * glyph has none.  Each block is in bounds, but copying them all would
       * blow the output up to NUM_GLYPHS / 2 times the source table. */
      const int  NUM_GLYPHS = 1024, CBDT_LENGTH = 1024 ;
      byte[] MAXP_data = CBytes(6, [0, 0, 80, 0, 4, 0]);
      byte[] CBDT_data = CBytes(CBDT_LENGTH, [0, 3, 0, 0]);
      byte[] CBLC_data = CBytes(8 + 48 + 8 + 8 + 2 * (NUM_GLYPHS + 1), [0, 3, 0, 0, 0, 0, 0, 1, 0, 0, 0, 56, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 255, 32, 32, 32, 1, 0, 0, 3, 255, 0, 0, 0, 8, 0, 3, 0, 17, 0, 0, 0, 0]);
      Span<byte> offsets = CBLC_data.AsSpan (8 + 48 + 8 + 8);
      for (int i = 1; i <= NUM_GLYPHS; i += 2)
      {
        offsets[2 * i] = CBDT_LENGTH >> 8;
        offsets[2 * i + 1] = CBDT_LENGTH & 0xFF;
      }

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", MAXP_data);
      HB_FACE_ADD_TABLE (face, "CBLC", CBLC_data);
      HB_FACE_ADD_TABLE (face, "CBDT", CBDT_data);

      Set glyphs = hb_set_create ();
      hb_set_add_range (glyphs, 0, NUM_GLYPHS - 1);
      Face face_subset = hb_subset_test_create_subset (
          face, hb_subset_test_create_input_from_glyphs (glyphs));
      hb_set_destroy (glyphs);

      /* The subsetter copies at most HB_SUBSET_CBDT_MAX_COPY_FACTOR times the
       * source table; here that drops the strike instead of emitting 512 KiB. */
      Blob cbdt = hb_face_reference_table (face_subset, HB_TAG ('C','B','D','T'));
      g_assert_cmpuint (hb_blob_get_length (cbdt), "<=", 64 * CBDT_LENGTH);
      hb_blob_destroy (cbdt);

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    private static void put_u16(Span<byte> p, uint v){ p[0] = (byte)(v >> 8); p[1] = (byte)v; }

    private static void put_u32(Span<byte> p, uint v){ put_u16 (p, v >> 16); put_u16 (p[2..], v); }

    [Fact]
        public void test_subset_cbdt_many_records(){
      /* 64 strikes that all point at one array of 16384 IndexSubtableRecords,
       * none of which covers a glyph of the 65535-glyph font.  Keeping every
       * glyph used to search the whole array once per glyph and strike; the
       * subsetter now walks the records once per strike, so this must finish
       * quickly rather than spin. */
      const uint num_glyphs = 65535;
      const uint num_strikes = 64;
      const uint num_records = 16384;
      const uint strike_size = 48;
      const uint record_size = 8;
      const uint array_offset = 8 + num_strikes * strike_size;
      const uint cblc_length = array_offset + num_records * record_size;
      byte[] maxp_data = new byte[6]; new byte[] { 0x00, 0x00, 0x50, 0x00, 0xFF, 0xFF }.CopyTo(maxp_data, 0);
      byte[] cbdt_data = new byte[4]; new byte[] { 0x00, 0x03, 0x00, 0x00 }.CopyTo(cbdt_data, 0);
      byte[] cblc_data = new byte[cblc_length];
      Span<byte> p;
      uint i = default;

      put_u32 (cblc_data, 0x00030000); /* version */
      put_u32 (cblc_data.AsSpan (4), num_strikes);
      for (i = 0; i < num_strikes; i++)
      {
        p = cblc_data.AsSpan ((int)(8 + i * strike_size));
        put_u32 (p, array_offset);	/* indexSubtableArrayOffset */
        put_u32 (p[8..], num_records);	/* numberOfIndexSubtables */
        put_u16 (p[40..], 0);		/* startGlyphIndex */
        put_u16 (p[42..], num_glyphs - 1);	/* endGlyphIndex */
        p[44] = p[45] = 32;		/* ppemX, ppemY */
        p[46] = 32;			/* bitDepth */
        p[47] = 1;			/* flags */
      }
      for (i = 0; i < num_records; i++)
      {
        p = cblc_data.AsSpan ((int)(array_offset + i * record_size));
        put_u16 (p, 0xFFFF);		/* firstGlyphIndex */
        put_u16 (p[2..], 0xFFFF);	/* lastGlyphIndex */
        put_u32 (p[4..], 0);		/* offsetToSubtable */
      }

      Blob maxp = hb_blob_create (maxp_data, maxp_data.Length, HB_MEMORY_MODE_READONLY, null, null);
      Blob cblc = hb_blob_create (cblc_data, cblc_length, HB_MEMORY_MODE_WRITABLE, null, null);
      Blob cbdt = hb_blob_create (cbdt_data, cbdt_data.Length, HB_MEMORY_MODE_READONLY, null, null);
      Face builder = hb_face_builder_create ();
      hb_face_builder_add_table (builder, HB_TAG ('m','a','x','p'), maxp);
      hb_face_builder_add_table (builder, HB_TAG ('C','B','L','C'), cblc);
      hb_face_builder_add_table (builder, HB_TAG ('C','B','D','T'), cbdt);
      Blob face_blob = hb_face_reference_blob (builder);
      Face face = hb_face_create (face_blob, 0);
      g_assert_cmpuint (hb_face_get_glyph_count (face), "==", num_glyphs);

      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_subset_input_keep_everything (input);
      Face face_subset = hb_subset_test_create_subset (face, input);

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
      hb_blob_destroy (face_blob);
      hb_face_destroy (builder);
      hb_blob_destroy (cbdt);
      hb_blob_destroy (cblc);
      hb_blob_destroy (maxp);
    }

    [Fact]
        public void test_subset_cbdt_glyph_map_beyond_64k(){
      /* One format 1 subtable with a one-byte image for each of glyphs 1..5.
       * The glyph mapping renumbers them 65534..65538.  CBLC holds 16-bit glyph
       * ids, so only the first two can keep their bitmaps; the others used to
       * wrap around and be written behind a gap of 65536 glyphs. */
      const int  NUM_GLYPHS = 6 ;
      byte[] MAXP_data = CBytes(6, [0, 0, 80, 0, 0, 6]);
      byte[] CBDT_data = CBytes(4 + NUM_GLYPHS - 1, [0, 3, 0, 0]);
      byte[] CBLC_data = CBytes(8 + 48 + 8 + 8 + 4 * NUM_GLYPHS, [0, 3, 0, 0, 0, 0, 0, 1, 0, 0, 0, 56, 0, 0, 0, 40, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 5, 32, 32, 32, 1, 0, 1, 0, 5, 0, 0, 0, 8, 0, 1, 0, 17, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 4, 0, 0, 0, 5]);

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", MAXP_data);
      HB_FACE_ADD_TABLE (face, "CBLC", CBLC_data);
      HB_FACE_ADD_TABLE (face, "CBDT", CBDT_data);

      Set glyphs = hb_set_create ();
      hb_set_add_range (glyphs, 1, NUM_GLYPHS - 1);
      SubsetInput input = hb_subset_test_create_input_from_glyphs (glyphs);
      hb_set_destroy (glyphs);
      /* The unmapped glyphs 2..5 follow as 65535..65538. */
      input.GlyphMap[1] = 65534;
      Face face_subset = hb_subset_test_create_subset (face, input);

      /* Glyphs 65534 and 65535 are kept, in a record without gaps. */
      Blob cblc = hb_face_reference_table (face_subset, HB_TAG ('C','B','L','C'));
      uint cblc_length = default;
      byte[] cblc_data = hb_blob_get_data (cblc, ref cblc_length);
      g_assert_cmpuint (cblc_length, "==", 8 + 48 + 8 + 8 + 4 * 3);
      g_assert_cmpuint ((uint)(cblc_data[8 + 40] << 8 | cblc_data[8 + 41]), "==", 65534); /* startGlyphIndex */
      g_assert_cmpuint ((uint)(cblc_data[8 + 42] << 8 | cblc_data[8 + 43]), "==", 65535); /* endGlyphIndex */
      g_assert_cmpuint ((uint)(cblc_data[8 + 48] << 8 | cblc_data[8 + 49]), "==", 65534); /* firstGlyphIndex */
      g_assert_cmpuint ((uint)(cblc_data[8 + 50] << 8 | cblc_data[8 + 51]), "==", 65535); /* lastGlyphIndex */
      hb_blob_destroy (cblc);

      Blob cbdt = hb_face_reference_table (face_subset, HB_TAG ('C','B','D','T'));
      g_assert_cmpuint (hb_blob_get_length (cbdt), "==", 4 + 2);
      hb_blob_destroy (cbdt);

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    // TODO: add support/tests for index formats 2,4,5 (image formats are treated as
    // opaque blobs when subsetting so don't need to be tested separately).
    // TODO: add a test that keeps no codepoints.
}
