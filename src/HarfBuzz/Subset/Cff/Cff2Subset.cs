// Port of hb-subset-cff2.cc (without partial or full instancing, nor the CFF1 downgrade), the parts of
// hb-ot-cff2-table.hh the subsetter uses (accelerator_templ_t with the subset private dict opset) and the
// charstring interpreter of hb-cff2-interp-cs.hh (cff2_cs_interp_env_t, cff2_cs_opset_t, blend_arg_t).
using HarfBuzz.OT;
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset.Cff;

/// <summary>A parsed CFF2 Font DICT (<c>cff2_font_dict_values_t</c>).</summary>
internal sealed class Cff2FontDict
{
    public readonly DictValues Dict = new();
    public uint PrivateOffset, PrivateSize;
}

/// <summary>A parsed CFF2 Private DICT (<c>cff2_private_dict_values_subset_t</c>).</summary>
internal sealed class Cff2PrivateDict
{
    public readonly DictValues Dict = new();
    public int SubrsOffset;
    public CffIndex LocalSubrs = CffIndex.Null;
    public uint Ivs;
}

/// <summary><c>OT::cff2::accelerator_subset_t</c>.</summary>
internal sealed class Cff2Accelerator
{
    private const int MaxPrivateDictOpsMin = 16384; // HB_CFF_MAX_PRIVATE_DICT_OPS_MIN

    public readonly byte[] T;
    public readonly bool IsValid;
    public readonly DictValues TopDict = new();
    public int CharStringsOffset, FdArrayOffset, VStoreOffset, FdSelectOffset;
    public CffIndex GlobalSubrs = CffIndex.Null, CharStrings = CffIndex.Null, FdArray = CffIndex.Null;
    public FdSelect FdSelect;

    /// <summary>The CFF2ItemVariationStore (u16 size, then the ItemVariationStore); 0 when absent.</summary>
    public int VarStore;
    public uint NumGlyphs, FdCount;
    public readonly List<Cff2FontDict> FontDicts = [];
    public Cff2PrivateDict[] PrivateDicts = [];

    public Cff2Accelerator(byte[] t, Face face)
    {
        T = t;
        IsValid = Init(face);
    }

    /// <summary>Offset of the ItemVariationStore inside the CFF2 table; 0 when there is none.</summary>
    public int Ivs => VarStore == 0 ? 0 : VarStore + 2;

    /// <summary><c>ItemVariationStore::get_region_index_count</c>.</summary>
    public uint RegionIndexCount(uint major)
    {
        int ivs = Ivs;
        if (ivs == 0 || major >= (uint)VarStoreReader.DataSetCount(T, ivs)) return 0;
        return (uint)VarStoreReader.RegionIndexCount(T, VarStoreReader.DataSet(T, ivs, (int)major));
    }

    /// <summary><c>ItemVariationStore::get_region_scalars</c> for VarData <paramref name="major"/>.</summary>
    public float[] RegionScalars(uint major, ReadOnlySpan<int> coords)
    {
        uint count = RegionIndexCount(major);
        float[] scalars = new float[count];
        if (count == 0) return scalars;
        int ivs = Ivs;
        int vd = VarStoreReader.DataSet(T, ivs, (int)major);
        int regions = VarStoreReader.Regions(T, ivs);
        for (int i = 0; i < count; i++)
            scalars[i] = HarfBuzz.OT.Var.ItemVariationStore.EvaluateRegion(T, regions, (int)VarStoreReader.RegionIndex(T, vd, i), coords);
        return scalars;
    }

    /// <summary>The axis count of the region list.</summary>
    public int AxisCount => Ivs == 0 ? 0 : VarStoreReader.RegionAxisCount(T, VarStoreReader.Regions(T, Ivs));

    private bool Init(Face face)
    {
        ReadOnlySpan<byte> t = T;
        if (t.Length < 5 || t[0] != 2) return false;
        int topDict = t[2];
        int topDictSize = R.U16(t, 3);
        if (topDict + (long)topDictSize > t.Length) return false;
        if (!ParseTopDict(topDict, topDictSize)) return false;

        GlobalSubrs = CffIndex.Read(t, topDict + topDictSize, 4);
        if (VStoreOffset != 0 && !SanitizeVarStore(VStoreOffset)) VarStore = 0;
        else VarStore = VStoreOffset;
        CharStrings = CffIndex.Read(t, CharStringsOffset, 4);
        FdArray = CffIndex.Read(t, FdArrayOffset, 4);
        if (CharStrings.IsNull || GlobalSubrs.IsNull || FdArray.IsNull) return false;

        NumGlyphs = CharStrings.Count;
        uint faceGlyphs = (uint)face.GlyphCount;
        if (NumGlyphs != faceGlyphs)
        {
            // VARC can define glyphs beyond the CFF2 CharStrings INDEX.
            if (!(NumGlyphs < faceGlyphs && face.Table(OtTags.T("VARC")).Length != 0)) return false;
        }

        if (FdSelectOffset != 0)
        {
            FdSelect = FdSelect.Read(t, FdSelectOffset, FdArray.Count, NumGlyphs);
            if (FdSelect.IsNull) return false;
        }

        FdCount = FdArray.Count;
        PrivateDicts = new Cff2PrivateDict[FdCount];
        ulong numPrivOps = 0;
        for (uint i = 0; i < FdCount; i++)
        {
            (int fs, int fl) = FdArray[t, i];
            Cff2FontDict font = new();
            if (!ParseFontDict(fs, fl, font)) return false;
            FontDicts.Add(font);
            Cff2PrivateDict? priv = ParsePrivate(font.PrivateOffset, font.PrivateSize);
            if (priv is null) return false;
            PrivateDicts[i] = priv;
            // Font DICTs can share a Private DICT, so the size of the table does not bound the operators.
            numPrivOps += (ulong)priv.Dict.Values.Count;
            if (numPrivOps > (ulong)Math.Max(T.Length, MaxPrivateDictOpsMin)) return false;
        }
        return true;
    }

