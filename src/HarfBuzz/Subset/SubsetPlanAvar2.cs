// Port of the avar2 partial-instancing planning of hb-subset-plan-var.cc (_tent_eval, _tent_value_range,
// _compute_avar2_reachable_ranges and the avar2 branch of normalize_axes_location) and of
// _hb_avar2_region_is_dead (hb-ot-layout-common.hh).
using HarfBuzz.OT;
using HarfBuzz.OT.Var;
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset;

internal static partial class SubsetPlanVar
{
    private const long BudgetSubsetAvar2Ranges = 1L << 26; // HB_BUDGET_SUBSET_AVAR2_RANGES
    private const long Budget1 = 1, Budget16 = 16; // HB_BUDGET_1, HB_BUDGET_16

    /// <summary><c>_tent_eval</c>: a variation-region tent at <paramref name="v"/> (invalid regions are 1).</summary>
    private static double TentEval(AxisRange tent, double v)
    {
        double start = tent.Minimum, peak = tent.Middle, end = tent.Maximum;
        if (start > peak || peak > end) return 1.0;
        if (start < 0.0 && end > 0.0 && peak != 0.0) return 1.0;
        if (peak == 0.0 || v == peak) return 1.0;
        if (v <= start || end <= v) return 0.0;
        if (v < peak) return (v - start) / (peak - start);
        return (end - v) / (end - peak);
    }

    /// <summary><c>_tent_value_range</c>: the range of a tent's scalar over [lo, hi].</summary>
    private static void TentValueRange(AxisRange tent, double lo, double hi, out double tmin, out double tmax)
    {
        double a = TentEval(tent, lo), b = TentEval(tent, hi);
        tmin = Math.Min(a, b);
        tmax = Math.Max(a, b);
        if (lo <= tent.Middle && tent.Middle <= hi) tmax = Math.Max(tmax, 1.0);
    }

    /// <summary><c>avar::get_v2_store_and_map</c>: offsets of the avar2 ItemVariationStore and DeltaSetIndexMap (0: none).</summary>
    internal static bool GetAvar2StoreAndMap(ReadOnlySpan<byte> avar, out int store, out int map)
    {
        store = map = 0;
        if (avar.Length < 8 || R.U16(avar, 0) < 2) return false;
        int p = 8;
        int axisCount = R.U16(avar, 6);
        for (int i = 0; i < axisCount; i++) p += 2 + (R.U16(avar, p) * 4);
        map = (int)R.U32(avar, p);
        store = (int)R.U32(avar, p + 4);
        return true;
    }

    /// <summary><c>ItemVariationStore::has_delta_set</c>.</summary>
    internal static bool HasDeltaSet(ReadOnlySpan<byte> t, int store, uint varIdx)
    {
        if (store == 0) return false;
        uint outer = varIdx >> 16, inner = varIdx & 0xFFFF;
        if (outer >= (uint)VarStoreReader.DataSetCount(t, store)) return false;
        int vd = VarStoreReader.DataSet(t, store, (int)outer);
        return inner < (uint)VarStoreReader.ItemCount(t, vd);
    }

    /// <summary><c>DeltaSetIndexMap::map</c> on a possibly-null map (identity then).</summary>
    internal static uint MapIndex(ReadOnlySpan<byte> t, int map, uint v) => OT.Var.DeltaSetIndexMap.Map(t, map, v);

