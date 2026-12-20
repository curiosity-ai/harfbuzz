// Port of the public API of hb-ot-layout.h / hb-ot-layout.cc (OpenType layout queries over GDEF, GSUB,
// GPOS and BASE). The walks behind collection and closure are in OT/Layout/Closure.cs.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;

namespace HarfBuzz;

/// <summary>GDEF glyph classes (<c>hb_ot_layout_glyph_class_t</c>).</summary>
public enum GlyphClass : byte
{
    Unclassified = 0,
    BaseGlyph = 1,
    Ligature = 2,
    Mark = 3,
    Component = 4,
}

/// <summary>
/// OpenType layout queries (<c>hb_ot_layout_*</c>). <c>tableTag</c> is <see cref="Tags.Gsub"/> or
/// <see cref="Tags.Gpos"/>; any other tag reads as an empty table. Script, language and feature
/// indices are those of the table; the paged getters fill a span from <c>start</c> and return the total.
/// </summary>
public static partial class OtLayoutInfo
{
    /// <summary><c>HB_OT_LAYOUT_NO_SCRIPT_INDEX</c>.</summary>
    public const int NoScriptIndex = 0xFFFF;

    /// <summary><c>HB_OT_LAYOUT_NO_FEATURE_INDEX</c>.</summary>
    public const int NoFeatureIndex = 0xFFFF;

    /// <summary><c>HB_OT_LAYOUT_DEFAULT_LANGUAGE_INDEX</c>: the script's default LangSys.</summary>
    public const int DefaultLanguageIndex = 0xFFFF;

    /// <summary><c>HB_OT_LAYOUT_NO_VARIATIONS_INDEX</c>.</summary>
    public const uint NoVariationsIndex = 0xFFFFFFFF;

    /// <summary><c>HB_OT_TAG_DEFAULT_SCRIPT</c> ('DFLT').</summary>
    public static readonly Tag DefaultScriptTag = new(OtTag.DefaultScript);

    /// <summary><c>HB_OT_TAG_DEFAULT_LANGUAGE</c> ('dflt').</summary>
    public static readonly Tag DefaultLanguageTag = new(OtTag.DefaultLanguage);

    private static readonly GsubGpos EmptyTable = new(ReadOnlyMemory<byte>.Empty, gsub: true);

    private const uint GsubTag = 0x47535542, GposTag = 0x47504F53;

    /// <summary><c>HB_OT_TAG_GSUB</c>.</summary>
    public static Tag GsubTableTag => new(GsubTag);

    /// <summary><c>HB_OT_TAG_GPOS</c>.</summary>
    public static Tag GposTableTag => new(GposTag);

    /// <summary><c>HB_OT_TAG_GDEF</c>.</summary>
    public static Tag GdefTableTag => new(0x47444546);

    /// <summary><c>HB_OT_TAG_JSTF</c>.</summary>
    public static Tag JstfTableTag => new(0x4A535446);

    /// <summary><c>HB_OT_TAG_BASE</c>.</summary>
    public static Tag BaseTableTag => new(0x42415345);

    private static GsubGpos Table(Face face, Tag tableTag) => tableTag.Value switch
    {
        GsubTag => face.Ot.Gsub,
        GposTag => face.Ot.Gpos,
        _ => EmptyTable,
    };

    private static int Page<T>(int total, int start, Span<T> output, out int count, Func<int, T> item)
    {
        count = 0;
        if ((uint)start < (uint)total)
        {
            count = Math.Min(output.Length, total - start);
            for (int i = 0; i < count; i++)
            {
                output[i] = item(start + i);
            }
        }
        return total;
    }

    // ---- GDEF.

    /// <summary><c>hb_ot_layout_has_glyph_classes</c>.</summary>
    public static bool HasGlyphClasses(Face face) => face.Ot.Gdef.HasGlyphClasses;

    /// <summary><c>hb_ot_layout_get_glyph_class</c>.</summary>
    public static GlyphClass GetGlyphClass(Face face, uint glyph) => (GlyphClass)face.Ot.Gdef.GetGlyphClass(glyph);

