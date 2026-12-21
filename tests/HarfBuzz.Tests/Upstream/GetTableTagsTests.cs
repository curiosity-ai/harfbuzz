// Port of test/api/test-get-table-tags.c (the FreeType and CoreText variants are n/a: no native integrations).
using System.Buffers.Binary;
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class GetTableTagsTests
{
    private static void CheckTags(Face face)
    {
        Assert.Equal(15, face.GetTableTags(2, [], out _));
        var tags = new Tag[3];
        Assert.Equal(15, face.GetTableTags(2, tags, out int count));
        Assert.Equal(3, count);
        Assert.Equal([Tag.Create("cvt "), Tag.Create("fpgm"), Tag.Create("gasp")], tags);
        Assert.Equal(15, face.GetTableTags(14, tags, out count));
        Assert.Equal(1, count);
        Assert.Equal(Tag.Create("prep"), tags[0]);
        var rest = new Tag[15];
        Assert.Equal(15, face.GetTableTags(2, rest, out count));
        Assert.Equal(13, count);
        Assert.Equal(Tag.Create("cvt "), rest[0]);
        Assert.Equal(Tag.Create("prep"), rest[12]);
    }

    [Fact]
    public void test_get_table_tags_default() => CheckTags(Face("fonts/Roboto-Regular.abc.ttf"));

    [Fact]
    public void test_get_table_tags_builder()
    {
        Face source = Face("fonts/Roboto-Regular.abc.ttf");
        Face face = Face.CreateBuilder();
        var tags = new Tag[4];
        int total = source.GetTableTags(0, [], out _);
        for (int start = 0; start < total; start += tags.Length)
        {
            Assert.Equal(total, source.GetTableTags(start, tags, out int count));
            for (int i = 0; i < count; i++)
            {
                face.BuilderAddTable(tags[i], source.ReferenceTable(tags[i]));
            }
        }
        CheckTags(face);
    }

    [Fact]
    public void test_get_table_tags_builder_limit()
    {
        Face face = Face.CreateBuilder();
        ReadOnlyMemory<byte> blob = "test"u8.ToArray();
        for (uint i = 1; i <= 0xFFFF; i++)
        {
            Assert.True(face.BuilderAddTable(new Tag(i), blob));
        }
        Assert.False(face.BuilderAddTable(new Tag(0x10000), blob));
        Assert.True(face.BuilderAddTable(new Tag(1), blob));
        Assert.Equal(0xFFFF, face.GetTableTags(0, [], out _));
        Assert.Equal(12 + (0xFFFF * (16 + 4)), face.ReferenceBlob().Length);
    }

    [Fact]
    public void test_get_table_tags_builder_unsorted()
    {
        string[] added = ["maxp", "GSUB", "head", "zzzz", "head", "cmap", "GDEF"];
        Tag[] expected = [Tag.Create("GDEF"), Tag.Create("GSUB"), Tag.Create("cmap"), Tag.Create("head"), Tag.Create("maxp"), Tag.Create("zzzz")];
        Face face = Face.CreateBuilder();
        foreach (string tag in added)
        {
            Assert.True(face.BuilderAddTable(tag, "test"u8.ToArray()));
        }
        Assert.Equal(expected.Length, face.GetTableTags(0, [], out _));
        var tags = new Tag[4];
        int offset = 0;
        while (face.GetTableTags(offset, tags, out int count) >= 0 && count != 0)
        {
            Assert.True(offset + count <= expected.Length);
            Assert.Equal(expected.AsSpan(offset, count), tags.AsSpan(0, count));
            offset += count;
        }
        Assert.Equal(expected.Length, offset);
    }

    [Fact]
    public void test_get_table_tags_dfont()
    {
        const int numTypes = 0x10000, numTables = 0xFFFF, dataOffset = 0x100, sfntOffset = dataOffset + 4;
        const int maxpOffset = 12 + (16 * numTables), sfntLength = maxpOffset + 6, mapOffset = sfntOffset + sfntLength;
        const int typeListOffset = mapOffset + 28, length = typeListOffset + 2 + (8 * numTypes);
        byte[] maxp = [0, 0, 0x50, 0, 0, 1];
        byte[] data = new byte[length];
        void U16(int at, uint v) => BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(at), (ushort)v);
        void U32(int at, uint v) => BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(at), v);
        U32(0, dataOffset);
        U32(4, mapOffset);
        U32(8, 4 + sfntLength);
        U32(12, length - mapOffset);
        U32(dataOffset, sfntLength);
        U32(sfntOffset, 0x00010000);
        U16(sfntOffset + 4, numTables);
        for (uint i = 0; i < numTables - 1; i++)
        {
            U32(sfntOffset + 12 + (16 * (int)i), 0x61000000 + i);
        }
        int maxpRecord = sfntOffset + 12 + (16 * (numTables - 1));
        U32(maxpRecord, Tag.Create("maxp").Value);
        U32(maxpRecord + 8, maxpOffset);
        U32(maxpRecord + 12, (uint)maxp.Length);
        maxp.CopyTo(data, sfntOffset + maxpOffset);
        U16(mapOffset + 24, typeListOffset - mapOffset);
        U16(typeListOffset, numTypes - 1);
        int sfntType = typeListOffset + 2 + (8 * (numTypes - 1));
        U32(sfntType, Tag.Create("sfnt").Value);
        U16(sfntType + 4, 0);
        U16(sfntType + 6, 2);

        Assert.Equal(1, HarfBuzz.Face.Count(data));
        Assert.Equal(0, new Face(data, 1).GetTableTags(0, [], out _));
        var face = new Face(data, 0);
        Assert.Equal(numTables, face.GetTableTags(0, [], out _));
        var tags = new Tag[32];
        int offset = 0;
        while (face.GetTableTags(offset, tags, out int count) >= 0 && count != 0)
        {
            for (int i = 0; i < count; i++)
            {
                ReadOnlyMemory<byte> table = face.ReferenceTable(tags[i]);
                if (offset + i < numTables - 1)
                {
                    Assert.Equal(new Tag(0x61000000 + (uint)(offset + i)), tags[i]);
                    Assert.Equal(0, table.Length);
                }
                else
                {
                    Assert.Equal(Tag.Create("maxp"), tags[i]);
                    Assert.Equal(maxp, table.ToArray());
                }
            }
            offset += count;
        }
        Assert.Equal(numTables, offset);
        Assert.Equal(1, face.GlyphCount);
    }
}
