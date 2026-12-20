// Port of test/api/test-ot-meta.c.
using System.Text;
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class OtMetaTests
{
    [Fact]
    public void test_ot_meta_get_entries()
    {
        Face face = Face("fonts/meta.ttf");
        var entries = new OtMetaTag[2];
        Assert.Equal(5, OtMeta.GetEntryTags(face, 0, entries, out int count));
        Assert.Equal(2, count);
        Assert.Equal((OtMetaTag)T("appl"), entries[0]);
        Assert.Equal((OtMetaTag)T("bild"), entries[1]);

        Assert.Equal(5, OtMeta.GetEntryTags(face, 2, entries.AsSpan(0, 1), out count));
        Assert.Equal(1, count);
        Assert.Equal((OtMetaTag)T("dlng"), entries[0]);

        Assert.Equal(5, OtMeta.GetEntryTags(face, 4, entries, out count));
        Assert.Equal(1, count);
        Assert.Equal((OtMetaTag)T("slng"), entries[0]);
    }

    [Fact]
    public void test_ot_meta_reference_entry()
    {
        Face face = Face("fonts/meta.ttf");
        ReadOnlyMemory<byte> dlng = OtMeta.ReferenceEntry(face, OtMetaTag.DesignLanguages);
        Assert.Equal("ar,de,fa", Encoding.ASCII.GetString(dlng.Span));
        Assert.Equal(12, OtMeta.ReferenceEntry(face, (OtMetaTag)T("fslf")).Length);
        Assert.Equal(0, OtMeta.ReferenceEntry(face, (OtMetaTag)T("nacl")).Length);
        Assert.Equal("ar,de,en,fa", Encoding.ASCII.GetString(OtMeta.ReferenceEntry(face, OtMetaTag.SupportedLanguages).Span));
    }
}
