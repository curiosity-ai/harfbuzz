// Port of hb-subset-hinting.hh: fonts whose rendering depends on their hinting programs keep them.
using HarfBuzz.OT;
using HarfBuzz.Subset.Tables;

namespace HarfBuzz.Subset;

internal static class SubsetHinting
{
    private static readonly string[] HintDependentFontFamilies =
    [
        "cpop", "DFGirl-W6-WIN-BF", "DFGothic-EB", "DFGyoSho-Lt",
        "DFHei", "DFHSGothic-W5", "DFHSMincho-W3", "DFHSMincho-W7",
        "DFKaiSho-SB", "DFKaiShu", "DFKai-SB", "DFMing",
        "DLC", "HuaTianKaiTi?", "HuaTianSongTi?", "Ming(for ISO10646)",
        "MingLiU", "MingMedium", "PMingLiU", "MingLi43",
    ];

    // (cvt checksum, length), (fpgm ...), (prep ...)
    private static readonly uint[] HintDependentFontIds =
    [
        0x05BCF058, 0x000002E4, 0x28233BF1, 0x000087C4, 0xA344A1EA, 0x000001E1,
        0x05BCF058, 0x000002E4, 0x28233BF1, 0x000087C4, 0xA344A1EB, 0x000001E1,
        0x12C3EBB2, 0x00000350, 0xB680EE64, 0x000087A7, 0xCE939563, 0x00000758,
        0x11E5EAD4, 0x00000350, 0xCE5956E9, 0x0000BC85, 0x8272F416, 0x00000045,
        0x1257EB46, 0x00000350, 0xF699D160, 0x0000715F, 0xD222F568, 0x000003BC,
        0x1262EB4E, 0x00000350, 0xE86A5D64, 0x00007940, 0x7850F729, 0x000005FF,
        0x122DEB0A, 0x00000350, 0x3D16328A, 0x0000859B, 0xA93FC33B, 0x000002CB,
        0x125FEB26, 0x00000350, 0xA5ACC982, 0x00007EE1, 0x90999196, 0x0000041F,
        0x11E5EAD4, 0x00000350, 0x5A30CA3B, 0x00009063, 0x13A42602, 0x0000007E,
        0x11E5EAD4, 0x00000350, 0xA6E78C01, 0x00008998, 0x13A42602, 0x0000007E,
        0x11E5EAD4, 0x00000360, 0x9DB282B2, 0x0000C06E, 0x53E6D7CA, 0x00000082,
        0x1243EB18, 0x00000350, 0xBA0A8C30, 0x000074AD, 0xF3D83409, 0x0000037B,
        0x07DCF546, 0x00000308, 0x40FE7C90, 0x00008E2A, 0x608174B5, 0x0000007A,
        0xEB891238, 0x00000308, 0xD2E4DCD4, 0x0000676F, 0x8EA5F293, 0x000003B8,
        0xFFFBFFFC, 0x00000008, 0x9C9E48B8, 0x0000BEA2, 0x70020112, 0x00000008,
        0xFFFBFFFC, 0x00000008, 0x0A5A0483, 0x00017C39, 0x70020112, 0x00000008,
        0x00000000, 0x00000000, 0x40C92555, 0x000000E5, 0xA39B58E3, 0x0000117C,
        0x00000000, 0x00000000, 0x33C41652, 0x000000E5, 0x26D6C52A, 0x00000F6A,
        0x00000000, 0x00000000, 0x6DB1651D, 0x0000019D, 0x6C6E4B03, 0x00002492,
        0x00000000, 0x00000000, 0x40C92555, 0x000000E5, 0xDE51FAD0, 0x0000117C,
        0x00000000, 0x00000000, 0x85E47664, 0x000000E5, 0xA6C62831, 0x00001CAA,
        0x00000000, 0x00000000, 0x2D891CFD, 0x0000019D, 0xA0604633, 0x00001DE8,
        0x00000000, 0x00000000, 0x40AA774C, 0x000001CB, 0x9B5CAA96, 0x00001F9A,
        0x00000000, 0x00000000, 0x0D3DE9CB, 0x00000141, 0xD4127766, 0x00002280,
        0x00000000, 0x00000000, 0x4A692698, 0x000001F0, 0x340D4346, 0x00001FCA,
        0x00000000, 0x00000000, 0xCD34C604, 0x00000166, 0x6CF31046, 0x000022B0,
        0x00000000, 0x00000000, 0x5DA75315, 0x0000019D, 0x40745A5F, 0x000022E0,
        0x00000000, 0x00000000, 0xF055FC48, 0x000001C2, 0x3900DED3, 0x00001E18,
        0x00170003, 0x00000060, 0xDBB4306E, 0x000058AA, 0xD643482A, 0x00000035,
        0x1269EB58, 0x00000350, 0x5CD5957A, 0x00006A4E, 0xF758323A, 0x00000380,
        0x122FEB0B, 0x00000350, 0x7F10919A, 0x000070A9, 0x7CD7E7B7, 0x0000025C,
    ];

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Face, object> s_cache = [];

