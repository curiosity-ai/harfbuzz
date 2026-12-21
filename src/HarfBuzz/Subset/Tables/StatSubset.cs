// Port of STAT::subset (hb-ot-stat-table.hh): axis values outside the instance's axis limits are dropped.
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

internal static class StatSubset
{
    public static bool Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (t.Length < 20 || R.U16(t, 0) != 1 || R.U16(t, 2) == 0) return false;
        Serializer s = c.Serializer;
        int o = s.Embed(t[..20]);
        if (o < 0) return false;
        int axisCount = R.U16(t, 6);
        int axes = (int)R.U32(t, 8);
        for (int i = 0; i < axisCount; i++)
        {
            int rec = axes + (i * 8);
            if (!R.Has(t, rec, 8) || s.Embed(t.Slice(rec, 8)) < 0) return false;
        }
        if (axisCount != 0) s.PutU32(o + 8, 20);

        int valueCount = R.U16(t, 12);
        int valueOffsets = (int)R.U32(t, 14);
        s.PutU32(o + 14, 0);
        uint count = 0;
        // offsetToAxisValueOffsets is an NNOffset32To: 0 is the start of the table, not null.
        {
            // NNOffset32To<AxisValueOffsetArray>::serialize_subset: linked even when nothing is kept.
            s.Push();
            for (int i = 0; i < valueCount; i++)
            {
                int off = R.U16(t, valueOffsets + (i * 2));
                if (off == 0) continue;
                Serializer.Snapshot snap = s.TakeSnapshot();
                int pos = s.WriteU16(0);
                if (pos < 0)
                {
                    s.PopDiscard();
                    return false;
                }
                s.Push();
                if (SubsetAxisValue(s, t, valueOffsets + off, axes, axisCount, c.Plan.UserAxesLocation))
                {
                    s.AddLink16(pos, s.PopPack());
                    count++;
                }
                else
                {
                    s.PopDiscard();
                    s.Revert(snap);
                }
            }
            s.AddLink32(o + 14, s.PopPack());
        }
        return s.CheckAssignU16(o + 12, count, SerializeError.IntOverflow);
    }

    private static uint AxisTag(ReadOnlySpan<byte> t, int axes, int axisCount, int index) =>
        index < axisCount ? R.U32(t, axes + (index * 8)) : 0u;

    private static bool Outside(uint tag, float value, Dictionary<uint, AxisRange> location) =>
        location.TryGetValue(tag, out AxisRange r) && (value < r.Minimum || value > r.Maximum);

    private static bool SubsetAxisValue(Serializer s, ReadOnlySpan<byte> t, int v, int axes, int axisCount, Dictionary<uint, AxisRange> location)
    {
        if (!R.Has(t, v, 2)) return false;
        int format = R.U16(t, v);
        int size;
        switch (format)
        {
            case 1:
            case 2:
            case 3:
                size = format == 1 ? 12 : format == 2 ? 20 : 16;
                if (!R.Has(t, v, size)) return false;
                if (Outside(AxisTag(t, axes, axisCount, R.U16(t, v + 2)), R.I32(t, v + 8) / 65536f, location)) return false;
                break;
            case 4:
            {
                int n = R.U16(t, v + 2);
                size = 8 + (n * 6);
                if (!R.Has(t, v, size)) return false;
                for (int k = 0; k < n; k++)
                {
                    int rec = v + 8 + (k * 6);
                    if (Outside(AxisTag(t, axes, axisCount, R.U16(t, rec)), R.I32(t, rec + 2) / 65536f, location)) return false;
                }
                break;
            }
            default:
                // AxisValue::dispatch: an unknown format is hb_subset_context_t's default_return_value (true) with
                // nothing serialized, so its offset is kept as 0 and counted.
                return true;
        }
        return s.Embed(t.Slice(v, size)) >= 0;
    }
}
