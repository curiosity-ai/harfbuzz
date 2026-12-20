// Port of fvar::subset, AxisRecord::subset and InstanceRecord::subset (hb-ot-var-fvar-table.hh).
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

internal static class FvarSubset
{
    private const int AxisFlagHidden = 0x0001;

    private static int F16Dot16(float v) => (int)HbMath.RoundF(v * 65536f);

    private static bool PinnedOrWithin(float coord, AxisRange limit) =>
        limit.IsPoint ? limit.Minimum == coord : !(coord < limit.Minimum || coord > limit.Maximum);

    public static bool Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!OT.Var.Fvar.Sanitize(t) || t.Length < 16) return false;
        SubsetPlan plan = c.Plan;
        int retained = plan.AxesIndexMap.Count;
        if (retained == 0) return false;
        Serializer s = c.Serializer;
        int o = s.Embed(t[..16]);
        if (o < 0) return false;
        if (!s.CheckAssignU16(o + 8, retained, SerializeError.IntOverflow)) return false;
        int axisCount = R.U16(t, 8), instanceCount = R.U16(t, 12), instanceSize = R.U16(t, 14);
        bool hasPostscriptNameId = instanceSize >= (axisCount * 4) + 6;
        if (!s.CheckAssignU16(o + 14, (retained * 4) + (hasPostscriptNameId ? 6 : 4), SerializeError.IntOverflow)) return false;

        int axes = R.U16(t, 4);
        for (int i = 0; i < axisCount; i++)
        {
            if (!plan.AxesIndexMap.ContainsKey((uint)i)) continue;
            int rec = axes + (i * 20);
            int a = s.Embed(t.Slice(rec, 20));
            if (a < 0) return false;
            uint tag = R.U32(t, rec);
            if (plan.UserAxesLocation.TryGetValue(tag, out AxisRange limit))
            {
                if (plan.HasAvar2 && limit.IsPoint)
                {
                    s.PutI32(a + 4, F16Dot16(limit.Middle));
                    s.PutI32(a + 8, F16Dot16(limit.Middle));
                    s.PutI32(a + 12, F16Dot16(limit.Middle));
                    s.PutU16(a + 16, (uint)(R.U16(t, rec + 16) | AxisFlagHidden));
                }
                else
                {
                    s.PutI32(a + 4, F16Dot16(limit.Minimum));
                    s.PutI32(a + 8, F16Dot16(limit.Middle));
                    s.PutI32(a + 12, F16Dot16(limit.Maximum));
                }
            }
        }
        s.PutU16(o + 4, 16);

        int instances = axes + (axisCount * 20);
        int numRetained = 0;
        for (int k = 0; k < instanceCount; k++)
        {
            int inst = instances + (k * instanceSize);
            Serializer.Snapshot snap = s.TakeSnapshot();
            if (!SubsetInstance(s, t, inst, axisCount, hasPostscriptNameId, plan)) s.Revert(snap);
            else numRetained++;
        }
        return s.CheckAssignU16(o + 12, numRetained, SerializeError.IntOverflow);
    }

    private static bool SubsetInstance(Serializer s, ReadOnlySpan<byte> t, int inst, int axisCount, bool hasPostscriptNameId, SubsetPlan plan)
    {
        if (s.Embed(t.Slice(inst, 4)) < 0) return false;
        for (int i = 0; i < axisCount; i++)
        {
            int coordPos = inst + 4 + (i * 4);
            if (!plan.AxesOldIndexTagMap.TryGetValue((uint)i, out uint tag)) return false;
            if (plan.UserAxesLocation.TryGetValue(tag, out AxisRange limit))
            {
                if (!PinnedOrWithin(R.I32(t, coordPos) / 65536f, limit)) return false;
                if (limit.IsPoint && !plan.AxesIndexMap.ContainsKey((uint)i)) continue;
            }
            if (s.Embed(t.Slice(coordPos, 4)) < 0) return false;
        }
        if (hasPostscriptNameId && s.Embed(t.Slice(inst + 4 + (axisCount * 4), 2)) < 0) return false;
        return true;
    }
}
