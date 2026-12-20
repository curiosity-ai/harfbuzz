// Port of the closure, closure_lookups, intersects, collect_glyphs and may_have_non_1to1 dispatches of
// hb-ot-layout-gsubgpos.hh (hb_closure_context_t, hb_closure_lookups_context_t, hb_intersects_context_t,
// hb_collect_glyphs_context_t, hb_have_non_1to1_context_t and the Context/ChainContext formats), of the
// GSUB subtables (OT/Layout/GSUB/*.hh), the GPOS subtables' intersects/collect_glyphs (OT/Layout/GPOS/*.hh),
// the Coverage/ClassDef set operations of hb-ot-layout-common.hh and OT/Layout/Common/*, and the entry points
// of hb-ot-layout.cc (hb_ot_layout_lookup(s)_substitute_closure, hb_ot_layout_lookup_collect_glyphs,
// hb_ot_layout_collect_features/_lookups, GSUBGPOS::closure_lookups, feature_variation_collect_lookups).
// Only the 16-bit (SmallTypes) subtable formats are visited; the beyond-64k formats are not applied either.
namespace HarfBuzz.OT.Layout;

/// <summary>Set operations of Coverage tables (<c>OT::Layout::Common::Coverage</c>) at an absolute offset (0 = Null).</summary>
internal static class CoverageSet
{
    internal static uint BitStorage(uint v) => v == 0 ? 0 : 32 - (uint)System.Numerics.BitOperations.LeadingZeroCount(v);

    private static int Format(ReadOnlySpan<byte> t, int cov) => cov <= 0 ? 0 : R.U16(t, cov);

    /// <summary><c>get_record_count</c>: glyph or range records (what walking the table costs).</summary>
    public static uint RecordCount(ReadOnlySpan<byte> t, int cov) => Format(t, cov) is 1 or 2 ? R.U16(t, cov + 2) : 0u;

    /// <summary><c>get_population</c>.</summary>
    public static uint Population(ReadOnlySpan<byte> t, int cov)
    {
        switch (Format(t, cov))
        {
            case 1:
                return R.U16(t, cov + 2);
            case 2:
            {
                ulong ret = 0;
                int n = R.U16(t, cov + 2);
                for (int i = 0; i < n; i++)
                {
                    int rec = cov + 4 + (i * 6);
                    uint first = R.U16(t, rec), last = R.U16(t, rec + 2);
                    ret += last < first ? 0 : last - first + 1;
                }
                return ret > uint.MaxValue ? uint.MaxValue : (uint)ret;
            }
            default:
                return 0;
        }
    }

    /// <summary>The glyphs in iteration order (<c>Coverage::iter_t</c>: a broken format 2 table stops early).</summary>
    public static void Iterate(ReadOnlySpan<byte> t, int cov, List<uint> glyphs)
    {
        glyphs.Clear();
        switch (Format(t, cov))
        {
            case 1:
            {
                int n = R.U16(t, cov + 2);
                for (int i = 0; i < n; i++)
                {
                    glyphs.Add(R.U16(t, cov + 4 + (i * 2)));
                }
                return;
            }
            case 2:
            {
                int n = R.U16(t, cov + 2);
                if (n == 0)
                {
                    return;
                }
                int i = 0;
                uint coverage = 0;
                uint j = R.U16(t, cov + 4);
                if (j > R.U16(t, cov + 6))
                {
                    return;
                }
                while (i < n)
                {
                    glyphs.Add(j);
                    int rec = cov + 4 + (i * 6);
                    if (j >= R.U16(t, rec + 2))
                    {
                        i++;
                        if (i < n)
                        {
                            uint old = coverage;
                            rec = cov + 4 + (i * 6);
                            j = R.U16(t, rec);
                            coverage = R.U16(t, rec + 4);
                            if (coverage != old + 1)
                            {
                                return;
                            }
                        }
                        continue;
                    }
                    coverage++;
                    j++;
                }
                return;
            }
            default:
                return;
        }
    }

