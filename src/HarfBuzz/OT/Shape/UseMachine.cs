// Hand-written half of the USE syllable machine (the found_syllable macro and machine_index_t of
// hb-ot-shaper-use-machine.hh); the tables and executor are in UseMachine.Generated.cs.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

internal static partial class UseMachine
{
    private static byte Cat(GlyphInfo[] info, int[] map, int p) => info[map[p]].ShaperCategory;

    private static void FoundSyllable(GlyphInfo[] info, int[] map, int ts, int te, SyllableType type, ref uint serial)
    {
        for (int i = map[ts]; i < map[te]; i++)
        {
            info[i].Syllable = (byte)((serial << 4) | (byte)type);
        }
        serial++;
        if (serial == 16)
        {
            serial = 1;
        }
    }

    private static bool NotCcsDefaultIgnorable(in GlyphInfo i) => i.ShaperCategory != CGJ;

    public static void FindSyllables(Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        int len = buffer.Len;
        int[] map = System.Buffers.ArrayPool<int>.Shared.Rent(len + 1);
        int n = 0;
        for (int i = 0; i < len; i++)
        {
            if (!NotCcsDefaultIgnorable(info[i]))
            {
                continue;
            }
            if (info[i].ShaperCategory == ZWNJ)
            {
                bool keep = true;
                for (int j = i + 1; j < len; j++)
                {
                    if (NotCcsDefaultIgnorable(info[j]))
                    {
                        keep = !GlyphInfoProps.IsUnicodeMark(info[j]);
                        break;
                    }
                }
                if (!keep)
                {
                    continue;
                }
            }
            map[n++] = i;
        }
        map[n] = len;
        FindSyllablesCore(buffer, map, n);
        System.Buffers.ArrayPool<int>.Shared.Return(map);
    }
}
