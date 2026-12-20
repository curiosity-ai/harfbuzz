// Port of the subroutine subsetting machinery of hb-subset-cff-common.hh: parsed_cs_op_t,
// parsed_cs_str_t, subr_subset_param_t, subr_remap_t and the hint-dropping / closure / encoding walks
// of subr_subsetter_t.
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset.Cff;

internal sealed class ParsedCsOp
{
    public int Start, Length;
    public uint Op;
    public bool Hinting;
    public uint SubrNum;
}

/// <summary><c>parsed_cs_str_t</c> (always in per-token mode: coalescing only changes memory use).</summary>
internal sealed class ParsedCsStr
{
    public readonly List<ParsedCsOp> Values = [];
    public int OpStart;
    public bool Parsed, PrefixDropped, HasPrefix, HasCalls;
    public uint PrefixOp = CffOp.Invalid;
    public double PrefixNum;

    public void AddOp(uint op, CsEnv env) => AddOp(op, env.Start, env.Length, env.Offset, 0);

    public void AddOp(uint op, int start, int length, int offset, uint subrNum)
    {
        if (Parsed) return;
        // hb_array_t::sub_array (opStart, offset - opStart), clamped.
        int s = Math.Min(OpStart, length);
        int n = Math.Max(0, Math.Min(offset - OpStart, length - s));
        Values.Add(new ParsedCsOp { Op = op, Start = start + s, Length = n, SubrNum = subrNum });
        OpStart = offset;
    }

    public bool HasImmediateSubrNumber()
    {
        if (Parsed) return true;
        uint op = Values.Count != 0 ? Values[^1].Op : CffOp.Invalid;
        return op == CffOp.ShortInt || op == CffOp.FixedCs || (op >= CffOp.OneByteIntFirst && op <= CffOp.TwoByteNegInt3);
    }

    public void AddCallOp(uint op, int start, int length, int offset, uint subrNum)
    {
        if (Parsed) return;
        HasCalls = true;
        if (Values.Count != 0) Values.RemoveAt(Values.Count - 1);
        AddOp(op, start, length, offset, subrNum);
    }

    public void SetPrefix(double num, uint op = CffOp.Invalid)
    {
        HasPrefix = true;
        PrefixOp = op;
        PrefixNum = num;
    }

    public bool AtEnd(int pos) => pos + 1 >= Values.Count || Values[pos + 1].Op == CffOp.Return;
}

/// <summary><c>subr_subset_param_t</c>.</summary>
internal sealed class SubrSubsetParam(ParsedCsStr charstring, ParsedCsStr[] globalSubrs, ParsedCsStr[] localSubrs, Set globalClosure,
    Set localClosure, bool dropHints)
{
    public ParsedCsStr Current = charstring;
    public readonly ParsedCsStr ParsedCharstring = charstring;
    public readonly ParsedCsStr[] ParsedGlobalSubrs = globalSubrs;
    public readonly ParsedCsStr[] ParsedLocalSubrs = localSubrs;
    public readonly Set GlobalClosure = globalClosure;
    public readonly Set LocalClosure = localClosure;
    public readonly bool DropHints = dropHints;

    public ParsedCsStr? GetParsedStrForContext(CallContext context) => context.Type switch
    {
        CsType.CharString => ParsedCharstring,
        CsType.LocalSubr => context.SubrNum < (uint)ParsedLocalSubrs.Length ? ParsedLocalSubrs[context.SubrNum] : null,
        CsType.GlobalSubr => context.SubrNum < (uint)ParsedGlobalSubrs.Length ? ParsedGlobalSubrs[context.SubrNum] : null,
        _ => null,
    };

    public void SetCurrentStr(CsEnv env, bool calling)
    {
        ParsedCsStr? s = GetParsedStrForContext(env.Context);
        if (s is null)
        {
            env.SetError();
            return;
        }
        if (calling && !s.Parsed && s.Values.Count > 0) env.SetError();
        else Current = s;
    }
}

/// <summary><c>subr_remap_t</c>.</summary>
internal sealed class SubrRemap
{
    public readonly IncBimap Map = new();
    public int Bias;

    public void Create(Set closure)
    {
        Map.Clear();
        foreach (uint n in closure) Map.Add(n);
        int pop = Map.Population;
        Bias = pop < 1240 ? 107 : pop < 33900 ? 1131 : 32768;
    }

    public int BiasedNum(uint oldNum) => (int)Map[oldNum] - Bias;
}

