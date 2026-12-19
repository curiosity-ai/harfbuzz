// Port of OT/Layout/GSUB/*.hh: the apply() of every substitution subtable.
namespace HarfBuzz.OT.Layout;

internal sealed partial class ApplyContext
{
    /// <summary>Applies one GSUB subtable of <paramref name="type"/> at <c>buffer.idx</c>.</summary>
    private bool ApplySubst(int type, int sub, ushort[]? cache, SetDigest[]? setDigests) => type switch
    {
        1 => SingleSubst(sub, cache),
        2 => MultipleSubst(sub, cache),
        3 => AlternateSubst(sub, cache),
        4 => LigatureSubst(sub, cache, setDigests),
        5 => ContextApply(sub, cache),
        6 => ChainContextApply(sub, cache),
        8 => ReverseChainSingleSubst(sub, cache),
        _ => false,
    };

    private bool SingleSubst(int sub, ushort[]? cache)
    {
        ReadOnlySpan<byte> t = T;
        uint glyph = Buffer.Cur().Codepoint;
        switch (R.U16(t, sub))
        {
            case 1:
            {
                if (Coverage.Get(t, Off16(sub, 2), glyph, cache, 0) == Coverage.NotCovered)
                {
                    return false;
                }
                uint d = R.U16(t, sub + 4);
                ReplaceGlyph((glyph + d) & 0xFFFFu);
                return true;
            }
            case 2:
            {
                int index = Coverage.Get(t, Off16(sub, 2), glyph, cache, 0);
                if (index == Coverage.NotCovered || index >= R.U16(t, sub + 4))
                {
                    return false;
                }
                ReplaceGlyph(R.U16(t, sub + 6 + (index * 2)));
                return true;
            }
            default:
                return false;
        }
    }

