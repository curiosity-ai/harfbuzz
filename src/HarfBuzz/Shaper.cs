// Port of hb-shape.cc, hb-shape-plan.cc (plan cache, shaper selection) and hb-fallback-shape.cc.
using HarfBuzz.OT.Shape;
using OtShapePlan = HarfBuzz.OT.Shape.ShapePlan;

namespace HarfBuzz;

/// <summary>The shaping backends of <c>hb_shape_list_shapers</c>.</summary>
public enum ShaperKind : byte
{
    /// <summary>The OpenType shaper (<c>ot</c>).</summary>
    OpenType,

    /// <summary>The fallback shaper (<c>fallback</c>): nominal glyphs and advances only.</summary>
    Fallback,
}

/// <summary>A cached shape plan with its key.</summary>
internal sealed class ShapePlanEntry(ShapePlanKey key, OT.Shape.ShapePlan plan)
{
    public readonly ShapePlanKey Key = key;
    public readonly OT.Shape.ShapePlan Plan = plan;
}

internal readonly record struct ShapePlanKey(Direction Direction, Script Script, Language Language, PlanFeatures Features, uint Var0, uint Var1,
    ulong LookupConditions0 = 0, ulong LookupConditions1 = 0);

/// <summary>
/// The user features of a shape-plan key, with start/end normalized like <c>hb_shape_plan_key_t::init</c>.
/// Lookups use a reusable per-thread instance, so finding a cached plan does not allocate; the cache
/// stores a copy.
/// </summary>
internal sealed class PlanFeatures : IEquatable<PlanFeatures>
{
    public static readonly PlanFeatures None = new([], 0, 0);

    [ThreadStatic]
    private static PlanFeatures? t_probe;

    private readonly record struct Item(uint Tag, uint Value, bool Start, bool End);

    private Item[] _items;
    private int _count;
    private int _hash;

    private PlanFeatures(Item[] items, int count, int hash)
    {
        _items = items;
        _count = count;
        _hash = hash;
    }

    /// <summary>This thread's probe holding <paramref name="features"/>; valid until the next call on the thread.</summary>
    public static PlanFeatures Probe(ReadOnlySpan<Feature> features)
    {
        if (features.IsEmpty)
        {
            return None;
        }
        PlanFeatures p = t_probe ??= new PlanFeatures(new Item[8], 0, 0);
        if (p._items.Length < features.Length)
        {
            p._items = new Item[Math.Max(features.Length, p._items.Length * 2)];
        }
        var hash = default(HashCode);
        for (int i = 0; i < features.Length; i++)
        {
            Feature f = features[i];
            var item = new Item(f.Tag.Value, f.Value, f.Start != Feature.GlobalStart, f.End != Feature.GlobalEnd);
            p._items[i] = item;
            hash.Add(item);
        }
        p._count = features.Length;
        p._hash = hash.ToHashCode();
        return p;
    }

    /// <summary>A copy to store in the cache (the probe is reused).</summary>
    public PlanFeatures Copy() => _count == 0 ? None : new PlanFeatures(_items.AsSpan(0, _count).ToArray(), _count, _hash);

    public bool Equals(PlanFeatures? other) =>
        other is not null && other._count == _count && other._hash == _hash &&
        _items.AsSpan(0, _count).SequenceEqual(other._items.AsSpan(0, other._count));

    public override bool Equals(object? obj) => Equals(obj as PlanFeatures);

    public override int GetHashCode() => _hash;
}

/// <summary>Entry points of <c>hb_shape</c> / <c>hb_shape_full</c>.</summary>
public static partial class Shaper
{
    /// <summary>The shapers in their default order of preference.</summary>
    public static ReadOnlySpan<string> ListShapers() => ShaperNames;

    private static readonly string[] ShaperNames = ["ot", "fallback"];

