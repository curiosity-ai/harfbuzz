// Port of hb-ot-shape.cc: hb_ot_shape_planner_t, hb_ot_shape_plan_t and feature collection.
using HarfBuzz.OT.Aat;
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

/// <summary><c>hb_ot_shape_planner_t</c>.</summary>
internal sealed class ShapePlanner
{
    public readonly Face Face;
    public readonly SegmentProperties Props;
    public readonly MapBuilder Map;
    public readonly AatMapBuilder AatMap;
    public readonly bool ApplyMorx;
    public readonly bool ScriptZeroMarks;
    public readonly bool ScriptFallbackPosition;
    public readonly OtShaper Shaper;

    public ShapePlanner(Face face, in SegmentProperties props, ShapeLangSys langsys)
    {
        Face = face;
        Props = props;
        Map = new MapBuilder(face, langsys);
        AatMap = new AatMapBuilder(face, props);
        // https://github.com/harfbuzz/harfbuzz/issues/2124 (hb_ot_shape_langsys_t::init)
        ApplyMorx = AatLayout.HasSubstitution(face) && (props.Direction.IsHorizontal() || !face.Ot.Gsub.HasData);
        Shaper = OtShaper.Categorize(props.Script, props.Direction, langsys.ChosenScript(0));
        ScriptZeroMarks = Shaper.ZeroWidthMarks != ZeroWidthMarks.None;
        ScriptFallbackPosition = Shaper.FallbackPosition;
        if (ApplyMorx && Shaper != Shapers.Default)
        {
            Shaper = Shapers.Dumber;
        }
    }

    public void Compile(ShapePlan plan, ReadOnlySpan<Feature> userFeatures, ReadOnlySpan<uint> variationsIndex, ReadOnlySpan<int> coords = default)
    {
        plan.Props = Props;
        plan.Shaper = Shaper;
        Map.Compile(plan.Map, variationsIndex, coords);

        plan.UserGlobalMask = 0;
        foreach (Feature feature in userFeatures)
        {
            if (feature.Start == Feature.GlobalStart && feature.End == Feature.GlobalEnd)
            {
                plan.UserGlobalMask |= plan.Map.GetMask(feature.Tag.Value);
            }
        }

        if (ApplyMorx)
        {
            AatMap.Compile(plan.AatMap);
        }

        plan.FracMask = plan.Map.Get1Mask(OtTags.T("frac"));
        plan.NumrMask = plan.Map.Get1Mask(OtTags.T("numr"));
        plan.DnomMask = plan.Map.Get1Mask(OtTags.T("dnom"));
        bool hasFrac = plan.FracMask != 0 || (plan.NumrMask != 0 && plan.DnomMask != 0);
        plan.FracMask &= ~plan.UserGlobalMask;
        plan.NumrMask &= ~plan.UserGlobalMask;
        plan.DnomMask &= ~plan.UserGlobalMask;
        plan.HasFrac = hasFrac && (plan.FracMask != 0 || plan.NumrMask != 0 || plan.DnomMask != 0);

        plan.RtlmMask = plan.Map.Get1Mask(OtTags.T("rtlm"));
        uint vertTag = OtTags.T("vert");
        plan.HasVert = Props.Direction.IsVertical() &&
            (plan.Map.Get1Mask(vertTag) != 0 || Face.Ot.Gsub.TableFindFeature(vertTag, out _) || Face.Ot.Gpos.TableFindFeature(vertTag, out _));

        uint kernTag = Props.Direction.IsHorizontal() ? OtTags.T("kern") : OtTags.T("vkrn");
        plan.KernMask = plan.Map.GetMask(kernTag);
        plan.RequestedKerning = plan.KernMask != 0;

        bool hasGposKern = plan.Map.GetFeatureIndex(1, kernTag) != GsubGpos.NoFeatureIndex;
        if (!hasGposKern)
        {
            hasGposKern = Face.Ot.Gpos.GetRequiredFeature(Map.LangSys.ScriptIndex(1), Map.LangSys.LanguageIndex(1), out _, out uint requiredTag) &&
                requiredTag == kernTag;
        }
        bool disableGpos = plan.Shaper.GposTag != 0 && plan.Shaper.GposTag != plan.Map.ChosenScript[1];

        if (!Face.Ot.Gdef.HasGlyphClasses)
        {
            plan.FallbackGlyphClasses = true;
        }
        plan.ApplyMorx = ApplyMorx;

        bool hasKerx = AatLayout.HasPositioning(Face);
        bool hasGsub = !ApplyMorx && Face.Ot.Gsub.HasData;
        bool hasGpos = !disableGpos && Face.Ot.Gpos.HasData;
        plan.ApplyGpos = hasGpos;
        // Prefer GPOS over kerx if GSUB is present; https://github.com/harfbuzz/harfbuzz/issues/3008
        if (hasKerx && !(hasGsub && hasGpos))
        {
            plan.ApplyKerx = true;
            plan.ApplyGpos = false;
        }
        bool needsKerning = !hasGposKern || !plan.ApplyGpos;
        if (needsKerning && hasKerx)
        {
            plan.ApplyKerx = true;
        }
        if (needsKerning && !plan.ApplyKerx && Kern.HasData(Face))
        {
            plan.ApplyKern = ScriptFallbackPosition;
        }
        plan.ApplyFallbackKern = ScriptFallbackPosition && !(plan.ApplyGpos || plan.ApplyKerx || plan.ApplyKern);
        plan.ZeroMarks = ScriptZeroMarks && (!plan.ApplyKerx || plan.ApplyGpos) && (!plan.ApplyKern || !Kern.HasStateMachine(Face));
        plan.HasGposMark = plan.ApplyGpos && Map.HasFeature(OtTags.T("mark"));
        plan.AdjustMarkPositioningWhenZeroing = !plan.ApplyGpos && !plan.ApplyKerx && (!plan.ApplyKern || !Kern.HasCrossStream(Face));
        plan.FallbackMarkPositioning = plan.AdjustMarkPositioningWhenZeroing && ScriptFallbackPosition;
        if (plan.ApplyMorx)
        {
            plan.AdjustMarkPositioningWhenZeroing = false;
        }
        // According to Ned, trak is applied by default for "modern fonts", as detected by presence of STAT table.
        plan.ApplyTrak = AatLayout.HasTracking(Face) && Face.Aat.HasStat;
    }
}