    /// <summary><c>hb_ot_layout_get_glyphs_in_class</c>: adds the glyphs of <paramref name="klass"/> to <paramref name="glyphs"/>.</summary>
    public static void GetGlyphsInClass(Face face, GlyphClass klass, Set glyphs)
    {
        Gdef gdef = face.Ot.Gdef;
        ClassDefSet.CollectClass(gdef.Table, gdef.GlyphClassDef, glyphs, (uint)klass);
    }

    // ---- Scripts, languages, features.

    /// <summary><c>hb_ot_layout_table_get_script_tags</c>.</summary>
    public static int GetScriptTags(Face face, Tag tableTag, int start, Span<Tag> tags, out int count)
    {
        GsubGpos g = Table(face, tableTag);
        return Page(g.ScriptCount, start, tags, out count, i => new Tag(g.ScriptTag(i)));
    }

    /// <summary>Every script tag of the table.</summary>
    public static Tag[] GetScriptTags(Face face, Tag tableTag)
    {
        GsubGpos g = Table(face, tableTag);
        var tags = new Tag[g.ScriptCount];
        GetScriptTags(face, tableTag, 0, tags, out _);
        return tags;
    }

    /// <summary>
    /// <c>hb_ot_layout_table_find_script</c>: true when the script is found; otherwise false with the index
    /// of the 'DFLT', 'dflt' or 'latn' script when one exists, else <see cref="NoScriptIndex"/>.
    /// </summary>
    public static bool TableFindScript(Face face, Tag tableTag, Tag scriptTag, out int scriptIndex)
    {
        GsubGpos g = Table(face, tableTag);
        if ((scriptIndex = g.FindScriptIndex(scriptTag.Value)) >= 0)
        {
            return true;
        }
        foreach (uint fallback in (ReadOnlySpan<uint>)[OtTag.DefaultScript, OtTag.DefaultLanguage, OtLayout.LatinScriptTag])
        {
            if ((scriptIndex = g.FindScriptIndex(fallback)) >= 0)
            {
                return false;
            }
        }
        scriptIndex = NoScriptIndex;
        return false;
    }

    /// <summary>
    /// <c>hb_ot_layout_table_select_script</c>: the first of <paramref name="scriptTags"/> the table has (true),
    /// else 'DFLT', 'dflt' or 'latn' (false), else <see cref="NoScriptIndex"/> and tag 0.
    /// </summary>
    public static bool TableSelectScript(Face face, Tag tableTag, ReadOnlySpan<Tag> scriptTags, out int scriptIndex, out Tag chosenScript)
    {
        GsubGpos g = Table(face, tableTag);
        foreach (Tag tag in scriptTags)
        {
            if ((scriptIndex = g.FindScriptIndex(tag.Value)) >= 0)
            {
                chosenScript = tag;
                return true;
            }
        }
        foreach (uint fallback in (ReadOnlySpan<uint>)[OtTag.DefaultScript, OtTag.DefaultLanguage, OtLayout.LatinScriptTag])
        {
            if ((scriptIndex = g.FindScriptIndex(fallback)) >= 0)
            {
                chosenScript = new Tag(fallback);
                return false;
            }
        }
        scriptIndex = NoScriptIndex;
        chosenScript = default;
        return false;
    }

    /// <summary><c>hb_ot_layout_table_get_feature_tags</c>.</summary>
    public static int GetFeatureTags(Face face, Tag tableTag, int start, Span<Tag> tags, out int count)
    {
        GsubGpos g = Table(face, tableTag);
        return Page(g.FeatureCount, start, tags, out count, i => new Tag(g.FeatureTag(i)));
    }

    /// <summary>Every feature tag of the table (in feature index order, with repeats).</summary>
    public static Tag[] GetFeatureTags(Face face, Tag tableTag)
    {
        var tags = new Tag[Table(face, tableTag).FeatureCount];
        GetFeatureTags(face, tableTag, 0, tags, out _);
        return tags;
    }

    /// <summary><c>hb_ot_layout_table_find_feature</c>: the first feature index with <paramref name="featureTag"/>.</summary>
    public static bool TableFindFeature(Face face, Tag tableTag, Tag featureTag, out int featureIndex)
    {
        GsubGpos g = Table(face, tableTag);
        for (int i = 0; i < g.FeatureCount; i++)
        {
            if (g.FeatureTag(i) == featureTag.Value)
            {
                featureIndex = i;
                return true;
            }
        }
        featureIndex = NoFeatureIndex;
        return false;
    }

