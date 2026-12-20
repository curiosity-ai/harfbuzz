// Parts of the plan not yet ported (hb-subset-plan-layout.cc, hb-subset-plan-var.cc, closures).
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


    public static bool CffSeacClosure(SubsetPlan plan, Set glyphs, Set output)
    {
        _ = plan;
        _ = glyphs;
        _ = output;
        return false;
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