    /// <summary>Shapes <paramref name="buffer"/> with <paramref name="font"/> (<c>hb_shape</c>).</summary>
    public static void Shape(Font font, Buffer buffer, ReadOnlySpan<Feature> features = default) =>
        ShapeFull(font, buffer, features, default);

    /// <summary><c>hb_shape_full</c>: shapes with the first available shaper of <paramref name="shapers"/>.</summary>
    public static bool ShapeFull(Font font, Buffer buffer, ReadOnlySpan<Feature> features, ReadOnlySpan<string> shapers)
    {
        if (buffer.Len == 0)
        {
            return true;
        }
        ShaperKind kind = ShaperKind.OpenType;
        if (!shapers.IsEmpty)
        {
            bool found = false;
            foreach (string s in shapers)
            {
                if (s == "ot")
                {
                    kind = ShaperKind.OpenType;
                    found = true;
                    break;
                }
                if (s == "fallback")
                {
                    kind = ShaperKind.Fallback;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                return false;
            }
        }
        bool ret;
        buffer.Enter();
        try
        {
            ret = kind == ShaperKind.OpenType ? ShapeOt(font, buffer, features) : ShapeFallback(font, buffer);
        }
        finally
        {
            buffer.Leave();
        }
        if (ret && buffer.ContentType == ContentType.Unicode)
        {
            buffer.ContentType = ContentType.Glyphs;
        }
        return ret;
    }

    private static bool ShapeOt(Font font, Buffer buffer, ReadOnlySpan<Feature> features)
    {
        Face face = font.Face;
        ReadOnlySpan<int> coords = font.HasNonzeroCoords ? font.Coords : default;
        uint var0 = face.Ot.Gsub.FindVariationsIndex(coords, face.Ot.Gdef);
        uint var1 = face.Ot.Gpos.FindVariationsIndex(coords, face.Ot.Gdef);
        ulong cond0 = face.Ot.Gsub.LookupConditionState(coords, face.Ot.Gdef);
        ulong cond1 = face.Ot.Gpos.LookupConditionState(coords, face.Ot.Gdef);
        var key = new ShapePlanKey(buffer.Direction, buffer.Script, buffer.Language, PlanFeatures.Probe(features), var0, var1, cond0, cond1);
        ShapePlanEntry? entry = face.LastShapePlan;
        if (entry is null || !entry.Key.Equals(key))
        {
            if (!face.ShapePlans.TryGetValue(key, out entry))
            {
                var plan = OtShapePlan.Create(face, buffer.SegmentProperties, features, [var0, var1], coords);
                ShapePlanKey stored = key with { Features = key.Features.Copy() };
                entry = face.ShapePlans.GetOrAdd(stored, new ShapePlanEntry(stored, plan));
            }
            face.LastShapePlan = entry;
        }
        OtShape.Shape(entry.Plan, font, buffer, features);
        return true;
    }

    /// <summary><c>_hb_fallback_shape</c>.</summary>
    internal static bool ShapeFallback(Font font, Buffer buffer)
    {
        bool hasSpace = font.TryGetNominalGlyph(' ', out uint space);
        buffer.ClearPositions();
        Direction direction = buffer.Direction;
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (hasSpace && UnicodeFuncs.IsDefaultIgnorable(info[i].Codepoint))
            {
                info[i].Codepoint = space;
                pos[i].XAdvance = 0;
                pos[i].YAdvance = 0;
                continue;
            }
            if (!font.TryGetNominalGlyph(info[i].Codepoint, out uint g))
            {
                g = 0;
            }
            info[i].Codepoint = g;
            font.GetGlyphAdvanceForDirection(g, direction, out pos[i].XAdvance, out pos[i].YAdvance);
            font.SubtractGlyphOriginForDirection(g, direction, ref pos[i].XOffset, ref pos[i].YOffset);
        }
        if (direction.IsBackward())
        {
            buffer.Reverse();
        }
        buffer.ClearGlyphFlags();
        return true;
    }
}
