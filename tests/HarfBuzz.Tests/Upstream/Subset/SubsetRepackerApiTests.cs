// Port of test/api/test-subset-repacker.c: hb_subset_serialize_or_fail.
using HarfBuzz.Subset;
using Xunit;
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream.Subset;

public sealed class SubsetRepackerApiTests
{
    private static readonly byte[] TestGsubData = [0, 1, 0, 0, 0, 10, 0, 30, 0, 44, 0, 1, 108, 97, 116, 110, 0, 8, 0, 4, 0, 0, 0, 0, 255, 255, 0, 1, 0, 0, 0, 1, 116, 101, 115, 116, 0, 8, 0, 0, 0, 1, 0, 1, 0, 2, 0, 42, 0, 6, 0, 5, 0, 0, 0, 1, 0, 8, 0, 1, 0, 8, 0, 1, 0, 14, 0, 1, 0, 1, 0, 1, 0, 1, 0, 4, 0, 2, 0, 1, 0, 2, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 8, 0, 1, 0, 6, 0, 1, 0, 1, 0, 1, 0, 2];

    private static SubsetSerializeObject Obj(int head, int tail, SubsetSerializeLink[] links) =>
        new() { Data = TestGsubData.AsSpan(head, tail - head).ToArray(), RealLinks = links };

    [Fact]
    public void test_hb_repack_with_cy_struct()
    {
        SubsetSerializeObject[] objs =
        [
            Obj(100, 106, []),
            Obj(94, 100, [new(2, 2, 1)]),
            Obj(86, 94, [new(2, 6, 2)]),
            Obj(76, 86, []),
            Obj(72, 76, [new(2, 2, 4)]),
            Obj(66, 72, []),
            Obj(58, 66, [new(2, 6, 5), new(2, 2, 6)]),
            Obj(50, 58, [new(2, 6, 7)]),
            Obj(44, 50, [new(2, 2, 3), new(2, 4, 8)]),
            Obj(38, 44, []),
            Obj(30, 38, [new(2, 6, 10)]),
            Obj(22, 30, []),
            Obj(18, 22, [new(2, 0, 12)]),
            Obj(10, 18, [new(2, 6, 13)]),
            Obj(0, 10, [new(2, 8, 9), new(2, 6, 11), new(2, 4, 14)]),
        ];
        byte[]? result = SubsetSerialize.SerializeOrFail(default, objs);

        Face face_expected = hb_test_open_font_file("fonts/repacker_expected.otf");
        byte[] expected = face_expected.Table(Tag.Create("GSUB").Value).ToArray();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void test_hb_repack_total_size_overflow()
    {
        // The objects add up to 4GiB + 16KiB while every offset still fits in 32 bits. All objects share the same
        // storage to keep memory use low.
        const int num_children = 4096;
        const int child_size = 1 << 20;
        byte[] data = new byte[child_size];
        SubsetSerializeObject[] objs = new SubsetSerializeObject[num_children + 1];
        SubsetSerializeLink[] links = new SubsetSerializeLink[num_children];
        for (int i = 0; i < num_children; i++)
        {
            objs[i] = new() { Data = data };
            links[i] = new(4, (uint)(i * 4), (uint)(i + 1));
        }
        objs[num_children] = new() { Data = data.AsMemory(0, num_children * 4), RealLinks = links };
        Assert.Null(SubsetSerialize.SerializeOrFail(default, objs));
    }
}
