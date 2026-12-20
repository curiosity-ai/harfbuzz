// Port of normalize_axes_location (hb-subset-plan-var.cc).
using HarfBuzz.OT;
using HarfBuzz.OT.Var;

namespace HarfBuzz.Subset;

internal static partial class SubsetPlanVar
{
    /// <summary><c>normalize_axes_location</c>: user axis limits to normalized coordinates.</summary>
    public static bool NormalizeAxesLocation(Face face, SubsetPlan plan)
    {
        if (plan.UserAxesLocation.Count == 0) return true;

        Fvar fvar = new(face);
        int axisCount = fvar.AxisCount;
        for (int i = 0; i < axisCount; i++)
        {
            uint tag = fvar.AxisTag(i).Value;
            fvar.GetAxis(i, out float minimum, out float middle, out float maximum);
            if (plan.UserAxesLocation.TryGetValue(tag, out AxisRange range) && !range.IsPoint &&
                range.Minimum == minimum && range.Middle == middle && range.Maximum == maximum)
                plan.UserAxesLocation.Remove(tag);
        }
        if (plan.UserAxesLocation.Count == 0) return true;

        plan.NormalizedCoords = new int[axisCount];
        ReadOnlySpan<byte> avar = face.Ot.Avar;
        bool hasAvar = avar.Length != 0;
        float[] normalizedMins = hasAvar ? new float[axisCount] : [];
        float[] normalizedDefaults = hasAvar ? new float[axisCount] : [];
        float[] normalizedMaxs = hasAvar ? new float[axisCount] : [];

        bool axisNotPinned = false;
        uint newAxisIdx = 0;
        int lastIdx = 0;
        for (int i = 0; i < axisCount; i++)
        {
            uint axisTag = fvar.AxisTag(i).Value;
            plan.AxesOldIndexTagMap[(uint)i] = axisTag;
            bool hasRange = plan.UserAxesLocation.TryGetValue(axisTag, out AxisRange axisRange);
            if (!hasRange || !axisRange.IsPoint)
            {
                axisNotPinned = true;
                plan.AxesIndexMap[(uint)i] = newAxisIdx;
                plan.AxisTags.Add(axisTag);
                newAxisIdx++;
            }
            if (!hasRange) continue;

            fvar.GetAxis(i, out float min, out float def, out float max);
            plan.AxesTripleDistances[axisTag] = (def - min, max - def);

            // Normalized to 2.14, as HarfBuzz (and fontTools) do for now.
            float normalizedMin = Round214(fvar.NormalizeAxisValue(i, axisRange.Minimum));
            float normalizedDefault = Round214(fvar.NormalizeAxisValue(i, axisRange.Middle));
            float normalizedMax = Round214(fvar.NormalizeAxisValue(i, axisRange.Maximum));

            if (hasAvar)
            {
                plan.AxesLocationPreAvar[axisTag] = new AxisRange(normalizedMin, normalizedDefault, normalizedMax);
                normalizedMins[i] = normalizedMin;
                normalizedDefaults[i] = normalizedDefault;
                normalizedMaxs[i] = normalizedMax;
                lastIdx = i;
            }
            else
            {
                plan.AxesLocation[axisTag] = new AxisRange(normalizedMin, normalizedDefault, normalizedMax);
                if (normalizedDefault == 0f) normalizedDefault = 0f; // -0 to 0
                if (normalizedDefault != 0f) plan.PinnedAtDefault = false;
                plan.NormalizedCoords[i] = (int)HbMath.RoundF(normalizedDefault * 16384f);
            }
        }
        plan.AllAxesPinned = !axisNotPinned;

        if (hasAvar)
        {
            int coordsLen = lastIdx + 1;
            bool hasV2 = R.U16(avar, 0) >= 2;
            if (hasV2 && !plan.AllAxesPinned)
            {
                // avar2 partial instancing (reachable ranges, self-contained pins) is not ported yet.
                return false;
            }
            Avar.MapCoords2_14(avar, normalizedMins.AsSpan(0, coordsLen));
            Avar.MapCoords2_14(avar, normalizedDefaults.AsSpan(0, coordsLen));
            Avar.MapCoords2_14(avar, normalizedMaxs.AsSpan(0, coordsLen));
            for (int i = 0; i < axisCount; i++)
            {
                uint axisTag = fvar.AxisTag(i).Value;
                if (!plan.UserAxesLocation.ContainsKey(axisTag)) continue;
                plan.AxesLocation[axisTag] = new AxisRange(normalizedMins[i], normalizedDefaults[i], normalizedMaxs[i]);
                float normalizedDefault = normalizedDefaults[i];
                if (normalizedDefault == 0f) normalizedDefault = 0f;
                if (normalizedDefault != 0f) plan.PinnedAtDefault = false;
                plan.NormalizedCoords[i] = (int)HbMath.RoundF(normalizedDefault * 16384f);
            }
        }
        return true;
    }

