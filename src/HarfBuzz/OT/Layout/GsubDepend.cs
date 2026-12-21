// Port of the depend dispatch of hb-ot-layout-gsubgpos.hh (hb_depend_context_t, depend_position_glyphs,
// context_depend_sets_are_cached, context_depend_recurse_lookups, context_depend_lookup,
// chain_context_depend_lookup and the (Chain)Context formats' depend), of the GSUB subtables' depend
// (OT/Layout/GSUB/*.hh) and of GSUB_accelerator_t::depend / SubstLookup::depend_glyphs_recurse_func
// (hb-ot-layout-gsub-table.hh), for hb_subset_depend_from_face_or_fail. Table offsets stand in for the C++
// object pointers that key its caches (-1 for nullptr, 0 for a Null object).
using HarfBuzz.Subset.Depend;

namespace HarfBuzz.OT.Layout;

internal static partial class LayoutClosure
{
    /// <summary><c>hb_depend_context_t</c>.</summary>
    internal sealed class DependContext(DependBuilder builder, Face face, GsubGpos table, Set glyphs)
    {
        public const uint SingleGlyphActiveFlag = 0x80000000u;
        private const int MaxDependRecursePaths = 35000; // HB_MAX_DEPEND_RECURSE_PATHS
        private const uint Invalid = DependBuilder.Invalid;

        public enum GlyphSetType { Class, Coverage, Single }

        private sealed class Frame
        {
            public readonly Set Glyphs = new();
            public uint ActiveIdx = Invalid;
            public bool UseRoot;
        }

        /// <summary><c>depend_scratch_t</c>.</summary>
        public sealed class Scratch
        {
            public readonly Set PreliminaryContext = new();
            public readonly Set PositionScratch = new();
            public readonly Set PosGlyphs = new();
            public readonly Set PositionContext = new();
            public readonly Set DisjunctiveIndices = new();
            public readonly Set FilteredDisjunctiveIndices = new();
            public readonly List<Set> BacktrackSets = [];
            public readonly List<Set> LookaheadSets = [];
            public readonly List<Set> InputPositionGlyphs = [];
            public readonly List<uint> CachedContextSets = [];
        }

        public readonly record struct ContextSetKey(int Rule, uint SeqIndex, int Data, int BacktrackData, int LookaheadData, uint ActiveGlyphs, uint Value,
            ContextFormat Format, bool IsChain);

        public readonly DependBuilder B = builder;
        public readonly Face Face = face;
        public readonly GsubGpos Table = table;
        public readonly Set Glyphs = glyphs;
        public uint LookupIndex = Invalid;
        public int NestingLevelLeft = MaxNestingLevel;
        public readonly HashSet<uint> LookupsSeen = [];

        private readonly List<Frame> _frames = [];
        private int _depth;
        private int _totalRecursePaths;
        private readonly List<Set> _recurseSets = [];
        private readonly Dictionary<Set, uint> _recurseSetToIndex = [];
        private readonly Dictionary<ulong, uint> _recursePathToIndex = [];
        private uint _recursePath;
        private readonly HashSet<(uint Lookup, uint Active, uint Path, uint Context)> _completedRecursions = [];
        private readonly List<Set> _glyphSets = [];
        private readonly Dictionary<(int Data, uint Value, GlyphSetType Type), int> _glyphSetToIndex = [];
        private readonly Dictionary<Set, uint> _cachedContextSetIndices = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<ContextSetKey, uint> ContextSetCache = [];

        public Set ParentActiveGlyphs
        {
            get
            {
                if (_depth == 0)
                {
                    return Glyphs;
                }
                Frame f = _frames[_depth - 1];
                return f.UseRoot ? Glyphs : f.Glyphs;
            }
        }

        public Set PushCurActiveGlyphs(uint activeIdx = Invalid)
        {
            if (_depth == _frames.Count)
            {
                _frames.Add(new Frame());
            }
            Frame f = _frames[_depth++];
            f.Glyphs.Clear();
            f.ActiveIdx = activeIdx;
            f.UseRoot = false;
            return f.Glyphs;
        }

        public void PushRootActiveGlyphs()
        {
            if (_depth == _frames.Count)
            {
                _frames.Add(new Frame());
            }
            _frames[_depth++].UseRoot = true;
        }

        public void PopCurDoneGlyphs()
        {
            if (_depth != 0)
            {
                _depth--;
            }
        }

        public bool GetParentActiveGlyphsIndex(out uint activeIdx)
        {
            if (_depth == 0 || _frames[_depth - 1].UseRoot)
            {
                activeIdx = Invalid;
                return true;
            }
            Frame f = _frames[_depth - 1];
            activeIdx = f.ActiveIdx;
            if (activeIdx != Invalid)
            {
                return true;
            }
            if (f.Glyphs.TryGetSingleton(out uint glyph) && glyph < SingleGlyphActiveFlag)
            {
                activeIdx = glyph | SingleGlyphActiveFlag;
            }
            else if (!FindOrCreateRecurseSet(f.Glyphs, out activeIdx))
            {
                return false;
            }
            f.ActiveIdx = activeIdx;
            return true;
        }

        private bool FindOrCreateRecurseSet(Set set, out uint index)
        {
            if (_recurseSetToIndex.TryGetValue(set, out index))
            {
                return true;
            }
            if (!B.ChargeSet(set))
            {
                return false;
            }
            index = (uint)_recurseSets.Count;
            if ((index & SingleGlyphActiveFlag) != 0)
            {
                return B.Fail();
            }
            Set copy = set.Copy();
            _recurseSets.Add(copy);
            _recurseSetToIndex[copy] = index;
            return true;
        }

