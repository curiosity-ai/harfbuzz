// Port of hb-set.h / hb-set.cc over hb-bit-set.hh, hb-bit-page.hh and hb-bit-set-invertible.hh.
using System.Collections;
using System.Numerics;

namespace HarfBuzz;

/// <summary>
/// A set of 32-bit integers (glyph ids, code points, lookup or feature indices; <c>hb_set_t</c>): a
/// sorted list of 512-bit pages, with an inversion flag so the complement of a sparse set is cheap.
/// <see cref="Invalid"/> (0xFFFFFFFF) is never a member. Not thread-safe for writes.
/// </summary>
public sealed class Set : IEnumerable<uint>, IEquatable<Set>
{
    /// <summary><c>HB_SET_VALUE_INVALID</c>.</summary>
    public const uint Invalid = uint.MaxValue;

    private const int PageBits = 512;
    private const int PageShift = 9;
    private const int Elts = PageBits / 64;

    private uint[] _majors = [];
    private ulong[][] _pages = [];
    private int _count;
    private bool _inverted;

    public Set() { }

    /// <summary>A set holding <paramref name="values"/>.</summary>
    public Set(IEnumerable<uint> values)
    {
        foreach (uint v in values)
        {
            Add(v);
        }
    }

    /// <summary>A copy of <paramref name="other"/> (<c>hb_set_copy</c>).</summary>
    public Set Copy()
    {
        var s = new Set();
        s.SetFrom(this);
        return s;
    }

    // ---- Pages.

    private static uint Major(uint g) => g >> PageShift;

    private static uint MajorStart(uint m) => m << PageShift;

    private int FindPage(uint major)
    {
        int lo = 0, hi = _count - 1;
        while (lo <= hi)
        {
            int mid = (int)((uint)(lo + hi) >> 1);
            uint m = _majors[mid];
            if (m < major)
            {
                lo = mid + 1;
            }
            else if (m > major)
            {
                hi = mid - 1;
            }
            else
            {
                return mid;
            }
        }
        return ~lo;
    }

    private ulong[]? PageFor(uint g)
    {
        int i = FindPage(Major(g));
        return i >= 0 ? _pages[i] : null;
    }

    private ulong[] PageForInsert(uint g)
    {
        uint major = Major(g);
        int i = FindPage(major);
        if (i >= 0)
        {
            return _pages[i];
        }
        i = ~i;
        if (_count == _majors.Length)
        {
            int n = Math.Max(4, _count * 2);
            Array.Resize(ref _majors, n);
            Array.Resize(ref _pages, n);
        }
        Array.Copy(_majors, i, _majors, i + 1, _count - i);
        Array.Copy(_pages, i, _pages, i + 1, _count - i);
        var page = new ulong[Elts];
        _majors[i] = major;
        _pages[i] = page;
        _count++;
        return page;
    }

    private static void PageSet(ulong[] p, uint g, bool v)
    {
        int bit = (int)(g & (PageBits - 1));
        ulong mask = 1UL << (bit & 63);
        if (v)
        {
            p[bit >> 6] |= mask;
        }
        else
        {
            p[bit >> 6] &= ~mask;
        }
    }

    private static void PageSetRange(ulong[] p, uint a, uint b, bool v)
    {
        int ra = (int)(a & (PageBits - 1)), rb = (int)(b & (PageBits - 1));
        int ea = ra >> 6, eb = rb >> 6;
        ulong ma = ulong.MaxValue << (ra & 63);
        ulong mb = ulong.MaxValue >> (63 - (rb & 63));
        for (int e = ea; e <= eb; e++)
        {
            ulong m = ulong.MaxValue;
            if (e == ea)
            {
                m &= ma;
            }
            if (e == eb)
            {
                m &= mb;
            }
            if (v)
            {
                p[e] |= m;
            }
            else
            {
                p[e] &= ~m;
            }
        }
    }

    private static bool PageIsEmpty(ulong[] p)
    {
        foreach (ulong w in p)
        {
            if (w != 0)
            {
                return false;
            }
        }
        return true;
    }

