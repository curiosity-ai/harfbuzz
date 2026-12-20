// The hb_buffer_* / hb_shape* part of the C-shaped test shim (see HbApi.cs).
using System.Text;
using HarfBuzz.Shaping;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1707, IDE0060

internal static partial class HbApi
{
    public static Buffer hb_buffer_create() => new();
    public static Buffer hb_buffer_get_empty() => Buffer.Empty;
    public static void hb_buffer_destroy(Buffer? b) { }
    public static void hb_buffer_set_segment_properties(Buffer b, ref SegmentProperties p) => b.SegmentProperties = p;
    public static void hb_buffer_add_utf8(Buffer b, string text, int len, uint offset, int itemLength)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(len < 0 ? text : text[..len]);
        b.AddUtf8(bytes, (int)offset, itemLength);
    }
    public static void hb_buffer_guess_segment_properties(Buffer b) => b.GuessSegmentProperties();
    public static uint hb_buffer_get_length(Buffer b) => (uint)b.Length;
    public static void hb_buffer_set_direction(Buffer b, Direction d) => b.Direction = d;
    public static void hb_buffer_set_script(Buffer b, Script s) => b.Script = s;
    public static void hb_buffer_set_language(Buffer b, Language l) => b.Language = l;
    public static void hb_buffer_clear_contents(Buffer b) => b.ClearContents();
    public static void hb_buffer_reset(Buffer b) => b.Reset();
    public static void hb_shape(Font font, Buffer buffer, Feature[]? features, uint n) => Shaper.Shape(font, buffer, features.AsSpan(0, (int)n));

    public static ShapePlan hb_shape_plan_create(Face face, ref SegmentProperties props, Feature[]? features, uint n, string[]? shapers) =>
        ShapePlan.Create(face, props, features.AsSpan(0, (int)n), default, StopAtNull(shapers));
    public static ShapePlan hb_shape_plan_create_cached(Face face, ref SegmentProperties props, Feature[]? features, uint n, string[]? shapers) =>
        ShapePlan.CreateCached(face, props, features.AsSpan(0, (int)n), default, StopAtNull(shapers));
    public static ShapePlan hb_shape_plan_create2(Face face, ref SegmentProperties props, Feature[]? features, uint n, int[]? coords, uint nc, string[]? shapers) =>
        ShapePlan.Create(face, props, features.AsSpan(0, (int)n), coords.AsSpan(0, (int)nc), StopAtNull(shapers));
    public static ShapePlan hb_shape_plan_create_cached2(Face face, ref SegmentProperties props, Feature[]? features, uint n, int[]? coords, uint nc, string[]? shapers) =>
        ShapePlan.CreateCached(face, props, features.AsSpan(0, (int)n), coords.AsSpan(0, (int)nc), StopAtNull(shapers));
    public static ShapePlan hb_shape_plan_get_empty() => ShapePlan.Empty;
    public static void hb_shape_plan_destroy(ShapePlan? p) { }
    public static string hb_shape_plan_get_shaper(ShapePlan p) => p.Shaper;
    public static bool hb_shape_plan_execute(ShapePlan p, Font font, Buffer buffer, Feature[]? features, uint n) =>
        p.Execute(font, buffer, features.AsSpan(0, (int)n));
    public static uint hb_ot_shape_plan_get_feature_tags(ShapePlan p, uint start, ref uint count, uint[] tags)
    {
        Tag[] t = new Tag[Math.Min(count, (uint)tags.Length)];
        uint total = (uint)p.GetFeatureTags((int)start, t, out int n);
        for (int i = 0; i < n; i++)
        {
            tags[i] = t[i].Value;
        }
        count = (uint)n;
        return total;
    }
    public static uint hb_ot_shape_plan_get_feature_tags(ShapePlan p, uint start, object? count, object? tags) => (uint)p.GetFeatureTags((int)start, [], out _);
    public static void hb_ot_shape_plan_collect_lookups(ShapePlan p, uint table, Set lookups) => p.CollectLookups(new Tag(table), lookups);
    public static bool hb_feature_from_string(string s, int len, ref Feature f)
    {
        bool ok = Feature.TryParse(len < 0 ? s : s[..len], out Feature x);
        f = x;
        return ok;
    }

    private static string[] StopAtNull(string?[]? list)
    {
        if (list is null)
        {
            return [];
        }
        int n = Array.IndexOf(list, null);
        return [.. list.Take(n < 0 ? list.Length : n).Select(s => s!)];
    }
}
