// Port of hb-ot-var.h / hb-ot-var.cc: the public fvar/avar API.
using HarfBuzz.OT.Var;

namespace HarfBuzz;

/// <summary>Flags of a variation axis (<c>hb_ot_var_axis_flags_t</c>).</summary>
[Flags]
public enum OtVarAxisFlags : uint
{
    None = 0,
    /// <summary>The axis should not be exposed directly in user interfaces.</summary>
    Hidden = 1,
}

/// <summary>A variation axis (<c>hb_ot_var_axis_info_t</c>).</summary>
public readonly record struct OtVarAxisInfo(int AxisIndex, Tag Tag, OtNameId NameId, OtVarAxisFlags Flags, float MinValue, float DefaultValue, float MaxValue);

/// <summary>The OpenType font variations API (<c>hb_ot_var_*</c>).</summary>
public static class OtVar
{
    /// <summary><c>HB_OT_VAR_NO_AXIS_INDEX</c>.</summary>
    public const uint NoAxisIndex = 0xFFFFFFFF;

    /// <summary><c>hb_ot_var_has_data</c>: whether the face has an fvar table.</summary>
    public static bool HasData(Face face) => new Fvar(face).HasData;

    /// <summary><c>hb_ot_var_get_axis_count</c>.</summary>
    public static int GetAxisCount(Face face) => new Fvar(face).AxisCount;

    private static OtVarAxisInfo AxisInfo(in Fvar fvar, int a)
    {
        fvar.GetAxis(a, out float min, out float def, out float max);
        return new OtVarAxisInfo(a, fvar.AxisTag(a), fvar.AxisNameId(a), (OtVarAxisFlags)fvar.AxisFlags(a), min, def, max);
    }

    /// <summary><c>hb_ot_var_get_axis_infos</c>: fills <paramref name="axes"/> from <paramref name="start"/>;
    /// returns the number of axes.</summary>
    public static int GetAxisInfos(Face face, int start, Span<OtVarAxisInfo> axes, out int count)
    {
        var fvar = new Fvar(face);
        int total = fvar.AxisCount;
        count = (uint)start < (uint)total ? Math.Min(axes.Length, total - start) : 0;
        for (int i = 0; i < count; i++)
        {
            axes[i] = AxisInfo(fvar, start + i);
        }
        return total;
    }

    /// <summary>All the face's axes.</summary>
    public static OtVarAxisInfo[] GetAxisInfos(Face face)
    {
        var axes = new OtVarAxisInfo[GetAxisCount(face)];
        GetAxisInfos(face, 0, axes, out _);
        return axes;
    }

    /// <summary><c>hb_ot_var_find_axis_info</c>.</summary>
    public static bool TryFindAxisInfo(Face face, Tag axisTag, out OtVarAxisInfo info)
    {
        var fvar = new Fvar(face);
        int a = fvar.FindAxis(axisTag);
        info = a < 0 ? default : AxisInfo(fvar, a);
        return a >= 0;
    }

    /// <summary><c>hb_ot_var_get_named_instance_count</c>.</summary>
    public static int GetNamedInstanceCount(Face face) => new Fvar(face).InstanceCount;

    /// <summary><c>hb_ot_var_named_instance_get_subfamily_name_id</c>.</summary>
    public static OtNameId GetNamedInstanceSubfamilyNameId(Face face, int instance) => new Fvar(face).InstanceSubfamilyNameId(instance);

    /// <summary><c>hb_ot_var_named_instance_get_postscript_name_id</c>.</summary>
    public static OtNameId GetNamedInstancePostscriptNameId(Face face, int instance) => new Fvar(face).InstancePostscriptNameId(instance);

    /// <summary><c>hb_ot_var_named_instance_get_design_coords</c>: writes the instance's coordinates (as many
    /// as fit) into <paramref name="coords"/>; returns the number of axes (0 for an unknown instance).</summary>
    public static int GetNamedInstanceDesignCoords(Face face, int instance, Span<float> coords, out int count)
    {
        var fvar = new Fvar(face);
        if (!fvar.TryGetNamedInstance(instance, coords))
        {
            count = 0;
            return 0;
        }
        count = Math.Min(coords.Length, fvar.AxisCount);
        return fvar.AxisCount;
    }

    /// <summary><c>hb_ot_var_normalize_variations</c>: the 2.14 normalized coordinates of
    /// <paramref name="variations"/> (other axes at their default) into <paramref name="coords"/>.</summary>
    public static void NormalizeVariations(Face face, ReadOnlySpan<Variation> variations, Span<int> coords)
    {
        var fvar = new Fvar(face);
        var c = new int[coords.Length];
        foreach (Variation v in variations)
        {
            int a = fvar.FindAxis(v.Tag);
            if (a >= 0 && a < c.Length)
            {
                c[a] = (int)HbMath.RoundF(fvar.NormalizeAxisValue(a, v.Value) * 65536.0f);
            }
        }
        Avar.MapCoords16_16(face, c);
        for (int i = 0; i < c.Length; i++)
        {
            coords[i] = (c[i] + 2) >> 2;
        }
    }

    /// <summary><c>hb_ot_var_normalize_coords</c>: design coordinates (one per axis, in order) to 2.14
    /// normalized coordinates.</summary>
    public static void NormalizeCoords(Face face, ReadOnlySpan<float> designCoords, Span<int> normalizedCoords)
    {
        var fvar = new Fvar(face);
        int n = Math.Min(designCoords.Length, normalizedCoords.Length);
        var c = new int[n];
        for (int i = 0; i < n; i++)
        {
            c[i] = (int)HbMath.RoundF(fvar.NormalizeAxisValue(i, designCoords[i]) * 65536.0f);
        }
        Avar.MapCoords16_16(face, c);
        for (int i = 0; i < n; i++)
        {
            normalizedCoords[i] = (c[i] + 2) >> 2;
        }
    }
}
