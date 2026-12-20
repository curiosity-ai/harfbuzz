// Port of test/api/test-subset.c (the HB_EXPERIMENTAL_API tests are not part of the public API and are not ported).
using HarfBuzz.Subset;
using Xunit;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream.Subset;

public sealed class SubsetTests
{
    private static string Fuzzing(string name) => Path.Combine(SubsetSuite.SubsetSuiteRunner.DataRoot, "..", "..", "fuzzing", "fonts", name);

    private static Face OpenFuzzing(string name) => Face.FromFile(Fuzzing(name));

    private static string Shape(string name) => Path.Combine(SubsetSuite.SubsetSuiteRunner.DataRoot, "..", "..", "shape", "data", "in-house", "fonts", name);

    /// <summary>Big-endian table writer (<c>_put16</c>).</summary>
    private sealed class W
    {
        public readonly List<byte> B = [];

        public W P(params uint[] vs)
        {
            foreach (uint v in vs)
            {
                B.Add((byte)(v >> 8));
                B.Add((byte)v);
            }
            return this;
        }

        public W T(string tag)
        {
            foreach (char c in tag) B.Add((byte)c);
            return this;
        }

        public byte[] ToArray() => [.. B];
    }

    private static Face FromBuilder(Face builder) => hb_face_create(hb_face_reference_blob(builder), 0);

    private static void AssertNoSubset(Face face)
    {
        SubsetInput input = hb_subset_input_create_or_fail();
        Set codepoints = hb_subset_input_unicode_set(input);
        hb_set_add(codepoints, 'a');
        hb_set_add(codepoints, 'b');
        hb_set_add(codepoints, 'c');
        Assert.Null(hb_subset_or_fail(face, input));
    }

    [Fact]
    public void test_subset_32_tables() => AssertNoSubset(OpenFuzzing("oom-6ef8c96d3710262511bcc730dce9c00e722cb653"));

    [Fact]
    public void test_subset_no_inf_loop() => AssertNoSubset(OpenFuzzing("clusterfuzz-testcase-minimized-hb-subset-fuzzer-5521982557782016"));

    [Fact]
    public void test_subset_crash() => AssertNoSubset(OpenFuzzing("crash-4b60576767ee4d9fe1cc10959d89baf73d4e8249"));

    // A GSUB with one reverse-chaining lookup whose backtrack_count backtrack offsets all point at one Coverage holding
    // the single range 0..range_last, in a face declaring 65535 glyphs.
    private static Face _create_shared_coverage_face(uint backtrack_count, uint range_last)
    {
        byte[] cmap_data = [0, 0, 0, 1, 0, 3, 0, 1, 0, 0, 0, 12, 0, 6, 0, 12, 0, 0, 0, (byte)'a', 0, 1, 0, 1];
        byte[] maxp_data = [0, 0, 0x50, 0, 0xFF, 0xFF];
        uint subtable_length = 12 + (2 * backtrack_count) + 6 + 10;
        uint gsub_length = 10 + 20 + 14 + 4 + 8 + subtable_length;
        W p = new();
        p.P(1, 0).P(10, 30, 44);
        // ScriptList: DFLT, default LangSys using feature 0.
        p.P(1).T("DFLT").P(8).P(4, 0).P(0, 0xFFFF, 1, 0);
        // FeatureList: calt, using lookup 0.
        p.P(1).T("calt").P(8).P(0, 1, 0);
        // LookupList: one type 8 lookup with one subtable.
        p.P(1, 4).P(8, 0, 1, 8);
        // ReverseChainSingleSubstFormat1 substituting glyph 1 by itself.
        p.P(1, 12 + (2 * backtrack_count)).P(backtrack_count);
        for (uint i = 0; i < backtrack_count; i++) p.P(12 + (2 * backtrack_count) + 6);
        p.P(0).P(1, 1).P(1, 1, 1).P(2, 1, 0, range_last, 0);
        byte[] gsub = p.ToArray();
        Assert.Equal(gsub_length, (uint)gsub.Length);

        Face builder = hb_face_builder_create();
        HB_FACE_ADD_TABLE(builder, "GSUB", gsub);
        HB_FACE_ADD_TABLE(builder, "cmap", cmap_data);
        HB_FACE_ADD_TABLE(builder, "maxp", maxp_data);
        return FromBuilder(builder);
    }

    [Fact]
    public void test_subset_shared_coverage_budget()
    {
        // Walking 65535 glyphs per offset must run out of the per-table work budget at 8192 offsets, but not at 256.
        (uint BacktrackCount, uint RangeLast, bool Expected)[] cases = [(8192, 1, true), (256, 65534, true), (8192, 65534, false)];
        foreach ((uint backtrack_count, uint range_last, bool expected) in cases)
        {
            Face face = _create_shared_coverage_face(backtrack_count, range_last);
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_set_add(hb_subset_input_unicode_set(input), 'a');
            Face? subset = hb_subset_or_fail(face, input);
            Assert.Equal(expected, subset is not null);
            if (subset is not null) Assert.True(hb_blob_get_length(hb_face_reference_table(subset, HB_TAG('G', 'S', 'U', 'B'))) > 0);
        }
    }

    private static Buffer ShapeText(Face face, string text, int[]? coords, int coordCount)
    {
        Font font = hb_font_create(face);
        if (coords is not null) hb_font_set_var_coords_normalized(font, coords, (uint)coordCount);
        Buffer buffer = hb_buffer_create();
        hb_buffer_add_utf8(buffer, text, -1, 0, -1);
        hb_buffer_guess_segment_properties(buffer);
        hb_shape(font, buffer, null, 0);
        return buffer;
    }

    private static void assert_lookup_variations_shape(Face face, int[]? coords, int coord_count, uint[] expected)
    {
        Buffer buffer = ShapeText(face, "ABCDEF", coords, coord_count);
        Span<GlyphInfo> info = buffer.GlyphInfos;
        Assert.Equal(6, info.Length);
        for (int i = 0; i < info.Length; i++) Assert.Equal(expected[i], info[i].Codepoint);
    }

    private static SubsetInput LigaInput(params string[] features)
    {
        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add_range(hb_subset_input_unicode_set(input), 'A', 'F');
        Set f = hb_subset_input_set(input, SubsetSets.LayoutFeatureTag);
        hb_set_clear(f);
        foreach (string t in features) hb_set_add(f, Tag.Create(t).Value);
        return input;
    }

