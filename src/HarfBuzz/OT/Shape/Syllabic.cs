// Port of hb-ot-shaper-syllabic.cc/.hh and the syllable helpers of hb-ot-layout.hh.
namespace HarfBuzz.OT.Shape;

internal static class Syllabic
{
    public const int MaxSyllableLength = 64;

    /// <summary><c>_hb_next_syllable</c>.</summary>
    public static int NextSyllable(Buffer buffer, int start)
    {
        GlyphInfo[] info = buffer.Info;
        int count = start + Math.Min(buffer.Len - start, MaxSyllableLength);
        byte syllable = info[start].Syllable;
        while (++start < count && syllable == info[start].Syllable)
        {
        }
        return start;
    }

    public static bool InsertDottedCircles(Font font, Buffer buffer, uint brokenSyllableType, byte dottedCircleCategory,
        int rephaCategory = -1, int dottedCirclePosition = -1, int raCategory = -1, int halantCategory = -1)
    {
        if ((buffer.Flags & BufferFlags.DoNotInsertDottedCircle) != 0)
        {
            return false;
        }
        if ((buffer.ScratchFlags & ScratchFlags.HasBrokenSyllable) == 0)
        {
            return false;
        }
        if (!font.TryGetNominalGlyph(0x25CCu, out uint dottedCircleGlyph))
        {
            return false;
        }
        var dottedCircle = new GlyphInfo { Codepoint = 0x25CCu };
        dottedCircle.ShaperCategory = dottedCircleCategory;
        if (dottedCirclePosition != -1)
        {
            dottedCircle.ShaperAuxiliary = (byte)dottedCirclePosition;
        }
        dottedCircle.Codepoint = dottedCircleGlyph;
        buffer.ClearOutput();
        buffer.Idx = 0;
        uint lastSyllable = 0;
        while (buffer.Idx < buffer.Len && buffer.Successful)
        {
            uint syllable = buffer.Cur().Syllable;
            if (lastSyllable != syllable && (syllable & 0x0F) == brokenSyllableType)
            {
                lastSyllable = syllable;
                GlyphInfo ginfo = dottedCircle;
                ginfo.Cluster = buffer.Cur().Cluster;
                ginfo.Mask = buffer.Cur().Mask;
                ginfo.Syllable = buffer.Cur().Syllable;
                if (rephaCategory != -1)
                {
                    while (buffer.Idx < buffer.Len && buffer.Successful && lastSyllable == buffer.Cur().Syllable &&
                        buffer.Cur().ShaperCategory == (uint)rephaCategory)
                    {
                        buffer.NextGlyph();
                    }
                }
                if (raCategory != -1 && buffer.Idx + 1 < buffer.Len && buffer.Successful &&
                    buffer.Cur().ShaperCategory == (uint)raCategory && lastSyllable == buffer.Cur(1).Syllable &&
                    buffer.Cur(1).ShaperCategory == (uint)halantCategory)
                {
                    buffer.NextGlyph();
                    buffer.NextGlyph();
                }
                buffer.OutputInfo(ginfo);
            }
            else
            {
                buffer.NextGlyph();
            }
        }
        buffer.Sync();
        return true;
    }

    /// <summary><c>hb_syllabic_record_cut</c>.</summary>
    public static void RecordCut(Buffer buffer, int start, int end)
    {
        if (end - start >= MaxSyllableLength)
        {
            RecordCutSlow(buffer, start, end);
        }
    }

    private static void RecordCutSlow(Buffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;
        int count = buffer.Len;
        uint syllable = info[start].Syllable;
        if (end == count || info[end].Syllable != syllable)
        {
            return;
        }
        int syllableEnd = end;
        while (syllableEnd < count && info[syllableEnd].Syllable == syllable)
        {
            syllableEnd++;
        }
        buffer.MergeClusters(start, syllableEnd);
        uint prevSerial = start != 0 ? (uint)info[start - 1].Syllable >> 4 : 0;
        uint lastSerial = syllable >> 4;
        Span<uint> serials = stackalloc uint[2];
        uint serial = 1;
        for (int j = 0; j < 2; j++)
        {
            while (serial == prevSerial || serial == lastSerial)
            {
                serial++;
            }
            serials[j] = serial++;
        }
        int k = 0;
        for (; syllableEnd - start > MaxSyllableLength; start = end, k ^= 1)
        {
            end = start + MaxSyllableLength;
            byte v = (byte)((serials[k] << 4) | (syllable & 0x0F));
            for (int i = start; i < end; i++)
            {
                info[i].Syllable = v;
            }
        }
    }

    /// <summary><c>hb_syllabic_clear_var</c>: the syllable byte is free again (for the context class caches).</summary>
    public static bool ClearVar(ShapePlan plan, Font font, Buffer buffer)
    {
        buffer.SyllableAllocated = false;
        return false;
    }

    /// <summary><c>_hb_clear_substitution_flags</c>.</summary>
    public static bool ClearSubstitutionFlags(ShapePlan plan, Font font, Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            Layout.GlyphInfoProps.ClearSubstituted(ref info[i]);
        }
        return false;
    }
}