    /// <summary><c>Coverage::intersects</c>.</summary>
    public static bool Intersects(ReadOnlySpan<byte> t, int cov, Set glyphs)
    {
        int format = Format(t, cov);
        if (format is not (1 or 2))
        {
            return false;
        }
        uint n = R.U16(t, cov + 2);
        if (n > unchecked(glyphs.Population * BitStorage(n)))
        {
            foreach (uint g in glyphs)
            {
                if (Coverage.Get(t, cov, g) != Coverage.NotCovered)
                {
                    return true;
                }
            }
            return false;
        }
        for (int i = 0; i < n; i++)
        {
            if (format == 1)
            {
                if (glyphs.Has(R.U16(t, cov + 4 + (i * 2))))
                {
                    return true;
                }
            }
            else
            {
                int rec = cov + 4 + (i * 6);
                if (glyphs.Intersects(R.U16(t, rec), R.U16(t, rec + 2)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary><c>Coverage::intersect_set</c>: adds the covered glyphs of <paramref name="glyphs"/> to <paramref name="output"/>.</summary>
    public static void IntersectSet(ReadOnlySpan<byte> t, int cov, Set glyphs, Set output)
    {
        int format = Format(t, cov);
        if (format is not (1 or 2))
        {
            return;
        }
        uint n = R.U16(t, cov + 2);
        if (n > unchecked(glyphs.Population * BitStorage(n)))
        {
            foreach (uint g in glyphs)
            {
                if (Coverage.Get(t, cov, g) != Coverage.NotCovered)
                {
                    output.Add(g);
                }
            }
            return;
        }
        if (format == 1)
        {
            for (int i = 0; i < n; i++)
            {
                uint g = R.U16(t, cov + 4 + (i * 2));
                if (glyphs.Has(g))
                {
                    output.Add(g);
                }
            }
            return;
        }
        // Break out of the loop for overlapping, broken, tables.
        uint last = 0;
        for (int i = 0; i < n; i++)
        {
            int rec = cov + 4 + (i * 6);
            uint first = R.U16(t, rec);
            if (first < last)
            {
                break;
            }
            last = R.U16(t, rec + 2);
            uint g = first - 1;
            while (glyphs.Next(ref g) && g <= last)
            {
                output.Add(g);
            }
        }
    }

    /// <summary><c>Coverage::collect_coverage</c>; false when the table looks broken (unsorted, reversed range).</summary>
    public static bool Collect(ReadOnlySpan<byte> t, int cov, Set? glyphs)
    {
        if (glyphs is null)
        {
            return true;
        }
        switch (Format(t, cov))
        {
            case 1:
            {
                int n = R.U16(t, cov + 2);
                uint lastG = n > 0 ? R.U16(t, cov + 4) : 0u;
                for (int i = 0; i < n; i++)
                {
                    uint g = R.U16(t, cov + 4 + (i * 2));
                    if (g < lastG)
                    {
                        return false;
                    }
                    lastG = g;
                    glyphs.Add(g);
                }
                return true;
            }
            case 2:
            {
                int n = R.U16(t, cov + 2);
                for (int i = 0; i < n; i++)
                {
                    int rec = cov + 4 + (i * 6);
                    if (!glyphs.AddRange(R.U16(t, rec), R.U16(t, rec + 2)))
                    {
                        return false;
                    }
                }
                return true;
            }
            default:
                return true;
        }
    }
}

/// <summary>Set operations of ClassDef tables (<c>OT::ClassDef</c>) at an absolute offset (0 = Null).</summary>
internal static class ClassDefSet
{
    private static int Format(ReadOnlySpan<byte> t, int cd) => cd <= 0 ? 0 : R.U16(t, cd);

    /// <summary><c>get_record_count</c>.</summary>
    public static uint RecordCount(ReadOnlySpan<byte> t, int cd) => Format(t, cd) switch
    {
        1 => R.U16(t, cd + 4),
        2 => R.U16(t, cd + 2),
        _ => 0,
    };

    /// <summary><c>ClassDef::collect_coverage</c>: the glyphs of nonzero classes (format 1 as HarfBuzz, one past each run).</summary>
    public static bool CollectCoverage(ReadOnlySpan<byte> t, int cd, Set? glyphs)
    {
        if (glyphs is null)
        {
            return true;
        }
        switch (Format(t, cd))
        {
            case 1:
            {
                uint startGlyph = R.U16(t, cd + 2);
                uint count = R.U16(t, cd + 4);
                uint start = 0;
                for (uint i = 0; i < count; i++)
                {
                    if (R.U16(t, cd + 6 + (int)(i * 2)) != 0)
                    {
                        continue;
                    }
                    if (start != i && !glyphs.AddRange(startGlyph + start, startGlyph + i))
                    {
                        return false;
                    }
                    start = i + 1;
                }
                if (start != count && !glyphs.AddRange(startGlyph + start, startGlyph + count))
                {
                    return false;
                }
                return true;
            }
            case 2:
            {
                int n = R.U16(t, cd + 2);
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (R.U16(t, rec + 4) != 0 && !glyphs.AddRange(R.U16(t, rec), R.U16(t, rec + 2)))
                    {
                        return false;
                    }
                }
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary><c>ClassDef::collect_class</c>.</summary>
    public static bool CollectClass(ReadOnlySpan<byte> t, int cd, Set? glyphs, uint klass)
    {
        if (glyphs is null)
        {
            return true;
        }
        switch (Format(t, cd))
        {
            case 1:
            {
                uint startGlyph = R.U16(t, cd + 2);
                int count = R.U16(t, cd + 4);
                for (int i = 0; i < count; i++)
                {
                    if (R.U16(t, cd + 6 + (i * 2)) == klass)
                    {
                        glyphs.Add(startGlyph + (uint)i);
                    }
                }
                return true;
            }
            case 2:
            {
                int n = R.U16(t, cd + 2);
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (R.U16(t, rec + 4) == klass && !glyphs.AddRange(R.U16(t, rec), R.U16(t, rec + 2)))
                    {
                        return false;
                    }
                }
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary><c>ClassDef::collect_classes</c>: the glyphs of every class in <paramref name="klasses"/>, in one walk.</summary>
    public static bool CollectClasses(ReadOnlySpan<byte> t, int cd, Set? glyphs, Set klasses)
    {
        if (glyphs is null)
        {
            return true;
        }
        switch (Format(t, cd))
        {
            case 1:
            {
                uint startGlyph = R.U16(t, cd + 2);
                int count = R.U16(t, cd + 4);
                for (int i = 0; i < count; i++)
                {
                    if (klasses.Has(R.U16(t, cd + 6 + (i * 2))))
                    {
                        glyphs.Add(startGlyph + (uint)i);
                    }
                }
                return true;
            }
            case 2:
            {
                int n = R.U16(t, cd + 2);
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (klasses.Has(R.U16(t, rec + 4)) && !glyphs.AddRange(R.U16(t, rec), R.U16(t, rec + 2)))
                    {
                        return false;
                    }
                }
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary><c>ClassDef::intersects</c>: some glyph of <paramref name="glyphs"/> has a nonzero class.</summary>
    public static bool Intersects(ReadOnlySpan<byte> t, int cd, Set glyphs)
    {
        switch (Format(t, cd))
        {
            case 1:
            {
                uint start = R.U16(t, cd + 2);
                uint end = start + R.U16(t, cd + 4);
                for (uint g = start - 1; glyphs.Next(ref g) && g < end;)
                {
                    if (R.U16(t, cd + 6 + (int)((g - start) * 2)) != 0)
                    {
                        return true;
                    }
                }
                return false;
            }
            case 2:
            {
                uint n = R.U16(t, cd + 2);
                if (n > unchecked(glyphs.Population * CoverageSet.BitStorage(n)))
                {
                    foreach (uint g in glyphs)
                    {
                        if (ClassDef.Get(t, cd, g) != 0)
                        {
                            return true;
                        }
                    }
                    return false;
                }
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (glyphs.Intersects(R.U16(t, rec), R.U16(t, rec + 2)) && R.U16(t, rec + 4) != 0)
                    {
                        return true;
                    }
                }
                return false;
            }
            default:
                return false;
        }
    }

    /// <summary><c>ClassDef::intersects_class</c>.</summary>
    public static bool IntersectsClass(ReadOnlySpan<byte> t, int cd, Set glyphs, uint klass)
    {
        switch (Format(t, cd))
        {
            case 1:
            {
                uint startGlyph = R.U16(t, cd + 2);
                uint count = R.U16(t, cd + 4);
                if (klass == 0)
                {
                    uint g = Set.Invalid;
                    if (!glyphs.Next(ref g))
                    {
                        return false;
                    }
                    if (g < startGlyph)
                    {
                        return true;
                    }
                    g = startGlyph + count - 1;
                    if (glyphs.Next(ref g))
                    {
                        return true;
                    }
                }
                for (uint i = 0; i < count; i++)
                {
                    if (R.U16(t, cd + 6 + (int)(i * 2)) == klass && glyphs.Has(startGlyph + i))
                    {
                        return true;
                    }
                }
                return false;
            }
            case 2:
            {
                int n = R.U16(t, cd + 2);
                if (klass == 0)
                {
                    if (n == 0)
                    {
                        return !glyphs.IsEmpty;
                    }
                    uint g = Set.Invalid, last = Set.Invalid;
                    for (int i = 0; i < n; i++)
                    {
                        int rec = cd + 4 + (i * 6);
                        uint first = R.U16(t, rec);
                        if (first != unchecked(last + 1))
                        {
                            if (!glyphs.Next(ref g))
                            {
                                break;
                            }
                            if (g < first)
                            {
                                return true;
                            }
                        }
                        g = last = R.U16(t, rec + 2);
                    }
                    if (g != Set.Invalid && glyphs.Next(ref g))
                    {
                        return true;
                    }
                }
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (R.U16(t, rec + 4) == klass && glyphs.Intersects(R.U16(t, rec), R.U16(t, rec + 2)))
                    {
                        return true;
                    }
                }
                return false;
            }
            default:
                return false;
        }
    }

    /// <summary><c>ClassDef::intersected_class_glyphs</c>: the glyphs of <paramref name="glyphs"/> in class <paramref name="klass"/>.</summary>
    public static void IntersectedClassGlyphs(ReadOnlySpan<byte> t, int cd, Set glyphs, uint klass, Set output)
    {
        switch (Format(t, cd))
        {
            case 1:
            {
                uint startGlyph = R.U16(t, cd + 2);
                uint count = R.U16(t, cd + 4);
                if (klass == 0)
                {
                    for (uint g = Set.Invalid; glyphs.Next(ref g) && g < startGlyph;)
                    {
                        output.Add(g);
                    }
                    for (uint g = startGlyph + count - 1; glyphs.Next(ref g);)
                    {
                        output.Add(g);
                    }
                    return;
                }
                for (uint i = 0; i < count; i++)
                {
                    if (R.U16(t, cd + 6 + (int)(i * 2)) == klass && glyphs.Has(startGlyph + i))
                    {
                        output.Add(startGlyph + i);
                    }
                }
                return;
            }
            case 2:
            {
                uint n = R.U16(t, cd + 2);
                if (klass == 0)
                {
                    uint g = Set.Invalid;
                    for (int i = 0; i < n; i++)
                    {
                        int rec = cd + 4 + (i * 6);
                        if (!glyphs.Next(ref g))
                        {
                            return;
                        }
                        uint first = R.U16(t, rec);
                        while (g < first)
                        {
                            output.Add(g);
                            if (!glyphs.Next(ref g))
                            {
                                return;
                            }
                        }
                        g = R.U16(t, rec + 2);
                    }
                    while (glyphs.Next(ref g))
                    {
                        output.Add(g);
                    }
                    return;
                }
                if (n > unchecked(glyphs.Population * CoverageSet.BitStorage(n)))
                {
                    foreach (uint g in glyphs)
                    {
                        if (ClassDef.Get(t, cd, g) == klass)
                        {
                            output.Add(g);
                        }
                    }
                    return;
                }
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (R.U16(t, rec + 4) != klass)
                    {
                        continue;
                    }
                    uint end = (uint)R.U16(t, rec + 2) + 1;
                    for (uint g = (uint)R.U16(t, rec) - 1; glyphs.Next(ref g) && g < end;)
                    {
                        output.Add(g);
                    }
                }
                return;
            }
            default:
                return;
        }
    }

    /// <summary><c>ClassDef::intersected_classes</c>: the classes of the glyphs of <paramref name="glyphs"/>.</summary>
    public static void IntersectedClasses(ReadOnlySpan<byte> t, int cd, Set glyphs, Set output)
    {
        switch (Format(t, cd))
        {
            case 1:
            {
                if (glyphs.IsEmpty)
                {
                    return;
                }
                uint startGlyph = R.U16(t, cd + 2);
                int count = R.U16(t, cd + 4);
                if (count == 0)
                {
                    output.Add(0);
                    return;
                }
                uint endGlyph = startGlyph + (uint)count - 1;
                if (glyphs.Min < startGlyph || glyphs.Max > endGlyph)
                {
                    output.Add(0);
                }
                for (int i = 0; i < count; i++)
                {
                    if (glyphs.Has(startGlyph + (uint)i))
                    {
                        output.Add(R.U16(t, cd + 6 + (i * 2)));
                    }
                }
                return;
            }
            case 2:
            {
                if (glyphs.IsEmpty)
                {
                    return;
                }
                int n = R.U16(t, cd + 2);
                if (n == 0)
                {
                    output.Add(0);
                    return;
                }
                uint g = Set.Invalid;
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (!glyphs.Next(ref g))
                    {
                        break;
                    }
                    if (g < R.U16(t, rec))
                    {
                        output.Add(0);
                        break;
                    }
                    g = R.U16(t, rec + 2);
                }
                if (g != Set.Invalid && glyphs.Next(ref g))
                {
                    output.Add(0);
                }
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 4 + (i * 6);
                    if (glyphs.Intersects(R.U16(t, rec), R.U16(t, rec + 2)))
                    {
                        output.Add(R.U16(t, rec + 4));
                    }
                }
                return;
            }
            default:
                return;
        }
    }
}

/// <summary>How a contextual rule names its glyphs (<c>ContextFormat</c>).</summary>
internal enum ContextFormat : byte
{
    SimpleContext,
    ClassBasedContext,
    CoverageBasedContext,
}

/// <summary>The data a contextual rule's values are read against (<c>ContextClosureLookupContext</c>).</summary>
internal readonly struct ContextData(ContextFormat format, int backtrack, int input, int lookahead, Set? backtrackCache, Set? inputCache, Set? lookaheadCache)
{
    public readonly ContextFormat Format = format;

    /// <summary>ClassDef offsets (class format) or the subtable offset (coverage format) per sequence part.</summary>
    public readonly int Backtrack = backtrack, Input = input, Lookahead = lookahead;

    /// <summary>The <c>intersected_classes</c> of the glyphs per part (class format).</summary>
    public readonly Set? BacktrackCache = backtrackCache, InputCache = inputCache, LookaheadCache = lookaheadCache;
}

/// <summary>The GSUB/GPOS lookup walks other than application: closure, lookup closure, intersection and glyph collection.</summary>
internal static class LayoutClosure
{
    public const int MaxNestingLevel = 64;
    public const int MaxLookupVisitCount = 35000;
    public const int ClosureMaxStages = 16;
    public const long BudgetLayoutClosure = 1L << 28;
    public const int MaxScripts = 500;
    public const int MaxLangSys = 2000;
    public const int MaxFeatureIndices = 8000;

    internal static int Off16(ReadOnlySpan<byte> t, int b, int at)
    {
        if (b <= 0)
        {
            return 0;
        }
        int o = R.U16(t, b + at);
        return o == 0 ? 0 : b + o;
    }

    /// <summary>An Offset16 stored at absolute <paramref name="pos"/>, relative to <paramref name="b"/>.</summary>
    internal static int OffAt(ReadOnlySpan<byte> t, int b, int pos) => Off16(t, b, pos - b);

    private static bool IsContext(bool gsub, int type) => gsub ? type == 5 : type == 7;

    private static bool IsChain(bool gsub, int type) => gsub ? type == 6 : type == 8;

    // ---- Glyph closure (hb_closure_context_t).

    internal sealed class ClosureContext
    {
        public readonly GsubGpos Table;
        public readonly Set Glyphs;
        public readonly uint NumGlyphs;
        public readonly List<Set> ActiveStack = [];
        public int NestingLevelLeft = MaxNestingLevel;
        public long Budget = BudgetLayoutClosure;
        public int LookupCount;
        private readonly Set _output = new();
        private readonly Dictionary<int, uint> _doneCount = [];
        private readonly Dictionary<int, Set> _doneSet = [];

        public ClosureContext(Face face, GsubGpos table, Set glyphs)
        {
            Table = table;
            Glyphs = glyphs;
            NumGlyphs = (uint)face.GlyphCount;
        }

        public bool SpendBudget(uint cost, uint mult = 1)
        {
            Budget -= (long)cost * mult;
            return Budget >= 0;
        }

        public bool LookupLimitExceeded => LookupCount > MaxLookupVisitCount || Budget < 0;

        public void AddOutput(uint g)
        {
            if (g < NumGlyphs)
            {
                _output.Add(g);
            }
        }

        public Set Output => _output;

        public void Flush()
        {
            Glyphs.Union(_output);
            _output.Clear();
            ActiveStack.Clear();
        }

        public Set ParentActiveGlyphs => ActiveStack.Count == 0 ? Glyphs : ActiveStack[^1];

        public Set PreviousParentActiveGlyphs => ActiveStack.Count <= 1 ? Glyphs : ActiveStack[^2];

        public Set PushCurActiveGlyphs()
        {
            var s = new Set();
            ActiveStack.Add(s);
            return s;
        }

        public void PopCurDoneGlyphs()
        {
            if (ActiveStack.Count != 0)
            {
                ActiveStack.RemoveAt(ActiveStack.Count - 1);
            }
        }

        public bool SpendCoverages(ReadOnlySpan<byte> t, int b, int countAt, int first)
        {
            int n = R.U16(t, countAt);
            for (int i = 0; i < n; i++)
            {
                if (!SpendBudget(1, 1 + CoverageSet.RecordCount(t, Off16(t, b, first - b + (i * 2)))))
                {
                    return false;
                }
            }
            return true;
        }

        public bool ShouldVisitLookup(int lookupIndex)
        {
            if (LookupCount++ > MaxLookupVisitCount || Budget < 0)
            {
                return false;
            }
            return !IsLookupDone(lookupIndex);
        }

        private bool IsLookupDone(int lookupIndex)
        {
            uint pop = Glyphs.Population;
            if (pop == Map.Invalid)
            {
                pop--;
            }
            if (!_doneCount.TryGetValue(lookupIndex, out uint done) || done != pop)
            {
                _doneCount[lookupIndex] = pop;
                if (!_doneSet.TryGetValue(lookupIndex, out Set? s))
                {
                    _doneSet[lookupIndex] = s = new Set();
                }
                s.Clear();
            }
            Set covered = _doneSet[lookupIndex];
            if (ParentActiveGlyphs.IsSubset(covered))
            {
                return true;
            }
            if (!SpendBudget(128, (uint)ParentActiveGlyphs.PageCount))
            {
                return true;
            }
            covered.Union(ParentActiveGlyphs);
            return false;
        }

        /// <summary><c>hb_closure_context_t::recurse</c> into <c>SubstLookup::dispatch_closure_recurse_func</c>.</summary>
        public void Recurse(int lookupIndex, Set coveredSeqIndices, uint seqIndex, uint endIndex)
        {
            if (NestingLevelLeft == 0)
            {
                return;
            }
            NestingLevelLeft--;
            if (ShouldVisitLookup(lookupIndex))
            {
                if (LookupMayHaveNon1To1(Table, lookupIndex))
                {
                    coveredSeqIndices.AddRange(seqIndex, endIndex);
                }
                DispatchClosure(this, lookupIndex);
            }
            NestingLevelLeft++;
        }
    }

    /// <summary><c>SubstLookup::closure</c>: one top-level lookup visit, flushed into the glyph set.</summary>
    public static void LookupClosure(ClosureContext c, int lookupIndex)
    {
        if (!c.ShouldVisitLookup(lookupIndex))
        {
            return;
        }
        DispatchClosure(c, lookupIndex);
        c.Flush();
    }

    private static void DispatchClosure(ClosureContext c, int lookupIndex)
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
            if (sub == 0)
            {
                continue;
            }
            // hb_closure_context_t::dispatch: every subtable visit walks its coverage at least once.
            int cov = SubtableCoverage(t, true, l.SubtableTypes[i], sub);
            if (cov < -1 || !c.SpendBudget(1, 1 + CoverageSet.RecordCount(t, cov)))
            {
                continue;
            }
            SubtableClosure(c, t, l.SubtableTypes[i], sub);
        }
    }

    /// <summary>
    /// <c>get_coverage ()</c> of a leaf subtable (absolute offset, 0 for Null); -2 for a format that
    /// is not visited (unknown or beyond-64k).
    /// </summary>
    internal static int SubtableCoverage(ReadOnlySpan<byte> t, bool gsub, int type, int sub)
    {
        int format = R.U16(t, sub);
        bool context = IsContext(gsub, type), chain = IsChain(gsub, type);
        if (context)
        {
            return format switch
            {
                1 or 2 => Off16(t, sub, 2),
                3 => Off16(t, sub, 6),
                _ => -2,
            };
        }
        if (chain)
        {
            switch (format)
            {
                case 1 or 2:
                    return Off16(t, sub, 2);
                case 3:
                {
                    int input = sub + 4 + (R.U16(t, sub + 2) * 2);
                    return R.U16(t, input) == 0 ? 0 : Off16(t, sub, input + 2 - sub);
                }
                default:
                    return -2;
            }
        }
        if (gsub)
        {
            return (type == 1 ? format is 1 or 2 : format == 1) && type is >= 1 and <= 8 ? Off16(t, sub, 2) : -2;
        }
        return type switch
        {
            1 => format is 1 or 2 ? Off16(t, sub, 2) : -2,
            2 => format is 1 or 2 ? Off16(t, sub, 2) : -2,
            3 or 4 or 5 or 6 => format == 1 ? Off16(t, sub, 2) : -2,
            _ => -2,
        };
    }

    private static void SubtableClosure(ClosureContext c, ReadOnlySpan<byte> t, int type, int sub)
    {
        int format = R.U16(t, sub);
        switch (type)
        {
            case 1:
                if (format == 1)
                {
                    SingleSubstClosure(c, t, Off16(t, sub, 2), R.U16(t, sub + 4), 0xFFFF);
                }
                else if (format == 2)
                {
                    ArrayClosure(c, t, sub, sub + 4, static (c, t, sub, i) => c.AddOutput(R.U16(t, sub + 6 + (i * 2))));
                }
                break;
            case 2 when format == 1:
                // MultipleSubstFormat1 → Sequence::closure.
                ArrayClosure(c, t, sub, sub + 4, static (c, t, sub, i) => GlyphArrayClosure(c, t, Off16(t, sub, 6 + (i * 2))));
                break;
            case 3 when format == 1:
                ArrayClosure(c, t, sub, sub + 4, static (c, t, sub, i) => GlyphArrayClosure(c, t, Off16(t, sub, 6 + (i * 2))));
                break;
            case 4 when format == 1:
                ArrayClosure(c, t, sub, sub + 4, static (c, t, sub, i) => LigatureSetClosure(c, t, Off16(t, sub, 6 + (i * 2))));
                break;
            case 5:
                ContextClosure(c, t, sub, format);
                break;
            case 6:
                ChainContextClosure(c, t, sub, format);
                break;
            case 8 when format == 1:
                ReverseChainClosure(c, t, sub);
                break;
            default:
                break;
        }
    }

    private static void SingleSubstClosure(ClosureContext c, ReadOnlySpan<byte> t, int cov, uint d, uint mask)
    {
        // Help fuzzer avoid this function as much.
        if (CoverageSet.Population(t, cov) >= mask)
        {
            return;
        }
        var intersection = new Set();
        CoverageSet.IntersectSet(t, cov, c.ParentActiveGlyphs, intersection);
        // Refuse to close over a lookup that maps a glyph range to an overlapping range.
        uint minBefore = intersection.Min, maxBefore = intersection.Max;
        uint minAfter = (minBefore + d) & mask, maxAfter = (maxBefore + d) & mask;
        if (intersection.Population == unchecked(maxBefore - minBefore + 1) &&
            ((minBefore <= minAfter && minAfter <= maxBefore) || (minBefore <= maxAfter && maxAfter <= maxBefore)))
        {
            return;
        }
        if (!c.SpendBudget(1, intersection.Population))
        {
            return;
        }
        foreach (uint g in intersection)
        {
            c.AddOutput((g + d) & mask);
        }
    }

    private delegate void ArrayItemClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int index);

    /// <summary>
    /// The shared shape of Single format 2, Multiple, Alternate and Ligature closure: visit the array item of
    /// each active glyph, by glyph when the array is much larger than the active set, else by coverage.
    /// </summary>
    private static void ArrayClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int countAt, ArrayItemClosure item)
    {
        int cov = Off16(t, sub, 2);
        Set glyphSet = c.ParentActiveGlyphs;
        uint len = R.U16(t, countAt);
        if (len > unchecked(glyphSet.Population * 4))
        {
            if (!c.SpendBudget(1, glyphSet.Population))
            {
                return;
            }
            foreach (uint g in glyphSet)
            {
                int i = Coverage.Get(t, cov, g);
                if (i == Coverage.NotCovered || (uint)i >= len)
                {
                    continue;
                }
                item(c, t, sub, i);
            }
            return;
        }
        if (!c.SpendBudget(1, len))
        {
            return;
        }
        var glyphs = new List<uint>();
        CoverageSet.Iterate(t, cov, glyphs);
        for (int i = 0; i < glyphs.Count && i < len; i++)
        {
            if (glyphSet.Has(glyphs[i]))
            {
                item(c, t, sub, i);
            }
        }
    }

    /// <summary><c>Sequence::closure</c> / <c>AlternateSet::closure</c>.</summary>
    private static void GlyphArrayClosure(ClosureContext c, ReadOnlySpan<byte> t, int arr)
    {
        uint n = arr == 0 ? 0u : R.U16(t, arr);
        if (!c.SpendBudget(1, n))
        {
            return;
        }
        for (int k = 0; k < n; k++)
        {
            c.AddOutput(R.U16(t, arr + 2 + (k * 2)));
        }
    }

    private static void LigatureSetClosure(ClosureContext c, ReadOnlySpan<byte> t, int set)
    {
        uint n = set == 0 ? 0u : R.U16(t, set);
        if (!c.SpendBudget(1, n))
        {
            return;
        }
        for (int k = 0; k < n; k++)
        {
            int lig = Off16(t, set, 2 + (k * 2));
            uint compCount = lig == 0 ? 0u : R.U16(t, lig + 2);
            if (!c.SpendBudget(1, compCount))
            {
                return;
            }
            if (!LigatureIntersects(t, lig, c.Glyphs))
            {
                continue;
            }
            c.AddOutput(lig == 0 ? 0u : R.U16(t, lig));
        }
    }

    /// <summary><c>Ligature::intersects</c>: every component (after the first) is in the set.</summary>
    private static bool LigatureIntersects(ReadOnlySpan<byte> t, int lig, Set glyphs)
    {
        int n = lig == 0 ? 0 : R.U16(t, lig + 2);
        for (int k = 1; k < n; k++)
        {
            if (!glyphs.Has(R.U16(t, lig + 4 + ((k - 1) * 2))))
            {
                return false;
            }
        }
        return true;
    }

    private static void ReverseChainClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub)
    {
        int backtrack = sub + 4;
        int lookahead = backtrack + 2 + (R.U16(t, backtrack) * 2);
        int substitute = lookahead + 2 + (R.U16(t, lookahead) * 2);
        if (!c.SpendCoverages(t, sub, backtrack, backtrack + 2) || !c.SpendCoverages(t, sub, lookahead, lookahead + 2))
        {
            return;
        }
        if (!SubtableIntersects(t, true, 8, sub, c.Glyphs))
        {
            return;
        }
        int cov = Off16(t, sub, 2);
        Set glyphSet = c.ParentActiveGlyphs;
        uint len = R.U16(t, substitute);
        if (len > unchecked(glyphSet.Population * 4))
        {
            if (!c.SpendBudget(1, glyphSet.Population))
            {
                return;
            }
            foreach (uint g in glyphSet)
            {
                int i = Coverage.Get(t, cov, g);
                if (i == Coverage.NotCovered || (uint)i >= len)
                {
                    continue;
                }
                c.AddOutput(R.U16(t, substitute + 2 + (i * 2)));
            }
            return;
        }
        if (!c.SpendBudget(1, len))
        {
            return;
        }
        var glyphs = new List<uint>();
        CoverageSet.Iterate(t, cov, glyphs);
        for (int i = 0; i < glyphs.Count && i < len; i++)
        {
            if (glyphSet.Has(glyphs[i]))
            {
                c.AddOutput(R.U16(t, substitute + 2 + (i * 2)));
            }
        }
    }

    // ---- Contextual rules: shared intersects/closure helpers.

    /// <summary>The <c>intersects_func</c> for one value of a rule part.</summary>
    private static bool ValueIntersects(ReadOnlySpan<byte> t, ContextFormat format, int data, Set? cache, Set glyphs, uint value) => format switch
    {
        ContextFormat.SimpleContext => glyphs.Has(value),
        ContextFormat.ClassBasedContext => cache!.Has(value),
        ContextFormat.CoverageBasedContext => CoverageSet.Intersects(t, value == 0 ? 0 : data + (int)value, glyphs),
    };

    /// <summary><c>array_is_subset_of</c> over <paramref name="count"/> u16 values at <paramref name="values"/>.</summary>
    private static bool ArrayIsSubsetOf(ReadOnlySpan<byte> t, Set glyphs, int count, int values, ContextFormat format, int data, Set? cache)
    {
        for (int i = 0; i < count; i++)
        {
            if (!ValueIntersects(t, format, data, cache, glyphs, R.U16(t, values + (i * 2))))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>chain_context_intersects</c> (and <c>context_intersects</c> with empty backtrack and lookahead).</summary>
    private static bool ChainIntersects(ReadOnlySpan<byte> t, Set glyphs, int btCount, int bt, int inputCount, int input, int laCount, int la, in ContextData d)
    {
        bool btOk = ArrayIsSubsetOf(t, glyphs, btCount, bt, d.Format, d.Backtrack, d.BacktrackCache);
        bool inOk = ArrayIsSubsetOf(t, glyphs, inputCount > 0 ? inputCount - 1 : 0, input, d.Format, d.Input, d.InputCache);
        bool laOk = ArrayIsSubsetOf(t, glyphs, laCount, la, d.Format, d.Lookahead, d.LookaheadCache);
        return btOk && inOk && laOk;
    }

    /// <summary>The <c>intersected_glyphs_func</c> of a value of the input sequence.</summary>
    private static void IntersectedGlyphs(ReadOnlySpan<byte> t, ContextFormat format, int data, Set glyphs, uint value, Set output, Dictionary<uint, Set>? classCache)
    {
        switch (format)
        {
            case ContextFormat.SimpleContext:
                output.Add(value);
                break;
            case ContextFormat.ClassBasedContext:
                if (classCache!.TryGetValue(value, out Set? cached))
                {
                    output.Union(cached);
                    return;
                }
                var v = new Set();
                ClassDefSet.IntersectedClassGlyphs(t, data, glyphs, value, v);
                output.Union(v);
                classCache[value] = v;
                break;
            case ContextFormat.CoverageBasedContext:
                CoverageSet.IntersectSet(t, value == 0 ? 0 : data + (int)value, glyphs, output);
                break;
        }
    }

    /// <summary><c>context_closure_recurse_lookups</c>.</summary>
    private static void ContextClosureRecurseLookups(ClosureContext c, ReadOnlySpan<byte> t, int inputCount, int input, int lookupCount, int records,
        uint value, ContextFormat format, int data, Dictionary<uint, Set>? classCache)
    {
        var coveredSeqIndices = new Set();
        var posGlyphs = new Set();
        for (int i = 0; i < lookupCount; i++)
        {
            uint seqIndex = R.U16(t, records + (i * 4));
            if (seqIndex >= inputCount)
            {
                continue;
            }
            bool hasPosGlyphs = false;
            if (!coveredSeqIndices.Has(seqIndex))
            {
                hasPosGlyphs = true;
                posGlyphs.Clear();
                if (seqIndex == 0)
                {
                    switch (format)
                    {
                        case ContextFormat.SimpleContext:
                            posGlyphs.Add(value);
                            break;
                        case ContextFormat.ClassBasedContext:
                            IntersectedGlyphs(t, format, data, c.ParentActiveGlyphs, value, posGlyphs, classCache);
                            break;
                        case ContextFormat.CoverageBasedContext:
                            posGlyphs.SetFrom(c.ParentActiveGlyphs);
                            break;
                    }
                }
                else
                {
                    IntersectedGlyphs(t, format, data, c.Glyphs, R.U16(t, input + (int)((seqIndex - 1) * 2)), posGlyphs, classCache);
                }
            }
            coveredSeqIndices.Add(seqIndex);
            if (!hasPosGlyphs)
            {
                // A previous lookup at this position may have produced new glyphs.
                if (!c.SpendBudget(1, c.Glyphs.Population) || !c.SpendBudget(2, c.Output.Population))
                {
                    return;
                }
            }
            Set cur = c.PushCurActiveGlyphs();
            if (hasPosGlyphs)
            {
                cur.SetFrom(posGlyphs);
            }
            else
            {
                cur.SetFrom(c.Glyphs);
                cur.Union(c.Output);
            }
            uint endIndex = (uint)inputCount;
            if (format == ContextFormat.CoverageBasedContext)
            {
                endIndex++;
            }
            c.Recurse(R.U16(t, records + (i * 4) + 2), coveredSeqIndices, seqIndex, endIndex);
            c.PopCurDoneGlyphs();
        }
    }

    /// <summary><c>chain_context_closure_lookup</c> (<c>context_closure_lookup</c> with no backtrack and lookahead).</summary>
    private static void ChainClosureLookup(ClosureContext c, ReadOnlySpan<byte> t, int btCount, int bt, int inputCount, int input, int laCount, int la,
        int lookupCount, int records, uint value, in ContextData d, Dictionary<uint, Set>? classCache)
    {
        if (!c.SpendBudget(1, (uint)(btCount + inputCount + laCount + lookupCount)))
        {
            return;
        }
        if (ChainIntersects(t, c.Glyphs, btCount, bt, inputCount, input, laCount, la, d))
        {
            ContextClosureRecurseLookups(c, t, inputCount, input, lookupCount, records, value, d.Format, d.Input, classCache);
        }
    }

    /// <summary>A Rule (or ChainRule) as offsets of its parts.</summary>
    private readonly struct RuleParts
    {
        public readonly int BtCount, Bt, InputCount, Input, LaCount, La, LookupCount, Records;

        public RuleParts(ReadOnlySpan<byte> t, int rule, bool chain)
        {
            if (rule == 0)
            {
                this = default;
                return;
            }
            if (!chain)
            {
                // Rule: glyphCount, seqLookupCount, input[glyphCount - 1], seqLookupRecords.
                InputCount = R.U16(t, rule);
                LookupCount = R.U16(t, rule + 2);
                Input = rule + 4;
                Records = Input + (Math.Max(InputCount - 1, 0) * 2);
                return;
            }
            BtCount = R.U16(t, rule);
            Bt = rule + 2;
            int i = Bt + (BtCount * 2);
            InputCount = R.U16(t, i);
            Input = i + 2;
            int l = Input + (Math.Max(InputCount - 1, 0) * 2);
            LaCount = R.U16(t, l);
            La = l + 2;
            int r = La + (LaCount * 2);
            LookupCount = R.U16(t, r);
            Records = r + 2;
        }
    }

    private static void RuleSetClosure(ClosureContext c, ReadOnlySpan<byte> t, int ruleSet, bool chain, uint value, in ContextData d, Dictionary<uint, Set>? classCache)
    {
        if (c.LookupLimitExceeded)
        {
            return;
        }
        uint n = ruleSet == 0 ? 0u : R.U16(t, ruleSet);
        if (!c.SpendBudget(1, n))
        {
            return;
        }
        for (int i = 0; i < n; i++)
        {
            if (c.LookupLimitExceeded)
            {
                return;
            }
            var r = new RuleParts(t, Off16(t, ruleSet, 2 + (i * 2)), chain);
            ChainClosureLookup(c, t, r.BtCount, r.Bt, r.InputCount, r.Input, r.LaCount, r.La, r.LookupCount, r.Records, value, d, classCache);
        }
    }

    private static void ContextClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int format)
    {
        switch (format)
        {
            case 1:
                Format1Closure(c, t, sub, chain: false);
                break;
            case 2:
            {
                int cov = Off16(t, sub, 2);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                int classDef = Off16(t, sub, 4);
                uint n = R.U16(t, sub + 6);
                if (!c.SpendBudget(1, n) || !c.SpendBudget(2, 1 + ClassDefSet.RecordCount(t, classDef)))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
                var cache = new Set();
                ClassDefSet.IntersectedClasses(t, classDef, c.Glyphs, cache);
                var d = new ContextData(ContextFormat.ClassBasedContext, 0, classDef, 0, null, cache, null);
                ClassRuleSetsClosure(c, t, sub, sub + 6, classDef, chain: false, d);
                c.PopCurDoneGlyphs();
                break;
            }
            case 3:
            {
                int cov = Off16(t, sub, 6);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                if (!c.SpendCoverages(t, sub, sub + 2, sub + 6))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
                int glyphCount = R.U16(t, sub + 2);
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null);
                ChainClosureLookup(c, t, 0, 0, glyphCount, sub + 8, 0, 0, R.U16(t, sub + 4), sub + 6 + (glyphCount * 2), 0, d, null);
                c.PopCurDoneGlyphs();
                break;
            }
            default:
                break;
        }
    }

    /// <summary>(Chain)ContextFormat1 closure: rule sets of the active coverage glyphs, by glyph value.</summary>
    private static void Format1Closure(ClosureContext c, ReadOnlySpan<byte> t, int sub, bool chain)
    {
        uint n = R.U16(t, sub + 4);
        if (!c.SpendBudget(1, n))
        {
            return;
        }
        int cov = Off16(t, sub, 2);
        Set cur = c.PushCurActiveGlyphs();
        CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
        var d = new ContextData(ContextFormat.SimpleContext, 0, 0, 0, null, null, null);
        if (n > unchecked(c.PreviousParentActiveGlyphs.Population * 4))
        {
            uint g = Set.Invalid;
            while (c.PreviousParentActiveGlyphs.Next(ref g))
            {
                int i = Coverage.Get(t, cov, g);
                if (i == Coverage.NotCovered || (uint)i >= n)
                {
                    continue;
                }
                RuleSetClosure(c, t, Off16(t, sub, 6 + (i * 2)), chain, g, d, null);
            }
            c.PopCurDoneGlyphs();
            return;
        }
        var glyphs = new List<uint>();
        CoverageSet.Iterate(t, cov, glyphs);
        for (int i = 0; i < glyphs.Count && i < n; i++)
        {
            if (c.PreviousParentActiveGlyphs.Has(glyphs[i]))
            {
                RuleSetClosure(c, t, Off16(t, sub, 6 + (i * 2)), chain, glyphs[i], d, null);
            }
        }
        c.PopCurDoneGlyphs();
    }

    /// <summary>(Chain)ContextFormat2 closure: the class rule sets of the active input classes.</summary>
    private static void ClassRuleSetsClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int countAt, int inputClassDef, bool chain, in ContextData d)
    {
        var classCache = new Dictionary<uint, Set>();
        var activeClasses = new Set();
        ClassDefSet.IntersectedClasses(t, inputClassDef, c.ParentActiveGlyphs, activeClasses);
        int n = R.U16(t, countAt);
        for (int i = 0; i < n; i++)
        {
            if (!activeClasses.Has((uint)i))
            {
                continue;
            }
            RuleSetClosure(c, t, OffAt(t, sub, countAt + 2 + (i * 2)), chain, (uint)i, d, classCache);
        }
    }