    private static int PagePopulation(ulong[] p)
    {
        int n = 0;
        foreach (ulong w in p)
        {
            n += BitOperations.PopCount(w);
        }
        return n;
    }

    /// <summary>The first bit at or after <paramref name="bit"/> in the page, or -1.</summary>
    private static int PageNext(ulong[] p, int bit)
    {
        if (bit >= PageBits)
        {
            return -1;
        }
        int e = bit >> 6;
        ulong w = p[e] & (ulong.MaxValue << (bit & 63));
        while (true)
        {
            if (w != 0)
            {
                return (e << 6) + BitOperations.TrailingZeroCount(w);
            }
            if (++e == Elts)
            {
                return -1;
            }
            w = p[e];
        }
    }

    /// <summary>The last bit at or before <paramref name="bit"/> in the page, or -1.</summary>
    private static int PagePrevious(ulong[] p, int bit)
    {
        if (bit < 0)
        {
            return -1;
        }
        int e = bit >> 6;
        ulong w = p[e] & (ulong.MaxValue >> (63 - (bit & 63)));
        while (true)
        {
            if (w != 0)
            {
                return (e << 6) + 63 - BitOperations.LeadingZeroCount(w);
            }
            if (--e < 0)
            {
                return -1;
            }
            w = p[e];
        }
    }

    // ---- The underlying (non-inverted) bit set: hb_bit_set_t.

    private void SAdd(uint g)
    {
        if (g != Invalid)
        {
            PageSet(PageForInsert(g), g, true);
        }
    }

    private void SDel(uint g)
    {
        ulong[]? p = PageFor(g);
        if (p is not null)
        {
            PageSet(p, g, false);
        }
    }

    private bool SAddRange(uint a, uint b)
    {
        if (a > b || a == Invalid || b == Invalid)
        {
            return false;
        }
        uint ma = Major(a), mb = Major(b);
        if (ma == mb)
        {
            PageSetRange(PageForInsert(a), a, b, true);
            return true;
        }
        PageSetRange(PageForInsert(a), a, MajorStart(ma + 1) - 1, true);
        for (uint m = ma + 1; m < mb; m++)
        {
            Array.Fill(PageForInsert(MajorStart(m)), ulong.MaxValue);
        }
        PageSetRange(PageForInsert(b), MajorStart(mb), b, true);
        return true;
    }

    private void SDelRange(uint a, uint b)
    {
        if (a > b || a == Invalid)
        {
            return;
        }
        // Clear partial pages, then drop whole pages in [a, b].
        for (int i = 0; i < _count; i++)
        {
            uint start = MajorStart(_majors[i]);
            uint end = start + (PageBits - 1);
            if (end < a || start > b)
            {
                continue;
            }
            PageSetRange(_pages[i], Math.Max(a, start), Math.Min(b, end), false);
        }
        int w = 0;
        for (int i = 0; i < _count; i++)
        {
            uint start = MajorStart(_majors[i]);
            uint end = start + (PageBits - 1);
            if (start >= a && end <= b)
            {
                continue;
            }
            _majors[w] = _majors[i];
            _pages[w] = _pages[i];
            w++;
        }
        Array.Clear(_pages, w, _count - w);
        _count = w;
    }

    private bool SGet(uint g)
    {
        ulong[]? p = PageFor(g);
        return p is not null && (p[(g & (PageBits - 1)) >> 6] & (1UL << (int)(g & 63))) != 0;
    }

    private uint SPopulation()
    {
        uint n = 0;
        for (int i = 0; i < _count; i++)
        {
            n += (uint)PagePopulation(_pages[i]);
        }
        return n;
    }

    private bool SNext(ref uint codepoint)
    {
        uint start = codepoint == Invalid ? 0 : codepoint + 1;
        if (codepoint != Invalid && start == Invalid)
        {
            codepoint = Invalid;
            return false;
        }
        int i = FindPage(Major(start));
        int bit = (int)(start & (PageBits - 1));
        if (i < 0)
        {
            i = ~i;
            bit = 0;
        }
        for (; i < _count; i++, bit = 0)
        {
            int b = PageNext(_pages[i], bit);
            if (b >= 0)
            {
                codepoint = MajorStart(_majors[i]) + (uint)b;
                return true;
            }
        }
        codepoint = Invalid;
        return false;
    }

