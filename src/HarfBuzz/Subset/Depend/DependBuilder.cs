// Port of hb-depend-data.hh: the dependency graph (hb_depend_data_t) and its builder (hb_depend_data_builder_t):
// per-glyph edge lists deduplicated on everything but their flags, ligature and context sets interned by content
// (with discarded sets reused), the lookup → feature tag map of the GSUB pass, and the work budget.
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Depend;

/// <summary><c>hb_depend_edge_t</c>.</summary>
internal readonly record struct DependEdge(uint TableTag, uint Dependent, uint LayoutTag, uint LigatureSet, uint ContextSet, SubsetDependEdgeFlags Flags)
{
    /// <summary>The edge's identity (<c>hb_depend_edge_key_t</c>): the flags are left out.</summary>
    public (uint, uint, uint, uint, uint) Key => (TableTag, Dependent, LayoutTag, LigatureSet, ContextSet);
}

/// <summary><c>hb_depend_data_builder_t</c> with the <c>hb_depend_data_t</c> it fills.</summary>
internal sealed class DependBuilder
{
    /// <summary>The high bit of a context-set element marks a set index (<c>HB_DEPEND_CONTEXT_SET_FLAG</c>).</summary>
    public const uint ContextSetFlag = 0x80000000u;

    public const uint Invalid = uint.MaxValue;

    private const uint MaxEdges = 1u << 25; // HB_DEPEND_MAX_EDGES
    private const long BudgetDepend = 1L << 26; // HB_BUDGET_DEPEND

    // hb_depend_data_t
    public readonly List<Set> Sets = [];
    public readonly List<DependEdge>[] GlyphDependencies;

    public bool Successful = true;
    public long BudgetRemaining = BudgetDepend;
    public uint CurrentContextSetIndex = Invalid;
    public SubsetDependEdgeFlags CurrentEdgeFlags;

    private readonly HashSet<(uint Source, (uint, uint, uint, uint, uint) Edge)> _edges = [];
    private readonly Dictionary<Set, uint> _setToIndex = [];
    private readonly List<uint> _freeSetList = [];
    private readonly List<ulong> _lookupFeatures = [];
    private uint[] _lookupFeatureOffsets = [];

    public DependBuilder(int numGlyphs)
    {
        GlyphDependencies = new List<DependEdge>[numGlyphs];
        for (int i = 0; i < numGlyphs; i++)
        {
            GlyphDependencies[i] = [];
        }
    }

    public Set? GetSetFromIndex(uint index) => index < (uint)Sets.Count ? Sets[(int)index] : null;

    public bool Fail()
    {
        Successful = false;
        return false;
    }

    public uint FailInvalid()
    {
        Fail();
        return Invalid;
    }

    public bool CheckSuccess(bool s)
    {
        Successful = Successful && s;
        return Successful;
    }

    /// <summary><c>charge_set</c>: the set's pages, as memory (32) or, cheaper, as the work of filling a temporary.</summary>
    public bool ChargeSet(Set set, uint cost = 32) => SpendBudget(cost, 1 + (uint)set.PageCount);

    public bool SpendBudget(uint cost, uint mult = 1)
    {
        BudgetRemaining -= (long)cost * mult;
        return CheckSuccess(BudgetRemaining >= 0);
    }

    /// <summary><c>discard_set</c>: an unused set allocated with no edges goes back to the free list.</summary>
    public void DiscardSet(uint setIndex)
    {
        if (setIndex >= (uint)Sets.Count)
        {
            return;
        }
        _setToIndex.Remove(Sets[(int)setIndex]);
        Sets[(int)setIndex].Clear();
        _freeSetList.Add(setIndex);
    }

    private uint NewSet(Set set)
    {
        if (!ChargeSet(set))
        {
            return FailInvalid();
        }
        uint setIndex;
        if (_freeSetList.Count > 0)
        {
            setIndex = _freeSetList[^1];
            _freeSetList.RemoveAt(_freeSetList.Count - 1);
            Sets[(int)setIndex].SetFrom(set);
        }
        else
        {
            setIndex = (uint)Sets.Count;
            Sets.Add(set.Copy());
        }
        return setIndex;
    }

    /// <summary><c>find_or_create_set</c>: the index of a set with the same contents, or a new one.</summary>
    public uint FindOrCreateSet(Set set, out bool created)
    {
        created = false;
        if (_setToIndex.TryGetValue(set, out uint existing))
        {
            return existing;
        }
        uint idx = NewSet(set);
        if (idx == Invalid)
        {
            return Invalid;
        }
        _setToIndex[Sets[(int)idx]] = idx;
        created = true;
        return idx;
    }