    private static int ScriptOffset(GsubGpos g, int scriptIndex) =>
        (uint)scriptIndex < (uint)g.ScriptCount ? g.ScriptOffset(scriptIndex) : 0;

    /// <summary><c>hb_ot_layout_script_get_language_tags</c>.</summary>
    public static int GetLanguageTags(Face face, Tag tableTag, int scriptIndex, int start, Span<Tag> tags, out int count)
    {
        GsubGpos g = Table(face, tableTag);
        int s = ScriptOffset(g, scriptIndex);
        ReadOnlySpan<byte> t = g.Table;
        int total = s == 0 ? 0 : R.U16(t, s + 2);
        return Page(total, start, tags, out count, i => new Tag(R.U32(g.Table, s + 4 + (i * 6))));
    }

    /// <summary>Every language tag of a script.</summary>
    public static Tag[] GetLanguageTags(Face face, Tag tableTag, int scriptIndex)
    {
        int total = GetLanguageTags(face, tableTag, scriptIndex, 0, [], out _);
        var tags = new Tag[total];
        GetLanguageTags(face, tableTag, scriptIndex, 0, tags, out _);
        return tags;
    }

    /// <summary>
    /// <c>hb_ot_layout_script_select_language2</c>: the first of <paramref name="languageTags"/> the script
    /// has (true), else 'dflt' (false), else <see cref="DefaultLanguageIndex"/> and tag 0.
    /// </summary>
    public static bool ScriptSelectLanguage(Face face, Tag tableTag, int scriptIndex, ReadOnlySpan<Tag> languageTags, out int languageIndex, out Tag chosenLanguage)
    {
        GsubGpos g = Table(face, tableTag);
        foreach (Tag tag in languageTags)
        {
            if ((languageIndex = g.FindLanguageIndex(scriptIndex, tag.Value)) >= 0)
            {
                chosenLanguage = tag;
                return true;
            }
        }
        if ((languageIndex = g.FindLanguageIndex(scriptIndex, OtTag.DefaultLanguage)) >= 0)
        {
            chosenLanguage = DefaultLanguageTag;
            return false;
        }
        languageIndex = DefaultLanguageIndex;
        chosenLanguage = default;
        return false;
    }

    /// <summary><c>hb_ot_layout_script_select_language</c>.</summary>
    public static bool ScriptSelectLanguage(Face face, Tag tableTag, int scriptIndex, ReadOnlySpan<Tag> languageTags, out int languageIndex) =>
        ScriptSelectLanguage(face, tableTag, scriptIndex, languageTags, out languageIndex, out _);

    private static int LangSys(GsubGpos g, int scriptIndex, int languageIndex) =>
        ScriptOffset(g, scriptIndex) == 0 ? 0 : g.LangSysOffset(scriptIndex, languageIndex);

    /// <summary>
    /// <c>hb_ot_layout_language_get_required_feature</c>: the LangSys's required feature index and tag
    /// (<see cref="NoFeatureIndex"/> and 0 without one).
    /// </summary>
    public static bool TryGetRequiredFeature(Face face, Tag tableTag, int scriptIndex, int languageIndex, out int featureIndex, out Tag featureTag)
    {
        GsubGpos g = Table(face, tableTag);
        int l = LangSys(g, scriptIndex, languageIndex);
        featureIndex = l == 0 ? 0xFFFF : R.U16(g.Table, l + 2);
        featureTag = new Tag(featureIndex == 0xFFFF ? 0 : g.FeatureTag(featureIndex));
        return featureIndex != 0xFFFF;
    }

    /// <summary><c>hb_ot_layout_language_get_feature_indexes</c>.</summary>
    public static int GetFeatureIndexes(Face face, Tag tableTag, int scriptIndex, int languageIndex, int start, Span<int> indexes, out int count)
    {
        GsubGpos g = Table(face, tableTag);
        int l = LangSys(g, scriptIndex, languageIndex);
        int total = l == 0 ? 0 : R.U16(g.Table, l + 4);
        return Page(total, start, indexes, out count, i => (int)R.U16(g.Table, l + 6 + (i * 2)));
    }