    private bool SanitizeVarStore(int offset)
    {
        ReadOnlySpan<byte> t = T;
        if (offset + 2L > t.Length) return false;
        int size = R.U16(t, offset);
        if (offset + 2L + size > t.Length) return false;
        Sanitizer sc = new(t);
        return OT.Layout.LayoutSanitize.ItemVariationStore(ref sc, offset + 2);
    }

    private bool ParseTopDict(int start, int length)
    {
        DictEnv env = new(T, start, length);
        while (env.Avail())
        {
            uint op = env.FetchOp();
            if (op == CffOp.FontMatrix)
            {
                TopDict.AddOp(op, env.Start, env.Offset);
                env.ClearArgs();
            }
            else if (op == CffOp.VStore)
            {
                VStoreOffset = env.PopInt();
                env.ClearArgs();
            }
            else if (op == CffOp.FdSelect)
            {
                FdSelectOffset = env.PopInt();
                env.ClearArgs();
            }
            else if (op == CffOp.CharStrings)
            {
                CharStringsOffset = env.PopInt();
                env.ClearArgs();
            }
            else if (op == CffOp.FdArray)
            {
                FdArrayOffset = env.PopInt();
                env.ClearArgs();
            }
            else
            {
                env.ProcessDictNumber(op);
                if (env.ArgCount != 0)
                {
                    if (env.InError) return false;
                    continue;
                }
            }
            if (env.InError) return false;
            TopDict.AddOp(op, env.Start, env.Offset);
        }
        return true;
    }

    private bool ParseFontDict(int start, int length, Cff2FontDict font)
    {
        DictEnv env = new(T, start, length);
        while (env.Avail())
        {
            uint op = env.FetchOp();
            if (op == CffOp.Private)
            {
                font.PrivateOffset = env.PopUInt();
                font.PrivateSize = env.PopUInt();
                env.ClearArgs();
            }
            else
            {
                env.ProcessDictNumber(op);
                if (env.ArgCount != 0)
                {
                    if (env.InError) return false;
                    continue;
                }
            }
            if (env.InError) return false;
            font.Dict.AddOp(op, env.Start, env.Offset);
        }
        return true;
    }

    private Cff2PrivateDict? ParsePrivate(uint offset, uint size)
    {
        bool nullStr = offset == 0 || offset + (long)size > T.Length;
        if (size != 0 && nullStr) return null;
        int start = nullStr ? 0 : (int)offset;
        int length = nullStr ? 0 : (int)size;
        Cff2PrivateDict priv = new();
        DictEnv env = new(T, start, length);
        bool seenVsindex = false;
        while (env.Avail())
        {
            uint op = env.FetchOp();
            if (CffOp.IsHintOp(op) && op != CffOp.ForceBold)
            {
                env.ClearArgs();
            }
            else if (op == CffOp.BlendDict)
            {
                // Not recorded: its operands and operator stay in the next operator's string.
                env.ClearArgs();
                if (env.InError) return null;
                continue;
            }
            else if (op == CffOp.Subrs)
            {
                priv.SubrsOffset = env.PopInt();
                env.ClearArgs();
            }
            else if (op == CffOp.VsIndexDict)
            {
                // cff2_priv_dict_interp_env_t::process_vsindex
                if (!seenVsindex) priv.Ivs = env.PopUInt();
                seenVsindex = true;
                env.ClearArgs();
            }
            else
            {
                env.ProcessDictNumber(op);
                if (env.ArgCount != 0)
                {
                    if (env.InError) return null;
                    continue;
                }
            }
            if (env.InError) return null;
            priv.Dict.AddOp(op, env.Start, env.Offset);
        }
        if (priv.SubrsOffset != 0 && !nullStr)
            priv.LocalSubrs = CffIndex.Read(T, (long)start + priv.SubrsOffset, 4);
        return priv;
    }

    public uint GetFd(uint glyph) => FdSelect.IsNull ? 0 : FdSelect.GetFd(T, glyph);
}

/// <summary>The CFF2 parts of <c>cff2_cs_interp_env_t</c>.</summary>
internal sealed class Cff2CsEnv : CsEnv
{
    private readonly Cff2Accelerator _acc;
    public uint Ivs, OrigIvs, RegionCount;
    public bool SeenVsindex, SeenBlend;

    /// <summary>Instancing coordinates; blends then resolve to numbers.</summary>
    public int[] Coords = [];

    /// <summary><c>round_blends</c>: round resolved blends (else keep them exact for absolute rounding).</summary>
    public bool RoundBlends = true;

    /// <summary><c>preserve_blends</c> of the environment.</summary>
    public bool PreserveBlends = true;

    private float[] _scalars = [];

    public bool HaveCoords => Coords.Length != 0;

    private bool DoBlend => Coords.Length != 0 && _acc.VarStore != 0 && R.U16(_acc.T, _acc.VarStore) != 0;

    /// <summary><c>blend_deltas</c>.</summary>
    public double BlendDeltas(double[] args, int start, int k)
    {
        double v = 0;
        if (DoBlend && _scalars.Length == k)
            for (int i = 0; i < k; i++) v += (double)_scalars[i] * args[start + i];
        return v;
    }