        /// <summary><c>reset_recurse_cache</c>, per top-level lookup.</summary>
        public void ResetRecurseCache()
        {
            _completedRecursions.Clear();
            _recursePathToIndex.Clear();
            _recursePath = 0;
        }

        /// <summary><c>hb_depend_context_t::recurse</c> with <c>SubstLookup::depend_glyphs_recurse_func</c>.</summary>
        public void Recurse(uint lookupIdx, ref UInt128 coveredSeqIndices, uint seqIndex, uint endIndex)
        {
            if (NestingLevelLeft == 0 || !B.Successful)
            {
                return;
            }
            if (!LookupsSeen.Add(lookupIdx))
            {
                return;
            }
            uint parentPath = _recursePath;
            ulong pathKey = ((ulong)parentPath << 32) | lookupIdx;
            if (!_recursePathToIndex.TryGetValue(pathKey, out uint pathIndex))
            {
                pathIndex = (uint)_recursePathToIndex.Count + 1;
                if (++_totalRecursePaths > MaxDependRecursePaths)
                {
                    B.Fail();
                    LookupsSeen.Remove(lookupIdx);
                    return;
                }
                _recursePathToIndex[pathKey] = pathIndex;
            }
            _recursePath = pathIndex;
            NestingLevelLeft--;
            // depend_glyphs_recurse_func: after a non-1-to-1 lookup, later lookups of the rule see all glyphs.
            if (LookupMayHaveNon1To1(Table, (int)lookupIdx))
            {
                for (uint s = seqIndex; s <= endIndex && s < 128; s++)
                {
                    coveredSeqIndices |= UInt128.One << (int)s;
                }
            }
            if (GetRecurseKey(lookupIdx, out var key))
            {
                DependLookup(this, (int)lookupIdx);
                _completedRecursions.Add(key);
            }
            NestingLevelLeft++;
            _recursePath = parentPath;
            LookupsSeen.Remove(lookupIdx);
        }

        private bool GetRecurseKey(uint lookupIdx, out (uint, uint, uint, uint) key)
        {
            key = default;
            if (!GetParentActiveGlyphsIndex(out uint activeIdx))
            {
                return false;
            }
            key = (lookupIdx, activeIdx, _recursePath, B.CurrentContextSetIndex);
            return !_completedRecursions.Contains(key);
        }

        /// <summary><c>find_or_create_glyph_set</c>: the face's glyphs of a class, coverage or single glyph, shared.</summary>
        public Set? FindOrCreateGlyphSet(int data, uint value, GlyphSetType type)
        {
            if (_glyphSetToIndex.TryGetValue((data, value, type), out int existing))
            {
                return _glyphSets[existing];
            }
            var set = new Set();
            if (type == GlyphSetType.Single)
            {
                set.Add(value);
            }
            else
            {
                var expanded = new Set();
                ReadOnlySpan<byte> t = Table.Table;
                if (type == GlyphSetType.Coverage)
                {
                    CoverageSet.Collect(t, value == 0 ? 0 : data + (int)value, expanded);
                }
                else
                {
                    ClassDefSet.CollectClass(t, data, expanded, value);
                }
                if (!B.ChargeSet(expanded, 4))
                {
                    return null;
                }
                expanded.Intersect(Glyphs);
                set.SetFrom(expanded);
            }
            if (!B.ChargeSet(set))
            {
                B.Fail();
                return null;
            }
            _glyphSetToIndex[(data, value, type)] = _glyphSets.Count;
            _glyphSets.Add(set);
            return set;
        }

        /// <summary><c>find_or_create_cached_context_set</c>: keyed by the (shared) glyph set object.</summary>
        public uint FindOrCreateCachedContextSet(Set set)
        {
            if (_cachedContextSetIndices.TryGetValue(set, out uint existing))
            {
                return existing;
            }
            uint index = B.FindOrCreateContextSet(set);
            if (index == Invalid)
            {
                return Invalid;
            }
            _cachedContextSetIndices[set] = index;
            return index;
        }
    }

    // ---- GSUB_accelerator_t::depend.

