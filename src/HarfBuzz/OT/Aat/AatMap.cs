// Port of hb-aat-map.hh / hb-aat-map.cc: AAT feature requests compiled into per-chain subtable flags
// for cluster ranges.
namespace HarfBuzz.OT.Aat;

/// <summary><c>hb_aat_map_t</c>.</summary>
internal sealed class AatMap
{
    public readonly List<List<AatRangeFlags>> ChainFlags = [];

    public void EnsureChains(int count)
    {
        while (ChainFlags.Count < count)
        {
            ChainFlags.Add([]);
        }
    }
}

/// <summary><c>hb_aat_map_builder_t</c>.</summary>
internal sealed class AatMapBuilder(Face face, SegmentProperties props)
{
    /// <summary><c>feature_info_t</c>.</summary>
    internal struct FeatureInfo
    {
        public uint Type;
        public uint Setting;
        public bool IsExclusive;
        public uint Seq;

        /// <summary><c>feature_info_t::cmp (pa, pb)</c>: sort order.</summary>
        public static int Compare(FeatureInfo a, FeatureInfo b)
        {
            if (a.Type != b.Type)
            {
                return a.Type < b.Type ? -1 : 1;
            }
            if (!a.IsExclusive && (a.Setting & ~1u) != (b.Setting & ~1u))
            {
                return a.Setting < b.Setting ? -1 : 1;
            }
            return a.Seq > b.Seq ? -1 : a.Seq < b.Seq ? 1 : 0;
        }
    }

    private struct FeatureRange
    {
        public FeatureInfo Info;
        public uint Start;
        public uint End;
    }

    private struct FeatureEvent
    {
        public uint Index;
        public bool Start;
        public FeatureInfo Feature;

        public static int Compare(FeatureEvent a, FeatureEvent b) =>
            a.Index < b.Index ? -1 : a.Index > b.Index ? 1 :
            a.Start != b.Start ? (a.Start ? 1 : -1) :
            FeatureInfo.Compare(a.Feature, b.Feature);
    }

    public readonly Face Face = face;
    public readonly SegmentProperties Props = props;
    private readonly List<FeatureRange> _features = [];
    private readonly List<FeatureInfo> _currentFeatures = [];
    public uint RangeFirst = Feature.GlobalStart;
    public uint RangeLast = Feature.GlobalEnd;
    public long Budget = 1L << 24;