    public Cff2CsEnv(Cff2Accelerator acc, int start, int length, uint fd)
        : base(acc.T, start, length, acc.GlobalSubrs, acc.PrivateDicts[fd].LocalSubrs)
    {
        _acc = acc;
        IsCff2 = true;
        Blends = new BlendArg?[Args.Length];
        OrigIvs = Ivs = acc.PrivateDicts[fd].Ivs;
    }

    /// <summary><c>process_blend</c>: the region count of the current VarData, looked up once.</summary>
    public void ProcessBlend()
    {
        if (SeenBlend) return;
        RegionCount = _acc.RegionIndexCount(Ivs);
        if (DoBlend)
        {
            if (!SpendBudget(RegionCount, Math.Max(1, _acc.AxisCount))) SetError();
            else _scalars = _acc.RegionScalars(Ivs, Coords);
        }
        SeenBlend = true;
    }

    /// <summary><c>process_vsindex</c>.</summary>
    public void ProcessVsindex()
    {
        int index = PopInt();
        if (index < 0) ArgError = true;
        if (SeenVsindex || SeenBlend) SetError();
        else Ivs = (uint)Math.Max(0, index);
        SeenVsindex = true;
    }
}

/// <summary><c>cff2_cs_opset_t</c> (no coordinates: blends keep their deltas).</summary>
internal abstract class Cff2CsOpset(Cff2CsEnv env) : Cff1CsOpset(env)
{
    protected new Cff2CsEnv Env => (Cff2CsEnv)base.Env;

    /// <summary><c>preserve_blends</c>: whether a delta carrying its own blend is an error.</summary>
    protected virtual bool PreserveBlends => false;

    public override void ProcessOp(uint op)
    {
        switch (op)
        {
            case CffOp.BlendCs:
                ProcessBlend();
                return;
            case CffOp.VsIndexCs:
                Env.ProcessVsindex();
                Env.ClearArgs();
                return;
            case CffOp.EndChar:
                // cs_opset_t::process_op
                Env.EndChar = true;
                FlushArgsAndOp(op);
                return;
        }
        CsProcessOp(op);
    }

    protected override void CheckWidth(uint op)
    {
    }

    /// <summary><c>cff2_cs_opset_t::process_blend</c>.</summary>
    private void ProcessBlend()
    {
        Cff2CsEnv env = Env;
        env.ProcessBlend();
        uint k = env.RegionCount;
        int n0 = env.PopInt();
        if (n0 < 0)
        {
            env.SetError();
            return;
        }
        uint n = (uint)n0;
        int count = env.ArgCount;
        ulong total = (k + 1UL) * n;
        if (total > (ulong)count)
        {
            env.SetError();
            return;
        }
        if (!env.SpendBudget(1, (long)total))
        {
            env.SetError();
            return;
        }
        int start = count - (int)total;
        BlendArg?[] blends = env.Blends!;
        if (env.HaveCoords)
        {
            for (int i = 0; i < n; i++)
            {
                int b = start + (int)n + (i * (int)k);
                double v = env.Args[start + i] + env.BlendDeltas(env.Args, b, (int)k);
                env.Args[start + i] = env.RoundBlends ? Math.Round(v, MidpointRounding.AwayFromZero) : v;
                blends[start + i] = null;
            }
            env.PopN((int)(k * n));
            return;
        }
        for (int i = 0; i < n; i++)
        {
            int b = start + (int)n + (i * (int)k);
            if (PreserveBlends && env.PreserveBlends)
            {
                for (int j = 0; j < k; j++)
                {
                    if (blends[b + j] is not null)
                    {
                        env.SetError();
                        return;
                    }
                }
            }
            double[] deltas = new double[k];
            Array.Copy(env.Args, b, deltas, 0, (int)k);
            BlendArg? inner = blends[start + i];
            if (inner is not null)
            {
                // A blend result used as an operand of a later blend: accumulate the deltas.
                if (inner.Deltas.Length == deltas.Length)
                {
                    for (int j = 0; j < deltas.Length; j++) deltas[j] += inner.Deltas[j];
                }
                else
                {
                    env.SetError();
                }
            }
            blends[start + i] = new BlendArg((int)n, i, deltas);
        }
        env.PopN((int)(k * n));
    }
}

/// <summary><c>cff2_cs_opset_flatten_t</c> without instancing or rounding.</summary>
internal sealed class Cff2FlattenOpset(Cff2CsEnv env, StrBuff flat, bool dropHints) : Cff2CsOpset(env)
{
    private bool _emittedBlend;

    /// <summary><c>flatten_param_t::rounding</c>: rounds absolute coordinates of a fully instanced glyph.</summary>
    public Cff2CsRounding? Rounding;

    protected override bool PreserveBlends => true;

    public void DropGlyphOutline() => flat.Clear();

    protected override void FlushArgsAndOp(uint op)
    {
        bool skip = op == CffOp.Return || op == CffOp.EndChar ||
                    (dropHints && (op == CffOp.Hstem || op == CffOp.Hstemhm || op == CffOp.Vstem || op == CffOp.Vstemhm ||
                                   op == CffOp.Hintmask || op == CffOp.Cntrmask));
        if (!skip && Rounding is not null && !Rounding.Round(op, Env.Args.AsSpan(0, Env.ArgCount)))
        {
            Env.SetError();
            return;
        }
        if (op == CffOp.Return || op == CffOp.EndChar)
        {
            // Dummy operators in CFF2.
            if (op == CffOp.EndChar) EmitVsindexPrefix();
            return;
        }
        if (dropHints && (op == CffOp.Hstem || op == CffOp.Hstemhm || op == CffOp.Vstem || op == CffOp.Vstemhm ||
                          op == CffOp.Hintmask || op == CffOp.Cntrmask))
        {
            Env.ClearArgs();
            return;
        }
        base.FlushArgsAndOp(op);
    }

