// Port of avar::subset and SegmentMaps::subset (hb-ot-var-avar-table.hh) for avar version 1.
using HarfBuzz.OT;
using HarfBuzz.Subset.Instancer;

namespace HarfBuzz.Subset.Tables;

internal static class AvarSubset
{
    private static short F2Dot14(float v) => (short)(int)HbMath.RoundF(v * 16384f);

    public static bool Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!OT.Var.Avar.Sanitize(t) || t.Length < 8) return false;
        SubsetPlan plan = c.Plan;
        if (plan.HasAvar2) return false; // TODO(avar2): avar2 partial instancing.
        int retained = plan.AxesIndexMap.Count;
        if (retained == 0) return false;
        Serializer s = c.Serializer;
        int o = s.AllocateSize(8);
        if (o < 0) return false;
        s.PutU16(o, 1);
        s.PutU16(o + 2, 0);
        if (!s.CheckAssignU16(o + 6, retained, SerializeError.IntOverflow)) return false;

        int axisCount = R.U16(t, 6);
        int map = 8;
        for (int i = 0; i < axisCount; i++)
        {
            int len = R.U16(t, map);
            if (plan.AxesIndexMap.ContainsKey((uint)i))
            {
                if (!plan.AxesOldIndexTagMap.TryGetValue((uint)i, out uint tag)) return false;
                if (!SubsetSegmentMaps(s, t, map, len, tag, plan)) return false;
            }
            map += 2 + (len * 4);
        }
        return true;
    }

    private static bool SubsetSegmentMaps(Serializer s, ReadOnlySpan<byte> t, int map, int len, uint tag, SubsetPlan plan)
    {
        if (!plan.AxesLocation.TryGetValue(tag, out AxisRange axisRange)) return s.Embed(t.Slice(map, 2 + (len * 4))) >= 0;
        if (!plan.AxesTripleDistances.TryGetValue(tag, out (double Negative, double Positive) dist)) return false;
        int o = s.AllocateSize(2);
        if (o < 0) return false;
        if (!plan.AxesLocationPreAvar.TryGetValue(tag, out AxisRange unmapped)) return false;

        List<(short From, short To)> mappings = [];
        for (int k = 0; k < len; k++)
        {
            short from0 = R.I16(t, map + 2 + (k * 4)), to0 = R.I16(t, map + 2 + (k * 4) + 2);
            float fromCoord = from0 / 16384f, toCoord = to0 / 16384f;
            if (!(unmapped.Minimum <= fromCoord && fromCoord <= unmapped.Maximum)) continue;
            fromCoord = Solver.RenormalizeValue(fromCoord, unmapped, dist);
            toCoord = Solver.RenormalizeValue(toCoord, axisRange, dist);
            fromCoord = Math.Clamp(fromCoord, -1f, 1f);
            toCoord = Math.Clamp(toCoord, -1f, 1f);
            short f = F2Dot14(fromCoord), tt = F2Dot14(toCoord);
            // must_include: (-1,-1), (0,0) and (1,1) are added below.
            float ff = f / 16384f, tf = tt / 16384f;
            if ((ff == -1f && tf == -1f) || (ff == 0f && tf == 0f) || (ff == 1f && tf == 1f)) continue;
            mappings.Add((f, tt));
        }
        mappings.Add((F2Dot14(-1f), F2Dot14(-1f)));
        mappings.Add((0, 0));
        mappings.Add((F2Dot14(1f), F2Dot14(1f)));
        mappings.Sort(static (a, b) => a.From != b.From ? a.From - b.From : a.To - b.To);
        foreach ((short f, short tt) in mappings)
        {
            if (s.WriteU16((ushort)f) < 0 || s.WriteU16((ushort)tt) < 0) return false;
        }
        return s.CheckAssignU16(o, mappings.Count, SerializeError.IntOverflow);
    }
}
