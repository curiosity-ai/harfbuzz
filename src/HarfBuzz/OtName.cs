// Port of hb-ot-name.h / hb-ot-name.cc: the public name table API.
using System.Text;
using HarfBuzz.OT;

namespace HarfBuzz;

/// <summary>A name table name id (<c>hb_ot_name_id_t</c>), with the predefined ids
/// (<c>hb_ot_name_id_predefined_t</c>). Any other value is a font-specific id.</summary>
public enum OtNameId : uint
{
    Copyright = 0,
    FontFamily = 1,
    FontSubfamily = 2,
    UniqueId = 3,
    FullName = 4,
    VersionString = 5,
    PostscriptName = 6,
    Trademark = 7,
    Manufacturer = 8,
    Designer = 9,
    Description = 10,
    VendorUrl = 11,
    DesignerUrl = 12,
    License = 13,
    LicenseUrl = 14,
    TypographicFamily = 16,
    TypographicSubfamily = 17,
    MacFullName = 18,
    SampleText = 19,
    CidFindfontName = 20,
    WwsFamily = 21,
    WwsSubfamily = 22,
    LightBackground = 23,
    DarkBackground = 24,
    VariationsPsPrefix = 25,
    Invalid = 0xFFFF,
}

/// <summary>A name the face has (<c>hb_ot_name_entry_t</c>).</summary>
public readonly record struct OtNameEntry(OtNameId NameId, Language Language);

/// <summary>The OpenType name table API (<c>hb_ot_name_*</c>).</summary>
public static class OtName
{
    /// <summary><c>hb_ot_name_list_names</c>: the face's names, one per (id, language), sorted.</summary>
    public static ReadOnlySpan<OtNameEntry> ListNames(Face face) => NameAccelerator.Get(face).Names;

    private static bool TryGet(Face face, OtNameId nameId, Language language, out ReadOnlySpan<byte> bytes, out bool utf16)
    {
        if (language.IsInvalid)
        {
            language = Language.FromString("en");
        }
        return NameAccelerator.Get(face).TryGetName(nameId, language, out bytes, out utf16);
    }

    /// <summary>The name as a string (null if the face has no such name). An invalid
    /// <paramref name="language"/> means English.</summary>
    public static string? GetString(Face face, OtNameId nameId, Language language = default)
    {
        if (!TryGet(face, nameId, language, out ReadOnlySpan<byte> bytes, out bool utf16))
        {
            return null;
        }
        var sb = new StringBuilder(bytes.Length);
        Span<char> pair = stackalloc char[2];
        int i = 0;
        while (i < (utf16 ? bytes.Length / 2 * 2 : bytes.Length))
        {
            uint u = Next(bytes, ref i, utf16);
            int n = Encode16(pair, 0, u);
            sb.Append(pair[..n]);
        }
        return sb.ToString();
    }

    /// <summary><c>hb_ot_name_get_utf8</c>: writes as much of the name as fits (whole characters
    /// only, no NUL) into <paramref name="text"/>; returns the full length in bytes.</summary>
    public static int GetUtf8(Face face, OtNameId nameId, Language language, Span<byte> text, out int written) =>
        Convert<byte, Utf8>(face, nameId, language, text, out written);

    /// <summary><c>hb_ot_name_get_utf16</c>: as <see cref="GetUtf8"/>, in UTF-16 code units.</summary>
    public static int GetUtf16(Face face, OtNameId nameId, Language language, Span<char> text, out int written) =>
        Convert<char, Utf16>(face, nameId, language, text, out written);

    /// <summary><c>hb_ot_name_get_utf32</c>: as <see cref="GetUtf8"/>, in code points.</summary>
    public static int GetUtf32(Face face, OtNameId nameId, Language language, Span<uint> text, out int written) =>
        Convert<uint, Utf32>(face, nameId, language, text, out written);

    private interface IUtf<T>
    {
        /// <summary>Encodes at <paramref name="at"/>; 0 when it does not fit.</summary>
        static abstract int Encode(Span<T> text, int at, uint unicode);

        static abstract int Length(uint unicode);
    }

    private readonly struct Utf8 : IUtf<byte>
    {
        public static int Encode(Span<byte> text, int at, uint unicode) => Encode8(text, at, unicode);

        public static int Length(uint unicode) => Len8(unicode);
    }

    private readonly struct Utf16 : IUtf<char>
    {
        public static int Encode(Span<char> text, int at, uint unicode) => Encode16(text, at, unicode);

        public static int Length(uint unicode) => unicode < 0x10000 ? 1 : 2;
    }

