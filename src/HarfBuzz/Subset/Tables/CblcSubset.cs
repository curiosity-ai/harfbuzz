// Port of the subset() methods of OT/Color/CBDT/CBDT.hh (CBLC and CBDT, built together).
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

internal static class CblcSubset
{
    private const long MaxCopyFactor = 64;

    private sealed class DedupEntry
    {
        public int Base, LStart, LCount, Previous;
        public (uint Format, int Hash) Key;
    }

    /// <summary><c>cbdt_dedup_context_t</c>.</summary>
    private sealed class Dedup
    {
        public readonly Dictionary<(uint, int), int> Map = [];
        public readonly List<DedupEntry> Entries = [];
        public readonly List<uint> Lengths = [];
        public long Budget = long.MaxValue;

        public static (uint, int) Hash(uint imageFormat, List<byte> data, List<uint> lengths)
        {
            HashCode h = default;
            foreach (byte b in data) h.Add(b);
            foreach (uint l in lengths) h.Add(l);
            return (imageFormat, h.ToHashCode());
        }

        public bool Find((uint, int) key, List<byte> data, List<uint> lengths, List<byte> cbdtPrime, out int baseOffset)
        {
            baseOffset = 0;
            if (!Map.TryGetValue(key, out int idx)) return false;
            DedupEntry e = Entries[idx];
            if (e.LCount != lengths.Count) return false;
            if (e.Base + data.Count > cbdtPrime.Count) return false;
            for (int i = 0; i < data.Count; i++) if (cbdtPrime[e.Base + i] != data[i]) return false;
            for (int i = 0; i < lengths.Count; i++) if (Lengths[e.LStart + i] != lengths[i]) return false;
            baseOffset = e.Base;
            return true;
        }

        public void Add((uint, int) key, int baseOffset, List<uint> lengths)
        {
            DedupEntry e = new() { Base = baseOffset, LStart = Lengths.Count, LCount = lengths.Count, Previous = Map.TryGetValue(key, out int prev) ? prev : -1, Key = key };
            Entries.Add(e);
            Lengths.AddRange(lengths);
            Map[key] = Entries.Count - 1;
        }

        public (int, int) Snapshot() => (Entries.Count, Lengths.Count);

        public void Revert((int Entries, int Lengths) snap)
        {
            for (int i = Entries.Count; i > snap.Entries; i--)
            {
                DedupEntry e = Entries[i - 1];
                if (e.Previous < 0) Map.Remove(e.Key);
                else if (Map.ContainsKey(e.Key)) Map[e.Key] = e.Previous;
            }
            Entries.RemoveRange(snap.Entries, Entries.Count - snap.Entries);
            Lengths.RemoveRange(snap.Lengths, Lengths.Count - snap.Lengths);
        }
    }

    private sealed class SizeContext
    {
        public byte[] Cbdt = [];
        public List<byte> CbdtPrime = [];
        public uint Size;
        public uint NumTables;
        public uint StartGlyph, EndGlyph;
        public Dedup? Dedup;
    }

    private struct Record
    {
        public uint First, Last;
    }

    public static bool Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (t.Length < 8 || R.U16(t, 0) is not (2 or 3)) return false;
        Serializer s = c.Serializer;
        List<byte> cbdtPrime = [];
        int root = s.AllocateSize(8);
        if (root < 0) return false;
        s.PutU32(root, R.U32(t, 0));

        byte[] cbdt = c.Plan.Source.Table(OtTags.Cbdt).ToArray();
        if (cbdt.Length < 4 || R.U16(cbdt, 0) is not (2 or 3)) return false;
        cbdtPrime.AddRange(cbdt.AsSpan(0, 4).ToArray());