    protected override void FlushArgs()
    {
        Cff2CsEnv env = Env;
        BlendArg?[] blends = env.Blends!;
        for (int i = 0; i < env.ArgCount;)
        {
            BlendArg? arg = blends[i];
            if (arg is not null)
            {
                if (!(arg.NumValues > 0 && env.ArgCount >= arg.NumValues))
                {
                    env.SetError();
                    return;
                }
                FlattenBlends(arg, i);
                i += arg.NumValues;
            }
            else
            {
                flat.EncodeNumCs(env.Args[i]);
                i++;
            }
        }
        base.FlushArgs();
    }

    private void FlattenBlends(BlendArg arg, int i)
    {
        Cff2CsEnv env = Env;
        BlendArg?[] blends = env.Blends!;
        for (int j = 0; j < arg.NumValues; j++)
        {
            BlendArg? arg1 = i + j < env.ArgCount ? blends[i + j] : null;
            if (arg1 is null || arg.NumValues != arg1.NumValues || arg1.ValueIndex != j || arg1.Deltas.Length != env.RegionCount)
            {
                env.SetError();
                return;
            }
            flat.EncodeNumCs(env.Args[i + j]);
        }
        for (int j = 0; j < arg.NumValues; j++)
            foreach (double d in blends[i + j]!.Deltas) flat.EncodeNumCs(d);
        flat.EncodeInt(arg.NumValues);
        flat.EncodeOp(CffOp.BlendCs);
        _emittedBlend = true;
    }

    /// <summary>A retained blend uses the glyph's region list, which can differ from the Private DICT default.</summary>
    private void EmitVsindexPrefix()
    {
        if (!_emittedBlend) return;
        uint newIvs = Env.Ivs, fdIvs = Env.OrigIvs;
        if (newIvs == fdIvs) return;
        StrBuff prefix = new();
        prefix.EncodeInt((int)newIvs);
        prefix.EncodeOp(CffOp.VsIndexCs);
        byte[] rest = flat.ToArray();
        flat.Reset();
        flat.CopyStr(prefix.Span);
        flat.CopyStr(rest);
    }

    protected override void FlushOp(uint op)
    {
        if (op == CffOp.Return || op == CffOp.EndChar) return;
        flat.EncodeOp(op);
    }

    protected override void FlushHintmask(uint op)
    {
        base.FlushHintmask(op);
        if (!dropHints)
            for (int i = 0; i < Env.HintmaskSize; i++) flat.EncodeByte(Env[i]);
    }
}

/// <summary><c>cff2_cs_opset_usage_t</c>: which glyphs blend (and use flex1), for absolute rounding.</summary>
internal sealed class Cff2UsageOpset(Cff2CsEnv env, bool dropHints) : Cff2CsOpset(env)
{
    public bool HasBlend, HasFlex1;

    protected override bool PreserveBlends => true;

    protected override void FlushArgsAndOp(uint op)
    {
        HasFlex1 |= op == CffOp.Flex1;
        bool counts = !(op == CffOp.Return || op == CffOp.EndChar ||
                        (dropHints && (op == CffOp.Hstem || op == CffOp.Hstemhm || op == CffOp.Vstem || op == CffOp.Vstemhm ||
                                       op == CffOp.Hintmask || op == CffOp.Cntrmask)));
        if (counts)
        {
            BlendArg?[] blends = Env.Blends!;
            for (int i = 0; i < Env.ArgCount; i++)
            {
                if (blends[i] is not null)
                {
                    HasBlend = true;
                    break;
                }
            }
        }
        Env.ClearArgs();
    }
}

/// <summary><c>cff2_cs_rounding_t</c> (fully instanced: no deltas): rounds absolute positions, not offsets.</summary>
internal sealed class Cff2CsRounding
{
    private readonly double[] _point = new double[2];

    private static bool RoundCoord(ref double value, ref double arg)
    {
        double previous = value;
        value += arg;
        // OpenType rounding, including negative half-integers.
        arg = Math.Floor(value + .5) - Math.Floor(previous + .5);
        return true;
    }

    private bool Point(int axis, ref double arg) => RoundCoord(ref _point[axis], ref arg);

    private bool Alternating(Span<double> args, int axis = 0)
    {
        for (int i = 0; i < args.Length; i++)
        {
            Point(axis, ref args[i]);
            axis ^= 1;
        }
        return true;
    }

