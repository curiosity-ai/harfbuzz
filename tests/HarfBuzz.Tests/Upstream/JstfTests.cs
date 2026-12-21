// Port of src/test-jstf.cc (JSTF 1.1 scriptList2, the beyond-64k script list; JSTF 1.0 is covered by
// test_ot_layout_get_extender_glyphs). get_script_count/get_lang_sys_count are internal there; here the
// sanitized table's length and the extender getter stand in for them.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.Tests.Upstream;

public sealed class JstfTests
{
    private static readonly byte[] s_data =
    [
        0, 1, 0, 1,                                 // version 1.1
        0, 0,                                       // JstfScriptRecord count
        0, 1,                                       // JstfScriptRecord2 count
        (byte)'a', (byte)'r', (byte)'a', (byte)'b', 0, 0, 0, 16, // JstfScriptRecord2
        0, 0, 0, 10,                                // ExtenderGlyph2 offset
        0, 0, 0, 0,                                 // default JstfLangSys offset
        0, 0,                                       // JstfLangSysRecord count
        0, 1, 1, 0, 1,                              // ExtenderGlyph2
    ];

    private static Face CreateFace(int length)
    {
        Face face = Face.CreateBuilder();
        Assert.True(face.BuilderAddTable("JSTF", s_data.AsSpan(0, length).ToArray()));
        return face;
    }

    [Fact]
    public void test_jstf_script_list2()
    {
        Face face = CreateFace(s_data.Length);
        ReadOnlySpan<byte> jstf = BaseJstfTables.Get(face).Jstf.Span;
        Assert.NotEqual(0, jstf.Length);
        Assert.NotEqual(0, BaseTable.JstfExtenders(jstf, Tag.Create("arab").Value, out _));
        Assert.Equal(0, OtLayoutInfo.GetExtenderGlyphs(face, Script.Brahmi, Language.Invalid, 0, [], out _));
        Assert.Equal(1, OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 0, [], out _));
        uint[] buffer = [uint.MaxValue, uint.MaxValue];
        OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 0, buffer, out int count);
        Assert.Equal(1, count);
        Assert.Equal(0x10001u, buffer[0]);
        Assert.Equal(uint.MaxValue, buffer[1]);
    }

    [Fact]
    public void test_jstf_script_list2_truncated()
    {
        Face face = CreateFace(s_data.Length - 1);
        Assert.Equal(0, BaseJstfTables.Get(face).Jstf.Length);
    }
}
