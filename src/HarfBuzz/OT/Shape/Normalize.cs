// Port of hb-ot-shape-normalize.cc.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

/// <summary><c>hb_ot_shape_normalize_context_t</c>.</summary>
internal readonly struct NormalizeContext(ShapePlan plan, Buffer buffer, Font font)
{
    public readonly ShapePlan Plan = plan;
    public readonly Buffer Buffer = buffer;
    public readonly Font Font = font;

    public bool Decompose(uint ab, out uint a, out uint b) =>
        Plan.Shaper.HasDecompose ? Plan.Shaper.Decompose(this, ab, out a, out b) : UnicodeFuncs.Decompose(ab, out a, out b);

    public bool Compose(uint a, uint b, out uint ab) =>
        Plan.Shaper.HasCompose ? Plan.Shaper.Compose(this, a, b, out ab) : UnicodeFuncs.Compose(a, b, out ab);
}

internal static class Normalizer
{
    public const int MaxCombiningMarks = 32;

    private static bool GetNominalGlyph(Font font, uint u, out uint glyph, uint notFound = 0)
    {
        if (font.TryGetNominalGlyph(u, out glyph))
        {
            return true;
        }
        glyph = notFound;
        return false;
    }

    private static void SetGlyph(ref GlyphInfo info, Font font, uint notFound)
    {
        GetNominalGlyph(font, info.Codepoint, out uint g, notFound);
        info.NormalizerGlyphIndex = g;
    }

    private static void OutputChar(Buffer buffer, uint unichar, uint glyph)
    {
        buffer.Cur().NormalizerGlyphIndex = glyph;
        buffer.OutputGlyph(unichar);
        GlyphInfoProps.SetUnicodeProps(ref buffer.Prev(), buffer);
    }

    private static void NextChar(Buffer buffer, uint glyph)
    {
        buffer.Cur().NormalizerGlyphIndex = glyph;
        buffer.NextGlyph();
    }

    private static int Decompose(NormalizeContext c, bool shortest, uint ab)
    {
        Buffer buffer = c.Buffer;
        Font font = c.Font;
        uint bGlyph = 0;
        if (!c.Decompose(ab, out uint a, out uint b) || (b != 0 && !GetNominalGlyph(font, b, out bGlyph)))
        {
            return 0;
        }
        bool hasA = GetNominalGlyph(font, a, out uint aGlyph);
        if (shortest && hasA)
        {
            OutputChar(buffer, a, aGlyph);
            if (b != 0)
            {
                OutputChar(buffer, b, bGlyph);
                return 2;
            }
            return 1;
        }
        int ret = Decompose(c, shortest, a);
        if (ret != 0)
        {
            if (b != 0)
            {
                OutputChar(buffer, b, bGlyph);
                return ret + 1;
            }
            return ret;
        }
        if (hasA)
        {
            OutputChar(buffer, a, aGlyph);
            if (b != 0)
            {
                OutputChar(buffer, b, bGlyph);
                return 2;
            }
            return 1;
        }
        return 0;
    }

    private static void DecomposeCurrentCharacter(NormalizeContext c, bool shortest)
    {
        Buffer buffer = c.Buffer;
        uint u = buffer.Cur().Codepoint;
        uint glyph = 0;
        if (shortest && GetNominalGlyph(c.Font, u, out glyph, buffer.NotFoundGlyph))
        {
            NextChar(buffer, glyph);
            return;
        }
        if (Decompose(c, shortest, u) != 0)
        {
            buffer.SkipGlyph();
            return;
        }
        if (!shortest && GetNominalGlyph(c.Font, u, out glyph, buffer.NotFoundGlyph))
        {
            NextChar(buffer, glyph);
            return;
        }
        if (GlyphInfoProps.IsUnicodeSpace(buffer.Cur()))
        {
            UnicodeFuncs.Space spaceType = UnicodeFuncs.SpaceFallbackType(u);
            if (spaceType != UnicodeFuncs.Space.NotSpace)
            {
                uint spaceGlyph;
                bool ok = GetNominalGlyph(c.Font, 0x0020, out spaceGlyph);
                if (!ok)
                {
                    spaceGlyph = buffer.InvisibleGlyph;
                    ok = spaceGlyph != 0;
                }
                if (ok)
                {
                    GlyphInfoProps.SetUnicodeSpaceFallbackType(ref buffer.Cur(), spaceType);
                    NextChar(buffer, spaceGlyph);
                    buffer.ScratchFlags |= ScratchFlags.HasSpaceFallback;
                    return;
                }
            }
        }
        if (u == 0x2011u && GetNominalGlyph(c.Font, 0x2010u, out uint otherGlyph))
        {
            NextChar(buffer, otherGlyph);
            return;
        }
        NextChar(buffer, glyph);
    }

