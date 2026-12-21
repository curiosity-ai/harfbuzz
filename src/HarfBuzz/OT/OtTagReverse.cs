// Port of hb_ot_tag_to_language and hb_ot_tags_to_script_and_language (hb-ot-tag.cc).
using System.Globalization;

namespace HarfBuzz.OT;

internal static partial class OtTag
{
    private static string TagChars(uint tag, int length)
    {
        Span<char> buf = stackalloc char[4];
        for (int i = 0; i < 4; i++)
        {
            buf[i] = (char)((tag >> (24 - (8 * i))) & 0xFF);
        }
        return new string(buf[..length]);
    }

    /// <summary><c>hb_ot_tag_to_language</c>.</summary>
    public static Language TagToLanguage(uint tag)
    {
        if (tag == DefaultLanguage)
        {
            return Language.Invalid;
        }
        if (AmbiguousTagToLanguage(tag) is string ambiguous)
        {
            return Language.FromString(ambiguous);
        }
        for (int i = 0; i < Languages2Values.Length; i++)
        {
            if (Languages2Values[i] == tag)
            {
                return Language.FromString(TagChars(Languages2Keys[i], 2));
            }
        }
        for (int i = 0; i < Languages3Values.Length; i++)
        {
            if (Languages3Values[i] == tag)
            {
                return Language.FromString(TagChars(Languages3Keys[i], 3));
            }
        }
        for (int i = 0; i < Languages3MultiKeys.Length; i++)
        {
            for (int j = 0; j < Languages3MultiCounts[i]; j++)
            {
                if (Languages3MultiValues[Languages3MultiOffsets[i] + j] == tag)
                {
                    return Language.FromString(TagChars(Languages3MultiKeys[i], 3));
                }
            }
        }
        // A custom language "x-hbot-AABBCCDD", prefixed with the lower-cased tag when it looks like ISO 639-3.
        static bool IsAlpha(uint c) => (c | 0x20) is >= 'a' and <= 'z';
        string custom = "x-hbot-" + tag.ToString("x8", CultureInfo.InvariantCulture);
        if (IsAlpha(tag >> 24) && IsAlpha((tag >> 16) & 0xFF) && IsAlpha((tag >> 8) & 0xFF) && (tag & 0xFF) == ' ')
        {
            custom = TagChars(tag, 3).ToLowerInvariant() + "-" + custom;
        }
        return Language.FromString(custom);
    }

    /// <summary><c>hb_ot_tags_to_script_and_language</c>.</summary>
    public static (Script Script, Language Language) TagsToScriptAndLanguage(uint scriptTag, uint languageTag)
    {
        Script script = ScriptFromOtTag(scriptTag);
        Span<uint> primary = stackalloc uint[1];
        int scriptCount = 1, languageCount = 0;
        TagsFromScriptAndLanguage(script, Language.Invalid, ref scriptCount, primary, ref languageCount, []);
        Language language = TagToLanguage(languageTag);
        string? lang = language.Value;
        if (lang is not null && (scriptCount == 0 || primary[0] != scriptTag))
        {
            var sb = new System.Text.StringBuilder(lang);
            if (lang.Length < 2 || lang[0] != 'x' || lang[1] != '-')
            {
                sb.Append("-x");
            }
            sb.Append("-hbsc-").Append(scriptTag.ToString("x8", CultureInfo.InvariantCulture));
            language = Language.FromString(sb.ToString());
        }
        return (script, language);
    }
}
