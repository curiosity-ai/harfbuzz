// Port of hb-subset.cc, hb-subset-table.hh, hb-subset.hh (hb_subset_context_t) and the
// font-file assembly of hb-face-builder.cc / OpenTypeFontFile::serialize_single.
using HarfBuzz.OT;
using HarfBuzz.Subset.Tables;

namespace HarfBuzz.Subset;

/// <summary><c>hb_subset_context_t</c>: one table's subset() call.</summary>
internal sealed class SubsetContext(ReadOnlyMemory<byte> source, SubsetPlan plan, Serializer serializer, uint tableTag)
{
    public const long BudgetSubsetGlyf = 1L << 33;
    public const long BudgetSubsetLayout = 1L << 28;

    public readonly ReadOnlyMemory<byte> Source = source;
    public readonly SubsetPlan Plan = plan;
    public readonly Serializer Serializer = serializer;
    public readonly uint TableTag = tableTag;
    public long BudgetRemaining = tableTag == OtTags.Glyf || tableTag == OtTags.T("GLYF") ? BudgetSubsetGlyf : BudgetSubsetLayout;

    private byte[]? _array;

    /// <summary>The source table as an array (copied once).</summary>
    public byte[] SourceArray => _array ??= Source.ToArray();

    public bool CheckOps(long count)
    {
        BudgetRemaining -= count;
        return Serializer.CheckSuccess(BudgetRemaining >= 0);
    }
}

/// <summary>The subsetter (<c>hb_subset_or_fail</c>, <c>hb_subset_plan_execute_or_fail</c>).</summary>
public static class Subsetter
{
    private const int MaxTableSizeFactor = 256;
    private const long MaxTableSizeMin = 1L << 20;

    /// <summary><c>hb_subset_or_fail</c>: the subset font file, or null when subsetting fails.</summary>
    public static byte[]? Subset(Face source, SubsetInput input)
    {
        if (source.GlyphCount == 0) return null;
        SubsetPlan? plan = SubsetPlan.Create(source, input);
        if (plan is null) return null;
        return Execute(plan);
    }

    /// <summary><c>hb_subset_or_fail</c> returning a <see cref="Face"/> over the subset font.</summary>
    public static Face? SubsetFace(Face source, SubsetInput input) => Subset(source, input) is { } bytes ? new Face(bytes) : null;

    /// <summary>
    /// <c>hb_subset_preprocess</c>: a copy of <paramref name="source"/> with everything retained and long loca
    /// offsets, which later subsets of it can process faster. Returns the source when that subset fails.
    /// </summary>
    public static Face Preprocess(Face source)
    {
        SubsetInput input = new();
        input.KeepEverything();
        input.AttachAcceleratorData = true;
        input.ForceLongLoca = true;
        return SubsetFace(source, input) ?? source;
    }

    /// <summary><c>hb_subset_plan_execute_or_fail</c>: runs a plan and assembles the font file.</summary>
    public static byte[]? Execute(SubsetPlan plan)
    {
        if (plan.InError) return null;
        if (s_debug) Console.Error.WriteLine($"plan: glyphs={plan.Glyphset} gsubLookups={plan.GsubLookups.Count} gsubFeatures={plan.GsubFeatures.Count} gposLookups={plan.GposLookups.Count} gposFeatures={plan.GposFeatures.Count} langsys={plan.GsubLangsys.Count}");
        Set pending = new();
        foreach (uint tag in GetTableTags(plan))
        {
            if (ShouldDropTable(plan, tag)) continue;
            pending.Add(tag);
        }
        Set subsetted = new();
        while (!pending.IsEmpty)
        {
            bool madeChanges = false;
            foreach (uint tag in pending.ToArray())
            {
                if (!DependenciesSatisfied(plan, tag, pending)) continue;
                pending.Remove(tag);
                subsetted.Add(tag);
                madeChanges = true;
                if (!SubsetTable(plan, tag)) return null;
            }
            if (!madeChanges) return null;
        }
        return FaceBuilder.Build(plan.Dest);
    }

    private static List<uint> GetTableTags(SubsetPlan plan)
    {
        List<uint> tags = [];
        foreach (Tag t in plan.Source.TableTags) tags.Add(t.Value);
        return tags;
    }

    private static bool IsTablePresent(Face source, uint tag)
    {
        foreach (Tag t in source.TableTags)
            if (t.Value == tag) return true;
        return false;
    }

    internal static bool ShouldDropTable(SubsetPlan plan, uint tag)
    {
        if (plan.DropTables.Contains(tag)) return true;
        string s = new Tag(tag).ToString();
        switch (s)
        {
            case "cvar":
                return plan.AllAxesPinned || (plan.Flags & SubsetFlags.NoHinting) != 0;
            case "cvt ":
            case "fpgm":
            case "prep":
            case "hdmx":
            case "VDMX":
                return (plan.Flags & SubsetFlags.NoHinting) != 0;
            case "avar":
            case "fvar":
            case "gvar":
            case "GVAR":
            case "HVAR":
            case "VVAR":
            case "MVAR":
                return plan.AllAxesPinned;
            default:
                return false;
        }
    }

