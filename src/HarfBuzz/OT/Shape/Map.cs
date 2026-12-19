// Port of hb-ot-map.hh / hb-ot-map.cc: feature-to-mask allocation and per-stage lookup lists.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

[Flags]
internal enum FeatureFlags : uint
{
    None = 0x0000u,
    Global = 0x0001u,
    HasFallback = 0x0002u,
    ManualZwnj = 0x0004u,
    ManualZwj = 0x0008u,
    ManualJoiners = ManualZwnj | ManualZwj,
    GlobalManualJoiners = Global | ManualJoiners,
    GlobalHasFallback = Global | HasFallback,
    GlobalSearch = 0x0010u,
    Random = 0x0020u,
    PerSyllable = 0x0040u,
}

/// <summary>A pause callback; returns true if new glyph indices might have been added.</summary>
internal delegate bool PauseFunc(ShapePlan plan, Font font, Buffer buffer);

/// <summary><c>hb_ot_shape_langsys_t</c>.</summary>
internal readonly record struct ShapeLangSys(uint ChosenScript0, uint ChosenScript1, bool FoundScript0, bool FoundScript1,
    int ScriptIndex0, int ScriptIndex1, int LanguageIndex0, int LanguageIndex1)
{
    public uint ChosenScript(int t) => t == 0 ? ChosenScript0 : ChosenScript1;

    public bool FoundScript(int t) => t == 0 ? FoundScript0 : FoundScript1;

    public int ScriptIndex(int t) => t == 0 ? ScriptIndex0 : ScriptIndex1;

    public int LanguageIndex(int t) => t == 0 ? LanguageIndex0 : LanguageIndex1;

    public static ShapeLangSys Create(Face face, in SegmentProperties props)
    {
        Span<uint> scriptTags = stackalloc uint[OtTag.MaxTagsPerScript];
        Span<uint> languageTags = stackalloc uint[OtTag.MaxTagsPerLanguage];
        int scriptCount = OtTag.MaxTagsPerScript, languageCount = OtTag.MaxTagsPerLanguage;
        OtTag.TagsFromScriptAndLanguage(props.Script, props.Language, ref scriptCount, scriptTags, ref languageCount, languageTags);
        Span<uint> chosen = stackalloc uint[2];
        Span<bool> found = stackalloc bool[2];
        Span<int> scriptIndex = stackalloc int[2];
        Span<int> languageIndex = stackalloc int[2];
        for (int t = 0; t < 2; t++)
        {
            GsubGpos g = t == 0 ? face.Ot.Gsub : face.Ot.Gpos;
            found[t] = OtLayout.TableSelectScript(g, scriptTags[..scriptCount], out scriptIndex[t], out chosen[t]);
            OtLayout.ScriptSelectLanguage(g, scriptIndex[t], languageTags[..languageCount], out languageIndex[t]);
        }
        return new ShapeLangSys(chosen[0], chosen[1], found[0], found[1], scriptIndex[0], scriptIndex[1], languageIndex[0], languageIndex[1]);
    }
}

/// <summary><c>hb_ot_map_t</c>.</summary>
internal sealed class Map
{
    public const int MaxBits = 8;
    public const uint MaxValue = (1u << MaxBits) - 1;

    internal struct FeatureMap
    {
        public uint Tag;
        public int Index0, Index1;
        public int Stage0, Stage1;
        public int Shift;
        public uint Mask;
        public uint OneMask;
        public bool IsGlobal, AutoZwnj, AutoZwj, Random, PerSyllable;
    }

    internal struct LookupMap
    {
        public int Index;
        public bool AutoZwnj, AutoZwj, PerSyllable;
        public byte RandomShift;
        public uint Mask;
        public uint FeatureTag;
    }

    internal struct StageMap
    {
        public int LastLookup;
        public PauseFunc? PauseFunc;
    }

    public readonly uint[] ChosenScript = new uint[2];
    public readonly bool[] FoundScript = new bool[2];
    public uint GlobalMask;
    public uint FeatureMaskStarts;
    internal FeatureMap[] Features = [];
    internal readonly List<LookupMap>[] Lookups = [[], []];
    internal readonly List<StageMap>[] Stages = [[], []];

