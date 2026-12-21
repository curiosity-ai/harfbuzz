// Port of avar::subset, avar::_subset_avar2 and SegmentMaps::subset (hb-ot-var-avar-table.hh), with the
// avar2 offset-compensation helpers (avar2_offset_knot_t, _avar2_*).
using HarfBuzz.OT;
using HarfBuzz.OT.Var;
using HarfBuzz.Subset.Instancer;
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset.Tables;

internal static class AvarSubset
{
    private const long Avar2MaxDeltasFactor = 128, Avar2MaxDeltasMin = 65536; // HB_AVAR2_MAX_DELTAS_*
    private const uint NoVariationsIndex = 0xFFFFFFFF;

    private static short F2Dot14(float v) => (short)(int)HbMath.RoundF(v * 16384f);

    public static bool Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!OT.Var.Avar.Sanitize(t) || t.Length < 8) return false;
        SubsetPlan plan = c.Plan;
        int retained = plan.AxesIndexMap.Count;
        if (retained == 0) return false; // all axes are pinned/dropped
        Serializer s = c.Serializer;
        int o = s.AllocateSize(8);
        if (o < 0) return false;
        s.PutU16(o, plan.HasAvar2 ? 2u : 1u);
        s.PutU16(o + 2, 0);
        if (!s.CheckAssignU16(o + 6, retained, SerializeError.IntOverflow)) return false;

        int axisCount = R.U16(t, 6);
        // For avar2, keep the instantiated v1 mappings: offset compensation locates the new mappings' kinks.
        List<(short From, short To)>[] newMappings = plan.HasAvar2 ? new List<(short, short)>[axisCount] : [];
        int[] segMaps = new int[axisCount];
        int map = 8;
        for (int i = 0; i < axisCount; i++)
        {
            segMaps[i] = map;
            int len = R.U16(t, map);
            if (plan.HasAvar2) newMappings[i] = [];
            if (plan.AxesIndexMap.ContainsKey((uint)i))
            {
                if (!plan.AxesOldIndexTagMap.TryGetValue((uint)i, out uint tag)) return false;
                if (plan.HasAvar2 && plan.UserAxesLocation.TryGetValue(tag, out AxisRange loc) && loc.IsPoint)
                {
                    // Pinned axis in avar2 mode: the axis stays in fvar as hidden, with an identity segment map.
                    int p = s.AllocateSize(14);
                    if (p < 0) return false;
                    s.PutU16(p, 3);
                    s.PutU16(p + 2, 0xC000);
                    s.PutU16(p + 4, 0xC000);
                    s.PutU16(p + 6, 0);
                    s.PutU16(p + 8, 0);
                    s.PutU16(p + 10, 0x4000);
                    s.PutU16(p + 12, 0x4000);
                }
                else if (!SubsetSegmentMaps(s, t, map, len, tag, plan, plan.HasAvar2 ? newMappings[i] : null))
                {
                    return false;
                }
            }
            map += 2 + (len * 4);
        }
        if (plan.HasAvar2) return SubsetAvar2(c, t.ToArray(), segMaps, map, newMappings);
        return true;
    }

    private static bool SubsetSegmentMaps(Serializer s, ReadOnlySpan<byte> t, int map, int len, uint tag, SubsetPlan plan,
        List<(short From, short To)>? outMappings)
    {
        // Under avar2, axes_location holds only the self-contained pins; avar uses the intermediate-space ranges.
        Dictionary<uint, AxisRange> axesLocation = plan.HasAvar2 ? plan.OldIntermediates : plan.AxesLocation;
        if (!axesLocation.TryGetValue(tag, out AxisRange axisRange)) return s.Embed(t.Slice(map, 2 + (len * 4))) >= 0;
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
        if (!s.CheckAssignU16(o, mappings.Count, SerializeError.IntOverflow)) return false;
        outMappings?.AddRange(mappings);
        return true;
    }

    // ---- avar2 offset compensation ----

    private static double From(List<(short From, short To)> m, int i, int offset) => (offset == 0 ? m[i].From : m[i].To) / 16384f;

    /// <summary><c>_avar2_add_knot</c>: keeps the knots sorted by z; the first insertion wins on equal z.</summary>
    private static void AddKnot(List<(double Z, double Offset)> knots, double z, double offset)
    {
        int i = 0;
        while (i < knots.Count && knots[i].Z < z) i++;
        if (i < knots.Count && knots[i].Z == z) return;
        knots.Insert(i, (z, offset));
    }

    /// <summary><c>_avar2_sort_knots</c>: sorted by z, keeping the first of equal z.</summary>
    private static List<(double Z, double Offset)> SortKnots(List<(double Z, double Offset)> knots)
    {
        int[] order = new int[knots.Count];
        for (int k = 0; k < order.Length; k++) order[k] = k;
        Array.Sort(order, (a, b) =>
        {
            double za = knots[a].Z, zb = knots[b].Z;
            if (za != zb) return za < zb ? -1 : 1;
            return a.CompareTo(b);
        });
        List<(double, double)> sorted = new(knots.Count);
        foreach (int k in order)
            if (sorted.Count == 0 || sorted[^1].Item1 != knots[k].Z) sorted.Add(knots[k]);
        return sorted;
    }

    /// <summary><c>_avar2_eval_offset</c>: piecewise-linear evaluation over the sorted knots.</summary>
    private static double EvalOffset(List<(double Z, double Offset)> knots, double z)
    {
        int len = knots.Count;
        // The first knot not below z, where a linear scan would stop.
        int i = 0, hi = len;
        if (double.IsNaN(z)) i = len;
        while (i < hi)
        {
            int mid = (i + hi) >>> 1;
            if (z <= knots[mid].Z) hi = mid;
            else i = mid + 1;
        }
        if (i < len)
        {
            if (z == knots[i].Z) return knots[i].Offset;
            if (z < knots[i].Z)
            {
                if (i == 0) return knots[0].Offset;
                (double bz, double bo) = knots[i - 1];
                (double az, double ao) = knots[i];
                double denom = az - bz;
                return bo + ((ao - bo) * (z - bz) / denom);
            }
        }
        return len != 0 ? knots[len - 1].Offset : 0.0;
    }

    /// <summary><c>_avar2_new_mapping_scan</c>: the first mapping whose coordinate is not below v.</summary>
    private static int NewMappingScan(List<(short From, short To)> mappings, double v, int fromOffset, int i = 0)
    {
        int len = mappings.Count;
        for (; i < len; i++)
        {
            double from = From(mappings, i, fromOffset);
            if (v == from || v < from) break;
        }
        return i;
    }

    /// <summary><c>_avar2_map_new_mapping_at</c>.</summary>
    private static double MapNewMappingAt(List<(short From, short To)> mappings, double v, int i, int fromOffset, int toOffset)
    {
        int len = mappings.Count;
        if (len == 0) return v;
        if (i < len)
        {
            double from = From(mappings, i, fromOffset);
            if (v == from) return From(mappings, i, toOffset);
            if (v < from)
            {
                double to = From(mappings, i, toOffset);
                if (i == 0) return v - from + to;
                double prevFrom = From(mappings, i - 1, fromOffset);
                double prevTo = From(mappings, i - 1, toOffset);
                double denom = from - prevFrom;
                if (denom == 0.0) return prevTo;
                return prevTo + ((to - prevTo) * (v - prevFrom) / denom);
            }
        }
        return v - From(mappings, len - 1, fromOffset) + From(mappings, len - 1, toOffset);
    }

    /// <summary><c>_avar2_map_new_mapping</c> (sorted mappings).</summary>
    private static double MapNewMapping(List<(short From, short To)> mappings, double v)
    {
        // Sorted by fromCoord, so a binary search finds what the scan would.
        int lo = 0, hi = mappings.Count;
        if (double.IsNaN(v)) lo = hi;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (v <= From(mappings, mid, 0)) hi = mid;
            else lo = mid + 1;
        }
        return MapNewMappingAt(mappings, v, lo, 0, 1);
    }

    /// <summary><c>_avar2_normalize_value</c>.</summary>
    private static double NormalizeValue(double v, double min, double def, double max)
    {
        v = Math.Clamp(v, min, max);
        if (v == def) return 0.0;
        if (v < def) return def == min ? 0.0 : (v - def) / (def - min);
        return def == max ? 0.0 : (v - def) / (max - def);
    }

    /// <summary><c>_avar2_denormalize_value</c>.</summary>
    private static double DenormalizeValue(double v, double min, double def, double max)
    {
        if (v == 0.0) return def;
        return v < 0.0 ? def + (v * (def - min)) : def + (v * (max - def));
    }

    /// <summary><c>SegmentMaps::is_sorted</c>.</summary>
    private static bool SegmentMapsSorted(ReadOnlySpan<byte> t, int map)
    {
        int len = R.U16(t, map);
        for (int i = 1; i < len; i++)
            if (R.I16(t, map + 2 + (i * 4)) < R.I16(t, map + 2 + ((i - 1) * 4))) return false;
        return true;
    }

    /// <summary><c>_avar2_estimate_offset_error</c>: the residual offset-compensation error, in F2Dot14 units.</summary>
    private static uint EstimateOffsetError(ReadOnlySpan<byte> t, int oldSeg, List<(short From, short To)> newMapping,
        double oldMin, double oldDef, double oldMax, double newMin, double newDef, double newMax, List<(double Z, double Offset)> knots)
    {
        if (!SegmentMapsSorted(t, oldSeg)) return 0;
        SortedSegmentMap sortedOld = new(t, oldSeg);
        const int Samples = 257;
        int oldLen = R.U16(t, oldSeg);
        List<double> us = new(Samples + oldLen + newMapping.Count + knots.Count);
        for (int i = 0; i < Samples; i++) us.Add(newMin + ((newMax - newMin) * i / (Samples - 1)));
        for (int i = 0; i < oldLen; i++) us.Add(DenormalizeValue(R.I16(t, oldSeg + 2 + (i * 4)) / 16384f, oldMin, oldDef, oldMax));
        for (int i = 0; i < newMapping.Count; i++) us.Add(DenormalizeValue(From(newMapping, i, 0), newMin, newDef, newMax));
        int j = 0;
        foreach ((double z, double _) in knots)
        {
            j = NewMappingScan(newMapping, z, 1, j);
            us.Add(DenormalizeValue(MapNewMappingAt(newMapping, z, j, 1, 0), newMin, newDef, newMax));
        }

        uint maxErr = 0;
        foreach (double u in us)
        {
            if (u < newMin || u > newMax) continue;
            double nOld = NormalizeValue(u, oldMin, oldDef, oldMax);
            double oldFinal = sortedOld.Map((float)nOld);
            double nNew = NormalizeValue(u, newMin, newDef, newMax);
            double z = MapNewMapping(newMapping, nNew);
            double newFinal = z + EvalOffset(knots, z);
            int err = Math.Abs((int)HbMath.RoundF((float)(oldFinal * 16384.0)) - (int)HbMath.RoundF((float)(newFinal * 16384.0)));
            if ((uint)err > maxErr) maxErr = (uint)err;
        }
        return maxErr;
    }

    /// <summary>An avar v1 segment map read once, for <c>SegmentMaps::map_float (value, 0, 1, sorted = true)</c>.</summary>
    private sealed class SortedSegmentMap
    {
        private readonly float[] _from, _to;

        public SortedSegmentMap(ReadOnlySpan<byte> t, int map)
        {
            int len = R.U16(t, map);
            _from = new float[len];
            _to = new float[len];
            for (int k = 0; k < len; k++)
            {
                _from[k] = R.I16(t, map + 2 + (k * 4)) / 16384f;
                _to[k] = R.I16(t, map + 2 + (k * 4) + 2) / 16384f;
            }
        }

        /// <summary>The first index in [start, end) whose from coordinate is ≥ (or, upper, &gt;) value.</summary>
        private int Bound(float value, int start, int end, bool upper)
        {
            int lo = start, hi = end;
            while (lo < hi)
            {
                int mid = (lo + hi) >>> 1;
                bool before = upper ? (double)value < _from[mid] : (double)value <= _from[mid];
                if (before) hi = mid;
                else lo = mid + 1;
            }
            return lo;
        }

        public float Map(float value)
        {
            float[] from = _from, to = _to;
            int len = from.Length;
            if (len < 2) return len == 0 ? value : value - from[0] + to[0];
            int start = 0, end = len;
            if (from[start] == -1 && to[start] == -1 && from[start + 1] == -1) start++;
            if (from[end - 1] == 1 && to[end - 1] == 1 && from[end - 2] == 1) end--;
            if (float.IsNaN(value)) return OT.Var.Avar.MapFloat(from, to, value);
            int lower = Bound(value, start, end, false);
            int i = lower < end && value == from[lower] ? lower : end;
            if (i < end)
            {
                int j = Bound(value, i, end, true) - 1;
                if (i == j) return to[i];
                if (i + 2 == j) return to[i + 1];
                if (value < 0) return to[j];
                if (value > 0) return to[i];
                return MathF.Abs(to[i]) < MathF.Abs(to[j]) ? to[i] : to[j];
            }
            i = lower;
            if (i == start) return value - from[start] + to[start];
            if (i == end) return value - from[end - 1] + to[end - 1];
            float denom = from[i] - from[i - 1];
            return to[i - 1] + ((to[i] - to[i - 1]) * (value - from[i - 1]) / denom);
        }
    }

    private static int ClampToInt(double v) => v >= int.MaxValue ? int.MaxValue : v <= int.MinValue ? int.MinValue : (int)v;

    /// <summary><c>avar::_subset_avar2</c>: the avar2 tail with rebased regions and offset compensation.</summary>
    private static bool SubsetAvar2(SubsetContext c, byte[] t, int[] oldSegMaps, int tail, List<(short From, short To)>[] newMappings)
    {
        SubsetPlan plan = c.Plan;
        Serializer s = c.Serializer;
        int axisCount = oldSegMaps.Length;
        int varidxMap = (int)R.U32(t, tail);
        int varStore = (int)R.U32(t, tail + 4);
        Fvar fvar = new(plan.Source);

        // 2. Default deltas: the VarStore at the old defaults.
        int[] defaultCoords = new int[axisCount];
        for (int i = 0; i < axisCount; i++)
        {
            if (plan.AxesOldIndexTagMap.TryGetValue((uint)i, out uint tag) && plan.OldIntermediates.TryGetValue(tag, out AxisRange oi))
                defaultCoords[i] = (int)HbMath.RoundF(oi.Middle * 16384f);
        }
        float[] defaultDeltas = new float[axisCount];
        for (int i = 0; i < axisCount; i++)
        {
            uint varidx = SubsetPlanVar.MapIndex(t, varidxMap, (uint)i);
            defaultDeltas[i] = varidx == NoVariationsIndex ? 0f : OT.Var.ItemVariationStore.GetDelta(t, varStore, varidx, defaultCoords);
        }

        // 3. Rebase the IVS regions.
        ItemVariations itemVars = new();
        if (!itemVars.CreateFromItemVarStore(t, varStore, plan.AxesOldIndexTagMap, null)) return false;
        if (!itemVars.InstantiateTupleVars(plan.OldIntermediates, plan.AxesTripleDistances, false)) return false;

        // 5. Per-axis varIdx mapping; unresolved rows (and a NULL VarStore) are "no variation".
        uint[] newVaridx = new uint[axisCount];
        for (int i = 0; i < axisCount; i++)
        {
            uint varidx = SubsetPlanVar.MapIndex(t, varidxMap, (uint)i);
            if (varidx != NoVariationsIndex && !SubsetPlanVar.HasDeltaSet(t, varStore, varidx)) varidx = NoVariationsIndex;
            newVaridx[i] = varidx;
        }

        // 5.5. Privatize shared delta rows before adding offset compensation.
        Dictionary<uint, int> refCount = [];
        for (int i = 0; i < axisCount; i++)
        {
            if (!plan.AxesIndexMap.ContainsKey((uint)i)) continue; // self-contained: dropped
            uint varidx = newVaridx[i];
            if (varidx == NoVariationsIndex) continue;
            refCount[varidx] = refCount.GetValueOrDefault(varidx) + 1;
        }
        for (int i = 0; i < axisCount; i++)
        {
            if (!plan.AxesOldIndexTagMap.TryGetValue((uint)i, out uint tag)) return false;
            if (!plan.AxesIndexMap.ContainsKey((uint)i) || !plan.UserAxesLocation.ContainsKey(tag)) continue;
            uint varidx = newVaridx[i];
            if (varidx == NoVariationsIndex) continue;
            if (!refCount.TryGetValue(varidx, out int count) || count <= 1) continue;
            int outer = (int)(varidx >> 16);
            int newInner = itemVars.DuplicateRow(outer, (int)(varidx & 0xFFFF));
            if (newInner < 0) return false;
            newVaridx[i] = ((uint)outer << 16) | (uint)newInner;
            refCount[varidx] = count - 1;
        }

        // 6. Offset compensation tuples.
        HashSet<uint> processed = [];
        long deltaBudget = Math.Max(Avar2MaxDeltasMin, Avar2MaxDeltasFactor * c.Source.Length);
        for (int i = 0; i < axisCount; i++)
        {
            if (!plan.AxesOldIndexTagMap.TryGetValue((uint)i, out uint axisTag)) return false;
            if (!plan.AxesIndexMap.ContainsKey((uint)i)) continue; // self-contained pins are baked elsewhere

            if (plan.UserAxesLocation.TryGetValue(axisTag, out AxisRange newUser))
            {
                if (!plan.OldIntermediates.TryGetValue(axisTag, out AxisRange oldInt)) return false;
                float aI = oldInt.Minimum, dI = oldInt.Middle, bI = oldInt.Maximum;
                int dInt = (int)HbMath.RoundF(dI * 16384f);
                bool isPinned = newUser.IsPoint;
                uint varidx = newVaridx[i];
                int outer, inner, itemCount;
                if (varidx == NoVariationsIndex)
                {
                    // No existing avar2 mapping: a new VarData.
                    outer = itemVars.AddVardata(1);
                    inner = 0;
                    itemCount = 1;
                    newVaridx[i] = (uint)outer << 16;
                    defaultDeltas[i] = 0f;
                }
                else
                {
                    outer = (int)(varidx >> 16);
                    inner = (int)(varidx & 0xFFFF);
                    itemCount = itemVars.GetItemCount(outer);
                }

                // Empty-region bias: d_int + round (defaultDelta).
                int bias = ClampToInt(dInt + (double)HbMath.RoundF(defaultDeltas[i]));
                if (bias != 0)
                {
                    if ((deltaBudget -= itemCount) < 0) return s.CheckSuccess(false);
                    itemVars.AddTuple(outer, [], inner, bias, itemCount);
                }

                if (!isPinned)
                {
                    // offset(z) = inv_renorm(z) - z, known at z = -1, 0, +1 (and the kinks below).
                    List<(double Z, double Offset)> knots = [];
                    AddKnot(knots, -1.0, aI + 1.0);
                    AddKnot(knots, 0.0, dI);
                    AddKnot(knots, 1.0, bI - 1.0);
                    List<(short From, short To)> newMapping = newMappings[i];

                    float minF = 0f, defF = 0f, maxF = 0f;
                    if (i < fvar.AxisCount) fvar.GetAxis(i, out minF, out defF, out maxF);
                    double oldMin = minF, oldDef = defF, oldMax = maxF;

                    // A moved default kinks inv_renorm where the old default lands in the new space.
                    double zOld = NormalizeValue(oldDef, newUser.Minimum, newUser.Middle, newUser.Maximum);
                    zOld = MapNewMapping(newMapping, zOld);
                    zOld = HbMath.RoundF((float)(zOld * 16384.0)) / 16384.0;
                    if (-1.0 < zOld && zOld < 1.0) AddKnot(knots, zOld, -zOld);

                    // Interior avar v1 breakpoints inside the retained range each put a kink in offset(z).
                    List<(double Z, double Offset)> withBreakpoints = [.. knots];
                    if (SegmentMapsSorted(t, oldSegMaps[i]))
                    {
                        SortedSegmentMap sortedOld = new(t, oldSegMaps[i]);
                        foreach ((short f, short tt) in newMapping)
                        {
                            double from = f / 16384f;
                            if (from == -1.0 || from == 0.0 || from == 1.0) continue; // anchors already seeded
                            double z = tt / 16384f;
                            if (!(-1.0 < z && z < 1.0)) continue;
                            double user = DenormalizeValue(from, newUser.Minimum, newUser.Middle, newUser.Maximum);
                            double nOld = NormalizeValue(user, oldMin, oldDef, oldMax);
                            double xOld = sortedOld.Map((float)nOld);
                            xOld = HbMath.RoundF((float)(xOld * 16384.0)) / 16384.0;
                            withBreakpoints.Add((z, xOld - z));
                        }
                    }
                    withBreakpoints = SortKnots(withBreakpoints);

                    // Keep the interior breakpoints only when they do not increase the estimated residual.
                    uint err = EstimateOffsetError(t, oldSegMaps[i], newMapping, oldMin, oldDef, oldMax, newUser.Minimum, newUser.Middle,
                        newUser.Maximum, knots);
                    if (withBreakpoints.Count != knots.Count)
                    {
                        uint errWith = EstimateOffsetError(t, oldSegMaps[i], newMapping, oldMin, oldDef, oldMax, newUser.Minimum,
                            newUser.Middle, newUser.Maximum, withBreakpoints);
                        if (errWith <= err) knots = withBreakpoints;
                    }

                    // Tents: each knot's delta is offset(z) - offset(0); offset(0) = d_i is the bias above.
                    for (int k = 0; k < knots.Count; k++)
                    {
                        double z = knots[k].Z;
                        if (z == 0.0) continue;
                        int delta = (int)HbMath.RoundF((float)((knots[k].Offset - dI) * 16384.0));
                        if (delta == 0) continue;
                        double lower, upper;
                        if (z > 0.0)
                        {
                            lower = knots[k - 1].Z;
                            upper = k + 1 < knots.Count ? knots[k + 1].Z : z;
                        }
                        else
                        {
                            upper = knots[k + 1].Z;
                            lower = k > 0 ? knots[k - 1].Z : z;
                        }
                        if ((deltaBudget -= itemCount) < 0) return s.CheckSuccess(false);
                        itemVars.AddTuple(outer, new SortedDictionary<uint, AxisRange> { [axisTag] = new AxisRange((float)lower, (float)z, (float)upper) },
                            inner, delta, itemCount);
                    }
                }
            }
            else
            {
                // Free or private axis: a non-zero default delta comes back as a bias (once per shared row).
                uint varidx = newVaridx[i];
                if (varidx == NoVariationsIndex) continue;
                if (!processed.Add(varidx)) continue;
                int outer = (int)(varidx >> 16), inner = (int)(varidx & 0xFFFF);
                int dd = ClampToInt(HbMath.RoundF(defaultDeltas[i]));
                if (dd != 0)
                {
                    int itemCount = itemVars.GetItemCount(outer);
                    if ((deltaBudget -= itemCount) < 0) return s.CheckSuccess(false);
                    itemVars.AddTuple(outer, [], inner, dd, itemCount);
                }
            }
        }

        // 7. Region list and optimized varstore.
        if (!itemVars.BuildRegionList()) return false;
        if (!itemVars.AsItemVarStore(true, false)) return false;

        // 8. The optimization's varidx remapping.
        for (int i = 0; i < axisCount; i++)
        {
            if (newVaridx[i] == NoVariationsIndex) continue;
            if (itemVars.VaridxMap.TryGetValue(newVaridx[i], out uint n)) newVaridx[i] = n;
        }

        // 9. avarV2Tail; entries cover the retained axes only.
        List<uint> output = [];
        bool hasNoVariation = false;
        uint maxOuter = 0, maxInner = 0;
        for (int i = 0; i < axisCount; i++)
        {
            if (!plan.AxesIndexMap.ContainsKey((uint)i)) continue;
            uint varidx = newVaridx[i];
            output.Add(varidx);
            if (varidx == NoVariationsIndex)
            {
                hasNoVariation = true;
                continue;
            }
            maxOuter = Math.Max(maxOuter, varidx >> 16);
            maxInner = Math.Max(maxInner, varidx & 0xFFFF);
        }
        uint width, innerBitCount;
        if (hasNoVariation)
        {
            width = 4;
            innerBitCount = 16;
        }
        else
        {
            innerBitCount = Math.Max(1u, BitStorage(maxInner));
            uint outerBitCount = Math.Max(1u, BitStorage(maxOuter));
            width = Math.Clamp((innerBitCount + outerBitCount + 7) / 8, 1u, 4u);
            if (innerBitCount + outerBitCount > width * 8) innerBitCount = (width * 8) - outerBitCount;
        }

        int tailPos = s.AllocateSize(8);
        if (tailPos < 0) return false;
        s.Push();
        if (!IndexMapSubsetPlan.SerializeMap(s, [.. output], width, innerBitCount))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(tailPos, 4, s.PopPack());
        s.Push();
        if (!itemVars.Serialize(s, plan.AxisTags))
        {
            s.PopDiscard();
            return false;
        }
        s.AddLink(tailPos + 4, 4, s.PopPack());
        return true;
    }

    private static uint BitStorage(uint v) => (uint)(32 - System.Numerics.BitOperations.LeadingZeroCount(v));
}
