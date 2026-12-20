// Port of test/api/test-subset-gvar.c: unit tests for gvar subsetting.
using HarfBuzz.Subset;
using Xunit;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream.Subset;

public sealed class SubsetGvarTests
{
    private static SubsetInput Input(params uint[] codepoints)
    {
        Set set = hb_set_create();
        foreach (uint c in codepoints) hb_set_add(set, c);
        return hb_subset_test_create_input(set);
    }

    [Fact]
    public void test_subset_gvar_noop()
    {
        Face face_abc = hb_test_open_font_file("fonts/SourceSansVariable-Roman.abc.ttf");
        Face face_abc_subset = hb_subset_test_create_subset(face_abc, Input('a', 'b', 'c'));
        hb_subset_test_check(face_abc, face_abc_subset, HB_TAG('g', 'v', 'a', 'r'));
    }

    [Fact]
    public void test_subset_gvar()
    {
        Face face_abc = hb_test_open_font_file("fonts/SourceSansVariable-Roman.abc.ttf");
        Face face_ac = hb_test_open_font_file("fonts/SourceSansVariable-Roman.ac.ttf");
        Face face_abc_subset = hb_subset_test_create_subset(face_abc, Input('a', 'c'));
        hb_subset_test_check(face_ac, face_abc_subset, HB_TAG('g', 'v', 'a', 'r'));
    }

    [Fact]
    public void test_subset_gvar_retaingids()
    {
        Face face_abc = hb_test_open_font_file("fonts/SourceSansVariable-Roman.abc.ttf");
        Face face_ac = hb_test_open_font_file("fonts/SourceSansVariable-Roman.ac.retaingids.ttf");
        SubsetInput input = Input('a', 'c');
        hb_subset_input_set_flags(input, SubsetFlags.RetainGids);
        Face face_abc_subset = hb_subset_test_create_subset(face_abc, input);
        hb_subset_test_check(face_ac, face_abc_subset, HB_TAG('g', 'v', 'a', 'r'));
    }

    private static void gvar_put_u16(byte[] p, int o, uint v)
    {
        p[o] = (byte)(v >> 8);
        p[o + 1] = (byte)v;
    }

    private static void gvar_put_u32(byte[] p, int o, uint v)
    {
        gvar_put_u16(p, o, v >> 16);
        gvar_put_u16(p, o + 2, v & 0xFFFFu);
    }

    private static uint[] TableTags(Face source)
    {
        uint count = 0;
        uint total = hb_face_get_table_tags(source, 0, ref count, []);
        uint[] tags = new uint[total];
        count = total;
        Assert.Equal(total, hb_face_get_table_tags(source, 0, ref count, tags));
        return tags;
    }

    /// <summary>
    /// Clones glyf-default-instance-bounds.ttf, which has three glyphs and a short-offset gvar table holding 14 bytes
    /// of variation data for each of glyphs 1 and 2, and rewrites the table's data array offset and its four glyph offsets.
    /// </summary>
    private static Face create_gvar_offsets_face(uint data_offset, ushort[] offsets)
    {
        Face source = hb_test_open_font_file("fonts/glyf-default-instance-bounds.ttf");
        Face face = hb_face_builder_create();
        foreach (uint tag in TableTags(source))
        {
            if (tag == HB_TAG('g', 'v', 'a', 'r')) continue;
            Assert.True(hb_face_builder_add_table(face, tag, hb_face_reference_table(source, tag)));
        }

        byte[] copy = hb_face_reference_table(source, HB_TAG('g', 'v', 'a', 'r')).Data.ToArray();
        Assert.True(copy.Length >= 28);
        // glyphCount is 3 and flags is 0, so the offsets are 16-bit and halved.
        Assert.Equal(3, (copy[12] << 8) | copy[13]);
        Assert.Equal(0, (copy[14] << 8) | copy[15]);
        gvar_put_u32(copy, 16, data_offset);
        for (int i = 0; i < 4; i++) gvar_put_u16(copy, 20 + (2 * i), offsets[i]);

        Blob? crafted = hb_blob_create_or_fail(copy, copy.Length, 0, null, null);
        Assert.NotNull(crafted);
        Assert.True(hb_face_builder_add_table(face, HB_TAG('g', 'v', 'a', 'r'), crafted));
        return face;
    }

    private static Face subset_gvar_offsets_face(Face face)
    {
        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add_range(hb_subset_input_glyph_set(input), 0, 2);
        hb_subset_input_set_flags(input, SubsetFlags.RetainGids | SubsetFlags.NotdefOutline);
        Face? subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        return subset;
    }

    private static uint gvar_table_length(Face face) => hb_blob_get_length(hb_face_reference_table(face, HB_TAG('g', 'v', 'a', 'r')));

