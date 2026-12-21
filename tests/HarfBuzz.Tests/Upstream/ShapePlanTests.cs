// Port of test/api/test-shape-plan.c.
using System.Buffers.Binary;
using System.Text;
using HarfBuzz.Shaping;
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class ShapePlanTests
{
    private static SegmentProperties Props(Script script, Direction direction, string? language = null) =>
        new(direction, script, Language.FromString(language));

    private static Buffer Text(SegmentProperties props, string text)
    {
        var b = new Buffer { SegmentProperties = props };
        b.AddUtf8(Encoding.UTF8.GetBytes(text));
        return b;
    }

    [Fact]
    public void test_shape_plan_null_arguments()
    {
        foreach (Face face in new[] { new Face(ReadOnlyMemory<byte>.Empty), new Face(ReadOnlyMemory<byte>.Empty) })
        {
            Assert.Same(ShapePlan.Empty, ShapePlan.Create(face, default));
            Assert.Same(ShapePlan.Empty, ShapePlan.CreateCached(face, default));
        }
        var empty = new Face(ReadOnlyMemory<byte>.Empty);
        SegmentProperties props = Props(Script.Invalid, Direction.LeftToRight);
        Assert.Equal(ShapePlan.Create(empty, props).Shaper, ShapePlan.CreateCached(empty, props).Shaper);
    }

    private static void CheckPlanLanguages(Face face, string shaper, string? first, string? second, bool share)
    {
        string[] shapers = [shaper];
        SegmentProperties props = Props(Script.Latin, Direction.LeftToRight, first);
        ShapePlan a = ShapePlan.CreateCached(face, props, shapers: shapers);
        props = Props(Script.Latin, Direction.LeftToRight, second);
        ShapePlan b = ShapePlan.CreateCached(face, props, shapers: shapers);
        Assert.Equal(shaper, a.Shaper);
        Assert.Equal(shaper, b.Shaper);
        Assert.Equal(share, ReferenceEquals(a, b));
        if (share)
        {
            Assert.True(a.Execute(new Font(face), Text(props, "A")));
        }
    }

    [Fact]
    public void test_shape_plan_cached_languages()
    {
        Face source = Face("fonts/SourceSansPro-Regular.otf");
        foreach (Tag tag in new[] { OtLayoutInfo.GsubTableTag, OtLayoutInfo.GposTableTag })
        {
            Face face = Face.CreateBuilder();
            Assert.True(face.BuilderAddTable(tag, source.ReferenceTable(tag)));
            CheckPlanLanguages(face, "ot", "en", "fr", true);
            CheckPlanLanguages(face, "ot", "fr", null, true);
            CheckPlanLanguages(face, "ot", null, "tr", false);
            CheckPlanLanguages(face, "ot", "tr", "tr-TR", true);
            CheckPlanLanguages(face, "ot", "en", "tr", false);
            CheckPlanLanguages(face, "ot", "en", "en-x-hbsccyrl", false);
            CheckPlanLanguages(face, "ot", "en-x-hbscdflt", "en-x-hbsczzzz", false);
        }
        CheckPlanLanguages(source, "fallback", "en", "en-GB", false);

        SegmentProperties props = Props(Script.Latin, Direction.LeftToRight);
        ShapePlan plan = ShapePlan.Create(source, props, shapers: ["fallback"]);
        var lookups = new Set();
        plan.CollectLookups(OtLayoutInfo.GsubTableTag, lookups);
        ShapePlan otPlan = ShapePlan.Create(source, props, shapers: ["ot"]);
        var otLookups = new Set();
        otPlan.CollectLookups(OtLayoutInfo.GsubTableTag, otLookups);
        Assert.False(lookups.IsEmpty);
        Assert.True(lookups.IsEqual(otLookups));
        int count = otPlan.GetFeatureTags(0, [], out _);
        Assert.True(count > 0);
        Assert.Equal(count, plan.GetFeatureTags(0, [], out _));
    }

    [Fact]
    public void test_shape_plan_cached_aat_languages()
    {
        string path = Path.GetFullPath(Path.Combine(TestRoot, "shape/data/in-house/fonts/morx-language-canonicalization.ttf"));
        var face = new Face(File.ReadAllBytes(path));
        CheckPlanLanguages(face, "ot", "sr", "sr-Latn-RS", true);
        CheckPlanLanguages(face, "ot", "zh-Hant", "zh-Hant-TW", true);
        CheckPlanLanguages(face, "ot", "sr", "zh-Hant", false);
        CheckPlanLanguages(face, "ot", "zh", "zh-Hant", false);

        Face overlap = Face.CreateBuilder();
        Assert.True(overlap.BuilderAddTable("morx", face.ReferenceTable("morx")));
        byte[] ltag = [0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 3, 0, 24, 0, 8, 0, 32, 0, 5, 0, 37, 0, 2, .. "en.UTF-8EN_USfr"u8];
        overlap.BuilderAddTable("ltag", ltag);
        CheckPlanLanguages(overlap, "ot", "en", "en-US", false);
        CheckPlanLanguages(overlap, "ot", "en-US", "en-US-posix", true);
        CheckPlanLanguages(overlap, "ot", "de", "fr", true);
    }

    private static void CheckFeatureTags(string font, SegmentProperties props, string text, Feature[] userFeatures, params string[] expected)
    {
        Face face = Face(font);
        ShapePlan plan = ShapePlan.Create(face, props, userFeatures);
        Assert.True(plan.Execute(new Font(face), Text(props, text), userFeatures));
        var tags = new Tag[expected.Length];
        int count = plan.GetFeatureTags(0, tags, out int n);
        Assert.Equal(expected.Length, count);
        Assert.Equal(count, n);
        Assert.Equal(expected.Select(t => Tag.Create(t)), tags);
    }

    [Fact]
    public void test_ot_shape_plan_get_feature_tags_rtl() =>
        CheckFeatureTags("fonts/NotoSans-Bold.ttf", Props(Script.Arabic, Direction.RightToLeft), "()", [],
            "abvm", "ccmp", "dist", "dnom", "fina", "frac", "init", "isol", "kern", "liga", "mark", "medi", "mkmk", "numr", "rlig", "rtlm");

    [Fact]
    public void test_ot_shape_plan_get_feature_tags_ltr() =>
        CheckFeatureTags("fonts/NotoSans-Bold.ttf", Props(Script.Latin, Direction.LeftToRight), " ", [],
            "abvm", "ccmp", "dist", "dnom", "frac", "kern", "liga", "mark", "mkmk", "numr");

    [Fact]
    public void test_ot_shape_plan_get_feature_tags_ttb() =>
        CheckFeatureTags("fonts/Mplus1p-Regular.ttf", Props(Script.Han, Direction.TopToBottom), " ", [], "ccmp", "mark", "mkmk", "vert");

    [Fact]
    public void test_ot_shape_plan_get_feature_tags_userfeatures_enable() =>
        CheckFeatureTags("fonts/Mada-VF.ttf", Props(Script.Latin, Direction.LeftToRight), "   ", [new Feature("ss01", 1, 0, 1)],
            "ccmp", "kern", "mark", "mkmk", "rclt", "rlig", "ss01");

    [Fact]
    public void test_ot_shape_plan_get_feature_tags_userfeatures_disable() =>
        CheckFeatureTags("fonts/Mada-VF.ttf", Props(Script.Latin, Direction.LeftToRight), "   ", [new Feature("kern", 0, 0, Feature.GlobalEnd)],
            "ccmp", "mark", "mkmk", "rclt", "rlig");

    [Fact]
    public void test_ot_shape_plan_get_feature_tags_userfeatures_disablepartial() =>
        CheckFeatureTags("fonts/Mada-VF.ttf", Props(Script.Latin, Direction.LeftToRight), "   ", [new Feature("kern", 0, 0, 1)],
            "ccmp", "kern", "mark", "mkmk", "rclt", "rlig");

    [Fact]
    public void test_ot_shape_plan_get_feature_tags_userfeatures_disablenondeafult() =>
        CheckFeatureTags("fonts/Mada-VF.ttf", Props(Script.Latin, Direction.LeftToRight), "   ", [new Feature("ss01", 0, 0, Feature.GlobalEnd)],
            "ccmp", "kern", "mark", "mkmk", "rclt", "rlig");

    [Fact]
    public void test_shape_plan_execute_buffer_limits()
    {
        const int Factor = 400, LookupLen = 12 + Factor;
        ushort[] words = new ushort[26 + (2 * LookupLen)];
        ushort[] header =
        [
            1, 0, 10, 30, 46,
            1, 0x4446, 0x4C54, 8, 4, 0, 0, 0xFFFF, 1, 0,
            1, 0x6363, 0x6D70, 8, 0, 2, 0, 1,
            2, 6, 6 + (2 * LookupLen),
        ];
        header.CopyTo(words, 0);
        for (int i = 0; i < 2; i++)
        {
            ushort[] lookup = [2, 0, 1, 8, 1, 8, 1, 14, 1, 1, (ushort)(1 + i), Factor];
            lookup.CopyTo(words, 26 + (i * LookupLen));
            for (int j = 0; j < Factor; j++)
            {
                words[26 + (i * LookupLen) + 12 + j] = (ushort)(2 + i);
            }
        }
        byte[] gsub = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(gsub.AsSpan(2 * i), words[i]);
        }
        Face face = Face.CreateBuilder();
        face.BuilderAddTable("GSUB", gsub);
        face.BuilderAddTable("cmap", new byte[] { 0, 0, 0, 1, 0, 3, 0, 1, 0, 0, 0, 12, 0, 6, 0, 12, 0, 0, 0, (byte)'a', 0, 1, 0, 1 });
        face.BuilderAddTable("maxp", new byte[] { 0, 0, 0x50, 0, 0, 4 });
        var font = new Font(face);
        SegmentProperties props = Props(Script.Latin, Direction.LeftToRight);
        Buffer expected = Text(props, "a");
        Shaper.Shape(font, expected);
        Assert.Equal(Factor, expected.Length);

        Buffer buffer = Text(props, "a");
        ShapePlan plan = ShapePlan.Create(face, props);
        Assert.True(plan.Execute(font, buffer));
        Assert.Equal(expected.Length, buffer.Length);
    }

    [Fact]
    public void test_ot_shape_plan_cached_default_variations()
    {
        var face = new Face(File.ReadAllBytes(Path.Combine(TestRoot, "subset/data/fonts/AnekBangla-question-subset.ttf")));
        SegmentProperties props = Props(Script.Bengali, Direction.LeftToRight);
        Assert.True(OtLayoutInfo.TableFindFeatureVariations(face, OtLayoutInfo.GsubTableTag, [], out uint index));
        Assert.Equal(2u, index);
        ShapePlan first = ShapePlan.CreateCached(face, props);
        ShapePlan again = ShapePlan.CreateCached(face, props);
        Assert.NotSame(ShapePlan.Empty, first);
        Assert.Same(first, again);
    }

    [Fact]
    public void test_ot_shape_plan_default_condition_deltas()
    {
        var source = new Face(File.ReadAllBytes(Path.Combine(TestRoot, "shape/data/in-house/fonts/4e9f0bc6a8f25b5fd3547bbc17423ce8cedb915f.ttf")));
        Face face = Face.CreateBuilder();
        var tags = new Tag[32];
        int total = source.GetTableTags(0, tags, out int count);
        Assert.True(total <= tags.Length);
        for (int i = 0; i < count; i++)
        {
            if (tags[i] != OtLayoutInfo.GdefTableTag)
            {
                Assert.True(face.BuilderAddTable(tags[i], source.ReferenceTable(tags[i])));
            }
        }
        byte[] gdef =
        [
            0, 1, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 18,
            0, 1, 0, 0, 0, 12, 0, 1, 0, 0, 0, 28,
            0, 2, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0, 1, 0, 0, 0, 1, 0, 0, 2,
        ];
        Assert.True(face.BuilderAddTable(OtLayoutInfo.GdefTableTag, gdef));
        SegmentProperties props = Props(Script.Latin, Direction.LeftToRight);
        ShapePlan defaultPlan = ShapePlan.CreateCached(face, props);
        int[] coords = [0, 0];
        ShapePlan zeroPlan = ShapePlan.CreateCached(face, props, coords: coords);
        Assert.Same(defaultPlan, zeroPlan);
        coords[1] = 8192;
        ShapePlan variedPlan = ShapePlan.CreateCached(face, props, coords: coords);
        Assert.NotSame(defaultPlan, variedPlan);

        var font = new Font(face);
        for (int i = 0; i < 3; i++)
        {
            coords[1] = i == 1 ? 8192 : 0;
            font.SetVariationCoordsNormalized(coords);
            Buffer buffer = Text(props, "C");
            Shaper.Shape(font, buffer);
            Assert.Equal(1, buffer.Length);
            Assert.True(font.TryGetGlyphFromName(i == 1 ? "C.alt" : "C", out uint expected));
            Assert.Equal(expected, buffer.GlyphInfos[0].Codepoint);
        }
    }

    [Fact]
    public void test_ot_shape_plan_lookup_variations_cache()
    {
        var face = new Face(File.ReadAllBytes(Path.Combine(TestRoot, "shape/data/in-house/fonts/4e9f0bc6a8f25b5fd3547bbc17423ce8cedb915f.ttf")));
        SegmentProperties props = Props(Script.Latin, Direction.LeftToRight);
        ShapePlan Plan(int c) => ShapePlan.CreateCached(face, props, coords: [c]);
        ShapePlan p0 = Plan(0), p03 = Plan(4915), p04 = Plan(6554), p06 = Plan(9830), p08 = Plan(13107), p0Again = Plan(0);
        Assert.Same(p0, p0Again);
        Assert.Same(p03, p04);
        Assert.NotSame(p0, p03);
        Assert.NotSame(p03, p06);
        Assert.NotSame(p06, p08);
    }
}
