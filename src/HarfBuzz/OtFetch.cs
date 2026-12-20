// Port of hb-ot-fetch.h / hb-ot-fetch.cc: raw OS/2, head and post fields.
using HarfBuzz.OT;

namespace HarfBuzz;

/// <summary>Bit fields <see cref="OtFetch.GetBits"/> reads (<c>hb_ot_bits_tag_t</c>).</summary>
public enum OtBitsTag : uint
{
    /// <summary>'fstp': OS/2 fsType.</summary>
    FsType = 0x66737470,
    /// <summary>'fssl': OS/2 fsSelection.</summary>
    FsSelection = 0x6673736C,
    /// <summary>'mcst': head macStyle.</summary>
    MacStyle = 0x6D637374,
    /// <summary>'fxpt': post isFixedPitch.</summary>
    IsFixedPitch = 0x66787074,
    /// <summary>'urn1'..'urn4': OS/2 ulUnicodeRange1-4.</summary>
    UnicodeRange1 = 0x75726E31,
    UnicodeRange2 = 0x75726E32,
    UnicodeRange3 = 0x75726E33,
    UnicodeRange4 = 0x75726E34,
    /// <summary>'cpr1', 'cpr2': OS/2 ulCodePageRange1-2 (version 1 and later).</summary>
    CodePageRange1 = 0x63707231,
    CodePageRange2 = 0x63707232,
}

/// <summary>Numbers <see cref="OtFetch.GetNumber"/> reads (<c>hb_ot_number_tag_t</c>).</summary>
public enum OtNumberTag : uint
{
    /// <summary>'xmin': head xMin.</summary>
    FontXMin = 0x786D696E,
    /// <summary>'ymin': head yMin.</summary>
    FontYMin = 0x796D696E,
    /// <summary>'xmax': head xMax.</summary>
    FontXMax = 0x786D6178,
    /// <summary>'ymax': head yMax.</summary>
    FontYMax = 0x796D6178,
}

/// <summary>Raw font-wide fields (<c>hb_ot_fetch_*</c>).</summary>
public static class OtFetch
{
    /// <summary><c>hb_ot_fetch_bits</c> (0 for a missing table or an unknown tag).</summary>
    public static uint GetBits(Face face, OtBitsTag tag)
    {
        ReadOnlySpan<byte> os2 = face.Ot.Os2;
        return tag switch
        {
            OtBitsTag.FsType => R.U16(os2, 8),
            OtBitsTag.FsSelection => R.U16(os2, 62),
            OtBitsTag.MacStyle => R.U16(face.Head, 44),
            OtBitsTag.IsFixedPitch => R.U32(OtStyle.SanitizedPost(face), 12),
            OtBitsTag.UnicodeRange1 => R.U32(os2, 42),
            OtBitsTag.UnicodeRange2 => R.U32(os2, 46),
            OtBitsTag.UnicodeRange3 => R.U32(os2, 50),
            OtBitsTag.UnicodeRange4 => R.U32(os2, 54),
            OtBitsTag.CodePageRange1 => R.U16(os2, 0) >= 1 ? R.U32(os2, 78) : 0,
            OtBitsTag.CodePageRange2 => R.U16(os2, 0) >= 1 ? R.U32(os2, 82) : 0,
            _ => 0,
        };
    }

    /// <summary><c>hb_ot_fetch_number</c> (0 for a missing table or an unknown tag).</summary>
    public static int GetNumber(Face face, OtNumberTag tag)
    {
        ReadOnlySpan<byte> head = face.Head;
        return tag switch
        {
            OtNumberTag.FontXMin => (short)R.U16(head, 36),
            OtNumberTag.FontYMin => (short)R.U16(head, 38),
            OtNumberTag.FontXMax => (short)R.U16(head, 40),
            OtNumberTag.FontYMax => (short)R.U16(head, 42),
            _ => 0,
        };
    }
}
