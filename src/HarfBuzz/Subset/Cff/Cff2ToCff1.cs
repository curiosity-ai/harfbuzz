// Port of the CFF2 → CFF1 downgrade: hb-subset-cff2-to-cff1.hh, serialize_cff2_to_cff1 and
// _serialize_cff1_charstrings / _serialize_cff1_charset of hb-subset-cff2.cc, hb-cff-specializer.hh
// (cs_command_t, generalize / specialize / encode) and hb-cff-width-optimizer.hh.
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Cff;

/// <summary><c>cs_command_t</c>: a charstring operator with its resolved operands.</summary>
internal sealed class CsCommand(uint op)
{
    public uint Op = op;
    public List<double> Args = [];

    /// <summary>The hintmask/cntrmask payload bytes.</summary>
    public byte[] MaskBytes = [];
}

/// <summary><c>hb-cff-specializer.hh</c> (after fontTools.cffLib.specializer).</summary>
internal static class CffSpecializer
{
    /// <summary><c>generalize_commands</c>: canonical single-segment rmoveto / rlineto / rrcurveto.</summary>
    private static void Generalize(List<CsCommand> commands)
    {
        List<CsCommand> result = new(commands.Count * 2);
        foreach (CsCommand cmd in commands)
        {
            switch (cmd.Op)
            {
                case CffOp.Hmoveto:
                case CffOp.Vmoveto:
                {
                    CsCommand gen = new(CffOp.Rmoveto);
                    if (cmd.Op == CffOp.Hmoveto && cmd.Args.Count >= 1)
                    {
                        gen.Args.Add(cmd.Args[0]);
                        gen.Args.Add(0);
                    }
                    else if (cmd.Op == CffOp.Vmoveto && cmd.Args.Count >= 1)
                    {
                        gen.Args.Add(0);
                        gen.Args.Add(cmd.Args[0]);
                    }
                    result.Add(gen);
                    break;
                }
                case CffOp.Hlineto:
                case CffOp.Vlineto:
                {
                    bool isH = cmd.Op == CffOp.Hlineto;
                    for (int j = 0; j < cmd.Args.Count; j++)
                    {
                        CsCommand seg = new(CffOp.Rlineto);
                        bool horizontal = isH ? j % 2 == 0 : j % 2 == 1;
                        if (horizontal)
                        {
                            seg.Args.Add(cmd.Args[j]);
                            seg.Args.Add(0);
                        }
                        else
                        {
                            seg.Args.Add(0);
                            seg.Args.Add(cmd.Args[j]);
                        }
                        result.Add(seg);
                    }
                    break;
                }
                case CffOp.Rlineto:
                    for (int j = 0; j + 1 < cmd.Args.Count; j += 2)
                    {
                        CsCommand seg = new(CffOp.Rlineto);
                        seg.Args.Add(cmd.Args[j]);
                        seg.Args.Add(cmd.Args[j + 1]);
                        result.Add(seg);
                    }
                    break;
                case CffOp.Rrcurveto:
                    for (int j = 0; j + 5 < cmd.Args.Count; j += 6)
                    {
                        CsCommand seg = new(CffOp.Rrcurveto);
                        for (int k = 0; k < 6; k++) seg.Args.Add(cmd.Args[j + k]);
                        result.Add(seg);
                    }
                    break;
                default:
                    result.Add(cmd);
                    break;
            }
        }
        commands.Clear();
        commands.AddRange(result);
    }

    /// <summary><c>combine_commands</c>: merges each command into the one before it, from last to first.</summary>
    private static void Combine(List<CsCommand> commands, Func<CsCommand, CsCommand, bool> canCombine)
    {
        int count = commands.Count;
        int done = count; // Finished commands are in [done, count).
        for (int i = count; i-- > 0;)
        {
            CsCommand prev = commands[i];
            while (done < count && canCombine(prev, commands[done]))
            {
                prev.Args.AddRange(commands[done].Args);
                done++;
            }
            done--;
            if (done != i) commands[done] = prev;
        }
        if (done == 0) return;
        commands.RemoveRange(0, done);
    }