    private bool MultipleSubst(int sub, ushort[]? cache)
    {
        ReadOnlySpan<byte> t = T;
        if (R.U16(t, sub) != 1)
        {
            return false;
        }
        int index = Coverage.Get(t, Off16(sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int seq = index < R.U16(t, sub + 4) ? Off16(sub, 6 + (index * 2)) : 0;
        int count = seq == 0 ? 0 : R.U16(t, seq);
        if (count == 1)
        {
            ReplaceGlyph(R.U16(t, seq + 2));
            return true;
        }
        if (count == 0)
        {
            Buffer.DeleteGlyph();
            return true;
        }
        uint klass = GlyphInfoProps.IsLigature(Buffer.Cur()) ? GlyphPropsFlags.BaseGlyph : 0u;
        uint ligId = GlyphInfoProps.GetLigId(Buffer.Cur());
        for (int i = 0; i < count; i++)
        {
            if (ligId == 0)
            {
                GlyphInfoProps.SetLigPropsForComponent(ref Buffer.Cur(), (uint)i);
            }
            OutputGlyphForComponent(R.U16(t, seq + 2 + (i * 2)), klass);
        }
        Buffer.SkipGlyph();
        return true;
    }

    private bool AlternateSubst(int sub, ushort[]? cache)
    {
        ReadOnlySpan<byte> t = T;
        if (R.U16(t, sub) != 1)
        {
            return false;
        }
        int index = Coverage.Get(t, Off16(sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int set = index < R.U16(t, sub + 4) ? Off16(sub, 6 + (index * 2)) : 0;
        int count = set == 0 ? 0 : R.U16(t, set);
        if (count == 0)
        {
            return false;
        }
        uint glyphMask = Buffer.Cur().Mask;
        uint lookupMask = LookupMask;
        uint value = lookupMask & glyphMask;
        int shift = System.Numerics.BitOperations.TrailingZeroCount(lookupMask);
        uint starts = lookupMask & FeatureMaskStarts;
        while ((starts &= starts - 1) != 0)
        {
            int next = System.Numerics.BitOperations.TrailingZeroCount(starts);
            uint below = (1u << next) - 1;
            if ((value & below) != 0)
            {
                value &= below;
                break;
            }
            shift = next;
        }
        uint altIndex = shift >= 32 ? 0 : value >> shift;
        if (altIndex == HarfBuzz.OT.Shape.Map.MaxValue && shift == RandomShift)
        {
            Buffer.UnsafeToBreak(0, Buffer.Len);
            altIndex = (RandomNumber() % (uint)count) + 1;
        }
        if (altIndex > count || altIndex == 0)
        {
            return false;
        }
        ReplaceGlyph(R.U16(t, set + 2 + ((int)(altIndex - 1) * 2)));
        return true;
    }

    private bool LigatureSubst(int sub, ushort[]? cache, SetDigest[]? setDigests)
    {
        ReadOnlySpan<byte> t = T;
        if (R.U16(t, sub) != 1)
        {
            return false;
        }
        int index = Coverage.Get(t, Off16(sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int set = index < R.U16(t, sub + 4) ? Off16(sub, 6 + (index * 2)) : 0;
        return set != 0 && LigatureSetApply(set, setDigests is not null && (uint)index < (uint)setDigests.Length ? setDigests[index] : SetDigest.Full);
    }

    private bool LigatureSetApply(int set, in SetDigest seconds)
    {
        ReadOnlySpan<byte> t = T;
        int numLigs = R.U16(t, set);
        if (numLigs <= 1)
        {
            return LigatureSetApplySlow(set, numLigs);
        }
        SkippyIter skippy = IterContext;
        skippy.Reset(Buffer.Idx);
        skippy.SetMatchFunc(MatchKind.Always, 0);
        if (!skippy.Next(out int unsafeTo))
        {
            return LigatureSetApplySlow(set, numLigs);
        }
        uint second = Buffer.Info[skippy.Idx].Codepoint;
        unsafeTo = skippy.Idx + 1;
        if (skippy.DoMaySkip(Buffer.Info[skippy.Idx]) != SkippyIter.MaySkip.No)
        {
            return LigatureSetApplySlow(set, numLigs);
        }
        if (!seconds.MayHave(second))
        {
            // Every ligature has two or more components and none starts with this glyph (see
            // CreateLigatureSetDigests): the loop below would apply none and flag unsafe-to-concat.
            Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo);
            return false;
        }
        bool unsafeToConcat = false;
        for (int i = 0; i < numLigs; i++)
        {
            int lo = R.U16(t, set + 2 + (i * 2));
            int lig = lo == 0 ? 0 : set + lo;
            int compCount = R.U16(t, lig + 2);
            if (compCount <= 1 || R.U16(t, lig + 4) == second)
            {
                if (LigatureApply(lig))
                {
                    if (unsafeToConcat)
                    {
                        Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo);
                    }
                    return true;
                }
            }
            else
            {
                unsafeToConcat = true;
            }
        }
        if (unsafeToConcat)
        {
            Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo);
        }
        return false;
    }

    private bool LigatureSetApplySlow(int set, int numLigs)
    {
        for (int i = 0; i < numLigs; i++)
        {
            if (LigatureApply(Off16(set, 2 + (i * 2))))
            {
                return true;
            }
        }
        return false;
    }

    private bool LigatureApply(int lig)
    {
        if (!Buffer.Successful || lig == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = T;
        uint ligGlyph = R.U16(t, lig);
        int count = R.U16(t, lig + 2);
        if (count == 0)
        {
            return false;
        }
        if (count == 1)
        {
            ReplaceGlyph(ligGlyph);
            return true;
        }
        if (count > MaxContextLength)
        {
            return false;
        }
        if (!MatchInput(count, lig + 4, MatchKind.Glyph, 0, out int matchEnd, out uint totalComponentCount, wantComponents: true))
        {
            Buffer.UnsafeToConcat(Buffer.Idx, matchEnd);
            return false;
        }
        LigateInput(count, matchEnd, ligGlyph, totalComponentCount);
        return true;
    }

    private bool ReverseChainSingleSubst(int sub, ushort[]? cache)
    {
        ReadOnlySpan<byte> t = T;
        if (R.U16(t, sub) != 1)
        {
            return false;
        }
        int index = Coverage.Get(t, Off16(sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        if (NestingLevelLeft != MaxNestingLevel)
        {
            return false;
        }
        int backtrackCount = R.U16(t, sub + 4);
        int backtrack = sub + 6;
        int lookaheadAt = backtrack + (backtrackCount * 2);
        int lookaheadCount = R.U16(t, lookaheadAt);
        int lookahead = lookaheadAt + 2;
        int substAt = lookahead + (lookaheadCount * 2);
        int substCount = R.U16(t, substAt);
        if (index >= substCount)
        {
            return false;
        }
        int startIndex = 0, endIndex = 0;
        if (MatchBacktrack(backtrackCount, backtrack, MatchKind.Coverage, sub, out startIndex) &&
            MatchLookahead(lookaheadCount, lookahead, MatchKind.Coverage, sub, Buffer.Idx + 1, out endIndex))
        {
            Buffer.UnsafeToBreakFromOutBuffer(startIndex, endIndex);
            ReplaceGlyphInplace(R.U16(t, substAt + 2 + (index * 2)));
            return true;
        }
        Buffer.UnsafeToConcatFromOutBuffer(startIndex, endIndex);
        return false;
    }
}