    private bool SPrevious(ref uint codepoint)
    {
        if (codepoint == 0)
        {
            codepoint = Invalid;
            return false;
        }
        uint start = codepoint == Invalid ? Invalid - 1 : codepoint - 1;
        int i = FindPage(Major(start));
        int bit = (int)(start & (PageBits - 1));
        if (i < 0)
        {
            i = ~i - 1;
            bit = PageBits - 1;
        }
        for (; i >= 0; i--, bit = PageBits - 1)
        {
            int b = PagePrevious(_pages[i], bit);
            if (b >= 0)
            {
                codepoint = MajorStart(_majors[i]) + (uint)b;
                return true;
            }
        }
        codepoint = Invalid;
        return false;
    }

    private bool SNextRange(ref uint first, ref uint last)
    {
        uint i = last;
        if (!SNext(ref i))
        {
            first = last = Invalid;
            return false;
        }
        first = last = i;
        while (last != Invalid - 1 && SGet(last + 1))
        {
            // Skip whole 64-bit words of the run.
            uint n = last + 1;
            ulong[]? p = PageFor(n);
            if ((n & 63) == 0 && p is not null && p[(n & (PageBits - 1)) >> 6] == ulong.MaxValue && n + 63 < Invalid)
            {
                last = n + 63;
            }
            else
            {
                last = n;
            }
        }
        return true;
    }

    private bool SPreviousRange(ref uint first, ref uint last)
    {
        uint i = first;
        if (!SPrevious(ref i))
        {
            first = last = Invalid;
            return false;
        }
        first = last = i;
        while (first != 0 && SGet(first - 1))
        {
            uint n = first - 1;
            ulong[]? p = PageFor(n);
            if ((n & 63) == 63 && p is not null && p[(n & (PageBits - 1)) >> 6] == ulong.MaxValue)
            {
                first = n - 63;
            }
            else
            {
                first = n;
            }
        }
        return true;
    }