    /// <summary><c>specialize_commands</c>.</summary>
    public static void Specialize(List<CsCommand> commands, int maxStack = 48)
    {
        if (commands.Count == 0) return;
        Generalize(commands);

        foreach (CsCommand cmd in commands)
        {
            if ((cmd.Op == CffOp.Rmoveto || cmd.Op == CffOp.Rlineto) && cmd.Args.Count == 2)
            {
                bool dxZero = cmd.Args[0] == 0.0;
                bool dyZero = cmd.Args[1] == 0.0;
                if (dxZero && !dyZero)
                {
                    cmd.Op = cmd.Op == CffOp.Rmoveto ? CffOp.Vmoveto : CffOp.Vlineto;
                    cmd.Args[0] = cmd.Args[1];
                    cmd.Args.RemoveAt(1);
                }
                else if (!dxZero && dyZero)
                {
                    cmd.Op = cmd.Op == CffOp.Rmoveto ? CffOp.Hmoveto : CffOp.Hlineto;
                    cmd.Args.RemoveAt(1);
                }
            }
        }

        // Different starting directions combine only after an odd number of alternating arguments.
        Combine(commands, (prev, cmd) =>
            ((prev.Op == CffOp.Hlineto && cmd.Op == CffOp.Vlineto) || (prev.Op == CffOp.Vlineto && cmd.Op == CffOp.Hlineto)) &&
            (prev.Args.Count & 1) != 0 &&
            prev.Args.Count + cmd.Args.Count < maxStack);

        // Same-direction h/v commands combine only after an even number of arguments; others concatenate.
        Combine(commands, (prev, cmd) =>
            prev.Op == cmd.Op &&
            (cmd.Op == CffOp.Rlineto || cmd.Op == CffOp.Rrcurveto ||
             ((cmd.Op == CffOp.Hlineto || cmd.Op == CffOp.Vlineto) && (prev.Args.Count & 1) == 0)) &&
            prev.Args.Count + cmd.Args.Count < maxStack);
    }

    /// <summary><c>encode_commands</c>.</summary>
    public static void Encode(List<CsCommand> commands, StrBuff output)
    {
        foreach (CsCommand cmd in commands)
        {
            foreach (double a in cmd.Args) output.EncodeNumCs(a);
            if (cmd.Op != CffOp.Invalid) output.EncodeOp(cmd.Op);
            if (cmd.Op == CffOp.Hintmask || cmd.Op == CffOp.Cntrmask)
                foreach (byte b in cmd.MaskBytes) output.EncodeByte(b);
        }
    }
}

/// <summary><c>hb-cff-width-optimizer.hh</c> (after fontTools.cffLib.width).</summary>
internal static class CffWidthOptimizer
{
    private static uint DeltaCost(int delta)
    {
        delta = Math.Abs(delta);
        if (delta <= 107) return 1;
        if (delta <= 1131) return 2;
        return 5;
    }

