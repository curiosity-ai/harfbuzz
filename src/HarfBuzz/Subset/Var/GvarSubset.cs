// Port of gvar_GVAR::subset (hb-ot-var-gvar-table.hh) without instancing.
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Var;

internal static class GvarSubset
{
    private const int GlyphVariationDataMinSize = 4;

    public static bool SubsetGvar(SubsetContext c) => Subset(c, 2);

    public static bool SubsetGVAR(SubsetContext c) => Subset(c, 3);

    private static uint GlyphCountMax(int countSize) => (1u << (8 * countSize)) - 1;

    private static bool Sanitize(ReadOnlySpan<byte> t, int countSize, uint numGlyphs)
    {
        int hdr = 18 + countSize;
        if (t.Length < hdr || R.U16(t, 0) != 1) return false;
        int axisCount = R.U16(t, 4), sharedCount = R.U16(t, 6);
        long shared = R.U32(t, 8);
        if (shared + ((long)axisCount * sharedCount * 2) > t.Length) return false;
        bool isLong = (R.U16(t, 12 + countSize) & 1) != 0;
        return hdr + ((long)(isLong ? 4 : 2) * (numGlyphs + 1)) <= t.Length;
    }

    private static uint GetOffset(ReadOnlySpan<byte> t, int countSize, uint glyphCount, uint i)
    {
        if (i > glyphCount) return 0;
        int offs = 18 + countSize;
        bool isLong = (R.U16(t, 12 + countSize) & 1) != 0;
        return isLong ? R.U32(t, offs + ((int)i * 4)) : R.U16(t, offs + ((int)i * 2)) * 2u;
    }

    private static (int Start, int Length) GlyphVarDataBytes(ReadOnlySpan<byte> t, int countSize, uint glyphCount, uint glyph)
    {
        uint start = GetOffset(t, countSize, glyphCount, glyph), end = GetOffset(t, countSize, glyphCount, glyph + 1);
        if (end < start) return (0, 0);
        long data = R.U32(t, 14 + countSize);
        // blob.sub_array (dataZ).sub_array (start, length), clamped to the blob.
        long s = Math.Min(data, t.Length);
        long avail = t.Length - s;
        long s2 = Math.Min(start, avail);
        long len = Math.Min(end - start, avail - s2);
        return len >= GlyphVariationDataMinSize ? ((int)(s + s2), (int)len) : (0, 0);
    }

    private static bool Subset(SubsetContext c, int countSize)
    {
        SubsetPlan plan = c.Plan;
        byte[] t = c.SourceArray;
        uint srcGlyphs = (uint)plan.Source.GlyphCount;
        if (!Sanitize(t, countSize, srcGlyphs)) return false;
        if (plan.AllAxesPinned) return false;
        if (plan.HasNormalizedCoords) return false; // TODO(instancer): gvar instantiate.

        uint glyphCount = R.U32(t, 0) != 0 ? srcGlyphs : 0;
        Serializer s = c.Serializer;
        int hdr = 18 + countSize;
        int outp = s.AllocateSize(hdr);
        if (outp < 0) return false;
        s.PutU16(outp, 1);
        s.PutU16(outp + 2, 0);
        int axisCount = R.U16(t, 4), sharedTupleCount = R.U16(t, 6);
        s.PutU16(outp + 4, (uint)axisCount);
        s.PutU16(outp + 6, (uint)sharedTupleCount);
        uint numGlyphs = plan.NumOutputGlyphs;
        uint gc = Math.Min(GlyphCountMax(countSize), numGlyphs);
        if (countSize == 2) s.PutU16(outp + 12, gc);
        else s.PutU24(outp + 12, gc);

        // TODO(avar2): cull_tuple_variations for avar2 partial instancing.
        List<(uint New, uint Old)> list = plan.NewToOldGidList;
        int first = list.Count > 0 && list[0].New == 0 && (plan.Flags & SubsetFlags.NotdefOutline) == 0 ? 1 : 0;
        uint subsetDataSize = 0, paddingSize = 0;
        for (int k = first; k < list.Count; k++)
        {
            uint size = (uint)GlyphVarDataBytes(t, countSize, glyphCount, list[k].Old).Length;
            if (size % 2 != 0)
            {
                size++;
                paddingSize++;
            }
            subsetDataSize += size;
        }

        bool longOffset = subsetDataSize > 0x1FFFEu || (plan.Flags & SubsetFlags.IftbRequirements) != 0;
        s.PutU16(outp + 12 + countSize, longOffset ? 1u : 0u);

        int offsetsSize = (longOffset ? 4 : 2) * ((int)numGlyphs + 1);
        int offsets = s.AllocateSize(offsetsSize, false);
        if (offsets < 0) return false;

        int sharedTuples = (int)R.U32(t, 8);
        if (sharedTupleCount == 0 || sharedTuples == 0)
        {
            s.PutU32(outp + 8, (uint)(offsets + offsetsSize - outp));
        }
        else
        {
            int sharedSize = 2 * axisCount * sharedTupleCount;
            int tuples = s.AllocateSize(sharedSize);
            if (tuples < 0) return false;
            s.PutU32(outp + 8, (uint)(tuples - outp));
            t.AsSpan(sharedTuples, sharedSize).CopyTo(s.Span(tuples, sharedSize));
        }

        if (longOffset) subsetDataSize -= paddingSize;
        int subsetData = s.AllocateSize(subsetDataSize, false);
        if (subsetData < 0) return false;
        s.PutU32(outp + 14 + countSize, (uint)(subsetData - outp));

        void PutOffset(int index, uint value)
        {
            if (longOffset) s.PutU32(offsets + (index * 4), value);
            else s.PutU16(offsets + (index * 2), value / 2);
        }

        PutOffset(0, 0);
        offsets += longOffset ? 4 : 2;
        uint glyphOffset = 0;
        uint last = 0;
        for (int k = first; k < list.Count; k++)
        {
            (uint gid, uint oldGid) = list[k];
            for (; last < gid; last++) PutOffset((int)last, glyphOffset);
            (int start, int length) = GlyphVarDataBytes(t, countSize, glyphCount, oldGid);
            t.AsSpan(start, length).CopyTo(s.Span(subsetData, length));
            subsetData += length;
            glyphOffset += (uint)length;
            if (!longOffset && length % 2 != 0)
            {
                s.PutU8(subsetData, 0);
                subsetData++;
                glyphOffset++;
            }
            PutOffset((int)gid, glyphOffset);
            last++;
        }
        for (; last < numGlyphs; last++) PutOffset((int)last, glyphOffset);
        return true;
    }
}