    private static bool DependenciesSatisfied(SubsetPlan plan, uint tag, Set pending)
    {
        bool outlinePending = pending.Contains(OtTags.Glyf) || pending.Contains(OtTags.T("GLYF"));
        switch (new Tag(tag).ToString())
        {
            case "hmtx":
            case "vmtx":
            case "maxp":
            case "HMTX":
            case "VMTX":
            case "MAXP":
            case "OS/2":
                return !plan.HasNormalizedCoords || !outlinePending;
            case "GPOS":
            case "GSUB":
                return plan.AllAxesPinned || !pending.Contains(OtTags.Gdef);
            case "gvar":
            case "GVAR":
            case "cvar":
            case "HVAR":
            case "VVAR":
            case "MVAR":
            case "GDEF":
            case "CFF2":
                return !plan.HasAvar2 || !pending.Contains(OtTags.Avar);
            default:
                return true;
        }
    }

    private static bool SubsetTable(SubsetPlan plan, uint tag)
    {
        if (plan.NoSubsetTables.Contains(tag)) return Passthrough(plan, tag);

        SubsetTableHandler? handler = SubsetTables.Find(plan, tag, out bool handled, out bool handledResult);
        if (handled) return handledResult;
        if (handler is not null) return RunSubset(plan, tag, handler);

        switch (new Tag(tag).ToString())
        {
            case "head":
            {
                bool outlineHandlesHead =
                    (IsTablePresent(plan.Source, OtTags.Glyf) && !ShouldDropTable(plan, OtTags.Glyf)) ||
                    (IsTablePresent(plan.Source, OtTags.T("GLYF")) && !ShouldDropTable(plan, OtTags.T("GLYF")));
                if (outlineHandlesHead) return true;
                return RunSubset(plan, tag, BasicTables.HeadSubset);
            }
            case "STAT":
                if (plan.UserAxesLocation.Count > 0 && SubsetTables.Stat is { } stat) return RunSubset(plan, tag, stat);
                return Passthrough(plan, tag);
            case "cvt ":
                if (IsTablePresent(plan.Source, OtTags.T("cvar")) && plan.HasNormalizedCoords && !plan.PinnedAtDefault &&
                    SubsetTables.CvtWithCvar is { } cvt)
                    return cvt(plan);
                return Passthrough(plan, tag);
        }

        if ((plan.Flags & SubsetFlags.PassthroughUnrecognized) != 0) return Passthrough(plan, tag);
        return true;
    }

    internal static bool Passthrough(SubsetPlan plan, uint tag)
    {
        ReadOnlyMemory<byte> t = plan.Source.ReferenceTable(new Tag(tag));
        return plan.AddTable(tag, t.ToArray());
    }

    private static int EstimateTableSize(SubsetPlan plan, int tableLen, uint tag)
    {
        uint srcGlyphs = (uint)plan.Source.GlyphCount;
        uint dstGlyphs = plan.Glyphset.Population;
        long bulk = 8192;
        bool sameSize = tag == OtTags.Gsub || tag == OtTags.Gpos || tag == OtTags.Gdef || tag == OtTags.Name;
        if ((plan.Flags & SubsetFlags.RetainGids) != 0)
        {
            if (tag == OtTags.Cff) bulk += srcGlyphs * 16L;
            else if (tag == OtTags.Cff2) bulk += srcGlyphs * 4L;
        }
        if (srcGlyphs == 0 || sameSize) return (int)Math.Min(bulk + tableLen, int.MaxValue);
        return (int)Math.Min(bulk + (long)(tableLen * Math.Sqrt((double)dstGlyphs / srcGlyphs)), int.MaxValue);
    }

    /// <summary><c>_hb_subset_table</c>: serializes one table, growing the buffer and repacking as needed.</summary>
    private static readonly bool s_debug = Environment.GetEnvironmentVariable("HB_SUBSET_DEBUG") == "1";

    internal static bool RunSubset(SubsetPlan plan, uint tag, SubsetTableHandler subset)
    {
        ReadOnlyMemory<byte> source = plan.Source.ReferenceTable(new Tag(tag));
        int bufSize = EstimateTableSize(plan, source.Length, tag);
        byte[] buf = new byte[bufSize];
        Serializer serializer = new(buf, buf.Length);
        SubsetContext c = new(source, plan, serializer, tag);
        bool needed = TryTable(subset, c, ref buf, source.Length);
        if (s_debug) Console.Error.WriteLine($"subset {new Tag(tag)}: needed={needed} error={serializer.Errors}");

        if (serializer.InError && !serializer.OnlyOffsetOverflow) return false;
        if (!needed) return true;

        byte[]? dest;
        if (!serializer.OffsetOverflow) dest = serializer.CopyBytes();
        else dest = Repacker.ResolveOverflows(serializer.ObjectGraph, serializer.Buf, tag);
        if (dest is null) return false;
        return plan.AddTable(tag, dest);
    }