    /// <summary><c>get_instance_glyphs_contour_points</c>: the source points of every glyph, for gvar instancing.</summary>
    public static bool GetInstanceGlyphsContourPoints(SubsetPlan plan)
    {
        if (plan.UserAxesLocation.Count == 0 || plan.AllAxesPinned) return true;
        Tables.GlyfAccelerator glyf = new(plan.Source);
        long budget = Math.Max(1L << 23, glyf.TableLength);
        OtFace ot = plan.Source.Ot;
        foreach ((uint newGid, uint oldGid) in plan.NewToOldGidList)
        {
            List<ContourPoint> allPoints = [];
            if (newGid == 0 && (plan.Flags & SubsetFlags.NotdefOutline) == 0)
            {
                plan.NewGidContourPointsMap[newGid] = allPoints;
                continue;
            }
            Tables.GlyfGlyph glyph = glyf.GlyphForGid(oldGid);
            if (!Tables.GlyfInstancer.GetAllPointsWithoutVar(ot, glyph, allPoints)) return false;
            if ((budget -= allPoints.Count) < 0) return false;
            plan.NewGidContourPointsMap[newGid] = allPoints;
            if ((plan.Flags & SubsetFlags.OptimizeIupDeltas) != 0 && glyph.Type == Tables.GlyfGlyphType.Composite)
                plan.CompositeNewGids.Add(newGid);
        }
        return true;
    }

    private static float Round214(float v) => HbMath.RoundF(v * 16384f) / 16384f;
    /// <summary><c>update_instance_metrics_map_from_cff2</c>: metrics and bounds of the instanced CFF2 outlines.</summary>
    public static void UpdateInstanceMetricsMapFromCff2(SubsetPlan plan)
    {
        if (!plan.HasNormalizedCoords) return;
        Face face = plan.Source;
        Cff2 cff2 = face.Ot.Cff2;
        if (!cff2.IsValid) return;
        Font font = new(face);
        if (plan.HasAvar2) font.SetVariationCoordsNormalized(plan.NormalizedCoords);
        else
        {
            Variation[] vars = new Variation[plan.UserAxesLocation.Count];
            int n = 0;
            foreach (KeyValuePair<uint, AxisRange> kv in plan.UserAxesLocation) vars[n++] = new Variation(new Tag(kv.Key), kv.Value.Middle);
            font.SetVariations(vars);
        }
        OtFace ot = face.Ot;
        ReadOnlySpan<byte> hvar = ot.Hvar, vvar = ot.Vvar;
        ReadOnlySpan<int> coords = font.Coords;
        ref long budget = ref plan.CffBudget(Cff.Cff1CsOpset.GetSubsetBudget(face.ReferenceTable(new Tag(OtTags.Cff2)).Length));
        HeadMaxpInfo hm = plan.HeadMaxpInfo;
        foreach ((uint oldGid, uint newGid) in plan.GlyphMap)
        {
            if (!cff2.TryGetExtentsUnscaled(oldGid, coords, ref budget, out GlyphExtents e)) continue;
            bool hasBounds = !(e.XBearing == 0 && e.Width == 0 && e.Height == 0 && e.YBearing == 0);
            if (hasBounds)
            {
                hm.XMin = Math.Min(hm.XMin, e.XBearing);
                hm.XMax = Math.Max(hm.XMax, SatAdd(e.XBearing, e.Width));
                hm.YMax = Math.Max(hm.YMax, e.YBearing);
                hm.YMin = Math.Min(hm.YMin, SatAdd(e.YBearing, e.Height));
            }
            if (ot.Hmtx.HasData)
            {
                double aw = ot.Hmtx.GetAdvance(oldGid);
                if (hvar.Length != 0) aw += HbMath.RoundF(AdvanceDelta(hvar, oldGid, coords));
                aw = Math.Clamp(aw, 0, 65535);
                int lsb = e.XBearing;
                if (!hasBounds) ot.Hmtx.TryGetLeadingBearing(oldGid, ref lsb);
                plan.HmtxMap[newGid] = ((uint)aw, lsb);
                if (hasBounds) plan.BoundsWidthVec[newGid] = (uint)e.Width;
            }
            if (ot.Vmtx.HasData)
            {
                double aw = ot.Vmtx.GetAdvance(oldGid);
                if (vvar.Length != 0) aw += HbMath.RoundF(AdvanceDelta(vvar, oldGid, coords));
                aw = Math.Clamp(aw, 0, 65535);
                int tsb = 0;
                if (hasBounds && font.TryGetGlyphVOrigin(oldGid, out _, out int vorgY)) tsb = SatSub(vorgY, e.YBearing);
                else ot.Vmtx.TryGetLeadingBearing(oldGid, ref tsb);
                plan.VmtxMap[newGid] = ((uint)aw, tsb);
                if (hasBounds) plan.BoundsHeightVec[newGid] = (uint)(e.Height == int.MinValue ? int.MaxValue : -e.Height);
            }
        }
        plan.CheckSuccess(budget > 0);
        if (hm.XMin > hm.XMax)
        {
            hm.XMin = hm.XMax = 0;
            hm.YMin = hm.YMax = 0;
        }
    }

    private static int SatAdd(int a, int b) => (int)Math.Clamp((long)a + b, int.MinValue, int.MaxValue);

    private static int SatSub(int a, int b) => (int)Math.Clamp((long)a - b, int.MinValue, int.MaxValue);

    /// <summary><c>HVARVVAR::get_advance_delta_unscaled</c>.</summary>
    private static float AdvanceDelta(ReadOnlySpan<byte> t, uint glyph, ReadOnlySpan<int> coords)
    {
        if (R.U16(t, 0) != 1) return 0;
        int advMap = (int)R.U32(t, 8);
        if (advMap == 0 && glyph > 0xFFFF) return 0;
        uint varIdx = DeltaSetIndexMap.Map(t, advMap, glyph);
        return ItemVariationStore.GetDelta(t, (int)R.U32(t, 4), varIdx, coords);
    }
}