    public bool Round(uint op, Span<double> args)
    {
        int n = args.Length;
        switch (op)
        {
            case CffOp.Rmoveto: return n == 2 && Alternating(args);
            case CffOp.Hmoveto:
            case CffOp.Vmoveto: return n == 1 && Point(op == CffOp.Vmoveto ? 1 : 0, ref args[0]);
            case CffOp.Rlineto: return n != 0 && n % 2 == 0 && Alternating(args);
            case CffOp.Rrcurveto: return n != 0 && n % 6 == 0 && Alternating(args);
            case CffOp.Rcurveline: return n >= 8 && (n - 2) % 6 == 0 && Alternating(args);
            case CffOp.Rlinecurve: return n >= 8 && n % 2 == 0 && Alternating(args);
            case CffOp.Hlineto:
            case CffOp.Vlineto: return n != 0 && Alternating(args, op == CffOp.Vlineto ? 1 : 0);
            case CffOp.Hhcurveto:
            case CffOp.Vvcurveto:
            {
                if (n < 4 || n % 4 > 1) return false;
                int axis = op == CffOp.Vvcurveto ? 1 : 0;
                int i = 0;
                if ((n & 1) != 0) Point(axis ^ 1, ref args[i++]);
                for (; i < n; i += 4)
                {
                    Point(axis, ref args[i]);
                    Point(0, ref args[i + 1]);
                    Point(1, ref args[i + 2]);
                    Point(axis, ref args[i + 3]);
                }
                return true;
            }
            case CffOp.Hvcurveto:
            case CffOp.Vhcurveto:
            {
                if (n < 4 || n % 4 > 1) return false;
                int axis = op == CffOp.Vhcurveto ? 1 : 0;
                for (int i = 0; i + 4 <= n; i += 4, axis ^= 1)
                {
                    Point(axis, ref args[i]);
                    Point(0, ref args[i + 1]);
                    Point(1, ref args[i + 2]);
                    Point(axis ^ 1, ref args[i + 3]);
                    if (i + 5 == n) return Point(axis, ref args[i + 4]);
                }
                return true;
            }
            case CffOp.Hstem:
            case CffOp.Hstemhm:
            case CffOp.Vstem:
            case CffOp.Vstemhm:
            case CffOp.Hintmask:
            case CffOp.Cntrmask:
            {
                // Stem operands are successive edges, relative to zero per operator.
                if (n % 2 != 0) return false;
                double stem = 0;
                for (int i = 0; i < n; i++) RoundCoord(ref stem, ref args[i]);
                return true;
            }
        }
        if (op == CffOp.Flex)
        {
            if (n != 13 || !Alternating(args[..12])) return false;
            double c = 0;
            return RoundCoord(ref c, ref args[12]);
        }
        if (op == CffOp.Hflex || op == CffOp.Hflex1)
        {
            if (n != (op == CffOp.Hflex ? 7 : 9)) return false;
            // These operators implicitly return to the initial y coordinate.
            double y = _point[1];
            for (int i = 0; i < n; i++)
            {
                int axis = op == CffOp.Hflex ? (i == 2 ? 1 : 0) : (i == 1 || i == 3 || i == 7 ? 1 : 0);
                Point(axis, ref args[i]);
            }
            _point[1] = y;
            return true;
        }
        return false;
    }
}

/// <summary><c>cff2_cs_opset_subr_subset_t</c>.</summary>
internal sealed class Cff2SubrSubsetOpset(Cff2CsEnv env, SubrSubsetParam param) : Cff2CsOpset(env)
{
    public override void ProcessOp(uint op)
    {
        switch (op)
        {
            case CffOp.Return:
                param.Current.Parsed = true;
                Env.ReturnFromSubr();
                param.SetCurrentStr(Env, false);
                return;
            case CffOp.EndChar:
                param.Current.Parsed = true;
                base.ProcessOp(op);
                return;
            case CffOp.CallSubr:
                ProcessCallSubr(op, CsType.LocalSubr, Env.LocalSubrs, param.LocalClosure);
                return;
            case CffOp.CallGsubr:
                ProcessCallSubr(op, CsType.GlobalSubr, Env.GlobalSubrs, param.GlobalClosure);
                return;
            default:
                base.ProcessOp(op);
                param.Current.AddOp(op, Env);
                return;
        }
    }

    private void ProcessCallSubr(uint op, CsType type, BiasedSubrs subrs, Set closure)
    {
        if (!param.Current.HasImmediateSubrNumber())
        {
            Env.SetError();
            return;
        }
        int start = Env.Start, length = Env.Length, offset = Env.Offset;
        Env.CallSubr(subrs, type);
        param.Current.AddCallOp(op, start, length, offset, Env.Context.SubrNum);
        closure.Add(Env.Context.SubrNum);
        param.SetCurrentStr(Env, true);
    }

    /// <summary><c>cff2_subr_subsetter_t::complete_parsed_str</c>: a vsindex goes in front as needed.</summary>
    public void CompleteParsedStr(ParsedCsStr cs)
    {
        if (Env.SeenVsindex) cs.SetPrefix(Env.Ivs, CffOp.VsIndexCs);
    }
}

/// <summary><c>cff2_subset_plan</c> and <c>accelerator_subset_t::serialize</c> (no instancing).</summary>
internal sealed class Cff2Subset
{
    private readonly Cff2Accelerator _acc;
    private readonly SubsetPlan _plan;
    private readonly byte[] _t;

    private uint _numGlyphs, _origFdCount, _subsetFdCount = 1, _subsetFdSelectSize, _subsetFdSelectFormat;
    private readonly List<(uint Code, uint Glyph)> _subsetFdSelectRanges = [];
    private readonly IncBimap _fdmap = new();
    private List<byte[]> _subsetCharstrings = [];
    private List<byte[]> _subsetGlobalSubrs = [];
    private List<byte[]>[] _subsetLocalSubrs = [];
    private bool _dropHints, _desubroutinize, _pinned;
    private int _minCharstringsOffSize;

    // cff2_sub_table_info_t
    private int _charStringsLink, _fdArrayLink, _fdSelectLink, _varStoreLink;

    private Cff2Subset(Cff2Accelerator acc, SubsetPlan plan)
    {
        _acc = acc;
        _plan = plan;
        _t = acc.T;
    }