/// <summary><c>hb_ot_shape_plan_t</c>.</summary>
internal sealed class ShapePlan
{
    public SegmentProperties Props;
    public OtShaper Shaper = Shapers.Default;
    public readonly Map Map = new();
    public object? Data;
    public uint UserGlobalMask;
    public uint FracMask, NumrMask, DnomMask;
    public uint RtlmMask;
    public uint KernMask;
    public bool RequestedKerning;
    public bool HasFrac;
    public bool HasVert;
    public bool HasGposMark;
    public bool ZeroMarks;
    public bool FallbackGlyphClasses;
    public bool FallbackMarkPositioning;
    public bool AdjustMarkPositioningWhenZeroing;
    public bool ApplyGpos;
    public bool ApplyKern;
    public bool ApplyFallbackKern;
    public bool ApplyKerx;
    public bool ApplyMorx;
    public bool ApplyTrak;
    public readonly AatMap AatMap = new();
    private AatUserMap? _aatUserMap;

    private sealed record AatUserMap(Feature[] Features, AatMap Map);

    /// <summary>
    /// The map <c>hb_aat_layout_substitute</c> compiles for user features; cached for the last feature list,
    /// since plans are shared by feature lists that differ only in ranges.
    /// </summary>
    public AatMap GetAatUserMap(Face face, ReadOnlySpan<Feature> features)
    {
        AatUserMap? cached = Volatile.Read(ref _aatUserMap);
        if (cached is not null && features.SequenceEqual(cached.Features))
        {
            return cached.Map;
        }
        var builder = new AatMapBuilder(face, Props);
        foreach (Feature f in features)
        {
            builder.AddFeature(f);
        }
        var map = new AatMap();
        builder.Compile(map);
        Volatile.Write(ref _aatUserMap, new AatUserMap(features.ToArray(), map));
        return map;
    }

