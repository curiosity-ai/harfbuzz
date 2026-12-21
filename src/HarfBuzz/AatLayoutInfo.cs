// Port of the query half of hb-aat-layout.cc / hb-aat-layout.h: which AAT tables a face applies, and
// the feature types and selectors of its 'feat' table.
using HarfBuzz.OT.Aat;

namespace HarfBuzz;

/// <summary>A selector of an AAT feature type (<c>hb_aat_layout_feature_selector_info_t</c>).</summary>
/// <param name="NameId">The 'name' table entry of the selector's name.</param>
/// <param name="Enable">The selector value that turns the setting on.</param>
/// <param name="Disable">
/// The selector value that turns it off: the feature's default selector for exclusive features,
/// <c>Enable + 1</c> otherwise.
/// </param>
public readonly record struct AatFeatureSelectorInfo(uint NameId, uint Enable, uint Disable);

/// <summary>The <c>hb_aat_layout_*</c> queries.</summary>
public static class AatLayoutInfo
{
    /// <summary><c>HB_AAT_LAYOUT_NO_SELECTOR_INDEX</c>: the default index of a non-exclusive feature.</summary>
    public const uint NoSelectorIndex = 0xFFFF;

    /// <summary><c>HB_AAT_LAYOUT_FEATURE_SELECTOR_INVALID</c>.</summary>
    public const uint InvalidSelector = 0xFFFF;

    /// <summary><c>hb_aat_layout_has_substitution</c>: whether the face has a usable morx or mort table.</summary>
    public static bool HasSubstitution(Face face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return AatLayout.HasSubstitution(face);
    }

    /// <summary><c>hb_aat_layout_has_positioning</c>: whether the face has a usable kerx table.</summary>
    public static bool HasPositioning(Face face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return AatLayout.HasPositioning(face);
    }

    /// <summary><c>hb_aat_layout_has_tracking</c>: whether the face has a usable trak table.</summary>
    public static bool HasTracking(Face face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return AatLayout.HasTracking(face);
    }

    /// <summary>
    /// <c>hb_aat_layout_get_feature_types</c>: copies the feature types of the 'feat' table from
    /// <paramref name="start"/> into <paramref name="features"/>; returns the number of feature types.
    /// </summary>
    public static int GetFeatureTypes(Face face, int start, Span<uint> features, out int count)
    {
        ArgumentNullException.ThrowIfNull(face);
        return face.Aat.Feat.GetFeatureTypes(start, features, out count);
    }

    /// <summary><c>hb_aat_layout_feature_type_get_name_id</c>: the 'name' entry of the feature type's name (0 if absent).</summary>
    public static uint FeatureTypeGetNameId(Face face, uint featureType)
    {
        ArgumentNullException.ThrowIfNull(face);
        return face.Aat.Feat.GetFeatureNameId(featureType);
    }

    /// <summary>
    /// <c>hb_aat_layout_feature_type_get_selector_infos</c>: copies the selectors of
    /// <paramref name="featureType"/> from <paramref name="start"/> into <paramref name="selectors"/>;
    /// returns the number of selectors. <paramref name="defaultIndex"/> is the index of the default
    /// selector, or <see cref="NoSelectorIndex"/> for a non-exclusive feature.
    /// </summary>
    public static int FeatureTypeGetSelectorInfos(Face face, uint featureType, int start, Span<AatFeatureSelectorInfo> selectors,
        out int count, out uint defaultIndex)
    {
        ArgumentNullException.ThrowIfNull(face);
        return face.Aat.Feat.GetSelectorInfos(featureType, start, selectors, out count, out defaultIndex);
    }
}
