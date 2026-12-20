// Port of test/api/test-unicode.c: the default Unicode functions' properties, script round trip and
// normalization. HarfBuzz.Net's Unicode functions are static (UnicodeFuncs), so the hb_unicode_funcs_t object
// tests (nil/empty funcs, chain-up, setters, subclassing, user data) and the glib/ICU flavors do not apply.
// The test data is generated from the upstream file.
using HarfBuzz.Unicode;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class UnicodeTests
{
    private static readonly (uint Unicode, uint Value)[] CombiningClassTests =
    [
        (0x0020, 0),
        (0x0334, 1),
        (0x093C, 7),
        (0x3099, 8),
        (0x094D, 9),
        (0x05B0, 10),
        (0x05B1, 11),
        (0x05B2, 12),
        (0x05B3, 13),
        (0x05B4, 14),
        (0x05B5, 15),
        (0x05B6, 16),
        (0x05B7, 17),
        (0x05B8, 18),
        (0x05B9, 19),
        (0x05BB, 20),
        (0x05BC, 21),
        (0x05BD, 22),
        (0x05BF, 23),
        (0x05C1, 24),
        (0x05C2, 25),
        (0xFB1E, 26),
        (0x064B, 27),
        (0x064C, 28),
        (0x064D, 29),
        (0x05AE, 228),
        (0x0300, 230),
        (0x302C, 232),
        (0x0362, 233),
        (0x0360, 234),
        (0x0345, 240),
        (0x111111, 0),
    ];

    private static readonly (uint Unicode, uint Value)[] CombiningClassTestsMore =
    [
        (0x1DCD, 234),
        (0xA8E0, 230),
        (0x135D, 230),
        (0xA674, 230),
        (0x1AB0, 230),
        (0xA69E, 230),
        (0x1E000, 230),
        (0x1DF6, 232),
        (0x07FD, 220),
        (0x0EBA, 9),
        (0x1ABF, 220),
        (0x1DFA, 218),
        (0x10EFD, 220),
        (0x0897, 230),
        (0x1ACF, 230),
        (0x111111, 0),
    ];

    private static readonly (uint Unicode, uint Value)[] GeneralCategoryTests =
    [
        (0x000D, 0),
        (0x200E, 1),
        (0x0378, 2),
        (0xE000, 3),
        (0xD800, 4),
        (0x0061, 5),
        (0x02B0, 6),
        (0x3400, 7),
        (0x01C5, 8),
        (0xFF21, 9),
        (0x0903, 10),
        (0x20DD, 11),
        (0xA806, 12),
        (0xFF10, 13),
        (0x16EE, 14),
        (0x17F0, 15),
        (0x005F, 16),
        (0x058A, 17),
        (0x0F3B, 18),
        (0x2019, 19),
        (0x2018, 20),
        (0x2016, 21),
        (0x0F3A, 22),
        (0x20A0, 23),
        (0x309B, 24),
        (0xFB29, 25),
        (0x00A6, 26),
        (0x2028, 27),
        (0x2029, 28),
        (0x202F, 29),
        (0x111111, 2),
    ];

    private static readonly (uint Unicode, uint Value)[] GeneralCategoryTestsMore =
    [
        (0x1F131, 26),
        (0x0620, 7),
        (0x058F, 23),
        (0x20BA, 23),
        (0x061C, 1),
        (0x058D, 26),
        (0x08E3, 12),
        (0x08D4, 12),
        (0x09FD, 21),
        (0x0560, 5),
        (0x0C77, 21),
        (0x32FF, 26),
        (0x08BE, 7),
        (0x20C0, 23),
        (0x0CF3, 10),
        (0x31EF, 26),
        (0x10D6E, 17),
        (0x11DE0, 13),
        (0x111111, 2),
    ];

    private static readonly (uint Unicode, uint Value)[] MirroringTests =
    [
        (0x0020, 0x0020),
        (0x0041, 0x0041),
        (0x00F0, 0x00F0),
        (0x27CC, 0x27CC),
        (0xE01EF, 0xE01EF),
        (0x1D7C3, 0x1D7C3),
        (0x100000, 0x100000),
        (0x0029, 0x0028),
        (0x0028, 0x0029),
        (0x003E, 0x003C),
        (0x003C, 0x003E),
        (0x005D, 0x005B),
        (0x005B, 0x005D),
        (0x007D, 0x007B),
        (0x007B, 0x007D),
        (0x00BB, 0x00AB),
        (0x00AB, 0x00BB),
        (0x226B, 0x226A),
        (0x226A, 0x226B),
        (0x22F1, 0x22F0),
        (0x22F0, 0x22F1),
        (0xFF60, 0xFF5F),
        (0xFF5F, 0xFF60),
        (0xFF63, 0xFF62),
        (0xFF62, 0xFF63),
        (0x111111, 0x111111),
    ];

    private static readonly (uint Unicode, uint Value)[] MirroringTestsMore =
    [
        (0x27CB, 0x27CD),
        (0x2BFE, 0x221F),
        (0x111111, 0x111111),
    ];

    private static readonly (uint Unicode, uint Value)[] ScriptTests =
    [
        (0x002A, 0x5A797979),
        (0x0670, 0x5A696E68),
        (0x060D, 0x41726162),
        (0x0559, 0x41726D6E),
        (0x09CD, 0x42656E67),
        (0x31B6, 0x426F706F),
        (0x13A2, 0x43686572),
        (0x2CFD, 0x436F7074),
        (0x0482, 0x4379726C),
        (0x10401, 0x44737274),
        (0x094D, 0x44657661),
        (0x1258, 0x45746869),
        (0x10FC, 0x47656F72),
        (0x10341, 0x476F7468),
        (0x0375, 0x4772656B),
        (0x0A83, 0x47756A72),
        (0x0A3C, 0x47757275),
        (0x3005, 0x48616E69),
        (0x1100, 0x48616E67),
        (0x05BF, 0x48656272),
        (0x309F, 0x48697261),
        (0x0CBC, 0x4B6E6461),
        (0x30FF, 0x4B616E61),
        (0x17DD, 0x4B686D72),
        (0x0EDD, 0x4C616F6F),
        (0x0061, 0x4C61746E),
        (0x0D3D, 0x4D6C796D),
        (0x1843, 0x4D6F6E67),
        (0x1031, 0x4D796D72),
        (0x169C, 0x4F67616D),
        (0x10322, 0x4974616C),
        (0x0B3C, 0x4F727961),
        (0x16EF, 0x52756E72),
        (0x0DBD, 0x53696E68),
        (0x0711, 0x53797263),
        (0x0B82, 0x54616D6C),
        (0x0C03, 0x54656C75),
        (0x07B1, 0x54686161),
        (0x0E31, 0x54686169),
        (0x0FD4, 0x54696274),
        (0x1401, 0x43616E73),
        (0xA015, 0x59696969),
        (0x1700, 0x54676C67),
        (0x1720, 0x48616E6F),
        (0x1740, 0x42756864),
        (0x1760, 0x54616762),
        (0x2800, 0x42726169),
        (0x10808, 0x43707274),
        (0x1932, 0x4C696D62),
        (0x10480, 0x4F736D61),
        (0x10450, 0x53686177),
        (0x10000, 0x4C696E62),
        (0x1950, 0x54616C65),
        (0x1039F, 0x55676172),
        (0x1980, 0x54616C75),
        (0x1A1F, 0x42756769),
        (0x2C00, 0x476C6167),
        (0x2D6F, 0x54666E67),
        (0xA800, 0x53796C6F),
        (0x103D0, 0x5870656F),
        (0x10A3F, 0x4B686172),
        (0x0378, 0x5A7A7A7A),
        (0x1B04, 0x42616C69),
        (0x12000, 0x58737578),
        (0x10900, 0x50686E78),
        (0xA840, 0x50686167),
        (0x07C0, 0x4E6B6F6F),
        (0xA900, 0x4B616C69),
        (0x1C00, 0x4C657063),
        (0xA930, 0x526A6E67),
        (0x1B80, 0x53756E64),
        (0xA880, 0x53617572),
        (0xAA00, 0x4368616D),
        (0x1C50, 0x4F6C636B),
        (0xA500, 0x56616969),
        (0x102A0, 0x43617269),
        (0x10280, 0x4C796369),
        (0x1093F, 0x4C796469),
        (0x111111, 0x5A7A7A7A),
    ];

    private static readonly (uint Unicode, uint Value)[] ScriptTestsMore =
    [
        (0x10B00, 0x41767374),
        (0xA6A0, 0x42616D75),
        (0x1400, 0x43616E73),
        (0x13000, 0x45677970),
        (0x10840, 0x41726D69),
        (0x1CED, 0x5A696E68),
        (0x10B60, 0x50686C69),
        (0x10B40, 0x50727469),
        (0xA980, 0x4A617661),
        (0x11082, 0x4B746869),
        (0xA4D0, 0x4C697375),
        (0xABE5, 0x4D746569),
        (0x10A60, 0x53617262),
        (0x10C00, 0x4F726B68),
        (0x0800, 0x53616D72),
        (0x1A20, 0x4C616E61),
        (0xAA80, 0x54617674),
        (0x1BC0, 0x4261746B),
        (0x11000, 0x42726168),
        (0x0840, 0x4D616E64),
        (0x10980, 0x4D65726F),
        (0x109A0, 0x4D657263),
        (0x110D0, 0x536F7261),
        (0x11100, 0x43616B6D),
        (0x11180, 0x53687264),
        (0x11680, 0x54616B72),
        (0x16F00, 0x506C7264),
        (0x20BA, 0x5A797979),
        (0x2066, 0x5A797979),
        (0x10350, 0x5065726D),
        (0x10500, 0x456C6261),
        (0x10530, 0x41676862),
        (0x10600, 0x4C696E61),
        (0x10860, 0x50616C6D),
        (0x10880, 0x4E626174),
        (0x10A80, 0x4E617262),
        (0x10AC0, 0x4D616E69),
        (0x10B80, 0x50686C70),
        (0x11150, 0x4D61686A),
        (0x11200, 0x4B686F6A),
        (0x112B0, 0x53696E64),
        (0x11300, 0x4772616E),
        (0x11480, 0x54697268),
        (0x11580, 0x53696464),
        (0x11600, 0x4D6F6469),
        (0x118A0, 0x57617261),
        (0x11AC0, 0x50617563),
        (0x16A40, 0x4D726F6F),
        (0x16AD0, 0x42617373),
        (0x16B00, 0x486D6E67),
        (0x1BC00, 0x4475706C),
        (0x1E800, 0x4D656E64),
        (0x108E0, 0x48617472),
        (0x10C80, 0x48756E67),
        (0x11280, 0x4D756C74),
        (0x11700, 0x41686F6D),
        (0x14400, 0x486C7577),
        (0x1D800, 0x53676E77),
        (0x104B0, 0x4F736765),
        (0x11400, 0x4E657761),
        (0x11C00, 0x42686B73),
        (0x11C70, 0x4D617263),
        (0x17000, 0x54616E67),
        (0x1E900, 0x41646C6D),
        (0x11A00, 0x5A616E62),
        (0x11A50, 0x536F796F),
        (0x11D00, 0x476F6E6D),
        (0x1B170, 0x4E736875),
        (0x10D00, 0x526F6867),
        (0x10F00, 0x536F676F),
        (0x10F30, 0x536F6764),
        (0x11800, 0x446F6772),
        (0x11D60, 0x476F6E67),
        (0x11EE0, 0x4D616B61),
        (0x16E40, 0x4D656466),
        (0x10FE0, 0x456C796D),
        (0x119A0, 0x4E616E64),
        (0x1E100, 0x486D6E70),
        (0x1E2C0, 0x5763686F),
        (0x32FF, 0x5A797979),
        (0x10E80, 0x59657A69),
        (0x10FB0, 0x43687273),
        (0x11900, 0x4469616B),
        (0x18B00, 0x4B697473),
        (0x10570, 0x56697468),
        (0x10F70, 0x4F756772),
        (0x12F90, 0x43706D6E),
        (0x16A70, 0x546E7361),
        (0x1E290, 0x546F746F),
        (0x11F00, 0x4B617769),
        (0x1E4D0, 0x4E61676D),
        (0x105C0, 0x546F6472),
        (0x10D40, 0x47617261),
        (0x11380, 0x54757467),
        (0x11BC0, 0x53756E75),
        (0x16100, 0x47756B68),
        (0x16D40, 0x4B726169),
        (0x1E5D0, 0x4F6E616F),
        (0x10940, 0x53696474),
        (0x11DB0, 0x546F6C73),
        (0x16EA0, 0x42657266),
        (0x1E6C0, 0x5461796F),
        (0x125A8, 0x5063756E),
        (0x18E00, 0x4A757263),
        (0x191A0, 0x4A757263),
        (0x3D000, 0x5365616C),
        (0x111111, 0x5A7A7A7A),
    ];

    private static void Check((uint Unicode, uint Value)[] tests, Func<uint, uint> getter)
    {
        foreach ((uint u, uint v) in tests)
        {
            Assert.True(v == getter(u), $"U+{u:X4}: expected {v:X}, got {getter(u):X}");
        }
    }

    [Fact]
    public void test_unicode_properties_strict()
    {
        static uint cc(uint u) => UnicodeFuncs.CombiningClass(u);
        static uint gc(uint u) => (uint)UnicodeFuncs.GeneralCategory(u);
        static uint mirror(uint u) => UnicodeFuncs.Mirroring(u);
        static uint script(uint u) => UnicodeFuncs.Script(u).Tag;
        Check(CombiningClassTests, cc);
        Check(CombiningClassTestsMore, cc);
        Check(GeneralCategoryTests, gc);
        Check(GeneralCategoryTestsMore, gc);
        Check(MirroringTests, mirror);
        Check(MirroringTestsMore, mirror);
        Check(ScriptTests, script);
        Check(ScriptTestsMore, script);
    }

    [Fact]
    public void test_unicode_script_roundtrip()
    {
        static uint roundtrip(uint script) => Script.FromIso15924Tag(new Script(script).Tag).Tag;
        foreach ((_, uint script) in ScriptTests)
        {
            Assert.Equal(script, roundtrip(script));
        }
        foreach ((_, uint script) in ScriptTestsMore)
        {
            Assert.Equal(script, roundtrip(script));
        }
        Assert.Equal(Script.Invalid.Tag, roundtrip(Script.Invalid.Tag));
    }

    private static void Compose(uint a, uint b, bool expected, uint expectedAb)
    {
        Assert.Equal(expected, UnicodeFuncs.Compose(a, b, out uint ab));
        if (expected || expectedAb == 0)
        {
            Assert.Equal(expectedAb, ab);
        }
    }

    private static void Decompose(uint ab, bool expected, uint ea, uint eb)
    {
        Assert.Equal(expected, UnicodeFuncs.Decompose(ab, out uint a, out uint b));
        Assert.Equal(ea, a);
        Assert.Equal(eb, b);
    }

    [Fact]
    public void test_unicode_normalization()
    {
        /* Not composable */
        Compose(0x0041, 0x0042, false, 0);
        Compose(0x0041, 0, false, 0);
        Compose(0x0066, 0x0069, false, 0);

        /* Singletons should not compose */
        Compose(0x212B, 0, false, 0);
        Compose(0x00C5, 0, false, 0);
        Compose(0x2126, 0, false, 0);
        Compose(0x03A9, 0, false, 0);

        /* Non-starter pairs should not compose */
        Compose(0x0308, 0x0301, false, 0);
        Compose(0x0F71, 0x0F72, false, 0);

        /* Pairs */
        Compose(0x0041, 0x030A, true, 0x00C5);
        Compose(0x006F, 0x0302, true, 0x00F4);
        Compose(0x1E63, 0x0307, true, 0x1E69);
        Compose(0x0073, 0x0323, true, 0x1E63);
        Compose(0x0064, 0x0307, true, 0x1E0B);
        Compose(0x0064, 0x0323, true, 0x1E0D);

        /* Hangul */
        Compose(0xD4CC, 0x11B6, true, 0xD4DB);
        Compose(0x1111, 0x1171, true, 0xD4CC);
        Compose(0xCE20, 0x11B8, true, 0xCE31);
        Compose(0x110E, 0x1173, true, 0xCE20);

        Assert.False(UnicodeFuncs.Compose(0xAC00, 0x11A7, out _));
        Compose(0xAC00, 0x11A8, true, 0xAC01);
        Assert.False(UnicodeFuncs.Compose(0xAC01, 0x11A8, out _));

        /* Not decomposable */
        Decompose(0x0041, false, 0x0041, 0);
        Decompose(0xFB01, false, 0xFB01, 0);
        Decompose(0x1F1EF, false, 0x1F1EF, 0);

        /* Singletons */
        Decompose(0x212B, true, 0x00C5, 0);
        Decompose(0x2126, true, 0x03A9, 0);

        /* Non-starter pairs decompose, but not compose */
        Decompose(0x0344, true, 0x0308, 0x0301);
        Decompose(0x0F73, true, 0x0F71, 0x0F72);

        /* Pairs */
        Decompose(0x00C5, true, 0x0041, 0x030A);
        Decompose(0x00F4, true, 0x006F, 0x0302);
        Decompose(0x1E69, true, 0x1E63, 0x0307);
        Decompose(0x1E63, true, 0x0073, 0x0323);
        Decompose(0x1E0B, true, 0x0064, 0x0307);
        Decompose(0x1E0D, true, 0x0064, 0x0323);

        /* Hangul */
        Decompose(0xD4DB, true, 0xD4CC, 0x11B6);
        Decompose(0xD4CC, true, 0x1111, 0x1171);
        Decompose(0xCE31, true, 0xCE20, 0x11B8);
        Decompose(0xCE20, true, 0x110E, 0x1173);
    }
}
