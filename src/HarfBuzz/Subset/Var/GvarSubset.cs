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
        if (plan.HasNormalizedCoords) return Instantiate(c, t, countSize, srcGlyphs);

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

        List<(uint New, uint Old)> list = plan.NewToOldGidList;
        int first = list.Count > 0 && list[0].New == 0 && (plan.Flags & SubsetFlags.NotdefOutline) == 0 ? 1 : 0;

        // avar2 partial instancing: cull tuple variations whose region falls outside the reachable ranges.
        // Rewritten glyph data is kept per new gid; untouched glyphs are copied verbatim.
        Dictionary<uint, byte[]> culled = [];
        if (plan.HasAvar2 && plan.Avar2ReachableRanges.Count != 0)
        {
            int sharedOff = (int)R.U32(t, 8);
            ReadOnlySpan<byte> sharedTuplesArray = sharedOff + ((long)sharedTupleCount * axisCount * 2) <= t.Length
                ? t.AsSpan(sharedOff, sharedTupleCount * axisCount * 2) : default;
            long budget = t.Length;
            for (int k = first; k < list.Count; k++)
            {
                (int start, int length) = GlyphVarDataBytes(t, countSize, glyphCount, list[k].Old);
                if (length < GlyphVariationDataMinSize) continue;
                if ((budget -= length) < 0)
                {
                    // Fail the table rather than let the serializer retry it.
                    s.Err(SerializeError.Other);
                    return false;
                }
                if (CullTupleVariations(t.AsSpan(start, length), axisCount, sharedTuplesArray, plan, out byte[] rewritten))
                    culled[list[k].New] = rewritten;
            }
        }

        uint subsetDataSize = 0, paddingSize = 0;
        for (int k = first; k < list.Count; k++)
        {
            uint size = culled.TryGetValue(list[k].New, out byte[]? cv) ? (uint)cv.Length
                : (uint)GlyphVarDataBytes(t, countSize, glyphCount, list[k].Old).Length;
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
            ReadOnlySpan<byte> data;
            if (culled.TryGetValue(gid, out byte[]? cv)) data = cv;
            else
            {
                (int start, int len) = GlyphVarDataBytes(t, countSize, glyphCount, oldGid);
                data = t.AsSpan(start, len);
            }
            int length = data.Length;
            data.CopyTo(s.Span(subsetData, length));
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

    /// <summary>
    /// <c>GlyphVariationData::cull_tuple_variations</c>: the data without the tuples a partial avar2 instance can never
    /// reach (possibly empty); false when nothing is culled or the data is malformed (the original is kept).
    /// </summary>
    private static bool CullTupleVariations(ReadOnlySpan<byte> d, int axisCount, ReadOnlySpan<byte> sharedTuples, SubsetPlan plan,
        out byte[] result)
    {
        result = [];
        List<int> sharedIndices = [];
        TupleVariationReader.Iterator it = new(d, 0, d.Length, axisCount, 0);
        if (!it.GetSharedIndices(sharedIndices) || !it.IsValid()) return false;
        int serializedBase = R.U16(d, 2);
        int sharedPointsEnd = it.SerializedData;
        if (serializedBase > d.Length || sharedPointsEnd < serializedBase || sharedPointsEnd > d.Length) return false;

        List<(int Header, int HeaderSize, int Data, int DataSize)> kept = [];
        int total = 0, keptHeadersSize = 0, keptDataSize = 0;
        do
        {
            int header = it.Current;
            int headerSize = TupleVariationReader.HeaderSize(d, header, axisCount);
            int dataSize = it.DataSize;
            int tupleData = it.SerializedData;
            if (tupleData < serializedBase || tupleData > d.Length || dataSize > d.Length - tupleData) return false;
            SortedDictionary<uint, AxisRange> axisTuples = [];
            if (!TupleVariations.UnpackAxisTuples(d, header, axisCount, sharedTuples, plan.AxesOldIndexTagMap, axisTuples)) return false;
            total++;
            if (!Avar2Culling.RegionIsDead(axisTuples, plan.Avar2ReachableRanges))
            {
                kept.Add((header, headerSize, tupleData, dataSize));
                keptHeadersSize += headerSize;
                keptDataSize += dataSize;
            }
        } while (it.MoveToNext());

        if (kept.Count == total) return false; // nothing to cull
        if (kept.Count == 0) return true; // everything culled: no variation data

        int sharedPointsSize = sharedPointsEnd - serializedBase;
        int dataOffset = 4 + keptHeadersSize;
        byte[] o = new byte[dataOffset + sharedPointsSize + keptDataSize];
        uint count = (uint)kept.Count | (it.HasSharedPoints ? 0x8000u : 0u);
        o[0] = (byte)(count >> 8);
        o[1] = (byte)count;
        o[2] = (byte)(dataOffset >> 8);
        o[3] = (byte)dataOffset;
        int p = 4;
        foreach ((int h, int hs, int _, int _) in kept)
        {
            d.Slice(h, hs).CopyTo(o.AsSpan(p));
            p += hs;
        }
        d.Slice(serializedBase, sharedPointsSize).CopyTo(o.AsSpan(p));
        p += sharedPointsSize;
        foreach ((int _, int _, int data, int ds) in kept)
        {
            d.Slice(data, ds).CopyTo(o.AsSpan(p));
            p += ds;
        }
        result = o;
        return true;
    }

    /// <summary><c>gvar_GVAR::instantiate</c> with <c>glyph_variations_t</c>.</summary>
    private static bool Instantiate(SubsetContext c, byte[] t, int countSize, uint srcGlyphs)
    {
        SubsetPlan plan = c.Plan;
        uint glyphCount = R.U32(t, 0) != 0 ? srcGlyphs : 0;
        int axisCount = R.U16(t, 4), sharedTupleCount = R.U16(t, 6);
        int sharedTuplesOff = (int)R.U32(t, 8);
        ReadOnlySpan<byte> sharedTuples = sharedTuplesOff + ((long)sharedTupleCount * axisCount * 2) <= t.Length
            ? t.AsSpan(sharedTuplesOff, sharedTupleCount * axisCount * 2) : default;

        // decompile_glyph_variations / create_from_glyphs_var_data
        List<(uint New, uint Old)> list = plan.NewToOldGidList;
        List<TupleVariations> glyphVariations = new(list.Count);
        long budget = Math.Max((long)t.Length * 64, 1L << 20);
        List<int> sharedIndices = [];
        for (int k = 0; k < list.Count; k++)
        {
            (uint newGid, uint oldGid) = list[k];
            TupleVariations vars = new();
            (int start, int length) = k == 0 && newGid == 0 && (plan.Flags & SubsetFlags.NotdefOutline) == 0
                ? (0, 0) : GlyphVarDataBytes(t, countSize, glyphCount, oldGid);
            if (!plan.NewGidContourPointsMap.TryGetValue(newGid, out List<ContourPoint>? allPoints)) return false;
            if (length == 0 || (R.U16(t, start) & TupleVariationReader.CountMask) == 0 || allPoints.Count == 0)
            {
                glyphVariations.Add(vars);
                continue;
            }
            ReadOnlySpan<byte> d = t.AsSpan(start, length);
            TupleVariationReader.Iterator it = new(d, 0, d.Length, axisCount, 0);
            if (!it.GetSharedIndices(sharedIndices) || !it.IsValid())
            {
                glyphVariations.Add(vars);
                continue;
            }
            bool isComposite = plan.CompositeNewGids.Contains(newGid);
            if (!vars.CreateFromTupleVarData(d, ref it, axisCount, allPoints.Count, true, plan.AxesOldIndexTagMap, sharedIndices, sharedTuples,
                    isComposite, ref budget))
                return false;
            glyphVariations.Add(vars);
        }

        // glyph_variations_t::instantiate
        bool iupOptimize = (plan.Flags & SubsetFlags.OptimizeIupDeltas) != 0;
        for (int i = 0; i < list.Count; i++)
        {
            List<ContourPoint> allPoints = plan.NewGidContourPointsMap[list[i].New];
            if (iupOptimize) allPoints = [.. allPoints];
            // avar2 partial instancing: cull unreachable tuples.
            if (plan.HasAvar2 && plan.Avar2ReachableRanges.Count != 0) glyphVariations[i].CullUnreachable(plan.Avar2ReachableRanges);
            if (!glyphVariations[i].Instantiate(plan.AxesLocation, plan.AxesTripleDistances, allPoints, iupOptimize)) return false;
        }

        // compile_bytes: shared tuples first.
        Dictionary<string, int> sharedTuplesIdxMap = [];
        List<short[]> compiledSharedTuples = [];
        Dictionary<string, (short[] Coords, int Count, int Order)> coordsCount = [];
        foreach (TupleVariations vars in glyphVariations)
        {
            foreach (TupleDelta var in vars.TupleVars)
            {
                var.CompileCoords(plan.AxesIndexMap, plan.AxesOldIndexTagMap);
                string key = TupleDelta.CoordsKey(var.CompiledPeakCoords);
                coordsCount[key] = coordsCount.TryGetValue(key, out var e) ? (e.Coords, e.Count + 1, e.Order) : (var.CompiledPeakCoords, 1, coordsCount.Count);
            }
        }
        List<(string Key, short[] Coords, int Count)> shared = [];
        foreach (KeyValuePair<string, (short[] Coords, int Count, int Order)> kv in coordsCount)
            if (kv.Value.Count > 1) shared.Add((kv.Key, kv.Value.Coords, kv.Value.Count));
        if (coordsCount.Count == 0)
        {
            // No tuple at all: compile_shared_tuples fails, as HarfBuzz's does on an empty map.
            return false;
        }
        shared.Sort(static (a, b) =>
        {
            if (a.Count != b.Count) return b.Count - a.Count;
            // b->first->as_array ().cmp (a->first->as_array ()): length, then the big-endian bytes.
            if (a.Coords.Length != b.Coords.Length) return a.Coords.Length - b.Coords.Length;
            for (int i = 0; i < a.Coords.Length; i++)
            {
                int ah = (ushort)a.Coords[i] >> 8, bh = (ushort)b.Coords[i] >> 8;
                if (ah != bh) return ah - bh;
                int al = (ushort)a.Coords[i] & 0xFF, bl = (ushort)b.Coords[i] & 0xFF;
                if (al != bl) return al - bl;
            }
            return 0;
        });
        int sharedCount = Math.Min(0x1000, shared.Count);
        for (int i = 0; i < sharedCount; i++)
        {
            sharedTuplesIdxMap[shared[i].Key] = i;
            compiledSharedTuples.Add(shared[i].Coords);
        }
        foreach (TupleVariations vars in glyphVariations)
            if (!vars.CompileBytes(plan.AxesIndexMap, plan.AxesOldIndexTagMap, true, true, sharedTuplesIdxMap)) return false;

        // serialize
        Serializer s = c.Serializer;
        int hdr = 18 + countSize;
        int outp = s.AllocateSize(hdr);
        if (outp < 0) return false;
        s.PutU16(outp, 1);
        s.PutU16(outp + 2, 0);
        s.PutU16(outp + 4, (uint)plan.AxesIndexMap.Count);
        uint numGlyphs = plan.NumOutputGlyphs;
        uint gc = Math.Min(GlyphCountMax(countSize), numGlyphs);
        if (countSize == 2) s.PutU16(outp + 12, gc);
        else s.PutU24(outp + 12, gc);
        long glyphVarDataSize = 0;
        foreach (TupleVariations v in glyphVariations) glyphVarDataSize += v.CompiledByteSize;
        bool longOffset = glyphVarDataSize > 0x1FFFEu || (plan.Flags & SubsetFlags.IftbRequirements) != 0;
        s.PutU16(outp + 12 + countSize, longOffset ? 1u : 0u);
        int offsetsSize = (longOffset ? 4 : 2) * ((int)numGlyphs + 1);
        int offsets = s.AllocateSize(offsetsSize, false);
        if (offsets < 0) return false;
        s.PutU16(outp + 6, (uint)sharedCount);
        if (sharedCount == 0)
        {
            s.PutU32(outp + 8, (uint)(offsets + offsetsSize - outp));
        }
        else
        {
            int tuplesPos = s.HeadPos;
            foreach (short[] coords in compiledSharedTuples)
            {
                foreach (short v in coords)
                {
                    if (s.WriteU16((ushort)v) < 0) return false;
                }
            }
            s.PutU32(outp + 8, (uint)(tuplesPos - outp));
        }
        int dataStart = s.HeadPos;
        s.PutU32(outp + 14 + countSize, (uint)(dataStart - outp));

        void PutOffset(int index, uint value)
        {
            if (longOffset) s.PutU32(offsets + (index * 4), value);
            else s.PutU16(offsets + (index * 2), value / 2);
        }

        PutOffset(0, 0);
        offsets += longOffset ? 4 : 2;
        uint glyphOffset = 0, last = 0;
        for (int idx = 0; idx < list.Count; idx++)
        {
            uint gid = list[idx].New;
            for (; last < gid; last++) PutOffset((int)last, glyphOffset);
            int before = s.Length;
            if (!glyphVariations[idx].Serialize(s, true)) return false;
            glyphOffset += (uint)(s.Length - before);
            PutOffset((int)gid, glyphOffset);
            last++;
        }
        for (; last < numGlyphs; last++) PutOffset((int)last, glyphOffset);
        return !s.InError;
    }
}
