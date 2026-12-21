// Port of read-fonts 0.37 tables/postscript/charset.rs (Charset::glyph_id), tables/postscript/encoding.rs
// (STANDARD_ENCODING) and the charset lookup of tables/cff.rs (Cff::charset), which the charstring
// evaluator uses to resolve the components of an implied seac.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.Cff;

/// <summary>Resolves standard-encoding codes to glyphs through a CFF charset (read-fonts' <c>Charset</c>).</summary>
internal static class CffCharset
{
    /// <summary>
    /// The glyph for StandardEncoding <paramref name="code"/> (read-fonts' <c>seac_to_gid</c>), or false. The charset
    /// is the Top DICT's (<paramref name="charsetOffset"/>: 0, 1 and 2 are the predefined ones).
    /// </summary>
    public static bool TryGetSeacGlyph(ReadOnlySpan<byte> table, int charsetOffset, int code, out int glyph)
    {
        glyph = 0;
        if ((uint)code > 255)
        {
            return false;
        }
        int sid = StandardEncoding[code];
        switch (charsetOffset)
        {
            case 0:
                // ISOAdobe: identity up to SID 228.
                if (sid <= 228)
                {
                    glyph = sid;
                    return true;
                }
                return false;
            case 1:
                return Find(ExpertCharset, sid, out glyph);
            case 2:
                return Find(ExpertSubsetCharset, sid, out glyph);
        }
        // Custom charsets: the glyph array (format 0) or the ranges (formats 1 and 2) run to the end of the table.
        if (charsetOffset < 0 || charsetOffset >= table.Length)
        {
            throw CffIndex.Error;
        }
        int format = table[charsetOffset];
        int p = charsetOffset + 1;
        switch (format)
        {
            case 0:
                {
                    if (sid == 0)
                    {
                        return true;
                    }
                    int count = (table.Length - p) / 2;
                    for (int i = 0; i < count; i++)
                    {
                        if (U16(table, p + i * 2) == sid)
                        {
                            glyph = Math.Min(i + 1, ushort.MaxValue);
                            return true;
                        }
                    }
                    return false;
                }
            case 1 or 2:
                {
                    if (sid == 0)
                    {
                        return true;
                    }
                    int size = format == 1 ? 3 : 4;
                    int count = (table.Length - p) / size;
                    uint gid = 1;
                    for (int i = 0; i < count; i++)
                    {
                        int at = p + i * size;
                        uint first = U16(table, at);
                        uint nLeft = format == 1 ? table[at + 2] : U16(table, at + 2);
                        if (first <= (uint)sid && (uint)sid <= first + nLeft)
                        {
                            gid += (uint)sid - first;
                            glyph = (int)Math.Min(gid, int.MaxValue);
                            return true;
                        }
                        gid += nLeft + 1;
                    }
                    return false;
                }
            default:
                throw CffIndex.Error;
        }
    }

    private static bool Find(ReadOnlySpan<ushort> charset, int sid, out int glyph)
    {
        glyph = charset.IndexOf((ushort)sid);
        if (glyph < 0)
        {
            glyph = 0;
            return false;
        }
        return true;
    }

    private static ReadOnlySpan<byte> StandardEncoding => [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 0, 111, 112, 113, 114, 0, 115, 116, 117, 118, 119, 120, 121, 122, 0, 123, 0, 124, 125, 126, 127, 128, 129, 130, 131, 0, 132, 133, 0, 134, 135, 136, 137, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 138, 0, 139, 0, 0, 0, 0, 140, 141, 142, 143, 0, 0, 0, 0, 0, 144, 0, 0, 0, 145, 0, 0, 146, 147, 148, 149, 0, 0, 0, 0];

    private static ReadOnlySpan<ushort> ExpertCharset => [0, 1, 229, 230, 231, 232, 233, 234, 235, 236, 237, 238, 13, 14, 15, 99, 239, 240, 241, 242, 243, 244, 245, 246, 247, 248, 27, 28, 249, 250, 251, 252, 253, 254, 255, 256, 257, 258, 259, 260, 261, 262, 263, 264, 265, 266, 109, 110, 267, 268, 269, 270, 271, 272, 273, 274, 275, 276, 277, 278, 279, 280, 281, 282, 283, 284, 285, 286, 287, 288, 289, 290, 291, 292, 293, 294, 295, 296, 297, 298, 299, 300, 301, 302, 303, 304, 305, 306, 307, 308, 309, 310, 311, 312, 313, 314, 315, 316, 317, 318, 158, 155, 163, 319, 320, 321, 322, 323, 324, 325, 326, 150, 164, 169, 327, 328, 329, 330, 331, 332, 333, 334, 335, 336, 337, 338, 339, 340, 341, 342, 343, 344, 345, 346, 347, 348, 349, 350, 351, 352, 353, 354, 355, 356, 357, 358, 359, 360, 361, 362, 363, 364, 365, 366, 367, 368, 369, 370, 371, 372, 373, 374, 375, 376, 377, 378];

    private static ReadOnlySpan<ushort> ExpertSubsetCharset => [0, 1, 231, 232, 235, 236, 237, 238, 13, 14, 15, 99, 239, 240, 241, 242, 243, 244, 245, 246, 247, 248, 27, 28, 249, 250, 251, 253, 254, 255, 256, 257, 258, 259, 260, 261, 262, 263, 264, 265, 266, 109, 110, 267, 268, 269, 270, 272, 300, 301, 302, 305, 314, 315, 158, 155, 163, 320, 321, 322, 323, 324, 325, 326, 150, 164, 169, 327, 328, 329, 330, 331, 332, 333, 334, 335, 336, 337, 338, 339, 340, 341, 342, 343, 344, 345, 346];
}
