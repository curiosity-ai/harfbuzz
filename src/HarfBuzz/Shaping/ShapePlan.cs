// Port of the public half of hb-shape-plan.cc (hb_shape_plan_create*, _execute, _get_shaper) and of
// hb-ot-shape.h (hb_ot_shape_plan_collect_lookups, _get_feature_tags, hb_ot_shape_glyphs_closure).
using HarfBuzz.OT.Layout;
using OtShapePlan = HarfBuzz.OT.Shape.ShapePlan;

namespace HarfBuzz.Shaping;

/// <summary>
/// A shaping plan (<c>hb_shape_plan_t</c>): the shaper, features and lookups chosen for a face, segment
/// properties, user features and variation coordinates, reusable for every buffer with those properties.
/// </summary>
public sealed class ShapePlan
{
    private readonly Face? _face;
    private readonly OtShapePlan? _ot;
    private readonly ShaperKind _kind;

    private ShapePlan(Face? face, OtShapePlan? ot, ShaperKind kind, SegmentProperties props)
    {
        _face = face;
        _ot = ot;
        _kind = kind;
        Properties = props;
    }

    /// <summary><c>hb_shape_plan_get_empty</c>: a plan that shapes nothing.</summary>
    public static ShapePlan Empty { get; } = new(null, null, ShaperKind.OpenType, default);

    /// <summary>The segment properties the plan is for.</summary>
    public SegmentProperties Properties { get; }

    /// <summary><c>hb_shape_plan_get_shaper</c>: "ot", "fallback", or "" for <see cref="Empty"/>.</summary>
    public string Shaper => _face is null ? "" : _kind == ShaperKind.OpenType ? "ot" : "fallback";