    private static bool TryTable(SubsetTableHandler subset, SubsetContext c, ref byte[] buf, int sourceLength)
    {
        while (true)
        {
            c.Serializer.StartSerialize();
            if (c.Serializer.InError) return false;
            bool needed = subset(c);
            if (!c.Serializer.RanOutOfRoom)
            {
                c.Serializer.EndSerialize();
                return needed;
            }
            long maxSize = Math.Max((long)sourceLength * MaxTableSizeFactor, MaxTableSizeMin);
            maxSize = Math.Min(maxSize, int.MaxValue);
            long oldSize = buf.Length;
            long newSize = Math.Min((oldSize * 2) + 16, maxSize);
            if (newSize <= oldSize) return needed;
            buf = new byte[newSize];
            c.Serializer.Reset(buf, buf.Length);
        }
    }
}

internal delegate bool SubsetTableHandler(SubsetContext c);

/// <summary>Assembles a font file from tables (<c>_hb_face_builder_data_reference_blob</c>).</summary>
internal static class FaceBuilder
{
    public static byte[]? Build(Dictionary<uint, byte[]> tables)
    {
        long faceLength = (tables.Count * 16L) + 12;
        foreach (byte[] t in tables.Values) faceLength += (t.Length + 3) & ~3L;
        if (faceLength >= 1L << 31) return null;

        bool isCff = tables.ContainsKey(OtTags.Cff) || tables.ContainsKey(OtTags.Cff2);
        uint sfntTag = isCff ? OtTags.T("OTTO") : 0x00010000u;
        List<(uint Tag, byte[] Data)> sorted = [.. tables.Select(kv => (kv.Key, kv.Value))];
        sorted.Sort((a, b) =>
        {
            if (a.Data.Length != b.Data.Length) return a.Data.Length < b.Data.Length ? -1 : 1;
            return a.Tag.CompareTo(b.Tag);
        });

        byte[] buf = new byte[faceLength];
        Span<byte> o = buf;
        int n = sorted.Count;
        PutU32(o, 0, sfntTag);
        PutU16(o, 4, (uint)n);
        int entrySelector = Math.Max(1, CmapSubset.BitLength((uint)n)) - 1;
        int searchRange = 16 * (1 << entrySelector);
        PutU16(o, 6, (uint)searchRange);
        PutU16(o, 8, (uint)entrySelector);
        PutU16(o, 10, (uint)(n * 16 > searchRange ? (16 * n) - searchRange : 0));
        int dirEnd = 12 + (16 * n);
        int head = dirEnd;
        (uint Tag, uint Checksum, uint Offset, uint Length)[] recs = new (uint, uint, uint, uint)[n];
        int checksumAdjustment = -1;
        for (int i = 0; i < n; i++)
        {
            (uint tag, byte[] data) = sorted[i];
            int start = head;
            data.CopyTo(buf, start);
            head += data.Length;
            head = (head + 3) & ~3;
            if (tag == OtTags.Head && head - start >= 54)
            {
                checksumAdjustment = start + 8;
                PutU32(o, checksumAdjustment, 0);
            }
            recs[i] = (tag, Checksum(o.Slice(start, head - start)), (uint)start, (uint)data.Length);
        }
        Array.Sort(recs, (a, b) => a.Tag.CompareTo(b.Tag));
        for (int i = 0; i < n; i++)
        {
            int r = 12 + (16 * i);
            PutU32(o, r, recs[i].Tag);
            PutU32(o, r + 4, recs[i].Checksum);
            PutU32(o, r + 8, recs[i].Offset);
            PutU32(o, r + 12, recs[i].Length);
        }
        if (checksumAdjustment >= 0)
        {
            uint sum = Checksum(o[..dirEnd]);
            foreach (var r in recs) sum += r.Checksum;
            PutU32(o, checksumAdjustment, 0xB1B0AFBAu - sum);
        }
        return head == buf.Length ? buf : buf[..head];
    }

    internal static uint Checksum(ReadOnlySpan<byte> d)
    {
        uint sum = 0;
        int words = d.Length / 4;
        for (int i = 0; i < words; i++) sum += R.U32(d, i * 4);
        int rem = d.Length & 3;
        for (int i = 0; i < rem; i++) sum += (uint)d[(words * 4) + i] << (24 - (8 * i));
        return sum;
    }

    private static void PutU32(Span<byte> o, int p, uint v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(o[p..], v);
    private static void PutU16(Span<byte> o, int p, uint v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(o[p..], (ushort)v);
}