    /// <summary><c>optimize_widths</c>: the defaultWidthX and nominalWidthX that minimize the charstring bytes.</summary>
    public static void Optimize(IReadOnlyList<uint> widthList, out uint defaultWidth, out uint nominalWidth)
    {
        if (widthList.Count == 0)
        {
            defaultWidth = nominalWidth = 0;
            return;
        }
        Dictionary<uint, uint> widths = [];
        uint minW = widthList[0], maxW = widthList[0];
        foreach (uint w in widthList)
        {
            widths[w] = widths.GetValueOrDefault(w) + 1;
            minW = Math.Min(minW, w);
            maxW = Math.Max(maxW, w);
        }
        int n = (int)(maxW - minW + 1);
        uint[] cumFrqU = new uint[n], cumMaxU = new uint[n], cumFrqD = new uint[n], cumMaxD = new uint[n];
        uint v = 0, m = 0;
        for (uint x = minW; x <= maxW; x++)
        {
            uint f = widths.GetValueOrDefault(x);
            v += f;
            m = Math.Max(m, f);
            cumFrqU[x - minW] = v;
            cumMaxU[x - minW] = m;
        }
        v = m = 0;
        for (long x = maxW; x >= minW; x--)
        {
            uint f = widths.GetValueOrDefault((uint)x);
            v += f;
            m = Math.Max(m, f);
            cumFrqD[x - minW] = v;
            cumMaxD[x - minW] = m;
        }

        uint Get(uint[] vec, long x) => x < minW || x > maxW ? 0 : vec[x - minW];

        uint NomnCost(long x) => unchecked(Get(cumFrqU, x) + Get(cumFrqU, x - 108) + (Get(cumFrqU, x - 1132) * 3) +
                                           Get(cumFrqD, x) + Get(cumFrqD, x + 108) + (Get(cumFrqD, x + 1132) * 3) -
                                           widths.GetValueOrDefault((uint)x));

        uint DfltCost(long x)
        {
            uint u = Math.Max(Math.Max(Get(cumMaxU, x), Get(cumMaxU, x - 108) * 2), Get(cumMaxU, x - 1132) * 5);
            uint d = Math.Max(Math.Max(Get(cumMaxD, x), Get(cumMaxD, x + 108) * 2), Get(cumMaxD, x + 1132) * 5);
            return Math.Max(u, d);
        }

        uint bestNominal = minW;
        uint bestCost = unchecked(NomnCost(minW) - DfltCost(minW));
        for (uint x = minW + 1; x <= maxW; x++)
        {
            uint cost = unchecked(NomnCost(x) - DfltCost(x));
            if (cost < bestCost)
            {
                bestCost = cost;
                bestNominal = x;
            }
        }

        uint bestDefault = bestNominal;
        uint bestDefaultCost = uint.MaxValue;
        ReadOnlySpan<long> candidates = [bestNominal, bestNominal - 108L, bestNominal - 1132L, bestNominal + 108L, bestNominal + 1132L];
        foreach (long candidate in candidates)
        {
            if (candidate < minW || candidate > maxW) continue;
            uint cost = 0;
            foreach ((uint w, uint freq) in widths)
            {
                if (w == candidate) continue;
                cost = unchecked(cost + (freq * DeltaCost((int)w - (int)bestNominal)));
            }
            if (cost < bestDefaultCost)
            {
                bestDefaultCost = cost;
                bestDefault = (uint)candidate;
            }
        }
        defaultWidth = bestDefault;
        nominalWidth = bestNominal;
    }
}

/// <summary><c>serialize_cff2_to_cff1</c>: an instantiated (pinned) CFF2 font as a CID-keyed CFF1 table.</summary>
internal sealed partial class Cff2Subset
{
    /// <summary><c>CFF1_DEFAULT_FONT_NAME</c>.</summary>
    private static ReadOnlySpan<byte> Cff1DefaultFontName => "CFF1Font"u8;

    private uint _defaultWidth, _nominalWidth;

    private uint WidthOf(uint gid) => _plan.HmtxMap.TryGetValue(gid, out var m) ? m.Advance : 0;

    /// <summary>The downgrade path of <c>accelerator_subset_t::subset</c>: adds a 'CFF ' table, drops CFF2.</summary>
    private bool Downgrade(SubsetContext c)
    {
        Serializer s = c.Serializer;
        bool result = SerializeCff1(s);
        // Running out of room makes the subsetter retry with a larger buffer.
        if (s.RanOutOfRoom) return true;
        if (result && !s.InError)
        {
            s.EndSerialize();
            _plan.AddTable(OtTags.Cff, s.CopyBytes());
        }
        // The CFF2 table is not needed.
        return false;
    }

