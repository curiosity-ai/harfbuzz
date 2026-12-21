// Hand-written half of the Indic, Khmer and Myanmar syllable machines (the found_syllable and
// found_joiner_run macros of hb-ot-shaper-*-machine.hh).
namespace HarfBuzz.OT.Shape;

internal static partial class IndicMachine
{
    private static void FoundSyllable(GlyphInfo[] info, int ts, int te, SyllableType type, ref uint serial)
    {
        for (int i = ts; i < te; i++)
        {
            info[i].Syllable = (byte)((serial << 4) | (byte)type);
        }
        serial++;
        if (serial == 16)
        {
            serial = 1;
        }
    }

    private static void FoundJoinerRun(GlyphInfo[] info, ref int ts, ref int te, ref int p, SyllableType type, ref uint serial)
    {
        for (te = ts + 1; te <= p; ts++, te++)
        {
            FoundSyllable(info, ts, te, type, ref serial);
        }
        p--;
    }

    public static void FindSyllables(Buffer buffer) => FindSyllablesCore(buffer);
}

internal static partial class KhmerMachine
{
    private static void FoundSyllable(GlyphInfo[] info, int ts, int te, SyllableType type, ref uint serial)
    {
        for (int i = ts; i < te; i++)
        {
            info[i].Syllable = (byte)((serial << 4) | (byte)type);
        }
        serial++;
        if (serial == 16)
        {
            serial = 1;
        }
    }

    private static void FoundJoinerRun(GlyphInfo[] info, ref int ts, ref int te, ref int p, SyllableType type, ref uint serial)
    {
        for (te = ts + 1; te <= p; ts++, te++)
        {
            FoundSyllable(info, ts, te, type, ref serial);
        }
        p--;
    }

    public static void FindSyllables(Buffer buffer) => FindSyllablesCore(buffer);
}

internal static partial class MyanmarMachine
{
    private static void FoundSyllable(GlyphInfo[] info, int ts, int te, SyllableType type, ref uint serial)
    {
        for (int i = ts; i < te; i++)
        {
            info[i].Syllable = (byte)((serial << 4) | (byte)type);
        }
        serial++;
        if (serial == 16)
        {
            serial = 1;
        }
    }

    public static void FindSyllables(Buffer buffer) => FindSyllablesCore(buffer);
}
