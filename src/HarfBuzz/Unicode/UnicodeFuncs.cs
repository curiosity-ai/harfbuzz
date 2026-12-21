// Port of hb-unicode.hh / hb-unicode.cc (the parts of hb_unicode_funcs_t the shaper uses).
namespace HarfBuzz;

using HarfBuzz.Unicode;

/// <summary>The Unicode helpers of <c>hb_unicode_funcs_t</c> over the generated UCD tables.</summary>
public static class UnicodeFuncs
{
    /// <summary><c>space_t</c>.</summary>
    public enum Space : byte
    {
        NotSpace = 0,
        Em = 1,
        Em2 = 2,
        Em3 = 3,
        Em4 = 4,
        Em5 = 5,
        Em6 = 6,
        Em16 = 16,
        FourEm18,
        Regular,
        Figure,
        Punctuation,
        Narrow,
    }

    private static ReadOnlySpan<byte> ModifiedCombiningClassTable =>
    [
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9,
        // Hebrew
        22, 15, 16, 17, 23, 18, 19, 20, 21, 14, 24, 12, 25, 13, 10, 11, 26,
        // Arabic
        28, 29, 30, 31, 32, 33, 27, 34, 35,
        // Syriac
        36,
        37, 38, 39,
        40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59,
        60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79,
        80, 81, 82, 83,
        // Telugu
        4, 85, 86, 87, 88, 89, 90, 5, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102,
        // Thai
        3, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117,
        // Lao
        118, 119, 120, 121, 122, 123, 124, 125, 126, 127, 128,
        // Tibetan
        129, 132, 131, 131,
        133, 134, 135, 136, 137, 138, 139,
        140, 141, 142, 143, 144, 145, 146, 147, 148, 149, 150, 151, 152, 153, 154, 155, 156, 157, 158, 159,
        160, 161, 162, 163, 164, 165, 166, 167, 168, 169, 170, 171, 172, 173, 174, 175, 176, 177, 178, 179,
        180, 181, 182, 183, 184, 185, 186, 187, 188, 189, 190, 191, 192, 193, 194, 195, 196, 197, 198, 199,
        200, 201, 202, 203, 204, 205, 206, 207, 208, 209, 210, 211, 212, 213, 214, 215, 216, 217, 218, 219,
        220, 221, 222, 223, 224, 225, 226, 227, 228, 229, 230, 231, 232, 233, 234, 235, 236, 237, 238, 239,
        240, 241, 242, 243, 244, 245, 246, 247, 248, 249, 250, 251, 252, 253, 254, 255,
    ];

    public static GeneralCategory GeneralCategory(uint u) => UnicodeProperties.GetGeneralCategory(u);

    public static uint CombiningClass(uint u) => UnicodeProperties.GetCombiningClass(u);

    public static uint ModifiedCombiningClass(uint u)
    {
        if (u == 0x1A60u)
        {
            return 254;
        }
        if (u == 0x0FC6u)
        {
            return 254;
        }
        if (u == 0x0F39u)
        {
            return 127;
        }
        return ModifiedCombiningClassTable[(int)CombiningClass(u)];
    }

    public static uint Mirroring(uint u) => (uint)UnicodeProperties.GetMirror((int)u);

    public static Script Script(uint u) => HarfBuzz.Script.FromUnicode(UnicodeProperties.GetScript((int)u));

    public static bool Compose(uint a, uint b, out uint ab) => UnicodeProperties.Compose(a, b, out ab);

    public static bool Decompose(uint ab, out uint a, out uint b) => UnicodeProperties.Decompose(ab, out a, out b);

    public static bool IsVariationSelector(uint u) => (u >= 0xFE00u && u <= 0xFE0Fu) || (u >= 0xE0100u && u <= 0xE01EFu);

    public static bool IsDefaultIgnorable(uint ch)
    {
        uint plane = ch >> 16;
        if (plane == 0)
        {
            return (ch >> 8) switch
            {
                0x00 => ch == 0x00ADu,
                0x03 => ch == 0x034Fu,
                0x06 => ch == 0x061Cu,
                0x17 => ch is >= 0x17B4u and <= 0x17B5u,
                0x18 => ch is >= 0x180Bu and <= 0x180Fu,
                0x20 => ch is (>= 0x200Bu and <= 0x200Fu) or (>= 0x202Au and <= 0x202Eu) or (>= 0x2060u and <= 0x206Fu),
                0xFE => ch is (>= 0xFE00u and <= 0xFE0Fu) or 0xFEFFu,
                0xFF => ch is >= 0xFFF0u and <= 0xFFF8u,
                _ => false,
            };
        }
        return plane switch
        {
            0x01 => ch is >= 0x1D173u and <= 0x1D17Au,
            0x0E => ch is >= 0xE0000u and <= 0xE0FFFu,
            _ => false,
        };
    }

    public static Space SpaceFallbackType(uint u) => u switch
    {
        0x0020u => Space.Regular,
        0x00A0u => Space.Regular,
        0x2000u => Space.Em2,
        0x2001u => Space.Em,
        0x2002u => Space.Em2,
        0x2003u => Space.Em,
        0x2004u => Space.Em3,
        0x2005u => Space.Em4,
        0x2006u => Space.Em6,
        0x2007u => Space.Figure,
        0x2008u => Space.Punctuation,
        0x2009u => Space.Em5,
        0x200Au => Space.Em16,
        0x202Fu => Space.Narrow,
        0x205Fu => Space.FourEm18,
        0x3000u => Space.Em,
        _ => Space.NotSpace,
    };

    public static uint VerticalCharFor(uint u) => u switch
    {
        0x2013u => 0xfe32u,
        0x2014u => 0xfe31u,
        0x2025u => 0xfe30u,
        0x2026u => 0xfe19u,
        0x3001u => 0xfe11u,
        0x3002u => 0xfe12u,
        0x3008u => 0xfe3fu,
        0x3009u => 0xfe40u,
        0x300au => 0xfe3du,
        0x300bu => 0xfe3eu,
        0x300cu => 0xfe41u,
        0x300du => 0xfe42u,
        0x300eu => 0xfe43u,
        0x300fu => 0xfe44u,
        0x3010u => 0xfe3bu,
        0x3011u => 0xfe3cu,
        0x3014u => 0xfe39u,
        0x3015u => 0xfe3au,
        0x3016u => 0xfe17u,
        0x3017u => 0xfe18u,
        0xfe4fu => 0xfe34u,
        0xff01u => 0xfe15u,
        0xff08u => 0xfe35u,
        0xff09u => 0xfe36u,
        0xff0cu => 0xfe10u,
        0xff1au => 0xfe13u,
        0xff1bu => 0xfe14u,
        0xff1fu => 0xfe16u,
        0xff3bu => 0xfe47u,
        0xff3du => 0xfe48u,
        0xff3fu => 0xfe33u,
        0xff5bu => 0xfe37u,
        0xff5du => 0xfe38u,
        _ => u,
    };

    public static bool IsEmojiExtendedPictographic(uint u) => UnicodeProperties.IsExtendedPictographic(u);
}