    /// <summary><c>GSUB_accelerator_t::depend</c>: the lookup → feature map, then every lookup with a feature.</summary>
    internal static void GsubDepend(DependBuilder builder, Face face)
    {
        GsubGpos g = face.Ot.Gsub;
        if (!g.HasData)
        {
            return;
        }
        ReadOnlySpan<byte> t = g.Table;
        int numFeatures = g.FeatureCount;
        int numLookups = g.LookupCount;
        var featureTags = new uint[numFeatures];
        for (int i = 0; i < numFeatures; i++)
        {
            featureTags[i] = g.FeatureTag(i);
        }
        if (!builder.InitLookupFeatures(numLookups))
        {
            return;
        }
        var query = new List<uint>(numFeatures);
        foreach (uint ft in featureTags)
        {
            if (ft != 0)
            {
                query.Add(ft);
            }
        }
        var featureIndexes = new Set();
        CollectFeatures(g, default, true, default, true, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(query), false, featureIndexes);

        var lookupIndexes = new Set();
        bool AddFeatureLookupsTo(uint featureIndex, int feature)
        {
            lookupIndexes.Clear();
            AddFeatureLookups(g.Table, feature, lookupIndexes);
            uint tag = featureIndex < (uint)featureTags.Length ? featureTags[featureIndex] : 0;
            foreach (uint lookupIndex in lookupIndexes)
            {
                if (!builder.AddLookupFeature(lookupIndex, tag))
                {
                    return false;
                }
            }
            return true;
        }

        foreach (uint featureIndex in featureIndexes)
        {
            if (!AddFeatureLookupsTo(featureIndex, g.FeatureOffset((int)featureIndex)))
            {
                return;
            }
        }

        int fv = g.FeatureVariations;
        if (fv != 0)
        {
            // FeatureVariations::visit_substitutes: every substitution record of every variation record.
            uint count = R.U32(t, fv + 4);
            for (uint i = 0; i < count && fv + 8 + ((long)(i + 1) * 8) <= t.Length; i++)
            {
                uint so = R.U32(t, fv + 8 + ((int)i * 8) + 4);
                if (so == 0 || fv + (long)so >= t.Length)
                {
                    continue;
                }
                int subst = fv + (int)so;
                int n = R.U16(t, subst + 4);
                for (int k = 0; k < n; k++)
                {
                    int rec = subst + 6 + (k * 6);
                    uint featureIndex = R.U16(t, rec);
                    if (!featureIndexes.Has(featureIndex))
                    {
                        continue;
                    }
                    uint fo = R.U32(t, rec + 2);
                    if (!AddFeatureLookupsTo(featureIndex, fo != 0 && subst + (long)fo < t.Length ? subst + (int)fo : 0))
                    {
                        return;
                    }
                }
            }
            // FeatureVariations 1.1: each LookupVariationRecord's lookups, under its feature's tag.
            uint version = R.U32(t, fv);
            long lvr = fv + 8 + ((long)count * 8);
            if (version >> 16 == 1 && version >= 0x00010001 && lvr + 4 <= t.Length)
            {
                uint records = R.U32(t, (int)lvr);
                for (long i = 0; i < records && lvr + 4 + ((i + 1) * 6) <= t.Length; i++)
                {
                    int rec = (int)lvr + 4 + (int)(i * 6);
                    uint featureIndex = R.U16(t, rec);
                    lookupIndexes.Clear();
                    if (featureIndexes.Has(featureIndex))
                    {
                        CollectFeatureLookupsTableLookups(t, fv, R.U32(t, rec + 2), lookupIndexes);
                    }
                    uint tag = featureIndex < (uint)featureTags.Length ? featureTags[featureIndex] : 0;
                    foreach (uint lookupIndex in lookupIndexes)
                    {
                        if (!builder.AddLookupFeature(lookupIndex, tag))
                        {
                            return;
                        }
                    }
                }
            }
        }

        if (!builder.FinishLookupFeatures())
        {
            return;
        }

        var allGlyphs = new Set();
        uint numGlyphs = (uint)face.GlyphCount;
        if (numGlyphs != 0)
        {
            allGlyphs.AddRange(0, numGlyphs - 1);
        }
        var c = new DependContext(builder, face, g, allGlyphs);
        for (int i = 0; i < numLookups && builder.Successful; i++)
        {
            builder.GetLookupFeatures((uint)i, out int start, out int end);
            if (start == end)
            {
                continue;
            }
            c.LookupIndex = (uint)i;
            c.ResetRecurseCache();
            c.LookupsSeen.Clear();
            c.LookupsSeen.Add((uint)i);
            DependLookup(c, i);
        }
    }

    /// <summary><c>FeatureLookupsTable::collect_lookups</c>: every record's lookups, whatever its condition.</summary>
    private static void CollectFeatureLookupsTableLookups(ReadOnlySpan<byte> t, int fv, uint flo, Set lookupIndexes)
    {
        long flt = fv + (long)flo;
        if (flo == 0 || flt + 10 > t.Length || R.U16(t, (int)flt) != 1)
        {
            return;
        }
        uint n = R.U32(t, (int)flt + 6);
        for (long j = 0; j < n && flt + 10 + ((j + 1) * 8) <= t.Length; j++)
        {
            uint l = R.U32(t, (int)flt + 10 + (int)(j * 8) + 4);
            if (l == 0 || flt + l >= t.Length)
            {
                continue;
            }
            int list = (int)flt + (int)l;
            int m = R.U16(t, list);
            for (int k = 0; k < m; k++)
            {
                lookupIndexes.Add(R.U16(t, list + 2 + (k * 2)));
            }
        }
    }

    /// <summary><c>SubstLookup::dispatch</c> of the depend context over the lookup's subtables.</summary>
    private static void DependLookup(DependContext c, int lookupIndex)
    {
        LookupInfo? l = c.Table.GetLookup(lookupIndex);
        if (l is null)
        {
            return;
        }
        ReadOnlySpan<byte> t = c.Table.Table;
        for (int i = 0; i < l.Subtables.Length; i++)
        {
            int sub = l.Subtables[i];
            if (sub != 0)
            {
                SubtableDepend(c, t, l.SubtableTypes[i], sub);
            }
        }
    }