/// <summary>The program-independent walks of <c>subr_subsetter_t</c>.</summary>
internal sealed class SubrSubsetter
{
    public readonly SubsetPlan Plan;
    public readonly byte[] T;
    public readonly int FdCount;
    public ParsedCsStr[] ParsedCharstrings = [];
    public ParsedCsStr[] ParsedGlobalSubrs = [];
    public ParsedCsStr[][] ParsedLocalSubrs = [];
    public readonly Set GlobalClosure = new();
    public readonly Set[] LocalClosures;
    public readonly SubrRemap GlobalRemap = new();
    public readonly SubrRemap[] LocalRemaps;

    public SubrSubsetter(SubsetPlan plan, byte[] t, int fdCount)
    {
        Plan = plan;
        T = t;
        FdCount = fdCount;
        LocalClosures = new Set[fdCount];
        LocalRemaps = new SubrRemap[fdCount];
        for (int i = 0; i < fdCount; i++)
        {
            LocalClosures[i] = new Set();
            LocalRemaps[i] = new SubrRemap();
        }
    }

    public bool NoHinting => (Plan.Flags & SubsetFlags.NoHinting) != 0;

    private sealed class DropHintsParam
    {
        public bool SeenMoveto, EndsInHint, AllDropped;
        public readonly ParsedCsOp?[] VsindexPath = new ParsedCsOp?[CsEnv.MaxCallLimit + 1];
        public int VsindexPathLength;
        public int Depth;
    }

    /// <summary>Phase 3 for one glyph (<c>drop_hints_in_str</c> + prefix bookkeeping).</summary>
    public void DropHintsForGlyph(ParsedCsStr cs, SubrSubsetParam param, List<(int Glyph, ParsedCsOp Op)> pendingVsindex, int i)
    {
        DropHintsParam drop = new();
        bool hasHint = DropHintsInStr(cs, param, drop);
        if ((hasHint || drop.VsindexPathLength != 0) && cs.HasPrefix)
        {
            if (drop.VsindexPathLength == 0 || drop.VsindexPath[0]!.Hinting)
            {
                cs.PrefixDropped = true;
            }
            else
            {
                for (int j = 1; j < drop.VsindexPathLength; j++) pendingVsindex.Add((i, drop.VsindexPath[j]!));
            }
        }
    }

    private bool DropHintsInSubr(ParsedCsStr str, int pos, ParsedCsStr[] subrs, uint subrNum, SubrSubsetParam param, DropHintsParam drop)
    {
        drop.EndsInHint = false;
        if (drop.Depth >= CsEnv.MaxCallLimit)
        {
            drop.AllDropped = false;
            return false;
        }
        if (drop.VsindexPathLength == 0) drop.VsindexPath[drop.Depth] = str.Values[pos];
        drop.Depth++;
        bool hasHint = subrNum < (uint)subrs.Length && DropHintsInStr(subrs[subrNum], param, drop);
        drop.Depth--;

        if (drop.EndsInHint)
        {
            str.Values[pos].Hinting = true;
            if (!str.AtEnd(pos)) drop.EndsInHint = false;
        }
        else if (drop.AllDropped)
        {
            str.Values[pos].Hinting = true;
        }
        return hasHint;
    }

    private bool DropHintsInStr(ParsedCsStr str, SubrSubsetParam param, DropHintsParam drop)
    {
        bool seenHint = false;
        List<ParsedCsOp> values = str.Values;
        int count = values.Count;
        for (int pos = 0; pos < count; pos++)
        {
            bool hasHint = false;
            uint op = values[pos].Op;
            switch (op)
            {
                case CffOp.CallSubr:
                    hasHint = DropHintsInSubr(str, pos, param.ParsedLocalSubrs, values[pos].SubrNum, param, drop);
                    break;
                case CffOp.CallGsubr:
                    hasHint = DropHintsInSubr(str, pos, param.ParsedGlobalSubrs, values[pos].SubrNum, param, drop);
                    break;
                case CffOp.VsIndexCs:
                    if (drop.VsindexPathLength == 0)
                    {
                        drop.VsindexPath[drop.Depth] = values[pos];
                        drop.VsindexPathLength = drop.Depth + 1;
                    }
                    break;
                case CffOp.Rmoveto:
                case CffOp.Hmoveto:
                case CffOp.Vmoveto:
                    drop.SeenMoveto = true;
                    break;
                case CffOp.Hintmask:
                case CffOp.Cntrmask:
                    if (drop.SeenMoveto)
                    {
                        values[pos].Hinting = true;
                        break;
                    }
                    goto case CffOp.Hstem;
                case CffOp.Hstemhm:
                case CffOp.Vstemhm:
                case CffOp.Hstem:
                case CffOp.Vstem:
                    hasHint = true;
                    values[pos].Hinting = true;
                    if (str.AtEnd(pos)) drop.EndsInHint = true;
                    break;
                default:
                    if (op == CffOp.DotSection) values[pos].Hinting = true;
                    break;
            }
            if (hasHint)
            {
                for (int i = pos - 1; i >= 0; i--)
                {
                    if (values[i].Hinting) break;
                    values[i].Hinting = true;
                }
                seenHint |= hasHint;
            }
        }

        drop.AllDropped = true;
        for (int pos = 0; pos < count; pos++)
        {
            ParsedCsOp csop = values[pos];
            if (csop.Op == CffOp.Return) break;
            if (!csop.Hinting)
            {
                drop.AllDropped = false;
                break;
            }
        }
        return seenHint;
    }

