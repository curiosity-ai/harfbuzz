// Port of test/api/test-subset-colr.c.
using HarfBuzz.Subset;
using Xunit;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SubsetColrTests
{
    /* Unit tests for COLR subsetting */

    [Fact]
        public void test_subset_colr_noop(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, '2');
      hb_set_add (codepoints, 0x3297);
      hb_set_add (codepoints, 0x3299);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_colr_keep_one_colr_glyph(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.default.3297.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, 0x3297);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_colr_keep_mixed_glyph(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.default.32,3299.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, '2');
      hb_set_add (codepoints, 0x3299);
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_subset_colr_keep_no_colr_glyph(){
      Face face = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.ttf");
      Face face_expected = hb_test_open_font_file ("fonts/TwemojiMozilla.subset.default.32.ttf");

      Set codepoints = hb_set_create ();
      Face face_subset;
      hb_set_add (codepoints, '2');
      face_subset = hb_subset_test_create_subset (face, hb_subset_test_create_input (codepoints));
      hb_set_destroy (codepoints);

      hb_subset_test_check (face_expected, face_subset, HB_TAG ('C','O','L','R'));

      hb_face_destroy (face_subset);
      hb_face_destroy (face_expected);
      hb_face_destroy (face);
    }

    private static uint read_uint_be(byte[] p, long o, int count)
    {
        uint value = 0;
        for (int i = 0; i < count; i++) value = (value << 8) | p[o + i];
        return value;
    }

    private static byte[] ColrData(Face face, out uint length)
    {
        byte[] data = hb_face_reference_table(face, HB_TAG('C', 'O', 'L', 'R')).Data.ToArray();
        length = (uint)data.Length;
        return data;
    }

    [Fact]
    public void test_subset_colr_wide_scales()
    {
        Face face = hb_test_open_font_file("fonts/colr-wide-scale.ttf");
        for (int composed = 0; composed < 2; composed++)
        {
            Face source = face;
            if (composed != 0)
            {
                SubsetInput pinput = hb_subset_input_create_or_fail();
                hb_set_add_range(hb_subset_input_glyph_set(pinput), 0, 16);
                Assert.True(hb_subset_input_pin_axis_location(pinput, source, HB_TAG('w', 'd', 't', 'h'), 0));
                source = hb_subset_test_create_subset(source, pinput);
            }
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_set_add_range(hb_subset_input_glyph_set(input), 0, 16);
            Assert.True(hb_subset_input_pin_axis_location(input, source, HB_TAG('w', 'g', 'h', 't'), 1));
            if (composed == 0) Assert.True(hb_subset_input_pin_axis_location(input, source, HB_TAG('w', 'd', 't', 'h'), 0));
            Face subset = hb_subset_test_create_subset(source, input);
            byte[] data = ColrData(subset, out uint length);
            Assert.True(length >= 34);
            uint list = read_uint_be(data, 14, 4);
            Assert.True(list + 4 + (16 * 6) <= length);
            Assert.Equal(16u, read_uint_be(data, list, 4));
            for (uint i = 0; i < 16; i++)
            {
                uint paint = list + read_uint_be(data, list + 4 + (i * 6) + 2, 4);
                Assert.True(paint + 7 <= length);
                Assert.Equal(12, data[paint]); // PaintTransform
                float sx = i % 8 < 4 ? 2.5f : -2.5f;
                float sy = i % 4 < 2 ? -sx : sx;
                float cx = i % 2 != 0 ? (i < 8 ? 40 : 30003) : 0;
                float cy = i % 2 != 0 ? (i < 8 ? -34 : -30005) : 0;
                float xx = 1, yy = 1, dx = 0, dy = 0;
                uint depth = 0;
                while (data[paint] == 12)
                {
                    Assert.True(paint + 7 <= length);
                    uint transform = paint + read_uint_be(data, paint + 4, 3);
                    Assert.True(transform + 24 <= length);
                    float[] values = new float[6];
                    for (uint j = 0; j < 6; j++) values[j] = (int)read_uint_be(data, transform + (j * 4), 4) / 65536f;
                    Assert.Equal(0f, values[1]);
                    Assert.Equal(0f, values[2]);
                    dx += xx * values[4];
                    dy += yy * values[5];
                    xx *= values[0];
                    yy *= values[3];
                    paint += read_uint_be(data, paint + 1, 3);
                    Assert.True(paint < length);
                    Assert.True(++depth <= 5);
                }
                Assert.Equal(2, data[paint]); // PaintSolid
                Assert.Equal(sx, xx);
                Assert.Equal(sy, yy);
                Assert.Equal(cx * (1 - sx), dx);
                Assert.Equal(cy * (1 - sy), dy);
            }
        }
    }

    private static Face instance_colr_at(Face face, uint pins, float weight)
    {
        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add_range(hb_subset_input_glyph_set(input), 0, 30);
        if ((pins & 1) != 0) Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('w', 'g', 'h', 't'), weight));
        if ((pins & 2) != 0) Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('w', 'd', 't', 'h'), 0));
        return hb_subset_test_create_subset(face, input);
    }

    private static void check_clip_rounding(Face face, float weight, bool variable)
    {
        int[][] deltas = [[-1, -1, 1, 1], [1, 1, -1, -1], [1, -1, 1, -1], [-1, 1, -1, 1]];
        Font font = hb_font_create(face);
        if (variable)
        {
            int[] coords = [(int)(weight * 16384), 0];
            hb_font_set_var_coords_normalized(font, coords, 2);
        }
        for (uint i = 0; i < 4; i++)
        {
            int xMin = (int)MathF.Floor(50 + (weight * deltas[i][0]));
            int yMin = (int)MathF.Floor(50 + (weight * deltas[i][1]));
            int xMax = (int)MathF.Ceiling(500 + (weight * deltas[i][2]));
            int yMax = (int)MathF.Ceiling(500 + (weight * deltas[i][3]));
            GlyphExtents extents = default;
            Assert.True(hb_font_get_glyph_extents(font, i + 1, ref extents));
            Assert.Equal(xMin, extents.XBearing);
            Assert.Equal(yMax, extents.YBearing);
            Assert.Equal(xMax - xMin, extents.Width);
            Assert.Equal(yMin - yMax, extents.Height);
        }
    }

    [Fact]
    public void test_subset_colr_clip_rounding()
    {
        Face face = hb_test_open_font_file("fonts/colr-clip-rounding.ttf");
        for (uint step = 0; step <= 4; step++)
        {
            float weight = step / 4f;
            check_clip_rounding(face, weight, true);
            for (uint first = 0; first <= 2; first++)
            {
                Face partial = first != 0 ? instance_colr_at(face, first, weight) : face;
                Face full = instance_colr_at(partial, first != 0 ? 3 - first : 3, weight);
                check_clip_rounding(full, weight, false);
            }
        }
    }

    [Fact]
    public void test_subset_colr_negative_radii()
    {
        Face face = hb_test_open_font_file("fonts/colr-negative-radii.ttf");
        Face full = instance_colr_at(face, 3, 1);
        byte[] data = ColrData(full, out uint length);
        Assert.True(length >= 34);
        uint list = read_uint_be(data, 14, 4);
        Assert.True(list + 4 + (30 * 6) <= length);
        Assert.Equal(30u, read_uint_be(data, list, 4));
        int[][] expected =
        [
            [410, 215, 500, 810, 415, 1100],
            [-90, -35, 650, 310, 165, 50],
            [-790, -385, 100, -390, -185, 0],
            [810, 415, 0, 1210, 615, 100],
        ];
        int[] variant1Extend = [-390, -185, 1100, 10, 15, 500];
        double[] alphas = [0.25, 0.5, 1];
        for (uint i = 0; i < 30; i++)
        {
            uint paint = list + read_uint_be(data, list + 4 + (i * 6) + 2, 4);
            Assert.True(paint + 5 <= length);
            uint variant = i % 5, extend = i / 5 % 3;
            if (variant == 4)
            {
                Assert.Equal(2, data[paint]);
                Assert.Equal(0u, read_uint_be(data, paint + 3, 2));
                continue;
            }
            Assert.Equal(6, data[paint]);
            Assert.True(paint + 16 <= length);
            for (uint j = 0; j < 6; j++)
            {
                int value = (int)read_uint_be(data, paint + 4 + (j * 2), 2);
                if (j % 3 != 2) value = (short)value;
                int wanted = expected[variant][j];
                if (variant == 1 && extend != 0) wanted = variant1Extend[j];
                Assert.Equal(wanted, value);
            }
            uint line = paint + read_uint_be(data, paint + 1, 3);
            Assert.True(line + 3 <= length);
            Assert.Equal(extend, data[line]);
            uint count = read_uint_be(data, line + 1, 2);
            uint wanted_count = extend == 0 && variant >= 2 ? 1u : 3u;
            Assert.Equal(wanted_count, count);
            Assert.True(line + 3 + (count * 6) <= length);
            for (uint j = 0; j < count; j++)
            {
                double offset = (short)read_uint_be(data, line + 3 + (j * 6), 2) / 16384.0;
                double alpha = (short)read_uint_be(data, line + 7 + (j * 6), 2) / 16384.0;
                double wanted_offset = 0, wanted_alpha = alphas[j];
                if (extend == 0 && variant == 0) wanted_offset = -1 + (j * 0.5);
                if (extend == 0 && variant == 1) wanted_offset = 0.25 + (j * 0.5);
                if (extend == 0 && variant == 2) wanted_alpha = 0.25;
                if (extend == 0 && variant == 3) wanted_alpha = 1;
                if (extend != 0) wanted_offset = (extend == 2 && variant < 2 ? -1 : -2) + (j * 0.5);
                Assert.Equal(wanted_offset, offset);
                Assert.Equal(wanted_alpha, alpha);
            }
        }
        for (uint first = 1; first <= 2; first++)
        {
            Face partial = instance_colr_at(face, first, 1);
            Face composed = instance_colr_at(partial, 3 - first, 1);
            hb_subset_test_check(full, composed, HB_TAG('C', 'O', 'L', 'R'));
        }
    }

    [Fact]
    public void test_subset_colr_negative_radii_precision()
    {
        Face face = hb_test_open_font_file("fonts/colr-negative-radii-precision.ttf");
        Face subset = instance_colr_at(face, 3, 1);
        byte[] data = ColrData(subset, out uint length);
        Assert.True(length >= 34);
        uint list = read_uint_be(data, 14, 4);
        uint paint = list + read_uint_be(data, list + 6, 4);
        Assert.True(paint + 16 <= length);
        Assert.Equal(6, data[paint]);
        Assert.Equal(650u, read_uint_be(data, paint + 8, 2));
        Assert.Equal(50u, read_uint_be(data, paint + 14, 2));
        uint line = paint + read_uint_be(data, paint + 1, 3);
        Assert.True(line + 21 <= length);
        Assert.Equal(3u, read_uint_be(data, line + 1, 2));
        int[] offsets = [4096, 4097, 20480];
        for (uint i = 0; i < 3; i++) Assert.Equal(offsets[i], (short)read_uint_be(data, line + 3 + (i * 6), 2));
        for (uint first = 1; first <= 2; first++)
        {
            Face partial = instance_colr_at(face, first, 1);
            Face composed = instance_colr_at(partial, 3 - first, 1);
            hb_subset_test_check(subset, composed, HB_TAG('C', 'O', 'L', 'R'));
        }
    }

    private static void check_affine_values(Face face)
    {
        byte[] data = ColrData(face, out uint length);
        Assert.True(length >= 34);
        uint list = read_uint_be(data, 14, 4);
        Assert.True(list + 4 + (28 * 6) <= length);
        Assert.Equal(28u, read_uint_be(data, list, 4));
        for (uint i = 0; i < 28; i++)
        {
            uint paint = list + read_uint_be(data, list + 6 + (i * 6), 4);
            Assert.True(paint + 7 <= length);
            Assert.Equal(12, data[paint]);
            uint affine = paint + read_uint_be(data, paint + 4, 3);
            Assert.True(affine + 24 <= length);
            int[] expected = [65536, 0, 0, 65536, 0, 0];
            int sign = i % 4 < 2 ? 1 : -1, delta = i % 2 != 0 ? -1 : 1;
            if (i < 24) expected[i / 4] = (sign * (((i / 4 < 4 ? 1 : 1000) * 65536) + 1)) + delta;
            else expected[4] = sign * ((1000 * 65536) + (i % 2 != 0 ? 2 : 1));
            for (uint j = 0; j < 6; j++) Assert.Equal(expected[j], (int)read_uint_be(data, affine + (j * 4), 4));
        }
    }

    [Fact]
    public void test_subset_colr_affine_values()
    {
        Face face = hb_test_open_font_file("fonts/colr-affine-values.ttf");
        for (uint first = 0; first <= 2; first++)
        {
            Face partial = first != 0 ? instance_colr_at(face, first, 1) : face;
            Face full = instance_colr_at(partial, first != 0 ? 3 - first : 3, 1);
            check_affine_values(full);
        }
    }

    [Fact]
    public void test_subset_colr_sentinel_map_without_variations()
    {
        string[] fonts = ["fonts/colr-null-store-sentinel-map.ttf", "fonts/colr-empty-store-sentinel-map.ttf"];
        foreach (string f in fonts)
        {
            Face face = hb_test_open_font_file(f);
            for (uint axes = 0; axes <= 3; axes++)
            {
                Face subset = instance_colr_at(face, axes, 1);
                byte[] data = ColrData(subset, out uint length);
                Assert.True(length >= 34);
                uint list = read_uint_be(data, 14, 4);
                Assert.True(list + 10 <= length);
                Assert.Equal(1u, read_uint_be(data, list, 4));
                uint paint = list + read_uint_be(data, list + 6, 4);
                Assert.True(paint + 16 <= length);
                Assert.Equal(axes == 3 ? 6 : 7, data[paint]);
                Assert.Equal(10u, read_uint_be(data, paint + 8, 2));
                Assert.Equal(100u, read_uint_be(data, paint + 10, 2));
                Assert.Equal(20u, read_uint_be(data, paint + 14, 2));
                uint line = paint + read_uint_be(data, paint + 1, 3);
                uint stride = axes == 3 ? 6u : 10u;
                Assert.True(line + 3 + (2 * stride) <= length);
                Assert.Equal(0, data[line]);
                Assert.Equal(2u, read_uint_be(data, line + 1, 2));
                for (uint stop = 0; stop < 2; stop++)
                {
                    uint at = line + 3 + (stop * stride);
                    Assert.Equal(stop * 16384, read_uint_be(data, at, 2));
                    Assert.Equal(stop, read_uint_be(data, at + 2, 2));
                    Assert.Equal(16384u, read_uint_be(data, at + 4, 2));
                }
            }
        }
    }

    private static Face build_colrv1_closure_test_face(bool use_var_paint, uint paint_var_idx_base, bool include_clip_box, uint clip_var_idx_base)
    {
        byte[] head_data = new byte[54];
        new byte[] { 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0x5F, 0x0F, 0x3C, 0xF5, 0, 0, 0x03, 0xE8 }.CopyTo(head_data, 0);
        byte[] hhea_data =
        [
            0, 1, 0, 0, 3, 0x20, 0xFF, 0x38, 0, 0, 3, 0xE8,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2,
        ];
        byte[] hmtx_data = [2, 0x58, 0, 0, 2, 0x58, 0, 0];
        byte[] maxp_data = new byte[32];
        new byte[] { 0, 1, 0, 0, 0, 2 }.CopyTo(maxp_data, 0);
        byte[] loca_data = [0, 0, 0, 9, 0, 9];
        byte[] glyf_data = [0, 1, 0, 0, 0, 0, 0, 100, 0, 100, 0, 1, 0, 0, 0x31, 0x33, 100, 0];
        byte[] fvar_data =
        [
            0, 1, 0, 0, 0, 16, 0, 2, 0, 1, 0, 20, 0, 0, 0, 8,
            (byte)'w', (byte)'g', (byte)'h', (byte)'t', 0, 100, 0, 0, 1, 0x90, 0, 0, 3, 0x84, 0, 0, 0, 0, 1, 0,
        ];
        byte[] cpal_data = [0, 0, 0, 1, 0, 1, 0, 1, 0, 0, 0, 14, 0, 0, 0x00, 0x00, 0xFF, 0xFF];

        byte[] colr = new byte[124];
        // COLR v1 header (34 bytes)
        colr[1] = 1;
        colr[17] = 34; // baseGlyphListOffset
        colr[25] = (byte)(include_clip_box ? 61 : 0); // clipListOffset
        colr[29] = 86; // varIdxMapOffset
        colr[33] = 92; // varStoreOffset
        // BaseGlyphList @ 34: 1 record for gid 1
        colr[37] = 1;
        colr[39] = 1;
        colr[43] = (byte)(use_var_paint ? 10 : 22); // paintOffset -> 44 or 56
        // PaintVarTranslate @ 44
        colr[44] = 15;
        colr[47] = 12; // src -> 56 (PaintSolid)
        colr[49] = 50; // dx
        colr[51] = 25; // dy
        colr[52] = (byte)(paint_var_idx_base >> 24);
        colr[53] = (byte)(paint_var_idx_base >> 16);
        colr[54] = (byte)(paint_var_idx_base >> 8);
        colr[55] = (byte)paint_var_idx_base;
        // PaintSolid @ 56: paletteIndex 0, alpha 1.0
        colr[56] = 2;
        colr[59] = 0x40;
        // ClipList @ 61 + ClipBoxFormat2 @ 73
        colr[61] = 1;
        colr[65] = 1; // numClips
        colr[67] = 1; // startGlyphID
        colr[69] = 1; // endGlyphID
        colr[72] = 12; // clipBoxOffset -> 73
        colr[73] = 2;
        colr[75] = 10; // xMin
        colr[77] = 20; // yMin
        colr[79] = 110; // xMax
        colr[81] = 120; // yMax
        colr[82] = (byte)(clip_var_idx_base >> 24);
        colr[83] = (byte)(clip_var_idx_base >> 16);
        colr[84] = (byte)(clip_var_idx_base >> 8);
        colr[85] = (byte)clip_var_idx_base;
        // DeltaSetIndexMap @ 86: format 0, entryFormat 0, mapCount 2, [0, 1]
        colr[89] = 2;
        colr[91] = 1;
        // ItemVariationStore @ 92: 1 region [0, 1, 1], 1 VarData with deltas {0, +100}
        colr[93] = 1;
        colr[97] = 12;
        colr[99] = 1;
        colr[103] = 22;
        colr[105] = 1;
        colr[107] = 1;
        colr[110] = 0x40;
        colr[112] = 0x40;
        colr[115] = 2;
        colr[119] = 1;
        colr[122] = 0;
        colr[123] = 100;

        Face face = hb_face_builder_create();
        HB_FACE_ADD_TABLE(face, "head", head_data);
        HB_FACE_ADD_TABLE(face, "hhea", hhea_data);
        HB_FACE_ADD_TABLE(face, "hmtx", hmtx_data);
        HB_FACE_ADD_TABLE(face, "maxp", maxp_data);
        HB_FACE_ADD_TABLE(face, "loca", loca_data);
        HB_FACE_ADD_TABLE(face, "glyf", glyf_data);
        HB_FACE_ADD_TABLE(face, "fvar", fvar_data);
        HB_FACE_ADD_TABLE(face, "CPAL", cpal_data);
        HB_FACE_ADD_TABLE(face, "COLR", colr);
        return face;
    }

    [Fact]
    public void test_subset_colr_clipbox_closure_overflow()
    {
        // Positive control (varIdxBase = 1) and overflow boundary (0xFFFFFFFC, where +3 hits NO_VARIATION) must both
        // preserve ClipBoxFormat2 variations across unpinned subsetting.
        uint[] bases = [1u, 0xFFFFFFFCu];
        foreach (uint b in bases)
        {
            Face face = build_colrv1_closure_test_face(false, 0, true, b);
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_set_add_range(hb_subset_input_glyph_set(input), 0, 1);
            Face? subset = hb_subset_or_fail(face, input);
            Assert.NotNull(subset);
            Assert.True(OtColor.HasPaint(subset));

            Font font = hb_font_create(subset);
            Variation[] var = [new(Tag.Create("wght"), 900f)];
            hb_font_set_variations(font, var, 1);
            hb_font_set_scale(font, 1000, 1000);
            GlyphExtents extents = default;
            Assert.True(hb_font_get_glyph_extents(font, 1, ref extents));
            Assert.Equal(110, extents.XBearing);
            Assert.Equal(100, extents.Width);
        }
    }

    [Fact]
    public void test_subset_colr_paint_varidx_closure_overflow()
    {
        // Positive control (varIdxBase = 1) and overflow boundary (0xFFFFFFFE on PaintVarTranslate, where
        // 0xFFFFFFFE + 2 - 1 == NO_VARIATION) must both retain variable PaintVarTranslate across unpinned subsetting.
        uint[] bases = [1u, 0xFFFFFFFEu];
        foreach (uint b in bases)
        {
            Face face = build_colrv1_closure_test_face(true, b, false, 0);
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_set_add_range(hb_subset_input_glyph_set(input), 0, 1);
            Face? subset = hb_subset_or_fail(face, input);
            Assert.NotNull(subset);
            Assert.True(OtColor.HasPaint(subset));
            Assert.True(OtColor.GlyphHasPaint(subset, 1));

            byte[] data = ColrData(subset, out uint length);
            Assert.True(length >= 34);
            uint list = read_uint_be(data, 14, 4);
            Assert.True(list + 10 <= length);
            uint paint = list + read_uint_be(data, list + 6, 4);
            Assert.True(paint + 12 <= length);
            Assert.Equal(15, data[paint]); // PaintVarTranslate retained
            Assert.Equal(50u, read_uint_be(data, paint + 4, 2));
            Assert.Equal(25u, read_uint_be(data, paint + 6, 2));
            Assert.NotEqual(0u, read_uint_be(data, 30, 4)); // varStoreOffset retained
        }
    }

    private static void check_colr_var_overflow(Face face, bool variable)
    {
        uint[] formats = [5, 7, 9, 13, 15, 19, 23, 27, 31];
        uint[] offsets = [4, 4, 4, 0, 4, 8, 6, 6, 8];
        uint[] counts = [6, 6, 2, 6, 2, 2, 2, 2, 2];
        int[] affine_values = [int.MaxValue, int.MinValue, int.MaxValue, int.MinValue, 98604, -98607];
        byte[] data = ColrData(face, out uint length);
        Assert.True(length >= 34);
        uint list = read_uint_be(data, 14, 4);
        uint num_paints = (uint)(formats.Length * affine_values.Length);
        Assert.True(list + 4 + ((num_paints + 18) * 6) <= length);
        Assert.Equal(num_paints + 18, read_uint_be(data, list, 4));
        for (uint i = 0; i < num_paints; i++)
        {
            uint kind = i % (uint)formats.Length, scenario = i / (uint)formats.Length;
            uint paint = list + read_uint_be(data, list + 6 + (i * 6), 4);
            Assert.True(paint + 7 <= length);
            Assert.Equal(formats[kind] - (variable ? 0u : 1u), data[paint]);
            uint values = paint + offsets[kind];
            int width = 2;
            if (formats[kind] == 13)
            {
                values = paint + read_uint_be(data, paint + 4, 3);
                width = 4;
            }
            Assert.True(values + (counts[kind] * width) <= length);
            for (uint j = 0; j < counts[kind]; j++)
            {
                uint raw = read_uint_be(data, values + (j * width), width);
                int actual = width == 4 ? (int)raw : (short)raw;
                int expected = width == 4 ? affine_values[scenario] : scenario % 2 != 0 ? -32768 : 32767;
                if (formats[kind] == 7 && j % 3 == 2)
                {
                    actual = (int)raw;
                    expected = 65535;
                }
                Assert.Equal(expected, actual);
            }
        }
        uint clips = read_uint_be(data, 22, 4);
        Assert.True(clips > 0);
        Assert.True(clips + 5 + (affine_values.Length * 7) <= length);
        Assert.Equal((uint)affine_values.Length, read_uint_be(data, clips + 1, 4));
        for (uint i = 0; i < affine_values.Length; i++)
        {
            uint record = clips + 5 + (i * 7);
            Assert.Equal((i * (uint)formats.Length) + 1, read_uint_be(data, record, 2));
            Assert.Equal((i * (uint)formats.Length) + 1, read_uint_be(data, record + 2, 2));
            uint box = clips + read_uint_be(data, record + 4, 3);
            Assert.True(box + 9 <= length);
            Assert.Equal(variable ? 2 : 1, data[box]);
            for (uint j = 0; j < 4; j++) Assert.Equal(i % 2 != 0 ? -32768 : 32767, (short)read_uint_be(data, box + 1 + (j * 2), 2));
        }
    }

    private static void check_colr_fixed_overflow(Face face, bool variable)
    {
        int[] scales = [int.MaxValue, int.MinValue, int.MaxValue, int.MinValue, 458752, -327692];
        byte[] data = ColrData(face, out uint length);
        Assert.True(length >= 34);
        uint list = read_uint_be(data, 14, 4);
        Assert.True(list + 4 + (72 * 6) <= length);
        for (uint i = 0; i < 18; i++)
        {
            uint paint = list + read_uint_be(data, list + 6 + ((54 + i) * 6), 4);
            int expected = i / 3 % 2 != 0 ? -32768 : 32767;
            int alpha = variable ? expected : expected > 0 ? 16384 : 0;
            Assert.True(paint + 5 <= length);
            if (i % 3 == 0)
            {
                Assert.Equal(variable ? 3 : 2, data[paint]);
                Assert.Equal(alpha, (short)read_uint_be(data, paint + 3, 2));
            }
            else if (i % 3 == 1)
            {
                Assert.True(paint + 12 <= length);
                Assert.Equal(variable ? 9 : 8, data[paint]);
                for (uint j = 0; j < 2; j++) Assert.Equal(expected, (short)read_uint_be(data, paint + 8 + (j * 2), 2));
                uint line = paint + read_uint_be(data, paint + 1, 3);
                uint stride = variable ? 10u : 6u;
                Assert.True(line + 3 + (2 * stride) <= length);
                Assert.Equal(2u, read_uint_be(data, line + 1, 2));
                for (uint j = 0; j < 2; j++)
                {
                    Assert.Equal(expected, (short)read_uint_be(data, line + 3 + (j * stride), 2));
                    Assert.Equal(alpha, (short)read_uint_be(data, line + 7 + (j * stride), 2));
                }
            }
            else if (variable)
            {
                Assert.True(paint + 8 <= length);
                Assert.Equal(17, data[paint]);
                for (uint j = 0; j < 2; j++) Assert.Equal(expected, (short)read_uint_be(data, paint + 4 + (j * 2), 2));
            }
            else
            {
                Assert.True(paint + 7 <= length);
                Assert.Equal(12, data[paint]);
                uint affine = paint + read_uint_be(data, paint + 4, 3);
                Assert.True(affine + 24 <= length);
                for (uint j = 0; j < 6; j++)
                    Assert.Equal(j == 0 || j == 3 ? scales[i / 3] : 0, (int)read_uint_be(data, affine + (j * 4), 4));
            }
        }
    }

    [Fact]
    public void test_subset_colr_var_overflow()
    {
        Face face = hb_test_open_font_file("fonts/colr-var-overflow.ttf");
        for (uint first = 0; first <= 2; first++)
        {
            Face source = face;
            for (uint step = 0; step < (first != 0 ? 2u : 1u); step++)
            {
                uint pins = first != 0 ? (step != 0 ? 3 - first : first) : 3;
                SubsetInput input = hb_subset_input_create_or_fail();
                hb_set_add_range(hb_subset_input_glyph_set(input), 0, hb_face_get_glyph_count(source) - 1);
                if ((pins & 1) != 0) Assert.True(hb_subset_input_pin_axis_location(input, source, HB_TAG('w', 'g', 'h', 't'), 1));
                if ((pins & 2) != 0) Assert.True(hb_subset_input_pin_axis_location(input, source, HB_TAG('w', 'd', 't', 'h'), 0));
                Face subset = hb_subset_test_create_subset(source, input);
                if (step == 0 && first == 1)
                {
                    check_colr_var_overflow(subset, true);
                    check_colr_fixed_overflow(subset, true);
                }
                source = subset;
            }
            check_colr_var_overflow(source, false);
            if (first != 1) check_colr_fixed_overflow(source, false);
        }
    }

    // A PaintColrLayers whose layer range lies past the end of the LayerList must not make the subsetter retain
    // (and allocate mappings for) layers that do not exist.
    [Fact]
    public void test_subset_colr_layers_out_of_range()
    {
        byte[] maxp_data = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02];
        byte[] colr_data =
        [
            // header: version 1, no COLRv0 records, BaseGlyphList @34, LayerList @50
            0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x22, 0x00, 0x00, 0x00, 0x32,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            // BaseGlyphList: glyph 1 -> PaintColrLayers (numLayers 2, firstLayerIndex 0)
            0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x0A,
            0x01, 0x02, 0x00, 0x00, 0x00, 0x00,
            // LayerList: PaintSolid, then PaintColrLayers (numLayers 255, firstLayerIndex 0xFFFFFF00)
            0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x00, 0x11,
            0x02, 0x00, 0x00, 0x40, 0x00,
            0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0x00,
        ];
        Face builder = hb_face_builder_create();
        HB_FACE_ADD_TABLE(builder, "COLR", colr_data);
        HB_FACE_ADD_TABLE(builder, "maxp", maxp_data);
        Face face = hb_face_create(hb_face_reference_blob(builder), 0);

        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add(hb_subset_input_glyph_set(input), 1);
        Face subset = hb_subset_test_create_subset(face, input);

        byte[] data = ColrData(subset, out uint length);
        Assert.True(length >= 34);
        uint list = read_uint_be(data, 18, 4);
        Assert.True(list + 12 <= length);
        // Only the two layers that exist are kept.
        Assert.Equal(2u, read_uint_be(data, list, 4));
        uint paint = list + read_uint_be(data, list + 8, 4);
        Assert.True(paint + 6 <= length);
        Assert.Equal(1, data[paint]);
        Assert.Equal(255, data[paint + 1]);
        // The out-of-range range was not retained, so it has no mapping.
        Assert.Equal(0xFFFFFFFFu, read_uint_be(data, paint + 2, 4));
    }

    [Fact]
    public void test_subset_colr_shared_layers()
    {
        Face face = hb_test_open_font_file("fonts/colr-shared-layers.ttf");
        // Every base glyph claims all 256 layers. Retaining 255 of them expands to 65280 layer records; one more does
        // not fit numLayers.
        for (uint count = 255; count <= 256; count++)
        {
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_set_add_range(hb_subset_input_unicode_set(input), 0xE000, 0xE000 + count - 1);
            Face subset = hb_subset_test_create_subset(face, input);
            byte[] data = ColrData(subset, out uint length);
            if (count == 256)
            {
                Assert.Equal(0u, length);
                continue;
            }
            Assert.Equal(14 + (count * 6) + (count * 256 * 4), length);
            Assert.Equal(count, read_uint_be(data, 2, 2));
            Assert.Equal(count * 256, read_uint_be(data, 12, 2));
            uint bases = read_uint_be(data, 4, 4), layers = read_uint_be(data, 8, 4);
            for (uint i = 0; i < count; i++)
            {
                Assert.Equal(i + 1, read_uint_be(data, bases + (i * 6), 2));
                Assert.Equal(i * 256, read_uint_be(data, bases + (i * 6) + 2, 2));
                Assert.Equal(256u, read_uint_be(data, bases + (i * 6) + 4, 2));
                for (uint j = 0; j < 256; j++)
                {
                    uint layer = layers + (((i * 256) + j) * 4);
                    Assert.Equal(count + 1 + j, read_uint_be(data, layer, 2));
                    Assert.Equal(j % 2, read_uint_be(data, layer + 2, 2));
                }
            }
        }
    }

    private static void check_colr_phantom_rows(Face face, bool variable)
    {
        byte[] data = ColrData(face, out uint length);
        Assert.True(length >= 34);
        uint list = read_uint_be(data, 14, 4);
        Assert.True(list + 10 <= length);
        Assert.Equal(1u, read_uint_be(data, list, 4));
        uint paint = list + read_uint_be(data, list + 6, 4);
        Assert.True(paint + 16 <= length);
        Assert.Equal(variable ? 5 : 4, data[paint]);
        uint line = paint + read_uint_be(data, paint + 1, 3);
        uint stride = variable ? 10u : 6u;
        Assert.True(line + 3 + (3 * stride) <= length);
        Assert.Equal(3u, read_uint_be(data, line + 1, 2));
        for (uint stop = 0; stop < 3; stop++)
        {
            uint at = line + 3 + (stop * stride);
            // Only the first stop names rows the store has; the others keep their runtime meaning of no variation.
            uint offset = stop * 8192, alpha = 16384;
            if (!variable && stop == 0)
            {
                offset = 1024;
                alpha = 14336;
            }
            Assert.Equal(offset, read_uint_be(data, at, 2));
            Assert.Equal(stop % 2, read_uint_be(data, at + 2, 2));
            Assert.Equal(alpha, read_uint_be(data, at + 4, 2));
            if (variable) Assert.Equal(stop != 0 ? 0xFFFFFFFFu : 0u, read_uint_be(data, at + 6, 4));
        }
        uint store = read_uint_be(data, 30, 4);
        if (!variable)
        {
            Assert.Equal(0u, store);
        }
        else
        {
            Assert.True(store + 12 <= length);
            Assert.Equal(1u, read_uint_be(data, store + 6, 2));
            uint var_data = store + read_uint_be(data, store + 8, 4);
            Assert.True(var_data + 6 <= length);
            // No rows are invented for the stops the source store doesn't cover.
            Assert.Equal(2u, read_uint_be(data, var_data, 2));
        }
    }

    [Fact]
    public void test_subset_colr_phantom_rows()
    {
        Face face = hb_test_open_font_file("fonts/colr-phantom-rows.ttf");
        for (uint mode = 0; mode < 3; mode++)
        {
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_set_add_range(hb_subset_input_glyph_set(input), 0, 1);
            if (mode == 1) Assert.True(hb_subset_input_set_axis_range(input, face, HB_TAG('w', 'g', 'h', 't'), 0, 0.5f, 0));
            if (mode == 2) Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('w', 'g', 'h', 't'), 1));
            Face subset = hb_subset_test_create_subset(face, input);
            check_colr_phantom_rows(subset, mode != 2);
        }
    }

    private static Face? subset_overlapping_palettes(uint num_palettes)
    {
        // Glyph 1 uses all 300 colors. Palette i starts at color record i.
        byte[] maxp_data = [0, 0, 0x50, 0, 0, 3];
        byte[] colr_data = new byte[14 + 6 + (300 * 4)];
        new byte[] { 0, 0, 0, 1, 0, 0, 0, 14, 0, 0, 0, 20, 300 >> 8, 300 & 0xFF, 0, 1, 0, 0, 300 >> 8, 300 & 0xFF }.CopyTo(colr_data, 0);
        byte[] cpal_data = new byte[12 + (300 * 2) + (600 * 4)];
        new byte[] { 0, 0, 300 >> 8, 300 & 0xFF, 0, 0, 600 >> 8, 600 & 0xFF, 0, 0, 612 >> 8, 612 & 0xFF }.CopyTo(cpal_data, 0);
        cpal_data[4] = (byte)(num_palettes >> 8);
        cpal_data[5] = (byte)num_palettes;
        for (int i = 0; i < 300; i++)
        {
            colr_data[20 + (i * 4) + 1] = 2;
            colr_data[20 + (i * 4) + 2] = cpal_data[12 + (i * 2)] = (byte)(i >> 8);
            colr_data[20 + (i * 4) + 3] = cpal_data[12 + (i * 2) + 1] = (byte)i;
        }
        for (int i = 0; i < 600; i++)
        {
            cpal_data[612 + (i * 4)] = (byte)(i >> 8);
            cpal_data[612 + (i * 4) + 1] = (byte)i;
        }

        Face face = hb_face_builder_create();
        HB_FACE_ADD_TABLE(face, "maxp", maxp_data);
        HB_FACE_ADD_TABLE(face, "COLR", colr_data);
        HB_FACE_ADD_TABLE(face, "CPAL", cpal_data);

        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add(hb_subset_input_glyph_set(input), 1);
        return hb_subset_or_fail(face, input);
    }

    [Fact]
    public void test_subset_cpal_overlapping_palettes()
    {
        // Each palette gets its own color records, of which there can be 65535.
        Face? subset = subset_overlapping_palettes(218);
        Assert.NotNull(subset);
        byte[] data = hb_face_reference_table(subset, HB_TAG('C', 'P', 'A', 'L')).Data.ToArray();
        Assert.Equal(12 + (218 * 2) + (218 * 300 * 4), data.Length);
        Assert.Equal(218u * 300, read_uint_be(data, 6, 2));
        Assert.Null(subset_overlapping_palettes(219));
    }
}
