// Port of test/api/test-subset-math.c: MATH VariationIndex devices share GDEF's item variation store.
using HarfBuzz.Subset;
using Xunit;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream.Subset;

public sealed class SubsetMathTests
{
    private static readonly uint[] Tags = [HB_TAG('w', 'g', 'h', 't'), HB_TAG('w', 'd', 't', 'h')];

    private static Face subset_math(Face face, ReadOnlySpan<uint> tags, ReadOnlySpan<float> values, int count, bool only_a)
    {
        SubsetInput input = hb_subset_input_create_or_fail();
        Set glyphs = hb_subset_input_glyph_set(input);
        hb_set_add_range(glyphs, 0, only_a ? 1u : 2u);
        for (int i = 0; i < count; i++)
            Assert.True(hb_subset_input_pin_axis_location(input, face, tags[i], values[i]));
        Face? subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        return subset;
    }

    private static int expected_value(int @base, int dw, int dd, float weight, float width) =>
        @base + (int)MathF.Floor((weight * dw) + .5f) + (int)MathF.Floor((width * dd) + .5f);

    private static void check_math(Face face, float weight, float width, bool only_a)
    {
        Font font = hb_font_create(face);
        hb_font_set_scale(font, 1000, 1000);
        Variation[] variations = [new(new Tag(Tags[0]), weight), new(new Tag(Tags[1]), width)];
        hb_font_set_variations(font, variations, 2);
        void Check(int actual, int @base, int dw, int dd) => Assert.Equal(expected_value(@base, dw, dd, weight, width), actual);
        Check(hb_ot_math_get_constant(font, MathConstant.MathLeading), 100, 10, 20);
        Check(hb_ot_math_get_constant(font, MathConstant.AxisHeight), 200, -20, 30);
        Check(hb_ot_math_get_glyph_italics_correction(font, 1), 10, 30, -10);
        Check(hb_ot_math_get_glyph_top_accent_attachment(font, 1), 300, 50, 5);
        if (!only_a)
        {
            Check(hb_ot_math_get_glyph_italics_correction(font, 2), 20, 40, -20);
            Check(hb_ot_math_get_glyph_top_accent_attachment(font, 2), 400, 60, -5);
        }
        MathKernEntry[] entries = new MathKernEntry[2];
        uint count = 2;
        Assert.Equal(2u, hb_ot_math_get_glyph_kernings(font, 1, MathKern.TopRight, 0, ref count, entries));
        Assert.Equal(2u, count);
        Check(entries[0].MaxCorrectionHeight, 50, 70, 7);
        Check(entries[0].KernValue, 70, 80, 8);
        Check(entries[1].KernValue, 80, 90, 9);
        int italic = 0;
        Assert.Equal(1u, hb_ot_math_get_glyph_assembly(font, 1, Direction.BottomToTop, 0, null, null, ref italic));
        Check(italic, 40, 100, 10);
        Assert.Equal(500, hb_ot_math_get_constant(font, MathConstant.AccentBaseHeight));
        hb_font_set_ppem(font, 10, 10);
        Assert.Equal(700, hb_ot_math_get_constant(font, MathConstant.FlattenedAccentBaseHeight));
    }

    private static void check_full(Face face, float weight, float width, bool only_a)
    {
        check_math(face, weight, width, only_a);
        Assert.Equal(0u, hb_blob_get_length(hb_face_reference_table(face, HB_TAG('f', 'v', 'a', 'r'))));
        Assert.Equal(0u, hb_blob_get_length(hb_face_reference_table(face, HB_TAG('G', 'D', 'E', 'F'))));
    }

    [Fact]
    public void test_subset_math_variations()
    {
        Face face = hb_test_open_font_file("fonts/math-variations.ttf");
        float[] locations = [0f, .5f, 1f];
        for (int onlyA = 0; onlyA < 2; onlyA++)
        {
            bool only_a = onlyA != 0;
            Face subset = subset_math(face, null, null, 0, only_a);
            for (int i = 0; i < 3; i++)
            {
                Font font = hb_font_create(subset);
                Variation[] vars = [new(new Tag(Tags[0]), locations[i]), new(new Tag(Tags[1]), 0f)];
                hb_font_set_variations(font, vars, 2);
                Assert.Equal(100 + (int)(10 * locations[i]), hb_ot_math_get_constant(font, MathConstant.MathLeading));
                Face partial = subset_math(face, Tags, locations.AsSpan(i), 1, only_a);
                for (int j = 0; j < 3; j++)
                {
                    float[] values = [locations[i], locations[j]];
                    check_math(partial, values[0], values[1], only_a);
                    check_math(face, values[0], values[1], false);
                    Face full = subset_math(face, Tags, values, 2, only_a);
                    check_full(full, values[0], values[1], only_a);
                    Face composed = subset_math(partial, Tags.AsSpan(1), values.AsSpan(1), 1, only_a);
                    check_full(composed, values[0], values[1], only_a);
                    hb_subset_test_check(full, composed, HB_TAG('M', 'A', 'T', 'H'));
                    Face width_only = subset_math(face, Tags.AsSpan(1), values.AsSpan(1), 1, only_a);
                    composed = subset_math(width_only, Tags, values, 1, only_a);
                    check_full(composed, values[0], values[1], only_a);
                    hb_subset_test_check(full, composed, HB_TAG('M', 'A', 'T', 'H'));
                }
            }
        }
    }
}
