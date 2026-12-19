// Port of hb-ot-tag.cc: script and language to OpenType tags.
namespace HarfBuzz.OT;

internal static partial class OtTag
{
    public const uint DefaultScript = 0x44464C54; // 'DFLT'
    public const uint DefaultLanguage = 0x64666C74; // 'dflt'
    public const uint MathScript = 0x6D617468; // 'math'
    public const int MaxTagsPerScript = 3;
    public const int MaxTagsPerLanguage = 3;

    private static char S(string s, int i) => (uint)i < (uint)s.Length ? s[i] : '\0';

    private static bool IsAlnum(char c) => char.IsAsciiLetterOrDigit(c);

    private static int Strchr(string s, int from, char c)
    {
        int i = from < s.Length ? s.IndexOf(c, from) : -1;
        return i;
    }

    private static int Strcmp(string s, int p, string x) => string.CompareOrdinal(p <= s.Length ? s[p..] : "", x);

    private static int Strncmp(string s, int p, string x)
    {
        for (int i = 0; i < x.Length; i++)
        {
            char a = S(s, p + i);
            if (a != x[i])
            {
                return a - x[i];
            }
        }
        return 0;
    }

    /// <summary><c>subtag_matches</c>: <paramref name="subtag"/> occurs in [p, limit) followed by a non-alphanumeric.</summary>
    private static bool SubtagMatches(string s, int p, int limit, string subtag)
    {
        if (limit - p < subtag.Length)
        {
            return false;
        }
        while (true)
        {
            int f = s.IndexOf(subtag, p, StringComparison.Ordinal);
            if (f < 0 || f >= limit)
            {
                return false;
            }
            if (!IsAlnum(S(s, f + subtag.Length)))
            {
                return true;
            }
            p = f + subtag.Length;
        }
    }

    /// <summary><c>lang_matches</c>.</summary>
    private static bool LangMatches(string s, int p, int limit, string spec)
    {
        if (limit - p < spec.Length)
        {
            return false;
        }
        return Strncmp(s, p, spec) == 0 && (S(s, p + spec.Length) is '\0' or '-');
    }

    private static uint Tag4(string s, int start, int len)
    {
        if (len <= 0)
        {
            return 0;
        }
        if (len > 4)
        {
            len = 4;
        }
        uint v = 0;
        int i = 0;
        for (; i < len && S(s, start + i) != '\0'; i++)
        {
            v = (v << 8) | (byte)S(s, start + i);
        }
        for (; i < 4; i++)
        {
            v = (v << 8) | ' ';
        }
        return v;
    }

    public static uint OldTagFromScript(Script script)
    {
        switch (script.Tag)
        {
            case 0: return DefaultScript;
            case 0x5A6D7468: return MathScript; // Zmth
            case 0x48697261: return 0x6B616E61; // Hira -> kana
            case 0x48726B74: return 0x6B616E61; // Hrkt -> kana
            case 0x4C616F6F: return 0x6C616F20; // Laoo -> 'lao '
            case 0x59696969: return 0x79692020; // Yiii -> 'yi  '
            case 0x4E6B6F6F: return 0x6E6B6F20; // Nkoo -> 'nko '
            case 0x56616969: return 0x76616920; // Vaii -> 'vai '
            default: return script.Tag | 0x20000000u;
        }
    }

    public static uint NewTagFromScript(Script script) => script.Tag switch
    {
        0x42656E67 => 0x626E6732, // Beng -> bng2
        0x44657661 => 0x64657632, // Deva -> dev2
        0x47756A72 => 0x676A7232, // Gujr -> gjr2
        0x47757275 => 0x67757232, // Guru -> gur2
        0x4B6E6461 => 0x6B6E6432, // Knda -> knd2
        0x4D6C796D => 0x6D6C6D32, // Mlym -> mlm2
        0x4F727961 => 0x6F727932, // Orya -> ory2
        0x54616D6C => 0x746D6C32, // Taml -> tml2
        0x54656C75 => 0x74656C32, // Telu -> tel2
        0x4D796D72 => 0x6D796D32, // Mymr -> mym2
        _ => DefaultScript,
    };