    /// <summary>Whether (type, setting) is in <c>current_features</c> (the <c>bsearch</c> on type and setting).</summary>
    public bool HasCurrentFeature(uint type, uint setting)
    {
        int lo = 0, hi = _currentFeatures.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            FeatureInfo f = _currentFeatures[mid];
            // feature_info_t::cmp (const feature_info_t &f): compares the key (type, setting) with this element.
            int c = type != f.Type ? (type < f.Type ? -1 : 1) : setting != f.Setting ? (setting < f.Setting ? -1 : 1) : 0;
            if (c < 0)
            {
                hi = mid - 1;
            }
            else if (c > 0)
            {
                lo = mid + 1;
            }
            else
            {
                return true;
            }
        }
        return false;
    }

    /// <summary><c>hb_aat_map_builder_t::add_feature</c>.</summary>
    public void AddFeature(in Feature feature)
    {
        Feat feat = Face.Aat.Feat;
        if (!feat.HasData)
        {
            return;
        }
        if (feature.Tag.Value == OtTags.T("aalt"))
        {
            if (!feat.ExposesFeature(AatFeatureType.CharacterAlternatives))
            {
                return;
            }
            _features.Add(new FeatureRange
            {
                Start = feature.Start,
                End = feature.End,
                Info = new FeatureInfo
                {
                    Type = AatFeatureType.CharacterAlternatives,
                    Setting = (ushort)feature.Value,
                    Seq = (uint)_features.Count + 1,
                    IsExclusive = true,
                },
            });
            return;
        }
        if (!AatLayout.FindFeatureMapping(feature.Tag.Value, out AatFeatureMapping mapping))
        {
            return;
        }
        int featureName = feat.GetFeature(mapping.AatFeatureType);
        if (!feat.FeatureHasData(featureName))
        {
            if (mapping.AatFeatureType == AatFeatureType.LowerCase && mapping.SelectorToEnable == AatFeatureSelector.LowerCaseSmallCaps)
            {
                featureName = feat.GetFeature(AatFeatureType.LetterCase);
                if (!feat.FeatureHasData(featureName))
                {
                    return;
                }
            }
            else
            {
                return;
            }
        }
        _features.Add(new FeatureRange
        {
            Start = feature.Start,
            End = feature.End,
            Info = new FeatureInfo
            {
                Type = mapping.AatFeatureType,
                Setting = feature.Value != 0 ? mapping.SelectorToEnable : mapping.SelectorToDisable,
                Seq = (uint)_features.Count + 1,
                IsExclusive = feat.IsExclusive(featureName),
            },
        });
    }

    /// <summary><c>hb_aat_map_builder_t::compile</c>.</summary>
    public void Compile(AatMap m)
    {
        if (_features.Count == 0)
        {
            AatLayout.CompileMap(this, m);
            return;
        }
        var featureEvents = new List<FeatureEvent>(_features.Count * 2 + 1);
        foreach (FeatureRange feature in _features)
        {
            if (feature.Start == feature.End)
            {
                continue;
            }
            featureEvents.Add(new FeatureEvent { Index = feature.Start, Start = true, Feature = feature.Info });
            featureEvents.Add(new FeatureEvent { Index = feature.End, Start = false, Feature = feature.Info });
        }
        // hb_qsort is not stable, but equal events compare equal in every field that matters.
        featureEvents.Sort(FeatureEvent.Compare);
        featureEvents.Add(new FeatureEvent { Index = uint.MaxValue, Start = false, Feature = new FeatureInfo { Seq = (uint)_features.Count + 1 } });

        var activeFeatures = new List<FeatureInfo>();
        uint lastIndex = 0;
        foreach (FeatureEvent ev in featureEvents)
        {
            if (ev.Index != lastIndex)
            {
                _currentFeatures.Clear();
                _currentFeatures.AddRange(activeFeatures);
                RangeFirst = lastIndex;
                RangeLast = ev.Index - 1;
                if (_currentFeatures.Count > 0)
                {
                    _currentFeatures.Sort(FeatureInfo.Compare);
                    int j = 0;
                    for (int i = 1; i < _currentFeatures.Count; i++)
                    {
                        if (_currentFeatures[i].Type != _currentFeatures[j].Type ||
                            (!_currentFeatures[i].IsExclusive && ((_currentFeatures[i].Setting & ~1u) != (_currentFeatures[j].Setting & ~1u))))
                        {
                            _currentFeatures[++j] = _currentFeatures[i];
                        }
                    }
                    _currentFeatures.RemoveRange(j + 1, _currentFeatures.Count - (j + 1));
                }
                AatLayout.CompileMap(this, m);
                Budget -= activeFeatures.Count;
                if (Budget < 0)
                {
                    break;
                }
                lastIndex = ev.Index;
                int k = 0;
                for (int a = 0; a < activeFeatures.Count; a++)
                {
                    FeatureInfo feature = activeFeatures[a];
                    if (_features[(int)feature.Seq - 1].End != lastIndex)
                    {
                        activeFeatures[k++] = feature;
                    }
                }
                activeFeatures.RemoveRange(k, activeFeatures.Count - k);
            }
            if (ev.Start)
            {
                activeFeatures.Add(ev.Feature);
            }
        }
        foreach (List<AatRangeFlags> chainFlags in m.ChainFlags)
        {
            if (chainFlags.Count > 0)
            {
                chainFlags[^1] = chainFlags[^1] with { ClusterLast = Feature.GlobalEnd };
            }
        }
    }
}
