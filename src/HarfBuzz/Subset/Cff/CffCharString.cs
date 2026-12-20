// Port of the charstring interpreter the subsetter uses: cs_interp_env_t / cs_opset_t / cs_interpreter_t
// (hb-cff-interp-cs-common.hh) and cff1_cs_interp_env_t / cff1_cs_opset_t (hb-cff1-interp-cs.hh), with
// the null path procedures (the subsetter never draws).
namespace HarfBuzz.Subset.Cff;

internal enum CsType
{
    CharString,
    GlobalSubr,
    LocalSubr,
}

internal struct CallContext
{
    public int Start, Length, Offset;
    public CsType Type;
    public uint SubrNum;
}

/// <summary><c>biased_subrs_t</c>.</summary>
internal readonly struct BiasedSubrs
{
    public readonly CffIndex Subrs;
    public readonly uint Bias;

    public BiasedSubrs(CffIndex subrs)
    {
        Subrs = subrs;
        uint n = Count;
        Bias = n < 1240 ? 107u : n < 33900 ? 1131u : 32768u;
    }

    public uint Count => Subrs.IsNull ? 0 : Subrs.Count;
}

/// <summary><c>blend_arg_t</c>'s blend part: an operand's per-region deltas.</summary>
internal sealed class BlendArg(int numValues, int valueIndex, double[] deltas)
{
    public readonly int NumValues = numValues;
    public readonly int ValueIndex = valueIndex;
    public readonly double[] Deltas = deltas;
}

/// <summary><c>cs_interp_env_t</c> + <c>cff1_cs_interp_env_t</c> (and the CFF2 additions).</summary>
internal class CsEnv
{
    public const int MaxCallLimit = 10;
    public const int MaxOps = 200000;

    public readonly byte[] T;
    public int Start, Length, Offset;
    public readonly double[] Args = new double[513];
    public int ArgCount;
    public bool ArgError;

    public CallContext Context;
    public readonly CallContext[] CallStack = new CallContext[MaxCallLimit];
    public int CallCount;
    public bool CallError;

    public bool EndChar;
    public bool SeenMoveto = true;
    public bool SeenHintmask;
    public uint HstemCount, VstemCount, HintmaskSize;
    public BiasedSubrs GlobalSubrs, LocalSubrs;

    // CFF2: charstrings end without endchar/return; operands can carry blend deltas.
    public bool IsCff2;
    public BlendArg?[]? Blends;

    /// <summary>The work budget left (for <c>spend_budget</c>); set by <see cref="Cff1CsOpset.Interpret(ref long)"/>.</summary>
    public long BudgetRemaining = long.MaxValue;

    // CFF1.
    public bool ProcessedWidth, HasWidth;
    public int ArgStart;
    public double Width;

    public CsEnv(byte[] t, int start, int length, CffIndex globalSubrs, CffIndex localSubrs)
    {
        T = t;
        Start = start;
        Length = length;
        Context = new CallContext { Start = start, Length = length, Type = CsType.CharString };
        GlobalSubrs = new BiasedSubrs(globalSubrs);
        LocalSubrs = new BiasedSubrs(localSubrs);
    }

    public bool StrError => Offset > Length;

    public virtual bool InError => CallError || StrError || ArgError;

    public void SetError() => Offset = Length + 1;

    public bool Avail(int count = 1) => Offset + count <= Length;

    public byte this[int i]
    {
        get
        {
            if ((uint)(Offset + i) >= (uint)Length)
            {
                SetError();
                return 0;
            }
            return T[Start + Offset + i];
        }
    }

    public void Inc(int count = 1) => Offset += count;

    public uint FetchOp()
    {
        if (!Avail())
        {
            // cff2_cs_interp_env_t::fetch_op makes up the return or endchar op.
            if (IsCff2) return CallCount == 0 ? CffOp.EndChar : CffOp.Return;
            SetError();
            return CffOp.Invalid;
        }
        uint op = T[Start + Offset];
        Offset++;
        if (op == CffOp.Escape)
        {
            if (!Avail())
            {
                SetError();
                return CffOp.Invalid;
            }
            op = CffOp.Esc(T[Start + Offset]);
            Offset++;
        }
        return op;
    }

    public void Push(double v)
    {
        if (ArgCount < Args.Length)
        {
            if (Blends is not null) Blends[ArgCount] = null;
            Args[ArgCount++] = v;
        }
        else
        {
            ArgError = true;
        }
    }

    /// <summary><c>spend_budget</c>: charges extra work to the interpreter's budget.</summary>
    public bool SpendBudget(long cost, long mult = 1)
    {
        long total = cost * mult;
        if (BudgetRemaining < total)
        {
            BudgetRemaining = 0;
            return false;
        }
        BudgetRemaining -= total;
        return true;
    }