    private static void SubtableDepend(DependContext c, ReadOnlySpan<byte> t, int type, int sub)
    {
        int format = Format(t, true, type, sub, out int w, out int l);
        int countAt = sub + 2 + l;
        switch (type)
        {
            case 1:
                if (format == 1)
                {
                    SingleSubstDepend(c, t, Off(t, sub, 2, l), Val(t, sub + 2 + l, w), (uint)((1UL << (8 * w)) - 1));
                }
                else if (format == 2)
                {
                    ArrayDepend(c, t, sub, countAt, w, l, static (c, t, sub, g, i, w, l) => c.B.AddGsubLookup(g, c.LookupIndex, Val(t, sub + 2 + l + w + (i * w), w)));
                }
                break;
            case 2 or 3 when format == 1:
                // Sequence::depend / AlternateSet::depend.
                ArrayDepend(c, t, sub, countAt, w, l, static (c, t, sub, g, i, w, l) =>
                {
                    int arr = Off(t, sub, 2 + l + w + (i * w), w);
                    int n = arr == 0 ? 0 : R.U16(t, arr);
                    for (int k = 0; k < n; k++)
                    {
                        c.B.AddGsubLookup(g, c.LookupIndex, Val(t, arr + 2 + (k * w), w));
                    }
                });
                break;
            case 4 when format == 1:
                ArrayDepend(c, t, sub, countAt, w, l, static (c, t, sub, g, i, w, l) =>
                {
                    int set = Off(t, sub, 2 + l + w + (i * w), w);
                    int n = set == 0 ? 0 : R.U16(t, set);
                    for (int k = 0; k < n; k++)
                    {
                        LigatureDepend(c, t, Off(t, set, 2 + (k * w), w), g, w);
                    }
                });
                break;
            case 5:
                ContextDepend(c, t, sub, format, w, l);
                break;
            case 6:
                ChainContextDepend(c, t, sub, format, w, l);
                break;
            case 8 when format == 1:
                ReverseChainDepend(c, t, sub, w, l);
                break;
            default:
                break;
        }
    }

    /// <summary><c>single_subst_depend</c>.</summary>
    private static void SingleSubstDepend(DependContext c, ReadOnlySpan<byte> t, int cov, uint d, uint mask)
    {
        uint numGlyphs = (uint)c.Face.GlyphCount;
        var intersection = new Set();
        CoverageSet.IntersectSet(t, cov, c.ParentActiveGlyphs, intersection);
        foreach (uint g in intersection)
        {
            uint target = (g + d) & mask;
            if (target < numGlyphs)
            {
                c.B.AddGsubLookup(g, c.LookupIndex, target);
            }
        }
    }

    private delegate void ArrayItemDepend(DependContext c, ReadOnlySpan<byte> t, int sub, uint glyph, int index, int w, int l);

    /// <summary>
    /// The shape of Single format 2, Multiple, Alternate and Ligature depend: the array item of each active glyph,
    /// by glyph when the array is much larger than the active set, else in coverage order.
    /// </summary>
    private static void ArrayDepend(DependContext c, ReadOnlySpan<byte> t, int sub, int countAt, int w, int l, ArrayItemDepend item)
    {
        int cov = Off(t, sub, 2, l);
        Set glyphSet = c.ParentActiveGlyphs;
        uint len = Val(t, countAt, w);
        if (len > unchecked(glyphSet.Population * 4))
        {
            foreach (uint g in glyphSet)
            {
                int i = Coverage.Get(t, cov, g);
                if (i == Coverage.NotCovered || (uint)i >= len)
                {
                    continue;
                }
                item(c, t, sub, g, i, w, l);
            }
            return;
        }
        var glyphs = new List<uint>();
        CoverageSet.Iterate(t, cov, glyphs, (int)Math.Min(len, int.MaxValue));
        for (int i = 0; i < glyphs.Count; i++)
        {
            if (glyphSet.Has(glyphs[i]))
            {
                item(c, t, sub, glyphs[i], i, w, l);
            }
        }
    }

    /// <summary><c>Ligature::depend</c>: one edge per glyph of the complete ligature set, sharing that set.</summary>
    private static void LigatureDepend(DependContext c, ReadOnlySpan<byte> t, int lig, uint first, int w)
    {
        var complete = new Set();
        complete.Add(first);
        int n = lig == 0 ? 0 : R.U16(t, lig + w);
        for (int k = 1; k < n; k++)
        {
            complete.Add(Val(t, lig + w + 2 + ((k - 1) * w), w));
        }
        uint ligGlyph = lig == 0 ? 0u : Val(t, lig, w);
        uint idx = c.B.FindOrCreateSet(complete, out bool created);
        if (idx == DependBuilder.Invalid)
        {
            return;
        }
        bool anyAdded = false;
        foreach (uint gid in complete)
        {
            if (c.B.AddGsubLookup(gid, c.LookupIndex, ligGlyph, idx))
            {
                anyAdded = true;
            }
        }
        if (!anyAdded && created)
        {
            c.B.DiscardSet(idx);
        }
    }

    /// <summary><c>ReverseChainSingleSubstFormat1::depend</c>.</summary>
    private static void ReverseChainDepend(DependContext c, ReadOnlySpan<byte> t, int sub, int w, int l)
    {
        if (!SubtableIntersects(t, true, 8, sub, c.Glyphs))
        {
            return;
        }
        int backtrack = sub + 2 + l;
        int lookahead = backtrack + 2 + (R.U16(t, backtrack) * w);
        int substitute = lookahead + 2 + (R.U16(t, lookahead) * w);
        var contextGlyphs = new Set();
        foreach (int array in (ReadOnlySpan<int>)[backtrack, lookahead])
        {
            int count = R.U16(t, array);
            for (int i = 0; i < count; i++)
            {
                var glyphs = new Set();
                CoverageSet.IntersectSet(t, Off(t, sub, array + 2 + (i * w) - sub, w), c.Glyphs, glyphs);
                uint pop = glyphs.Population;
                if (pop == 1)
                {
                    contextGlyphs.Add(glyphs.Min);
                }
                else if (pop > 1)
                {
                    uint setIdx = c.B.FindOrCreateContextSet(glyphs);
                    if (setIdx == DependBuilder.Invalid)
                    {
                        return;
                    }
                    contextGlyphs.Add(DependBuilder.ContextSetFlag | setIdx);
                }
            }
        }
        uint contextSetIdx = contextGlyphs.IsEmpty ? DependBuilder.Invalid : c.B.FindOrCreateContextSet(contextGlyphs);
        if (!contextGlyphs.IsEmpty && contextSetIdx == DependBuilder.Invalid)
        {
            return;
        }
        uint saved = c.B.CurrentContextSetIndex;
        c.B.CurrentContextSetIndex = contextSetIdx;
        int cov = Off(t, sub, 2, l);
        Set glyphSet = c.ParentActiveGlyphs;
        uint len = Val(t, substitute, w);
        if (len > unchecked(glyphSet.Population * 4))
        {
            foreach (uint g in glyphSet)
            {
                int i = Coverage.Get(t, cov, g);
                if (i == Coverage.NotCovered || (uint)i >= len)
                {
                    continue;
                }
                c.B.AddGsubLookup(g, c.LookupIndex, Val(t, substitute + w + (i * w), w));
            }
        }
        else
        {
            var glyphs = new List<uint>();
            CoverageSet.Iterate(t, cov, glyphs, (int)Math.Min(len, int.MaxValue));
            for (int i = 0; i < glyphs.Count; i++)
            {
                if (glyphSet.Has(glyphs[i]))
                {
                    c.B.AddGsubLookup(glyphs[i], c.LookupIndex, Val(t, substitute + w + (i * w), w));
                }
            }
        }
        c.B.CurrentContextSetIndex = saved;
    }