    private static readonly ushort[] gvar_valid_offsets = [0, 0, 7, 14];

    // The same glyph data, addressed 64 bytes further on from a base offset of 2^32 - 32.
    private static readonly ushort[] gvar_shifted_offsets = [0, 32, 39, 46];

    [Fact]
    public void test_subset_gvar_valid_data_offsets_control()
    {
        Face original = hb_test_open_font_file("fonts/glyf-default-instance-bounds.ttf");
        Face valid_face = create_gvar_offsets_face(0x20, gvar_valid_offsets);
        Face original_subset = subset_gvar_offsets_face(original);
        Face valid_subset = subset_gvar_offsets_face(valid_face);
        // In-range offsets keep the glyph variation data, as in the unmodified font.
        Assert.NotEqual(0u, gvar_table_length(valid_subset));
        hb_subset_test_check(original_subset, valid_subset, HB_TAG('g', 'v', 'a', 'r'));
    }

    [Fact]
    public void test_subset_gvar_data_offset_overflow_rejected()
    {
        Face valid_face = create_gvar_offsets_face(0x20, gvar_valid_offsets);
        Face wrapped_face = create_gvar_offsets_face(0xFFFFFFE0u, gvar_shifted_offsets);
        // Identical offsets from a base that does not wrap: the data lies outside the table.
        Face outside_face = create_gvar_offsets_face(0x7FFFFFE0u, gvar_shifted_offsets);

        Face valid_subset = subset_gvar_offsets_face(valid_face);
        Face wrapped_subset = subset_gvar_offsets_face(wrapped_face);
        Face outside_subset = subset_gvar_offsets_face(outside_face);

        // Out-of-range offsets drop the glyph variation data.
        Assert.True(gvar_table_length(outside_subset) < gvar_table_length(valid_subset));
        // A base offset plus a glyph offset that wraps past 2^32 must be rejected like any other out-of-range offset.
        hb_subset_test_check(outside_subset, wrapped_subset, HB_TAG('g', 'v', 'a', 'r'));
    }

    private static Face create_GVAR_face(byte[] GVAR_data)
    {
        Face source = hb_test_open_font_file("fonts/SourceSansVariable-Roman.abc.ttf");
        Face face = hb_face_builder_create();
        foreach (uint tag in TableTags(source))
            Assert.True(hb_face_builder_add_table(face, tag, hb_face_reference_table(source, tag)));
        Blob? blob = hb_blob_create_or_fail(GVAR_data, GVAR_data.Length, 0, null, null);
        Assert.NotNull(blob);
        Assert.True(hb_face_builder_add_table(face, HB_TAG('G', 'V', 'A', 'R'), blob));
        return face;
    }

    [Fact]
    public void test_subset_GVAR_header()
    {
        byte[] GVAR_data =
        [
            0, 1, 0, 0,                   // version 1.0
            0, 2,                         // axisCount
            0, 0,                         // sharedTupleCount
            0, 0, 0, 31,                  // sharedTuplesOffset
            0, 0, 4,                      // glyphCount
            0, 0,                         // flags
            0, 0, 0, 31,                  // glyphVariationDataArrayOffset
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // glyphVariationDataOffsets
        ];
        Face face = create_GVAR_face(GVAR_data);
        Face subset = hb_subset_test_create_subset(face, Input('a', 'b', 'c'));
        Blob blob = hb_face_reference_table(subset, HB_TAG('G', 'V', 'A', 'R'));
        Assert.Equal(GVAR_data, blob.Data.ToArray());
    }

    [Fact]
    public void test_subset_GVAR_all_axes_pinned()
    {
        byte[] GVAR_data = [0, 0]; // "\0" with its terminating NUL
        Face face = create_GVAR_face(GVAR_data);
        SubsetInput input = hb_subset_input_create_or_fail();
        Assert.True(hb_subset_input_pin_all_axes_to_default(input, face));
        Face? subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        Assert.Equal(0u, hb_blob_get_length(hb_face_reference_table(subset, HB_TAG('G', 'V', 'A', 'R'))));
    }

    private static byte[] Head(int indexToLocFormat, int glyphDataFormat)
    {
        byte[] head = new byte[54];
        byte[] prefix = [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x5F, 0x0F, 0x3C, 0xF5, 0, 0, 0x03, 0xE8];
        prefix.CopyTo(head, 0);
        head[51] = (byte)indexToLocFormat;
        head[53] = (byte)glyphDataFormat;
        return head;
    }