    public double Pop()
    {
        if (ArgCount > 0) return Args[--ArgCount];
        ArgError = true;
        return 0;
    }

    public void PopN(int n)
    {
        if (ArgCount >= n) ArgCount -= n;
        else ArgError = true;
    }

    public double EvalArg(int i)
    {
        if ((uint)i >= (uint)ArgCount)
        {
            ArgError = true;
            return 0;
        }
        return Args[i];
    }

    public int PopInt()
    {
        double v = Pop();
        if (!(v >= int.MinValue && v <= int.MaxValue))
        {
            ArgError = true;
            return 0;
        }
        return (int)v;
    }

    public virtual void ClearArgs()
    {
        ArgStart = 0;
        PopN(ArgCount);
    }

    public bool PopSubrNum(BiasedSubrs subrs, out uint subrNum)
    {
        subrNum = 0;
        int n = PopInt();
        n += (int)subrs.Bias;
        if (n < 0 || (uint)n >= subrs.Count) return false;
        subrNum = (uint)n;
        return true;
    }

    public void CallSubr(BiasedSubrs subrs, CsType type)
    {
        if (!PopSubrNum(subrs, out uint subrNum) || CallCount >= MaxCallLimit)
        {
            SetError();
            return;
        }
        Context.Start = Start;
        Context.Length = Length;
        Context.Offset = Offset;
        CallStack[CallCount++] = Context;
        (int s, int l) = subrs.Subrs[T, subrNum];
        Context = new CallContext { Start = s, Length = l, Offset = 0, Type = type, SubrNum = subrNum };
        Start = s;
        Length = l;
        Offset = 0;
    }

    public void ReturnFromSubr()
    {
        if (StrError) SetError();
        if (CallCount > 0)
        {
            Context = CallStack[--CallCount];
        }
        else
        {
            CallError = true;
            Context = default;
        }
        Start = Context.Start;
        Length = Context.Length;
        Offset = Context.Offset;
    }

    public void DetermineHintmaskSize()
    {
        if (!SeenHintmask)
        {
            VstemCount += (uint)ArgCount / 2;
            HintmaskSize = (HstemCount + VstemCount + 7) >> 3;
            SeenHintmask = true;
        }
    }

    public void SetWidth(bool hasWidth)
    {
        if (!ProcessedWidth && ArgCount > 0)
        {
            if (hasWidth)
            {
                Width = Args[0];
                HasWidth = true;
                ArgStart = 1;
            }
        }
        ProcessedWidth = true;
    }

    /// <summary><c>opset_t::process_op</c>: integer operands; anything else clears the stack.</summary>
    public void ProcessNumber(uint op)
    {
        if (op >= CffOp.OneByteIntFirst && op <= CffOp.OneByteIntLast)
        {
            Push((int)op - 139);
        }
        else if (op >= CffOp.TwoBytePosInt0 && op <= CffOp.TwoBytePosInt3)
        {
            Push(((short)(op - CffOp.TwoBytePosInt0) * 256) + this[0] + 108);
            Inc();
        }
        else if (op >= CffOp.TwoByteNegInt0 && op <= CffOp.TwoByteNegInt3)
        {
            Push((-(short)(op - CffOp.TwoByteNegInt0) * 256) - this[0] - 108);
            Inc();
        }
        else if (op == CffOp.ShortInt)
        {
            Push((short)((this[0] << 8) | this[1]));
            Inc(2);
        }
        else
        {
            ClearArgs();
        }
    }

    public bool PushFixedFromSubstr()
    {
        if (!Avail(4)) return false;
        int v = (int)(((uint)this[0] << 24) | ((uint)this[1] << 16) | ((uint)this[2] << 8) | this[3]);
        Push(v / 65536.0);
        Inc(4);
        return true;
    }
}

/// <summary><c>cs_opset_t</c> + <c>cff1_cs_opset_t</c> with overridable flush hooks.</summary>
internal abstract class Cff1CsOpset(CsEnv env)
{
    public readonly CsEnv Env = env;

    /// <summary><c>cs_interpreter_t::interpret</c> without a work budget.</summary>
    public bool Interpret()
    {
        long unlimited = long.MaxValue;
        return Interpret(ref unlimited);
    }

    /// <summary>
    /// <c>cs_interpreter_t::interpret</c>: the operator count is capped by the remaining
    /// <paramref name="budget"/>, which is charged with the operators run.
    /// </summary>
    public bool Interpret(ref long budget)
    {
        Env.EndChar = false;
        Env.BudgetRemaining = budget;
        int maxOps = (int)Math.Clamp(budget, 0, CsEnv.MaxOps);
        int startOps = maxOps;
        bool ret = true;
        if (maxOps != 0)
        {
            while (true)
            {
                ProcessOp(Env.FetchOp());
                if (Env.InError || --maxOps == 0)
                {
                    Env.SetError();
                    ret = false;
                    break;
                }
                if (Env.EndChar) break;
            }
        }
        else
        {
            Env.SetError();
            ret = false;
        }
        // Extra work charged by spend_budget comes on top of the operators run.
        budget = Env.BudgetRemaining - (startOps - maxOps);
        return ret;
    }