    /// <summary>Every feature index of a LangSys.</summary>
    public static int[] GetFeatureIndexes(Face face, Tag tableTag, int scriptIndex, int languageIndex)
    {
        var r = new int[GetFeatureIndexes(face, tableTag, scriptIndex, languageIndex, 0, [], out _)];
        GetFeatureIndexes(face, tableTag, scriptIndex, languageIndex, 0, r, out _);
        return r;
    }

    /// <summary><c>hb_ot_layout_language_get_feature_tags</c>.</summary>
    public static int GetFeatureTags(Face face, Tag tableTag, int scriptIndex, int languageIndex, int start, Span<Tag> tags, out int count)
    {
        GsubGpos g = Table(face, tableTag);
        int l = LangSys(g, scriptIndex, languageIndex);
        int total = l == 0 ? 0 : R.U16(g.Table, l + 4);
        return Page(total, start, tags, out count, i => new Tag(g.FeatureTag(R.U16(g.Table, l + 6 + (i * 2)))));
    }

    /// <summary><c>hb_ot_layout_language_find_feature</c>.</summary>
    public static bool LanguageFindFeature(Face face, Tag tableTag, int scriptIndex, int languageIndex, Tag featureTag, out int featureIndex)
    {
        GsubGpos g = Table(face, tableTag);
        int l = LangSys(g, scriptIndex, languageIndex);
        int n = l == 0 ? 0 : R.U16(g.Table, l + 4);
        for (int i = 0; i < n; i++)
        {
            int f = R.U16(g.Table, l + 6 + (i * 2));
            if (g.FeatureTag(f) == featureTag.Value)
            {
                featureIndex = f;
                return true;
            }
        }
        featureIndex = NoFeatureIndex;
        return false;
    }

    /// <summary><c>hb_ot_layout_feature_get_lookups</c>.</summary>
    public static int GetFeatureLookups(Face face, Tag tableTag, int featureIndex, int start, Span<int> lookups, out int count) =>
        GetFeatureWithVariationsLookups(face, tableTag, featureIndex, NoVariationsIndex, start, lookups, out count);

    /// <summary>Every lookup index of a feature.</summary>
    public static int[] GetFeatureLookups(Face face, Tag tableTag, int featureIndex)
    {
        var r = new int[GetFeatureLookups(face, tableTag, featureIndex, 0, [], out _)];
        GetFeatureLookups(face, tableTag, featureIndex, 0, r, out _);
        return r;
    }

    /// <summary><c>hb_ot_layout_table_get_lookup_count</c>.</summary>
    public static int GetLookupCount(Face face, Tag tableTag) => Table(face, tableTag).LookupCount;

    /// <summary>
    /// <c>hb_ot_layout_table_find_feature_variations</c>: the first FeatureVariations record whose conditions
    /// hold at the normalized <paramref name="coords"/> (<see cref="NoVariationsIndex"/> when none).
    /// </summary>
    public static bool TableFindFeatureVariations(Face face, Tag tableTag, ReadOnlySpan<int> coords, out uint variationsIndex)
    {
        variationsIndex = Table(face, tableTag).FindVariationsIndex(coords, face.Ot.Gdef);
        return variationsIndex != NoVariationsIndex;
    }

    /// <summary><c>hb_ot_layout_feature_with_variations_get_lookups</c>.</summary>
    public static int GetFeatureWithVariationsLookups(Face face, Tag tableTag, int featureIndex, uint variationsIndex, int start, Span<int> lookups, out int count)
    {
        GsubGpos g = Table(face, tableTag);
        int f = g.FeatureVariationOffset(featureIndex, variationsIndex);
        int total = f == 0 ? 0 : R.U16(g.Table, f + 2);
        return Page(total, start, lookups, out count, i => (int)R.U16(g.Table, f + 4 + (i * 2)));
    }

    // ---- Collection.

    private static uint[] Tags(ReadOnlySpan<Tag> tags)
    {
        var r = new uint[tags.Length];
        for (int i = 0; i < tags.Length; i++)
        {
            r[i] = tags[i].Value;
        }
        return r;
    }