    public uint FindOrCreateContextSet(Set set) => FindOrCreateSet(set, out _);

    private bool AddEdge(uint source, in DependEdge record)
    {
        if (!Successful)
        {
            return false;
        }
        if (_edges.Contains((source, record.Key)))
        {
            return false;
        }
        if ((uint)_edges.Count >= MaxEdges)
        {
            return Fail();
        }
        _edges.Add((source, record.Key));
        GlyphDependencies[source].Add(record);
        return true;
    }

    /// <summary><c>add_depend_layout</c>: false when the edge is a duplicate or the source glyph is out of range.</summary>
    public bool AddDependLayout(uint target, uint tableTag, uint layoutTag, uint dependent, uint ligSet = Invalid, uint contextSet = Invalid,
        SubsetDependEdgeFlags flags = SubsetDependEdgeFlags.None)
    {
        if (target >= (uint)GlyphDependencies.Length)
        {
            return false;
        }
        return AddEdge(target, new DependEdge(tableTag, dependent, layoutTag, ligSet, contextSet, flags));
    }

    /// <summary><c>add_depend</c>: a non-layout edge.</summary>
    public void AddDepend(uint target, uint tableTag, uint dependent) => AddDependLayout(target, tableTag, Invalid, dependent);

    /// <summary><c>add_gsub_lookup</c>: one edge per feature tag of the lookup, in the current context.</summary>
    public bool AddGsubLookup(uint target, uint lookupIndex, uint dependent, uint ligSet = Invalid, uint contextSet = Invalid)
    {
        if (!Successful)
        {
            return false;
        }
        if (contextSet == Invalid)
        {
            contextSet = CurrentContextSetIndex;
        }
        bool anyAdded = false;
        GetLookupFeatures(lookupIndex, out int start, out int end);
        for (int i = start; i < end; i++)
        {
            if (AddDependLayout(target, OtTags.Gsub, (uint)_lookupFeatures[i], dependent, ligSet, contextSet, CurrentEdgeFlags))
            {
                anyAdded = true;
            }
        }
        return anyAdded;
    }

    // ---- The lookup → feature tags map.

    public bool InitLookupFeatures(int lookupCount)
    {
        _lookupFeatureOffsets = new uint[lookupCount + 1];
        return Successful;
    }

    public bool AddLookupFeature(uint lookupIndex, uint featureTag)
    {
        if (featureTag == Set.Invalid)
        {
            return true;
        }
        if (_lookupFeatureOffsets.Length == 0 || lookupIndex >= (uint)_lookupFeatureOffsets.Length - 1)
        {
            return Fail();
        }
        _lookupFeatures.Add(((ulong)lookupIndex << 32) | featureTag);
        return true;
    }

    public bool FinishLookupFeatures()
    {
        _lookupFeatures.Sort();
        int write = 0;
        for (int i = 0; i < _lookupFeatures.Count; i++)
        {
            if (write == 0 || _lookupFeatures[i] != _lookupFeatures[write - 1])
            {
                _lookupFeatures[write++] = _lookupFeatures[i];
            }
        }
        _lookupFeatures.RemoveRange(write, _lookupFeatures.Count - write);
        int featureIndex = 0;
        int lookupCount = _lookupFeatureOffsets.Length - 1;
        for (int lookupIndex = 0; lookupIndex < lookupCount; lookupIndex++)
        {
            _lookupFeatureOffsets[lookupIndex] = (uint)featureIndex;
            while (featureIndex < _lookupFeatures.Count && _lookupFeatures[featureIndex] >> 32 == (ulong)lookupIndex)
            {
                featureIndex++;
            }
        }
        _lookupFeatureOffsets[lookupCount] = (uint)featureIndex;
        return true;
    }

    public void GetLookupFeatures(uint lookupIndex, out int start, out int end)
    {
        start = end = 0;
        if (_lookupFeatureOffsets.Length == 0 || lookupIndex >= (uint)_lookupFeatureOffsets.Length - 1)
        {
            return;
        }
        start = (int)_lookupFeatureOffsets[lookupIndex];
        end = (int)_lookupFeatureOffsets[lookupIndex + 1];
    }

    // build_context_set is not ported: nothing in 15.2 calls it (the GSUB walk builds its context sets in
    // context_depend_recurse_lookups).
}