    /// <summary><c>_compute_avar2_reachable_ranges</c>.</summary>
    private static bool ComputeAvar2ReachableRanges(SubsetPlan plan, Fvar fvar, ReadOnlySpan<byte> avar, bool detectSelfContained)
    {
        if (!GetAvar2StoreAndMap(avar, out int store, out int varidxMap)) return false;
        byte[] t = avar.ToArray();
        int axisCount = fvar.AxisCount;

        // Old-intermediate input box per axis.
        Dictionary<uint, (double Lo, double Hi)> box = [];
        for (int a = 0; a < axisCount; a++)
        {
            uint tag = fvar.AxisTag(a).Value;
            double lo = -1.0, hi = 1.0;
            if (plan.UserAxesLocation.ContainsKey(tag))
            {
                if (!plan.OldIntermediates.TryGetValue(tag, out AxisRange oldInt)) return false;
                lo = oldInt.Minimum;
                hi = oldInt.Maximum;
            }
            else if ((fvar.AxisFlags(a) & 1) != 0)
            {
                lo = hi = 0.0; // private axis: intermediate is always 0
            }
            box[tag] = (lo, hi);
        }

        List<SortedDictionary<uint, AxisRange>> regions = [];
        if (store != 0 && !ItemVariations.GetVarRegions(t, store, plan.AxesOldIndexTagMap, regions)) return false;

        Dictionary<uint, int> gridPos = [];
        List<List<double>> gridPoints = [];
        long budget = BudgetSubsetAvar2Ranges;
        for (int i = 0; i < axisCount; i++)
        {
            gridPos.Clear();
            gridPoints.Clear();
            uint tag = fvar.AxisTag(i).Value;
            if (!box.TryGetValue(tag, out (double Lo, double Hi) identity)) return false;

            // The row's active regions (non-zero delta); unresolved rows behave as "no variation".
            List<(int Delta, int Region)> active = [];
            bool nonnegative = identity.Lo >= 0.0;
            bool nonpositive = identity.Hi <= 0.0;
            uint varidx = MapIndex(t, varidxMap, (uint)i);
            if (varidx != Layout.LayoutSubset.NoVariationsIndex && !HasDeltaSet(t, store, varidx))
                varidx = Layout.LayoutSubset.NoVariationsIndex;
            if (varidx != Layout.LayoutSubset.NoVariationsIndex)
            {
                int vd = VarStoreReader.DataSet(t, store, (int)(varidx >> 16));
                uint inner = varidx & 0xFFFF;
                int deltaBytes = VarStoreReader.DeltaBytes(t, vd);
                int rowSize = VarStoreReader.RowSize(t, vd);
                int regionCount = VarStoreReader.RegionIndexCount(t, vd);
                // Out of budget: record nothing for the remaining axes (correct, only less tight).
                if (!SpendBudget(ref budget, Budget1, regionCount)) return true;
                for (int r = 0; r < regionCount; r++)
                {
                    int delta = VarStoreReader.GetItemDeltaFast(t, vd, inner, r, deltaBytes, rowSize);
                    if (delta == 0) continue;
                    int regionIdx = (int)VarStoreReader.RegionIndex(t, vd, r);
                    if (regionIdx >= regions.Count) return false;
                    active.Add((delta, regionIdx));
                    nonnegative &= delta >= 0;
                    nonpositive &= delta <= 0;
                }
            }

            const int MaxGrid = 1 << 14;
            bool exact = true;
            double dmin = 0.0, dmax = 0.0, vmin = 0.0, vmax = 0.0;

            int AddGridAxis(uint gt)
            {
                if (gridPos.TryGetValue(gt, out int pos)) return pos;
                int newPos = gridPos.Count;
                double blo = -1.0, bhi = 1.0;
                if (box.TryGetValue(gt, out (double Lo, double Hi) input)) (blo, bhi) = input;
                gridPoints.Add([blo, bhi]);
                gridPos[gt] = newPos;
                return newPos;
            }

            AddGridAxis(tag);
            List<List<(int Pos, AxisRange Tent)>> regionTents = [];
            long numTents = 0;
            foreach ((int _, int regionIdx) in active)
            {
                if (!SpendBudget(ref budget, Budget16, 1 + regions[regionIdx].Count)) return true;
                List<(int, AxisRange)> tents = [];
                regionTents.Add(tents);
                foreach ((uint axisTag, AxisRange tent) in regions[regionIdx])
                {
                    // Tents the runtime ignores (constant scalar 1) add no breakpoints.
                    if (tent.Middle == 0f || tent.Minimum > tent.Middle || tent.Middle > tent.Maximum ||
                        (tent.Minimum < 0f && tent.Maximum > 0f))
                        continue;
                    int pos = AddGridAxis(axisTag);
                    List<double> points = gridPoints[pos];
                    double blo = points[0], bhi = points[1];
                    points.Add(Math.Clamp((double)tent.Minimum, blo, bhi));
                    points.Add(Math.Clamp((double)tent.Middle, blo, bhi));
                    points.Add(Math.Clamp((double)tent.Maximum, blo, bhi));
                    tents.Add((pos, tent));
                }
                numTents += tents.Count;
            }

            long gridSize = 1;
            foreach (List<double> points in gridPoints)
            {
                points.Sort();
                int n = 0;
                for (int j = 0; j < points.Count; j++)
                    if (n == 0 || points[j] != points[n - 1]) points[n++] = points[j];
                points.RemoveRange(n, points.Count - n);
                if (gridSize > MaxGrid / points.Count)
                {
                    exact = false;
                    break;
                }
                gridSize *= points.Count;
            }

            // Every vertex evaluates every tent of every active region.
            if (exact)
            {
                long cost = gridSize * (active.Count + numTents);
                if (cost <= budget) budget -= cost;
                else exact = false;
            }

            if (exact)
            {
                int[] odometer = new int[gridPos.Count];
                bool first = true;
                while (true)
                {
                    double deltaSum = 0.0;
                    for (int r = 0; r < active.Count; r++)
                    {
                        double scalar = 1.0;
                        foreach ((int pos, AxisRange tent) in regionTents[r])
                        {
                            double v = gridPoints[pos][odometer[pos]];
                            scalar *= TentEval(tent, v);
                            if (scalar == 0.0) break;
                        }
                        deltaSum += scalar * active[r].Delta;
                    }
                    double coord = gridPoints[0][odometer[0]];
                    double value = coord + (deltaSum / 16384.0);
                    if (first)
                    {
                        dmin = dmax = deltaSum;
                        vmin = vmax = value;
                        first = false;
                    }
                    else
                    {
                        dmin = Math.Min(dmin, deltaSum);
                        dmax = Math.Max(dmax, deltaSum);
                        vmin = Math.Min(vmin, value);
                        vmax = Math.Max(vmax, value);
                    }
                    int k = 0;
                    for (; k < odometer.Length; k++)
                    {
                        if (++odometer[k] < gridPoints[k].Count) break;
                        odometer[k] = 0;
                    }
                    if (k == odometer.Length) break;
                }
            }
            else
            {
                foreach ((int delta, int regionIdx) in active)
                {
                    double smin = 1.0, smax = 1.0;
                    foreach ((uint axisTag, AxisRange tent) in regions[regionIdx])
                    {
                        double blo = -1.0, bhi = 1.0;
                        if (box.TryGetValue(axisTag, out (double Lo, double Hi) input)) (blo, bhi) = input;
                        TentValueRange(tent, blo, bhi, out double tmin, out double tmax);
                        smin *= tmin;
                        smax *= tmax;
                        if (smax == 0.0) break;
                    }
                    if (delta > 0)
                    {
                        dmin += smin * delta;
                        dmax += smax * delta;
                    }
                    else
                    {
                        dmin += smax * delta;
                        dmax += smin * delta;
                    }
                }
                vmin = identity.Lo + (dmin / 16384.0);
                vmax = identity.Hi + (dmax / 16384.0);
            }

            // A pinned axis whose delta is constant over the box is self-contained: its final coordinate is a constant.
            if (detectSelfContained && dmin == dmax && plan.UserAxesLocation.TryGetValue(tag, out AxisRange user) && user.IsPoint)
            {
                int vInt = (int)HbMath.RoundF((float)identity.Lo * 16384f) +
                           (int)Math.Clamp(HbMath.RoundF((float)dmin), -(float)(1 << 15), (float)(1 << 15));
                vInt = Math.Clamp(vInt, -(1 << 14), 1 << 14);
                plan.Avar2SelfContained[tag] = vInt / 16384.0;
                continue; // axis is dropped; no region can reference it afterwards
            }

            // Pad by one F2Dot14 unit against rounding differences with the runtime's fixed-point evaluation.
            double rlo = Math.Clamp(vmin - (1.0 / 16384.0), -1.0, 1.0);
            double rhi = Math.Clamp(vmax + (1.0 / 16384.0), -1.0, 1.0);
            rlo = Math.Floor(rlo * 16384.0) / 16384.0;
            rhi = Math.Ceiling(rhi * 16384.0) / 16384.0;
            // A sum of nonnegative (or nonpositive) terms cannot cross zero.
            if (nonnegative) rlo = Math.Max(rlo, 0.0);
            if (nonpositive) rhi = Math.Min(rhi, 0.0);
            if (rlo <= -1.0 && rhi >= 1.0) continue; // not constraining
            plan.Avar2ReachableRanges[tag] = new AxisRange((float)rlo, (float)Math.Clamp(0.0, rlo, rhi), (float)rhi);
        }
        return true;
    }