    public static bool Subset(SubsetContext c)
    {
        Cff2Accelerator acc = new(c.SourceArray, c.Plan.Source);
        if (!acc.IsValid) return false;
        // Partial instancing and the CFF1 downgrade are not ported yet.
        if (c.Plan.HasNormalizedCoords && (!c.Plan.AllAxesPinned || (c.Plan.Flags & SubsetFlags.DowngradeCff2) != 0))
        {
            c.Serializer.Err(SerializeError.Other);
            return false;
        }
        Cff2Subset s = new(acc, c.Plan);
        if (!s.Create())
        {
            // A planning failure is not an intentionally empty outline table.
            c.Serializer.Err(SerializeError.Other);
            return false;
        }
        return s.Serialize(c.Serializer);
    }

    private int FdOf(uint glyph) => (int)_acc.GetFd(glyph);

    private bool Create()
    {
        if (!_plan.OldGidForNewGid(0, out uint old0) || old0 != 0) return false;
        _numGlyphs = _plan.NumOutputGlyphs;
        _origFdCount = _acc.FdArray.Count;
        _dropHints = (_plan.Flags & SubsetFlags.NoHinting) != 0;
        bool instancingRequested = _plan.HasNormalizedCoords;
        _pinned = instancingRequested && _plan.AllAxesPinned;
        // For instancing we need the flattening path.
        _desubroutinize = (_plan.Flags & SubsetFlags.Desubroutinize) != 0 || instancingRequested;
        _minCharstringsOffSize = (_plan.Flags & SubsetFlags.IftbRequirements) != 0 ? 4 : 0;

        if (_desubroutinize)
        {
            if (!Flatten()) return false;
        }
        else if (!SubsetSubrs())
        {
            return false;
        }

        if (!_acc.FdSelect.IsNull)
        {
            if (!CffFdSelectSubset.Plan(_plan, _origFdCount, _t, _acc.FdSelect, _acc.NumGlyphs, out _subsetFdCount,
                    out _subsetFdSelectSize, out _subsetFdSelectFormat, _subsetFdSelectRanges, _fdmap))
                return false;
        }
        else
        {
            _fdmap.Clear();
            _fdmap.Add(0);
        }
        return true;
    }

    /// <summary><c>subr_flattener_t::flatten</c> for CFF2 (no endchar for missing glyphs).</summary>
    private bool Flatten()
    {
        uint count = _plan.NumOutputGlyphs;
        byte[][] flat = new byte[count][];
        ref long budget = ref _plan.CffBudget(Cff1CsOpset.GetSubsetBudget(_t.Length));
        StrBuff buff = new();
        bool[] roundCharstrings = new bool[count];
        if (_plan.HasNormalizedCoords)
        {
            // Identify charstrings that can round absolute coordinates. Conservatively keep relative rounding for
            // flex1, whose implicit direction can vary.
            for (uint i = 0; i < count; i++)
            {
                if (!_plan.OldGidForNewGid(i, out uint glyph)) continue;
                (int s, int l) = _acc.CharStrings[_t, glyph];
                uint fd = _acc.GetFd(glyph);
                if (fd >= _acc.FdCount) return false;
                Cff2CsEnv env = new(_acc, s, l, fd) { PreserveBlends = false };
                Cff2UsageOpset op = new(env, _dropHints);
                if (!op.Interpret(ref budget)) return false;
                roundCharstrings[i] = op.HasBlend && !op.HasFlex1;
            }
        }
        for (uint i = 0; i < count; i++)
        {
            if (!_plan.OldGidForNewGid(i, out uint glyph))
            {
                flat[i] = [];
                continue;
            }
            (int s, int l) = _acc.CharStrings[_t, glyph];
            uint fd = _acc.GetFd(glyph);
            if (fd >= _acc.FdCount) return false;
            Cff2CsEnv env = new(_acc, s, l, fd);
            if (_pinned)
            {
                env.Coords = _plan.NormalizedCoords;
                env.RoundBlends = !roundCharstrings[i];
            }
            buff.Reset();
            Cff2FlattenOpset op = new(env, buff, _dropHints);
            if (roundCharstrings[i]) op.Rounding = new Cff2CsRounding();
            if (!op.Interpret(ref budget)) return false;
            if (i == 0 && (_plan.Flags & SubsetFlags.NotdefOutline) == 0) op.DropGlyphOutline();
            flat[i] = buff.ToArray();
        }
        _subsetCharstrings = [.. flat];
        _subsetGlobalSubrs = [];
        _subsetLocalSubrs = new List<byte[]>[_origFdCount];
        for (int fd = 0; fd < _origFdCount; fd++) _subsetLocalSubrs[fd] = [];
        return true;
    }

    private static ParsedCsStr[] NewParsed(CffIndex index)
    {
        uint n = index.IsNull ? 0 : index.Count;
        ParsedCsStr[] r = new ParsedCsStr[n];
        for (int i = 0; i < r.Length; i++) r[i] = new ParsedCsStr();
        return r;
    }

