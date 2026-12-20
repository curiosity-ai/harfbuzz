// Port of test/api/test-subset-cmap.c (first pass by scripts/port-api-test.py, then by hand).
using HarfBuzz.Subset;
using static HarfBuzz.Tests.Upstream.HbApi;


// A C-shaped port: C pointers are nullable, and the asserts check them as upstream does.
#nullable disable warnings
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetCmapTests
{
    /* Unit tests for cmap subsetting */

    [Fact]
        public void test_subset_cmap_symbol(){
      string[] files = ["fonts/symbol-cmap4.ttf", "fonts/symbol-cmap12.ttf"];
      for (uint f = 0; f < (uint)files.Length; f++)
        for (uint preprocess = 0; preprocess < 2; preprocess++)
        {
          Face face = hb_test_open_font_file (files[f]);
          if (preprocess != 0)
          {
            Face preprocessed = hb_subset_preprocess (face);
            g_assert_nonnull (preprocessed);
            hb_face_destroy (face);
            face = preprocessed;
          }
          for (uint mode = 0; mode < 6; mode++)
          {
            SubsetInput input = hb_subset_input_create_or_fail ();
            Set unicodes = hb_subset_input_unicode_set (input);
            switch (mode)
            {
              case 0: hb_set_add (unicodes, 0xF041); break;
              case 1: hb_set_add (unicodes, 'A'); break;
              case 2: hb_set_add_range (unicodes, 0, 255); break;
              case 3: hb_set_invert (unicodes); break;
              case 4: hb_set_invert (unicodes); hb_set_del (unicodes, 0xF042); break;
              case 5: hb_set_add (hb_subset_input_glyph_set (input), 1); break;
            }
            Face subset = hb_subset_or_fail (face, input);
            g_assert_nonnull (subset);
            Blob cmap = hb_face_reference_table (subset, HB_TAG ('c','m','a','p'));
            g_assert_cmpuint (hb_blob_get_length (cmap), ">", 0);
            hb_blob_destroy (cmap);
            Font font = hb_font_create (subset);
            uint glyph = default, alias = default;
            g_assert_true (hb_font_get_nominal_glyph (font, 0xF041, ref glyph));
            g_assert_true (hb_font_get_nominal_glyph (font, 'A', ref alias));
            g_assert_cmpuint (glyph, "==", alias);
            g_assert_cmpint (hb_font_get_nominal_glyph (font, 'B', ref glyph), "==",
                             mode == 2 || mode == 3);
            hb_font_destroy (font);
            hb_face_destroy (subset);
            hb_subset_input_destroy (input);
          }
          hb_face_destroy (face);
        }
    }

    [Fact]
        public void test_subset_cmap(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_ac = hb_test_open_font_file ("fonts/Roboto-Regular.ac.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 99);
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_ac, face_abc_subset, HB_TAG ('c','m','a','p'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_ac);
    }

    private static void check_default_uvs_range_limit(uint format){
      byte[] maxp_data = [0, 0, 0x50, 0, 3, 1];
      byte[] cmap_data = [
        0, 0, 0, 2,                              /* cmap header */
        0, 0, 0, 5, 0, 0, 0, 48,                /* UVS encoding record */
        0, 3, 0, 10, 0, 0, 0, 20,               /* nominal encoding record */
        0, 12, 0, 0, 0, 0, 0, 28,               /* format 12 header */
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0x10, 0, 0, 0, 0x12, 0xFF, 0, 0, 0, 1,
        0, 14, 0, 0, 0, 37, 0, 0, 0, 1,         /* format 14 or 15 header */
        0, 0xFE, 0, 0, 0, 0, 21, 0, 0, 0, 0,
        0, 0, 0, 3,                              /* three adjacent 256-codepoint ranges */
        0, 0x10, 0, 0xFF,
        0, 0x11, 0, 0xFF,
        0, 0x12, 0, 0xFF,
      ];
      cmap_data[49] = (byte)format;
      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face, "cmap", cmap_data);

      uint[] counts = [1, 255, 256, 257, 512, 513, 768];
      for (uint i = 0; i < (uint)counts.Length; i++)
      {
        Set codepoints = hb_set_create ();
        hb_set_add_range (codepoints, 0x1000, 0x1000 + counts[i] - 1);
        hb_set_add (codepoints, 0xFE00);
        Face subset = hb_subset_test_create_subset (
            face, hb_subset_test_create_input (codepoints));
        hb_set_clear (codepoints);
        hb_face_collect_variation_unicodes (subset, 0xFE00, codepoints);
        g_assert_cmpuint (hb_set_get_population (codepoints), "==", counts[i]);
        Font font = hb_font_create (subset);
        uint glyph = default;
        g_assert_true (hb_font_get_variation_glyph (font, 0x1000 + counts[i] - 1,
                                                  0xFE00, ref glyph));
        g_assert_cmpuint (glyph, "==", counts[i]);
        hb_font_destroy (font);
        hb_set_destroy (codepoints);
        hb_face_destroy (subset);
      }
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cmap_default_uvs_range_limit(){
      check_default_uvs_range_limit (14);
    }
    [Fact]
        public void test_subset_cmap15_default_uvs_range_limit(){
      check_default_uvs_range_limit (15);
    }

    [Fact]
        public void test_subset_cmap_non_consecutive_glyphs(){
      Face face = hb_test_open_font_file ("fonts/Roboto-Regular.D7,D8,D9,DA,DE.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0xD7);
      hb_set_add (codepoints, 0xD8);
      hb_set_add (codepoints, 0xD9);
      hb_set_add (codepoints, 0xDA);
      hb_set_add (codepoints, 0xDE);

      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face, face_subset, HB_TAG ('c','m','a','p'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cmap_noop(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");

      Set codepoints = hb_set_create();
      Face face_abc_subset;
      hb_set_add (codepoints, 97);
      hb_set_add (codepoints, 98);
      hb_set_add (codepoints, 99);
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_abc, face_abc_subset, HB_TAG ('c','m','a','p'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
    }

    [Fact]
        public void test_subset_cmap4_no_exceeding_maximum_codepoint(){
      Face face_origin = hb_test_open_font_file ("fonts/Mplus1p-Regular.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/Mplus1p-Regular-cmap4-testing.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x20);
      hb_set_add (codepoints, 0x21);
      hb_set_add (codepoints, 0x1d542);
      hb_set_add (codepoints, 0x201a2);

      face_subset = hb_subset_test_create_subset (face_origin, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('c','m','a','p'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face_origin);
    }

    [Fact]
        public void test_subset_cmap_empty_tables(){
      Face face_abc = hb_test_open_font_file ("fonts/Roboto-Regular.abc.ttf");
      Face face_empty = hb_test_open_font_file ("fonts/Roboto-Regular.empty.ttf");

      Set codepoints = hb_set_create ();
      Face face_abc_subset;
      hb_set_add (codepoints, 100);
      hb_set_add (codepoints, 101);
      face_abc_subset = hb_subset_test_create_subset (face_abc, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_empty, face_abc_subset, HB_TAG ('c','m','a','p'));

      hb_face_destroy (face_abc_subset);
      hb_face_destroy (face_abc);
      hb_face_destroy (face_empty);
    }

    [Fact]
        public void test_subset_cmap_noto_color_emoji_noop(){
      Face face = hb_test_open_font_file ("fonts/NotoColorEmoji.cmap.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x38);
      hb_set_add (codepoints, 0x39);
      hb_set_add (codepoints, 0xAE);
      hb_set_add (codepoints, 0x2049);
      hb_set_add (codepoints, 0x20E3);
      hb_set_add (codepoints, 0xfe0f);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face, face_subset, HB_TAG ('c','m','a','p'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_cmap_noto_color_emoji_non_consecutive_glyphs(){
      Face face = hb_test_open_font_file ("fonts/NotoColorEmoji.cmap.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/NotoColorEmoji.cmap.38,AE,2049.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x38);
      hb_set_add (codepoints, 0xAE);
      hb_set_add (codepoints, 0x2049);
      hb_set_add (codepoints, 0xfe0f);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('c','m','a','p'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_DMAP(){
      byte[] maxp_data = [
        0, 0, 0x50, 0, 0, 7,
      ];
      byte[] cmap_data = [
        0, 0, 0, 2,                              /* cmap header */
        0, 3, 0, 10, 0, 0, 0, 20,               /* encoding records */
        0, 0, 0, 5, 0, 0, 0, 48,
        0, 12, 0, 0, 0, 0, 0, 28,               /* format 12 header */
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, (byte)'A', 0, 0, 0, (byte)'B', 0, 0, 0, 1, /* format 12 group */
        0, 14, 0, 0, 0, 40, 0, 0, 0, 1,         /* format 14 header */
        0, 0xFE, 0x0F, 0, 0, 0, 0, 0, 0, 0, 21, /* variation selector */
        0, 0, 0, 3,                               /* non-default UVS count */
        0, 0, (byte)'A', 0, 3,
        0, 0, (byte)'B', 0, 3,
        0, 0, (byte)'C', 0, 3,
      ];
      byte[] dmap_data = [
        0, 0, 0, 2,                              /* DMAP header */
        0, 3, 0, 10, 0, 0, 0, 20,               /* encoding records */
        0, 0, 0, 5, 0, 0, 0, 60,
        0, 12, 0, 0, 0, 0, 0, 40,               /* format 12 header */
        0, 0, 0, 0, 0, 0, 0, 2,
        0, 0, 0, (byte)'A', 0, 0, 0, (byte)'A', 0, 0, 0, 4, /* format 12 groups */
        0, 0, 0, (byte)'C', 0, 0, 0, (byte)'C', 0, 0, 0, 5,
        0, 14, 0, 0, 0, 38, 0, 0, 0, 1,         /* format 14 header */
        0, 0xFE, 0x0F, 0, 0, 0, 21, 0, 0, 0, 29, /* variation selector */
        0, 0, 0, 1, 0, 0, (byte)'B', 0,               /* default UVS */
        0, 0, 0, 1, 0, 0, (byte)'A', 0, 6,            /* non-default UVS */
      ];

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face, "cmap", cmap_data);
      HB_FACE_ADD_TABLE (face, "DMAP", dmap_data);

      Font font = hb_font_create (face);
      uint glyph = default;
      g_assert_true (hb_font_get_nominal_glyph (font, 'A', ref glyph));
      g_assert_cmpuint (glyph, "==", 4);
      g_assert_true (hb_font_get_nominal_glyph (font, 'B', ref glyph));
      g_assert_cmpuint (glyph, "==", 2);
      g_assert_true (hb_font_get_nominal_glyph (font, 'C', ref glyph));
      g_assert_cmpuint (glyph, "==", 5);
      uint[] unicodes = ['A', 'B', 'C'];
      uint[] glyphs = new uint[3];
      uint found = 0;
      for (int k = 0; k < 3 && hb_font_get_nominal_glyph (font, unicodes[k], ref glyphs[k]); k++) found++;
      g_assert_cmpuint (found, "==", 3);
      g_assert_cmpuint (glyphs[0], "==", 4);
      g_assert_cmpuint (glyphs[1], "==", 2);
      g_assert_cmpuint (glyphs[2], "==", 5);
      g_assert_true (hb_font_get_variation_glyph (font, 'A', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 6);
      g_assert_true (hb_font_get_variation_glyph (font, 'B', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 2);
      g_assert_true (hb_font_get_variation_glyph (font, 'C', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 3);
      hb_font_destroy (font);

      Set set = hb_set_create ();
      Map mapping = hb_map_create ();
      hb_face_collect_nominal_glyph_mapping (face, mapping, set);
      g_assert_cmpuint (hb_set_get_population (set), "==", 3);
      g_assert_cmpuint (hb_map_get (mapping, 'A'), "==", 4);
      g_assert_cmpuint (hb_map_get (mapping, 'B'), "==", 2);
      g_assert_cmpuint (hb_map_get (mapping, 'C'), "==", 5);
      hb_map_destroy (mapping);

      hb_set_clear (set);
      hb_face_collect_variation_selectors (face, set);
      g_assert_true (hb_set_has (set, 0xFE0F));
      hb_set_clear (set);
      hb_face_collect_variation_unicodes (face, 0xFE0F, set);
      g_assert_cmpuint (hb_set_get_population (set), "==", 3);
      g_assert_true (hb_set_has (set, 'A'));
      g_assert_true (hb_set_has (set, 'B'));
      g_assert_true (hb_set_has (set, 'C'));
      hb_set_destroy (set);

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 'A');
      hb_set_add (codepoints, 'B');
      hb_set_add (codepoints, 'C');
      hb_set_add (codepoints, 0xFE0F);
      Face subset = hb_subset_test_create_subset (face,
    					    hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      Blob dmap = hb_face_reference_table (subset, HB_TAG ('D','M','A','P'));
      g_assert_cmpuint (hb_blob_get_length (dmap), ">", 0);
      hb_blob_destroy (dmap);

      font = hb_font_create (subset);
      g_assert_true (hb_font_get_nominal_glyph (font, 'A', ref glyph));
      g_assert_cmpuint (glyph, "==", 3);
      g_assert_true (hb_font_get_nominal_glyph (font, 'B', ref glyph));
      g_assert_cmpuint (glyph, "==", 1);
      g_assert_true (hb_font_get_nominal_glyph (font, 'C', ref glyph));
      g_assert_cmpuint (glyph, "==", 4);
      g_assert_true (hb_font_get_variation_glyph (font, 'A', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 5);
      g_assert_true (hb_font_get_variation_glyph (font, 'B', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 1);
      g_assert_true (hb_font_get_variation_glyph (font, 'C', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 2);
      hb_font_destroy (font);

      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    /* Many encoding records sharing one format 12 subtable whose group spans
     * all of Unicode: the subsetter must collect the subtable once, and only
     * up to the font's glyph count, instead of once per record. */
    [Fact]
        public void test_subset_cmap_shared_subtable_many_records(){
      const uint num_records = 4000;
      byte[] maxp_data = [
        0, 0, 0x50, 0, 0, 3,
      ];
      uint cmap_len = 4 + 8 * num_records + 16 + 12;
      byte[] cmap_data = new byte[cmap_len];
      int p = 0;
      cmap_data[p++] = 0; cmap_data[p++] = 0;                                  /* version */
      cmap_data[p++] = (byte)(num_records >> 8); cmap_data[p++] = (byte)(num_records & 0xFF);  /* numTables */
      uint subtable_offset = 4 + 8 * num_records;
      for (uint i = 0; i < num_records; i++)
      {
        cmap_data[p++] = 0; cmap_data[p++] = 3; cmap_data[p++] = 0; cmap_data[p++] = 10; /* platform 3, encoding 10 */
        cmap_data[p++] = (byte)(subtable_offset >> 24); cmap_data[p++] = (byte)(subtable_offset >> 16);
        cmap_data[p++] = (byte)(subtable_offset >> 8);  cmap_data[p++] = (byte)subtable_offset;
      }
      byte[] subtable = [
        0, 12, 0, 0, 0, 0, 0, 28,                          /* format 12 header */
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, (byte)'A', 0, 0x10, 0xFF, 0xFF, 0, 0, 0, 1,     /* U+0041..U+10FFFF -> 1... */
      ];
      subtable.CopyTo (cmap_data, p);

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      Blob cmap_blob = hb_blob_create_or_fail (cmap_data, cmap_len,
    						 HB_MEMORY_MODE_WRITABLE,
    						 null, null);
      hb_face_builder_add_table (face, HB_TAG ('c','m','a','p'), cmap_blob);
      hb_blob_destroy (cmap_blob);

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 'A');
      Face subset = hb_subset_test_create_subset (face,
    						    hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      Font font = hb_font_create (subset);
      uint glyph = default;
      g_assert_true (hb_font_get_nominal_glyph (font, 'A', ref glyph));
      g_assert_cmpuint (glyph, "==", 1);
      g_assert_false (hb_font_get_nominal_glyph (font, 'B', ref glyph));
      hb_font_destroy (font);

      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    /* Several encoding records that repeat one (platformID, encodingID) pair,
     * two sharing a subtable and one with its own copy: the subset must keep
     * only the first record of the pair, so the output cmap has a single
     * encoding record and still maps the retained code point. */
    [Fact]
        public void test_subset_cmap_repeated_encoding_records(){
      byte[] maxp_data = [
        0, 0, 0x50, 0, 0, 3,
      ];
      byte[] cmap_data = [
        0, 0, 0, 3,                                    /* version, numTables = 3 */
        0, 3, 0, 10, 0, 0, 0, 28,                      /* (3,10) -> subtable A */
        0, 3, 0, 10, 0, 0, 0, 28,                      /* (3,10) -> subtable A */
        0, 3, 0, 10, 0, 0, 0, 56,                      /* (3,10) -> subtable B */
        /* subtable A at 28 */
        0, 12, 0, 0, 0, 0, 0, 28,
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, (byte)'A', 0, 0x10, 0xFF, 0xFF, 0, 0, 0, 1,
        /* subtable B at 56 */
        0, 12, 0, 0, 0, 0, 0, 28,
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, (byte)'A', 0, 0x10, 0xFF, 0xFF, 0, 0, 0, 1,
      ];

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face, "cmap", cmap_data);

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 'A');
      Face subset = hb_subset_test_create_subset (face,
    						    hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      Blob @out = hb_face_reference_table (subset, HB_TAG ('c','m','a','p'));
      uint out_len = 0;
      byte[] out_data = hb_blob_get_data (@out, ref out_len);
      g_assert_cmpuint (out_len, ">=", 4);
      uint num_tables = (uint)((out_data[2] << 8) | out_data[3]);
      g_assert_cmpuint (num_tables, "==", 1);
      hb_blob_destroy (@out);

      Font font = hb_font_create (subset);
      uint glyph = default;
      g_assert_true (hb_font_get_nominal_glyph (font, 'A', ref glyph));
      g_assert_cmpuint (glyph, "==", 1);
      hb_font_destroy (font);

      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    private static void write_be(Span<byte> p, uint value, uint size){
      while (size-- > 0)
      {
        p[(int)size] = (byte)(value & 0xFF);
        value >>= 8;
      }
    }

    [Fact]
        public void test_subset_DMAP_shared_default_uvs(){
      /* 20000 variation selectors sharing one Default UVS table whose ranges
       * cover U+0000..U+A7FF, plus an empty DMAP so the subsetter takes the
       * DMAP closure path.  Only the first selector has a non-default mapping.
       * The glyph closure must not resolve every covered codepoint for every
       * selector; that used to take tens of seconds. */
      byte[] maxp_data = [0, 0, 0x50, 0, 0, 3];
      byte[] dmap_data = [0, 0, 0, 0];
      byte[] cmap_start = [
        0, 0, 0, 2,                              /* cmap header */
        0, 0, 0, 5, 0, 0, 0, 48,                /* UVS encoding record */
        0, 3, 0, 10, 0, 0, 0, 20,               /* nominal encoding record */
        0, 13, 0, 0, 0, 0, 0, 28,               /* format 13 header */
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, 0, 0, 0, 0xA8, 0, 0, 0, 0, 1,  /* U+0000..U+A800 -> glyph 1 */
      ];
      const uint num_selectors = 20000;
      const uint num_ranges = 0xA8;
      const uint default_uvs = 10 + 11 * num_selectors;
      const uint non_default_uvs = default_uvs + 4 + 4 * num_ranges;
      const uint format14_length = non_default_uvs + 4 + 5;
      uint cmap_length = (uint)cmap_start.Length + format14_length;
      byte[] cmap_data = new byte[cmap_length];
      Span<byte> format14 = cmap_data.AsSpan (cmap_start.Length);
      cmap_start.CopyTo (cmap_data, 0);

      write_be (format14[(int)(0)..], 14, 2);                      /* format 14 header */
      write_be (format14[(int)(2)..], format14_length, 4);
      write_be (format14[(int)(6)..], num_selectors, 4);
      for (uint i = 0; i < num_selectors; i++)
      {
        Span<byte> record = format14[(int)(10 + 11 * i)..];   /* variation selector */
        write_be (record[0..], 0xE0100 + i, 3);
        write_be (record[3..], default_uvs, 4);
        write_be (record[7..], i != 0 ? 0 : non_default_uvs, 4);
      }
      write_be (format14[(int)(default_uvs)..], num_ranges, 4);    /* default UVS */
      for (uint i = 0; i < num_ranges; i++)
      {
        write_be (format14[(int)(default_uvs + 4 + 4 * i)..], i << 8, 3);
        write_be (format14[(int)(default_uvs + 4 + 4 * i + 3)..], 0xFF, 1);
      }
      write_be (format14[(int)(non_default_uvs)..], 1, 4);         /* non-default UVS */
      write_be (format14[(int)(non_default_uvs + 4)..], 0xA800, 3);
      write_be (format14[(int)(non_default_uvs + 7)..], 2, 2);

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "maxp", maxp_data);
      HB_FACE_ADD_TABLE (face, "DMAP", dmap_data);
      Blob blob = hb_blob_create (cmap_data, cmap_length,
    				    HB_MEMORY_MODE_WRITABLE, null, null);
      g_assert_true (hb_face_builder_add_table (face, HB_TAG ('c','m','a','p'), blob));
      hb_blob_destroy (blob);

      SubsetInput input = hb_subset_input_create_or_fail ();
      hb_set_invert (hb_subset_input_unicode_set (input));
      SubsetPlan plan = hb_subset_plan_create_or_fail (face, input);
      g_assert_nonnull (plan);
      /* notdef, the nominal glyph and the one non-default variant. */
      g_assert_cmpuint (hb_map_get_population (hb_subset_plan_old_to_new_glyph_mapping (plan)), "==", 3);
      g_assert_true (hb_map_has (hb_subset_plan_old_to_new_glyph_mapping (plan), 2));
      hb_subset_plan_destroy (plan);
      hb_subset_input_destroy (input);

      hb_face_destroy (face);
    }
    [Fact(Skip = "beyond-64k MAXP and cmap format 15 are not supported yet")]
        public void test_subset_cmap_format15(){
      byte[] MAXP_data = [0, 0, 80, 0, 1, 0, 2, 0];
      byte[] cmap_data = [
        0, 0, 0, 3,				/* cmap header */
        0, 0, 0, 4, 0, 0, 0, 28,		/* encoding records */
        0, 0, 0, 5, 0, 0, 0, 56,
        0, 0, 0, 5, 0, 0, 0, 86,
        0, 12, 0, 0, 0, 0, 0, 28,		/* format 12 header */
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, (byte)'A', 0, 0, 0, (byte)'A', 0, 1, 0, 1, /* format 12 group */
        0, 14, 0, 0, 0, 30, 0, 0, 0, 1,	/* format 14 header */
        0, 0xFE, 0x0F, 0, 0, 0, 0, 0, 0, 0, 21, /* variation selector */
        0, 0, 0, 1, 0, 0, (byte)'A', 0, 2,	/* non-default UVS */
        0, 15, 0, 0, 0, 31, 0, 0, 0, 1,	/* format 15 header */
        0, 0xFE, 0x0F, 0, 0, 0, 0, 0, 0, 0, 21, /* variation selector */
        0, 0, 0, 1, 0, 0, (byte)'A', 1, 0, 1,	/* non-default UVS */
      ];

      Face face = hb_face_builder_create ();
      HB_FACE_ADD_TABLE (face, "MAXP", MAXP_data);
      HB_FACE_ADD_TABLE (face, "cmap", cmap_data);

      Font font = hb_font_create (face);
      uint glyph = default;
      g_assert_true (hb_font_get_variation_glyph (font, 'A', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 0x10001);
      hb_font_destroy (font);

      Set set = hb_set_create ();
      hb_face_collect_variation_selectors (face, set);
      g_assert_true (hb_set_has (set, 0xFE0F));
      hb_set_clear (set);
      hb_face_collect_variation_unicodes (face, 0xFE0F, set);
      g_assert_true (hb_set_has (set, 'A'));
      hb_set_destroy (set);

      Set codepoints = hb_set_create ();
      hb_set_add (codepoints, 'A');
      hb_set_add (codepoints, 0xFE0F);
      Face subset = hb_subset_test_create_subset (face,
    						    hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      font = hb_font_create (subset);
      g_assert_true (hb_font_get_variation_glyph (font, 'A', 0xFE0F, ref glyph));
      g_assert_cmpuint (glyph, "==", 2);
      hb_font_destroy (font);

      hb_face_destroy (subset);
      hb_face_destroy (face);
    }

    // TODO(rsheeter) test cmap to no codepoints
}