    private static void ChainContextClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int format)
    {
        switch (format)
        {
            case 1:
                Format1Closure(c, t, sub, chain: true);
                break;
            case 2:
            {
                int cov = Off16(t, sub, 2);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                int btCd = Off16(t, sub, 4), inCd = Off16(t, sub, 6), laCd = Off16(t, sub, 8);
                if (!c.SpendBudget(1, R.U16(t, sub + 10)) ||
                    !c.SpendBudget(1, 1 + ClassDefSet.RecordCount(t, btCd)) ||
                    !c.SpendBudget(2, 1 + ClassDefSet.RecordCount(t, inCd)) ||
                    !c.SpendBudget(1, 1 + ClassDefSet.RecordCount(t, laCd)))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
                var btCache = new Set();
                var inCache = new Set();
                var laCache = new Set();
                ClassDefSet.IntersectedClasses(t, btCd, c.Glyphs, btCache);
                ClassDefSet.IntersectedClasses(t, inCd, c.Glyphs, inCache);
                ClassDefSet.IntersectedClasses(t, laCd, c.Glyphs, laCache);
                var d = new ContextData(ContextFormat.ClassBasedContext, btCd, inCd, laCd, btCache, inCache, laCache);
                ClassRuleSetsClosure(c, t, sub, sub + 10, inCd, chain: true, d);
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
                if (!c.SpendCoverages(t, sub, p.Bt - 2, p.Bt) || !c.SpendCoverages(t, sub, p.Input - 2, p.Input) || !c.SpendCoverages(t, sub, p.La - 2, p.La))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null);
                ChainClosureLookup(c, t, p.BtCount, p.Bt, p.InputCount, p.Input + 2, p.LaCount, p.La, p.LookupCount, p.Records, 0, d, null);
                c.PopCurDoneGlyphs();
                break;
            }
            default:
                break;
        }
    }

    /// <summary>ChainContextFormat3 as offsets of its arrays (each count is the u16 before its array).</summary>
    private readonly struct ChainFormat3
    {
        public readonly int BtCount, Bt, InputCount, Input, LaCount, La, LookupCount, Records;

        public ChainFormat3(ReadOnlySpan<byte> t, int sub)
        {
            BtCount = R.U16(t, sub + 2);
            Bt = sub + 4;
            int i = Bt + (BtCount * 2);
            InputCount = R.U16(t, i);
            Input = i + 2;
            int l = Input + (InputCount * 2);
            LaCount = R.U16(t, l);
            La = l + 2;
            int r = La + (LaCount * 2);
            LookupCount = R.U16(t, r);
            Records = r + 2;
        }
    }

    // ---- Intersection (hb_intersects_context_t) and may_have_non_1to1.

    /// <summary><c>SubstLookup::intersects</c> / <c>PosLookup::intersects</c>: some subtable intersects the glyphs.</summary>
    public static bool LookupIntersects(GsubGpos table, int lookupIndex, Set glyphs)
    {
        LookupInfo? l = table.GetLookup(lookupIndex);
        if (l is null)
        {
            return false;
        }
        ReadOnlySpan<byte> t = table.Table;
        for (int i = 0; i < l.Subtables.Length; i++)
        {
            if (l.Subtables[i] != 0 && SubtableIntersects(t, table.IsGsub, l.SubtableTypes[i], l.Subtables[i], glyphs))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary><c>intersects (glyphs)</c> of a leaf subtable (extensions resolved) of GSUB or GPOS.</summary>
    public static bool SubtableIntersects(ReadOnlySpan<byte> t, bool gsub, int type, int sub, Set glyphs)
    {
        if (sub == 0)
        {
            return false;
        }
        int format = R.U16(t, sub);
        if (IsContext(gsub, type))
        {
            return ContextIntersects(t, sub, format, glyphs);
        }
        if (IsChain(gsub, type))
        {
            return ChainContextIntersects(t, sub, format, glyphs);
        }
        if (SubtableCoverage(t, gsub, type, sub) < -1)
        {
            return false;
        }
        int cov = Off16(t, sub, 2);
        if (gsub)
        {
            switch (type)
            {
                case 1 or 2 or 3:
                    return CoverageSet.Intersects(t, cov, glyphs);
                case 4:
                {
                    var cg = new List<uint>();
                    CoverageSet.Iterate(t, cov, cg);
                    int n = R.U16(t, sub + 4);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        if (!glyphs.Has(cg[i]))
                        {
                            continue;
                        }
                        int set = Off16(t, sub, 6 + (i * 2));
                        int m = set == 0 ? 0 : R.U16(t, set);
                        for (int k = 0; k < m; k++)
                        {
                            if (LigatureIntersects(t, Off16(t, set, 2 + (k * 2)), glyphs))
                            {
                                return true;
                            }
                        }
                    }
                    return false;
                }
                case 8:
                {
                    if (!CoverageSet.Intersects(t, cov, glyphs))
                    {
                        return false;
                    }
                    int backtrack = sub + 4;
                    int lookahead = backtrack + 2 + (R.U16(t, backtrack) * 2);
                    for (int i = 0, n = R.U16(t, backtrack); i < n; i++)
                    {
                        if (!CoverageSet.Intersects(t, Off16(t, sub, backtrack + 2 + (i * 2) - sub), glyphs))
                        {
                            return false;
                        }
                    }
                    for (int i = 0, n = R.U16(t, lookahead); i < n; i++)
                    {
                        if (!CoverageSet.Intersects(t, Off16(t, sub, lookahead + 2 + (i * 2) - sub), glyphs))
                        {
                            return false;
                        }
                    }
                    return true;
                }
                default:
                    return false;
            }
        }
        switch (type)
        {
            case 1 or 3:
                return CoverageSet.Intersects(t, cov, glyphs);
            case 2 when format == 1:
                return PairPosFormat1Intersects(t, sub, cov, glyphs);
            case 2:
                return CoverageSet.Intersects(t, cov, glyphs) && ClassDefSet.Intersects(t, Off16(t, sub, 10), glyphs);
            case 4 or 5 or 6:
                return CoverageSet.Intersects(t, cov, glyphs) && CoverageSet.Intersects(t, Off16(t, sub, 4), glyphs);
            default:
                return false;
        }
    }

    private static int ValueRecordSize(uint format) => System.Numerics.BitOperations.PopCount(format & 0xFF) * 2;

    private static bool PairPosFormat1Intersects(ReadOnlySpan<byte> t, int sub, int cov, Set glyphs)
    {
        uint n = R.U16(t, sub + 8);
        int recordSize = 2 + ValueRecordSize(R.U16(t, sub + 4)) + ValueRecordSize(R.U16(t, sub + 6));
        if (n > unchecked(glyphs.Population * CoverageSet.BitStorage(n)))
        {
            int next = 0;
            foreach (uint g in glyphs)
            {
                int i = Coverage.Get(t, cov, g);
                if (i == Coverage.NotCovered || i < next)
                {
                    continue;
                }
                next = i + 1;
                if ((uint)i < n && PairSetIntersects(t, Off16(t, sub, 10 + (i * 2)), recordSize, glyphs))
                {
                    return true;
                }
            }
            return false;
        }
        var cg = new List<uint>();
        CoverageSet.Iterate(t, cov, cg);
        for (int i = 0; i < cg.Count && i < n; i++)
        {
            if (glyphs.Has(cg[i]) && PairSetIntersects(t, Off16(t, sub, 10 + (i * 2)), recordSize, glyphs))
            {
                return true;
            }
        }
        return false;
    }

    private static bool PairSetIntersects(ReadOnlySpan<byte> t, int set, int recordSize, Set glyphs)
    {
        int n = set == 0 ? 0 : R.U16(t, set);
        for (int i = 0; i < n; i++)
        {
            if (glyphs.Has(R.U16(t, set + 2 + (i * recordSize))))
            {
                return true;
            }
        }
        return false;
    }

    private static bool RuleSetIntersects(ReadOnlySpan<byte> t, int ruleSet, bool chain, Set glyphs, in ContextData d)
    {
        int n = ruleSet == 0 ? 0 : R.U16(t, ruleSet);
        for (int i = 0; i < n; i++)
        {
            var r = new RuleParts(t, Off16(t, ruleSet, 2 + (i * 2)), chain);
            if (ChainIntersects(t, glyphs, r.BtCount, r.Bt, r.InputCount, r.Input, r.LaCount, r.La, d))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Format1Intersects(ReadOnlySpan<byte> t, int sub, bool chain, Set glyphs)
    {
        var d = new ContextData(ContextFormat.SimpleContext, 0, 0, 0, null, null, null);
        var cg = new List<uint>();
        CoverageSet.Iterate(t, Off16(t, sub, 2), cg);
        int n = R.U16(t, sub + 4);
        for (int i = 0; i < cg.Count && i < n; i++)
        {
            if (glyphs.Has(cg[i]) && RuleSetIntersects(t, Off16(t, sub, 6 + (i * 2)), chain, glyphs, d))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Format2Intersects(ReadOnlySpan<byte> t, int sub, int countAt, int inputClassDef, bool chain, Set glyphs, in ContextData d)
    {
        int cov = Off16(t, sub, 2);
        var retained = new Set();
        CoverageSet.IntersectSet(t, cov, glyphs, retained);
        var coverageGlyphClasses = new Set();
        ClassDefSet.IntersectedClasses(t, inputClassDef, retained, coverageGlyphClasses);
        int n = R.U16(t, countAt);
        for (int i = 0; i < n; i++)
        {
            if (coverageGlyphClasses.Has((uint)i) && RuleSetIntersects(t, OffAt(t, sub, countAt + 2 + (i * 2)), chain, glyphs, d))
            {
                return true;
            }
        }
        return false;
    }

    private static bool ContextIntersects(ReadOnlySpan<byte> t, int sub, int format, Set glyphs)
    {
        switch (format)
        {
            case 1:
                return Format1Intersects(t, sub, chain: false, glyphs);
            case 2:
            {
                if (!CoverageSet.Intersects(t, Off16(t, sub, 2), glyphs))
                {
                    return false;
                }
                int cd = Off16(t, sub, 4);
                var cache = new Set();
                ClassDefSet.IntersectedClasses(t, cd, glyphs, cache);
                return Format2Intersects(t, sub, sub + 6, cd, chain: false, glyphs, new ContextData(ContextFormat.ClassBasedContext, 0, cd, 0, null, cache, null));
            }
            case 3:
            {
                if (!CoverageSet.Intersects(t, Off16(t, sub, 6), glyphs))
                {
                    return false;
                }
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null);
                return ChainIntersects(t, glyphs, 0, 0, R.U16(t, sub + 2), sub + 8, 0, 0, d);
            }
            default:
                return false;
        }
    }

    private static bool ChainContextIntersects(ReadOnlySpan<byte> t, int sub, int format, Set glyphs)
    {
        switch (format)
        {
            case 1:
                return Format1Intersects(t, sub, chain: true, glyphs);
            case 2:
            {
                if (!CoverageSet.Intersects(t, Off16(t, sub, 2), glyphs))
                {
                    return false;
                }
                ContextData d = ChainClassData(t, sub, glyphs);
                return Format2Intersects(t, sub, sub + 10, d.Input, chain: true, glyphs, d);
            }
            case 3:
            {
                var p = new ChainFormat3(t, sub);
                if (!CoverageSet.Intersects(t, p.InputCount == 0 ? 0 : Off16(t, sub, p.Input - sub), glyphs))
                {
                    return false;
                }
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null);
                return ChainIntersects(t, glyphs, p.BtCount, p.Bt, p.InputCount, p.Input + 2, p.LaCount, p.La, d);
            }
            default:
                return false;
        }
    }

    private static ContextData ChainClassData(ReadOnlySpan<byte> t, int sub, Set glyphs)
    {
        int btCd = Off16(t, sub, 4), inCd = Off16(t, sub, 6), laCd = Off16(t, sub, 8);
        var btCache = new Set();
        var inCache = new Set();
        var laCache = new Set();
        ClassDefSet.IntersectedClasses(t, btCd, glyphs, btCache);
        ClassDefSet.IntersectedClasses(t, inCd, glyphs, inCache);
        ClassDefSet.IntersectedClasses(t, laCd, glyphs, laCache);
        return new ContextData(ContextFormat.ClassBasedContext, btCd, inCd, laCd, btCache, inCache, laCache);
    }

    /// <summary><c>SubstLookup::may_have_non_1to1</c>: the lookup has a multiple, ligature or contextual subtable.</summary>
    public static bool LookupMayHaveNon1To1(GsubGpos table, int lookupIndex)
    {
        LookupInfo? l = table.GetLookup(lookupIndex);
        if (l is null)
        {
            return false;
        }
        ReadOnlySpan<byte> t = table.Table;
        for (int i = 0; i < l.Subtables.Length; i++)
        {
            int sub = l.Subtables[i];
            if (sub == 0 || SubtableCoverage(t, table.IsGsub, l.SubtableTypes[i], sub) < -1)
            {
                continue;
            }
            if (l.SubtableTypes[i] is 2 or 4 or 5 or 6)
            {
                return true;
            }
        }
        return false;
    }

    // ---- Lookup closure (hb_closure_lookups_context_t).

    internal sealed class ClosureLookupsContext(GsubGpos table, Set glyphs)
    {
        public readonly GsubGpos Table = table;
        public readonly Set Glyphs = glyphs;
        public readonly Set Visited = new();
        public readonly Set Inactive = new();
        public int NestingLevelLeft = MaxNestingLevel;
        public int LookupCount;

        public bool LookupLimitExceeded => LookupCount > MaxLookupVisitCount;

        public bool IsLookupVisited(int lookupIndex) => LookupCount++ > MaxLookupVisitCount || Visited.Has((uint)lookupIndex);

        public void Recurse(int lookupIndex)
        {
            if (NestingLevelLeft == 0 || LookupLimitExceeded || Visited.Has((uint)lookupIndex))
            {
                return;
            }
            NestingLevelLeft--;
            LookupClosureLookups(this, lookupIndex);
            NestingLevelLeft++;
        }
    }

    /// <summary><c>SubstLookup::closure_lookups</c> / <c>PosLookup::closure_lookups</c>.</summary>
    public static void LookupClosureLookups(ClosureLookupsContext c, int lookupIndex)
    {
        if (c.IsLookupVisited(lookupIndex))
        {
            return;
        }
        c.Visited.Add((uint)lookupIndex);
        if (!LookupIntersects(c.Table, lookupIndex, c.Glyphs))
        {
            c.Inactive.Add((uint)lookupIndex);
            return;
        }
        LookupInfo? l = c.Table.GetLookup(lookupIndex);
        if (l is null)
        {
            return;
        }
        ReadOnlySpan<byte> t = c.Table.Table;
        bool gsub = c.Table.IsGsub;
        for (int i = 0; i < l.Subtables.Length; i++)
        {
            int sub = l.Subtables[i];
            if (sub == 0)
            {
                continue;
            }
            int type = l.SubtableTypes[i];
            if (IsContext(gsub, type))
            {
                ContextClosureLookups(c, t, sub, chain: false);
            }
            else if (IsChain(gsub, type))
            {
                ContextClosureLookups(c, t, sub, chain: true);
            }
        }
    }

    private static void RecurseRecords(ClosureLookupsContext c, ReadOnlySpan<byte> t, int lookupCount, int records)
    {
        for (int i = 0; i < lookupCount; i++)
        {
            c.Recurse(R.U16(t, records + (i * 4) + 2));
        }
    }

    private static void RuleSetClosureLookups(ClosureLookupsContext c, ReadOnlySpan<byte> t, int ruleSet, bool chain, in ContextData d)
    {
        if (c.LookupLimitExceeded)
        {
            return;
        }
        int n = ruleSet == 0 ? 0 : R.U16(t, ruleSet);
        for (int i = 0; i < n; i++)
        {
            if (c.LookupLimitExceeded)
            {
                return;
            }
            var r = new RuleParts(t, Off16(t, ruleSet, 2 + (i * 2)), chain);
            if (!ChainIntersects(t, c.Glyphs, r.BtCount, r.Bt, r.InputCount, r.Input, r.LaCount, r.La, d))
            {
                continue;
            }
            RecurseRecords(c, t, r.LookupCount, r.Records);
        }
    }

    private static void ContextClosureLookups(ClosureLookupsContext c, ReadOnlySpan<byte> t, int sub, bool chain)
    {
        switch (R.U16(t, sub))
        {
            case 1:
            {
                var d = new ContextData(ContextFormat.SimpleContext, 0, 0, 0, null, null, null);
                var cg = new List<uint>();
                CoverageSet.Iterate(t, Off16(t, sub, 2), cg);
                int n = R.U16(t, sub + 4);
                for (int i = 0; i < cg.Count && i < n; i++)
                {
                    if (c.Glyphs.Has(cg[i]))
                    {
                        RuleSetClosureLookups(c, t, Off16(t, sub, 6 + (i * 2)), chain, d);
                    }
                }
                break;
            }
            case 2:
            {
                if (!CoverageSet.Intersects(t, Off16(t, sub, 2), c.Glyphs))
                {
                    return;
                }
                ContextData d;
                int countAt;
                if (chain)
                {
                    d = ChainClassData(t, sub, c.Glyphs);
                    countAt = sub + 10;
                }
                else
                {
                    int cd = Off16(t, sub, 4);
                    var cache = new Set();
                    ClassDefSet.IntersectedClasses(t, cd, c.Glyphs, cache);
                    d = new ContextData(ContextFormat.ClassBasedContext, 0, cd, 0, null, cache, null);
                    countAt = sub + 6;
                }
                int n = R.U16(t, countAt);
                for (int i = 0; i < n; i++)
                {
                    if (d.InputCache!.Has((uint)i))
                    {
                        RuleSetClosureLookups(c, t, OffAt(t, sub, countAt + 2 + (i * 2)), chain, d);
                    }
                }
                break;
            }
            case 3:
            {
                if (chain ? !ChainContextIntersects(t, sub, 3, c.Glyphs) : !ContextIntersects(t, sub, 3, c.Glyphs))
                {
                    return;
                }
                if (chain)
                {
                    var p = new ChainFormat3(t, sub);
                    RecurseRecords(c, t, p.LookupCount, p.Records);
                }
                else
                {
                    RecurseRecords(c, t, R.U16(t, sub + 4), sub + 6 + (R.U16(t, sub + 2) * 2));
                }
                break;
            }
            default:
                break;
        }
    }

    /// <summary>
    /// <c>GSUBGPOS::closure_lookups</c>: adds the lookups reachable from <paramref name="lookupIndexes"/> through
    /// contextual rules that can match <paramref name="glyphs"/>, and removes the lookups that cannot apply.
    /// </summary>
    public static void ClosureLookups(GsubGpos table, Set glyphs, Set lookupIndexes)
    {
        var c = new ClosureLookupsContext(table, glyphs);
        foreach (uint lookupIndex in lookupIndexes.ToArray())
        {
            LookupClosureLookups(c, (int)lookupIndex);
        }
        lookupIndexes.Union(c.Visited);
        lookupIndexes.Subtract(c.Inactive);
    }

    // ---- Glyph collection (hb_collect_glyphs_context_t).

    internal sealed class CollectGlyphsContext(GsubGpos table, Set? before, Set? input, Set? after, Set? output)
    {
        public readonly GsubGpos Table = table;
        public Set? Before = before, Input = input, After = after;
        public readonly Set? Output = output;
        public readonly Set RecursedLookups = new();
        public int NestingLevelLeft = MaxNestingLevel;

        public void Recurse(int lookupIndex)
        {
            // GPOS sets no recurse func; GSUB recurses only to collect the output glyphs.
            if (NestingLevelLeft == 0 || !Table.IsGsub || Output is null || RecursedLookups.Has((uint)lookupIndex))
            {
                return;
            }
            Set? oldBefore = Before, oldInput = Input, oldAfter = After;
            Before = Input = After = null;
            NestingLevelLeft--;
            LookupCollectGlyphs(this, lookupIndex);
            NestingLevelLeft++;
            Before = oldBefore;
            Input = oldInput;
            After = oldAfter;
            RecursedLookups.Add((uint)lookupIndex);
        }
    }

    /// <summary><c>Lookup::collect_glyphs</c> through every subtable.</summary>
    public static void LookupCollectGlyphs(CollectGlyphsContext c, int lookupIndex)
    {
        LookupInfo? l = c.Table.GetLookup(lookupIndex);
        if (l is null)
        {
            return;
        }
        ReadOnlySpan<byte> t = c.Table.Table;
        for (int i = 0; i < l.Subtables.Length; i++)
        {
            if (l.Subtables[i] != 0)
            {
                SubtableCollectGlyphs(c, t, l.SubtableTypes[i], l.Subtables[i]);
            }
        }
    }

    private static void AddArray(Set? s, ReadOnlySpan<byte> t, int values, int count, int stride = 2)
    {
        if (s is null)
        {
            return;
        }
        for (int i = 0; i < count; i++)
        {
            s.Add(R.U16(t, values + (i * stride)));
        }
    }

    private static void SubtableCollectGlyphs(CollectGlyphsContext c, ReadOnlySpan<byte> t, int type, int sub)
    {
        bool gsub = c.Table.IsGsub;
        int format = R.U16(t, sub);
        if (IsContext(gsub, type) || IsChain(gsub, type))
        {
            ContextCollectGlyphs(c, t, sub, format, IsChain(gsub, type));
            return;
        }
        if (SubtableCoverage(t, gsub, type, sub) < -1)
        {
            return;
        }
        int cov = Off16(t, sub, 2);
        if (!CoverageSet.Collect(t, cov, c.Input))
        {
            return;
        }
        if (gsub)
        {
            var cg = new List<uint>();
            switch (type)
            {
                case 1 when format == 1:
                {
                    uint d = R.U16(t, sub + 4);
                    CoverageSet.Iterate(t, cov, cg);
                    foreach (uint g in cg)
                    {
                        c.Output?.Add((g + d) & 0xFFFF);
                    }
                    break;
                }
                case 1:
                {
                    CoverageSet.Iterate(t, cov, cg);
                    int n = R.U16(t, sub + 4);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        c.Output?.Add(R.U16(t, sub + 6 + (i * 2)));
                    }
                    break;
                }
                case 2 or 3:
                {
                    CoverageSet.Iterate(t, cov, cg);
                    int n = R.U16(t, sub + 4);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        int arr = Off16(t, sub, 6 + (i * 2));
                        AddArray(c.Output, t, arr + 2, arr == 0 ? 0 : R.U16(t, arr));
                    }
                    break;
                }
                case 4:
                {
                    CoverageSet.Iterate(t, cov, cg);
                    int n = R.U16(t, sub + 4);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        int set = Off16(t, sub, 6 + (i * 2));
                        int m = set == 0 ? 0 : R.U16(t, set);
                        for (int k = 0; k < m; k++)
                        {
                            int lig = Off16(t, set, 2 + (k * 2));
                            int comps = lig == 0 ? 0 : R.U16(t, lig + 2);
                            AddArray(c.Input, t, lig + 4, Math.Max(comps - 1, 0));
                            c.Output?.Add(lig == 0 ? 0u : R.U16(t, lig));
                        }
                    }
                    break;
                }
                case 8:
                {
                    int backtrack = sub + 4;
                    for (int i = 0, n = R.U16(t, backtrack); i < n; i++)
                    {
                        if (!CoverageSet.Collect(t, Off16(t, sub, backtrack + 2 + (i * 2) - sub), c.Before))
                        {
                            return;
                        }
                    }
                    int lookahead = backtrack + 2 + (R.U16(t, backtrack) * 2);
                    for (int i = 0, n = R.U16(t, lookahead); i < n; i++)
                    {
                        if (!CoverageSet.Collect(t, Off16(t, sub, lookahead + 2 + (i * 2) - sub), c.After))
                        {
                            return;
                        }
                    }
                    int substitute = lookahead + 2 + (R.U16(t, lookahead) * 2);
                    AddArray(c.Output, t, substitute + 2, R.U16(t, substitute));
                    break;
                }
                default:
                    break;
            }
            return;
        }
        switch (type)
        {
            case 2 when format == 1:
            {
                int recordSize = 2 + ValueRecordSize(R.U16(t, sub + 4)) + ValueRecordSize(R.U16(t, sub + 6));
                for (int i = 0, n = R.U16(t, sub + 8); i < n; i++)
                {
                    int set = Off16(t, sub, 10 + (i * 2));
                    AddArray(c.Input, t, set + 2, set == 0 ? 0 : R.U16(t, set), recordSize);
                }
                break;
            }
            case 2:
                ClassDefSet.CollectCoverage(t, Off16(t, sub, 10), c.Input);
                break;
            case 4 or 5 or 6:
                CoverageSet.Collect(t, Off16(t, sub, 4), c.Input);
                break;
            default:
                break;
        }
    }

    private static void CollectValues(Set? s, ReadOnlySpan<byte> t, int count, int values, ContextFormat format, int data)
    {
        if (s is null)
        {
            return;
        }
        for (int i = 0; i < count; i++)
        {
            uint v = R.U16(t, values + (i * 2));
            if (format == ContextFormat.CoverageBasedContext)
            {
                CoverageSet.Collect(t, v == 0 ? 0 : data + (int)v, s);
            }
            else
            {
                s.Add(v);
            }
        }
    }

    private static void CollectRule(CollectGlyphsContext c, ReadOnlySpan<byte> t, in RuleParts r, ContextFormat format, int data)
    {
        CollectValues(c.Before, t, r.BtCount, r.Bt, format, data);
        CollectValues(c.Input, t, Math.Max(r.InputCount - 1, 0), r.Input, format, data);
        CollectValues(c.After, t, r.LaCount, r.La, format, data);
        for (int i = 0; i < r.LookupCount; i++)
        {
            c.Recurse(R.U16(t, r.Records + (i * 4) + 2));
        }
    }

    private static void CollectRuleSets(CollectGlyphsContext c, ReadOnlySpan<byte> t, int sub, int countAt, bool chain)
    {
        for (int i = 0, n = R.U16(t, countAt); i < n; i++)
        {
            int ruleSet = OffAt(t, sub, countAt + 2 + (i * 2));
            for (int k = 0, m = ruleSet == 0 ? 0 : R.U16(t, ruleSet); k < m; k++)
            {
                var r = new RuleParts(t, Off16(t, ruleSet, 2 + (k * 2)), chain);
                CollectRule(c, t, r, ContextFormat.SimpleContext, 0);
            }
        }
    }

    private static void ContextCollectGlyphs(CollectGlyphsContext c, ReadOnlySpan<byte> t, int sub, int format, bool chain)
    {
        switch (format)
        {
            case 1:
                CoverageSet.Collect(t, Off16(t, sub, 2), c.Input);
                CollectRuleSets(c, t, sub, sub + 4, chain);
                break;
            case 2:
            {
                CoverageSet.Collect(t, Off16(t, sub, 2), c.Input);
                // Rules repeat classes: collect the class values first, then walk each ClassDef once.
                Set? before = c.Before, input = c.Input, after = c.After;
                var btClasses = new Set();
                var inClasses = new Set();
                var laClasses = new Set();
                c.Input = inClasses;
                if (chain)
                {
                    c.Before = btClasses;
                    c.After = laClasses;
                }
                CollectRuleSets(c, t, sub, chain ? sub + 10 : sub + 6, chain);
                c.Before = before;
                c.Input = input;
                c.After = after;
                if (chain)
                {
                    ClassDefSet.CollectClasses(t, Off16(t, sub, 4), c.Before, btClasses);
                    ClassDefSet.CollectClasses(t, Off16(t, sub, 6), c.Input, inClasses);
                    ClassDefSet.CollectClasses(t, Off16(t, sub, 8), c.After, laClasses);
                }
                else
                {
                    ClassDefSet.CollectClasses(t, Off16(t, sub, 4), c.Input, inClasses);
                }
                break;
            }
            case 3:
            {
                if (chain)
                {
                    var p = new ChainFormat3(t, sub);
                    CoverageSet.Collect(t, p.InputCount == 0 ? 0 : Off16(t, sub, p.Input - sub), c.Input);
                    CollectChainFormat3(c, t, sub, p);
                }
                else
                {
                    CoverageSet.Collect(t, Off16(t, sub, 6), c.Input);
                    int glyphCount = R.U16(t, sub + 2);
                    CollectValues(c.Input, t, Math.Max(glyphCount - 1, 0), sub + 8, ContextFormat.CoverageBasedContext, sub);
                    int records = sub + 6 + (glyphCount * 2);
                    for (int i = 0, n = R.U16(t, sub + 4); i < n; i++)
                    {
                        c.Recurse(R.U16(t, records + (i * 4) + 2));
                    }
                }
                break;
            }
            default:
                break;
        }
    }

    private static void CollectChainFormat3(CollectGlyphsContext c, ReadOnlySpan<byte> t, int sub, in ChainFormat3 p)
    {
        CollectValues(c.Before, t, p.BtCount, p.Bt, ContextFormat.CoverageBasedContext, sub);
        CollectValues(c.Input, t, Math.Max(p.InputCount - 1, 0), p.Input + 2, ContextFormat.CoverageBasedContext, sub);
        CollectValues(c.After, t, p.LaCount, p.La, ContextFormat.CoverageBasedContext, sub);
        for (int i = 0; i < p.LookupCount; i++)
        {
            c.Recurse(R.U16(t, p.Records + (i * 4) + 2));
        }
    }

    // ---- hb-ot-layout.cc entry points.

    /// <summary><c>hb_ot_layout_lookup_substitute_closure</c>.</summary>
    public static void LookupSubstituteClosure(Face face, int lookupIndex, Set glyphs)
    {
        var c = new ClosureContext(face, face.Ot.Gsub, glyphs);
        LookupClosure(c, lookupIndex);
    }

    /// <summary><c>hb_ot_layout_lookups_substitute_closure</c>: iterates until the glyph set stops growing.</summary>
    public static void LookupsSubstituteClosure(Face face, Set? lookups, Set glyphs)
    {
        GsubGpos gsub = face.Ot.Gsub;
        var c = new ClosureContext(face, gsub, glyphs);
        uint[]? order = lookups?.ToArray();
        int iteration = 0;
        uint glyphsLength;
        do
        {
            c.LookupCount = 0;
            glyphsLength = glyphs.Population;
            if (order is not null)
            {
                foreach (uint lookupIndex in order)
                {
                    LookupClosure(c, (int)lookupIndex);
                }
            }
            else
            {
                for (int i = 0; i < gsub.LookupCount; i++)
                {
                    LookupClosure(c, i);
                }
            }
        }
        while (iteration++ <= ClosureMaxStages && glyphsLength != glyphs.Population);
    }

    /// <summary><c>hb_ot_layout_lookup_collect_glyphs</c>.</summary>
    public static void LookupCollectGlyphs(GsubGpos table, int lookupIndex, Set? before, Set? input, Set? after, Set? output)
    {
        var c = new CollectGlyphsContext(table, before, input, after, output);
        LookupCollectGlyphs(c, lookupIndex);
    }

    // ---- Feature and lookup collection (hb_collect_features_context_t).

    private sealed class CollectFeaturesContext
    {
        public readonly GsubGpos G;
        public readonly Set FeatureIndices;
        public readonly Set FeatureIndicesFilter = new();
        public readonly bool HasFeatureFilter;
        private readonly Set _visitedScript = new();
        private readonly Set _visitedLangSys = new();
        private int _scriptCount, _langSysCount, _featureIndexCount;

        public CollectFeaturesContext(GsubGpos g, Set featureIndices, ReadOnlySpan<uint> features, bool hasFilter)
        {
            G = g;
            FeatureIndices = featureIndices;
            HasFeatureFilter = hasFilter;
            if (hasFilter)
            {
                var set = new Set();
                set.Add(features);
                for (int i = 0; i < g.FeatureCount; i++)
                {
                    if (set.Has(g.FeatureTag(i)))
                    {
                        FeatureIndicesFilter.Add((uint)i);
                    }
                }
            }
        }

        public bool VisitedScript(int s)
        {
            ReadOnlySpan<byte> t = G.Table;
            if (s == 0 || (R.U16(t, s) == 0 && R.U16(t, s + 2) == 0))
            {
                return true;
            }
            if (_scriptCount++ > MaxScripts)
            {
                return true;
            }
            return !Visit(_visitedScript, s);
        }

        public bool VisitedLangSys(int l)
        {
            ReadOnlySpan<byte> t = G.Table;
            if (l == 0 || (R.U16(t, l + 2) == 0xFFFF && R.U16(t, l + 4) == 0))
            {
                return true;
            }
            if (_langSysCount++ > MaxLangSys)
            {
                return true;
            }
            return !Visit(_visitedLangSys, l);
        }

        public bool VisitedFeatureIndices(int count)
        {
            _featureIndexCount += count;
            return _featureIndexCount > MaxFeatureIndices;
        }

        private static bool Visit(Set visited, int offset)
        {
            if (visited.Has((uint)offset))
            {
                return false;
            }
            visited.Add((uint)offset);
            return true;
        }
    }

    private static void LangSysCollectFeatures(CollectFeaturesContext c, int l)
    {
        if (c.VisitedLangSys(l))
        {
            return;
        }
        ReadOnlySpan<byte> t = c.G.Table;
        int required = R.U16(t, l + 2);
        int count = R.U16(t, l + 4);
        if (!c.HasFeatureFilter)
        {
            if (required != 0xFFFF && !c.VisitedFeatureIndices(1))
            {
                c.FeatureIndices.Add((uint)required);
            }
            if (!c.VisitedFeatureIndices(count))
            {
                for (int i = 0; i < count; i++)
                {
                    c.FeatureIndices.Add(R.U16(t, l + 6 + (i * 2)));
                }
            }
            return;
        }
        if (c.FeatureIndicesFilter.IsEmpty)
        {
            return;
        }
        for (int i = 0; i < count; i++)
        {
            uint featureIndex = R.U16(t, l + 6 + (i * 2));
            if (!c.FeatureIndicesFilter.Has(featureIndex))
            {
                continue;
            }
            c.FeatureIndices.Add(featureIndex);
            c.FeatureIndicesFilter.Remove(featureIndex);
        }
    }

    private static void ScriptCollectFeatures(CollectFeaturesContext c, int scriptIndex, int s, ReadOnlySpan<uint> languages, bool allLanguages)
    {
        if (c.VisitedScript(s))
        {
            return;
        }
        ReadOnlySpan<byte> t = c.G.Table;
        if (allLanguages)
        {
            if (R.U16(t, s) != 0)
            {
                LangSysCollectFeatures(c, c.G.LangSysOffset(scriptIndex, GsubGpos.DefaultLanguageIndex));
            }
            int count = R.U16(t, s + 2);
            for (int i = 0; i < count; i++)
            {
                LangSysCollectFeatures(c, c.G.LangSysOffset(scriptIndex, i));
            }
            return;
        }
        foreach (uint language in languages)
        {
            int languageIndex = c.G.FindLanguageIndex(scriptIndex, language);
            if (languageIndex >= 0)
            {
                LangSysCollectFeatures(c, c.G.LangSysOffset(scriptIndex, languageIndex));
            }
        }
    }

    /// <summary>
    /// <c>hb_ot_layout_collect_features</c>: null spans (<paramref name="allScripts"/> etc.) mean every script,
    /// language or feature, as HarfBuzz's NULL arrays.
    /// </summary>
    public static void CollectFeatures(GsubGpos g, ReadOnlySpan<uint> scripts, bool allScripts, ReadOnlySpan<uint> languages, bool allLanguages,
        ReadOnlySpan<uint> features, bool allFeatures, Set featureIndexes)
    {
        var c = new CollectFeaturesContext(g, featureIndexes, features, !allFeatures);
        if (allScripts)
        {
            for (int i = 0; i < g.ScriptCount; i++)
            {
                ScriptCollectFeatures(c, i, g.ScriptOffset(i), languages, allLanguages);
            }
            return;
        }
        foreach (uint script in scripts)
        {
            int scriptIndex = g.FindScriptIndex(script);
            if (scriptIndex >= 0)
            {
                ScriptCollectFeatures(c, scriptIndex, g.ScriptOffset(scriptIndex), languages, allLanguages);
            }
        }
    }

    /// <summary><c>Feature::add_lookup_indexes_to</c>.</summary>
    internal static void AddFeatureLookups(ReadOnlySpan<byte> t, int feature, Set lookupIndexes)
    {
        if (feature == 0)
        {
            return;
        }
        int n = R.U16(t, feature + 2);
        for (int i = 0; i < n; i++)
        {
            lookupIndexes.Add(R.U16(t, feature + 4 + (i * 2)));
        }
    }

    /// <summary><c>hb_ot_layout_collect_lookups</c>.</summary>
    public static void CollectLookups(GsubGpos g, ReadOnlySpan<uint> scripts, bool allScripts, ReadOnlySpan<uint> languages, bool allLanguages,
        ReadOnlySpan<uint> features, bool allFeatures, Set lookupIndexes)
    {
        var featureIndexes = new Set();
        CollectFeatures(g, scripts, allScripts, languages, allLanguages, features, allFeatures, featureIndexes);
        ReadOnlySpan<byte> t = g.Table;
        foreach (uint featureIndex in featureIndexes)
        {
            AddFeatureLookups(t, g.FeatureOffset((int)featureIndex), lookupIndexes);
        }
        FeatureVariationCollectLookups(g, featureIndexes, null, lookupIndexes);
    }

    /// <summary>
    /// <c>GSUBGPOS::feature_variation_collect_lookups</c>: the lookups of every substituted feature of
    /// <paramref name="featureIndexes"/> under the FeatureVariation records (all of them, or those in
    /// <paramref name="recordFilter"/>), and of the FeatureVariations 1.1 lookup variation records.
    /// </summary>
    public static void FeatureVariationCollectLookups(GsubGpos g, Set featureIndexes, Set? recordFilter, Set lookupIndexes)
    {
        int fv = g.FeatureVariations;
        if (fv == 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = g.Table;
        uint count = R.U32(t, fv + 4);
        for (uint i = 0; i < count && fv + 8 + ((long)(i + 1) * 8) <= t.Length; i++)
        {
            if (recordFilter is not null && !recordFilter.Has(i))
            {
                continue;
            }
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
                if (!featureIndexes.Has(R.U16(t, rec)))
                {
                    continue;
                }
                uint fo = R.U32(t, rec + 2);
                if (fo != 0 && subst + (long)fo < t.Length)
                {
                    AddFeatureLookups(t, subst + (int)fo, lookupIndexes);
                }
            }
        }
        // FeatureVariations 1.1: collect_lookup_variation_lookups.
        uint version = R.U32(t, fv);
        if (version >> 16 != 1 || version < 0x00010001)
        {
            return;
        }
        long lvr = fv + 8 + ((long)count * 8);
        if (lvr + 4 > t.Length)
        {
            return;
        }
        uint records = R.U32(t, (int)lvr);
        for (long i = 0; i < records && lvr + 4 + ((i + 1) * 6) <= t.Length; i++)
        {
            int rec = (int)lvr + 4 + (int)(i * 6);
            if (!featureIndexes.Has(R.U16(t, rec)))
            {
                continue;
            }
            uint flo = R.U32(t, rec + 2);
            long flt = fv + (long)flo;
            if (flo == 0 || flt + 10 > t.Length || R.U16(t, (int)flt) != 1)
            {
                continue;
            }
            // FeatureLookupsTable::collect_lookups: every record's lookups, whatever its condition.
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
    }
}