    private bool SerializeCff1(Serializer c)
    {
        // 0. Optimize the width encoding (for all FDs).
        uint[] widths = new uint[_numGlyphs];
        for (uint gid = 0; gid < _numGlyphs; gid++) widths[gid] = WidthOf(gid);
        CffWidthOptimizer.Optimize(widths, out _defaultWidth, out _nominalWidth);

        // 1. CharStrings (with widths prepended).
        if (!SerializeCff1Charstrings(c)) return false;

        // 2. Private DICTs (blends instantiated) with the width operators.
        (uint Size, int Link)[] privateInfos = new (uint, int)[_subsetFdCount];
        for (int i = _acc.PrivateDicts.Length - 1; i >= 0; i--)
        {
            if (!_fdmap.Has((uint)i)) continue;
            int subrsLink = 0;
            if (_subsetLocalSubrs[i].Count > 0)
            {
                c.Push();
                if (CffDict.SerializeIndex(c, _subsetLocalSubrs[i], 2)) subrsLink = c.PopPack(false);
                else
                {
                    c.PopDiscard();
                    return false;
                }
            }
            c.Push();
            int start = c.Head;
            if (!SerializePrivate(c, _acc.PrivateDicts[i], subrsLink))
            {
                c.PopDiscard();
                return false;
            }
            StrBuff widthOps = new();
            widthOps.EncodeInt((int)_defaultWidth);
            widthOps.EncodeOp(CffOp.DefaultWidthX);
            widthOps.EncodeInt((int)_nominalWidth);
            widthOps.EncodeOp(CffOp.NominalWidthX);
            if (c.Embed(widthOps.Span) < 0)
            {
                c.PopDiscard();
                return false;
            }
            uint fd = _fdmap[(uint)i];
            privateInfos[fd] = ((uint)(c.Head - start), c.PopPack());
        }

        // 3. FDArray: the CFF2 Font DICTs in a CFF1 INDEX.
        c.Push();
        if (SerializeFdArray(c, privateInfos, 2)) _fdArrayLink = c.PopPack(false);
        else
        {
            c.PopDiscard();
            return false;
        }

        // 4. FDSelect (required in CID-keyed CFF1 fonts, even with one FD).
        if (!_acc.FdSelect.IsNull)
        {
            // CFF1 has no FDSelect format 4; more than 256 FDs cannot be represented.
            if (_subsetFdSelectFormat == 4) return false;
            c.Push();
            if (CffFdSelectSubset.Serialize(c, _numGlyphs, _subsetFdSelectFormat, _subsetFdSelectSize, _subsetFdSelectRanges))
                _fdSelectLink = c.PopPack();
            else
            {
                c.PopDiscard();
                return false;
            }
        }
        else
        {
            // FDSelect3 mapping every glyph to FD 0.
            c.Push();
            int p = c.AllocateSize(8);
            if (p < 0)
            {
                c.PopDiscard();
                return false;
            }
            c.PutU8(p, 3);
            c.PutU16(p + 1, 1);
            c.PutU16(p + 3, 0);
            c.PutU8(p + 5, 0);
            c.PutU16(p + 6, _numGlyphs);
            _fdSelectLink = c.PopPack();
        }

        // 5. Charset: identity CID mapping (format 2, one range for glyphs 1..n-1).
        c.Push();
        int cs = c.AllocateSize(_numGlyphs > 1 ? 5 : 1);
        if (cs < 0)
        {
            c.PopDiscard();
            return false;
        }
        c.PutU8(cs, 2);
        if (_numGlyphs > 1)
        {
            c.PutU16(cs + 1, 1);
            c.PutU16(cs + 3, _numGlyphs - 2);
        }
        int charsetLink = c.PopPack();

        // 6. Global Subrs.
        c.Push();
        if (CffDict.SerializeIndex(c, _subsetGlobalSubrs, 2)) c.PopPack(false);
        else
        {
            c.PopDiscard();
            return false;
        }

        // 7. String INDEX: "Adobe" and "Identity" for the ROS operator.
        c.Push();
        if (CffDict.SerializeIndex(c, new byte[][] { [.. "Adobe"u8], [.. "Identity"u8] }, 2)) c.PopPack(false);
        else
        {
            c.PopDiscard();
            return false;
        }

        // 8. Header.
        int hdr = c.AllocateSize(4);
        if (hdr < 0) return false;
        c.PutU8(hdr, 1);
        c.PutU8(hdr + 1, 0);
        c.PutU8(hdr + 2, 4);
        c.PutU8(hdr + 3, 4);

        // 9. Name INDEX (one entry).
        ReadOnlySpan<byte> name = Cff1DefaultFontName;
        if (!CffDict.SerializeIndexHeader(c, [name.Length], name.Length, 2)) return false;
        if (c.Embed(name) < 0) return false;

        // 10. Top DICT INDEX.
        c.Push();
        int topStart = c.Head;
        StrBuff ros = new();
        ros.EncodeInt(391); // Registry: "Adobe" (first custom string)
        ros.EncodeInt(392); // Ordering: "Identity"
        ros.EncodeInt(0); // Supplement
        ros.EncodeOp(CffOp.Ros);
        HeadMaxpInfo hm = _plan.HeadMaxpInfo;
        ros.EncodeInt(hm.XMin);
        ros.EncodeInt(hm.YMin);
        ros.EncodeInt(hm.XMax);
        ros.EncodeInt(hm.YMax);
        ros.EncodeOp(CffOp.FontBBox);
        if (c.Embed(ros.Span) < 0 ||
            (charsetLink != 0 && !CffDict.SerializeLink4Op(c, CffOp.Charset, charsetLink, Whence.Absolute)) ||
            (_fdSelectLink != 0 && !CffDict.SerializeLink4Op(c, CffOp.FdSelect, _fdSelectLink, Whence.Absolute)) ||
            (_fdArrayLink != 0 && !CffDict.SerializeLink4Op(c, CffOp.FdArray, _fdArrayLink, Whence.Absolute)))
        {
            c.PopDiscard();
            return false;
        }
        foreach (OpStr op in _acc.TopDict.Values)
        {
            // vstore is CFF2-only; FDArray and FDSelect are serialized above.
            bool ok = op.Op == CffOp.VStore || op.Op == CffOp.FdArray || op.Op == CffOp.FdSelect ||
                      (op.Op == CffOp.CharStrings
                          ? CffDict.SerializeLink4Op(c, op.Op, _charStringsLink, Whence.Absolute)
                          : CffDict.CopyOpStr(c, _t, op));
            if (!ok)
            {
                c.PopDiscard();
                return false;
            }
        }
        int topSize = c.Head - topStart;
        c.PopPack(false);
        return CffDict.SerializeIndexHeader(c, [topSize], topSize, 2);
    }