    /// <summary>
    /// <c>hb_ot_layout_collect_features</c>: adds the feature indices of the given scripts, languages and
    /// features to <paramref name="featureIndexes"/>; a null array means all of them.
    /// </summary>
    public static void CollectFeatures(Face face, Tag tableTag, Tag[]? scripts, Tag[]? languages, Tag[]? features, Set featureIndexes) =>
        LayoutClosure.CollectFeatures(Table(face, tableTag), Tags(scripts), scripts is null, Tags(languages), languages is null, Tags(features), features is null, featureIndexes);

    /// <summary>
    /// <c>hb_ot_layout_collect_features_map</c>: feature tag → feature index of one LangSys, the first
    /// index winning for repeated tags.
    /// </summary>
    public static void CollectFeaturesMap(Face face, Tag tableTag, int scriptIndex, int languageIndex, Map featureMap)
    {
        GsubGpos g = Table(face, tableTag);
        int l = LangSys(g, scriptIndex, languageIndex);
        int n = l == 0 ? 0 : R.U16(g.Table, l + 4);
        for (int i = n; i > 0; i--)
        {
            int f = R.U16(g.Table, l + 6 + ((i - 1) * 2));
            featureMap.Set(g.FeatureTag(f), (uint)f);
        }
    }

    /// <summary>
    /// <c>hb_ot_layout_collect_lookups</c>: adds the lookups of the selected features (and of their
    /// FeatureVariations substitutes) to <paramref name="lookupIndexes"/>; a null array means all.
    /// </summary>
    public static void CollectLookups(Face face, Tag tableTag, Tag[]? scripts, Tag[]? languages, Tag[]? features, Set lookupIndexes) =>
        LayoutClosure.CollectLookups(Table(face, tableTag), Tags(scripts), scripts is null, Tags(languages), languages is null, Tags(features), features is null, lookupIndexes);

    /// <summary>
    /// <c>hb_ot_layout_lookup_collect_glyphs</c>: the glyphs a lookup matches before (backtrack), at (input) and
    /// after (lookahead) its position, and those it outputs. Pass null for sets that are not needed.
    /// </summary>
    public static void LookupCollectGlyphs(Face face, Tag tableTag, int lookupIndex, Set? before, Set? input, Set? after, Set? output)
    {
        if (tableTag.Value is not (GsubTag or GposTag))
        {
            return;
        }
        LayoutClosure.LookupCollectGlyphs(Table(face, tableTag), lookupIndex, before, input, after, output);
    }

    // ---- GSUB.

    /// <summary><c>hb_ot_layout_has_substitution</c>.</summary>
    public static bool HasSubstitution(Face face) => face.Ot.Gsub.HasData;

    /// <summary><c>hb_ot_layout_has_positioning</c>.</summary>
    public static bool HasPositioning(Face face) => face.Ot.Gpos.HasData;

    /// <summary>
    /// <c>hb_ot_layout_lookup_would_substitute</c>: true when GSUB lookup <paramref name="lookupIndex"/> would
    /// substitute the glyph sequence (with <paramref name="zeroContext"/>, ignoring context it cannot see).
    /// </summary>
    public static bool LookupWouldSubstitute(Face face, int lookupIndex, ReadOnlySpan<uint> glyphs, bool zeroContext) =>
        WouldApply.LookupWouldSubstitute(face, lookupIndex, glyphs, zeroContext, null);

    /// <summary><c>hb_ot_layout_lookup_substitute_closure</c>: adds what one GSUB lookup can make of <paramref name="glyphs"/>.</summary>
    public static void LookupSubstituteClosure(Face face, int lookupIndex, Set glyphs) =>
        LayoutClosure.LookupSubstituteClosure(face, lookupIndex, glyphs);

    /// <summary>
    /// <c>hb_ot_layout_lookups_substitute_closure</c>: adds every glyph the GSUB lookups (all when
    /// <paramref name="lookups"/> is null) can produce from <paramref name="glyphs"/>, to a fixed point.
    /// </summary>
    public static void LookupsSubstituteClosure(Face face, Set? lookups, Set glyphs) =>
        LayoutClosure.LookupsSubstituteClosure(face, lookups, glyphs);
}