    private static bool SpendBudget(ref long budget, long unit, long count)
    {
        budget -= unit * count;
        return budget >= 0;
    }

    /// <summary>The avar2 branch of <c>normalize_axes_location</c> (avar2 data, not every axis pinned).</summary>
    private static bool NormalizeAvar2(Face face, SubsetPlan plan, Fvar fvar, ReadOnlySpan<byte> avar, float[] mins, float[] defaults,
        float[] maxs, int coordsLen)
    {
        // Use the v1-only mapping to get intermediate-space coords (IVS rebasing and offset compensation).
        plan.HasAvar2 = true;
        Avar.MapCoords2_14(avar, mins.AsSpan(0, coordsLen), true);
        Avar.MapCoords2_14(avar, defaults.AsSpan(0, coordsLen), true);
        Avar.MapCoords2_14(avar, maxs.AsSpan(0, coordsLen), true);
        int axisCount = fvar.AxisCount;
        for (int i = 0; i < axisCount; i++)
        {
            uint tag = fvar.AxisTag(i).Value;
            if (plan.UserAxesLocation.ContainsKey(tag)) plan.OldIntermediates[tag] = new AxisRange(mins[i], defaults[i], maxs[i]);
        }

        // Self-contained pins are removed from fvar; CFF2 has no partial-pin instancing path, so no detection then.
        bool detectSelfContained = face.ReferenceTable(new Tag(OtTags.Cff2)).Length == 0;
        if (!ComputeAvar2ReachableRanges(plan, fvar, avar, detectSelfContained)) return false;

        // VARC overrides can reach coordinates outside the font-level ranges: do not cull with those ranges.
        if (!plan.DropTables.Contains(OtTags.T("VARC")) && face.ReferenceTable(new Tag(OtTags.T("VARC"))).Length != 0)
            plan.Avar2ReachableRanges.Clear();

        // Keep all axes in fvar (pinned ones as hidden), except self-contained pinned axes.
        plan.AxesIndexMap.Clear();
        plan.AxisTags.Clear();
        uint retained = 0;
        for (int i = 0; i < axisCount; i++)
        {
            uint tag = fvar.AxisTag(i).Value;
            if (plan.Avar2SelfContained.ContainsKey(tag)) continue;
            plan.AxesIndexMap[(uint)i] = retained++;
            plan.AxisTags.Add(tag);
        }

        // The other tables see only the self-contained pins, as an ordinary partial instancing in old final space.
        plan.AxesLocation.Clear();
        if (plan.Avar2SelfContained.Count != 0)
        {
            bool scPinnedAtDefault = true;
            foreach ((uint tag, double v) in plan.Avar2SelfContained)
            {
                plan.AxesLocation[tag] = AxisRange.Pin((float)v);
                if (v != 0.0) scPinnedAtDefault = false;
            }
            for (int i = 0; i < axisCount; i++)
                plan.NormalizedCoords[i] = plan.Avar2SelfContained.TryGetValue(fvar.AxisTag(i).Value, out double v)
                    ? (int)HbMath.RoundF((float)(v * 16384.0)) : 0;
            plan.PinnedAtDefault = scPinnedAtDefault;
        }
        else
        {
            plan.NormalizedCoords = [];
        }
        return true;
    }
}