    /// <summary><c>subr_subsetter_t::subset</c> and the encoders.</summary>
    private bool SubsetSubrs()
    {
        List<(uint New, uint Old)> list = _plan.NewToOldGidList;
        ulong numSubrs = _acc.GlobalSubrs.IsNull ? 0u : (ulong)_acc.GlobalSubrs.Count;
        for (int i = 0; i < _acc.FdCount; i++)
            numSubrs += _acc.PrivateDicts[i].LocalSubrs.IsNull ? 0u : (ulong)_acc.PrivateDicts[i].LocalSubrs.Count;
        if (numSubrs * 40 > (ulong)_t.Length * 256) return false;

        SubrSubsetter ss = new(_plan, _t, (int)_acc.FdCount);
        ss.ParsedCharstrings = new ParsedCsStr[list.Count];
        ss.ParsedGlobalSubrs = NewParsed(_acc.GlobalSubrs);
        ss.ParsedLocalSubrs = new ParsedCsStr[_acc.FdCount][];
        for (int i = 0; i < _acc.FdCount; i++) ss.ParsedLocalSubrs[i] = NewParsed(_acc.PrivateDicts[i].LocalSubrs);

        bool noHinting = _dropHints;
        List<(int, ParsedCsOp)> pendingVsindex = [];
        ref long budget = ref _plan.CffBudget(Cff1CsOpset.GetSubsetBudget(_t.Length));
        for (int i = 0; i < list.Count; i++)
        {
            uint oldGlyph = list[i].Old;
            (int s, int l) = _acc.CharStrings[_t, oldGlyph];
            uint fd = _acc.GetFd(oldGlyph);
            if (fd >= _acc.FdCount) return false;
            Cff2CsEnv env = new(_acc, s, l, fd);
            ParsedCsStr cs = ss.ParsedCharstrings[i] = new ParsedCsStr();
            SubrSubsetParam param = new(cs, ss.ParsedGlobalSubrs, ss.ParsedLocalSubrs[fd], ss.GlobalClosure, ss.LocalClosures[fd], noHinting);
            Cff2SubrSubsetOpset op = new(env, param);
            if (!op.Interpret(ref budget)) return false;
            op.CompleteParsedStr(cs);
            if (noHinting) ss.DropHintsForGlyph(cs, param, pendingVsindex, i);
        }
        foreach ((int g, ParsedCsOp o) in pendingVsindex)
            if (o.Hinting) ss.ParsedCharstrings[g].PrefixDropped = true;

        if (noHinting) ss.ClosureSubroutines(FdOf);
        ss.CreateRemaps();

        // encode_charstrings (no endchar op in CFF2)
        byte[][] buff = new byte[_numGlyphs][];
        StrBuff b = new();
        for (int i = 0; i < list.Count; i++)
        {
            (uint gid, uint oldGlyph) = list[i];
            if (gid == 0 && (_plan.Flags & SubsetFlags.NotdefOutline) == 0)
            {
                buff[gid] = [];
                continue;
            }
            int fd = FdOf(oldGlyph);
            if (fd >= _acc.FdCount) return false;
            if (!ss.EncodeStr(ss.ParsedCharstrings[i], fd, b)) return false;
            buff[gid] = b.ToArray();
        }
        for (int i = 0; i < buff.Length; i++) buff[i] ??= [];
        _subsetCharstrings = [.. buff];

        _subsetGlobalSubrs = [];
        if (!ss.EncodeSubrs(ss.ParsedGlobalSubrs, ss.GlobalRemap, 0, _subsetGlobalSubrs)) return false;
        _subsetLocalSubrs = new List<byte[]>[_origFdCount];
        for (int fd = 0; fd < _origFdCount; fd++)
        {
            _subsetLocalSubrs[fd] = [];
            if (fd < ss.ParsedLocalSubrs.Length &&
                !ss.EncodeSubrs(ss.ParsedLocalSubrs[fd], ss.LocalRemaps[fd], fd, _subsetLocalSubrs[fd]))
                return false;
        }
        return true;
    }

    // ---- serialization ----

    private bool Serialize(Serializer c)
    {
        // CharStrings first, so that they pack last (IFTB patching needs them at the end).
        c.Push();
        long total = CffDict.IndexTotalSize(_subsetCharstrings, 4, _minCharstringsOffSize);
        if (!c.StartZerocopy((int)Math.Min(total, int.MaxValue))) return false;
        if (!CffDict.SerializeIndex(c, _subsetCharstrings, 4, _minCharstringsOffSize))
        {
            c.PopDiscard();
            return false;
        }
        _charStringsLink = c.PopPack(false);

        (uint Size, int Link)[] privateInfos = new (uint, int)[_subsetFdCount];
        for (int i = _acc.PrivateDicts.Length - 1; i >= 0; i--)
        {
            if (!_fdmap.Has((uint)i)) continue;
            int subrsLink = 0;
            if (_subsetLocalSubrs[i].Count > 0)
            {
                c.Push();
                if (CffDict.SerializeIndex(c, _subsetLocalSubrs[i], 4)) subrsLink = c.PopPack(false);
                else
                {
                    c.PopDiscard();
                    return false;
                }
            }
            c.Push();
            int start = c.Head;
            if (SerializePrivate(c, _acc.PrivateDicts[i], subrsLink))
            {
                uint fd = _fdmap[(uint)i];
                privateInfos[fd] = ((uint)(c.Head - start), c.PopPack());
            }
            else
            {
                c.PopDiscard();
                return false;
            }
        }

        if (!_acc.FdSelect.IsNull)
        {
            c.Push();
            if (CffFdSelectSubset.Serialize(c, _numGlyphs, _subsetFdSelectFormat, _subsetFdSelectSize, _subsetFdSelectRanges))
                _fdSelectLink = c.PopPack();
            else
            {
                c.PopDiscard();
                return false;
            }
        }

        c.Push();
        if (SerializeFdArray(c, privateInfos)) _fdArrayLink = c.PopPack(false);
        else
        {
            c.PopDiscard();
            return false;
        }

        if (_acc.VarStore != 0 && !_pinned)
        {
            c.Push();
            int size = 2 + R.U16(_t, _acc.VarStore);
            if (c.Embed(_t.AsSpan(_acc.VarStore, size)) < 0)
            {
                c.PopDiscard();
                return false;
            }
            _varStoreLink = c.PopPack(false);
        }

        int hdr = c.AllocateSize(5);
        if (hdr < 0) return false;
        c.PutU8(hdr, 2);
        c.PutU8(hdr + 1, 0);
        c.PutU8(hdr + 2, 5);
        int topStart = c.Head;
        foreach (OpStr op in _acc.TopDict.Values)
            if (!SerializeTopDictOp(c, op)) return false;
        int topSize = c.Head - topStart;
        if (topSize > 0xFFFF)
        {
            c.CheckSuccess(false, SerializeError.IntOverflow);
            return false;
        }
        c.PutU16(hdr + 3, (uint)topSize);

        return CffDict.SerializeIndex(c, _subsetGlobalSubrs, 4);
    }