    private int FindFeature(uint tag)
    {
        int lo = 0, hi = Features.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint t = Features[mid].Tag;
            if (tag < t)
            {
                hi = mid - 1;
            }
            else if (tag > t)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    public uint GetMask(uint tag) => GetMask(tag, out _, out _);

    public uint GetMask(uint tag, out int shift, out bool isGlobal)
    {
        int i = FindFeature(tag);
        shift = i >= 0 ? Features[i].Shift : 0;
        isGlobal = i >= 0 && Features[i].IsGlobal;
        return i >= 0 ? Features[i].Mask : 0;
    }

    public uint Get1Mask(uint tag)
    {
        int i = FindFeature(tag);
        return i >= 0 ? Features[i].OneMask : 0;
    }

    public int GetFeatureIndex(int tableIndex, uint tag)
    {
        int i = FindFeature(tag);
        return i < 0 ? GsubGpos.NoFeatureIndex : tableIndex == 0 ? Features[i].Index0 : Features[i].Index1;
    }

    public int GetFeatureStage(int tableIndex, uint tag)
    {
        int i = FindFeature(tag);
        return i < 0 ? int.MaxValue : tableIndex == 0 ? Features[i].Stage0 : Features[i].Stage1;
    }
}

/// <summary><c>hb_ot_map_builder_t</c>.</summary>
internal sealed class MapBuilder(Face face, ShapeLangSys langsys)
{
    private struct FeatureInfo
    {
        public uint Tag;
        public int Seq;
        public uint MaxValue;
        public FeatureFlags Flags;
        public uint DefaultValue;
        public int Stage0, Stage1;
    }

    private struct StageInfo
    {
        public int Index;
        public PauseFunc? PauseFunc;
    }

    public readonly Face Face = face;
    public readonly ShapeLangSys LangSys = langsys;
    public bool IsSimple;
    private readonly int[] _currentStage = new int[2];
    private readonly List<FeatureInfo> _featureInfos = [];
    private readonly List<StageInfo>[] _stages = [[], []];

    private GsubGpos Table(int t) => t == 0 ? Face.Ot.Gsub : Face.Ot.Gpos;

    public void AddFeature(uint tag, FeatureFlags flags = FeatureFlags.None, uint value = 1)
    {
        if (tag == 0)
        {
            return;
        }
        _featureInfos.Add(new FeatureInfo
        {
            Tag = tag,
            Seq = _featureInfos.Count + 1,
            MaxValue = value,
            Flags = flags,
            DefaultValue = (flags & FeatureFlags.Global) != 0 ? value : 0,
            Stage0 = _currentStage[0],
            Stage1 = _currentStage[1],
        });
    }

    public void AddFeature(string tag, FeatureFlags flags = FeatureFlags.None, uint value = 1) => AddFeature(OtTags.T(tag), flags, value);

    public void EnableFeature(uint tag, FeatureFlags flags = FeatureFlags.None, uint value = 1) => AddFeature(tag, FeatureFlags.Global | flags, value);

    public void EnableFeature(string tag, FeatureFlags flags = FeatureFlags.None, uint value = 1) => EnableFeature(OtTags.T(tag), flags, value);

    public void DisableFeature(string tag) => AddFeature(OtTags.T(tag), FeatureFlags.Global, 0);

    public void AddGsubPause(PauseFunc? pause) => AddPause(0, pause);

    public void AddGposPause(PauseFunc? pause) => AddPause(1, pause);

    public bool HasFeature(uint tag)
    {
        for (int t = 0; t < 2; t++)
        {
            if (Table(t).LanguageFindFeature(LangSys.ScriptIndex(t), LangSys.LanguageIndex(t), tag, out _))
            {
                return true;
            }
        }
        return false;
    }

    private void AddPause(int tableIndex, PauseFunc? pause)
    {
        _stages[tableIndex].Add(new StageInfo { Index = _currentStage[tableIndex], PauseFunc = pause });
        _currentStage[tableIndex]++;
    }

    private void AddLookups(Map m, int tableIndex, int featureIndex, uint variationsIndex, uint mask,
        bool autoZwnj = true, bool autoZwj = true, bool random = false, bool perSyllable = false, uint featureTag = 0x20202020u)
    {
        GsubGpos g = Table(tableIndex);
        int tableLookupCount = g.LookupCount;
        byte randomShift = random ? (byte)System.Numerics.BitOperations.TrailingZeroCount(mask) : (byte)0xFF;
        var indices = new List<int>();
        if (!g.GetLookupVariations(featureIndex, variationsIndex, _coords, Face.Ot.Gdef, indices))
        {
            g.FeatureLookups(featureIndex, variationsIndex, indices);
        }
        foreach (int lookupIndex in indices)
        {
            if (lookupIndex >= tableLookupCount)
            {
                continue;
            }
            m.Lookups[tableIndex].Add(new Map.LookupMap
            {
                Mask = mask,
                Index = lookupIndex,
                AutoZwnj = autoZwnj,
                AutoZwj = autoZwj,
                RandomShift = randomShift,
                PerSyllable = perSyllable,
                FeatureTag = featureTag,
            });
        }
    }

