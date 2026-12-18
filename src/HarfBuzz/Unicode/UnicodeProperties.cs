using System.Runtime.CompilerServices;

namespace HarfBuzz.Unicode;

/// <summary>The Unicode Bidi_Class property (UAX #9, table 4). The order matches the generated tables.</summary>
public enum BidiClass : byte
{
    /// <summary>Left-to-right.</summary>
    L,
    /// <summary>Right-to-left.</summary>
    R,
    /// <summary>Arabic letter.</summary>
    AL,
    /// <summary>European number.</summary>
    EN,
    /// <summary>European separator.</summary>
    ES,
    /// <summary>European terminator.</summary>
    ET,
    /// <summary>Arabic number.</summary>
    AN,
    /// <summary>Common separator.</summary>
    CS,
    /// <summary>Nonspacing mark.</summary>
    NSM,
    /// <summary>Boundary neutral.</summary>
    BN,
    /// <summary>Paragraph separator.</summary>
    B,
    /// <summary>Segment separator.</summary>
    S,
    /// <summary>Whitespace.</summary>
    WS,
    /// <summary>Other neutral.</summary>
    ON,
    /// <summary>Left-to-right embedding.</summary>
    LRE,
    /// <summary>Left-to-right override.</summary>
    LRO,
    /// <summary>Right-to-left embedding.</summary>
    RLE,
    /// <summary>Right-to-left override.</summary>
    RLO,
    /// <summary>Pop directional format.</summary>
    PDF,
    /// <summary>Left-to-right isolate.</summary>
    LRI,
    /// <summary>Right-to-left isolate.</summary>
    RLI,
    /// <summary>First strong isolate.</summary>
    FSI,
    /// <summary>Pop directional isolate.</summary>
    PDI,
}

/// <summary>The Bidi_Paired_Bracket_Type property.</summary>
public enum BidiBracketType : byte
{
    None,
    Open,
    Close,
}

/// <summary>Lookups of the Unicode properties that bidi and script itemization need.</summary>
public static class UnicodeProperties
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BidiClass GetBidiClass(int codepoint)
    {
        if ((uint)codepoint >= 0x110000)
        {
            return BidiClass.L;
        }
        int block = UnicodeData.BidiIndex[codepoint >> UnicodeData.BidiShift];
        return (BidiClass)UnicodeData.BidiBlocks[(block << UnicodeData.BidiShift) | (codepoint & ((1 << UnicodeData.BidiShift) - 1))];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static UnicodeScript GetScript(int codepoint)
    {
        if ((uint)codepoint >= 0x110000)
        {
            return UnicodeScript.Unknown;
        }
        int block = UnicodeData.ScriptIndex[codepoint >> UnicodeData.ScriptShift];
        return (UnicodeScript)UnicodeData.ScriptBlocks[(block << UnicodeData.ScriptShift) | (codepoint & ((1 << UnicodeData.ScriptShift) - 1))];
    }

    /// <summary>The Bidi_Paired_Bracket of <paramref name="codepoint"/> and whether it opens or closes.</summary>
    public static BidiBracketType GetPairedBracket(int codepoint, out int pair)
    {
        int i = UnicodeData.BracketCodepoints.BinarySearch((uint)codepoint);
        if (i < 0)
        {
            pair = codepoint;
            return BidiBracketType.None;
        }
        uint v = UnicodeData.BracketPairs[i];
        pair = (int)(v & 0x7FFF_FFFF);
        return (v & 0x8000_0000) != 0 ? BidiBracketType.Open : BidiBracketType.Close;
    }

    /// <summary>The Bidi_Mirroring_Glyph of <paramref name="codepoint"/>, or the code point itself.</summary>
    public static int GetMirror(int codepoint)
    {
        int i = UnicodeData.MirrorCodepoints.BinarySearch((uint)codepoint);
        return i < 0 ? codepoint : (int)UnicodeData.MirrorGlyphs[i];
    }
}

public static partial class UnicodeScripts
{
    /// <summary>The ISO 15924 code of <paramref name="script"/> as a big-endian tag, e.g. 'Arab'.</summary>
    /// <remarks>This is HarfBuzz's <c>hb_script_t</c> value.</remarks>
    public static uint GetIsoTag(UnicodeScript script) => IsoTags[(int)script];

    /// <summary>True for Common, Inherited and Unknown, which take their script from context.</summary>
    public static bool IsContextual(UnicodeScript script) => script <= UnicodeScript.Inherited;

    /// <summary>The OpenType script tag for <paramref name="script"/> (lowercase ISO code, with the newer Indic tags).</summary>
    public static Tag GetOpenTypeTag(UnicodeScript script) => script switch
    {
        UnicodeScript.Unknown or UnicodeScript.Common or UnicodeScript.Inherited => Tags.ScriptDefault,
        UnicodeScript.Bengali => Tag.Create('b', 'n', 'g', '2'),
        UnicodeScript.Devanagari => Tag.Create('d', 'e', 'v', '2'),
        UnicodeScript.Gujarati => Tag.Create('g', 'j', 'r', '2'),
        UnicodeScript.Gurmukhi => Tag.Create('g', 'u', 'r', '2'),
        UnicodeScript.Kannada => Tag.Create('k', 'n', 'd', '2'),
        UnicodeScript.Malayalam => Tag.Create('m', 'l', 'm', '2'),
        UnicodeScript.Oriya => Tag.Create('o', 'r', 'y', '2'),
        UnicodeScript.Tamil => Tag.Create('t', 'm', 'l', '2'),
        UnicodeScript.Telugu => Tag.Create('t', 'e', 'l', '2'),
        UnicodeScript.Myanmar => Tag.Create('m', 'y', 'm', '2'),
        UnicodeScript.Hiragana or UnicodeScript.Katakana => Tag.Create('k', 'a', 'n', 'a'),
        UnicodeScript.Lao => Tag.Create('l', 'a', 'o', ' '),
        UnicodeScript.Yi => Tag.Create('y', 'i', ' ', ' '),
        UnicodeScript.Nko => Tag.Create('n', 'k', 'o', ' '),
        UnicodeScript.Vai => Tag.Create('v', 'a', 'i', ' '),
        _ => new Tag(GetIsoTag(script) | 0x2000_0000),
    };
}