    private static readonly byte[] Fvar =
    [
        0, 1, 0, 0, // version 1.0
        0, 16,      // axesArrayOffset
        0, 2,       // reserved
        0, 2,       // axisCount
        0, 20,      // axisSize
        0, 0,       // instanceCount
        0, 12,      // instanceSize
        (byte)'w', (byte)'g', (byte)'h', (byte)'t', 0, 100, 0, 0, 1, 144, 0, 0, 3, 132, 0, 0, 0, 0, 1, 0,
        (byte)'w', (byte)'d', (byte)'t', (byte)'h', 0, 50, 0, 0, 0, 100, 0, 0, 0, 200, 0, 0, 0, 0, 1, 1,
    ];

    [Fact]
    public void test_subset_gvar_shared_glyph_data()
    {
        // Every even glyph is the same bytes of glyf, which hold 65536 points: a simple glyph of repeated flags, or a
        // composite glyph. Partial instancing keeps the points of all the retained glyphs in the plan; the plan must
        // fail instead of holding ~300 MB for this 400 KB font.
        const int NUM_GLYPHS = 400, NUM_POINTS = 65536;
        byte[] head = Head(1, 0); // indexToLocFormat: long
        byte[] maxp = [0, 0, 0x50, 0, NUM_GLYPHS >> 8, NUM_GLYPHS & 0xFF];
        byte[] loca = new byte[4 * (NUM_GLYPHS + 1)];
        byte[] glyf = new byte[10 + (6 * NUM_POINTS)];

        for (int composite = 0; composite < 2; composite++)
        {
            int length;
            Array.Clear(glyf);
            if (composite != 0)
            {
                glyf[0] = glyf[1] = 0xFF; // numberOfContours = -1
                for (length = 10; length < glyf.Length; length += 6)
                {
                    glyf[length + 1] = 0x20; // flags: MORE_COMPONENTS
                    glyf[length + 3] = 1;    // glyphIndex
                }
                glyf[length - 5] = 0; // last component
            }
            else
            {
                glyf[1] = 1; // numberOfContours
                glyf[10] = glyf[11] = 0xFF; // endPtsOfContours[0]
                for (length = 14; length < 14 + (2 * NUM_POINTS / 256); length += 2)
                {
                    glyf[length] = 0x39; // ON_CURVE | REPEAT | X_SAME | Y_SAME
                    glyf[length + 1] = 0xFF; // repeat count
                }
            }
            // loca alternates 0, length: even glyphs share the data, odd are empty.
            for (int i = 1; i <= NUM_GLYPHS; i += 2)
            {
                loca[(4 * i) + 1] = (byte)(length >> 16);
                loca[(4 * i) + 2] = (byte)(length >> 8);
                loca[(4 * i) + 3] = (byte)length;
            }

            Face face = hb_face_builder_create();
            HB_FACE_ADD_TABLE(face, "head", head);
            HB_FACE_ADD_TABLE(face, "maxp", maxp);
            HB_FACE_ADD_TABLE(face, "fvar", Fvar);
            HB_FACE_ADD_TABLE(face, "loca", (byte[])loca.Clone());
            HB_FACE_ADD_TABLE(face, "glyf", (byte[])glyf.Clone());

            for (int all = 0; all < 2; all++)
            {
                SubsetInput input = hb_subset_input_create_or_fail();
                hb_set_add_range(hb_subset_input_glyph_set(input), 0, all != 0 ? NUM_GLYPHS - 1 : 4u);
                Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('w', 'g', 'h', 't'), 500));
                SubsetPlan? plan = hb_subset_plan_create_or_fail(face, input);
                if (all != 0) Assert.Null(plan);
                else Assert.NotNull(plan);
            }
        }
    }

    [Fact]
    public void test_subset_gvar_invalid_glyf_format()
    {
        // head.glyphDataFormat > 1 disables the glyf accelerator; partial instancing (only one of the two axes
        // pinned) must not crash on the missing glyf blob.
        byte[] head = Head(0, 2); // short loca, glyphDataFormat: invalid (> 1)
        byte[] maxp = [0, 0, 0x50, 0, 0, 2];
        byte[] loca = [0, 0, 0, 0, 0, 0]; // short loca, 2 empty glyphs
        byte[] glyf = [0];

        Face face = hb_face_builder_create();
        HB_FACE_ADD_TABLE(face, "head", head);
        HB_FACE_ADD_TABLE(face, "maxp", maxp);
        HB_FACE_ADD_TABLE(face, "fvar", Fvar);
        HB_FACE_ADD_TABLE(face, "loca", loca);
        HB_FACE_ADD_TABLE(face, "glyf", glyf);

        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add_range(hb_subset_input_glyph_set(input), 0, 1);
        Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('w', 'g', 'h', 't'), 500));
        // The point is that this does not crash.
        _ = hb_subset_plan_create_or_fail(face, input);
    }
}
