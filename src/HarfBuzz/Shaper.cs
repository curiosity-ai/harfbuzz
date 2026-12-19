// Port of hb-shape.cc, hb-shape-plan.cc (plan cache, shaper selection) and hb-fallback-shape.cc.
using HarfBuzz.OT.Shape;

namespace HarfBuzz;

/// <summary>The shaping backends of <c>hb_shape_list_shapers</c>.</summary>
public enum ShaperKind : byte
{
    /// <summary>The OpenType shaper (<c>ot</c>).</summary>
    OpenType,

    /// <summary>The fallback shaper (<c>fallback</c>): nominal glyphs and advances only.</summary>
    Fallback,
}

internal readonly record struct ShapePlanKey(Direction Direction, Script Script, Language Language, string Features, uint Var0, uint Var1,
    ulong LookupConditions0 = 0, ulong LookupConditions1 = 0);

/// <summary>Entry points of <c>hb_shape</c> / <c>hb_shape_full</c>.</summary>
public static class Shaper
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

    private static string FeatureKey(ReadOnlySpan<Feature> features)
    {
        if (features.IsEmpty)
        {
            return "";
        }
        var sb = new System.Text.StringBuilder();
        foreach (Feature f in features)
        {
            // Start/end are normalized like hb_shape_plan_key_t::init does.
            uint start = f.Start == Feature.GlobalStart ? 0u : 1u;
            uint end = f.End == Feature.GlobalEnd ? 0u : 2u;
            sb.Append(f.Tag.Value).Append(':').Append(f.Value).Append(':').Append(start).Append(':').Append(end).Append(';');
        }
        return sb.ToString();
    }

    private static bool ShapeOt(Font font, Buffer buffer, ReadOnlySpan<Feature> features)
    {
        Face face = font.Face;
        ReadOnlySpan<int> coords = font.HasNonzeroCoords ? font.Coords : default;
        uint var0 = face.Ot.Gsub.FindVariationsIndex(coords, face.Ot.Gdef);
        uint var1 = face.Ot.Gpos.FindVariationsIndex(coords, face.Ot.Gdef);
        ulong cond0 = face.Ot.Gsub.LookupConditionState(coords, face.Ot.Gdef);
        ulong cond1 = face.Ot.Gpos.LookupConditionState(coords, face.Ot.Gdef);
        var key = new ShapePlanKey(buffer.Direction, buffer.Script, buffer.Language, FeatureKey(features), var0, var1, cond0, cond1);
        if (!face.ShapePlans.TryGetValue(key, out ShapePlan? plan))
        {
            plan = ShapePlan.Create(face, buffer.SegmentProperties, features, [var0, var1], coords);
            face.ShapePlans.TryAdd(key, plan);
        }
        OtShape.Shape(plan, font, buffer, features);
        return true;
    }

    /// <summary><c>_hb_fallback_shape</c>.</summary>
    private static bool ShapeFallback(Font font, Buffer buffer)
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