    private bool SIsSubset(Set larger)
    {
        for (int i = 0; i < _count; i++)
        {
            ulong[] p = _pages[i];
            int j = larger.FindPage(_majors[i]);
            ulong[]? q = j >= 0 ? larger._pages[j] : null;
            for (int e = 0; e < Elts; e++)
            {
                if ((p[e] & ~(q is null ? 0 : q[e])) != 0)
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool SIntersects(Set other)
    {
        for (int i = 0; i < _count; i++)
        {
            int j = other.FindPage(_majors[i]);
            if (j < 0)
            {
                continue;
            }
            ulong[] p = _pages[i], q = other._pages[j];
            for (int e = 0; e < Elts; e++)
            {
                if ((p[e] & q[e]) != 0)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool SIsEqual(Set other)
    {
        int a = 0, b = 0;
        while (a < _count || b < other._count)
        {
            if (a < _count && PageIsEmpty(_pages[a]))
            {
                a++;
                continue;
            }
            if (b < other._count && PageIsEmpty(other._pages[b]))
            {
                b++;
                continue;
            }
            if (a == _count || b == other._count || _majors[a] != other._majors[b] || !_pages[a].AsSpan().SequenceEqual(other._pages[b]))
            {
                return false;
            }
            a++;
            b++;
        }
        return true;
    }

    private enum Op : byte { Or, And, Gt, Lt, Xor }

    private static ulong Apply(Op op, ulong a, ulong b) => op switch
    {
        Op.Or => a | b,
        Op.And => a & b,
        Op.Gt => a & ~b,
        Op.Lt => ~a & b,
        Op.Xor => a ^ b,
    };

    /// <summary><c>hb_bit_set_t::process</c>: combines the pages of both sets with <paramref name="op"/>.</summary>
    private void Process(Op op, Set other)
    {
        // A page missing on one side is all zeros there; op(0, 0) is 0 for every op.
        var majors = new List<uint>(_count + other._count);
        var pages = new List<ulong[]>(_count + other._count);
        int a = 0, b = 0;
        while (a < _count || b < other._count)
        {
            uint ma = a < _count ? _majors[a] : uint.MaxValue;
            uint mb = b < other._count ? other._majors[b] : uint.MaxValue;
            ulong[]? pa = null, pb = null;
            uint m;
            if (a < _count && (b == other._count || ma <= mb))
            {
                m = ma;
                pa = _pages[a++];
                if (b < other._count && mb == m)
                {
                    pb = other._pages[b++];
                }
            }
            else
            {
                m = mb;
                pb = other._pages[b++];
            }
            var r = new ulong[Elts];
            bool any = false;
            for (int e = 0; e < Elts; e++)
            {
                r[e] = Apply(op, pa is null ? 0 : pa[e], pb is null ? 0 : pb[e]);
                any |= r[e] != 0;
            }
            if (any)
            {
                majors.Add(m);
                pages.Add(r);
            }
        }
        _majors = [.. majors];
        _pages = [.. pages];
        _count = _majors.Length;
    }

    // ---- Public API: hb_bit_set_invertible_t.

    /// <summary>Removes every member and the inversion (<c>hb_set_clear</c>).</summary>
    public void Clear()
    {
        _majors = [];
        _pages = [];
        _count = 0;
        _inverted = false;
    }

    /// <summary>True when the set has no member (<c>hb_set_is_empty</c>).</summary>
    public bool IsEmpty => Min == Invalid;

    /// <summary>Complements the set (<c>hb_set_invert</c>).</summary>
    public void Invert() => _inverted = !_inverted;

    /// <summary>The number of allocated pages (<c>get_page_count</c>; budgets charge for memory by it).</summary>
    internal int PageCount => _count;

    /// <summary><c>hb_set_is_inverted</c>.</summary>
    public bool IsInverted => _inverted;

    /// <summary><c>hb_set_has</c>.</summary>
    public bool Contains(uint codepoint) => SGet(codepoint) ^ _inverted;

    /// <summary><c>hb_set_has</c>.</summary>
    public bool Has(uint codepoint) => Contains(codepoint);

    /// <summary><c>hb_set_add</c>.</summary>
    public void Add(uint codepoint)
    {
        if (_inverted)
        {
            SDel(codepoint);
        }
        else
        {
            SAdd(codepoint);
        }
    }

    /// <summary>Adds <paramref name="first"/>..<paramref name="last"/> inclusive (<c>hb_set_add_range</c>).</summary>
    public bool AddRange(uint first, uint last)
    {
        if (_inverted)
        {
            SDelRange(first, last);
            return true;
        }
        return SAddRange(first, last);
    }

    /// <summary>
    /// Adds sorted values (<c>hb_set_add_sorted_array</c>); stops and returns false at the first value
    /// smaller than its predecessor.
    /// </summary>
    public bool AddSorted(ReadOnlySpan<uint> sorted)
    {
        uint last = 0;
        foreach (uint g in sorted)
        {
            if (g < last)
            {
                return false;
            }
            last = g;
            Add(g);
        }
        return true;
    }

    /// <summary>Adds every value (<c>hb_set_add_array</c>-like).</summary>
    public void Add(ReadOnlySpan<uint> values)
    {
        foreach (uint g in values)
        {
            Add(g);
        }
    }

    /// <summary><c>hb_set_del</c>.</summary>
    public void Remove(uint codepoint)
    {
        if (_inverted)
        {
            SAdd(codepoint);
        }
        else
        {
            SDel(codepoint);
        }
    }

    /// <summary><c>hb_set_del_range</c>.</summary>
    public void RemoveRange(uint first, uint last)
    {
        if (_inverted)
        {
            SAddRange(first, last);
        }
        else
        {
            SDelRange(first, last);
        }
    }

    /// <summary>The number of members (<c>hb_set_get_population</c>); an inverted set counts its complement.</summary>
    public uint Population => _inverted ? Invalid - SPopulation() : SPopulation();

    /// <summary>The smallest member, or <see cref="Invalid"/> (<c>hb_set_get_min</c>).</summary>
    public uint Min
    {
        get
        {
            uint v = Invalid;
            Next(ref v);
            return v;
        }
    }

    /// <summary>The largest member, or <see cref="Invalid"/> (<c>hb_set_get_max</c>).</summary>
    public uint Max
    {
        get
        {
            uint v = Invalid;
            Previous(ref v);
            return v;
        }
    }

    /// <summary>
    /// Moves <paramref name="codepoint"/> to the next member (<c>hb_set_next</c>); start with
    /// <see cref="Invalid"/>. Returns false (and sets <see cref="Invalid"/>) past the last one.
    /// </summary>
    public bool Next(ref uint codepoint)
    {
        if (!_inverted)
        {
            return SNext(ref codepoint);
        }
        uint old = codepoint;
        if (old + 1 == Invalid)
        {
            codepoint = Invalid;
            return false;
        }
        uint v = old;
        SNext(ref v);
        if (old + 1 < v)
        {
            codepoint = old + 1;
            return true;
        }
        v = old;
        SNextRange(ref old, ref v);
        codepoint = v + 1;
        return codepoint != Invalid;
    }

    /// <summary>Moves <paramref name="codepoint"/> to the previous member (<c>hb_set_previous</c>).</summary>
    public bool Previous(ref uint codepoint)
    {
        if (!_inverted)
        {
            return SPrevious(ref codepoint);
        }
        uint old = codepoint;
        if (old - 1 == Invalid)
        {
            codepoint = Invalid;
            return false;
        }
        uint v = old;
        SPrevious(ref v);
        if (old - 1 > v || v == Invalid)
        {
            codepoint = old - 1;
            return true;
        }
        v = old;
        SPreviousRange(ref v, ref old);
        codepoint = v - 1;
        return codepoint != Invalid;
    }

    /// <summary>
    /// The next run of consecutive members after <paramref name="last"/> (<c>hb_set_next_range</c>);
    /// start with <see cref="Invalid"/>.
    /// </summary>
    public bool NextRange(ref uint first, ref uint last)
    {
        if (!_inverted)
        {
            return SNextRange(ref first, ref last);
        }
        if (!Next(ref last))
        {
            last = first = Invalid;
            return false;
        }
        first = last;
        SNext(ref last);
        --last;
        return true;
    }

    /// <summary>The previous run of consecutive members before <paramref name="first"/> (<c>hb_set_previous_range</c>).</summary>
    public bool PreviousRange(ref uint first, ref uint last)
    {
        if (!_inverted)
        {
            return SPreviousRange(ref first, ref last);
        }
        if (!Previous(ref first))
        {
            last = first = Invalid;
            return false;
        }
        last = first;
        SPrevious(ref first);
        ++first;
        return true;
    }

    /// <summary>
    /// Writes the members after <paramref name="codepoint"/> (or from the start for <see cref="Invalid"/>)
    /// into <paramref name="output"/>; returns how many (<c>hb_set_next_many</c>).
    /// </summary>
    public int NextMany(uint codepoint, Span<uint> output)
    {
        int n = 0;
        uint v = codepoint;
        while (n < output.Length && Next(ref v))
        {
            output[n++] = v;
        }
        return n;
    }

    /// <summary>The single member, when the set has exactly one.</summary>
    public bool TryGetSingleton(out uint codepoint)
    {
        codepoint = Min;
        return codepoint != Invalid && Population == 1;
    }

    /// <summary>True when some member lies in <paramref name="first"/>..<paramref name="last"/>.</summary>
    public bool Intersects(uint first, uint last)
    {
        uint c = first - 1;
        return Next(ref c) && c <= last;
    }

    /// <summary><c>hb_set_intersects</c>.</summary>
    public bool Intersects(Set other)
    {
        if (!_inverted)
        {
            return other._inverted ? !SIsSubset(other) : SIntersects(other);
        }
        if (!other._inverted)
        {
            return !other.SIsSubset(this);
        }
        // Both inverted: they intersect unless their complements cover everything together.
        ulong p = SPopulation(), q = other.SPopulation();
        if (p + q < Invalid)
        {
            return true;
        }
        (Set iter, Set test) = p >= q ? (this, other) : (other, this);
        foreach (uint g in iter)
        {
            if (!test.SGet(g))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Makes this set a copy of <paramref name="other"/> (<c>hb_set_set</c>).</summary>
    public void SetFrom(Set other)
    {
        if (ReferenceEquals(other, this))
        {
            return;
        }
        _count = other._count;
        _majors = other._majors.AsSpan(0, _count).ToArray();
        _pages = new ulong[_count][];
        for (int i = 0; i < _count; i++)
        {
            _pages[i] = (ulong[])other._pages[i].Clone();
        }
        _inverted = other._inverted;
    }

    /// <summary><c>hb_set_is_equal</c>.</summary>
    public bool IsEqual(Set other)
    {
        if (_inverted == other._inverted)
        {
            return SIsEqual(other);
        }
        if (Population != other.Population)
        {
            return false;
        }
        using IEnumerator<uint> a = GetEnumerator(), b = other.GetEnumerator();
        while (a.MoveNext())
        {
            if (!b.MoveNext() || a.Current != b.Current)
            {
                return false;
            }
        }
        return !b.MoveNext();
    }

    /// <summary>True when every member is in <paramref name="largerSet"/> (<c>hb_set_is_subset</c>).</summary>
    public bool IsSubset(Set largerSet)
    {
        if (_inverted != largerSet._inverted)
        {
            if (_inverted)
            {
                foreach (uint g in this)
                {
                    if (!largerSet.SGet(g))
                    {
                        return false;
                    }
                }
                return true;
            }
            return !SIntersects(largerSet);
        }
        return _inverted ? largerSet.SIsSubset(this) : SIsSubset(largerSet);
    }

    /// <summary><c>hb_set_union</c>.</summary>
    public void Union(Set other)
    {
        Process(_inverted == other._inverted ? (_inverted ? Op.And : Op.Or) : (_inverted ? Op.Gt : Op.Lt), other);
        _inverted = _inverted || other._inverted;
    }

    /// <summary><c>hb_set_intersect</c>.</summary>
    public void Intersect(Set other)
    {
        Process(_inverted == other._inverted ? (_inverted ? Op.Or : Op.And) : (_inverted ? Op.Lt : Op.Gt), other);
        _inverted = _inverted && other._inverted;
    }

    /// <summary><c>hb_set_subtract</c>.</summary>
    public void Subtract(Set other)
    {
        Process(_inverted == other._inverted ? (_inverted ? Op.Lt : Op.Gt) : (_inverted ? Op.Or : Op.And), other);
        _inverted = _inverted && !other._inverted;
    }

    /// <summary><c>hb_set_symmetric_difference</c>.</summary>
    public void SymmetricDifference(Set other)
    {
        Process(Op.Xor, other);
        _inverted ^= other._inverted;
    }

    /// <summary>A hash of the members (<c>hb_set_hash</c>); equal sets of the same inversion hash equal.</summary>
    public uint Hash()
    {
        uint h = 0;
        for (int i = 0; i < _count; i++)
        {
            ulong[] p = _pages[i];
            if (PageIsEmpty(p))
            {
                continue;
            }
            uint ph = 0;
            foreach (ulong w in p)
            {
                ph = (ph * 31) + (uint)(w ^ (w >> 32));
            }
            h = (h * 31) + (_majors[i] * 2654435761u) + ph;
        }
        return h ^ (_inverted ? 1u : 0u);
    }

    public bool Equals(Set? other) => other is not null && IsEqual(other);

    public override bool Equals(object? obj) => obj is Set s && IsEqual(s);

    public override int GetHashCode() => (int)Hash();

    public IEnumerator<uint> GetEnumerator()
    {
        uint v = Invalid;
        while (Next(ref v))
        {
            yield return v;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => "{" + string.Join(", ", _inverted ? ["inverted"] : this.Take(64).Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "}";
}
