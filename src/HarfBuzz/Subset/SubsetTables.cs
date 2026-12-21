// Port of the table dispatch of hb-subset-table-{other,layout,var,cff,color}.cc.
using HarfBuzz.OT;
using HarfBuzz.Subset.Tables;

namespace HarfBuzz.Subset;

internal static class SubsetTables
{
    /// <summary>STAT instancing (set when ported).</summary>
    public static SubsetTableHandler? Stat = StatSubset.Subset;

    /// <summary>cvt with cvar deltas applied (set when ported).</summary>
    public static Func<SubsetPlan, bool>? CvtWithCvar = Var.CvarInstancer.AddCvtAndApplyDeltas;

    /// <summary>
    /// The handler for <paramref name="tag"/>; <paramref name="handled"/> is set when the table is
    /// handled without a serializer (skipped or passed through) with <paramref name="result"/>.
    /// </summary>
    public static SubsetTableHandler? Find(SubsetPlan plan, uint tag, out bool handled, out bool result)
    {
        handled = false;
        result = true;
        switch (new Tag(tag).ToString())
        {
            // hb-subset-table-other.cc
            case "glyf": return GlyfSubset.Subset;
            case "GLYF": return GlyfSubset.Subset;
            case "hdmx": return BasicTables.HdmxSubset;
            case "name": return BasicTables.NameSubset;
            case "hhea":
            case "vhea":
            case "HHEA":
            case "VHEA":
            case "loca":
            case "LOCA":
                handled = true;
                return null;
            case "hmtx":
            case "HMTX":
                return BasicTables.HmtxSubset;
            case "vmtx":
            case "VMTX":
                return BasicTables.VmtxSubset;
            case "maxp":
            case "MAXP":
                return BasicTables.MaxpSubset;
            case "cmap": return CmapSubset.Subset;
            case "DMAP": return CmapSubset.SubsetDmap;
            case "OS/2": return BasicTables.Os2Subset;
            case "post": return BasicTables.PostSubset;
            // hb-subset-table-color.cc
            case "sbix": return SbixSubset.Subset;
            case "CBLC": return CblcSubset.Subset;
            case "COLR": return ColrSubset.Subset;
            case "MATH": return MathSubset.Subset;
            case "BASE": return BaseSubset.Subset;
            case "CPAL": return CpalSubset.Subset;
            case "CBDT":
                handled = true;
                return null;
            // hb-subset-table-var.cc
            case "HVAR": return Var.HvarSubset.SubsetHvar;
            case "VVAR": return Var.HvarSubset.SubsetVvar;
            case "gvar": return Var.GvarSubset.SubsetGvar;
            case "GVAR": return Var.GvarSubset.SubsetGVAR;
            case "VARC": return VarcSubset.Subset;
            case "fvar":
                if (plan.UserAxesLocation.Count == 0)
                {
                    handled = true;
                    result = Subsetter.Passthrough(plan, tag);
                    return null;
                }
                return FvarSubset.Subset;
            case "avar":
                if (plan.UserAxesLocation.Count == 0)
                {
                    handled = true;
                    result = Subsetter.Passthrough(plan, tag);
                    return null;
                }
                return AvarSubset.Subset;
            case "MVAR":
                if (plan.UserAxesLocation.Count == 0)
                {
                    handled = true;
                    result = Subsetter.Passthrough(plan, tag);
                    return null;
                }
                return Var.MvarSubset.Subset;
            case "cvar":
                if (plan.UserAxesLocation.Count == 0 || (plan.HasAvar2 && !plan.HasNormalizedCoords))
                {
                    handled = true;
                    result = Subsetter.Passthrough(plan, tag);
                    return null;
                }
                return Var.CvarInstancer.Subset;
            // hb-subset-table-cff.cc
            case "CFF ": return Cff.Cff1Subset.Subset;
            case "CFF2": return Cff.Cff2Subset.Subset;
            case "VORG": return VorgSubset.Subset;
            // hb-subset-table-layout.cc
            case "GDEF": return Layout.GdefSubset.Subset;
            case "GSUB": return Layout.GsubSubset.Subset;
            case "GPOS": return Layout.GposSubset.Subset;
        }
        return LayoutVarColorCff(plan, tag, ref handled, ref result);
    }

    // Filled in by the layout, variation, CFF and color ports.
    private static SubsetTableHandler? LayoutVarColorCff(SubsetPlan plan, uint tag, ref bool handled, ref bool result)
    {
        _ = plan;
        _ = tag;
        _ = handled;
        _ = result;
        return null;
    }
}
