// Port of test/api/test-shape.c: font-independent aspects of shaping (user font funcs, sub-fonts,
// not-found glyphs, clusters, feature ranges, and the work budgets that stop runaway fonts).
using System.Text;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class ShapeTests
{
    private static readonly string[] s_ot = ["ot"];

    private sealed class TestFuncs(bool advances = true) : FontFuncs
    {
        public override int GetGlyphHAdvance(Font font, uint glyph) =>
            !advances ? base.GetGlyphHAdvance(font, glyph) : glyph switch
            {
                1 => 10,
                2 => 6,
                3 => 5,
                _ => 0,
            };

        public override bool GetNominalGlyph(Font font, uint unicode, out uint glyph)
        {
            glyph = unicode switch
            {
                'T' => 1,
                'e' => 2,
                's' => 3,
                _ => 0,
            };
            return glyph != 0;
        }
    }

    private static Buffer Utf8(string text, Direction direction = default)
    {
        var buffer = new Buffer();
        if (direction != default)
        {
            buffer.Direction = direction;
        }
        buffer.AddUtf8(Encoding.UTF8.GetBytes(text));
        return buffer;
    }

    private static void TestFont(Font font)
    {
        Buffer buffer = Utf8("TesT", Direction.LeftToRight);
        Shaper.Shape(font, buffer);

        uint[] outputGlyphs = [1, 2, 3, 1];
        int[] outputXAdvances = [10, 6, 5, 10];
        Assert.Equal(4, buffer.Length);
        for (int i = 0; i < buffer.Length; i++)
        {
            Assert.Equal(outputGlyphs[i], buffer.GlyphInfos[i].Codepoint);
            Assert.Equal((uint)i, buffer.GlyphInfos[i].Cluster);
        }
        for (int i = 0; i < buffer.Length; i++)
        {
            GlyphPosition p = buffer.GlyphPositions[i];
            Assert.Equal(outputXAdvances[i], p.XAdvance);
            Assert.Equal(0, p.XOffset);
            Assert.Equal(0, p.YAdvance);
            Assert.Equal(0, p.YOffset);
        }
    }

    [Fact]
    public void test_shape()
    {
        var face = new Face("test\0data\0"u8.ToArray());
        var font = new Font(face);
        font.SetScale(10, 10);
        font.SetFuncs(new TestFuncs());
        TestFont(font);
        TestFont(Font.CreateSubFont(font));
    }

    [Fact]
    public void test_shape_not_found()
    {
        var font = new Font(ApiFonts.Face("fonts/Roboto-Regular.abc.ttf"));
        font.SetFuncs(new TestFuncs());
        var buffer = new Buffer();
        uint[] notFound = [42, 65536, uint.MaxValue, 0];
        foreach (uint nf in notFound)
        {
            buffer.ClearContents();
            buffer.NotFoundGlyph = nf;
            buffer.AddUtf8("Tx"u8);
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);

            Assert.Equal(2, buffer.Length);
            Assert.Equal(1u, buffer.GlyphInfos[0].Codepoint);
            Assert.Equal(nf, buffer.GlyphInfos[1].Codepoint);
            Assert.Equal(0u, buffer.GlyphInfos[0].Cluster);
            Assert.Equal(1u, buffer.GlyphInfos[1].Cluster);
            Assert.Equal(10, buffer.GlyphPositions[0].XAdvance);
            Assert.Equal(0, buffer.GlyphPositions[1].XAdvance);
        }
    }

    [Fact]
    public void test_shape_not_found_variation_selector()
    {
        var font = new Font(new Face(ReadOnlyMemory<byte>.Empty));
        font.SetFuncs(new TestFuncs(advances: false));
        uint[][] texts =
        [
            ['x'],
            ['x', 0xFE00],
            ['x', 0xFE00, 0xFE01],
            ['x', 0x0301, 0xFE00],
        ];
        foreach (uint[] text in texts)
        {
            var buffer = new Buffer { NotFoundGlyph = 42 };
            buffer.AddUtf32(text);
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);
            Assert.True(buffer.Length > 0);
            Assert.Equal(42u, buffer.GlyphInfos[0].Codepoint);
        }
    }

    [Fact]
    public void test_shape_clusters()
    {
        var font = new Font(new Face(ReadOnlyMemory<byte>.Empty));
        var buffer = new Buffer { Direction = Direction.LeftToRight };
        /* https://crbug.com/497578 */
        buffer.AddUtf32([0xFFF1, 0xF0B6]);
        Shaper.Shape(font, buffer);
        Assert.Equal(1, buffer.Length);
        Assert.Equal(0u, buffer.GlyphInfos[0].Codepoint);
        Assert.Equal(0u, buffer.GlyphInfos[0].Cluster);
    }

    [Fact]
    public void test_shape_feature_ranges()
    {
        Tag smcp = Tag.Create("smcp");
        Feature[] features =
        [
            new(smcp, 1, 4, Feature.GlobalEnd),
            new(smcp, 0, 2, 8),
            new(smcp, 1, 0, 3),
            new(smcp, 0, 8, 8),
            new(smcp, 0, 12, 2),
        ];
        uint[][] clusters =
        [
            [0, 2, 4, 6, 8, 10, 12, uint.MaxValue],
            [uint.MaxValue, 12, 10, 8, 6, 4, 2, 0],
            [0, 2, 8, 6, 4, 10, 12, uint.MaxValue],
            [8, 8, 8, 8, 8, 8, 8, 8],
        ];
        var font = new Font(ApiFonts.Face("fonts/SourceSansPro-Regular.otf"));
        const uint a = 28, smallcap = 1217; /* a and A.sc in Source Sans Pro */
        foreach (uint[] c8 in clusters)
        {
            var buffer = new Buffer { ContentType = ContentType.Unicode };
            for (int i = 0; i < 96; i++)
            {
                buffer.Add('a', c8[i / 12]);
            }
            buffer.GuessSegmentProperties();
            Assert.True(Shaper.ShapeFull(font, buffer, features, s_ot));
            Assert.Equal(96, buffer.Length);
            for (int i = 0; i < 96; i++)
            {
                uint c = c8[i / 12];
                bool enabled = c < 3 || (8 <= c && c < uint.MaxValue);
                Assert.Equal(enabled ? smallcap : a, buffer.GlyphInfos[i].Codepoint);
            }
        }
    }

    [Fact]
    public void test_shape_overlong_mark_cluster()
    {
        var font = new Font(ApiFonts.Face("fonts/NotoSans-Bold.ttf"));
        font.SetScale(12 * 65536, 12 * 65536);
        var buffer = new Buffer { ContentType = ContentType.Unicode };
        buffer.Add('e', 0);
        for (uint i = 0; i < 35000; i++)
        {
            buffer.Add(0x0301, i + 1);
        }
        buffer.Add('X', 35001);
        buffer.GuessSegmentProperties();
        Shaper.Shape(font, buffer);
        Assert.Equal(35001, buffer.Length);
        Assert.Equal(int.MaxValue, buffer.GlyphPositions[^2].YOffset);
    }

    [Fact]
    public void test_shape_overlong_cluster_remerge()
    {
        var font = new Font(ApiFonts.Face("fonts/Roboto-Regular.abc.ttf"));
        var buffer = new Buffer { ContentType = ContentType.Unicode };
        for (uint i = 0; i < 50000; i++)
        {
            buffer.Add(0x00AD, i);
        }
        buffer.Add('a', 50000);
        for (uint i = 0; i < 50000; i++)
        {
            buffer.Add(0x0301, 50001 + i);
        }
        buffer.GuessSegmentProperties();
        buffer.Direction = Direction.RightToLeft;
        Shaper.ShapeFull(font, buffer, [], s_ot);
        Assert.False(buffer.Ok);
    }

    private static Face BuildFace(params (string Tag, byte[] Data)[] tables)
    {
        Face builder = Face.CreateBuilder();
        foreach ((string tag, byte[] data) in tables)
        {
            Assert.True(builder.BuilderAddTable(Tag.Create(tag), data));
        }
        return new Face(builder.Data);
    }

    private sealed class CountContourPoints : FontFuncs
    {
        public int Calls;

        public override bool GetGlyphContourPoint(Font font, uint glyph, uint pointIndex, out int x, out int y)
        {
            Calls++;
            x = y = 0;
            return true;
        }
    }

    [Fact]
    public void test_shape_kerx_control_point_actions_are_charged()
    {
        byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x02];
        byte[] cmap =
        [
            0, 0, 0, 1, 0, 3, 0, 10, 0, 0, 0, 12,
            0, 12, 0, 0, 0, 0, 0, 28, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, (byte)'a', 0, 0, 0, (byte)'a', 0, 0, 0, 1,
        ];
        byte[] kerx =
        [
            0, 2, 0, 0, 0, 0, 0, 1,
            0, 0, 0, 82, 0, 0, 0, 4, 0, 0, 0, 0,
            0, 0, 0, 5, 0, 0, 0, 20, 0, 0, 0, 28, 0, 0, 0, 48,
            0, 0, 0, 66,
            0, 8, 0, 1, 0, 1, 0, 4,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 2,
            0, 0, 0x00, 0, 0xFF, 0xFF,
            0, 1, 0xC0, 0, 0xFF, 0xFF,
            0, 1, 0x40, 0, 0, 0,
            0, 0, 0, 0,
        ];
        Face face = BuildFace(("maxp", maxp), ("cmap", cmap), ("kerx", kerx));
        var parent = new Font(face);
        Font font = Font.CreateSubFont(parent);
        var funcs = new CountContourPoints();
        font.SetFuncs(funcs);

        Buffer buffer = Utf8("aa");
        buffer.GuessSegmentProperties();
        Shaper.ShapeFull(font, buffer, [], s_ot);

        /* 131074 before the budget was charged. */
        Assert.InRange(funcs.Calls, 2, 2048);
    }

    private static Face CreateMorxLoopFace()
    {
        byte[] maxp = [0x00, 0x00, 0x50, 0x00, 0x00, 0x03];
        byte[] cmap =
        [
            0, 0, 0, 1, 0, 3, 0, 10, 0, 0, 0, 12,
            0, 12, 0, 0, 0, 0, 0, 28, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, (byte)'a', 0, 0, 0, (byte)'b', 0, 0, 0, 1,
        ];
        byte[] morx =
        [
            0, 2, 0, 0, 0, 0, 0, 1,
            0, 0, 0, 1, 0, 0, 0, 104, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, 88, 0x20, 0, 0, 1, 0, 0, 0, 1,
            0, 0, 0, 5, 0, 0, 0, 20, 0, 0, 0, 28, 0, 0, 0, 48,
            0, 0, 0, 64,
            0, 8, 0, 1, 0, 1, 0, 4,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0x00, 0, 0xFF, 0xFF, 0xFF, 0xFF,
            0, 0, 0x40, 0, 0xFF, 0xFF, 0, 0,
            0, 0, 0, 4,
            0, 8, 0, 1, 0, 1, 0, 1,
        ];
        return BuildFace(("maxp", maxp), ("cmap", cmap), ("morx", morx));
    }

    [Fact]
    public void test_shape_aat_loop_budget()
    {
        var font = new Font(CreateMorxLoopFace());

        Buffer buffer = Utf8("b");
        buffer.GuessSegmentProperties();
        Shaper.ShapeFull(font, buffer, [], s_ot);
        Assert.True(buffer.Ok);
        Assert.Equal(1, buffer.Length);

        buffer = Utf8("ab");
        buffer.GuessSegmentProperties();
        Shaper.ShapeFull(font, buffer, [], s_ot);
        Assert.False(buffer.Ok);
        /* The glyphs are kept. */
        Assert.Equal(2, buffer.Length);
    }

    // test_shape_harfrust_budget: n/a, HarfBuzz.Net has no HarfRust shaper (upstream skips it too without one).

    private static Face CreateAliasedLookupsFace(int lookupCount)
    {
        int total = 2 + lookupCount;
        int featureLen = 2 + 6 + 4 + 2 * total;
        int multipleLen = 8 + 8 + 6 + 2 + 2 * 255;
        int lookupListLen = 2 + 2 * total + 20 + multipleLen;
        int gsubLen = 10 + 20 + featureLen + lookupListLen;
        byte[] gsub = new byte[gsubLen];
        int p = 0;
        void put16(int at, int v)
        {
            gsub[at] = (byte)(v >> 8);
            gsub[at + 1] = (byte)v;
        }
        void tag(int at, string t)
        {
            for (int k = 0; k < 4; k++)
            {
                gsub[at + k] = (byte)t[k];
            }
        }

        /* Header */
        put16(p, 1);
        put16(p + 4, 10);
        put16(p + 6, 10 + 20);
        put16(p + 8, 10 + 20 + featureLen);
        p += 10;
        /* ScriptList: 'DFLT' with a default LangSys using feature 0 */
        put16(p, 1);
        tag(p + 2, "DFLT");
        put16(p + 6, 8);
        put16(p + 8, 4);
        put16(p + 10, 0);
        put16(p + 12, 0);
        put16(p + 14, 0xFFFF);
        put16(p + 16, 1);
        put16(p + 18, 0);
        p += 20;
        /* FeatureList: 'ccmp' listing every lookup */
        put16(p, 1);
        tag(p + 2, "ccmp");
        put16(p + 6, 8);
        put16(p + 8, 0);
        put16(p + 10, total);
        for (int i = 0; i < total; i++)
        {
            put16(p + 12 + 2 * i, i);
        }
        p += featureLen;
        /* LookupList: lookups 0 and 1 point at the multiple substitution, the others at the single substitution. */
        int singleOffset = 2 + 2 * total;
        int multipleOffset = singleOffset + 20;
        put16(p, total);
        for (int i = 0; i < total; i++)
        {
            put16(p + 2 + 2 * i, i < 2 ? multipleOffset : singleOffset);
        }
        p += singleOffset;
        put16(p, 1);
        put16(p + 2, 0);
        put16(p + 4, 1);
        put16(p + 6, 8);
        put16(p + 8, 1);
        put16(p + 10, 6);
        put16(p + 12, 0);
        put16(p + 14, 1);
        put16(p + 16, 1);
        put16(p + 18, 1);
        p += 20;
        put16(p, 2);
        put16(p + 2, 0);
        put16(p + 4, 1);
        put16(p + 6, 8);
        put16(p + 8, 1);
        put16(p + 10, 8);
        put16(p + 12, 1);
        put16(p + 14, 14);
        put16(p + 16, 1);
        put16(p + 18, 1);
        put16(p + 20, 1);
        put16(p + 22, 255);
        for (int i = 0; i < 255; i++)
        {
            put16(p + 24 + 2 * i, 1);
        }

        byte[] cmap =
        [
            0, 0, 0, 1, 0, 3, 0, 10, 0, 0, 0, 12,
            0, 12, 0, 0, 0, 0, 0, 28, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, (byte)'a', 0, 0, 0, (byte)'a', 0, 0, 0, 1,
        ];
        Face face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable(Tag.Create("GSUB"), gsub));
        Assert.True(face.BuilderAddTable(Tag.Create("cmap"), cmap));
        face.SetGlyphCount(2);
        return face;
    }

    [Fact]
    public void test_shape_lookup_budget()
    {
        var font = new Font(CreateAliasedLookupsFace(4));
        var buffer = new Buffer { ContentType = ContentType.Unicode };
        buffer.Add('a', 0);
        buffer.GuessSegmentProperties();
        Shaper.ShapeFull(font, buffer, [], s_ot);
        Assert.True(buffer.Ok);
        Assert.Equal(65025, buffer.Length);

        font = new Font(CreateAliasedLookupsFace(2000));
        buffer = new Buffer { ContentType = ContentType.Unicode };
        buffer.Add('a', 0);
        buffer.GuessSegmentProperties();
        Shaper.ShapeFull(font, buffer, [], s_ot);
        Assert.False(buffer.Ok);
        /* The glyphs made so far are kept. */
        Assert.Equal(65025, buffer.Length);
    }

    [Fact]
    public void test_shape_complex_font_budget()
    {
        var font = new Font(ApiFonts.Face("fonts/Duployan-Regular.dist.otf"));
        var buffer = new Buffer();
        uint[] text =
        [
            0x1BC47, 0x1BC23, 0x20, 0x1BC02, 0x1BC46, 0x20, 0x1BC06,
            0x1BC44, 0x1BC09, 0x1BC05, 0x1BC0B, 0x1BC41, 0x1BC04, 0x1BC03,
        ];
        buffer.AddCodepoints(text);
        buffer.GuessSegmentProperties();
        Assert.True(Shaper.ShapeFull(font, buffer, [], s_ot));
        Assert.True(buffer.Ok);
    }

    [Fact]
    public void test_shape_large_work_budget()
    {
        var font = new Font(ApiFonts.Face("fonts/Roboto-Regular.abc.ttf"));
        var buffer = new Buffer { ContentType = ContentType.Unicode };
        for (uint i = 0; i < 70000; i++)
        {
            buffer.Add('a', i);
        }
        buffer.GuessSegmentProperties();
        Assert.True(Shaper.ShapeFull(font, buffer, [], s_ot));
        Assert.True(buffer.Ok);
        Assert.Equal(70000, buffer.Length);
    }

    [Fact]
    public void test_shape_list()
    {
        ReadOnlySpan<string> shapers = Shaper.ListShapers();
        Assert.True(shapers.Length > 1);
        Assert.Equal("fallback", shapers[^1]);
    }

    [Fact]
    public void test_shape_cursive_anchor_overflow()
    {
        var font = new Font(ApiFonts.Face("fonts/NotoNastaliqUrdu-Regular.ttf"));
        /* At this scale the cursive anchors do not fit in hb_position_t; they have to saturate. */
        font.SetScale(int.MaxValue, int.MaxValue);
        Buffer buffer = Utf8("\u0633\u0644\u0627\u0645");
        buffer.GuessSegmentProperties();
        buffer.Direction = Direction.LeftToRight;
        Shaper.Shape(font, buffer);
        Assert.True(buffer.Length > 0);
        foreach (GlyphPosition p in buffer.GlyphPositions)
        {
            Assert.True(p.XAdvance >= 0);
        }
    }
}