internal static class Avar2Culling
{
    /// <summary>
    /// <c>_hb_avar2_region_is_dead</c>: whether some axis's tent is zero over that axis's entire reachable range.
    /// </summary>
    public static bool RegionIsDead(IEnumerable<KeyValuePair<uint, AxisRange>> axisTuples, Dictionary<uint, AxisRange> reachable)
    {
        foreach ((uint tag, AxisRange tent) in axisTuples)
        {
            if (!reachable.TryGetValue(tag, out AxisRange range)) continue;
            int start = (int)HbMath.RoundF(tent.Minimum * 16384f);
            int peak = (int)HbMath.RoundF(tent.Middle * 16384f);
            int end = (int)HbMath.RoundF(tent.Maximum * 16384f);
            if (peak == 0) continue;
            if (start > peak || peak > end) continue;
            if (start < 0 && end > 0) continue;
            int lo = (int)HbMath.RoundF(range.Minimum * 16384f);
            int hi = (int)HbMath.RoundF(range.Maximum * 16384f);
            // Endpoints have zero support unless they are also the peak.
            if ((hi <= start && hi < peak) || (lo >= end && lo > peak)) return true;
        }
        return false;
    }

    /// <summary><c>ItemVariationStore::collect_dead_regions</c>; null when nothing is culled.</summary>
    public static Set? CollectDeadRegions(SubsetPlan plan, byte[] t, int ivs)
    {
        if (!plan.HasAvar2 || plan.Avar2ReachableRanges.Count == 0) return null;
        List<SortedDictionary<uint, AxisRange>> regions = [];
        if (!ItemVariations.GetVarRegions(t, ivs, plan.AxesOldIndexTagMap, regions)) return null;
        Set dead = new();
        for (int i = 0; i < regions.Count; i++)
            if (RegionIsDead(regions[i], plan.Avar2ReachableRanges)) dead.Add((uint)i);
        return dead.Population != 0 ? dead : null;
    }
}
