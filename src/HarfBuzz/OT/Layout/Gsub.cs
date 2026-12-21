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

    private bool SingleSubst(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => SingleSubstFormat1<SmallTypes>(sub, cache),
        2 => SingleSubstFormat2<SmallTypes>(sub, cache),
        3 => SingleSubstFormat1<MediumTypes>(sub, cache),
        4 => SingleSubstFormat2<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>SingleSubstFormat1_3::apply</c>: format, coverage, delta (wrapping at the glyph id size).</summary>
    private bool SingleSubstFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        uint glyph = Buffer.Cur().Codepoint;
        if (Coverage.Get(t, LT.LOff<TT>(t, sub, 2), glyph, cache, 0) == Coverage.NotCovered)
        {
            return false;
        }
        uint d = TT.U(t, sub + 2 + TT.LSize);
        uint mask = (1u << (8 * TT.Size)) - 1;
        ReplaceGlyph((glyph + d) & mask);
        return true;
    }

    /// <summary><c>SingleSubstFormat2_4::apply</c>: format, coverage, substitute glyph ids.</summary>
    private bool SingleSubstFormat2<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), Buffer.Cur().Codepoint, cache, 0);
        int array = sub + 2 + TT.LSize;
        if (index == Coverage.NotCovered || index >= TT.U(t, array))
        {
            return false;
        }
        ReplaceGlyph(TT.U(t, array + TT.Size + (index * TT.Size)));
        return true;
    }

    private bool MultipleSubst(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => MultipleSubstFormat1<SmallTypes>(sub, cache),
        2 => MultipleSubstFormat1<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>MultipleSubstFormat1_2::apply</c> and <c>Sequence::apply</c>.</summary>
    private bool MultipleSubstFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int array = sub + 2 + TT.LSize;
        int seq = index < TT.U(t, array) ? LT.Off<TT>(t, sub, 2 + TT.LSize + TT.Size + (index * TT.Size)) : 0;
        int count = seq == 0 ? 0 : R.U16(t, seq);
        if (count == 1)
        {
            ReplaceGlyph(TT.U(t, seq + 2));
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
            OutputGlyphForComponent(TT.U(t, seq + 2 + (i * TT.Size)), klass);
        }
        Buffer.SkipGlyph();
        return true;
    }

    private bool AlternateSubst(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => AlternateSubstFormat1<SmallTypes>(sub, cache),
        2 => AlternateSubstFormat1<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>AlternateSubstFormat1_2::apply</c> and <c>AlternateSet::apply</c>.</summary>
    private bool AlternateSubstFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int array = sub + 2 + TT.LSize;
        int set = index < TT.U(t, array) ? LT.Off<TT>(t, sub, 2 + TT.LSize + TT.Size + (index * TT.Size)) : 0;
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
        ReplaceGlyph(TT.U(t, set + 2 + ((int)(altIndex - 1) * TT.Size)));
        return true;
    }

    private bool LigatureSubst(int sub, ushort[]? cache, SetDigest[]? setDigests) => R.U16(T, sub) switch
    {
        1 => LigatureSubstFormat1<SmallTypes>(sub, cache, setDigests),
        2 => LigatureSubstFormat1<MediumTypes>(sub, cache, setDigests),
        _ => false,
    };

    private bool LigatureSubstFormat1<TT>(int sub, ushort[]? cache, SetDigest[]? setDigests)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int array = sub + 2 + TT.LSize;
        int set = index < TT.U(t, array) ? LT.Off<TT>(t, sub, 2 + TT.LSize + TT.Size + (index * TT.Size)) : 0;
        return set != 0 && LigatureSetApply<TT>(set, setDigests is not null && (uint)index < (uint)setDigests.Length ? setDigests[index] : SetDigest.Full);
    }

    /// <summary><c>LigatureSet::apply</c>: Array16Of&lt;Types::OffsetTo&lt;Ligature&gt;&gt;.</summary>
    private bool LigatureSetApply<TT>(int set, in SetDigest seconds)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int numLigs = R.U16(t, set);
        if (numLigs <= 1)
        {
            return LigatureSetApplySlow<TT>(set, numLigs);
        }
        SkippyIter skippy = IterContext;
        skippy.Reset(Buffer.Idx);
        skippy.SetMatchFunc(MatchKind.Always, 0);
        if (!skippy.Next(out int unsafeTo))
        {
            return LigatureSetApplySlow<TT>(set, numLigs);
        }
        uint second = Buffer.Info[skippy.Idx].Codepoint;
        unsafeTo = skippy.Idx + 1;
        if (skippy.DoMaySkip(Buffer.Info[skippy.Idx]) != SkippyIter.MaySkip.No)
        {
            return LigatureSetApplySlow<TT>(set, numLigs);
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
            int lig = LT.Off<TT>(t, set, 2 + (i * TT.Size));
            int compCount = R.U16(t, lig + TT.Size);
            if (compCount <= 1 || TT.U(t, lig + TT.Size + 2) == second)
            {
                if (LigatureApply<TT>(lig))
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

    private bool LigatureSetApplySlow<TT>(int set, int numLigs)
        where TT : ILayoutTypes
    {
        for (int i = 0; i < numLigs; i++)
        {
            if (LigatureApply<TT>(LT.Off<TT>(T, set, 2 + (i * TT.Size))))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary><c>Ligature::apply</c>: ligature glyph, then a HeadlessArray16Of of component glyph ids.</summary>
    private bool LigatureApply<TT>(int lig)
        where TT : ILayoutTypes
    {
        if (!Buffer.Successful || lig == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = T;
        uint ligGlyph = TT.U(t, lig);
        int count = R.U16(t, lig + TT.Size);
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
        if (!MatchInput(count, lig + TT.Size + 2, TT.Size, MatchKind.Glyph, 0, out int matchEnd, out uint totalComponentCount, wantComponents: true))
        {
            Buffer.UnsafeToConcat(Buffer.Idx, matchEnd);
            return false;
        }
        LigateInput(count, matchEnd, ligGlyph, totalComponentCount);
        return true;
    }

    private bool ReverseChainSingleSubst(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => ReverseChainSingleSubstFormat1<SmallTypes>(sub, cache),
        2 => ReverseChainSingleSubstFormat1<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary>
    /// <c>ReverseChainSingleSubstFormat1_2::apply</c>: format, coverage, Array16Of backtrack and lookahead coverage
    /// offsets, then <c>Types::ArrayOf</c> substitute glyph ids.
    /// </summary>
    private bool ReverseChainSingleSubstFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        if (NestingLevelLeft != MaxNestingLevel)
        {
            return false;
        }
        int backtrackAt = sub + 2 + TT.LSize;
        int backtrackCount = R.U16(t, backtrackAt);
        int backtrack = backtrackAt + 2;
        int lookaheadAt = backtrack + (backtrackCount * TT.Size);
        int lookaheadCount = R.U16(t, lookaheadAt);
        int lookahead = lookaheadAt + 2;
        int substAt = lookahead + (lookaheadCount * TT.Size);
        uint substCount = TT.U(t, substAt);
        if (index >= substCount)
        {
            return false;
        }
        int startIndex = 0, endIndex = 0;
        if (MatchBacktrack(backtrackCount, backtrack, TT.Size, MatchKind.Coverage, sub, out startIndex) &&
            MatchLookahead(lookaheadCount, lookahead, TT.Size, MatchKind.Coverage, sub, Buffer.Idx + 1, out endIndex))
        {
            Buffer.UnsafeToBreakFromOutBuffer(startIndex, endIndex);
            ReplaceGlyphInplace(TT.U(t, substAt + TT.Size + (index * TT.Size)));
            return true;
        }
        Buffer.UnsafeToConcatFromOutBuffer(startIndex, endIndex);
        return false;
    }
}
