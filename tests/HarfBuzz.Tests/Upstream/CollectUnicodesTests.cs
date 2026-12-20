// Port of test/api/test-collect-unicodes.c.
using System.Buffers.Binary;
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class CollectUnicodesTests
{
    private static byte[] B(params int[] v) => [.. v.Select(x => (byte)x)];

    private static Face Builder(params (string Tag, byte[] Data)[] tables)
    {
        Face face = Face.CreateBuilder();
        foreach ((string tag, byte[] data) in tables)
        {
            face.BuilderAddTable(tag, data);
        }
        return face;
    }

    private static void AssertNext(Set set, params uint[] expected)
    {
        uint cp = Set.Invalid;
        foreach (uint e in expected)
        {
            Assert.True(set.Next(ref cp));
            Assert.Equal(e, cp);
        }
    }

    [Fact]
    public void test_collect_unicodes_format4()
    {
        var codepoints = new Set();
        Face("fonts/Roboto-Regular.abc.format4.ttf").CollectUnicodes(codepoints);
        Assert.Equal([0x61u, 0x62, 0x63], codepoints);
    }

    [Fact]
    public void test_collect_unicodes_format4_with_range_offsets_and_deltas()
    {
        Face face = Builder(("cmap", B(
            0, 0, 0, 1, 0, 0, 0, 3, 0, 0, 0, 12,
            0, 4, 0, 44, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0,
            0, 73, 0, 0, 0, 70, 0, 5, 0, 2,
            0, 8, 0, 5, 0, 0, 0, 12)));
        var codepoints = new Set();
        face.CollectUnicodes(codepoints);
        Assert.Equal([70u, 71, 73], codepoints);

        codepoints.Clear();
        var mapping = new Map();
        face.CollectNominalGlyphMapping(mapping, codepoints);
        Assert.Equal(8u + 5, mapping.Get(70));
        Assert.Equal(5u + 5, mapping.Get(71));
        Assert.False(mapping.Has(72));
        Assert.Equal(12u + 5, mapping.Get(73));
    }

    [Fact]
    public void test_collect_unicodes_format4_overlapping_segments()
    {
        Face face = Builder(("cmap", B(
            0, 0, 0, 1, 0, 0, 0, 3, 0, 0, 0, 12,
            0, 4, 0, 48, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0,
            0, 0x45, 0, 0x47, 0, 0x47, -1, -1, 0, 0,
            0, 0x41, 0, 0x43, 0, 0x40, -1, -1,
            0, 0, 1, 0, 2, 0, 0, 1,
            0, 0, 0, 0, 0, 0, 0, 0)));
        var codepoints = new Set();
        face.CollectUnicodes(codepoints);
        Assert.Equal(7u, codepoints.Population);
        Assert.Equal(0x41u, codepoints.Min);
        Assert.Equal(0x47u, codepoints.Max);

        codepoints.Clear();
        var mapping = new Map();
        face.CollectNominalGlyphMapping(mapping, codepoints);
        Assert.Equal(7u, codepoints.Population);
        Assert.Equal(7, mapping.Population);
        for (uint cp = 0x41; cp <= 0x45; cp++)
        {
            Assert.Equal(cp, mapping.Get(cp));
        }
        Assert.Equal(0x146u, mapping.Get(0x46));
        Assert.Equal(0x147u, mapping.Get(0x47));
    }

    [Fact]
    public void test_collect_unicodes_format12_notdef()
    {
        var codepoints = new Set();
        Face("fonts/cmunrm.otf").CollectUnicodes(codepoints);
        AssertNext(codepoints, 0x20, 0x21, 0x22);
    }

    [Fact]
    public void test_collect_unicodes_format12()
    {
        var codepoints = new Set();
        Face("fonts/Roboto-Regular.abc.format12.ttf").CollectUnicodes(codepoints);
        Assert.Equal([0x61u, 0x62, 0x63], codepoints);
    }

    private static Face LongSegmentedCmap(int format, int numGlyphs) => Builder(
        ("cmap", B(0, 0, 0, 1, 0, 3, 0, 10, 0, 0, 0, 12, 0, format, 0, 0, 0, 0, 0, 28, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 0, 0, 0x41, 0, 0, 0, 0x45, 0, 0, 0, 1)),
        ("maxp", B(0, 0, 0x50, 0, 0, numGlyphs)));

    [Fact]
    public void test_collect_unicodes_format12_clamped()
    {
        Face face = LongSegmentedCmap(12, 3);
        var codepoints = new Set();
        face.CollectUnicodes(codepoints);
        Assert.Equal([0x41u, 0x42], codepoints);
        codepoints.Clear();
        var mapping = new Map();
        face.CollectNominalGlyphMapping(mapping, codepoints);
        Assert.Equal(2u, codepoints.Population);
        Assert.Equal(2, mapping.Population);
        Assert.Equal(1u, mapping.Get(0x41));
        Assert.Equal(2u, mapping.Get(0x42));
    }

    [Fact]
    public void test_collect_unicodes_format13()
    {
        Face face = LongSegmentedCmap(13, 2);
        var codepoints = new Set();
        face.CollectUnicodes(codepoints);
        Assert.Equal(5u, codepoints.Population);
        Assert.Equal(0x41u, codepoints.Min);
        Assert.Equal(0x45u, codepoints.Max);
        codepoints.Clear();
        var mapping = new Map();
        face.CollectNominalGlyphMapping(mapping, codepoints);
        Assert.Equal(5u, codepoints.Population);
        Assert.Equal(5, mapping.Population);
        for (uint u = 0x41; u <= 0x45; u++)
        {
            Assert.Equal(1u, mapping.Get(u));
        }
    }

    private static Face LongSegmentedGroups(int format, int numGlyphs, (uint Start, uint End, uint Glyph)[] groups)
    {
        int subtableLength = 16 + (12 * groups.Length);
        byte[] data = new byte[12 + subtableLength];
        data[3] = 1;
        data[5] = 3;
        data[7] = 10;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), 12);
        data[13] = (byte)format;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(16), (uint)subtableLength);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(24), (uint)groups.Length);
        for (int i = 0; i < groups.Length; i++)
        {
            Span<byte> g = data.AsSpan(28 + (12 * i));
            BinaryPrimitives.WriteUInt32BigEndian(g, groups[i].Start);
            BinaryPrimitives.WriteUInt32BigEndian(g[4..], groups[i].End);
            BinaryPrimitives.WriteUInt32BigEndian(g[8..], groups[i].Glyph);
        }
        return Builder(("cmap", data), ("maxp", B(0, 0, 0x50, 0, numGlyphs >> 8, numGlyphs & 0xFF)));
    }

    [Fact]
    public void test_collect_unicodes_long_segmented_overlapping()
    {
        Face face = LongSegmentedGroups(12, 64,
        [
            (0x20, 0x29, 0),
            (0x25, 0x30, 1),
            (0x50, 0x90, 60),
            (0x10, 0x60, 1),
            (0x10FFF0, 0xFFFFFFFF, 1),
        ]);
        var codepoints = new Set();
        face.CollectUnicodes(codepoints);
        uint first = Set.Invalid, last = Set.Invalid;
        Assert.True(codepoints.NextRange(ref first, ref last));
        Assert.Equal((0x21u, 0x30u), (first, last));
        Assert.True(codepoints.NextRange(ref first, ref last));
        Assert.Equal((0x50u, 0x53u), (first, last));
        Assert.True(codepoints.NextRange(ref first, ref last));
        Assert.Equal((0x10FFF0u, 0x10FFFFu), (first, last));
        Assert.False(codepoints.NextRange(ref first, ref last));

        // Format 13: repeated full-Unicode groups stop after the first.
        face = LongSegmentedGroups(13, 2, [.. Enumerable.Repeat((0u, 0x10FFFFu, 1u), 1000)]);
        codepoints = new Set();
        face.CollectUnicodes(codepoints);
        Assert.Equal(0x110000u, codepoints.Population);
    }

    [Fact]
    public void test_collect_unicodes()
    {
        Face face = Face("fonts/Roboto-Regular.abc.ttf");
        var codepoints = new Set();
        var codepoints2 = new Set();
        var mapping = new Map();
        face.CollectUnicodes(codepoints);
        face.CollectNominalGlyphMapping(mapping, codepoints2);
        Assert.True(codepoints.IsEqual(codepoints2));
        Assert.Equal(3u, codepoints.Population);
        Assert.Equal(3, mapping.Population);
        foreach (uint cp in codepoints)
        {
            Assert.True(mapping.Has(cp));
        }
        Assert.Equal([0x61u, 0x62, 0x63], codepoints);
    }
}
