// Port of hb-ot-name-language-static.hh: name table language IDs to BCP 47 languages.
namespace HarfBuzz.OT;

internal static partial class NameLanguage
{
    /// <summary><c>_hb_ot_name_language_for_ms_code</c>.</summary>
    public static Language ForMsCode(uint code) => For(code, MsCodes, MsCodesLanguages);

    /// <summary><c>_hb_ot_name_language_for_mac_code</c>.</summary>
    public static Language ForMacCode(uint code) => For(code, MacCodes, MacCodesLanguages);

    private static Language For(uint code, ReadOnlySpan<ushort> codes, string[] languages)
    {
        int lo = 0, hi = codes.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (code < codes[mid])
            {
                hi = mid - 1;
            }
            else if (code > codes[mid])
            {
                lo = mid + 1;
            }
            else
            {
                return Language.FromString(languages[mid]);
            }
        }
        return Language.Invalid;
    }
}