        Dedup dedup = new() { Budget = cbdt.Length * MaxCopyFactor };
        uint n = R.U32(t, 4);
        uint outCount = 0;
        for (uint i = 0; i < n; i++)
        {
            int table = 8 + (int)(i * 48);
            if (!R.Has(t, table, 48)) break;
            outCount++;
            s.PutU32(root + 4, outCount);
            Serializer.Snapshot snap = s.TakeSnapshot();
            int cbdtLen = cbdtPrime.Count;
            var dsnap = dedup.Snapshot();
            if (!BitmapSizeTableSubset(c, t, table, cbdt, cbdtPrime, dedup))
            {
                outCount--;
                s.Revert(snap);
                s.PutU32(root + 4, outCount);
                cbdtPrime.RemoveRange(cbdtLen, cbdtPrime.Count - cbdtLen);
                dedup.Revert(dsnap);
            }
        }
        return c.Plan.AddTable(OtTags.Cbdt, [.. cbdtPrime]);
    }

    private static bool BitmapSizeTableSubset(SubsetContext c, ReadOnlySpan<byte> t, int table, byte[] cbdt, List<byte> cbdtPrime, Dedup dedup)
    {
        Serializer s = c.Serializer;
        int outTable = s.Embed(t.Slice(table, 48));
        if (outTable < 0) return false;
        SizeContext ctx = new()
        {
            Cbdt = cbdt,
            CbdtPrime = cbdtPrime,
            Size = R.U32(t, table + 4),
            NumTables = R.U32(t, table + 8),
            StartGlyph = 1,
            EndGlyph = 0,
            Dedup = dedup,
        };
        // NNOffset32To<IndexSubtableArray>::serialize_subset: link even on failure.
        s.PutU32(outTable, 0);
        int arrayOffset = (int)Math.Min(R.U32(t, table), int.MaxValue);
        s.Push();
        bool ret = IndexSubtableArraySubset(c, t, arrayOffset, ctx);
        s.AddLink32(outTable, s.PopPack());
        if (!ret) return false;
        if (ctx.Size == 0 || ctx.NumTables == 0 || ctx.StartGlyph > ctx.EndGlyph) return false;
        s.PutU32(outTable + 4, ctx.Size);
        s.PutU32(outTable + 8, ctx.NumTables);
        s.PutU16(outTable + 40, ctx.StartGlyph);
        s.PutU16(outTable + 42, ctx.EndGlyph);
        return true;
    }

    private static int SubtableOf(ReadOnlySpan<byte> t, int arr, int record) => arr + (int)Math.Min(R.U32(t, record + 4), int.MaxValue / 2);

    private static bool RecordGetImageData(ReadOnlySpan<byte> t, int arr, int record, uint gid, out uint offset, out uint length, out uint format)
    {
        offset = length = format = 0;
        uint first = R.U16(t, record), last = R.U16(t, record + 2);
        if (gid < first || gid > last) return false;
        int sub = SubtableOf(t, arr, record);
        format = R.U16(t, sub + 2);
        uint imageDataOffset = R.U32(t, sub + 4);
        uint idx = gid - first;
        switch (R.U16(t, sub))
        {
            case 1:
            {
                uint a = R.U32(t, sub + 8 + (int)(idx * 4)), b = R.U32(t, sub + 8 + (int)((idx + 1) * 4));
                if (b <= a) return false;
                offset = imageDataOffset + a;
                length = b - a;
                return true;
            }
            case 3:
            {
                uint a = R.U16(t, sub + 8 + (int)(idx * 2)), b = R.U16(t, sub + 8 + (int)((idx + 1) * 2));
                if (b <= a) return false;
                offset = imageDataOffset + a;
                length = b - a;
                return true;
            }
            case 2:
            {
                uint imageSize = R.U32(t, sub + 8);
                ulong local = (ulong)idx * imageSize;
                if (imageSize == 0 || local > uint.MaxValue || imageDataOffset + local > uint.MaxValue) return false;
                offset = (uint)(imageDataOffset + local);
                length = imageSize;
                return true;
            }
            case 5:
            {
                uint imageSize = R.U32(t, sub + 8);
                uint count = R.U32(t, sub + 20);
                int lo = 0, hi = (int)count - 1, found = -1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    uint g = R.U16(t, sub + 24 + (mid * 2));
                    if (gid < g) hi = mid - 1;
                    else if (gid > g) lo = mid + 1;
                    else { found = mid; break; }
                }
                if (found < 0) return false;
                ulong local = (ulong)(uint)found * imageSize;
                if (imageSize == 0 || local > uint.MaxValue || imageDataOffset + local > uint.MaxValue) return false;
                offset = (uint)(imageDataOffset + local);
                length = imageSize;
                return true;
            }
        }
        return false;
    }

    private static bool IndexSubtableArraySubset(SubsetContext c, ReadOnlySpan<byte> t, int arr, SizeContext ctx)
    {
        SubsetPlan plan = c.Plan;
        Serializer s = c.Serializer;

        // build_lookup
        Set glyphs = new();
        glyphs.AddRange(0, 0xFFFF);
        glyphs.Intersect(plan.Glyphset);
        Dictionary<uint, uint> recordMap = [];
        for (uint i = 0; i < ctx.NumTables; i++)
        {
            int rec = arr + (int)(i * 8);
            uint first = R.U16(t, rec), last = R.U16(t, rec + 2);
            if (!glyphs.Intersects(first, last)) continue;
            for (uint oldGid = first - 1; glyphs.Next(ref oldGid) && oldGid <= last;)
                recordMap[oldGid] = i;
            glyphs.RemoveRange(first, last);
        }
        List<(uint NewGid, int Record)> lookup = [];
        bool startSet = false;
        uint numGlyphs = Math.Min(plan.NumOutputGlyphs, 1u << 16);
        for (uint newGid = 0; newGid < numGlyphs; newGid++)
        {
            if (!plan.OldGidForNewGid(newGid, out uint oldGid)) continue;
            if (!recordMap.TryGetValue(oldGid, out uint recordIdx)) continue;
            int record = arr + (int)(recordIdx * 8);
            uint indexFormat = R.U16(t, SubtableOf(t, arr, record));
            if (indexFormat is not (1 or 3)) continue;
            if (!RecordGetImageData(t, arr, record, oldGid, out _, out _, out _)) continue;
            lookup.Add((newGid, record));
            if (!startSet)
            {
                ctx.StartGlyph = newGid;
                startSet = true;
            }
            ctx.EndGlyph = newGid;
        }

        ctx.Size = 0;
        ctx.NumTables = 0;
        List<Record> records = [];
        for (int start = 0; start < lookup.Count;)
        {
            if (!AddNewRecord(c, t, arr, ctx, lookup, ref start, records))
            {
                for (int i = 0; i < records.Count; i++) s.PopDiscard();
                return false;
            }
        }
        List<int> objidxs = [];
        for (int i = 0; i < records.Count; i++) objidxs.Add(s.PopPack());
        for (int i = 0; i < records.Count; i++)
        {
            int r = s.AllocateSize(8);
            if (r < 0) return false;
            s.PutU16(r, records[i].First);
            s.PutU16(r + 2, records[i].Last);
            s.AddLink32(r + 4, objidxs[records.Count - 1 - i]);
        }
        return true;
    }

    private static bool AddNewRecord(SubsetContext c, ReadOnlySpan<byte> t, int arr, SizeContext ctx, List<(uint NewGid, int Record)> lookup,
        ref int start, List<Record> records)
    {
        Serializer s = c.Serializer;
        Serializer.Snapshot snap = s.TakeSnapshot();
        uint oldSize = ctx.Size;
        int oldCbdtLen = ctx.CbdtPrime.Count;
        records.Add(new Record { First = 1, Last = 0 });
        ctx.Size += 8;
        s.Push();
        if (!AddNewSubtable(c, t, arr, ctx, records, lookup[start].Record, lookup, ref start))
        {
            s.PopDiscard();
            s.Revert(snap);
            ctx.CbdtPrime.RemoveRange(oldCbdtLen, ctx.CbdtPrime.Count - oldCbdtLen);
            ctx.Size = oldSize;
            records.RemoveAt(records.Count - 1);
            return false;
        }
        ctx.NumTables++;
        return true;
    }

    private static uint AddGlyphForSubset(List<Record> records, uint gid)
    {
        Record r = records[^1];
        if (r.First > r.Last)
        {
            r.First = r.Last = gid;
            records[^1] = r;
            return 0;
        }
        if (r.Last > gid) return 0;
        uint missing = gid - r.Last - 1;
        r.Last = gid;
        records[^1] = r;
        return missing;
    }

    private static bool AddNewSubtable(SubsetContext c, ReadOnlySpan<byte> t, int arr, SizeContext ctx, List<Record> records, int thisRecord,
        List<(uint NewGid, int Record)> lookup, ref int start)
    {
        Serializer s = c.Serializer;
        int sub = s.AllocateSize(8);
        if (sub < 0) return false;
        int oldSub = SubtableOf(t, arr, thisRecord);
        uint indexFormat = R.U16(t, oldSub);
        uint imageFormat = R.U16(t, oldSub + 2);

        List<byte> data = [];
        List<uint> lengths = [];
        uint numGlyphs = 0;
        bool earlyExit = false;
        for (int i = start; i < lookup.Count; i++)
        {
            (uint newGid, int nextRecord) = lookup[i];
            if (SubtableOf(t, arr, nextRecord) != oldSub)
            {
                start = i;
                earlyExit = true;
                break;
            }
            uint missing = AddGlyphForSubset(records, newGid);
            for (uint j = 0; j < missing; j++) lengths.Add(0);
            c.Plan.OldGidForNewGid(newGid, out uint oldGid);
            if (!RecordGetImageData(t, arr, nextRecord, oldGid, out uint offset, out uint length, out _)) return false;
            if (offset > ctx.Cbdt.Length || ctx.Cbdt.Length - offset < length) return false;
            if (ctx.Dedup is not null)
            {
                ctx.Dedup.Budget -= length;
                if (ctx.Dedup.Budget < 0) return false;
            }
            data.AddRange(ctx.Cbdt.AsSpan((int)offset, (int)length).ToArray());
            lengths.Add(length);
            numGlyphs += 1 + missing;
        }
        if (!earlyExit) start = lookup.Count;

        int imageDataOffset = 0;
        bool shared = false;
        (uint, int) key = default;
        if (ctx.Dedup is not null && data.Count > 0)
        {
            key = Dedup.Hash(imageFormat, data, lengths);
            shared = ctx.Dedup.Find(key, data, lengths, ctx.CbdtPrime, out imageDataOffset);
        }
        if (!shared)
        {
            imageDataOffset = ctx.CbdtPrime.Count;
            ctx.CbdtPrime.AddRange(data);
            if (ctx.Dedup is not null && data.Count > 0) ctx.Dedup.Add(key, imageDataOffset, lengths);
        }

        s.PutU16(sub, indexFormat);
        s.PutU16(sub + 2, imageFormat);
        s.PutU32(sub + 4, (uint)imageDataOffset);
        if (indexFormat is 1 or 3) ctx.Size += 8;

        uint cumulative = 0;
        foreach (uint length in lengths)
        {
            if (!AddOffset(s, indexFormat, cumulative, ctx)) return false;
            cumulative += length;
        }
        // finish_subtable
        switch (indexFormat)
        {
            case 1:
                return AddOffset(s, 1, cumulative, ctx);
            case 3:
                if (!AddOffset(s, 3, cumulative, ctx)) return false;
                if ((numGlyphs & 1) == 0) return AddOffset(s, 3, 0, ctx);
                return true;
            default:
                return false;
        }
    }

    private static bool AddOffset(Serializer s, uint indexFormat, uint offset, SizeContext ctx)
    {
        switch (indexFormat)
        {
            case 1:
                ctx.Size += 4;
                return s.WriteU32(offset) >= 0;
            case 3:
                ctx.Size += 2;
                return s.WriteU16(offset) >= 0;
            default:
                return false;
        }
    }
}