    /// <summary><c>CFF::get_subset_budget</c>: the charstring work budget of one subset of a table.</summary>
    public static long GetSubsetBudget(int tableLength) => Math.Max(1L << 25, 96L * tableLength);

    /// <summary><c>cff1_cs_opset_t::process_op</c>.</summary>
    public virtual void ProcessOp(uint op)
    {
        if (op == CffOp.DotSection)
        {
            FlushOp(op);
            return;
        }
        if (op == CffOp.EndChar)
        {
            CheckWidth(op);
            if (Env.ArgCount >= 4) ProcessSeac();
            FlushArgsAndOp(op);
            Env.EndChar = true;
            return;
        }
        CsProcessOp(op);
    }

    /// <summary><c>cs_opset_t::process_op</c>.</summary>
    protected void CsProcessOp(uint op)
    {
        switch (op)
        {
            case CffOp.Return:
                Env.ReturnFromSubr();
                return;
            case CffOp.FixedCs:
                Env.PushFixedFromSubstr();
                return;
            case CffOp.CallSubr:
                Env.CallSubr(Env.LocalSubrs, CsType.LocalSubr);
                return;
            case CffOp.CallGsubr:
                Env.CallSubr(Env.GlobalSubrs, CsType.GlobalSubr);
                return;
            case CffOp.Hstem:
            case CffOp.Hstemhm:
                CheckWidth(op);
                Env.HstemCount += (uint)Env.ArgCount / 2;
                FlushArgsAndOp(op);
                return;
            case CffOp.Vstem:
            case CffOp.Vstemhm:
                CheckWidth(op);
                Env.VstemCount += (uint)Env.ArgCount / 2;
                FlushArgsAndOp(op);
                return;
            case CffOp.Hintmask:
            case CffOp.Cntrmask:
                CheckWidth(op);
                Env.DetermineHintmaskSize();
                if (Env.Avail((int)Env.HintmaskSize))
                {
                    FlushHintmask(op);
                    Env.Inc((int)Env.HintmaskSize);
                }
                return;
            case CffOp.Rmoveto:
            case CffOp.Hmoveto:
            case CffOp.Vmoveto:
                CheckWidth(op);
                if (!Env.SeenMoveto)
                {
                    Env.DetermineHintmaskSize();
                    Env.SeenMoveto = true;
                }
                FlushArgsAndOp(op);
                return;
            case CffOp.Rlineto:
            case CffOp.Hlineto:
            case CffOp.Vlineto:
            case CffOp.Rrcurveto:
            case CffOp.Rcurveline:
            case CffOp.Rlinecurve:
            case CffOp.Vvcurveto:
            case CffOp.Hhcurveto:
            case CffOp.Vhcurveto:
            case CffOp.Hvcurveto:
                FlushArgsAndOp(op);
                return;
        }
        if (op == CffOp.Hflex || op == CffOp.Flex || op == CffOp.Hflex1 || op == CffOp.Flex1)
        {
            FlushArgsAndOp(op);
            return;
        }
        Env.ProcessNumber(op);
    }

    /// <summary><c>cff1_cs_opset_t::check_width</c>.</summary>
    protected virtual void CheckWidth(uint op)
    {
        if (Env.ProcessedWidth) return;
        bool hasWidth;
        switch (op)
        {
            case CffOp.EndChar:
            case CffOp.Hstem:
            case CffOp.Hstemhm:
            case CffOp.Vstem:
            case CffOp.Vstemhm:
            case CffOp.Hintmask:
            case CffOp.Cntrmask:
                hasWidth = (Env.ArgCount & 1) != 0;
                break;
            case CffOp.Hmoveto:
            case CffOp.Vmoveto:
                hasWidth = Env.ArgCount > 1;
                break;
            case CffOp.Rmoveto:
                hasWidth = Env.ArgCount > 2;
                break;
            default:
                return;
        }
        Env.SetWidth(hasWidth);
    }

    protected virtual void ProcessSeac()
    {
    }

    protected virtual void FlushArgsAndOp(uint op)
    {
        FlushArgs();
        FlushOp(op);
    }

    /// <summary><c>cff1_cs_opset_t::flush_args</c>: pops everything, the width included.</summary>
    protected virtual void FlushArgs()
    {
        Env.PopN(Env.ArgCount);
        Env.ClearArgs();
    }

    protected virtual void FlushOp(uint op)
    {
    }

    protected virtual void FlushHintmask(uint op) => FlushArgsAndOp(op);
}