    [Fact]
    public void test_subset_lookup_variations()
    {
        Face face = Face.FromFile(Shape("4e9f0bc6a8f25b5fd3547bbc17423ce8cedb915f.ttf"));
        uint[] expected_all = [2, 4, 6, 8, 9, 10];
        uint[] expected_test_08_dumy_08 = [2, 3, 6, 8, 9, 10];
        uint[] expected_test_03_dumy_0 = [2, 4, 5, 7, 8, 11];
        uint[] expected_test_03_dumy_08 = [2, 3, 6, 7, 8, 11];

        SubsetInput input = LigaInput("liga");
        Face? subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        int[] coords = [13107]; // 0.8
        assert_lookup_variations_shape(subset, coords, 1, expected_all);

        input = LigaInput("liga");
        Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('T', 'E', 'S', 'T'), 0.8f));
        Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('D', 'U', 'M', 'Y'), 0f));
        subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        assert_lookup_variations_shape(subset, null, 0, expected_all);

        input = LigaInput("liga");
        Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('T', 'E', 'S', 'T'), 0.8f));
        subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        coords[0] = 0;
        assert_lookup_variations_shape(subset, coords, 1, expected_all);
        coords[0] = 13107; // DUMY=0.8
        assert_lookup_variations_shape(subset, coords, 1, expected_test_08_dumy_08);

        input = LigaInput("liga", "rlig");
        Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('T', 'E', 'S', 'T'), 0.3f));
        subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        coords[0] = 0;
        assert_lookup_variations_shape(subset, coords, 1, expected_test_03_dumy_0);
        coords[0] = 13107; // DUMY=0.8
        assert_lookup_variations_shape(subset, coords, 1, expected_test_03_dumy_08);
    }

    // A GSUB whose liga feature substitutes glyph 2 for glyph 1, and whose FeatureVariations has two
    // LookupVariationRecords for that feature: one that keeps the feature's default lookups and one that drops them.
    private static Face _create_duplicate_lookup_variation_face(bool first_keeps_default)
    {
        byte[] cmap_data =
        [
            0, 0, 0, 1, 0, 3, 0, 10, 0, 0, 0, 12,
            0, 12, 0, 0, 0, 0, 0, 28, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, (byte)'a', 0, 0, 0, (byte)'a', 0, 0, 0, 1,
        ];
        byte[] fvar_data =
        [
            0, 1, 0, 0, 0, 16, 0, 2, 0, 1, 0, 20, 0, 0, 0, 8,
            (byte)'w', (byte)'g', (byte)'h', (byte)'t', 0, 0, 0, 0, 0, 0, 0, 0, 0x03, 0xE8, 0, 0, 0, 0, 1, 0,
        ];
        byte[] maxp_data = [0, 0, 0x50, 0, 0, 3];
        uint keep1 = first_keeps_default ? 1u : 0u, keep2 = first_keeps_default ? 0u : 1u;
        W p = new();
        p.P(1, 1).P(14, 34, 48).P(0, 72);
        // ScriptList: DFLT, default LangSys using feature 0.
        p.P(1).T("DFLT").P(8).P(4, 0).P(0, 0xFFFF, 1, 0);
        // FeatureList: liga, using lookup 0.
        p.P(1).T("liga").P(8).P(0, 1, 0);
        // LookupList: one SingleSubstFormat1, glyph 1 -> glyph 2.
        p.P(1, 4).P(1, 0, 1, 8).P(1, 6, 1).P(1, 1, 1);
        // FeatureVariations 1.1: no FeatureVariationRecord, two LookupVariationRecords for feature 0.
        p.P(1, 1, 0, 0).P(0, 2).P(0, 0, 24).P(0, 0, 34);
        // Two FeatureLookupsTables without conditional lookups.
        p.P(1, 0, keep1).P(0, 0);
        p.P(1, 0, keep2).P(0, 0);
        byte[] gsub = p.ToArray();
        Assert.Equal(14 + 20 + 14 + 24 + 24 + 20, gsub.Length);

        Face builder = hb_face_builder_create();
        HB_FACE_ADD_TABLE(builder, "GSUB", gsub);
        HB_FACE_ADD_TABLE(builder, "cmap", cmap_data);
        HB_FACE_ADD_TABLE(builder, "fvar", fvar_data);
        HB_FACE_ADD_TABLE(builder, "maxp", maxp_data);
        return FromBuilder(builder);
    }

    private static uint _shape_letter_a(Face face)
    {
        Buffer buffer = ShapeText(face, "a", null, 0);
        Assert.Equal(1, buffer.GlyphInfos.Length);
        return buffer.GlyphInfos[0].Codepoint;
    }

    [Fact]
    public void test_subset_lookup_variations_first_record()
    {
        // The first record of a feature decides its lookups in a full instance, as it does in shaping.
        for (int k = 0; k < 2; k++)
        {
            bool first_keeps_default = k != 0;
            Face face = _create_duplicate_lookup_variation_face(first_keeps_default);
            Assert.Equal(first_keeps_default ? 2u : 1u, _shape_letter_a(face));
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_set_add(hb_subset_input_unicode_set(input), 'a');
            Assert.True(hb_subset_input_pin_all_axes_to_default(input, face));
            Face? subset = hb_subset_or_fail(face, input);
            Assert.NotNull(subset);
            // .notdef and glyph 1, and glyph 2 when the lookup is kept.
            Assert.Equal(first_keeps_default ? 3u : 2u, hb_face_get_glyph_count(subset));
            Assert.Equal(first_keeps_default ? 2u : 1u, _shape_letter_a(subset));
        }
    }

    private static void assert_condition_instance_matches(Face face, Face subset, int[] coords, int[]? subset_coords, int subset_coord_count)
    {
        Buffer a = ShapeText(face, "ABCDEF", coords, 2);
        Buffer b = ShapeText(subset, "ABCDEF", subset_coords ?? [], subset_coord_count);
        Span<GlyphInfo> info = a.GlyphInfos, subset_info = b.GlyphInfos;
        Span<GlyphPosition> pos = a.GlyphPositions, subset_pos = b.GlyphPositions;
        Assert.Equal(6, info.Length);
        Assert.Equal(info.Length, subset_info.Length);
        for (int i = 0; i < info.Length; i++)
        {
            Assert.Equal(info[i].Codepoint, subset_info[i].Codepoint);
            Assert.Equal(pos[i].XAdvance, subset_pos[i].XAdvance);
            // Numeric positioning deltas can round by one unit during instancing.
            Assert.True(Math.Abs(subset_pos[i].XOffset - pos[i].XOffset) <= 1);
        }
    }

    [Fact]
    public void test_subset_feature_variation_universal()
    {
        string[] filenames = ["fonts/feature-variation-universal.ttf", "fonts/feature-variation-universal-prefix.ttf"];
        int[] widths = [-16384, 0, 9830, 13107, 16384];
        foreach (string f in filenames)
        {
            Face face = hb_test_open_font_file(f);
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_subset_input_set_flags(input, SubsetFlags.RetainGids);
            hb_set_add_range(hb_subset_input_unicode_set(input), 'A', 'F');
            Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('T', 'E', 'S', 'T'), 0.3f));
            Face? subset = hb_subset_or_fail(face, input);
            Assert.NotNull(subset);
            foreach (int w in widths) assert_condition_instance_matches(face, subset, [4915, w], [w], 1);
        }
    }

    [Fact]
    public void test_subset_lookup_variation_fractional_value()
    {
        Face face = Face.FromFile(Shape("4e9f0bc6a8f25b5fd3547bbc17423ce8cedb915f.ttf"));
        float[] locations = [0.5f, 0.6f, 0.7f];
        int[] normalized = [8192, 9830, 11469];
        int[] test_coords = [4915, 13107];
        for (int i = 0; i < locations.Length; i++)
        {
            SubsetInput input = hb_subset_input_create_or_fail();
            hb_subset_input_set_flags(input, SubsetFlags.RetainGids);
            hb_set_add_range(hb_subset_input_unicode_set(input), 'A', 'F');
            Assert.True(hb_subset_input_pin_axis_location(input, face, HB_TAG('D', 'U', 'M', 'Y'), locations[i]));
            Face? subset = hb_subset_or_fail(face, input);
            Assert.NotNull(subset);
            foreach (int t in test_coords) assert_condition_instance_matches(face, subset, [t, normalized[i]], [t], 1);
        }
    }

    public static TheoryData<string> PrecisionFonts() =>
    [
        "fonts/feature-variation-precision-GSUB-legacy.ttf",
        "fonts/feature-variation-precision-GSUB-lookup.ttf",
        "fonts/feature-variation-precision-GPOS-legacy.ttf",
        "fonts/feature-variation-precision-GPOS-lookup.ttf",
        "fonts/feature-variation-precision-GSUB-legacy-large.ttf",
        "fonts/feature-variation-precision-GSUB-lookup-large.ttf",
        "fonts/feature-variation-precision-GPOS-legacy-large.ttf",
        "fonts/feature-variation-precision-GPOS-lookup-large.ttf",
        "fonts/feature-variation-precision-GSUB-legacy-third.ttf",
        "fonts/feature-variation-precision-GSUB-lookup-third.ttf",
        "fonts/feature-variation-precision-GPOS-legacy-third.ttf",
        "fonts/feature-variation-precision-GPOS-lookup-third.ttf",
        "fonts/feature-variation-precision-GSUB-legacy-large-third.ttf",
        "fonts/feature-variation-precision-GSUB-lookup-large-third.ttf",
        "fonts/feature-variation-precision-GPOS-legacy-large-third.ttf",
        "fonts/feature-variation-precision-GPOS-lookup-large-third.ttf",
        "fonts/feature-variation-precision-GSUB-legacy-avar2.ttf",
        "fonts/feature-variation-precision-GSUB-lookup-avar2.ttf",
        "fonts/feature-variation-precision-GPOS-legacy-avar2.ttf",
        "fonts/feature-variation-precision-GPOS-lookup-avar2.ttf",
    ];

    [Theory]
    [MemberData(nameof(PrecisionFonts))]
    public void test_subset_condition_value_precision(string filename)
    {
        uint[] tags = [HB_TAG('T', 'E', 'S', 'T'), HB_TAG('D', 'U', 'M', 'Y')];
        int[] locations = [-8192, 0, 1, 2048, 4096, 5461, 5462, 8192, 12288, 16383, 16384];
        Face face = hb_test_open_font_file(filename);
        if (filename.Contains("large-third", StringComparison.Ordinal))
        {
            Buffer buffer = ShapeText(face, "AB", [1, 16384], 2);
            Assert.Equal(2, buffer.GlyphInfos.Length);
            // 32767 + 1/12288 - 32767 is positive, even though float addition loses the fractional residual.
            if (filename.Contains("-GSUB-", StringComparison.Ordinal)) Assert.Equal(4u, buffer.GlyphInfos[1].Codepoint);
            else Assert.Equal(620, buffer.GlyphPositions[1].XAdvance);
        }
        for (int pinned = 0; pinned < 2; pinned++)
        {
            for (int i = 0; i < locations.Length; i++)
            {
                SubsetInput input = hb_subset_input_create_or_fail();
                hb_subset_input_set_flags(input, SubsetFlags.RetainGids);
                hb_set_add_range(hb_subset_input_unicode_set(input), 'A', 'F');
                Assert.True(hb_subset_input_pin_axis_location(input, face, tags[pinned], locations[i] / 16384f));
                Face? subset = hb_subset_or_fail(face, input);
                Assert.NotNull(subset);
                for (int j = 0; j < locations.Length; j++)
                {
                    int[] coords = [0, 0];
                    coords[pinned] = locations[i];
                    coords[1 - pinned] = locations[j];
                    assert_condition_instance_matches(face, subset, coords, [locations[j]], 1);
                    // A private bias region must survive instancing the font again.
                    SubsetInput static_input = hb_subset_input_create_or_fail();
                    hb_subset_input_set_flags(static_input, SubsetFlags.RetainGids);
                    hb_set_add_range(hb_subset_input_unicode_set(static_input), 'A', 'F');
                    Assert.True(hb_subset_input_pin_axis_location(static_input, subset, tags[1 - pinned], locations[j] / 16384f));
                    Face? static_subset = hb_subset_or_fail(subset, static_input);
                    Assert.NotNull(static_subset);
                    assert_condition_instance_matches(face, static_subset, coords, null, 0);
                }
            }
        }
    }

    [Fact]
    public void test_subset_feature_variation_conditions()
    {
        Face face = hb_test_open_font_file("fonts/feature-variation-conditions.ttf");
        float[] locations = [-0.8f, -0.6f, 0f, 0.3f, 0.6f, 0.8f];
        int[] normalized = [-13107, -9830, 0, 4915, 9830, 13107];
        uint[] tags = [HB_TAG('T', 'E', 'S', 'T'), HB_TAG('D', 'U', 'M', 'Y')];
        int[][] original_coords = [[0, 0], [4915, 0], [4915, 13107], [13107, -13107], [4915, -9830]];
        uint[][] expected = [[2, 3, 5, 7, 9, 11], [2, 4, 5, 7, 9, 11], [2, 3, 6, 7, 9, 11], [2, 3, 5, 7, 9, 12], [2, 3, 5, 8, 9, 11]];
        for (int i = 0; i < original_coords.Length; i++) assert_lookup_variations_shape(face, original_coords[i], 2, expected[i]);

        for (int pinned = 0; pinned < 3; pinned++)
        {
            for (int i = 0; i < locations.Length; i++)
            {
                for (int j = 0; j < (pinned == 2 ? locations.Length : 1); j++)
                {
                    SubsetInput input = hb_subset_input_create_or_fail();
                    hb_subset_input_set_flags(input, SubsetFlags.RetainGids);
                    hb_set_add_range(hb_subset_input_unicode_set(input), 'A', 'F');
                    if (pinned == 2)
                    {
                        Assert.True(hb_subset_input_pin_axis_location(input, face, tags[0], locations[i]));
                        Assert.True(hb_subset_input_pin_axis_location(input, face, tags[1], locations[j]));
                    }
                    else
                    {
                        Assert.True(hb_subset_input_pin_axis_location(input, face, tags[pinned], locations[i]));
                    }
                    Face? subset = hb_subset_or_fail(face, input);
                    Assert.NotNull(subset);
                    if (pinned == 2)
                    {
                        assert_condition_instance_matches(face, subset, [normalized[i], normalized[j]], null, 0);
                    }
                    else
                    {
                        for (int k = 0; k < locations.Length; k++)
                        {
                            int[] coords = [0, 0];
                            coords[pinned] = normalized[i];
                            coords[1 - pinned] = normalized[k];
                            assert_condition_instance_matches(face, subset, coords, [normalized[k]], 1);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void test_subset_set_flags()
    {
        SubsetInput input = hb_subset_input_create_or_fail();
        Assert.Equal(SubsetFlags.Default, hb_subset_input_get_flags(input));
        hb_subset_input_set_flags(input, SubsetFlags.NameLegacy | SubsetFlags.NotdefOutline | SubsetFlags.GlyphNames);
        Assert.Equal(SubsetFlags.NameLegacy | SubsetFlags.NotdefOutline | SubsetFlags.GlyphNames, hb_subset_input_get_flags(input));
        hb_subset_input_set_flags(input, SubsetFlags.NameLegacy | SubsetFlags.NotdefOutline | SubsetFlags.NoPruneUnicodeRanges);
        Assert.Equal(SubsetFlags.NameLegacy | SubsetFlags.NotdefOutline | SubsetFlags.NoPruneUnicodeRanges, hb_subset_input_get_flags(input));
    }

    [Fact]
    public void test_subset_sets()
    {
        SubsetInput input = hb_subset_input_create_or_fail();
        Set set = hb_set_create();
        hb_set_add(hb_subset_input_set(input, SubsetSets.GlyphIndex), 83);
        hb_set_add(hb_subset_input_set(input, SubsetSets.Unicode), 85);
        hb_set_clear(hb_subset_input_set(input, SubsetSets.LayoutFeatureTag));
        hb_set_add(hb_subset_input_set(input, SubsetSets.LayoutFeatureTag), 87);

        hb_set_add(set, 83);
        Assert.True(hb_set_is_equal(hb_subset_input_glyph_set(input), set));
        hb_set_clear(set);
        hb_set_add(set, 85);
        Assert.True(hb_set_is_equal(hb_subset_input_unicode_set(input), set));
        hb_set_clear(set);
        hb_set_add(set, 87);
        Assert.True(hb_set_is_equal(hb_subset_input_set(input, SubsetSets.LayoutFeatureTag), set));
    }

    [Fact]
    public void test_subset_plan()
    {
        Face face_abc = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        Face face_ac = hb_test_open_font_file("fonts/Roboto-Regular.ac.ttf");
        Set codepoints = hb_set_create();
        hb_set_add(codepoints, 97);
        hb_set_add(codepoints, 99);
        SubsetInput input = hb_subset_test_create_input(codepoints);

        SubsetPlan? plan = hb_subset_plan_create_or_fail(face_abc, input);
        Assert.NotNull(plan);
        Map mapping = hb_subset_plan_old_to_new_glyph_mapping(plan);
        Assert.Equal(1u, hb_map_get(mapping, 1));
        Assert.Equal(2u, hb_map_get(mapping, 3));
        mapping = hb_subset_plan_new_to_old_glyph_mapping(plan);
        Assert.Equal(1u, hb_map_get(mapping, 1));
        Assert.Equal(3u, hb_map_get(mapping, 2));
        mapping = hb_subset_plan_unicode_to_old_glyph_mapping(plan);
        Assert.Equal(3u, hb_map_get(mapping, 0x63));

        Face? face_abc_subset = hb_subset_plan_execute_or_fail(plan);
        Assert.NotNull(face_abc_subset);
        hb_subset_test_check(face_ac, face_abc_subset, HB_TAG('l', 'o', 'c', 'a'));
        hb_subset_test_check(face_ac, face_abc_subset, HB_TAG('g', 'l', 'y', 'f'));
    }

    [Fact]
    public void test_subset_gsub_math_closure()
    {
        Face face = hb_test_open_font_file("fonts/gsub-math-closure.ttf");
        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add(hb_subset_input_unicode_set(input), 'a');
        Face? subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);

        Font font = hb_font_create(subset);
        Buffer buffer = hb_buffer_create();
        hb_buffer_add_utf8(buffer, "a", -1, 0, -1);
        hb_buffer_guess_segment_properties(buffer);
        Assert.True(hb_shape_full(font, buffer, null, 0, ["ot", null]));
        Assert.Equal(1, buffer.GlyphInfos.Length);
        uint glyph = buffer.GlyphInfos[0].Codepoint;
        Assert.Equal(75, hb_ot_math_get_glyph_italics_correction(font, glyph));
        Assert.Equal(125, hb_ot_math_get_glyph_top_accent_attachment(font, glyph));

        MathGlyphVariant[] variant = new MathGlyphVariant[1];
        Assert.Equal(1u, (uint)OtMath.GetGlyphVariants(font, glyph, Direction.TopToBottom, 0, variant, out int total));
        _ = total;
        Assert.Equal(1200, variant[0].Advance);
        Assert.True(variant[0].Glyph < hb_face_get_glyph_count(subset));
        // Includes the GSUB output of the original glyph's MATH variant too.
        Assert.Equal(6u, hb_face_get_glyph_count(subset));
    }

    [Fact]
    public void test_subset_closure_stages()
    {
        // A shared SingleSubst lookup runs in 15 shaping stages. Its final output, g15 (glyph 16), must survive.
        Face face = hb_test_open_font_file("fonts/gsub-closure-stages.ttf");
        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add(hb_subset_input_unicode_set(input), 0x0915);
        Set features = hb_subset_input_set(input, SubsetSets.LayoutFeatureTag);
        hb_set_clear(features);
        hb_set_invert(features);

        SubsetPlan? plan = hb_subset_plan_create_or_fail(face, input);
        Assert.NotNull(plan);
        Assert.True(hb_map_has(hb_subset_plan_old_to_new_glyph_mapping(plan), 16));
        Face? subset = hb_subset_plan_execute_or_fail(plan);
        Assert.NotNull(subset);
        Assert.Equal(17u, hb_face_get_glyph_count(subset));
    }

    [Theory]
    [InlineData(false, true, 3u, 2u, true)]   // morx is retained; glyph ids must not be renumbered.
    [InlineData(true, true, 2u, 1u, false)]   // morx is dropped; glyph ids are renumbered as usual.
    [InlineData(false, false, 2u, 1u, false)] // morx is kept but not passed through, so it is dropped.
    public void test_subset_unsupported_layout_table_retains_gids(bool drop_morx, bool passthrough, uint expected_num_glyphs, uint expected_gid_a, bool expected_morx)
    {
        Face face = hb_test_open_font_file("fonts/aat-morx.ttf");
        uint morx = HB_TAG('m', 'o', 'r', 'x');
        Set codepoints = hb_set_create();
        hb_set_add(codepoints, 'A');
        SubsetInput input = hb_subset_test_create_input(codepoints);
        if (!drop_morx) hb_set_del(hb_subset_input_set(input, SubsetSets.DropTableTag), morx);
        if (passthrough) hb_subset_input_set_flags(input, SubsetFlags.PassthroughUnrecognized);

        SubsetPlan? plan = hb_subset_plan_create_or_fail(face, input);
        Assert.NotNull(plan);
        Assert.Equal(expected_gid_a, hb_map_get(hb_subset_plan_old_to_new_glyph_mapping(plan), 2));
        Face? subset = hb_subset_plan_execute_or_fail(plan);
        Assert.NotNull(subset);
        Assert.Equal(expected_num_glyphs, hb_face_get_glyph_count(subset));
        Assert.Equal(expected_morx, hb_blob_get_length(hb_face_reference_table(subset, morx)) != 0);
    }

    [Fact]
    public void test_subset_graphite_table_retains_gids()
    {
        Face face = hb_test_open_font_file("fonts/graphite2-expansion.ttf");
        uint[] graphite_tables = [HB_TAG('G', 'l', 'a', 't'), HB_TAG('G', 'l', 'o', 'c'), HB_TAG('S', 'i', 'l', 'f')];
        for (int retain = 0; retain < 2; retain++)
        {
            Set glyphs = hb_set_create();
            hb_set_add(glyphs, 2);
            SubsetInput input = hb_subset_test_create_input_from_glyphs(glyphs);
            if (retain != 0)
            {
                Set drop_tables = hb_subset_input_set(input, SubsetSets.DropTableTag);
                foreach (uint t in graphite_tables) hb_set_del(drop_tables, t);
                hb_subset_input_set_flags(input, SubsetFlags.PassthroughUnrecognized);
            }
            SubsetPlan? plan = hb_subset_plan_create_or_fail(face, input);
            Assert.NotNull(plan);
            Assert.Equal(retain != 0 ? 2u : 1u, hb_map_get(hb_subset_plan_old_to_new_glyph_mapping(plan), 2));
            Face? subset = hb_subset_plan_execute_or_fail(plan);
            Assert.NotNull(subset);
            Assert.Equal(retain != 0 ? 3u : 2u, hb_face_get_glyph_count(subset));
            Assert.Equal(retain != 0, hb_blob_get_length(hb_face_reference_table(subset, HB_TAG('S', 'i', 'l', 'f'))) != 0);
        }
    }

    private static readonly byte[] synthetic_table_data = [0, 1, 0, 0];

    private static Face _face_with_synthetic_table(Face source, uint tag)
    {
        Face face = hb_face_builder_create();
        uint[] tags = new uint[32];
        uint offset = 0;
        while (true)
        {
            uint count = (uint)tags.Length;
            hb_face_get_table_tags(source, offset, ref count, tags);
            if (count == 0) break;
            for (uint i = 0; i < count; i++) hb_face_builder_add_table(face, tags[i], hb_face_reference_table(source, tags[i]));
            offset += count;
        }
        Blob? blob = hb_blob_create_or_fail(synthetic_table_data, synthetic_table_data.Length, 0, null, null);
        Assert.NotNull(blob);
        hb_face_builder_add_table(face, tag, blob);
        return face;
    }

    [Fact]
    public void test_subset_unsubsettable_glyph_tables()
    {
        // These tables must be passed through byte-for-byte.
        string[] tags =
        [
            "EBDT", "EBLC", "JSTF", "LTSH", "SVG ", "Zapf", "bdat", "bloc", "gcid", "hvgl", "hvpm", "ankr", "bsln",
            "just", "kern", "kerx", "lcar", "mort", "morx", "opbd", "prop", "Glat", "Gloc", "Silf",
        ];
        Face source = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        foreach (string t in tags)
        {
            uint tag = Tag.Create(t).Value;
            Face face = _face_with_synthetic_table(source, tag);
            Set glyphs = hb_set_create();
            hb_set_add(glyphs, 3);
            SubsetInput input = hb_subset_test_create_input_from_glyphs(glyphs);
            hb_set_del(hb_subset_input_set(input, SubsetSets.DropTableTag), tag);
            hb_subset_input_set_flags(input, SubsetFlags.PassthroughUnrecognized);

            SubsetPlan? plan = hb_subset_plan_create_or_fail(face, input);
            Assert.NotNull(plan);
            Assert.Equal(3u, hb_map_get(hb_subset_plan_old_to_new_glyph_mapping(plan), 3));
            Face? subset = hb_subset_plan_execute_or_fail(plan);
            Assert.NotNull(subset);
            Assert.Equal(4u, hb_face_get_glyph_count(subset));
            Assert.Equal(synthetic_table_data, hb_face_reference_table(subset, tag).Data.ToArray());
        }
    }

    [Fact]
    public void test_subset_non_glyph_layout_table_does_not_retain_gids()
    {
        // aat-trak.ttf has both morx and trak. morx is dropped by default, leaving only trak, which does not refer
        // to glyphs, so ids are renumbered.
        Face face = hb_test_open_font_file("fonts/aat-trak.ttf");
        uint trak = HB_TAG('t', 'r', 'a', 'k');
        Set codepoints = hb_set_create();
        hb_set_add(codepoints, 'C');
        SubsetInput input = hb_subset_test_create_input(codepoints);
        hb_subset_input_set_flags(input, SubsetFlags.PassthroughUnrecognized);
        SubsetPlan? plan = hb_subset_plan_create_or_fail(face, input);
        Assert.NotNull(plan);
        Assert.Equal(1u, hb_map_get(hb_subset_plan_old_to_new_glyph_mapping(plan), 4));
        Face? subset = hb_subset_plan_execute_or_fail(plan);
        Assert.NotNull(subset);
        Assert.Equal(2u, hb_face_get_glyph_count(subset));
        Assert.True(hb_blob_get_length(hb_face_reference_table(subset, trak)) > 0);
    }

    [Theory]
    [InlineData(2u, 1u, 3u, 4u)]
    [InlineData(0u, 0u, 3u, 4u)]
    [InlineData(0u, 17u, 3u, 4u)] // .notdef always stays at 0.
    [InlineData(1u, 300u, 3u, 303u)]
    [InlineData(2u, 0u, 3u, 0u)]
    [InlineData(1u, 0xFFFFFFu, 1u, 0u)] // The count, including .notdef, exceeds 24 bits.
    [InlineData(2u, 0xFFFFFEu, 3u, 0u)] // No room for the unmapped glyphs.
    [InlineData(2u, 0x7FFFFFFFu, 3u, 0u)]
    [InlineData(2u, 0xFFFFFFFEu, 3u, 0u)]
    public void test_subset_custom_glyph_mapping(uint old_gid, uint new_gid, uint last_gid, uint expected_count)
    {
        Face source = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        Set glyphs = hb_set_create();
        hb_set_add_range(glyphs, 0, last_gid);
        SubsetInput input = hb_subset_test_create_input_from_glyphs(glyphs);
        hb_map_set(hb_subset_input_old_to_new_glyph_mapping(input), old_gid, new_gid);
        Face? subset = hb_subset_or_fail(source, input);
        if (expected_count != 0)
        {
            Assert.NotNull(subset);
            Assert.Equal(expected_count, hb_face_get_glyph_count(subset));
        }
        else
        {
            Assert.Null(subset);
        }
    }

    private static Face _face_copy_tables(Face source)
    {
        Face face = hb_face_builder_create();
        uint[] tags = new uint[32];
        uint offset = 0;
        while (true)
        {
            uint count = (uint)tags.Length;
            hb_face_get_table_tags(source, offset, ref count, tags);
            if (count == 0) break;
            for (uint i = 0; i < count; i++) hb_face_builder_add_table(face, tags[i], hb_face_reference_table(source, tags[i]));
            offset += count;
        }
        return face;
    }

    private static Face _face_with_table(Face source, uint tag, byte[] data)
    {
        Face face = _face_copy_tables(source);
        hb_face_builder_add_table(face, tag, hb_blob_create_or_fail(data, data.Length, 0, null, null)!);
        return face;
    }

    private static Face _face_with_name_table_and_wws(Face source, byte[] name_data, bool wws)
    {
        Face face = _face_copy_tables(source);
        hb_face_builder_add_table(face, HB_TAG('n', 'a', 'm', 'e'), hb_blob_create_or_fail(name_data, name_data.Length, 0, null, null)!);
        byte[] data = hb_face_reference_table(source, HB_TAG('O', 'S', '/', '2')).Data.ToArray();
        Assert.True(data.Length >= 64);
        // fsSelection is at offset 62 in OS/2 version 0 and later.
        int fs_selection = (data[62] << 8) | data[63];
        if (wws) fs_selection |= 1 << 8;
        else fs_selection &= ~(1 << 8);
        data[62] = (byte)(fs_selection >> 8);
        data[63] = (byte)fs_selection;
        hb_face_builder_add_table(face, HB_TAG('O', 'S', '/', '2'), hb_blob_create_or_fail(data, data.Length, 0, null, null)!);
        return face;
    }

    private static Blob _blob_with_checksum(uint checksum, int length)
    {
        byte[] data = new byte[length != 0 ? length : 1];
        if (length >= 4)
        {
            data[0] = (byte)(checksum >> 24);
            data[1] = (byte)(checksum >> 16);
            data[2] = (byte)(checksum >> 8);
            data[3] = (byte)checksum;
        }
        return hb_blob_create_or_fail(data, length, 0, null, null)!;
    }

    private static readonly uint[] hint_tags = [HB_TAG('c', 'v', 't', ' '), HB_TAG('f', 'p', 'g', 'm'), HB_TAG('p', 'r', 'e', 'p')];

    private static void AssertHints(Face target, bool hint_dependent)
    {
        Set codepoints = hb_set_create();
        hb_set_add(codepoints, 'a');
        SubsetInput input = hb_subset_test_create_input(codepoints);
        hb_subset_input_set_flags(input, SubsetFlags.NoHinting);
        Face? subset = hb_subset_or_fail(target, input);
        Assert.NotNull(subset);
        foreach (uint t in hint_tags) Assert.Equal(hint_dependent, hb_blob_get_length(hb_face_reference_table(subset, t)) != 0);
    }

    [Fact]
    public void test_subset_no_hinting_ignored_for_hint_dependent_font()
    {
        // Minimal name table with Font Family = "MingLiU".
        byte[] name_table =
        [
            0x00, 0x00, 0x00, 0x01, 0x00, 0x12,
            0x00, 0x03, 0x00, 0x01, 0x04, 0x09, 0x00, 0x01, 0x00, 0x0E, 0x00, 0x00,
            0x00, 0x4D, 0x00, 0x69, 0x00, 0x6E, 0x00, 0x67,
            0x00, 0x4C, 0x00, 0x69, 0x00, 0x55,
        ];
        // "HuaTianKaiTi" followed by U+4F53: FreeType reads the non-ASCII character as '?'.
        byte[] name_table_question =
        [
            0x00, 0x00, 0x00, 0x01, 0x00, 0x12,
            0x00, 0x03, 0x00, 0x01, 0x04, 0x09, 0x00, 0x01, 0x00, 0x1A, 0x00, 0x00,
            0x00, 0x48, 0x00, 0x75, 0x00, 0x61, 0x00, 0x54,
            0x00, 0x69, 0x00, 0x61, 0x00, 0x6E, 0x00, 0x4B,
            0x00, 0x61, 0x00, 0x69, 0x00, 0x54, 0x00, 0x69,
            0x4F, 0x53,
        ];
        Face source = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        Face face = _face_with_table(source, HB_TAG('n', 'a', 'm', 'e'), name_table);
        Face face_question = _face_with_table(source, HB_TAG('n', 'a', 'm', 'e'), name_table_question);
        AssertHints(source, false);
        AssertHints(face, true);
        AssertHints(face_question, true);
    }

    [Fact]
    public void test_subset_no_hinting_hint_dependent_wws_family()
    {
        // Font Family = "NotTricky", Typographic Family = "MingLiU", and WWS Family = "NotTricky". With the OS/2 WWS
        // bit set FreeType picks the typographic family and keeps hints; with it clear it picks the WWS family.
        byte[] name_table =
        [
            0x00, 0x00, 0x00, 0x03, 0x00, 0x2A,
            0x00, 0x03, 0x00, 0x01, 0x04, 0x09, 0x00, 0x01, 0x00, 0x12, 0x00, 0x00,
            0x00, 0x03, 0x00, 0x01, 0x04, 0x09, 0x00, 0x10, 0x00, 0x0E, 0x00, 0x12,
            0x00, 0x03, 0x00, 0x01, 0x04, 0x09, 0x00, 0x15, 0x00, 0x12, 0x00, 0x20,
            0x00, 0x4E, 0x00, 0x6F, 0x00, 0x74, 0x00, 0x54, 0x00, 0x72, 0x00, 0x69,
            0x00, 0x63, 0x00, 0x6B, 0x00, 0x79, 0x00, 0x4D, 0x00, 0x69, 0x00, 0x6E,
            0x00, 0x67, 0x00, 0x4C, 0x00, 0x69, 0x00, 0x55, 0x00, 0x4E, 0x00, 0x6F,
            0x00, 0x74, 0x00, 0x54, 0x00, 0x72, 0x00, 0x69, 0x00, 0x63, 0x00, 0x6B,
            0x00, 0x79,
        ];
        Face source = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        AssertHints(_face_with_name_table_and_wws(source, name_table, true), true);
        AssertHints(_face_with_name_table_and_wws(source, name_table, false), false);
    }

    [Fact]
    public void test_subset_no_hinting_ignored_for_hint_dependent_ids()
    {
        (uint Tag, uint Checksum, int Length)[] ids =
        [
            (HB_TAG('c', 'v', 't', ' '), 0x05BCF058, 0x000002E4),
            (HB_TAG('f', 'p', 'g', 'm'), 0x28233BF1, 0x000087C4),
            (HB_TAG('p', 'r', 'e', 'p'), 0xA344A1EA, 0x000001E1),
        ];
        Face source = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        Face face = _face_copy_tables(source);
        foreach ((uint tag, uint checksum, int length) in ids) hb_face_builder_add_table(face, tag, _blob_with_checksum(checksum, length));
        Set codepoints = hb_set_create();
        hb_set_add(codepoints, 'a');
        SubsetInput input = hb_subset_test_create_input(codepoints);
        hb_subset_input_set_flags(input, SubsetFlags.NoHinting);
        Face? subset = hb_subset_or_fail(face, input);
        Assert.NotNull(subset);
        foreach (uint t in hint_tags) Assert.True(hb_blob_get_length(hb_face_reference_table(subset, t)) > 0);
    }

    /// <summary><c>table_cache_test_t</c>: a face whose tables come from a callback that counts the references to one table.</summary>
    private sealed class CountingSource(Face source, uint tag)
    {
        public uint References;

        public Face CreateFace() => Face.CreateForTables(t =>
        {
            if (t.Value == tag) References++;
            return hb_face_reference_table(source, t.Value).Data.ToArray();
        }, source.TableTags);
    }

    [Theory]
    [InlineData("fonts/Roboto-Regular.abc.ttf", "OS/2")]
    [InlineData("fonts/TwemojiMozilla.subset.ttf", "COLR")]
    [InlineData("fonts/Roboto-Regular-gpos-.aw.ttf", "GPOS")]
    public void test_subset_sanitized_table_cache(string font, string tagName)
    {
        uint tag = Tag.Create(tagName).Value;
        CountingSource data = new(hb_test_open_font_file(font), tag);
        Face face = data.CreateFace();
        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_invert(hb_subset_input_glyph_set(input));

        Face? first = hb_subset_or_fail(face, input);
        Assert.NotNull(first);
        uint references = data.References;
        Assert.True(references > 0);
        Face? second = hb_subset_or_fail(face, input);
        Assert.NotNull(second);
        Assert.Equal(references, data.References);
        Assert.True(hb_blob_get_length(hb_face_reference_table(second, tag)) > 0);
        hb_subset_test_check(first, second, tag);
    }

    private static byte[] CBytes(int size, params byte[] prefix)
    {
        byte[] r = new byte[size];
        prefix.CopyTo(r, 0);
        return r;
    }

    [Fact]
    public void test_subset_gdef_blocklist()
    {
        // Match a Cantarell entry in the GDEF blocklist, with glyph 1 a mark.
        byte[] gdef = CBytes(188, 0x00, 0x01, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x00, 0x03);
        // Valid layout tables with one empty lookup and no scripts or features.
        byte[] layout =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x0C, 0x00, 0x0E, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x01, 0x00, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08,
            0x00, 0x01, 0x00, 0x06, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00,
        ];
        byte[] gsub = CBytes(248, layout);
        byte[] gpos = CBytes(3852, layout);
        byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02, 0x00]; // with the C string's terminating NUL
        Face source = hb_face_builder_create();
        HB_FACE_ADD_TABLE(source, "GDEF", gdef);
        HB_FACE_ADD_TABLE(source, "GSUB", gsub);
        HB_FACE_ADD_TABLE(source, "GPOS", gpos);
        HB_FACE_ADD_TABLE(source, "maxp", maxp);
        CountingSource data = new(FromBuilder(source), HB_TAG('G', 'D', 'E', 'F'));
        Face face = data.CreateFace();

        Assert.False(OtLayoutInfo.HasGlyphClasses(face));
        Assert.Equal(1u, data.References);
        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add(hb_subset_input_glyph_set(input), 1);
        for (int i = 0; i < 2; i++)
        {
            Face? subset = hb_subset_or_fail(face, input);
            Assert.NotNull(subset);
            Assert.Equal(1u, data.References);
            Assert.True(OtLayoutInfo.HasGlyphClasses(subset));
            Assert.Equal(GlyphClass.Mark, OtLayoutInfo.GetGlyphClass(subset, 1));
            Assert.False(OtLayoutInfo.HasGlyphClasses(face));
        }
    }

    private static Face CopyTablesFace(Face source) => Face.CreateForTables(t => hb_face_reference_table(source, t.Value).Data.ToArray());

    [Fact]
    public void test_subset_create_for_tables_face()
    {
        Face face_abc = hb_test_open_font_file("fonts/Roboto-Regular.abc.ttf");
        Face face_ac = hb_test_open_font_file("fonts/Roboto-Regular.ac.ttf");
        Face face_create_for_tables = CopyTablesFace(face_abc);
        Set codepoints = hb_set_create();
        hb_set_add(codepoints, 97);
        hb_set_add(codepoints, 99);
        SubsetInput input = hb_subset_test_create_input(codepoints);
        Face? face_abc_subset = hb_subset_or_fail(face_create_for_tables, input);
        Assert.NotNull(face_abc_subset);
        hb_subset_test_check(face_ac, face_abc_subset, HB_TAG('l', 'o', 'c', 'a'));
        hb_subset_test_check(face_ac, face_abc_subset, HB_TAG('g', 'l', 'y', 'f'));
        hb_subset_test_check(face_ac, face_abc_subset, HB_TAG('g', 'a', 's', 'p'));
    }

    [Fact]
    public void test_subset_create_for_tables_face_MAXP()
    {
        byte[] MAXP_data = [0x00, 0x00, 0x50, 0x00, 0x02, 0x00, 0x03, 0x00];
        // A format 3 ClassDef gives glyph 0x20002 the mark class.
        byte[] GDEF_data =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x03, 0x02, 0x00, 0x02, 0x00, 0x00, 0x01, 0x00, 0x00, 0x03, 0x00,
        ];
        Face source = hb_face_builder_create();
        HB_FACE_ADD_TABLE(source, "MAXP", MAXP_data);
        HB_FACE_ADD_TABLE(source, "GDEF", GDEF_data);
        Face callback_face = CopyTablesFace(FromBuilder(source));

        Set glyphs = hb_set_create();
        hb_set_add(glyphs, 0);
        // Retain a sparse high glyph from a callback-backed face.
        hb_set_add(glyphs, 0x20002u);
        Face subset = hb_subset_test_create_subset(callback_face, hb_subset_test_create_input_from_glyphs(glyphs));
        byte[] data = hb_face_reference_table(subset, HB_TAG('M', 'A', 'X', 'P')).Data.ToArray();
        Assert.Equal(7, data.Length);
        Assert.Equal(2, (data[4] << 16) | (data[5] << 8) | data[6]);
        Assert.Equal(GlyphClass.Mark, OtLayoutInfo.GetGlyphClass(subset, 1));
    }

    private static bool AxisRange(string s, int len, out float min, out float max, out float def) =>
        SubsetInput.TryParseAxisRange(len < 0 ? s : s[..len], out min, out max, out def);

    [Fact]
    public void test_subset_axis_range_from_string()
    {
        // An explicit len must bound the parse: bytes after len are not part of the string.
        Assert.True(AxisRange("100:200:", 3, out float min, out float max, out float def));
        Assert.Equal(100f, min);
        Assert.Equal(100f, def);
        Assert.Equal(100f, max);

        Assert.True(AxisRange("100:200:", 7, out min, out max, out def));
        Assert.Equal(100f, min);
        Assert.True(float.IsNaN(def));
        Assert.Equal(200f, max);

        Assert.True(AxisRange("100:200,wdth=75:100", 7, out min, out max, out def));
        Assert.Equal(100f, min);
        Assert.True(float.IsNaN(def));
        Assert.Equal(200f, max);

        Assert.True(AxisRange("100:300:200,", 11, out min, out max, out def));
        Assert.Equal(100f, min);
        Assert.Equal(300f, def);
        Assert.Equal(200f, max);

        Assert.True(AxisRange(":300:,", 5, out min, out max, out def));
        Assert.True(float.IsNaN(min));
        Assert.Equal(300f, def);
        Assert.True(float.IsNaN(max));

        Assert.True(AxisRange("drop,wdth=75", 4, out min, out max, out def));
        Assert.True(float.IsNaN(min));
        Assert.True(float.IsNaN(def));
        Assert.True(float.IsNaN(max));

        Assert.True(AxisRange("dropped", 4, out min, out max, out def));
        Assert.True(float.IsNaN(min));
        Assert.False(AxisRange("dropped", -1, out _, out _, out _));
        Assert.False(AxisRange("drop", 3, out _, out _, out _));
        Assert.False(AxisRange("", 0, out _, out _, out _));

        // NUL-terminated input behaves as before.
        Assert.True(AxisRange("100:200", -1, out min, out max, out def));
        Assert.Equal(100f, min);
        Assert.True(float.IsNaN(def));
        Assert.Equal(200f, max);

        Assert.True(AxisRange("drop", -1, out min, out max, out def));
        Assert.True(float.IsNaN(min));
        Assert.True(float.IsNaN(def));
        Assert.True(float.IsNaN(max));

        Assert.False(AxisRange("abc", -1, out _, out _, out _));
    }

    private static readonly byte[] SmallMaxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02];

    private static byte[] SmallHead() => CBytes(54, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x5F, 0x0F, 0x3C, 0xF5, 0x00, 0x00, 0x03, 0xE8);

    [Fact]
    public void test_subset_fvar_axis_max_narrowing()
    {
        // The largest F16DOT16 value rounds up to 32768.0 as a float: writing it back must clamp.
        byte[] fvar_data =
        [
            0x00, 0x01, 0x00, 0x00, // version 1.0
            0x00, 0x10,             // axesArrayOffset
            0x00, 0x02,             // reserved
            0x00, 0x01,             // axisCount
            0x00, 0x14,             // axisSize
            0x00, 0x00,             // instanceCount
            0x00, 0x08,             // instanceSize
            (byte)'w', (byte)'g', (byte)'h', (byte)'t',
            0x00, 0x00, 0x00, 0x00, // min 0
            0x00, 0x00, 0x00, 0x00, // default 0
            0x7F, 0xFF, 0xFF, 0xFF, // max 32767.99998
            0x00, 0x00,             // flags
            0x01, 0x00,             // axisNameID
        ];
        Face builder = hb_face_builder_create();
        HB_FACE_ADD_TABLE(builder, "maxp", SmallMaxp);
        HB_FACE_ADD_TABLE(builder, "head", SmallHead());
        HB_FACE_ADD_TABLE(builder, "glyf", new byte[16]);
        HB_FACE_ADD_TABLE(builder, "loca", new byte[6]);
        HB_FACE_ADD_TABLE(builder, "fvar", fvar_data);
        Face source = FromBuilder(builder);

        Assert.True(OtVar.TryFindAxisInfo(source, Tag.Create("wght"), out OtVarAxisInfo axis));
        Assert.Equal(32768f, axis.MaxValue);

        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add(hb_subset_input_glyph_set(input), 1);
        Assert.True(hb_subset_input_set_axis_range(input, source, HB_TAG('w', 'g', 'h', 't'), 16384f, float.NaN, float.NaN));
        Face? subset = hb_subset_or_fail(source, input);
        Assert.NotNull(subset);
        Assert.True(OtVar.TryFindAxisInfo(subset, Tag.Create("wght"), out OtVarAxisInfo subset_axis));
        Assert.Equal(16384f, subset_axis.MinValue);
        Assert.Equal(32768f, subset_axis.MaxValue);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void test_subset_varstore_long_delta_overflow(int variant)
    {
        // A LONG_WORDS ItemVariationStore row with a 32-bit delta of 0x7FFFFFFF rounds up to 2147483648.0f in float,
        // which is outside int32_t range. Instancing GDEF/GPOS/BASE at wght=100 exercises every 16-bit field addition.
        byte[] fvar_data =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x10, 0x00, 0x02, 0x00, 0x01, 0x00, 0x14, 0x00, 0x00, 0x00, 0x08,
            (byte)'w', (byte)'g', (byte)'h', (byte)'t',
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00,
        ];
        byte[] ivs =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x01, 0x00, 0x00, 0x00, 0x16,
            0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0x40, 0x00, 0x40, 0x00,
            0x00, 0x01, 0x80, 0x01, 0x00, 0x01, 0x00, 0x00,
            0x7F, 0xFF, 0xFF, 0xFF,
        ];
        // GDEF 1.3 with CaretValueFormat3 (coord=100, varIdx=0,0) + LONG_WORDS IVS (delta=0x7FFFFFFF)
        byte[] gdef_caret_data =
        [
            0x00, 0x01, 0x00, 0x03,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x12, 0x00, 0x00,
            0x00, 0x00,
            0x00, 0x00, 0x00, 0x2E,
            0x00, 0x06, 0x00, 0x01, 0x00, 0x0C,
            0x00, 0x01, 0x00, 0x01, 0x00, 0x01,
            0x00, 0x01, 0x00, 0x04,
            0x00, 0x03, 0x00, 0x64, 0x00, 0x06,
            0x00, 0x00, 0x00, 0x00, 0x80, 0x00,
            .. ivs,
        ];
        // GDEF 1.3 with only LONG_WORDS IVS for GPOS tests
        byte[] gdef_ivs_data =
        [
            0x00, 0x01, 0x00, 0x03,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00,
            0x00, 0x00, 0x00, 0x12,
            .. ivs,
        ];
        byte[] layoutHead(string feature, int lookupType) =>
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x1E, 0x00, 0x2C,
            0x00, 0x01, (byte)'D', (byte)'F', (byte)'L', (byte)'T', 0x00, 0x08,
            0x00, 0x04, 0x00, 0x00,
            0x00, 0x00, 0xFF, 0xFF, 0x00, 0x01, 0x00, 0x00,
            0x00, 0x01, (byte)feature[0], (byte)feature[1], (byte)feature[2], (byte)feature[3], 0x00, 0x08,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00,
            0x00, 0x01, 0x00, 0x04,
            0x00, (byte)lookupType, 0x00, 0x00, 0x00, 0x01, 0x00, 0x08,
        ];
        // GPOS with SinglePosFormat1 (xPlacement=100, xPlaDevice=varIdx(0,0))
        byte[] gpos_single_data =
        [
            .. layoutHead("kern", 1),
            0x00, 0x01, 0x00, 0x0A, 0x00, 0x11, 0x00, 0x64, 0x00, 0x10,
            0x00, 0x01, 0x00, 0x01, 0x00, 0x01,
            0x00, 0x00, 0x00, 0x00, 0x80, 0x00,
        ];
        // GPOS with CursivePosFormat1 -> AnchorFormat3 (x=100, y=100, varIdx(0,0))
        byte[] gpos_anchor_data =
        [
            .. layoutHead("curs", 3),
            0x00, 0x01, 0x00, 0x0A, 0x00, 0x01, 0x00, 0x10, 0x00, 0x00,
            0x00, 0x01, 0x00, 0x01, 0x00, 0x01,
            0x00, 0x03, 0x00, 0x64, 0x00, 0x64, 0x00, 0x0A, 0x00, 0x0A,
            0x00, 0x00, 0x00, 0x00, 0x80, 0x00,
        ];
        // BASE 1.1 with BaseCoordFormat3 (coord=100, varIdx=0,0) + LONG_WORDS IVS
        byte[] base_data =
        [
            0x00, 0x01, 0x00, 0x01,
            0x00, 0x0C, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x36,
            0x00, 0x04, 0x00, 0x0A,
            0x00, 0x01, (byte)'r', (byte)'o', (byte)'m', (byte)'n',
            0x00, 0x01, (byte)'D', (byte)'F', (byte)'L', (byte)'T', 0x00, 0x08,
            0x00, 0x06, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x06,
            0x00, 0x03, 0x00, 0x64, 0x00, 0x06,
            0x00, 0x00, 0x00, 0x00, 0x80, 0x00,
            .. ivs,
        ];

        Face builder = hb_face_builder_create();
        HB_FACE_ADD_TABLE(builder, "maxp", SmallMaxp);
        HB_FACE_ADD_TABLE(builder, "head", SmallHead());
        HB_FACE_ADD_TABLE(builder, "glyf", new byte[16]);
        HB_FACE_ADD_TABLE(builder, "loca", new byte[6]);
        HB_FACE_ADD_TABLE(builder, "fvar", fvar_data);
        switch (variant)
        {
            case 0:
                HB_FACE_ADD_TABLE(builder, "GDEF", gdef_caret_data);
                break;
            case 1:
                HB_FACE_ADD_TABLE(builder, "GDEF", gdef_ivs_data);
                HB_FACE_ADD_TABLE(builder, "GPOS", gpos_single_data);
                break;
            case 2:
                HB_FACE_ADD_TABLE(builder, "GDEF", gdef_ivs_data);
                HB_FACE_ADD_TABLE(builder, "GPOS", gpos_anchor_data);
                break;
            default:
                HB_FACE_ADD_TABLE(builder, "BASE", base_data);
                break;
        }
        Face source = FromBuilder(builder);

        SubsetInput input = hb_subset_input_create_or_fail();
        hb_set_add(hb_subset_input_glyph_set(input), 1);
        hb_set_del(hb_subset_input_set(input, SubsetSets.DropTableTag), HB_TAG('B', 'A', 'S', 'E'));
        Assert.True(hb_subset_input_pin_axis_location(input, source, HB_TAG('w', 'g', 'h', 't'), 100f));
        Face? subset = hb_subset_or_fail(source, input);
        if (variant == 0)
        {
            // LigGlyph reverts the overflowing CaretValueFormat3, leaving GDEF empty.
            Assert.NotNull(subset);
            Assert.Equal(0u, hb_blob_get_length(hb_face_reference_table(subset, HB_TAG('G', 'D', 'E', 'F'))));
        }
        else if (variant == 3)
        {
            // BaseValues reverts the overflowing BaseCoordFormat3, dropping the baseline.
            Assert.NotNull(subset);
            Font font = hb_font_create(subset);
            Assert.False(OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.Roman, Direction.LeftToRight, Tag.Create("DFLT"), Tag.Create("dflt"), out _));
        }
        else
        {
            Assert.Null(subset);
        }
    }
}