    /// <summary><c>_serialize_cff1_charstrings</c>: width first if not the default, specialized, endchar last.</summary>
    private bool SerializeCff1Charstrings(Serializer c)
    {
        c.Push();
        byte[][] cff1 = new byte[_subsetCharstrings.Count][];
        StrBuff b = new();
        for (int i = 0; i < cff1.Length; i++)
        {
            b.Reset();
            uint width = WidthOf((uint)i);
            if (width != _defaultWidth) b.EncodeInt((int)width - (int)_nominalWidth);
            if (_charstringCommands is not null && i < _charstringCommands.Length &&
                _charstringCommands[i] is { Count: > 0 } commands)
            {
                CffSpecializer.Specialize(commands, 48);
                CffSpecializer.Encode(commands, b);
            }
            else
            {
                b.CopyStr(_subsetCharstrings[i]);
            }
            if (b.Length == 0 || (b.Data[b.Length - 1] != CffOp.EndChar && b.Data[b.Length - 1] != CffOp.Return))
                b.EncodeByte(CffOp.EndChar);
            cff1[i] = b.ToArray();
        }
        long total = CffDict.IndexTotalSize(cff1, 2, _minCharstringsOffSize);
        if (!c.StartZerocopy((int)Math.Min(total, int.MaxValue)) || !CffDict.SerializeIndex(c, cff1, 2, _minCharstringsOffSize))
        {
            c.PopDiscard();
            return false;
        }
        _charStringsLink = c.PopPack(false);
        return true;
    }
}
