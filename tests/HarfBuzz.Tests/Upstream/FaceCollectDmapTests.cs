// 15.2's cmap_accelerator_t collect functions: the face-level collections are the union of cmap and DMAP,
// with DMAP's mappings winning (the tables of upstream's test_subset_DMAP).
namespace HarfBuzz.Tests.Upstream;

public sealed class FaceCollectDmapTests
{
    private static readonly byte[] s_cmap =
    [
        0, 0, 0, 2,
        0, 3, 0, 10, 0, 0, 0, 20,
        0, 0, 0, 5, 0, 0, 0, 48,
        0, 12, 0, 0, 0, 0, 0, 28,
        0, 0, 0, 0, 0, 0, 0, 1,
        0, 0, 0, (byte)'A', 0, 0, 0, (byte)'B', 0, 0, 0, 1,
        0, 14, 0, 0, 0, 40, 0, 0, 0, 1,
        0, 0xFE, 0x0F, 0, 0, 0, 0, 0, 0, 0, 21,
        0, 0, 0, 3,
        0, 0, (byte)'A', 0, 3,
        0, 0, (byte)'B', 0, 3,
        0, 0, (byte)'C', 0, 3,
    ];

    private static readonly byte[] s_dmap =
    [
        0, 0, 0, 2,
        0, 3, 0, 10, 0, 0, 0, 20,
        0, 0, 0, 5, 0, 0, 0, 60,
        0, 12, 0, 0, 0, 0, 0, 40,
        0, 0, 0, 0, 0, 0, 0, 2,
        0, 0, 0, (byte)'A', 0, 0, 0, (byte)'A', 0, 0, 0, 4,
        0, 0, 0, (byte)'C', 0, 0, 0, (byte)'C', 0, 0, 0, 5,
        0, 14, 0, 0, 0, 38, 0, 0, 0, 1,
        0, 0xFE, 0x0F, 0, 0, 0, 21, 0, 0, 0, 29,
        0, 0, 0, 1, 0, 0, (byte)'B', 0,
        0, 0, 0, 1, 0, 0, (byte)'A', 0, 6,
    ];

    private static Face Build(bool dmap)
    {
        Face face = Face.CreateBuilder();
        face.BuilderAddTable("cmap", s_cmap);
        if (dmap)
        {
            face.BuilderAddTable("DMAP", s_dmap);
        }
        face.BuilderAddTable("maxp", new byte[] { 0, 0, 0x50, 0, 0, 7 });
        return new Face(face.ReferenceBlob());
    }

    [Fact]
    public void CollectionsUnionTheDmap()
    {
        Face face = Build(dmap: true);
        var unicodes = new Set();
        face.CollectUnicodes(unicodes);
        Assert.Equal(['A', 'B', 'C'], unicodes);

        var mapping = new Map();
        var mapped = new Set();
        face.CollectNominalGlyphMapping(mapping, mapped);
        Assert.Equal(['A', 'B', 'C'], mapped);
        Assert.Equal(4u, mapping.Get('A'));
        Assert.Equal(2u, mapping.Get('B'));
        Assert.Equal(5u, mapping.Get('C'));

        var selectors = new Set();
        face.CollectVariationSelectors(selectors);
        Assert.Equal([0xFE0Fu], selectors);
        var vs = new Set();
        face.CollectVariationUnicodes(0xFE0F, vs);
        Assert.Equal(['A', 'B', 'C'], vs);

        Face plain = Build(dmap: false);
        unicodes.Clear();
        plain.CollectUnicodes(unicodes);
        Assert.Equal(['A', 'B'], unicodes);
    }
}
