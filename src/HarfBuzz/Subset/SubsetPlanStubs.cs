// Parts of the plan not yet ported (hb-subset-plan-layout.cc, hb-subset-plan-var.cc, closures).
using HarfBuzz.Subset.Tables;

namespace HarfBuzz.Subset;

internal static partial class SubsetPlanLayout
{
    public static void RemapUsedMarkSets(SubsetPlan plan) => _ = plan;

    public static void PopulateGidsToRetain(SubsetPlan plan, Set dropTables)
    {
        _ = plan;
        _ = dropTables;
    }
}

internal static partial class SubsetPlanVar
{
    public static bool NormalizeAxesLocation(Face face, SubsetPlan plan)
    {
        _ = face;
        return plan.UserAxesLocation.Count == 0;
    }

    public static void CollectBaseVariationIndices(SubsetPlan plan) => _ = plan;

    public static void CollectLayoutVariationIndices(SubsetPlan plan) => _ = plan;

    public static void UpdateInstanceMetricsMapFromCff2(SubsetPlan plan) => _ = plan;

    public static bool GetInstanceGlyphsContourPoints(SubsetPlan plan) => !plan.HasNormalizedCoords;
}

internal static partial class SubsetClosures
{
    public static void MathClosure(SubsetPlan plan, Set glyphset)
    {
        _ = plan;
        _ = glyphset;
    }

    public static void ColrClosure(SubsetPlan plan, Set glyphset)
    {
        _ = plan;
        _ = glyphset;
    }

    public static bool VarcClosure(SubsetPlan plan, Set glyphset)
    {
        _ = plan;
        _ = glyphset;
        return true;
    }

    public static void NameIdClosure(SubsetPlan plan, Set dropTables)
    {
        _ = plan;
        _ = dropTables;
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

internal static class Repacker
{
    public static byte[]? ResolveOverflows(IReadOnlyList<SerializeObject?> graph, byte[] buf, uint tag)
    {
        _ = graph;
        _ = buf;
        _ = tag;
        return null;
    }
}
