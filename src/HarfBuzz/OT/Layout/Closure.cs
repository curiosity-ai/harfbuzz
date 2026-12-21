// Port of the closure, closure_lookups, intersects, collect_glyphs and may_have_non_1to1 dispatches of
// hb-ot-layout-gsubgpos.hh (hb_closure_context_t, hb_closure_lookups_context_t, hb_intersects_context_t,
// hb_collect_glyphs_context_t, hb_have_non_1to1_context_t and the Context/ChainContext formats), of the
// GSUB subtables (OT/Layout/GSUB/*.hh), the GPOS subtables' intersects/collect_glyphs (OT/Layout/GPOS/*.hh),
// the Coverage/ClassDef set operations of hb-ot-layout-common.hh and OT/Layout/Common/*, and the entry points
// of hb-ot-layout.cc (hb_ot_layout_lookup(s)_substitute_closure, hb_ot_layout_lookup_collect_glyphs,
// hb_ot_layout_collect_features/_lookups, GSUBGPOS::closure_lookups, feature_variation_collect_lookups).
// The beyond-64k (MediumTypes) formats are the same walks with other field sizes (w: Types::size, l: Types::LOffset).
namespace HarfBuzz.OT.Layout;

/// <summary>Set operations of Coverage tables (<c>OT::Layout::Common::Coverage</c>) at an absolute offset (0 = Null).</summary>
internal static class CoverageSet
{
    internal static uint BitStorage(uint v) => v == 0 ? 0 : 32 - (uint)System.Numerics.BitOperations.LeadingZeroCount(v);

    /// <summary>
    /// The format as its 16-bit counterpart (formats 3 and 4 are CoverageFormat1_3/2_4 with MediumTypes) and
    /// <paramref name="w"/>, the size of its glyph ids, counts and coverage indices; 0 for Null or unknown.
    /// </summary>
    internal static int Shape(ReadOnlySpan<byte> t, int cov, out int w)
    {
        int format = cov <= 0 ? 0 : R.U16(t, cov);
        w = format is 3 or 4 ? 3 : 2;
        return format is >= 1 and <= 4 ? ((format - 1) & 1) + 1 : 0;
    }

    private static uint V(ReadOnlySpan<byte> t, int o, int w) => LT.Value(t, o, w);

    /// <summary><c>get_record_count</c>: glyph or range records (what walking the table costs).</summary>
    public static uint RecordCount(ReadOnlySpan<byte> t, int cov) => Shape(t, cov, out int w) != 0 ? V(t, cov + 2, w) : 0u;

    /// <summary><c>get_population</c>.</summary>
    public static uint Population(ReadOnlySpan<byte> t, int cov)
    {
        switch (Shape(t, cov, out int w))
        {
            case 1:
                return V(t, cov + 2, w);
            case 2:
            {
                ulong ret = 0;
                int n = (int)V(t, cov + 2, w);
                for (int i = 0; i < n; i++)
                {
                    int rec = cov + 2 + w + (i * 3 * w);
                    uint first = V(t, rec, w), last = V(t, rec + w, w);
                    ret += last < first ? 0 : last - first + 1;
                }
                return ret > uint.MaxValue ? uint.MaxValue : (uint)ret;
            }
            default:
                return 0;
        }
    }

    /// <summary>The glyphs in iteration order (<c>Coverage::iter_t</c>: a broken format 2 table stops early).</summary>
    public static void Iterate(ReadOnlySpan<byte> t, int cov, List<uint> glyphs) => Iterate(t, cov, glyphs, int.MaxValue);

