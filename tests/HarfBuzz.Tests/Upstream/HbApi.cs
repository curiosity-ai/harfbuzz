// A C-shaped shim over the C# API, so upstream's test/api/*.c bodies port with their expected values
// unchanged (see scripts/port-api-test.py). Each hb_* function here calls the C# member it maps to;
// this file doubles as the hb_* → C# map of the public API.
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1707

internal static partial class HbApi
{
    public const uint HB_SET_VALUE_INVALID = Set.Invalid;
    public const uint HB_MAP_VALUE_INVALID = Map.Invalid;
    public const uint HB_CODEPOINT_INVALID = uint.MaxValue;

    // ---- glib asserts.

    public static void g_assert(bool b) => Assert.True(b);
    public static void g_assert_true(bool b) => Assert.True(b);
    public static void g_assert_false(bool b) => Assert.False(b);
    public static void g_assert_true(object? o) => Assert.NotNull(o);
    public static void g_assert_true(ulong v) => Assert.NotEqual(0ul, v);
    public static void g_assert_false(ulong v) => Assert.Equal(0ul, v);
    public static void g_assert_cmpint(bool a, string op, bool b) => Cmp(a ? 1 : 0, op, b ? 1 : 0);
    public static void g_assert_nonnull(object? o) => Assert.NotNull(o);
    public static void g_assert_null(object? o) => Assert.Null(o);

    private static void Cmp<T>(T a, string op, T b) where T : IComparable<T>
    {
        int c = a.CompareTo(b);
        bool ok = op switch
        {
            "==" => c == 0,
            "!=" => c != 0,
            "<" => c < 0,
            "<=" => c <= 0,
            ">" => c > 0,
            ">=" => c >= 0,
            _ => throw new ArgumentException(op),
        };
        Assert.True(ok, $"expected {a} {op} {b}");
    }

    public static void g_assert_cmpint(long a, string op, long b) => Cmp(a, op, b);
    public static void g_assert_cmpuint(ulong a, string op, ulong b) => Cmp(a, op, b);
    public static void g_assert_cmphex(ulong a, string op, ulong b) => Cmp(a, op, b);
    public static void g_assert_cmpfloat(double a, string op, double b) => Cmp(a, op, b);
    public static void g_assert_cmpstr(string? a, string op, string? b) => Cmp(a ?? "", op, b ?? "");

    public static void g_assert_cmpfloat_with_epsilon(double a, double b, double eps) => Assert.True(Math.Abs(a - b) < eps, $"{a} vs {b}");

    // ---- hb-set.

    public static Set hb_set_create() => new();
    // hb_set_get_empty / hb_map_get_empty return the immutable Null object: writes to it are ignored.
    private static readonly Set s_emptySet = new();
    private static readonly Map s_emptyMap = new();
    private static bool Null(Set s) => ReferenceEquals(s, s_emptySet);
    private static bool Null(Map m) => ReferenceEquals(m, s_emptyMap);
    public static Set hb_set_get_empty() => s_emptySet;
    public static Set hb_set_reference(Set s) => s;
    public static void hb_set_destroy(Set? s) { }
    public static bool hb_set_allocation_successful(Set s) => !Null(s);
    public static Set hb_set_copy(Set s) => s.Copy();
    public static void hb_set_clear(Set s) { if (!Null(s)) { s.Clear(); } }
    public static bool hb_set_is_empty(Set s) => s.IsEmpty;
    public static void hb_set_invert(Set s) { if (!Null(s)) { s.Invert(); } }
    public static bool hb_set_is_inverted(Set s) => s.IsInverted;
    public static bool hb_set_has(Set s, uint g) => s.Has(g);
    public static void hb_set_add(Set s, uint g) { if (!Null(s)) { s.Add(g); } }
    public static void hb_set_add_range(Set s, uint a, uint b) { if (!Null(s)) { s.AddRange(a, b); } }
    public static void hb_set_add_sorted_array(Set s, uint[] a, uint n) { if (!Null(s)) { s.AddSorted(a.AsSpan(0, (int)n)); } }
    public static void hb_set_del(Set s, uint g) { if (!Null(s)) { s.Remove(g); } }
    public static void hb_set_del_range(Set s, uint a, uint b) { if (!Null(s)) { s.RemoveRange(a, b); } }
    public static bool hb_set_is_equal(Set a, Set b) => a.IsEqual(b);
    public static bool hb_set_intersects(Set a, Set b) => a.Intersects(b);
    public static uint hb_set_hash(Set s) => s.Hash();
    public static bool hb_set_is_subset(Set a, Set b) => a.IsSubset(b);
    public static void hb_set_set(Set a, Set b) { if (!Null(a)) { a.SetFrom(b); } }
    public static void hb_set_union(Set a, Set b) { if (!Null(a)) { a.Union(b); } }
    public static void hb_set_intersect(Set a, Set b) { if (!Null(a)) { a.Intersect(b); } }
    public static void hb_set_subtract(Set a, Set b) { if (!Null(a)) { a.Subtract(b); } }
    public static void hb_set_symmetric_difference(Set a, Set b) { if (!Null(a)) { a.SymmetricDifference(b); } }
    public static uint hb_set_get_population(Set s) => s.Population;
    public static uint hb_set_get_min(Set s) => s.Min;
    public static uint hb_set_get_max(Set s) => s.Max;
    public static bool hb_set_next(Set s, ref uint g) => s.Next(ref g);
    public static bool hb_set_previous(Set s, ref uint g) => s.Previous(ref g);
    public static bool hb_set_next_range(Set s, ref uint a, ref uint b) => s.NextRange(ref a, ref b);
    public static bool hb_set_previous_range(Set s, ref uint a, ref uint b) => s.PreviousRange(ref a, ref b);
    public static uint hb_set_next_many(Set s, uint g, uint[] o, uint n) => (uint)s.NextMany(g, o.AsSpan(0, (int)n));

    // ---- hb-map.

    public static Map hb_map_create() => new();
    public static Map hb_map_get_empty() => s_emptyMap;
    public static Map hb_map_reference(Map m) => m;
    public static void hb_map_destroy(Map? m) { }
    public static bool hb_map_allocation_successful(Map m) => !Null(m);
    public static Map hb_map_copy(Map m) => m.Copy();
    public static void hb_map_clear(Map m) { if (!Null(m)) { m.Clear(); } }
    public static bool hb_map_is_empty(Map m) => m.IsEmpty;
    public static uint hb_map_get_population(Map m) => (uint)m.Population;
    public static bool hb_map_is_equal(Map a, Map b) => a.IsEqual(b);
    public static uint hb_map_hash(Map m) => m.Hash();
    public static void hb_map_set(Map m, uint k, uint v) { if (!Null(m)) { m.Set(k, v); } }
    public static uint hb_map_get(Map m, uint k) => m.Get(k);
    public static void hb_map_del(Map m, uint k) { if (!Null(m)) { m.Remove(k); } }
    public static bool hb_map_has(Map m, uint k) => m.Has(k);
    public static void hb_map_update(Map m, Map o) { if (!Null(m)) { m.Update(o); } }
    public static bool hb_map_next(Map m, ref int idx, ref uint k, ref uint v)
    {
        bool r = m.Next(ref idx, out k, out v);
        return r;
    }
    public static void hb_map_keys(Map m, Set s) { if (!Null(s)) { m.Keys(s); } }
    public static void hb_map_values(Map m, Set s) { if (!Null(s)) { m.Values(s); } }
}