    /// <summary><c>hb_shape_plan_create</c> / <c>hb_shape_plan_create2</c>: a plan for the first shaper of
    /// <paramref name="shapers"/> that exists (all of them when empty); <see cref="Empty"/> when the direction is
    /// invalid or no listed shaper exists.</summary>
    public static ShapePlan Create(Face face, SegmentProperties props, ReadOnlySpan<Feature> features = default,
        ReadOnlySpan<int> coords = default, ReadOnlySpan<string> shapers = default)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (!props.Direction.IsValid())
        {
            return Empty;
        }
        ShaperKind kind = ShaperKind.OpenType;
        if (!shapers.IsEmpty)
        {
            int i = shapers.IndexOfAny("ot", "fallback");
            if (i < 0)
            {
                return Empty;
            }
            kind = shapers[i] == "ot" ? ShaperKind.OpenType : ShaperKind.Fallback;
        }
        Gdef gdef = face.Ot.Gdef;
        uint var0 = face.Ot.Gsub.FindVariationsIndex(coords, gdef);
        uint var1 = face.Ot.Gpos.FindVariationsIndex(coords, gdef);
        // OT plan queries are available with every shaper.
        OtShapePlan ot = OtShapePlan.Create(face, props, features, [var0, var1], coords);
        return new ShapePlan(face, ot, kind, props);
    }

    /// <summary><c>hb_ot_shape_langsys_t::aat_language</c>: the morx language selector a plan applies, 0 without morx.</summary>
    private static uint AatLanguageIndex(Face face, in SegmentProperties props) =>
        OT.Aat.AatLayout.HasSubstitution(face) && (props.Direction.IsHorizontal() || !face.Ot.Gsub.HasData)
            ? OT.Aat.AatLayout.SelectLanguage(face, props.Language) : 0;

    private readonly record struct CacheKey(ShaperKind Kind, Direction Direction, Script Script, Language Language,
        OT.Shape.ShapeLangSys LangSys, uint AatLanguage, uint Var0, uint Var1, ulong Conditions0, ulong Conditions1, string Features);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Face, Dictionary<CacheKey, ShapePlan>> s_cache = [];

    /// <summary>
    /// <c>hb_shape_plan_create_cached</c> / <c>_cached2</c>: like <see cref="Create"/>, but returns the face's
    /// existing plan when one is equivalent (<c>hb_shape_plan_key_t::equal</c>): for the OpenType shaper, languages
    /// that select the same script and language systems share a plan; user features match on tag, value and
    /// whether they are global.
    /// </summary>
    public static ShapePlan CreateCached(Face face, SegmentProperties props, ReadOnlySpan<Feature> features = default,
        ReadOnlySpan<int> coords = default, ReadOnlySpan<string> shapers = default)
    {
        ArgumentNullException.ThrowIfNull(face);
        if (!props.Direction.IsValid())
        {
            return Empty;
        }
        ShaperKind kind = ShaperKind.OpenType;
        if (!shapers.IsEmpty)
        {
            int i = shapers.IndexOfAny("ot", "fallback");
            if (i < 0)
            {
                return Empty;
            }
            kind = shapers[i] == "ot" ? ShaperKind.OpenType : ShaperKind.Fallback;
        }
        Gdef gdef = face.Ot.Gdef;
        var sb = new System.Text.StringBuilder();
        foreach (Feature f in features)
        {
            sb.Append(f.Tag.Value).Append(':').Append(f.Value).Append(':').Append(f.IsGlobal).Append(';');
        }
        bool ot = kind == ShaperKind.OpenType;
        var key = new CacheKey(kind, props.Direction, props.Script, ot ? Language.Invalid : props.Language,
            ot ? OT.Shape.ShapeLangSys.Create(face, props) : default, ot ? AatLanguageIndex(face, props) : 0,
            face.Ot.Gsub.FindVariationsIndex(coords, gdef), face.Ot.Gpos.FindVariationsIndex(coords, gdef),
            face.Ot.Gsub.LookupConditionState(coords, gdef), face.Ot.Gpos.LookupConditionState(coords, gdef), sb.ToString());
        Dictionary<CacheKey, ShapePlan> cache = s_cache.GetValue(face, static _ => []);
        lock (cache)
        {
            if (!cache.TryGetValue(key, out ShapePlan? plan))
            {
                plan = Create(face, props, features, coords, shapers);
                cache[key] = plan;
            }
            return plan;
        }
    }

    /// <summary>
    /// <c>hb_shape_plan_execute</c>: shapes <paramref name="buffer"/> (whose segment properties must be the plan's)
    /// with <paramref name="font"/> (on the plan's face). False for <see cref="Empty"/>.
    /// </summary>
    public bool Execute(Font font, Buffer buffer, ReadOnlySpan<Feature> features = default)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(buffer);
        if (buffer.Length == 0)
        {
            return true;
        }
        if (_face is null || _ot is null)
        {
            return false;
        }
        bool ret;
        buffer.Enter();
        try
        {
            if (_kind == ShaperKind.OpenType)
            {
                OT.Shape.OtShape.Shape(_ot, font, buffer, features);
                ret = true;
            }
            else
            {
                ret = HarfBuzz.Shaper.ShapeFallback(font, buffer);
            }
        }
        finally
        {
            buffer.Leave();
        }
        if (ret && buffer.ContentType == ContentType.Unicode)
        {
            buffer.ContentType = ContentType.Glyphs;
        }
        return ret;
    }

    /// <summary><c>hb_ot_shape_plan_collect_lookups</c>: the GSUB or GPOS lookups the plan applies.</summary>
    public void CollectLookups(Tag tableTag, Set lookupIndexes)
    {
        ArgumentNullException.ThrowIfNull(lookupIndexes);
        int table = tableTag == OtLayoutInfo.GsubTableTag ? 0 : tableTag == OtLayoutInfo.GposTableTag ? 1 : -1;
        if (table < 0 || _ot is null)
        {
            return;
        }
        foreach (OT.Shape.Map.LookupMap lookup in _ot.Map.Lookups[table])
        {
            lookupIndexes.Add((uint)lookup.Index);
        }
    }

    /// <summary><c>hb_ot_shape_plan_get_feature_tags</c>: the plan's features (sorted by tag) from
    /// <paramref name="start"/>; returns their total number.</summary>
    public int GetFeatureTags(int start, Span<Tag> tags, out int count)
    {
        count = 0;
        if (_ot is null)
        {
            return 0;
        }
        OT.Shape.Map.FeatureMap[] features = _ot.Map.Features;
        count = (uint)start < (uint)features.Length ? Math.Min(tags.Length, features.Length - start) : 0;
        for (int i = 0; i < count; i++)
        {
            tags[i] = new Tag(features[start + i].Tag);
        }
        return features.Length;
    }

    /// <summary><c>HB_OT_SHAPE_BUFFER_FORMAT_SERIAL</c> / <c>hb_ot_shape_get_buffer_format_serial</c>.</summary>
    public const uint BufferFormatSerial = 1;

    /// <summary>
    /// <c>hb_ot_shape_glyphs_closure</c>: the glyphs shaping <paramref name="buffer"/>'s text with these features
    /// can produce (its nominal glyphs, their mirrors for right-to-left scripts, and the GSUB closure of those
    /// under the plan's lookups).
    /// </summary>
    public static void GlyphsClosure(Font font, Buffer buffer, ReadOnlySpan<Feature> features, Set glyphs)
    {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(glyphs);
        ShapePlan plan = CreateCached(font.Face, buffer.SegmentProperties, features, shapers: ["ot"]);
        bool mirror = buffer.Script.HorizontalDirection == Direction.RightToLeft;
        foreach (GlyphInfo info in buffer.GlyphInfos)
        {
            uint u = info.Codepoint;
            if (font.TryGetNominalGlyph(u, out uint g))
            {
                glyphs.Add(g);
            }
            if (mirror)
            {
                uint m = UnicodeFuncs.Mirroring(u);
                if (m != u && font.TryGetNominalGlyph(m, out g))
                {
                    glyphs.Add(g);
                }
            }
        }
        var lookups = new Set();
        plan.CollectLookups(OtLayoutInfo.GsubTableTag, lookups);
        OtLayoutInfo.LookupsSubstituteClosure(font.Face, lookups, glyphs);
    }
}