    // ---- Contextual formats.

    private static void ContextDepend(DependContext c, ReadOnlySpan<byte> t, int sub, int format, int w, int l)
    {
        switch (format)
        {
            case 1:
                Format1Depend(c, t, sub, chain: false, w, l);
                break;
            case 2:
            {
                int cov = Off(t, sub, 2, l);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.Glyphs, cur);
                int classDef = Off(t, sub, 2 + l, l);
                var cache = new Set();
                ClassDefSet.IntersectedClasses(t, classDef, c.Glyphs, cache);
                var classCache = new Dictionary<uint, Set>();
                var d = new ContextData(ContextFormat.ClassBasedContext, 0, classDef, 0, null, cache, null);
                var activeClasses = new Set();
                ClassDefSet.IntersectedClasses(t, classDef, c.ParentActiveGlyphs, activeClasses);
                int countAt = sub + 2 + (2 * l);
                uint n = Val(t, countAt, w);
                for (uint i = 0; i < n; i++)
                {
                    if (activeClasses.Has(i))
                    {
                        RuleSetDepend(c, t, Off(t, sub, countAt - sub + w + ((int)i * w), w), w, chain: false, i, d, classCache);
                    }
                }
                c.PopCurDoneGlyphs();
                break;
            }
            case 3:
            {
                int cov = Off(t, sub, 6, w);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.Glyphs, cur);
                int glyphCount = R.U16(t, sub + 2);
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null, w);
                ContextDependLookup(c, t, glyphCount, sub + 6 + w, R.U16(t, sub + 4), sub + 6 + (glyphCount * w), sub, Val(t, sub + 6, w), d, null);
                c.PopCurDoneGlyphs();
                break;
            }
            default:
                break;
        }
    }

    private static void ChainContextDepend(DependContext c, ReadOnlySpan<byte> t, int sub, int format, int w, int l)
    {
        switch (format)
        {
            case 1:
                Format1Depend(c, t, sub, chain: true, w, l);
                break;
            case 2:
            {
                int cov = Off(t, sub, 2, l);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.Glyphs, cur);
                int btCd = Off(t, sub, 2 + l, l), inCd = Off(t, sub, 2 + (2 * l), l), laCd = Off(t, sub, 2 + (3 * l), l);
                var btCache = new Set();
                var inCache = new Set();
                var laCache = new Set();
                ClassDefSet.IntersectedClasses(t, btCd, c.Glyphs, btCache);
                ClassDefSet.IntersectedClasses(t, inCd, c.Glyphs, inCache);
                ClassDefSet.IntersectedClasses(t, laCd, c.Glyphs, laCache);
                var classCache = new Dictionary<uint, Set>();
                var d = new ContextData(ContextFormat.ClassBasedContext, btCd, inCd, laCd, btCache, inCache, laCache);
                var activeClasses = new Set();
                ClassDefSet.IntersectedClasses(t, inCd, c.ParentActiveGlyphs, activeClasses);
                int countAt = sub + 2 + (4 * l);
                uint n = R.U16(t, countAt);
                for (uint i = 0; i < n; i++)
                {
                    if (activeClasses.Has(i))
                    {
                        RuleSetDepend(c, t, Off(t, sub, countAt - sub + 2 + ((int)i * w), w), w, chain: true, i, d, classCache);
                    }
                }
                c.PopCurDoneGlyphs();
                break;
            }
            case 3:
            {
                var p = new ChainFormat3(t, sub);
                int cov = p.InputCount == 0 ? 0 : Off16(t, sub, p.Input - sub);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.Glyphs, cur);
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null);
                uint value = p.InputCount == 0 ? 0u : R.U16(t, p.Input);
                ChainContextDependLookup(c, t, p.BtCount, p.Bt, p.InputCount, p.Input + 2, p.LaCount, p.La, p.LookupCount, p.Records, sub, value, d, null);
                c.PopCurDoneGlyphs();
                break;
            }
            default:
                break;
        }
    }

    /// <summary>(Chain)ContextFormat1 depend: the rule sets of the covered glyphs, by glyph value.</summary>
    private static void Format1Depend(DependContext c, ReadOnlySpan<byte> t, int sub, bool chain, int w, int l)
    {
        int cov = Off(t, sub, 2, l);
        Set cur = c.PushCurActiveGlyphs();
        CoverageSet.IntersectSet(t, cov, c.Glyphs, cur);
        var d = new ContextData(ContextFormat.SimpleContext, 0, 0, 0, null, null, null, w);
        uint n = Val(t, sub + 2 + l, w);
        var glyphs = new List<uint>();
        CoverageSet.Iterate(t, cov, glyphs, (int)Math.Min(n, int.MaxValue));
        for (int i = 0; i < glyphs.Count; i++)
        {
            if (c.ParentActiveGlyphs.Has(glyphs[i]))
            {
                RuleSetDepend(c, t, Off(t, sub, 2 + l + w + (i * w), w), chain ? w : 2, chain, glyphs[i], d, null);
            }
        }
        c.PopCurDoneGlyphs();
    }

    private static void RuleSetDepend(DependContext c, ReadOnlySpan<byte> t, int ruleSet, int o, bool chain, uint value, in ContextData d, Dictionary<uint, Set>? classCache)
    {
        int n = ruleSet == 0 ? 0 : R.U16(t, ruleSet);
        for (int i = 0; i < n; i++)
        {
            int rule = Off(t, ruleSet, 2 + (i * o), o);
            var r = new RuleParts(t, rule, chain, d.V);
            if (chain)
            {
                ChainContextDependLookup(c, t, r.BtCount, r.Bt, r.InputCount, r.Input, r.LaCount, r.La, r.LookupCount, r.Records, rule, value, d, classCache);
            }
            else
            {
                ContextDependLookup(c, t, r.InputCount, r.Input, r.LookupCount, r.Records, rule, value, d, classCache);
            }
        }
    }

    /// <summary>The cache key of a context's data pointer: nullptr (-1) for glyph-based rules.</summary>
    private static int DataKey(in ContextData d, int data) => d.Format == ContextFormat.SimpleContext ? -1 : data;

    /// <summary><c>depend_position_glyphs</c>.</summary>
    private static Set? DependPositionGlyphs(DependContext c, ContextFormat format, int data, uint value, bool filterClassByParent, Set scratch)
    {
        switch (format)
        {
            case ContextFormat.SimpleContext:
                return c.FindOrCreateGlyphSet(-1, value, DependContext.GlyphSetType.Single);
            case ContextFormat.ClassBasedContext:
            {
                Set? classSet = c.FindOrCreateGlyphSet(data, value, DependContext.GlyphSetType.Class);
                if (classSet is null || !filterClassByParent)
                {
                    return classSet;
                }
                scratch.SetFrom(classSet);
                scratch.Intersect(c.ParentActiveGlyphs);
                return scratch;
            }
            default:
                return c.FindOrCreateGlyphSet(data, value, DependContext.GlyphSetType.Coverage);
        }
    }

    /// <summary><c>context_depend_sets_are_cached</c>.</summary>
    private static bool ContextDependSetsAreCached(DependContext c, ReadOnlySpan<byte> t, int inputCount, int lookupCount, int records, int rule, uint value,
        ContextFormat format, int data, int backtrackData, int lookaheadData, bool isChain, List<uint> cachedContextSets)
    {
        uint activeIdx = DependBuilder.Invalid;
        bool haveActiveIdx = false;
        for (int i = 0; i < lookupCount; i++)
        {
            uint seq = R.U16(t, records + (i * 4));
            if (seq >= inputCount)
            {
                continue;
            }
            if (!haveActiveIdx)
            {
                if (!c.GetParentActiveGlyphsIndex(out activeIdx))
                {
                    return false;
                }
                haveActiveIdx = true;
            }
            var key = new DependContext.ContextSetKey(rule, seq, data, backtrackData, lookaheadData, activeIdx, value, format, isChain);
            if (!c.ContextSetCache.TryGetValue(key, out uint cached))
            {
                return false;
            }
            cachedContextSets.Add(cached);
        }
        // A rule with no valid records has no cache entries, and its preparation can still allocate sets.
        return haveActiveIdx;
    }

    /// <summary><c>context_depend_lookup</c>.</summary>
    private static void ContextDependLookup(DependContext c, ReadOnlySpan<byte> t, int inputCount, int input, int lookupCount, int records, int rule,
        uint value, in ContextData d, Dictionary<uint, Set>? classCache)
    {
        if (!ArrayIsSubsetOf(t, c.Glyphs, inputCount > 0 ? inputCount - 1 : 0, input, d.V, d.Format, d.Input, d.InputCache))
        {
            return;
        }
        var scratch = new DependContext.Scratch();
        int dataKey = DataKey(d, d.Input);
        bool cached = ContextDependSetsAreCached(c, t, inputCount, lookupCount, records, rule, value, d.Format, dataKey, -1, -1, false, scratch.CachedContextSets);
        if (!c.B.Successful)
        {
            return;
        }
        if (!cached && !InputPositionGlyphs(c, t, inputCount, input, value, d, scratch))
        {
            return;
        }
        ContextDependRecurseLookups(c, t, inputCount, input, lookupCount, records, rule, value, d, dataKey, -1, -1, false, classCache,
            scratch.PreliminaryContext, cached ? null : scratch.InputPositionGlyphs, cached ? scratch.CachedContextSets : null, scratch);
    }

    /// <summary>The glyph sets of every input position: position 0 within the parent's active glyphs too.</summary>
    private static bool InputPositionGlyphs(DependContext c, ReadOnlySpan<byte> t, int inputCount, int input, uint value, in ContextData d, DependContext.Scratch scratch)
    {
        Set? pos0 = DependPositionGlyphs(c, d.Format, d.Input, value, true, scratch.PositionScratch);
        if (pos0 is null)
        {
            c.B.Fail();
            return false;
        }
        scratch.InputPositionGlyphs.Add(pos0);
        for (int i = 0; i + 1 < inputCount; i++)
        {
            Set? pos = DependPositionGlyphs(c, d.Format, d.Input, Val(t, input + (i * d.V), d.V), false, scratch.PositionScratch);
            if (pos is null)
            {
                c.B.Fail();
                return false;
            }
            scratch.InputPositionGlyphs.Add(pos);
        }
        return true;
    }

    /// <summary><c>chain_context_depend_lookup</c>.</summary>
    private static void ChainContextDependLookup(DependContext c, ReadOnlySpan<byte> t, int btCount, int bt, int inputCount, int input, int laCount, int la,
        int lookupCount, int records, int rule, uint value, in ContextData d, Dictionary<uint, Set>? classCache)
    {
        if (!ChainIntersects(t, c.Glyphs, btCount, bt, inputCount, input, laCount, la, d))
        {
            return;
        }
        var scratch = new DependContext.Scratch();
        int dataKey = DataKey(d, d.Input), btKey = DataKey(d, d.Backtrack), laKey = DataKey(d, d.Lookahead);
        bool cached = ContextDependSetsAreCached(c, t, inputCount, lookupCount, records, rule, value, d.Format, dataKey, btKey, laKey, true, scratch.CachedContextSets);
        if (!c.B.Successful)
        {
            return;
        }
        if (cached)
        {
            ContextDependRecurseLookups(c, t, inputCount, input, lookupCount, records, rule, value, d, dataKey, btKey, laKey, true, classCache,
                scratch.PreliminaryContext, null, scratch.CachedContextSets, scratch);
            return;
        }
        // Cache misses and rules without valid records still intern their sets in the original order.
        for (int i = 0; i < btCount; i++)
        {
            Set? pos = DependPositionGlyphs(c, d.Format, d.Backtrack, Val(t, bt + (i * d.V), d.V), false, scratch.PositionScratch);
            if (pos is null)
            {
                return;
            }
            if (!pos.IsEmpty)
            {
                scratch.BacktrackSets.Add(pos);
            }
        }
        for (int i = 0; i < laCount; i++)
        {
            Set? pos = DependPositionGlyphs(c, d.Format, d.Lookahead, Val(t, la + (i * d.V), d.V), false, scratch.PositionScratch);
            if (pos is null)
            {
                return;
            }
            if (!pos.IsEmpty)
            {
                scratch.LookaheadSets.Add(pos);
            }
        }
        Set preliminary = scratch.PreliminaryContext;
        foreach (List<Set> sets in (ReadOnlySpan<List<Set>>)[scratch.BacktrackSets, scratch.LookaheadSets])
        {
            foreach (Set s in sets)
            {
                uint pop = s.Population;
                if (pop == 1)
                {
                    preliminary.Add(s.Min);
                }
                else if (pop > 1)
                {
                    uint setIdx = d.Format == ContextFormat.SimpleContext ? c.B.FindOrCreateContextSet(s) : c.FindOrCreateCachedContextSet(s);
                    if (setIdx == DependBuilder.Invalid)
                    {
                        return;
                    }
                    preliminary.Add(DependBuilder.ContextSetFlag | setIdx);
                }
            }
        }
        if (!InputPositionGlyphs(c, t, inputCount, input, value, d, scratch))
        {
            return;
        }
        ContextDependRecurseLookups(c, t, inputCount, input, lookupCount, records, rule, value, d, dataKey, btKey, laKey, true, classCache,
            preliminary, scratch.InputPositionGlyphs, null, scratch);
    }

    /// <summary>
    /// <c>context_depend_recurse_lookups</c>: each lookup record recursed with the glyphs of its position as the
    /// active set, under the context set of the rule's other requirements (backtrack, lookahead and the other input
    /// positions, single glyphs directly and larger sets as references).
    /// </summary>
    private static void ContextDependRecurseLookups(DependContext c, ReadOnlySpan<byte> t, int inputCount, int input, int lookupCount, int records, int rule,
        uint value, in ContextData d, int dataKey, int btKey, int laKey, bool isChain, Dictionary<uint, Set>? classCache, Set preliminaryContext,
        List<Set>? inputPositionGlyphs, List<uint>? cachedContextSets, DependContext.Scratch scratch)
    {
        if (inputCount > ApplyContext.MaxContextLength)
        {
            return;
        }
        UInt128 coveredSeqIndices = 0;
        Set posGlyphs = scratch.PosGlyphs;
        Set positionContext = scratch.PositionContext;
        Set disjunctiveIndices = scratch.DisjunctiveIndices;
        Set filteredDisjunctiveIndices = scratch.FilteredDisjunctiveIndices;
        DependBuilder b = c.B;
        int cachedContextIndex = 0;
        for (int i = 0; i < lookupCount; i++)
        {
            uint seqIndex = R.U16(t, records + (i * 4));
            if (seqIndex >= inputCount)
            {
                continue;
            }
            if (!c.GetParentActiveGlyphsIndex(out uint activeKeyIdx))
            {
                return;
            }
            var key = new DependContext.ContextSetKey(rule, seqIndex, dataKey, btKey, laKey, activeKeyIdx, value, d.Format, isChain);
            uint contextSetIdx;
            if (cachedContextSets is not null)
            {
                contextSetIdx = cachedContextSets[cachedContextIndex++];
            }
            else if (!c.ContextSetCache.TryGetValue(key, out contextSetIdx))
            {
                if (inputPositionGlyphs is null)
                {
                    b.Fail();
                    return;
                }
                // Building a label walks all the requirements of the rule.
                if (!b.SpendBudget(4, 1 + preliminaryContext.Population + (uint)inputPositionGlyphs.Count))
                {
                    return;
                }
                positionContext.Clear();
                disjunctiveIndices.Clear();
                filteredDisjunctiveIndices.Clear();
                foreach (uint elem in preliminaryContext)
                {
                    if ((elem & DependBuilder.ContextSetFlag) == 0)
                    {
                        positionContext.Add(elem);
                    }
                    else
                    {
                        disjunctiveIndices.Add(elem);
                    }
                }
                for (int j = 0; j < inputPositionGlyphs.Count; j++)
                {
                    if (j != seqIndex && inputPositionGlyphs[j].Population == 1)
                    {
                        positionContext.Add(inputPositionGlyphs[j].Min);
                    }
                }
                foreach (uint elem in disjunctiveIndices)
                {
                    Set? original = b.GetSetFromIndex(elem & 0x7FFFFFFF);
                    if (original is null)
                    {
                        continue;
                    }
                    if (!b.SpendBudget(1, 1 + (uint)original.PageCount + (uint)positionContext.PageCount))
                    {
                        return;
                    }
                    // A disjunction already met by a direct requirement needs nothing more.
                    if (!original.Intersects(positionContext))
                    {
                        filteredDisjunctiveIndices.Add(elem);
                    }
                }
                for (int j = 0; j < inputPositionGlyphs.Count; j++)
                {
                    Set pos = inputPositionGlyphs[j];
                    if (j == seqIndex || pos.Population <= 1)
                    {
                        continue;
                    }
                    if (!b.SpendBudget(1, 1 + (uint)pos.PageCount + (uint)positionContext.PageCount))
                    {
                        return;
                    }
                    if (!pos.Intersects(positionContext))
                    {
                        bool cachedSet = d.Format == ContextFormat.CoverageBasedContext || (d.Format == ContextFormat.ClassBasedContext && j != 0);
                        uint idx = cachedSet ? c.FindOrCreateCachedContextSet(pos) : b.FindOrCreateContextSet(pos);
                        if (idx == DependBuilder.Invalid)
                        {
                            return;
                        }
                        filteredDisjunctiveIndices.Add(DependBuilder.ContextSetFlag | idx);
                    }
                }
                positionContext.Union(filteredDisjunctiveIndices);
                contextSetIdx = positionContext.IsEmpty ? DependBuilder.Invalid : b.FindOrCreateContextSet(positionContext);
                if (!positionContext.IsEmpty && contextSetIdx == DependBuilder.Invalid)
                {
                    return;
                }
                c.ContextSetCache[key] = contextSetIdx;
            }

            // Each lookup of the rule sees the rule's own context, not a sibling lookup's.
            uint savedContextSetIndex = b.CurrentContextSetIndex;
            SubsetDependEdgeFlags savedEdgeFlags = b.CurrentEdgeFlags;
            bool nestedContextual = savedContextSetIndex != DependBuilder.Invalid;
            b.CurrentContextSetIndex = contextSetIdx;
            b.CurrentEdgeFlags = SubsetDependEdgeFlags.None;
            if (inputCount > 1)
            {
                b.CurrentEdgeFlags |= SubsetDependEdgeFlags.FromContextPosition;
            }
            if (nestedContextual)
            {
                b.CurrentEdgeFlags |= SubsetDependEdgeFlags.FromNestedContext;
            }

            bool hasPosGlyphs = false;
            if ((coveredSeqIndices & (UInt128.One << (int)seqIndex)) == 0)
            {
                hasPosGlyphs = true;
                posGlyphs.Clear();
                if (seqIndex == 0)
                {
                    switch (d.Format)
                    {
                        case ContextFormat.SimpleContext:
                            posGlyphs.Add(value);
                            break;
                        case ContextFormat.ClassBasedContext:
                            IntersectedGlyphs(t, d.Format, d.Input, c.ParentActiveGlyphs, value, posGlyphs, classCache);
                            break;
                        case ContextFormat.CoverageBasedContext:
                            posGlyphs.SetFrom(c.ParentActiveGlyphs);
                            break;
                    }
                }
                else
                {
                    IntersectedGlyphs(t, d.Format, d.Input, c.Glyphs, Val(t, input + (int)((seqIndex - 1) * d.V), d.V), posGlyphs, classCache);
                }
            }
            coveredSeqIndices |= UInt128.One << (int)seqIndex;
            if (hasPosGlyphs)
            {
                uint activeIdx = DependBuilder.Invalid;
                if (d.Format == ContextFormat.SimpleContext)
                {
                    uint glyph = seqIndex != 0 ? posGlyphs.Min : value;
                    if (glyph < DependContext.SingleGlyphActiveFlag)
                    {
                        activeIdx = glyph | DependContext.SingleGlyphActiveFlag;
                    }
                }
                c.PushCurActiveGlyphs(activeIdx).SetFrom(posGlyphs);
            }
            else
            {
                c.PushRootActiveGlyphs();
            }
            uint endIndex = (uint)inputCount;
            if (d.Format == ContextFormat.CoverageBasedContext)
            {
                endIndex++;
            }
            c.Recurse(R.U16(t, records + (i * 4) + 2), ref coveredSeqIndices, seqIndex, endIndex);
            c.PopCurDoneGlyphs();
            b.CurrentContextSetIndex = savedContextSetIndex;
            b.CurrentEdgeFlags = savedEdgeFlags;
        }
    }
}