    /// <summary><c>closure_subroutines</c>.</summary>
    public void ClosureSubroutines(Func<uint, int> fdOf)
    {
        GlobalClosure.Clear();
        foreach (Set s in LocalClosures) s.Clear();
        List<(uint New, uint Old)> list = Plan.NewToOldGidList;
        for (int i = 0; i < list.Count; i++)
        {
            int fd = fdOf(list[i].Old);
            CollectSubrRefsInStr(ParsedCharstrings[i], ParsedLocalSubrs[fd], LocalClosures[fd], 0);
        }
    }

    private void CollectSubrRefsInSubr(uint subrNum, ParsedCsStr[] subrs, Set closure, ParsedCsStr[] localSubrs, Set localClosure, int depth)
    {
        if (closure.Has(subrNum)) return;
        closure.Add(subrNum);
        if (depth >= CsEnv.MaxCallLimit) return;
        if (subrNum < (uint)subrs.Length) CollectSubrRefsInStr(subrs[subrNum], localSubrs, localClosure, depth + 1);
    }

    private void CollectSubrRefsInStr(ParsedCsStr str, ParsedCsStr[] localSubrs, Set localClosure, int depth)
    {
        if (!str.HasCalls) return;
        bool dropHints = NoHinting;
        foreach (ParsedCsOp opstr in str.Values)
        {
            if (dropHints && opstr.Hinting) continue;
            if (opstr.Op == CffOp.CallSubr)
                CollectSubrRefsInSubr(opstr.SubrNum, localSubrs, localClosure, localSubrs, localClosure, depth);
            else if (opstr.Op == CffOp.CallGsubr)
                CollectSubrRefsInSubr(opstr.SubrNum, ParsedGlobalSubrs, GlobalClosure, localSubrs, localClosure, depth);
        }
    }

    public void CreateRemaps()
    {
        GlobalRemap.Create(GlobalClosure);
        for (int i = 0; i < FdCount; i++) LocalRemaps[i].Create(LocalClosures[i]);
    }

    /// <summary><c>encode_str</c>.</summary>
    public bool EncodeStr(ParsedCsStr str, int fd, StrBuff buff, bool encodePrefix = true)
    {
        buff.Reset();
        bool hinting = !NoHinting;
        if (encodePrefix && str.HasPrefix && !hinting && str.PrefixDropped)
        {
            buff.EncodeNumCs(str.PrefixNum);
            if (str.PrefixOp != CffOp.Invalid) buff.EncodeOp(str.PrefixOp);
        }
        foreach (ParsedCsOp opstr in str.Values)
        {
            if (!hinting && opstr.Hinting) continue;
            if (opstr.Op == CffOp.CallSubr) buff.EncodeInt(LocalRemaps[fd].BiasedNum(opstr.SubrNum));
            else if (opstr.Op == CffOp.CallGsubr) buff.EncodeInt(GlobalRemap.BiasedNum(opstr.SubrNum));
            buff.CopyStr(T.AsSpan(opstr.Start, opstr.Length));
        }
        return !buff.Error;
    }

    /// <summary><c>encode_subrs</c>.</summary>
    public bool EncodeSubrs(ParsedCsStr[] subrs, SubrRemap remap, int fd, List<byte[]> output)
    {
        int count = remap.Map.Population;
        StrBuff buff = new();
        for (uint newNum = 0; newNum < count; newNum++)
        {
            uint oldNum = remap.Map.Backward(newNum);
            if (oldNum >= (uint)subrs.Length) return false;
            if (!EncodeStr(subrs[oldNum], fd, buff)) return false;
            output.Add(buff.ToArray());
        }
        return true;
    }
}