    private bool SerializeTopDictOp(Serializer c, OpStr op)
    {
        uint o = op.Op;
        if (o == CffOp.VStore) return _varStoreLink == 0 || CffDict.SerializeLink4Op(c, o, _varStoreLink);
        if (o == CffOp.CharStrings) return CffDict.SerializeLink4Op(c, o, _charStringsLink, Whence.Absolute);
        if (o == CffOp.FdArray) return CffDict.SerializeLink4Op(c, o, _fdArrayLink, Whence.Absolute);
        if (o == CffOp.FdSelect) return CffDict.SerializeLink4Op(c, o, _fdSelectLink, Whence.Absolute);
        return CffDict.CopyOpStr(c, _t, op);
    }

    private bool SerializePrivate(Serializer c, Cff2PrivateDict priv, int subrsLink)
    {
        uint ivs = 0;
        float[]? scalars = null;
        foreach (OpStr op in priv.Dict.Values)
        {
            if (_dropHints && CffOp.IsHintOp(op.Op)) continue;
            if (op.Op == CffOp.Subrs)
            {
                if (_desubroutinize || subrsLink == 0) continue;
                if (!CffDict.SerializeLink2Op(c, op.Op, subrsLink)) return false;
                continue;
            }
            if (_pinned)
            {
                if (!SerializePinnedPrivateOp(c, op, ref ivs, ref scalars)) return false;
                continue;
            }
            if (!CffDict.CopyOpStr(c, _t, op)) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>cff2_private_dict_blend_opset_t</c> at a full instance: reinterprets an opstr, resolving its blends
    /// (the vsindex persists across the dict's opstrs, the scalars are taken once).
    /// </summary>
    private bool SerializePinnedPrivateOp(Serializer c, OpStr opstr, ref uint ivs, ref float[]? scalars)
    {
        DictEnv env = new(_t, opstr.Start, opstr.Length);
        StrBuff str = new();
        while (env.Avail())
        {
            uint op = env.FetchOp();
            if (op == CffOp.VsIndexDict)
            {
                ivs = env.PopUInt();
                env.ClearArgs();
            }
            else if (op == CffOp.BlendDict)
            {
                scalars ??= _acc.RegionScalars(ivs, _plan.NormalizedCoords);
                int k = scalars.Length;
                uint n = env.PopUInt();
                int count = env.ArgCount;
                ulong total = (ulong)(k + 1) * n;
                if (total > (ulong)count)
                {
                    env.SetError();
                    return false;
                }
                int start = count - (int)total;
                for (int i = 0; i < n; i++)
                {
                    int b = start + (int)n + (i * k);
                    double v = env.Args[start + i];
                    double d = 0;
                    for (int j = 0; j < k; j++) d += (double)scalars[j] * env.Args[b + j];
                    double r = Math.Round(v + d, MidpointRounding.AwayFromZero);
                    env.Args[start + i] = r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : (int)r;
                }
                env.PopN((int)(k * n));
            }
            else
            {
                bool write = op == CffOp.StdHW || op == CffOp.StdVW || op == CffOp.BlueScale || op == CffOp.BlueShift ||
                             op == CffOp.BlueFuzz || op == CffOp.ExpansionFactor || op == CffOp.LanguageGroup ||
                             op == CffOp.BlueValues || op == CffOp.OtherBlues || op == CffOp.FamilyBlues ||
                             op == CffOp.FamilyOtherBlues || op == CffOp.StemSnapH || op == CffOp.StemSnapV;
                if (!write)
                {
                    env.ProcessDictNumber(op);
                    if (env.ArgCount != 0)
                    {
                        if (env.InError) return false;
                        continue;
                    }
                }
                if (env.InError) return false;
                str.Reset();
                for (int i = 0; i < env.ArgCount; i++) str.EncodeNumTp(env.Args[i]);
                str.EncodeOp(op);
                if (c.Embed(str.Span) < 0) return false;
                env.ClearArgs();
            }
            if (env.InError) return false;
        }
        return true;
    }

    private bool SerializeFdArray(Serializer c, (uint Size, int Link)[] privateInfos)
    {
        List<int> sizes = [];
        c.Push();
        int dataBase = c.Head;
        int k = 0;
        for (int fd = 0; fd < _acc.FontDicts.Count; fd++)
        {
            if (!_fdmap.Has((uint)fd)) continue;
            if (k >= privateInfos.Length) break;
            (uint size, int link) = privateInfos[k++];
            int start = c.Head;
            foreach (OpStr op in _acc.FontDicts[fd].Dict.Values)
            {
                if (op.Op == CffOp.Private)
                {
                    if (!CffDict.SerializeInt2(c, size) || !CffDict.SerializeLink4Op(c, op.Op, link, Whence.Absolute)) return false;
                }
                else if (!CffDict.CopyOpStr(c, _t, op))
                {
                    return false;
                }
            }
            sizes.Add(c.Head - start);
        }
        int dataSize = c.Head - dataBase;
        c.PopPack(false);
        return CffDict.SerializeIndexHeader(c, sizes, dataSize, 4);
    }
}
