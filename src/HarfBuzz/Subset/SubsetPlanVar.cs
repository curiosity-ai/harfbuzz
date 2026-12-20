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
}