    private static void HandleVariationSelectorCluster(NormalizeContext c, int end)
    {
        Buffer buffer = c.Buffer;
        Font font = c.Font;
        while (buffer.Idx < end - 1 && buffer.Successful)
        {
            if (UnicodeFuncs.IsVariationSelector(buffer.Cur(1).Codepoint))
            {
                if (font.TryGetVariationGlyph(buffer.Cur().Codepoint, buffer.Cur(1).Codepoint, out uint vg))
                {
                    buffer.Cur().NormalizerGlyphIndex = vg;
                    uint unicode = buffer.Cur().Codepoint;
                    buffer.ReplaceGlyphs(2, 1, [unicode]);
                }
                else
                {
                    SetGlyph(ref buffer.Cur(), font, buffer.NotFoundGlyph);
                    buffer.NextGlyph();
                    buffer.ScratchFlags |= ScratchFlags.HasVariationSelectorFallback;
                    GlyphInfoProps.SetVariationSelector(ref buffer.Cur(), true);
                    if (buffer.NotFoundVariationSelectorGlyph != uint.MaxValue)
                    {
                        GlyphInfoProps.ClearDefaultIgnorable(ref buffer.Cur());
                    }
                    SetGlyph(ref buffer.Cur(), font, buffer.NotFoundGlyph);
                    buffer.NextGlyph();
                }
                while (buffer.Idx < end && buffer.Successful && UnicodeFuncs.IsVariationSelector(buffer.Cur().Codepoint))
                {
                    SetGlyph(ref buffer.Cur(), font, buffer.NotFoundGlyph);
                    buffer.NextGlyph();
                }
            }
            else
            {
                SetGlyph(ref buffer.Cur(), font, buffer.NotFoundGlyph);
                buffer.NextGlyph();
            }
        }
        if (buffer.Idx < end)
        {
            SetGlyph(ref buffer.Cur(), font, buffer.NotFoundGlyph);
            buffer.NextGlyph();
        }
    }

    private static void DecomposeMultiCharCluster(NormalizeContext c, int end, bool shortCircuit)
    {
        Buffer buffer = c.Buffer;
        for (int i = buffer.Idx; i < end && buffer.Successful; i++)
        {
            if (UnicodeFuncs.IsVariationSelector(buffer.Info[i].Codepoint))
            {
                HandleVariationSelectorCluster(c, end);
                return;
            }
        }
        while (buffer.Idx < end && buffer.Successful)
        {
            DecomposeCurrentCharacter(c, shortCircuit);
        }
    }

    private static uint Cc(in GlyphInfo info) => GlyphInfoProps.GetModifiedCombiningClass(info);

    private static int CompareCombiningClass(in GlyphInfo a, in GlyphInfo b)
    {
        uint x = Cc(a), y = Cc(b);
        return x < y ? -1 : x == y ? 0 : 1;
    }