    /// <summary><c>_hb_subset_face_requires_hinting</c> (cached per face).</summary>
    public static bool FaceRequiresHinting(Face face)
    {
        if (s_cache.TryGetValue(face, out object? v)) return (bool)v;
        bool r = Uncached(face);
        s_cache.AddOrUpdate(face, r);
        return r;
    }

    private static bool Uncached(Face face)
    {
        if (!new GlyfAccelerator(face).HasData) return false;
        ReadOnlySpan<byte> os2 = face.Table(OtTags.Os2);
        bool wws = (R.U16(os2, 62) & (1 << 8)) != 0;
        ReadOnlySpan<ushort> ids = wws ? [16, 1] : [21, 16, 1];
        foreach (ushort id in ids)
        {
            if (NameMatches(face, id, out bool found)) return true;
            if (found) break;
        }
        return MatchesIds(face);
    }

    private static bool NameMatches(Face face, ushort nameId, out bool found)
    {
        found = false;
        ReadOnlySpan<byte> t = face.Table(OtTags.Name);
        if (t.Length < 6 || R.U16(t, 0) > 1) return false;
        int count = R.U16(t, 2);
        if (!R.Has(t, 6, count * 12L)) return false;
        int windows = -1, appleEnglish = -1, appleRoman = -1, unicode = -1;
        bool windowsIsEnglish = false;
        for (int i = 0; i < count; i++)
        {
            int r = 6 + (i * 12);
            if (R.U16(t, r + 6) != nameId || R.U16(t, r + 8) == 0) continue;
            ushort p = R.U16(t, r), e = R.U16(t, r + 2), l = R.U16(t, r + 4);
            switch (p)
            {
                case 0:
                case 2:
                    unicode = r;
                    break;
                case 1:
                    if (l == 0) appleEnglish = r;
                    if (e == 0) appleRoman = r;
                    break;
                case 3:
                {
                    bool english = (l & 0x3ff) == 0x009;
                    if ((windows < 0 || english) && (e == 0 || e == 1 || e == 10))
                    {
                        windows = r;
                        windowsIsEnglish = english;
                    }
                    break;
                }
            }
        }
        int apple = appleEnglish >= 0 ? appleEnglish : appleRoman;
        int record;
        bool utf16;
        if (windows >= 0 && (apple < 0 || windowsIsEnglish)) { record = windows; utf16 = true; }
        else if (apple >= 0) { record = apple; utf16 = false; }
        else if (unicode >= 0) { record = unicode; utf16 = true; }
        else return false;
        found = true;
        int stringOffset = R.U16(t, 4);
        if (stringOffset >= t.Length) return false;
        int poolLength = t.Length - stringOffset;
        int recordOffset = R.U16(t, record + 10);
        if (recordOffset >= poolLength) return false;
        int recordLength = Math.Min(R.U16(t, record + 8), poolLength - recordOffset);
        ReadOnlySpan<byte> data = t.Slice(stringOffset + recordOffset, recordLength);
        System.Text.StringBuilder sb = new();
        if (utf16)
        {
            for (int i = 0; i + 1 < recordLength; i += 2)
            {
                uint cp = (uint)((data[i] << 8) | data[i + 1]);
                if (cp == 0) break;
                sb.Append(cp is >= 32 and <= 127 ? (char)cp : '?');
            }
        }
        else
        {
            for (int i = 0; i < recordLength; i++)
            {
                byte cp = data[i];
                if (cp == 0) break;
                sb.Append(cp is >= 32 and <= 127 ? (char)cp : '?');
            }
        }
        string family = sb.ToString();
        bool tagged = family.Length >= 8 && family[6] == '+';
        if (tagged)
        {
            for (int i = 0; i < 6; i++)
            {
                if (family[i] is < 'A' or > 'Z')
                {
                    tagged = false;
                    break;
                }
            }
        }
        if (tagged) family = family[7..];
        foreach (string candidate in HintDependentFontFamilies)
            if (family.Contains(candidate, StringComparison.Ordinal)) return true;
        return false;
    }

    private static (uint, uint) TableId(Face face, uint tag)
    {
        ReadOnlySpan<byte> t = face.Table(tag);
        return t.Length == 0 ? (0, 0) : (FaceBuilder.Checksum(t), (uint)t.Length);
    }

    private static bool MatchesIds(Face face)
    {
        (uint a, uint b) = TableId(face, OtTags.T("cvt "));
        (uint c, uint d) = TableId(face, OtTags.T("fpgm"));
        (uint e, uint f) = TableId(face, OtTags.T("prep"));
        uint[] ids = HintDependentFontIds;
        for (int i = 0; i < ids.Length; i += 6)
            if (ids[i] == a && ids[i + 1] == b && ids[i + 2] == c && ids[i + 3] == d && ids[i + 4] == e && ids[i + 5] == f) return true;
        return false;
    }
}
