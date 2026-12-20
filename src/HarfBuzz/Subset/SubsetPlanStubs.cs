// Parts of the plan not yet ported (hb-subset-plan-layout.cc, hb-subset-plan-var.cc, closures).
using HarfBuzz.OT;
using HarfBuzz.Subset.Tables;

namespace HarfBuzz.Subset;


internal static partial class SubsetPlanVar
{
    public static bool NormalizeAxesLocation(Face face, SubsetPlan plan)
    {
        _ = face;
        return plan.UserAxesLocation.Count == 0;
    }

    public static void CollectBaseVariationIndices(SubsetPlan plan) => Tables.BaseSubset.CollectVariationIndices(plan);

    public static void CollectLayoutVariationIndices(SubsetPlan plan) => Var.LayoutVarIndices.Collect(plan);

    public static void UpdateInstanceMetricsMapFromCff2(SubsetPlan plan) => _ = plan;

    public static bool GetInstanceGlyphsContourPoints(SubsetPlan plan) => !plan.HasNormalizedCoords;
}

internal static partial class SubsetClosures
{
    public static void MathClosure(SubsetPlan plan, Set glyphset) => Tables.MathSubset.Closure(plan, glyphset);

    public static void ColrClosure(SubsetPlan plan, Set glyphset) => Tables.ColrClosure.Closure(plan, glyphset);

    public static bool VarcClosure(SubsetPlan plan, Set glyphset)
    {
        _ = plan;
        _ = glyphset;
        return true;
    }


    /// <summary>The seac part of <c>_populate_gids_to_retain</c> (<c>_add_cff_seac_components</c>).</summary>
    public static bool CffSeacClosure(SubsetPlan plan, Set glyphs, Set output)
    {
        ReadOnlySpan<byte> table = plan.Source.Table(OtTags.T("CFF "));
        if (table.Length == 0) return false;
        Cff.Cff1Accelerator cff = new(table.ToArray(), (uint)plan.Source.GlyphCount);
        if (!cff.IsValid) return false;
        bool hasSeac = false;
        ref long budget = ref plan.CffBudget(Cff.Cff1CsOpset.GetSubsetBudget(table.Length));
        foreach (uint gid in glyphs)
        {
            if (cff.GetSeacComponents(gid, out uint baseGlyph, out uint accent, ref budget))
            {
                output.Add(baseGlyph);
                output.Add(accent);
                hasSeac = true;
            }
        }
        // Exhaustion saturates the interpreter budget at exactly 0, not below.
        plan.CheckSuccess(budget > 0);
        return hasSeac;
    }
}

internal sealed class GlyfInstancer
{
    public static GlyfInstancer? Create(SubsetPlan plan)
    {
        _ = plan;
        return null;
    }

    public bool CompileBytesWithDeltas(GlyfGlyph source, ref ReadOnlyMemory<byte> start, ref ReadOnlyMemory<byte> end, ref long budget)
    {
        _ = source;
        _ = start;
        _ = end;
        _ = budget;
        return false;
    }
}