    public static void Normalize(ShapePlan plan, Buffer buffer, Font font)
    {
        if (buffer.Len == 0)
        {
            return;
        }
        NormalizationMode mode = plan.Shaper.NormalizationPreference;
        if (mode == NormalizationMode.Auto)
        {
            mode = NormalizationMode.ComposedDiacritics;
        }
        var c = new NormalizeContext(plan, buffer, font);
        bool alwaysShortCircuit = mode == NormalizationMode.None;
        bool mightShortCircuit = alwaysShortCircuit ||
            (mode != NormalizationMode.Decomposed && mode != NormalizationMode.ComposedDiacriticsNoShortCircuit);

        // First round, decompose.
        bool allSimple = true;
        {
            buffer.ClearOutput();
            int count = buffer.Len;
            buffer.Idx = 0;
            do
            {
                int end;
                for (end = buffer.Idx + 1; end < count; end++)
                {
                    if (GlyphInfoProps.IsUnicodeMark(buffer.Info[end]))
                    {
                        break;
                    }
                }
                if (end < count)
                {
                    end--;
                }
                if (mightShortCircuit)
                {
                    int done = 0;
                    GlyphInfo[] info = buffer.Info;
                    for (int i = buffer.Idx; i < end; i++)
                    {
                        if (!font.TryGetNominalGlyph(info[i].Codepoint, out uint g))
                        {
                            break;
                        }
                        info[i].NormalizerGlyphIndex = g;
                        done++;
                    }
                    if (!buffer.NextGlyphs(done))
                    {
                        break;
                    }
                }
                while (buffer.Idx < end && buffer.Successful)
                {
                    DecomposeCurrentCharacter(c, mightShortCircuit);
                }
                if (buffer.Idx == count || !buffer.Successful)
                {
                    break;
                }
                allSimple = false;
                for (end = buffer.Idx + 1; end < count; end++)
                {
                    if (!GlyphInfoProps.IsUnicodeMark(buffer.Info[end]))
                    {
                        break;
                    }
                }
                DecomposeMultiCharCluster(c, end, alwaysShortCircuit);
            }
            while (buffer.Idx < count && buffer.Successful);
            if (buffer.Successful && buffer.OutLen != count)
            {
                allSimple = false;
            }
            buffer.Sync();
        }

        // Second round, reorder (in place).
        if (!allSimple)
        {
            int count = buffer.Len;
            GlyphInfo[] info = buffer.Info;
            for (int i = 0; i < count; i++)
            {
                if (Cc(info[i]) == 0)
                {
                    continue;
                }
                int end;
                for (end = i + 1; end < count; end++)
                {
                    if (Cc(info[end]) == 0)
                    {
                        break;
                    }
                }
                if (end - i > MaxCombiningMarks)
                {
                    i = end;
                    continue;
                }
                buffer.Sort(i, end, CompareCombiningClass);
                if (plan.Shaper.HasReorderMarks)
                {
                    plan.Shaper.ReorderMarks(plan, buffer, i, end);
                }
                i = end;
            }
        }
        if ((buffer.ScratchFlags & ScratchFlags.HasCgj) != 0)
        {
            int count = buffer.Len;
            GlyphInfo[] info = buffer.Info;
            for (int i = 1; i + 1 < count; i++)
            {
                if (info[i].Codepoint == 0x034Fu && (Cc(info[i + 1]) == 0 || Cc(info[i - 1]) <= Cc(info[i + 1])))
                {
                    GlyphInfoProps.Unhide(ref info[i]);
                }
            }
        }

        // Third round, recompose.
        if (!allSimple && buffer.Successful &&
            (mode == NormalizationMode.ComposedDiacritics || mode == NormalizationMode.ComposedDiacriticsNoShortCircuit))
        {
            buffer.ClearOutput();
            int count = buffer.Len;
            int starter = 0;
            buffer.NextGlyph();
            while (buffer.Idx < count)
            {
                if (GlyphInfoProps.IsUnicodeMark(buffer.Cur()))
                {
                    if ((starter == buffer.OutLen - 1 || Cc(buffer.Prev()) < Cc(buffer.Cur())) &&
                        c.Compose(buffer.OutInfo[starter].Codepoint, buffer.Cur().Codepoint, out uint composed) &&
                        font.TryGetNominalGlyph(composed, out uint glyph))
                    {
                        if (!buffer.NextGlyph())
                        {
                            break;
                        }
                        buffer.MergeOutClusters(starter, buffer.OutLen);
                        buffer.OutLen--;
                        buffer.OutInfo[starter].Codepoint = composed;
                        buffer.OutInfo[starter].NormalizerGlyphIndex = glyph;
                        GlyphInfoProps.SetUnicodeProps(ref buffer.OutInfo[starter], buffer);
                        continue;
                    }
                }
                if (!buffer.NextGlyph())
                {
                    break;
                }
                if (Cc(buffer.Prev()) == 0)
                {
                    starter = buffer.OutLen - 1;
                }
            }
            buffer.Sync();
        }
    }
}