    private static void AllTagsFromScript(Script script, ref int count, Span<uint> tags)
    {
        int i = 0;
        uint newTag = NewTagFromScript(script);
        if (newTag != DefaultScript)
        {
            if (newTag != 0x6D796D32)
            {
                tags[i++] = (newTag & 0xFFFFFF00u) | '3';
            }
            if (count > i)
            {
                tags[i++] = newTag;
            }
        }
        if (count > i)
        {
            uint oldTag = OldTagFromScript(script);
            if (oldTag != DefaultScript)
            {
                tags[i++] = oldTag;
            }
        }
        count = i;
    }

    private static int BinarySearch(ReadOnlySpan<uint> keys, uint key)
    {
        int lo = 0, hi = keys.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (key < keys[mid])
            {
                hi = mid;
            }
            else if (key > keys[mid])
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    private static void TagsFromLanguage(string s, int limit, ref int count, Span<uint> tags)
    {
        if (TagsFromComplexLanguage(s, limit, ref count, tags))
        {
            return;
        }
        int dashPos = Strchr(s, 0, '-');
        int langStart = 0;
        if (dashPos >= 0 && limit >= 6)
        {
            int extlangEnd = Strchr(s, dashPos + 1, '-');
            int extLen = extlangEnd >= 0 ? extlangEnd - dashPos - 1 : s.Length - (dashPos + 1);
            if (extLen == 3 && char.IsAsciiLetter(S(s, dashPos + 1)))
            {
                langStart = dashPos + 1;
            }
        }
        int dash = Strchr(s, langStart, '-');
        int firstLen = dash >= 0 ? dash - langStart : limit - langStart;
        uint langTag = Tag4(s, langStart, firstLen);
        if (firstLen == 2)
        {
            int idx = BinarySearch(Languages2Keys, langTag);
            if (idx >= 0)
            {
                while (idx != 0 && Languages2Keys[idx] == Languages2Keys[idx - 1])
                {
                    idx--;
                }
                int i;
                for (i = 0; i < count && idx + i < Languages2Keys.Length && Languages2Values[idx + i] != 0 && Languages2Keys[idx + i] == Languages2Keys[idx]; i++)
                {
                    tags[i] = Languages2Values[idx + i];
                }
                count = i;
                return;
            }
        }
        else if (firstLen == 3)
        {
            int idx = BinarySearch(Languages3Keys, langTag);
            if (idx >= 0)
            {
                if (count > 0)
                {
                    tags[0] = Languages3Values[idx];
                    count = 1;
                }
                else
                {
                    count = 0;
                }
                return;
            }
            int m = BinarySearch(Languages3MultiKeys, langTag);
            if (m >= 0)
            {
                int i;
                for (i = 0; i < count && i < Languages3MultiCounts[m]; i++)
                {
                    tags[i] = Languages3MultiValues[Languages3MultiOffsets[m] + i];
                }
                count = i;
                return;
            }
            if (BinarySearch(Languages3Blocked, langTag) >= 0)
            {
                count = 0;
                return;
            }
            tags[0] = langTag & ~0x20202000u;
            count = 1;
            return;
        }
        int sEnd = dashPos >= 0 ? dashPos : s.Length;
        if (sEnd == 3)
        {
            tags[0] = Tag4(s, 0, sEnd) & ~0x20202000u;
            count = 1;
            return;
        }
        count = 0;
    }

    private static bool ParsePrivateUseSubtag(string s, int privateUse, ref int count, Span<uint> tags, string prefix, bool upper)
    {
        if (privateUse < 0 || count == 0)
        {
            return false;
        }
        int f = s.IndexOf(prefix, privateUse, StringComparison.Ordinal);
        if (f < 0)
        {
            return false;
        }
        int p = f + prefix.Length;
        Span<byte> tag = stackalloc byte[4];
        int i;
        if (S(s, p) == '-')
        {
            p++;
            for (i = 0; i < 8 && char.IsAsciiHexDigit(S(s, p + i)); i++)
            {
                int c = Convert.ToInt32(S(s, p + i).ToString(), 16);
                if (i % 2 == 0)
                {
                    tag[i / 2] = (byte)(c << 4);
                }
                else
                {
                    tag[i / 2] += (byte)c;
                }
            }
            if (i != 8)
            {
                return false;
            }
        }
        else
        {
            for (i = 0; i < 4 && IsAlnum(S(s, p + i)); i++)
            {
                char c = S(s, p + i);
                tag[i] = (byte)(upper ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
            }
            if (i == 0)
            {
                return false;
            }
            for (; i < 4; i++)
            {
                tag[i] = (byte)' ';
            }
        }
        tags[0] = ((uint)tag[0] << 24) | ((uint)tag[1] << 16) | ((uint)tag[2] << 8) | tag[3];
        if ((tags[0] & 0xDFDFDFDF) == DefaultScript)
        {
            tags[0] ^= ~0xDFDFDFDFu;
        }
        count = 1;
        return true;
    }

    /// <summary>Port of <c>hb_ot_tags_from_script_and_language</c>.</summary>
    public static void TagsFromScriptAndLanguage(Script script, Language language, ref int scriptCount, Span<uint> scriptTags, ref int languageCount, Span<uint> languageTags)
    {
        bool needsScript = true;
        if (language.IsInvalid)
        {
            languageCount = 0;
        }
        else
        {
            string s = language.Value!;
            int limit = -1;
            int privateUse = -1;
            if (S(s, 0) == 'x' && S(s, 1) == '-')
            {
                privateUse = 0;
            }
            else
            {
                int i;
                for (i = 1; i < s.Length; i++)
                {
                    if (S(s, i - 1) == '-' && S(s, i + 1) == '-')
                    {
                        if (s[i] == 'x')
                        {
                            privateUse = i;
                            if (limit < 0)
                            {
                                limit = i - 1;
                            }
                            break;
                        }
                        else if (limit < 0)
                        {
                            limit = i - 1;
                        }
                    }
                }
                if (limit < 0)
                {
                    limit = Math.Max(i, s.Length);
                }
            }
            needsScript = !ParsePrivateUseSubtag(s, privateUse, ref scriptCount, scriptTags, "-hbsc", upper: false);
            bool needsLanguage = !ParsePrivateUseSubtag(s, privateUse, ref languageCount, languageTags, "-hbot", upper: true);
            if (needsLanguage && languageCount > 0)
            {
                TagsFromLanguage(s, limit < 0 ? s.Length : limit, ref languageCount, languageTags);
            }
        }
        if (needsScript && scriptCount > 0)
        {
            AllTagsFromScript(script, ref scriptCount, scriptTags);
        }
    }

    /// <summary><c>hb_ot_tag_to_script</c>.</summary>
    public static Script ScriptFromOtTag(uint tag)
    {
        byte digit = (byte)tag;
        if (digit is (byte)'2' or (byte)'3')
        {
            return (tag & 0xFFFFFF32u) switch
            {
                0x626E6732u => Script.FromIso("Beng"),
                0x64657632u => Script.FromIso("Deva"),
                0x676A7232u => Script.FromIso("Gujr"),
                0x67757232u => Script.FromIso("Guru"),
                0x6B6E6432u => Script.FromIso("Knda"),
                0x6D6C6D32u => Script.FromIso("Mlym"),
                0x6F727932u => Script.FromIso("Orya"),
                0x746D6C32u => Script.FromIso("Taml"),
                0x74656C32u => Script.FromIso("Telu"),
                0x6D796D32u => Script.FromIso("Mymr"),
                _ => Script.Unknown,
            };
        }
        if (tag == DefaultScript)
        {
            return Script.Invalid;
        }
        if (tag == MathScript)
        {
            return Script.FromIso("Zmth");
        }
        if ((tag & 0x0000FF00u) == 0x00002000u)
        {
            tag |= (tag >> 8) & 0x0000FF00u;
        }
        if ((tag & 0x000000FFu) == 0x00000020u)
        {
            tag |= (tag >> 8) & 0x000000FFu;
        }
        return new Script(tag & ~0x20000000u);
    }
}