    private int[] _coords = [];

    /// <summary>
    /// <c>hb_ot_map_builder_t::compile</c>; <paramref name="coords"/> (normalized) select the lookups
    /// of FeatureVariations 1.1 lookup variation records.
    /// </summary>
    public void Compile(Map m, ReadOnlySpan<uint> variationsIndex, ReadOnlySpan<int> coords = default)
    {
        _coords = coords.ToArray();
        const int globalBitShift = 31;
        const uint globalBitMask = 1u << globalBitShift;
        m.GlobalMask = globalBitMask;
        m.FeatureMaskStarts = globalBitMask;

        Span<int> requiredFeatureIndex = stackalloc int[2];
        Span<uint> requiredFeatureTag = stackalloc uint[2];
        Span<int> requiredFeatureStage = stackalloc int[2];
        requiredFeatureStage.Clear(); // SkipLocalsInit: stays 0 when the required feature is not requested.
        for (int t = 0; t < 2; t++)
        {
            m.ChosenScript[t] = LangSys.ChosenScript(t);
            m.FoundScript[t] = LangSys.FoundScript(t);
            Table(t).GetRequiredFeature(LangSys.ScriptIndex(t), LangSys.LanguageIndex(t), out requiredFeatureIndex[t], out requiredFeatureTag[t]);
        }

        // Sort features and merge duplicates.
        List<FeatureInfo> f = _featureInfos;
        if (f.Count > 0)
        {
            if (!IsSimple)
            {
                f.Sort(static (a, b) => a.Tag != b.Tag ? a.Tag.CompareTo(b.Tag) : a.Seq.CompareTo(b.Seq));
            }
            int j = 0;
            for (int i = 1; i < f.Count; i++)
            {
                if (f[i].Tag != f[j].Tag)
                {
                    f[++j] = f[i];
                }
                else
                {
                    FeatureInfo fj = f[j];
                    FeatureInfo fi = f[i];
                    if ((fi.Flags & FeatureFlags.Global) != 0)
                    {
                        fj.Flags |= FeatureFlags.Global;
                        fj.MaxValue = fi.MaxValue;
                        fj.DefaultValue = fi.DefaultValue;
                    }
                    else
                    {
                        if ((fj.Flags & FeatureFlags.Global) != 0)
                        {
                            fj.Flags ^= FeatureFlags.Global;
                        }
                        fj.MaxValue = Math.Max(fj.MaxValue, fi.MaxValue);
                    }
                    fj.Flags |= fi.Flags & FeatureFlags.HasFallback;
                    fj.Stage0 = Math.Min(fj.Stage0, fi.Stage0);
                    fj.Stage1 = Math.Min(fj.Stage1, fi.Stage1);
                    f[j] = fj;
                }
            }
            f.RemoveRange(j + 1, f.Count - (j + 1));
        }

        var featureIndices = new Dictionary<uint, int>[2];
        for (int t = 0; t < 2; t++)
        {
            featureIndices[t] = OtLayout.CollectFeaturesMap(Table(t), LangSys.ScriptIndex(t), LangSys.LanguageIndex(t));
        }

        // Allocate bits now.
        int nextBit = System.Numerics.BitOperations.PopCount((uint)GlyphFlags.Defined) + 1;
        var features = new List<Map.FeatureMap>(f.Count);
        Span<int> featureIndex = stackalloc int[2];
        foreach (FeatureInfo info in f)
        {
            for (int t = 0; t < 2; t++)
            {
                if (requiredFeatureTag[t] == info.Tag)
                {
                    requiredFeatureStage[t] = t == 0 ? info.Stage0 : info.Stage1;
                }
            }
            int bitsNeeded = (info.Flags & FeatureFlags.Global) != 0 && info.MaxValue == 1
                ? 0
                : Math.Min(Map.MaxBits, 32 - System.Numerics.BitOperations.LeadingZeroCount(info.MaxValue));
            if (info.MaxValue == 0 || nextBit + bitsNeeded > globalBitShift)
            {
                continue;
            }
            bool found = false;
            for (int t = 0; t < 2; t++)
            {
                if (featureIndices[t].TryGetValue(info.Tag, out int idx))
                {
                    featureIndex[t] = idx;
                    found = true;
                }
                else
                {
                    featureIndex[t] = GsubGpos.NoFeatureIndex;
                }
            }
            if (!found && (info.Flags & FeatureFlags.GlobalSearch) != 0)
            {
                for (int t = 0; t < 2; t++)
                {
                    found |= Table(t).TableFindFeature(info.Tag, out featureIndex[t]);
                }
            }
            if (!found && (info.Flags & FeatureFlags.HasFallback) == 0)
            {
                continue;
            }
            var map = new Map.FeatureMap
            {
                Tag = info.Tag,
                Index0 = featureIndex[0],
                Index1 = featureIndex[1],
                Stage0 = info.Stage0,
                Stage1 = info.Stage1,
                AutoZwnj = (info.Flags & FeatureFlags.ManualZwnj) == 0,
                AutoZwj = (info.Flags & FeatureFlags.ManualZwj) == 0,
                Random = (info.Flags & FeatureFlags.Random) != 0,
                PerSyllable = (info.Flags & FeatureFlags.PerSyllable) != 0,
            };
            if ((info.Flags & FeatureFlags.Global) != 0 && info.MaxValue == 1)
            {
                map.Shift = globalBitShift;
                map.Mask = globalBitMask;
            }
            else
            {
                map.Shift = nextBit;
                m.FeatureMaskStarts |= 1u << nextBit;
                map.Mask = (1u << (nextBit + bitsNeeded)) - (1u << nextBit);
                nextBit += bitsNeeded;
                m.GlobalMask |= (info.DefaultValue << map.Shift) & map.Mask;
            }
            map.OneMask = (1u << map.Shift) & map.Mask;
            map.IsGlobal = (info.Flags & FeatureFlags.Global) != 0;
            features.Add(map);
        }
        if (IsSimple)
        {
            features.Sort(static (a, b) => a.Tag.CompareTo(b.Tag));
        }
        m.Features = [.. features];

        AddGsubPause(null);
        AddGposPause(null);

        for (int t = 0; t < 2; t++)
        {
            List<Map.LookupMap> lookups = m.Lookups[t];
            int stageIndex = 0;
            int lastNumLookups = 0;
            for (int stage = 0; stage < _currentStage[t]; stage++)
            {
                if (requiredFeatureIndex[t] != GsubGpos.NoFeatureIndex && requiredFeatureStage[t] == stage)
                {
                    AddLookups(m, t, requiredFeatureIndex[t], variationsIndex[t], globalBitMask);
                }
                foreach (Map.FeatureMap feature in m.Features)
                {
                    if ((t == 0 ? feature.Stage0 : feature.Stage1) == stage)
                    {
                        AddLookups(m, t, t == 0 ? feature.Index0 : feature.Index1, variationsIndex[t], feature.Mask,
                            feature.AutoZwnj, feature.AutoZwj, feature.Random, feature.PerSyllable, feature.Tag);
                    }
                }

                // Sort lookups and merge duplicates.
                if (lastNumLookups + 1 < lookups.Count)
                {
                    lookups.Sort(lastNumLookups, lookups.Count - lastNumLookups, LookupComparer.Instance);
                    int j = lastNumLookups;
                    for (int i = j + 1; i < lookups.Count; i++)
                    {
                        if (lookups[i].Index != lookups[j].Index)
                        {
                            lookups[++j] = lookups[i];
                        }
                        else
                        {
                            Map.LookupMap lj = lookups[j];
                            Map.LookupMap li = lookups[i];
                            lj.Mask |= li.Mask;
                            if (li.RandomShift < lj.RandomShift)
                            {
                                lj.RandomShift = li.RandomShift;
                            }
                            lj.AutoZwnj &= li.AutoZwnj;
                            lj.AutoZwj &= li.AutoZwj;
                            lookups[j] = lj;
                        }
                    }
                    lookups.RemoveRange(j + 1, lookups.Count - (j + 1));
                }
                lastNumLookups = lookups.Count;
                if (stageIndex < _stages[t].Count && _stages[t][stageIndex].Index == stage)
                {
                    m.Stages[t].Add(new Map.StageMap { LastLookup = lastNumLookups, PauseFunc = _stages[t][stageIndex].PauseFunc });
                    stageIndex++;
                }
            }
        }
    }

    private sealed class LookupComparer : IComparer<Map.LookupMap>
    {
        public static readonly LookupComparer Instance = new();

        public int Compare(Map.LookupMap a, Map.LookupMap b) => a.Index.CompareTo(b.Index);
    }
}