    private readonly struct Utf32 : IUtf<uint>
    {
        public static int Encode(Span<uint> text, int at, uint unicode)
        {
            if (at >= text.Length)
            {
                return 0;
            }
            text[at] = unicode is >= 0xD800 and (<= 0xDFFF or > 0x10FFFF) ? 0xFFFDu : unicode;
            return 1;
        }

        public static int Length(uint unicode) => 1;
    }

    /// <summary><c>hb_ot_name_convert_utf</c>.</summary>
    private static int Convert<T, TUtf>(Face face, OtNameId nameId, Language language, Span<T> text, out int written)
        where TUtf : IUtf<T>
    {
        written = 0;
        if (!TryGet(face, nameId, language, out ReadOnlySpan<byte> bytes, out bool utf16))
        {
            return 0;
        }
        int end = utf16 ? bytes.Length / 2 * 2 : bytes.Length;
        int i = 0, dst = 0;
        while (i < end && dst < text.Length)
        {
            int next = i;
            uint u = Next(bytes, ref next, utf16);
            int n = TUtf.Encode(text, dst, u);
            if (n == 0)
            {
                break; // Out of room.
            }
            dst += n;
            i = next;
        }
        written = dst;
        int length = dst;
        while (i < end)
        {
            length += TUtf.Length(Next(bytes, ref i, utf16));
        }
        return length;
    }

    /// <summary><c>hb_utf16_be_t::next</c> / <c>hb_ascii_t::next</c> with U+FFFD replacement.</summary>
    private static uint Next(ReadOnlySpan<byte> b, ref int i, bool utf16)
    {
        if (!utf16)
        {
            uint a = b[i++];
            return a >= 0x80 ? 0xFFFDu : a;
        }
        uint c = (uint)((b[i] << 8) | b[i + 1]);
        i += 2;
        if (c is < 0xD800 or > 0xDFFF)
        {
            return c;
        }
        if (c <= 0xDBFF && i + 1 < b.Length)
        {
            uint l = (uint)((b[i] << 8) | b[i + 1]);
            if (l is >= 0xDC00 and <= 0xDFFF)
            {
                i += 2;
                return (c << 10) + l - ((0xD800u << 10) - 0x10000u + 0xDC00u);
            }
        }
        return 0xFFFDu;
    }

    private static int Len8(uint u) => u switch
    {
        < 0x80 => 1,
        < 0x800 => 2,
        < 0x10000 => 3,
        < 0x110000 => 4,
        _ => 3,
    };

    /// <summary><c>hb_utf8_t::encode</c>: 0 when it does not fit.</summary>
    private static int Encode8(Span<byte> t, int at, uint u)
    {
        if (u is >= 0xD800 and (<= 0xDFFF or > 0x10FFFF))
        {
            u = 0xFFFD;
        }
        int n = Len8(u);
        if (t.Length - at < n)
        {
            return 0;
        }
        switch (n)
        {
            case 1:
                t[at] = (byte)u;
                break;
            case 2:
                t[at] = (byte)(0xC0 | (u >> 6));
                t[at + 1] = (byte)(0x80 | (u & 0x3F));
                break;
            case 3:
                t[at] = (byte)(0xE0 | (u >> 12));
                t[at + 1] = (byte)(0x80 | ((u >> 6) & 0x3F));
                t[at + 2] = (byte)(0x80 | (u & 0x3F));
                break;
            default:
                t[at] = (byte)(0xF0 | (u >> 18));
                t[at + 1] = (byte)(0x80 | ((u >> 12) & 0x3F));
                t[at + 2] = (byte)(0x80 | ((u >> 6) & 0x3F));
                t[at + 3] = (byte)(0x80 | (u & 0x3F));
                break;
        }
        return n;
    }

    /// <summary><c>hb_utf16_t::encode</c>: 0 when it does not fit.</summary>
    private static int Encode16(Span<char> t, int at, uint u)
    {
        if (u is >= 0xD800 and (<= 0xDFFF or > 0x10FFFF))
        {
            u = 0xFFFD;
        }
        if (u < 0x10000)
        {
            if (at >= t.Length)
            {
                return 0;
            }
            t[at] = (char)u;
            return 1;
        }
        if (t.Length - at < 2)
        {
            return 0;
        }
        u -= 0x10000;
        t[at] = (char)(0xD800 + (u >> 10));
        t[at + 1] = (char)(0xDC00 + (u & 0x3FF));
        return 2;
    }
}