    /// <summary>The first <paramref name="limit"/> glyphs in iteration order (what <c>hb_zip</c> with a shorter array reads).</summary>
    public static void Iterate(ReadOnlySpan<byte> t, int cov, List<uint> glyphs, int limit)
    {
        glyphs.Clear();
        switch (Shape(t, cov, out int w))
        {
            case 1:
            {
                int n = (int)Math.Min(V(t, cov + 2, w), (uint)limit);
                for (int i = 0; i < n; i++)
                {
                    glyphs.Add(V(t, cov + 2 + w + (i * w), w));
                }
                return;
            }
            case 2:
            {
                int n = (int)V(t, cov + 2, w);
                if (n == 0 || limit <= 0)
                {
                    return;
                }
                int i = 0;
                uint coverage = 0;
                uint j = V(t, cov + 2 + w, w);
                if (j > V(t, cov + 2 + (2 * w), w))
                {
                    return;
                }
                while (i < n)
                {
                    glyphs.Add(j);
                    if (glyphs.Count >= limit)
                    {
                        return;
                    }
                    int rec = cov + 2 + w + (i * 3 * w);
                    if (j >= V(t, rec + w, w))
                    {
                        i++;
                        if (i < n)
                        {
                            uint old = coverage;
                            rec = cov + 2 + w + (i * 3 * w);
                            j = V(t, rec, w);
                            coverage = V(t, rec + (2 * w), w);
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
        int format = Shape(t, cov, out int w);
        if (format is not (1 or 2))
        {
            return false;
        }
        uint n = V(t, cov + 2, w);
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
                if (glyphs.Has(V(t, cov + 2 + w + (i * w), w)))
                {
                    return true;
                }
            }
            else
            {
                int rec = cov + 2 + w + (i * 3 * w);
                if (glyphs.Intersects(V(t, rec, w), V(t, rec + w, w)))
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
        int format = Shape(t, cov, out int w);
        if (format is not (1 or 2))
        {
            return;
        }
        uint n = V(t, cov + 2, w);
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
                uint g = V(t, cov + 2 + w + (i * w), w);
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
            int rec = cov + 2 + w + (i * 3 * w);
            uint first = V(t, rec, w);
            if (first < last)
            {
                break;
            }
            last = V(t, rec + w, w);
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
            return Shape(t, cov, out _) != 0; // HarfBuzz adds to its Null set, which accepts anything: only an unknown format fails
        }
        switch (Shape(t, cov, out int w))
        {
            case 1:
            {
                int n = (int)V(t, cov + 2, w);
                uint lastG = n > 0 ? V(t, cov + 2 + w, w) : 0u;
                for (int i = 0; i < n; i++)
                {
                    uint g = V(t, cov + 2 + w + (i * w), w);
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
                int n = (int)V(t, cov + 2, w);
                for (int i = 0; i < n; i++)
                {
                    int rec = cov + 2 + w + (i * 3 * w);
                    if (!glyphs.AddRange(V(t, rec, w), V(t, rec + w, w)))
                    {
                        return false;
                    }
                }
                return true;
            }
            default:
                return false; // an unknown format (or Null) looks broken
        }
    }
}

/// <summary>Set operations of ClassDef tables (<c>OT::ClassDef</c>) at an absolute offset (0 = Null).</summary>
internal static class ClassDefSet
{
    /// <summary>
    /// The format as its 16-bit counterpart (formats 3 and 4 are ClassDefFormat1_3/2_4 with MediumTypes) and
    /// <paramref name="w"/>, the size of its glyph ids and counts (and of format 3's class values); 0 for Null or unknown.
    /// </summary>
    internal static int Shape(ReadOnlySpan<byte> t, int cd, out int w)
    {
        int format = cd <= 0 ? 0 : R.U16(t, cd);
        w = format is 3 or 4 ? 3 : 2;
        return format is >= 1 and <= 4 ? ((format - 1) & 1) + 1 : 0;
    }

    private static uint V(ReadOnlySpan<byte> t, int o, int w) => LT.Value(t, o, w);

    /// <summary><c>get_record_count</c>.</summary>
    public static uint RecordCount(ReadOnlySpan<byte> t, int cd) => Shape(t, cd, out int w) switch
    {
        1 => V(t, cd + 2 + w, w),
        2 => V(t, cd + 2, w),
        _ => 0,
    };

    /// <summary><c>ClassDef::collect_coverage</c>: the glyphs of nonzero classes (format 1 as HarfBuzz, one past each run).</summary>
    public static bool CollectCoverage(ReadOnlySpan<byte> t, int cd, Set? glyphs)
    {
        if (glyphs is null)
        {
            return Shape(t, cd, out _) != 0; // HarfBuzz adds to its Null set, which accepts anything: only an unknown format fails
        }
        switch (Shape(t, cd, out int w))
        {
            case 1:
            {
                uint startGlyph = V(t, cd + 2, w);
                uint count = V(t, cd + 2 + w, w);
                uint start = 0;
                for (uint i = 0; i < count; i++)
                {
                    if (V(t, cd + 2 + (2 * w) + (int)(i * w), w) != 0)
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
                int n = (int)V(t, cd + 2, w);
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (R.U16(t, rec + (2 * w)) != 0 && !glyphs.AddRange(V(t, rec, w), V(t, rec + w, w)))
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
            return Shape(t, cd, out _) != 0; // HarfBuzz adds to its Null set, which accepts anything: only an unknown format fails
        }
        switch (Shape(t, cd, out int w))
        {
            case 1:
            {
                uint startGlyph = V(t, cd + 2, w);
                int count = (int)V(t, cd + 2 + w, w);
                for (int i = 0; i < count; i++)
                {
                    if (V(t, cd + 2 + (2 * w) + (i * w), w) == klass)
                    {
                        glyphs.Add(startGlyph + (uint)i);
                    }
                }
                return true;
            }
            case 2:
            {
                int n = (int)V(t, cd + 2, w);
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (R.U16(t, rec + (2 * w)) == klass && !glyphs.AddRange(V(t, rec, w), V(t, rec + w, w)))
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
            return Shape(t, cd, out _) != 0; // HarfBuzz adds to its Null set, which accepts anything: only an unknown format fails
        }
        switch (Shape(t, cd, out int w))
        {
            case 1:
            {
                uint startGlyph = V(t, cd + 2, w);
                int count = (int)V(t, cd + 2 + w, w);
                for (int i = 0; i < count; i++)
                {
                    if (klasses.Has(V(t, cd + 2 + (2 * w) + (i * w), w)))
                    {
                        glyphs.Add(startGlyph + (uint)i);
                    }
                }
                return true;
            }
            case 2:
            {
                int n = (int)V(t, cd + 2, w);
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (klasses.Has(R.U16(t, rec + (2 * w))) && !glyphs.AddRange(V(t, rec, w), V(t, rec + w, w)))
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
        switch (Shape(t, cd, out int w))
        {
            case 1:
            {
                uint start = V(t, cd + 2, w);
                uint end = start + V(t, cd + 2 + w, w);
                for (uint g = start - 1; glyphs.Next(ref g) && g < end;)
                {
                    if (V(t, cd + 2 + (2 * w) + (int)((g - start) * w), w) != 0)
                    {
                        return true;
                    }
                }
                return false;
            }
            case 2:
            {
                uint n = V(t, cd + 2, w);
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
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (glyphs.Intersects(V(t, rec, w), V(t, rec + w, w)) && R.U16(t, rec + (2 * w)) != 0)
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
        switch (Shape(t, cd, out int w))
        {
            case 1:
            {
                uint startGlyph = V(t, cd + 2, w);
                uint count = V(t, cd + 2 + w, w);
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
                    if (V(t, cd + 2 + (2 * w) + (int)(i * w), w) == klass && glyphs.Has(startGlyph + i))
                    {
                        return true;
                    }
                }
                return false;
            }
            case 2:
            {
                int n = (int)V(t, cd + 2, w);
                if (klass == 0)
                {
                    if (n == 0)
                    {
                        return !glyphs.IsEmpty;
                    }
                    uint g = Set.Invalid, last = Set.Invalid;
                    for (int i = 0; i < n; i++)
                    {
                        int rec = cd + 2 + w + (i * ((2 * w) + 2));
                        uint first = V(t, rec, w);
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
                        g = last = V(t, rec + w, w);
                    }
                    if (g != Set.Invalid && glyphs.Next(ref g))
                    {
                        return true;
                    }
                }
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (R.U16(t, rec + (2 * w)) == klass && glyphs.Intersects(V(t, rec, w), V(t, rec + w, w)))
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
        switch (Shape(t, cd, out int w))
        {
            case 1:
            {
                uint startGlyph = V(t, cd + 2, w);
                uint count = V(t, cd + 2 + w, w);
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
                    if (V(t, cd + 2 + (2 * w) + (int)(i * w), w) == klass && glyphs.Has(startGlyph + i))
                    {
                        output.Add(startGlyph + i);
                    }
                }
                return;
            }
            case 2:
            {
                uint n = V(t, cd + 2, w);
                if (klass == 0)
                {
                    uint g = Set.Invalid;
                    for (int i = 0; i < n; i++)
                    {
                        int rec = cd + 2 + w + (i * ((2 * w) + 2));
                        if (!glyphs.Next(ref g))
                        {
                            return;
                        }
                        uint first = V(t, rec, w);
                        while (g < first)
                        {
                            output.Add(g);
                            if (!glyphs.Next(ref g))
                            {
                                return;
                            }
                        }
                        g = V(t, rec + w, w);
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
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (R.U16(t, rec + (2 * w)) != klass)
                    {
                        continue;
                    }
                    uint end = V(t, rec + w, w) + 1;
                    for (uint g = V(t, rec, w) - 1; glyphs.Next(ref g) && g < end;)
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
        switch (Shape(t, cd, out int w))
        {
            case 1:
            {
                if (glyphs.IsEmpty)
                {
                    return;
                }
                uint startGlyph = V(t, cd + 2, w);
                int count = (int)V(t, cd + 2 + w, w);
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
                        output.Add(V(t, cd + 2 + (2 * w) + (i * w), w));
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
                int n = (int)V(t, cd + 2, w);
                if (n == 0)
                {
                    output.Add(0);
                    return;
                }
                uint g = Set.Invalid;
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (!glyphs.Next(ref g))
                    {
                        break;
                    }
                    if (g < V(t, rec, w))
                    {
                        output.Add(0);
                        break;
                    }
                    g = V(t, rec + w, w);
                }
                if (g != Set.Invalid && glyphs.Next(ref g))
                {
                    output.Add(0);
                }
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 2 + w + (i * ((2 * w) + 2));
                    if (glyphs.Intersects(V(t, rec, w), V(t, rec + w, w)))
                    {
                        output.Add(R.U16(t, rec + (2 * w)));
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
internal readonly struct ContextData(ContextFormat format, int backtrack, int input, int lookahead, Set? backtrackCache, Set? inputCache, Set? lookaheadCache,
    int valueSize = 2)
{
    public readonly ContextFormat Format = format;

    /// <summary>The size of the rules' values: 2, or 3 for the glyphs and coverage offsets of the beyond-64k formats.</summary>
    public readonly int V = valueSize;

    /// <summary>ClassDef offsets (class format) or the subtable offset (coverage format) per sequence part.</summary>
    public readonly int Backtrack = backtrack, Input = input, Lookahead = lookahead;

    /// <summary>The <c>intersected_classes</c> of the glyphs per part (class format).</summary>
    public readonly Set? BacktrackCache = backtrackCache, InputCache = inputCache, LookaheadCache = lookaheadCache;
}

/// <summary>The GSUB/GPOS lookup walks other than application: closure, lookup closure, intersection and glyph collection.</summary>
internal static partial class LayoutClosure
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

    /// <summary>An offset of <paramref name="size"/> bytes (2, 3 or 4) from <paramref name="b"/>; 0 when null (or the base is).</summary>
    internal static int Off(ReadOnlySpan<byte> t, int b, int at, int size)
    {
        if (b <= 0)
        {
            return 0;
        }
        uint o = size switch { 2 => R.U16(t, b + at), 3 => R.U24(t, b + at), _ => R.U32(t, b + at) };
        return o == 0 ? 0 : (int)Math.Min(b + (long)o, int.MaxValue);
    }

    private static uint Val(ReadOnlySpan<byte> t, int o, int w) => LT.Value(t, o, w);

    /// <summary>A subtable's format as its 16-bit counterpart, with its Types::size (<paramref name="w"/>) and Types::LOffset size (<paramref name="l"/>).</summary>
    private static int Format(ReadOnlySpan<byte> t, bool gsub, int type, int sub, out int w, out int l)
    {
        int format = GsubGpos.SubtableFormat(gsub, t, sub, type, out bool medium);
        w = medium ? 3 : 2;
        l = medium ? 4 : 2;
        return format;
    }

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

        public bool SpendCoverages(ReadOnlySpan<byte> t, int b, int countAt, int first, int w = 2)
        {
            int n = R.U16(t, countAt);
            for (int i = 0; i < n; i++)
            {
                if (!SpendBudget(1, 1 + CoverageSet.RecordCount(t, Off(t, b, first - b + (i * w), w))))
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
    /// is not visited (unknown).
    /// </summary>
    internal static int SubtableCoverage(ReadOnlySpan<byte> t, bool gsub, int type, int sub)
    {
        int format = Format(t, gsub, type, sub, out int w, out int l);
        if (format == 0 || type is < 1 or > 8 || type == (gsub ? 7 : 9))
        {
            return -2;
        }
        if (IsContext(gsub, type) && format == 3)
        {
            return Off(t, sub, 6, w);
        }
        if (IsChain(gsub, type) && format == 3)
        {
            int input = sub + 4 + (R.U16(t, sub + 2) * 2);
            return R.U16(t, input) == 0 ? 0 : Off16(t, sub, input + 2 - sub);
        }
        return Off(t, sub, 2, l);
    }

    private static void SubtableClosure(ClosureContext c, ReadOnlySpan<byte> t, int type, int sub)
    {
        int format = Format(t, true, type, sub, out int w, out int l);
        int countAt = sub + 2 + l; // the Types::ArrayOf after format and coverage
        switch (type)
        {
            case 1:
                if (format == 1)
                {
                    SingleSubstClosure(c, t, Off(t, sub, 2, l), Val(t, sub + 2 + l, w), (1u << (8 * w)) - 1);
                }
                else if (format == 2)
                {
                    ArrayClosure(c, t, sub, countAt, w, l, static (c, t, sub, i, w, l) => c.AddOutput(Val(t, sub + 2 + l + w + (i * w), w)));
                }
                break;
            case 2 or 3 when format == 1:
                // MultipleSubstFormat1_2 → Sequence::closure, AlternateSubstFormat1_2 → AlternateSet::closure.
                ArrayClosure(c, t, sub, countAt, w, l, static (c, t, sub, i, w, l) => GlyphArrayClosure(c, t, Off(t, sub, 2 + l + w + (i * w), w), w));
                break;
            case 4 when format == 1:
                ArrayClosure(c, t, sub, countAt, w, l, static (c, t, sub, i, w, l) => LigatureSetClosure(c, t, Off(t, sub, 2 + l + w + (i * w), w), w));
                break;
            case 5:
                ContextClosure(c, t, sub, format, w, l);
                break;
            case 6:
                ChainContextClosure(c, t, sub, format, w, l);
                break;
            case 8 when format == 1:
                ReverseChainClosure(c, t, sub, w, l);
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

    private delegate void ArrayItemClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int index, int w, int l);

    /// <summary>
    /// The shared shape of Single format 2, Multiple, Alternate and Ligature closure: visit the array item of
    /// each active glyph, by glyph when the array is much larger than the active set, else by coverage.
    /// </summary>
    private static void ArrayClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int countAt, int w, int l, ArrayItemClosure item)
    {
        int cov = Off(t, sub, 2, l);
        Set glyphSet = c.ParentActiveGlyphs;
        uint len = Val(t, countAt, w);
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
                item(c, t, sub, i, w, l);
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
                item(c, t, sub, i, w, l);
            }
        }
    }

    /// <summary><c>Sequence::closure</c> / <c>AlternateSet::closure</c>.</summary>
    private static void GlyphArrayClosure(ClosureContext c, ReadOnlySpan<byte> t, int arr, int w)
    {
        uint n = arr == 0 ? 0u : R.U16(t, arr);
        if (!c.SpendBudget(1, n))
        {
            return;
        }
        for (int k = 0; k < n; k++)
        {
            c.AddOutput(Val(t, arr + 2 + (k * w), w));
        }
    }

    private static void LigatureSetClosure(ClosureContext c, ReadOnlySpan<byte> t, int set, int w)
    {
        uint n = set == 0 ? 0u : R.U16(t, set);
        if (!c.SpendBudget(1, n))
        {
            return;
        }
        for (int k = 0; k < n; k++)
        {
            int lig = Off(t, set, 2 + (k * w), w);
            uint compCount = lig == 0 ? 0u : R.U16(t, lig + w);
            if (!c.SpendBudget(1, compCount))
            {
                return;
            }
            if (!LigatureIntersects(t, lig, c.Glyphs, w))
            {
                continue;
            }
            c.AddOutput(lig == 0 ? 0u : Val(t, lig, w));
        }
    }

    /// <summary><c>Ligature::intersects</c>: every component (after the first) is in the set.</summary>
    private static bool LigatureIntersects(ReadOnlySpan<byte> t, int lig, Set glyphs, int w)
    {
        int n = lig == 0 ? 0 : R.U16(t, lig + w);
        for (int k = 1; k < n; k++)
        {
            if (!glyphs.Has(Val(t, lig + w + 2 + ((k - 1) * w), w)))
            {
                return false;
            }
        }
        return true;
    }

    private static void ReverseChainClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int w, int l)
    {
        int backtrack = sub + 2 + l;
        int lookahead = backtrack + 2 + (R.U16(t, backtrack) * w);
        int substitute = lookahead + 2 + (R.U16(t, lookahead) * w);
        if (!c.SpendCoverages(t, sub, backtrack, backtrack + 2, w) || !c.SpendCoverages(t, sub, lookahead, lookahead + 2, w))
        {
            return;
        }
        if (!SubtableIntersects(t, true, 8, sub, c.Glyphs))
        {
            return;
        }
        int cov = Off(t, sub, 2, l);
        Set glyphSet = c.ParentActiveGlyphs;
        uint len = Val(t, substitute, w);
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
                c.AddOutput(Val(t, substitute + w + (i * w), w));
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
                c.AddOutput(Val(t, substitute + w + (i * w), w));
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

    /// <summary><c>array_is_subset_of</c> over <paramref name="count"/> values of <paramref name="v"/> bytes at <paramref name="values"/>.</summary>
    private static bool ArrayIsSubsetOf(ReadOnlySpan<byte> t, Set glyphs, int count, int values, int v, ContextFormat format, int data, Set? cache)
    {
        for (int i = 0; i < count; i++)
        {
            if (!ValueIntersects(t, format, data, cache, glyphs, Val(t, values + (i * v), v)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>chain_context_intersects</c> (and <c>context_intersects</c> with empty backtrack and lookahead).</summary>
    private static bool ChainIntersects(ReadOnlySpan<byte> t, Set glyphs, int btCount, int bt, int inputCount, int input, int laCount, int la, in ContextData d)
    {
        bool btOk = ArrayIsSubsetOf(t, glyphs, btCount, bt, d.V, d.Format, d.Backtrack, d.BacktrackCache);
        bool inOk = ArrayIsSubsetOf(t, glyphs, inputCount > 0 ? inputCount - 1 : 0, input, d.V, d.Format, d.Input, d.InputCache);
        bool laOk = ArrayIsSubsetOf(t, glyphs, laCount, la, d.V, d.Format, d.Lookahead, d.LookaheadCache);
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
    private static void ContextClosureRecurseLookups(ClosureContext c, ReadOnlySpan<byte> t, int inputCount, int input, int v, int lookupCount, int records,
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
                    IntersectedGlyphs(t, format, data, c.Glyphs, Val(t, input + (int)((seqIndex - 1) * v), v), posGlyphs, classCache);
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
            ContextClosureRecurseLookups(c, t, inputCount, input, d.V, lookupCount, records, value, d.Format, d.Input, classCache);
        }
    }

    /// <summary>A Rule (or ChainRule) as offsets of its parts.</summary>
    private readonly struct RuleParts
    {
        public readonly int BtCount, Bt, InputCount, Input, LaCount, La, LookupCount, Records;

        /// <param name="v">The size of the rule's values (Types::HBUINT, or 16-bit classes).</param>
        public RuleParts(ReadOnlySpan<byte> t, int rule, bool chain, int v)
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
                Records = Input + (Math.Max(InputCount - 1, 0) * v);
                return;
            }
            BtCount = R.U16(t, rule);
            Bt = rule + 2;
            int i = Bt + (BtCount * v);
            InputCount = R.U16(t, i);
            Input = i + 2;
            int l = Input + (Math.Max(InputCount - 1, 0) * v);
            LaCount = R.U16(t, l);
            La = l + 2;
            int r = La + (LaCount * v);
            LookupCount = R.U16(t, r);
            Records = r + 2;
        }
    }

    /// <summary>A (chain) rule set with <paramref name="o"/>-byte rule offsets (RuleSetOf / ChainRuleSetOf).</summary>
    private static void RuleSetClosure(ClosureContext c, ReadOnlySpan<byte> t, int ruleSet, int o, bool chain, uint value, in ContextData d, Dictionary<uint, Set>? classCache)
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
            var r = new RuleParts(t, Off(t, ruleSet, 2 + (i * o), o), chain, d.V);
            ChainClosureLookup(c, t, r.BtCount, r.Bt, r.InputCount, r.Input, r.LaCount, r.La, r.LookupCount, r.Records, value, d, classCache);
        }
    }

    // Rule set offsets and rule values: RuleSet<Types> (context format 1/4) has 16-bit rule offsets and
    // Types::HBUINT glyphs, ClassRuleSet<Types> (2/5) Types::Offset rule offsets and 16-bit classes,
    // ChainRuleSet<Types> (chain 1/4) Types::Offset and Types::HBUINT, ChainClassRuleSet<Types> (chain 2/5)
    // Types::Offset and 16-bit classes. Format 3/6 coverage offsets are Types::Offset.

    private static void ContextClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int format, int w, int l)
    {
        switch (format)
        {
            case 1:
                Format1Closure(c, t, sub, chain: false, w, l);
                break;
            case 2:
            {
                int cov = Off(t, sub, 2, l);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                int classDef = Off(t, sub, 2 + l, l);
                int countAt = sub + 2 + (2 * l);
                uint n = Val(t, countAt, w);
                if (!c.SpendBudget(1, n) || !c.SpendBudget(2, 1 + ClassDefSet.RecordCount(t, classDef)))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
                var cache = new Set();
                ClassDefSet.IntersectedClasses(t, classDef, c.Glyphs, cache);
                var d = new ContextData(ContextFormat.ClassBasedContext, 0, classDef, 0, null, cache, null);
                ClassRuleSetsClosure(c, t, sub, countAt, w, w, classDef, chain: false, d);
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
                if (!c.SpendCoverages(t, sub, sub + 2, sub + 6, w))
                {
                    return;
                }
                Set cur = c.PushCurActiveGlyphs();
                CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
                int glyphCount = R.U16(t, sub + 2);
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null, w);
                ChainClosureLookup(c, t, 0, 0, glyphCount, sub + 6 + w, 0, 0, R.U16(t, sub + 4), sub + 6 + (glyphCount * w), 0, d, null);
                c.PopCurDoneGlyphs();
                break;
            }
            default:
                break;
        }
    }

    /// <summary>(Chain)ContextFormat1 closure: rule sets of the active coverage glyphs, by glyph value.</summary>
    private static void Format1Closure(ClosureContext c, ReadOnlySpan<byte> t, int sub, bool chain, int w, int l)
    {
        uint n = Val(t, sub + 2 + l, w);
        if (!c.SpendBudget(1, n))
        {
            return;
        }
        int cov = Off(t, sub, 2, l);
        int o = chain ? w : 2;
        Set cur = c.PushCurActiveGlyphs();
        CoverageSet.IntersectSet(t, cov, c.PreviousParentActiveGlyphs, cur);
        var d = new ContextData(ContextFormat.SimpleContext, 0, 0, 0, null, null, null, w);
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
                RuleSetClosure(c, t, Off(t, sub, 2 + l + w + (i * w), w), o, chain, g, d, null);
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
                RuleSetClosure(c, t, Off(t, sub, 2 + l + w + (i * w), w), o, chain, glyphs[i], d, null);
            }
        }
        c.PopCurDoneGlyphs();
    }

    /// <summary>
    /// (Chain)ContextFormat2 closure: the class rule sets of the active input classes; the rule set array's count
    /// has <paramref name="countSize"/> bytes, its offsets <paramref name="w"/>.
    /// </summary>
    private static void ClassRuleSetsClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int countAt, int countSize, int w, int inputClassDef, bool chain, in ContextData d)
    {
        var classCache = new Dictionary<uint, Set>();
        var activeClasses = new Set();
        ClassDefSet.IntersectedClasses(t, inputClassDef, c.ParentActiveGlyphs, activeClasses);
        uint n = Val(t, countAt, countSize);
        for (int i = 0; i < n; i++)
        {
            if (!activeClasses.Has((uint)i))
            {
                continue;
            }
            RuleSetClosure(c, t, Off(t, sub, countAt - sub + countSize + (i * w), w), w, chain, (uint)i, d, classCache);
        }
    }

    private static void ChainContextClosure(ClosureContext c, ReadOnlySpan<byte> t, int sub, int format, int w, int l)
    {
        switch (format)
        {
            case 1:
                Format1Closure(c, t, sub, chain: true, w, l);
                break;
            case 2:
            {
                int cov = Off(t, sub, 2, l);
                if (!CoverageSet.Intersects(t, cov, c.Glyphs))
                {
                    return;
                }
                int btCd = Off(t, sub, 2 + l, l), inCd = Off(t, sub, 2 + (2 * l), l), laCd = Off(t, sub, 2 + (3 * l), l);
                int countAt = sub + 2 + (4 * l);
                if (!c.SpendBudget(1, R.U16(t, countAt)) ||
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
                ClassRuleSetsClosure(c, t, sub, countAt, 2, w, inCd, chain: true, d);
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

    /// <summary><c>intersects (glyphs)</c> of a GSUB or GPOS subtable; an Extension dispatches to its subtable
    /// (<c>ExtensionFormat1::dispatch</c>).</summary>
    public static bool SubtableIntersects(ReadOnlySpan<byte> t, bool gsub, int type, int sub, Set glyphs)
    {
        if (sub == 0)
        {
            return false;
        }
        if (type == (gsub ? 7 : 9))
        {
            if (R.U16(t, sub) != 1)
            {
                return false;
            }
            type = R.U16(t, sub + 2);
            long o = (long)sub + R.U32(t, sub + 4);
            // An extension of an extension is not dispatched (ExtensionFormat1::dispatch refuses it).
            if (type == (gsub ? 7 : 9) || o > int.MaxValue)
            {
                return false;
            }
            sub = R.U32(t, sub + 4) == 0 ? 0 : (int)o;
            if (sub == 0)
            {
                return false;
            }
        }
        int format = Format(t, gsub, type, sub, out int w, out int l);
        if (IsContext(gsub, type))
        {
            return ContextIntersects(t, sub, format, w, l, glyphs);
        }
        if (IsChain(gsub, type))
        {
            return ChainContextIntersects(t, sub, format, w, l, glyphs);
        }
        if (SubtableCoverage(t, gsub, type, sub) < -1)
        {
            return false;
        }
        int cov = Off(t, sub, 2, l);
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
                    uint n = Val(t, sub + 2 + l, w);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        if (!glyphs.Has(cg[i]))
                        {
                            continue;
                        }
                        int set = Off(t, sub, 2 + l + w + (i * w), w);
                        int m = set == 0 ? 0 : R.U16(t, set);
                        for (int k = 0; k < m; k++)
                        {
                            if (LigatureIntersects(t, Off(t, set, 2 + (k * w), w), glyphs, w))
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
                    int backtrack = sub + 2 + l;
                    int lookahead = backtrack + 2 + (R.U16(t, backtrack) * w);
                    for (int i = 0, n = R.U16(t, backtrack); i < n; i++)
                    {
                        if (!CoverageSet.Intersects(t, Off(t, sub, backtrack + 2 + (i * w) - sub, w), glyphs))
                        {
                            return false;
                        }
                    }
                    for (int i = 0, n = R.U16(t, lookahead); i < n; i++)
                    {
                        if (!CoverageSet.Intersects(t, Off(t, sub, lookahead + 2 + (i * w) - sub, w), glyphs))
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
                return PairPosFormat1Intersects(t, sub, cov, w, l, glyphs);
            case 2:
                // PairPosFormat2_4: format, coverage, two value formats, classDef1, classDef2.
                return CoverageSet.Intersects(t, cov, glyphs) && ClassDefSet.Intersects(t, Off(t, sub, 6 + (2 * l), l), glyphs);
            case 4 or 5 or 6:
                return CoverageSet.Intersects(t, cov, glyphs) && CoverageSet.Intersects(t, Off(t, sub, 2 + l, l), glyphs);
            default:
                return false;
        }
    }

    private static int ValueRecordSize(uint format) => System.Numerics.BitOperations.PopCount(format & 0xFF) * 2;

    private static bool PairPosFormat1Intersects(ReadOnlySpan<byte> t, int sub, int cov, int w, int l, Set glyphs)
    {
        int formats = sub + 2 + l;
        int array = formats + 4;
        uint n = Val(t, array, w);
        int recordSize = w + ValueRecordSize(R.U16(t, formats)) + ValueRecordSize(R.U16(t, formats + 2));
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
                if ((uint)i < n && PairSetIntersects(t, Off(t, sub, array - sub + w + (i * w), w), recordSize, w, glyphs))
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
            if (glyphs.Has(cg[i]) && PairSetIntersects(t, Off(t, sub, array - sub + w + (i * w), w), recordSize, w, glyphs))
            {
                return true;
            }
        }
        return false;
    }

    private static bool PairSetIntersects(ReadOnlySpan<byte> t, int set, int recordSize, int w, Set glyphs)
    {
        uint n = set == 0 ? 0 : Val(t, set, w);
        for (int i = 0; i < n; i++)
        {
            if (glyphs.Has(Val(t, set + w + (i * recordSize), w)))
            {
                return true;
            }
        }
        return false;
    }

    private static bool RuleSetIntersects(ReadOnlySpan<byte> t, int ruleSet, int o, bool chain, Set glyphs, in ContextData d)
    {
        int n = ruleSet == 0 ? 0 : R.U16(t, ruleSet);
        for (int i = 0; i < n; i++)
        {
            var r = new RuleParts(t, Off(t, ruleSet, 2 + (i * o), o), chain, d.V);
            if (ChainIntersects(t, glyphs, r.BtCount, r.Bt, r.InputCount, r.Input, r.LaCount, r.La, d))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Format1Intersects(ReadOnlySpan<byte> t, int sub, bool chain, int w, int l, Set glyphs)
    {
        var d = new ContextData(ContextFormat.SimpleContext, 0, 0, 0, null, null, null, w);
        var cg = new List<uint>();
        CoverageSet.Iterate(t, Off(t, sub, 2, l), cg);
        uint n = Val(t, sub + 2 + l, w);
        for (int i = 0; i < cg.Count && i < n; i++)
        {
            if (glyphs.Has(cg[i]) && RuleSetIntersects(t, Off(t, sub, 2 + l + w + (i * w), w), chain ? w : 2, chain, glyphs, d))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Format2Intersects(ReadOnlySpan<byte> t, int sub, int countAt, int countSize, int w, int l, int inputClassDef, bool chain, Set glyphs, in ContextData d)
    {
        int cov = Off(t, sub, 2, l);
        var retained = new Set();
        CoverageSet.IntersectSet(t, cov, glyphs, retained);
        var coverageGlyphClasses = new Set();
        ClassDefSet.IntersectedClasses(t, inputClassDef, retained, coverageGlyphClasses);
        uint n = Val(t, countAt, countSize);
        for (int i = 0; i < n; i++)
        {
            if (coverageGlyphClasses.Has((uint)i) && RuleSetIntersects(t, Off(t, sub, countAt - sub + countSize + (i * w), w), w, chain, glyphs, d))
            {
                return true;
            }
        }
        return false;
    }

    private static bool ContextIntersects(ReadOnlySpan<byte> t, int sub, int format, int w, int l, Set glyphs)
    {
        switch (format)
        {
            case 1:
                return Format1Intersects(t, sub, chain: false, w, l, glyphs);
            case 2:
            {
                if (!CoverageSet.Intersects(t, Off(t, sub, 2, l), glyphs))
                {
                    return false;
                }
                int cd = Off(t, sub, 2 + l, l);
                var cache = new Set();
                ClassDefSet.IntersectedClasses(t, cd, glyphs, cache);
                return Format2Intersects(t, sub, sub + 2 + (2 * l), w, w, l, cd, chain: false, glyphs, new ContextData(ContextFormat.ClassBasedContext, 0, cd, 0, null, cache, null));
            }
            case 3:
            {
                if (!CoverageSet.Intersects(t, Off(t, sub, 6, w), glyphs))
                {
                    return false;
                }
                var d = new ContextData(ContextFormat.CoverageBasedContext, sub, sub, sub, null, null, null, w);
                return ChainIntersects(t, glyphs, 0, 0, R.U16(t, sub + 2), sub + 6 + w, 0, 0, d);
            }
            default:
                return false;
        }
    }

    private static bool ChainContextIntersects(ReadOnlySpan<byte> t, int sub, int format, int w, int l, Set glyphs)
    {
        switch (format)
        {
            case 1:
                return Format1Intersects(t, sub, chain: true, w, l, glyphs);
            case 2:
            {
                if (!CoverageSet.Intersects(t, Off(t, sub, 2, l), glyphs))
                {
                    return false;
                }
                ContextData d = ChainClassData(t, sub, l, glyphs);
                return Format2Intersects(t, sub, sub + 2 + (4 * l), 2, w, l, d.Input, chain: true, glyphs, d);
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

    private static ContextData ChainClassData(ReadOnlySpan<byte> t, int sub, int l, Set glyphs)
    {
        int btCd = Off(t, sub, 2 + l, l), inCd = Off(t, sub, 2 + (2 * l), l), laCd = Off(t, sub, 2 + (3 * l), l);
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

    private static void RuleSetClosureLookups(ClosureLookupsContext c, ReadOnlySpan<byte> t, int ruleSet, int o, bool chain, in ContextData d)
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
            var r = new RuleParts(t, Off(t, ruleSet, 2 + (i * o), o), chain, d.V);
            if (!ChainIntersects(t, c.Glyphs, r.BtCount, r.Bt, r.InputCount, r.Input, r.LaCount, r.La, d))
            {
                continue;
            }
            RecurseRecords(c, t, r.LookupCount, r.Records);
        }
    }

    private static void ContextClosureLookups(ClosureLookupsContext c, ReadOnlySpan<byte> t, int sub, bool chain)
    {
        bool gsub = c.Table.IsGsub;
        int type = chain ? (gsub ? 6 : 8) : (gsub ? 5 : 7);
        int format = Format(t, gsub, type, sub, out int w, out int l);
        switch (format)
        {
            case 1:
            {
                var d = new ContextData(ContextFormat.SimpleContext, 0, 0, 0, null, null, null, w);
                var cg = new List<uint>();
                CoverageSet.Iterate(t, Off(t, sub, 2, l), cg);
                uint n = Val(t, sub + 2 + l, w);
                for (int i = 0; i < cg.Count && i < n; i++)
                {
                    if (c.Glyphs.Has(cg[i]))
                    {
                        RuleSetClosureLookups(c, t, Off(t, sub, 2 + l + w + (i * w), w), chain ? w : 2, chain, d);
                    }
                }
                break;
            }
            case 2:
            {
                if (!CoverageSet.Intersects(t, Off(t, sub, 2, l), c.Glyphs))
                {
                    return;
                }
                ContextData d;
                int countAt, countSize;
                if (chain)
                {
                    d = ChainClassData(t, sub, l, c.Glyphs);
                    countAt = sub + 2 + (4 * l);
                    countSize = 2;
                }
                else
                {
                    int cd = Off(t, sub, 2 + l, l);
                    var cache = new Set();
                    ClassDefSet.IntersectedClasses(t, cd, c.Glyphs, cache);
                    d = new ContextData(ContextFormat.ClassBasedContext, 0, cd, 0, null, cache, null);
                    countAt = sub + 2 + (2 * l);
                    countSize = w;
                }
                uint n = Val(t, countAt, countSize);
                for (int i = 0; i < n; i++)
                {
                    if (d.InputCache!.Has((uint)i))
                    {
                        RuleSetClosureLookups(c, t, Off(t, sub, countAt - sub + countSize + (i * w), w), w, chain, d);
                    }
                }
                break;
            }
            case 3:
            {
                if (chain ? !ChainContextIntersects(t, sub, 3, w, l, c.Glyphs) : !ContextIntersects(t, sub, 3, w, l, c.Glyphs))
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
                    RecurseRecords(c, t, R.U16(t, sub + 4), sub + 6 + (R.U16(t, sub + 2) * w));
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

    /// <summary>Adds <paramref name="count"/> <paramref name="w"/>-byte values, <paramref name="stride"/> bytes apart.</summary>
    private static void AddArray(Set? s, ReadOnlySpan<byte> t, int values, int count, int stride = 2, int w = 2)
    {
        if (s is null)
        {
            return;
        }
        for (int i = 0; i < count; i++)
        {
            s.Add(Val(t, values + (i * stride), w));
        }
    }

    private static void SubtableCollectGlyphs(CollectGlyphsContext c, ReadOnlySpan<byte> t, int type, int sub)
    {
        bool gsub = c.Table.IsGsub;
        int format = Format(t, gsub, type, sub, out int w, out int l);
        if (IsContext(gsub, type) || IsChain(gsub, type))
        {
            ContextCollectGlyphs(c, t, sub, format, w, l, IsChain(gsub, type));
            return;
        }
        if (SubtableCoverage(t, gsub, type, sub) < -1)
        {
            return;
        }
        int cov = Off(t, sub, 2, l);
        if (!CoverageSet.Collect(t, cov, c.Input))
        {
            return;
        }
        int array = sub + 2 + l; // the Types::ArrayOf (or value) after format and coverage
        if (gsub)
        {
            var cg = new List<uint>();
            switch (type)
            {
                case 1 when format == 1:
                {
                    uint d = Val(t, array, w);
                    uint mask = (1u << (8 * w)) - 1;
                    CoverageSet.Iterate(t, cov, cg);
                    foreach (uint g in cg)
                    {
                        c.Output?.Add((g + d) & mask);
                    }
                    break;
                }
                case 1:
                {
                    CoverageSet.Iterate(t, cov, cg);
                    uint n = Val(t, array, w);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        c.Output?.Add(Val(t, array + w + (i * w), w));
                    }
                    break;
                }
                case 2 or 3:
                {
                    CoverageSet.Iterate(t, cov, cg);
                    uint n = Val(t, array, w);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        int arr = Off(t, sub, array - sub + w + (i * w), w);
                        AddArray(c.Output, t, arr + 2, arr == 0 ? 0 : R.U16(t, arr), w, w);
                    }
                    break;
                }
                case 4:
                {
                    CoverageSet.Iterate(t, cov, cg);
                    uint n = Val(t, array, w);
                    for (int i = 0; i < cg.Count && i < n; i++)
                    {
                        int set = Off(t, sub, array - sub + w + (i * w), w);
                        int m = set == 0 ? 0 : R.U16(t, set);
                        for (int k = 0; k < m; k++)
                        {
                            int lig = Off(t, set, 2 + (k * w), w);
                            int comps = lig == 0 ? 0 : R.U16(t, lig + w);
                            AddArray(c.Input, t, lig + w + 2, Math.Max(comps - 1, 0), w, w);
                            c.Output?.Add(lig == 0 ? 0u : Val(t, lig, w));
                        }
                    }
                    break;
                }
                case 8:
                {
                    int backtrack = array;
                    for (int i = 0, n = R.U16(t, backtrack); i < n; i++)
                    {
                        if (!CoverageSet.Collect(t, Off(t, sub, backtrack + 2 + (i * w) - sub, w), c.Before))
                        {
                            return;
                        }
                    }
                    int lookahead = backtrack + 2 + (R.U16(t, backtrack) * w);
                    for (int i = 0, n = R.U16(t, lookahead); i < n; i++)
                    {
                        if (!CoverageSet.Collect(t, Off(t, sub, lookahead + 2 + (i * w) - sub, w), c.After))
                        {
                            return;
                        }
                    }
                    int substitute = lookahead + 2 + (R.U16(t, lookahead) * w);
                    AddArray(c.Output, t, substitute + w, (int)Val(t, substitute, w), w, w);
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
                int recordSize = w + ValueRecordSize(R.U16(t, array)) + ValueRecordSize(R.U16(t, array + 2));
                int sets = array + 4;
                for (int i = 0, n = (int)Val(t, sets, w); i < n; i++)
                {
                    int set = Off(t, sub, sets - sub + w + (i * w), w);
                    AddArray(c.Input, t, set + w, set == 0 ? 0 : (int)Val(t, set, w), recordSize, w);
                }
                break;
            }
            case 2:
                ClassDefSet.CollectCoverage(t, Off(t, sub, 6 + (2 * l), l), c.Input);
                break;
            case 4 or 5 or 6:
                CoverageSet.Collect(t, Off(t, sub, 2 + l, l), c.Input);
                break;
            default:
                break;
        }
    }

    private static void CollectValues(Set? s, ReadOnlySpan<byte> t, int count, int values, int v, ContextFormat format, int data)
    {
        if (s is null)
        {
            return;
        }
        for (int i = 0; i < count; i++)
        {
            uint value = Val(t, values + (i * v), v);
            if (format == ContextFormat.CoverageBasedContext)
            {
                CoverageSet.Collect(t, value == 0 ? 0 : data + (int)value, s);
            }
            else
            {
                s.Add(value);
            }
        }
    }

    private static void CollectRule(CollectGlyphsContext c, ReadOnlySpan<byte> t, in RuleParts r, int v, ContextFormat format, int data)
    {
        CollectValues(c.Before, t, r.BtCount, r.Bt, v, format, data);
        CollectValues(c.Input, t, Math.Max(r.InputCount - 1, 0), r.Input, v, format, data);
        CollectValues(c.After, t, r.LaCount, r.La, v, format, data);
        for (int i = 0; i < r.LookupCount; i++)
        {
            c.Recurse(R.U16(t, r.Records + (i * 4) + 2));
        }
    }

    /// <summary>
    /// The rule sets of a (chain) context format 1/2 subtable: a <paramref name="countSize"/>-byte count of
    /// <paramref name="w"/>-byte rule set offsets, rule sets of <paramref name="o"/>-byte rule offsets and
    /// rules of <paramref name="v"/>-byte values.
    /// </summary>
    private static void CollectRuleSets(CollectGlyphsContext c, ReadOnlySpan<byte> t, int sub, int countAt, int countSize, int w, int o, int v, bool chain)
    {
        for (int i = 0, n = (int)Val(t, countAt, countSize); i < n; i++)
        {
            int ruleSet = Off(t, sub, countAt - sub + countSize + (i * w), w);
            for (int k = 0, m = ruleSet == 0 ? 0 : R.U16(t, ruleSet); k < m; k++)
            {
                var r = new RuleParts(t, Off(t, ruleSet, 2 + (k * o), o), chain, v);
                CollectRule(c, t, r, v, ContextFormat.SimpleContext, 0);
            }
        }
    }

    private static void ContextCollectGlyphs(CollectGlyphsContext c, ReadOnlySpan<byte> t, int sub, int format, int w, int l, bool chain)
    {
        switch (format)
        {
            case 1:
                CoverageSet.Collect(t, Off(t, sub, 2, l), c.Input);
                CollectRuleSets(c, t, sub, sub + 2 + l, w, w, chain ? w : 2, w, chain);
                break;
            case 2:
            {
                CoverageSet.Collect(t, Off(t, sub, 2, l), c.Input);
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
                if (chain)
                {
                    CollectRuleSets(c, t, sub, sub + 2 + (4 * l), 2, w, w, 2, chain);
                }
                else
                {
                    CollectRuleSets(c, t, sub, sub + 2 + (2 * l), w, w, w, 2, chain);
                }
                c.Before = before;
                c.Input = input;
                c.After = after;
                if (chain)
                {
                    ClassDefSet.CollectClasses(t, Off(t, sub, 2 + l, l), c.Before, btClasses);
                    ClassDefSet.CollectClasses(t, Off(t, sub, 2 + (2 * l), l), c.Input, inClasses);
                    ClassDefSet.CollectClasses(t, Off(t, sub, 2 + (3 * l), l), c.After, laClasses);
                }
                else
                {
                    ClassDefSet.CollectClasses(t, Off(t, sub, 2 + l, l), c.Input, inClasses);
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
                    CoverageSet.Collect(t, Off(t, sub, 6, w), c.Input);
                    int glyphCount = R.U16(t, sub + 2);
                    CollectValues(c.Input, t, Math.Max(glyphCount - 1, 0), sub + 6 + w, w, ContextFormat.CoverageBasedContext, sub);
                    int records = sub + 6 + (glyphCount * w);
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
        CollectValues(c.Before, t, p.BtCount, p.Bt, 2, ContextFormat.CoverageBasedContext, sub);
        CollectValues(c.Input, t, Math.Max(p.InputCount - 1, 0), p.Input + 2, 2, ContextFormat.CoverageBasedContext, sub);
        CollectValues(c.After, t, p.LaCount, p.La, 2, ContextFormat.CoverageBasedContext, sub);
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