    private static readonly (string Tag, FeatureFlags Flags)[] CommonFeatures =
    [
        ("abvm", FeatureFlags.Global),
        ("blwm", FeatureFlags.Global),
        ("ccmp", FeatureFlags.Global),
        ("locl", FeatureFlags.Global),
        ("mark", FeatureFlags.GlobalManualJoiners),
        ("mkmk", FeatureFlags.GlobalManualJoiners),
        ("rlig", FeatureFlags.Global),
    ];

    private static readonly (string Tag, FeatureFlags Flags)[] HorizontalFeatures =
    [
        ("calt", FeatureFlags.Global),
        ("clig", FeatureFlags.Global),
        ("curs", FeatureFlags.Global),
        ("dist", FeatureFlags.Global),
        ("kern", FeatureFlags.GlobalHasFallback),
        ("liga", FeatureFlags.Global),
        ("rclt", FeatureFlags.Global),
    ];

    /// <summary><c>hb_ot_shape_plan_t::init0</c>.</summary>
    public static ShapePlan Create(Face face, in SegmentProperties props, ReadOnlySpan<Feature> userFeatures, ReadOnlySpan<uint> variationsIndex,
        ReadOnlySpan<int> coords = default)
    {
        var plan = new ShapePlan();
        var planner = new ShapePlanner(face, props, ShapeLangSys.Create(face, props));
        CollectFeatures(planner, userFeatures);
        planner.Compile(plan, userFeatures, variationsIndex, coords);
        plan.Data = plan.Shaper.DataCreate(plan);
        return plan;
    }

    private static uint FeatureValue(in Feature f) => f.Value <= Map.MaxValue ? f.Value : 0;

    private static void CollectFeatures(ShapePlanner planner, ReadOnlySpan<Feature> userFeatures)
    {
        MapBuilder map = planner.Map;
        map.IsSimple = true;
        map.EnableFeature("rvrn");
        map.AddGsubPause(null);
        switch (planner.Props.Direction)
        {
            case Direction.LeftToRight:
                map.EnableFeature("ltra");
                map.EnableFeature("ltrm");
                break;
            case Direction.RightToLeft:
                map.EnableFeature("rtla");
                map.AddFeature("rtlm");
                break;
            default:
                break;
        }
        map.AddFeature("frac");
        map.AddFeature("numr");
        map.AddFeature("dnom");
        map.EnableFeature("rand", FeatureFlags.Random, Map.MaxValue);
        map.EnableFeature("Harf");
        map.EnableFeature("HARF");
        if (planner.Shaper.HasCollectFeatures)
        {
            map.IsSimple = false;
            planner.Shaper.CollectFeatures(planner);
        }
        map.EnableFeature("Buzz");
        map.EnableFeature("BUZZ");
        foreach ((string tag, FeatureFlags flags) in CommonFeatures)
        {
            map.AddFeature(tag, flags);
        }
        if (planner.Props.Direction.IsHorizontal())
        {
            foreach ((string tag, FeatureFlags flags) in HorizontalFeatures)
            {
                map.AddFeature(tag, flags);
            }
        }
        else
        {
            map.AddFeature("vkrn", FeatureFlags.GlobalHasFallback, 0);
            map.EnableFeature("vert", FeatureFlags.GlobalSearch);
        }
        if (userFeatures.Length > 0)
        {
            map.IsSimple = false;
        }
        foreach (Feature feature in userFeatures)
        {
            map.AddFeature(feature.Tag.Value,
                feature.Start == Feature.GlobalStart && feature.End == Feature.GlobalEnd ? FeatureFlags.Global : FeatureFlags.None,
                FeatureValue(feature));
        }
        planner.Shaper.OverrideFeatures(planner);
    }

    public void Substitute(Font font, Buffer buffer) => OtLayout.Apply(Map, 0, this, font, buffer);

    public void Position(Font font, Buffer buffer)
    {
        if (ApplyGpos)
        {
            OtLayout.Apply(Map, 1, this, font, buffer);
        }
        if (ApplyKerx)
        {
            AatLayout.Position(this, font, buffer);
        }
        if (ApplyKern)
        {
            Kern.Apply(this, font, buffer);
        }
        else if (ApplyFallbackKern)
        {
            // OpenType font functions have no kerning callbacks: _hb_ot_shape_fallback_kern is a no-op.
        }
        if (ApplyTrak)
        {
            AatLayout.Track(this, font, buffer);
        }
    }
}
