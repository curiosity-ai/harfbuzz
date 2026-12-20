// Port of OT/Layout/GPOS/*.hh: the apply() of every positioning subtable, anchors and value records.
namespace HarfBuzz.OT.Layout;

internal static class AttachType
{
    public const byte None = 0x00;
    public const byte Mark = 0x01;
    public const byte Cursive = 0x02;
}

internal sealed partial class ApplyContext
{
    private const uint XPlacement = 0x0001, YPlacement = 0x0002, XAdvance = 0x0004, YAdvance = 0x0008,
        XPlaDevice = 0x0010, YPlaDevice = 0x0020, XAdvDevice = 0x0040, YAdvDevice = 0x0080, DevicesMask = 0x00F0;

    private bool ApplyPos(int type, int sub, ushort[]? cache, SetDigest[]? setDigests) => type switch
    {
        1 => SinglePos(sub, cache),
        2 => PairPos(sub, cache, setDigests),
        3 => CursivePos(sub, cache),
        4 => MarkBasePos(sub, cache),
        5 => MarkLigPos(sub, cache),
        6 => MarkMarkPos(sub, cache),
        7 => ContextApply(sub, cache),
        8 => ChainContextApply(sub, cache),
        _ => false,
    };

    private static int ValueLen(uint format) => System.Numerics.BitOperations.PopCount(format & 0xFF);

    /// <summary><c>ValueFormat::get_device</c>: the device at a value's offset, checked by the apply context's sanitizer (Null when it fails).</summary>
    private int DeviceAt(int baseOffset, int at, ref bool worked)
    {
        int o = R.U16(T, at);
        worked |= o != 0;
        return o == 0 || !LazySanitize(at, baseOffset, 2, anchor: false) ? 0 : baseOffset + o;
    }

    // The GDEF variation store's region scalars are cached per font and coordinates (HarfBuzz's apply context
    // var_store_cache, which lasts one call: the scalars are the same).
    private int XDelta(int device) => Device.GetXDelta(T, device, Font, Gdef.Table, Gdef.VarStore, GdefScalars());

    private int YDelta(int device) => Device.GetYDelta(T, device, Font, Gdef.Table, Gdef.VarStore, GdefScalars());

    private float[]? GdefScalars() => Font.HasNonzeroCoords && ReferenceEquals(Gdef, Font.Face.Ot.Gdef) ? Font.GetVarCache().GdefScalars : null;

    /// <summary><c>ValueFormat::apply_value</c>.</summary>
    private bool ApplyValue(uint format, int baseOffset, int values, ref GlyphPosition pos)
    {
        bool ret = false;
        if (format == 0)
        {
            return ret;
        }
        ReadOnlySpan<byte> t = T;
        bool horizontal = Direction.IsHorizontal();
        int v = values;
        short s;
        if ((format & XPlacement) != 0)
        {
            s = R.I16(t, v);
            ret |= s != 0;
            pos.XOffset = Buffer.SaturateAdd(pos.XOffset, Font.EmScaleX(s));
            v += 2;
        }
        if ((format & YPlacement) != 0)
        {
            s = R.I16(t, v);
            ret |= s != 0;
            pos.YOffset = Buffer.SaturateAdd(pos.YOffset, Font.EmScaleY(s));
            v += 2;
        }
        if ((format & XAdvance) != 0)
        {
            if (horizontal)
            {
                s = R.I16(t, v);
                ret |= s != 0;
                pos.XAdvance = Buffer.SaturateAdd(pos.XAdvance, Font.EmScaleX(s));
            }
            v += 2;
        }
        if ((format & YAdvance) != 0)
        {
            if (!horizontal)
            {
                s = R.I16(t, v);
                ret |= s != 0;
                pos.YAdvance = Buffer.SaturateSub(pos.YAdvance, Font.EmScaleY(s));
            }
            v += 2;
        }
        if ((format & DevicesMask) == 0)
        {
            return ret;
        }
        bool useX = Font.XPpem != 0 || Font.HasNonzeroCoords;
        bool useY = Font.YPpem != 0 || Font.HasNonzeroCoords;
        if (!useX && !useY)
        {
            return ret;
        }
        if ((format & XPlaDevice) != 0)
        {
            if (useX)
            {
                pos.XOffset = Buffer.SaturateAdd(pos.XOffset, XDelta(DeviceAt(baseOffset, v, ref ret)));
            }
            v += 2;
        }
        if ((format & YPlaDevice) != 0)
        {
            if (useY)
            {
                pos.YOffset = Buffer.SaturateAdd(pos.YOffset, YDelta(DeviceAt(baseOffset, v, ref ret)));
            }
            v += 2;
        }
        if ((format & XAdvDevice) != 0)
        {
            if (horizontal && useX)
            {
                pos.XAdvance = Buffer.SaturateAdd(pos.XAdvance, XDelta(DeviceAt(baseOffset, v, ref ret)));
            }
            v += 2;
        }
        if ((format & YAdvDevice) != 0)
        {
            if (!horizontal && useY)
            {
                pos.YAdvance = Buffer.SaturateSub(pos.YAdvance, YDelta(DeviceAt(baseOffset, v, ref ret)));
            }
        }
        return ret;
    }

    /// <summary><c>ValueFormat::apply_pair_value</c>.</summary>
    private bool ApplyPairValue(uint format, int baseOffset, int values, ref GlyphPosition pos)
    {
        if (format == XAdvance)
        {
            bool ret = false;
            if (Direction.IsHorizontal())
            {
                short s = R.I16(T, values);
                ret = s != 0;
                pos.XAdvance = Buffer.SaturateAdd(pos.XAdvance, Font.EmScaleX(s));
            }
            return ret;
        }
        return ApplyValue(format, baseOffset, values, ref pos);
    }

    private bool SinglePos(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => SinglePosFormat1<SmallTypes>(sub, cache),
        2 => SinglePosFormat2<SmallTypes>(sub, cache),
        3 => SinglePosFormat1<MediumTypes>(sub, cache),
        4 => SinglePosFormat2<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>SinglePosFormat1_3</c>: format, coverage, value format, one value record.</summary>
    private bool SinglePosFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        if (Coverage.Get(t, LT.LOff<TT>(t, sub, 2), Buffer.Cur().Codepoint, cache, 0) == Coverage.NotCovered)
        {
            return false;
        }
        int formatAt = sub + 2 + TT.LSize;
        ApplyValue(R.U16(t, formatAt), sub, formatAt + 2, ref Buffer.CurPos());
        Buffer.Idx++;
        return true;
    }

    /// <summary><c>SinglePosFormat2_4</c>: format, coverage, value format, <c>Types::HBUINT</c> count, value records.</summary>
    private bool SinglePosFormat2<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), Buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        int formatAt = sub + 2 + TT.LSize;
        uint format = R.U16(t, formatAt);
        if (index >= TT.U(t, formatAt + 2))
        {
            return false;
        }
        ApplyValue(format, sub, formatAt + 2 + TT.Size + (index * ValueLen(format) * 2), ref Buffer.CurPos());
        Buffer.Idx++;
        return true;
    }

    private bool PairPos(int sub, ushort[]? cache, SetDigest[]? pairSets) => R.U16(T, sub) switch
    {
        1 => PairPosFormat1<SmallTypes>(sub, cache, pairSets),
        2 => PairPosFormat2<SmallTypes>(sub, cache),
        3 => PairPosFormat1<MediumTypes>(sub, cache, pairSets),
        4 => PairPosFormat2<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>PairPosFormat1_3</c>: format, coverage, two value formats, <c>Types::ArrayOf</c> pair set offsets.</summary>
    private bool PairPosFormat1<TT>(int sub, ushort[]? cache, SetDigest[]? pairSets)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        Buffer buffer = Buffer;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        SkippyIter skippy = IterInput;
        skippy.ResetFast(buffer.Idx);
        if (!skippy.Next(out int unsafeTo))
        {
            buffer.UnsafeToConcat(buffer.Idx, unsafeTo);
            return false;
        }
        int formatsAt = sub + 2 + TT.LSize;
        uint vf1 = R.U16(t, formatsAt), vf2 = R.U16(t, formatsAt + 2);
        int len1 = ValueLen(vf1), len2 = ValueLen(vf2);
        // The pair set's second-glyph digest rejects most glyphs before the search; a miss is the
        // search's not-found result.
        if (pairSets is not null && (uint)index < (uint)pairSets.Length && !pairSets[index].MayHave(buffer.Info[skippy.Idx].Codepoint))
        {
            buffer.UnsafeToConcat(buffer.Idx, skippy.Idx + 1);
            return false;
        }
        int array = formatsAt + 4;
        int set = index < TT.U(t, array) ? LT.Off<TT>(t, sub, array - sub + TT.Size + (index * TT.Size)) : 0;
        return PairSetApply<TT>(set, vf1, vf2, len1, len2, skippy.Idx);
    }

    /// <summary>
    /// <c>PairPosFormat2_4</c>: format, coverage, two value formats, two class definitions, 16-bit class counts,
    /// the class-pair value matrix.
    /// </summary>
    private bool PairPosFormat2<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        Buffer buffer = Buffer;
        int index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), buffer.Cur().Codepoint, cache, 0);
        if (index == Coverage.NotCovered)
        {
            return false;
        }
        SkippyIter skippy = IterInput;
        skippy.ResetFast(buffer.Idx);
        if (!skippy.Next(out int unsafeTo))
        {
            buffer.UnsafeToConcat(buffer.Idx, unsafeTo);
            return false;
        }
        int formatsAt = sub + 2 + TT.LSize;
        uint vf1 = R.U16(t, formatsAt), vf2 = R.U16(t, formatsAt + 2);
        int len1 = ValueLen(vf1), len2 = ValueLen(vf2);
        int classDef1 = LT.LOff<TT>(t, sub, formatsAt - sub + 4), classDef2 = LT.LOff<TT>(t, sub, formatsAt - sub + 4 + TT.LSize);
        int countsAt = formatsAt + 4 + (2 * TT.LSize);
        uint class1Count = R.U16(t, countsAt), class2Count = R.U16(t, countsAt + 2);
        uint klass1 = ClassDef.Get(t, classDef1, buffer.Cur().Codepoint, cache, 1);
        uint klass2 = ClassDef.Get(t, classDef2, buffer.Info[skippy.Idx].Codepoint, cache, 2);
        if (klass1 >= class1Count || klass2 >= class2Count)
        {
            buffer.UnsafeToConcat(buffer.Idx, skippy.Idx + 1);
            return false;
        }
        int recordLen = len1 + len2;
        int v = countsAt + 4 + ((int)((klass1 * class2Count) + klass2) * recordLen * 2);
        bool appliedFirst = len1 != 0 && ApplyPairValue(vf1, sub, v, ref buffer.CurPos());
        bool appliedSecond = len2 != 0 && ApplyValue(vf2, sub, v + (len1 * 2), ref buffer.Pos[skippy.Idx]);
        if (appliedFirst || appliedSecond)
        {
            buffer.UnsafeToBreak(buffer.Idx, skippy.Idx + 1);
        }
        else
        {
            buffer.UnsafeToConcat(buffer.Idx, skippy.Idx + 1);
        }
        if (len2 != 0)
        {
            skippy.Idx++;
            buffer.UnsafeToBreak(buffer.Idx, skippy.Idx + 1);
        }
        buffer.Idx = skippy.Idx;
        return true;
    }

    /// <summary><c>PairSet::apply</c>: <c>Types::HBUINT</c> count, records of (second glyph, value1, value2).</summary>
    private bool PairSetApply<TT>(int set, uint vf1, uint vf2, int len1, int len2, int pos)
        where TT : ILayoutTypes
    {
        Buffer buffer = Buffer;
        ReadOnlySpan<byte> t = T;
        int recordSize = TT.Size + ((len1 + len2) * 2);
        int count = set == 0 ? 0 : (int)TT.U(t, set);
        uint second = buffer.Info[pos].Codepoint;
        int lo = 0, hi = count - 1, record = -1;
        while (lo <= hi)
        {
            int mid = (int)((uint)(lo + hi) >> 1);
            int r = set + TT.Size + (mid * recordSize);
            uint g = TT.U(t, r);
            if (second < g)
            {
                hi = mid - 1;
            }
            else if (second > g)
            {
                lo = mid + 1;
            }
            else
            {
                record = r;
                break;
            }
        }
        if (record >= 0)
        {
            bool appliedFirst = len1 != 0 && ApplyPairValue(vf1, set, record + TT.Size, ref buffer.CurPos());
            bool appliedSecond = len2 != 0 && ApplyValue(vf2, set, record + TT.Size + (len1 * 2), ref buffer.Pos[pos]);
            if (appliedFirst || appliedSecond)
            {
                buffer.UnsafeToBreak(buffer.Idx, pos + 1);
            }
            else
            {
                buffer.UnsafeToConcat(buffer.Idx, pos + 1);
            }
            if (len2 != 0)
            {
                pos++;
                buffer.UnsafeToBreak(buffer.Idx, pos + 1);
            }
            buffer.Idx = pos;
            return true;
        }
        buffer.UnsafeToConcat(buffer.Idx, pos + 1);
        return false;
    }

    /// <summary><c>Anchor::get_anchor</c>.</summary>
    private void GetAnchor(int anchor, uint glyph, out float x, out float y)
    {
        x = y = 0;
        if (anchor == 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = T;
        Font font = Font;
        switch (R.U16(t, anchor))
        {
            case 1:
                x = font.EmFScaleX(R.I16(t, anchor + 2));
                y = font.EmFScaleY(R.I16(t, anchor + 4));
                return;
            case 2:
            {
                uint xPpem = font.XPpem, yPpem = font.YPpem;
                int cx = 0, cy = 0;
                bool ret = (xPpem != 0 || yPpem != 0) &&
                    font.GetGlyphContourPointForOrigin(glyph, R.U16(t, anchor + 6), HarfBuzz.Direction.LeftToRight, out cx, out cy);
                x = ret && xPpem != 0 ? cx : font.EmFScaleX(R.I16(t, anchor + 2));
                y = ret && yPpem != 0 ? cy : font.EmFScaleY(R.I16(t, anchor + 4));
                return;
            }
            case 3:
            {
                x = font.EmFScaleX(R.I16(t, anchor + 2));
                y = font.EmFScaleY(R.I16(t, anchor + 4));
                if ((font.XPpem != 0 || font.HasNonzeroCoords) && LazySanitize(anchor + 6, anchor, 2, anchor: false))
                {
                    int d = Off16(anchor, 6);
                    if (d != 0)
                    {
                        x += Device.GetXDeltaF(t, d, font, Gdef.Table, Gdef.VarStore);
                    }
                }
                if ((font.YPpem != 0 || font.HasNonzeroCoords) && LazySanitize(anchor + 8, anchor, 2, anchor: false))
                {
                    int d = Off16(anchor, 8);
                    if (d != 0)
                    {
                        y += Device.GetYDeltaF(t, d, font, Gdef.Table, Gdef.VarStore);
                    }
                }
                return;
            }
            default:
                return;
        }
    }

    // ---- Cursive.

    private bool CursivePos(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => CursivePosFormat1<SmallTypes>(sub, cache),
        2 => CursivePosFormat1<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>CursivePosFormat1_2</c>: format, coverage, <c>Types::ArrayOf</c> (entry, exit) anchor offset records.</summary>
    private bool CursivePosFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        Buffer buffer = Buffer;
        int coverage = LT.LOff<TT>(t, sub, 2);
        int countAt = 2 + TT.LSize;
        uint count = TT.U(t, sub + countAt);
        int records = countAt + TT.Size;
        int thisIndex = Coverage.Get(t, coverage, buffer.Cur().Codepoint, cache, 0);
        int entryField = sub + records + (thisIndex * 2 * TT.Size);
        int entry = (uint)thisIndex < count ? LT.Off<TT>(t, sub, records + (thisIndex * 2 * TT.Size)) : 0;
        // The entry/exit anchors are checked by the apply context's sanitizer (lazy_some_gpos skipped them).
        if (entry == 0 || !LazySanitize(entryField, sub, TT.Size, anchor: true))
        {
            return false;
        }
        SkippyIter skippy = IterInput;
        skippy.ResetFast(buffer.Idx);
        if (!skippy.Prev(out int unsafeFrom))
        {
            buffer.UnsafeToConcatFromOutBuffer(unsafeFrom, buffer.Idx + 1);
            return false;
        }
        int prevIndex = Coverage.Get(t, coverage, buffer.Info[skippy.Idx].Codepoint, cache, 0);
        int exitField = sub + records + (prevIndex * 2 * TT.Size) + TT.Size;
        int exit = (uint)prevIndex < count ? LT.Off<TT>(t, sub, records + (prevIndex * 2 * TT.Size) + TT.Size) : 0;
        if (exit == 0 || !LazySanitize(exitField, sub, TT.Size, anchor: true))
        {
            buffer.UnsafeToConcatFromOutBuffer(skippy.Idx, buffer.Idx + 1);
            return false;
        }
        return ApplyCursiveAttachment(exit, entry, skippy.Idx);
    }

    private static void ReverseCursiveMinorOffset(GlyphPosition[] pos, int len, int i, Direction direction, int newParent, int nestingLevel = 0)
    {
        if (nestingLevel > MaxNestingLevel)
        {
            return;
        }
        int chain = pos[i].AttachChain, type = pos[i].AttachType;
        if (chain == 0 || (type & AttachType.Cursive) == 0)
        {
            return;
        }
        pos[i].AttachChain = 0;
        int j = i + chain;
        if ((uint)j >= (uint)len)
        {
            return;
        }
        if (j == newParent)
        {
            return;
        }
        short reversedChain = (short)-chain;
        if (reversedChain != -chain)
        {
            return;
        }
        ReverseCursiveMinorOffset(pos, len, j, direction, newParent, nestingLevel + 1);
        if (direction.IsHorizontal())
        {
            pos[j].YOffset = SaturateNeg(pos[i].YOffset);
        }
        else
        {
            pos[j].XOffset = SaturateNeg(pos[i].XOffset);
        }
        pos[j].AttachChain = reversedChain;
        pos[j].AttachType = (byte)type;
    }

    private static int SaturateNeg(int v) => v == int.MinValue ? int.MaxValue : -v;

    private bool ApplyCursiveAttachment(int exitAnchor, int entryAnchor, int i)
    {
        Buffer buffer = Buffer;
        int j = buffer.Idx;
        buffer.UnsafeToBreak(i, j + 1);
        GetAnchor(exitAnchor, buffer.Info[i].Codepoint, out float exitX, out float exitY);
        GetAnchor(entryAnchor, buffer.Info[j].Codepoint, out float entryX, out float entryY);
        GlyphPosition[] pos = buffer.Pos;
        int d;
        switch (Direction)
        {
            case HarfBuzz.Direction.LeftToRight:
                pos[i].XAdvance = Buffer.SaturateAdd(HbMath.RoundToPosition(exitX), pos[i].XOffset);
                d = Buffer.SaturateAdd(HbMath.RoundToPosition(entryX), pos[j].XOffset);
                pos[j].XAdvance = Buffer.SaturateSub(pos[j].XAdvance, d);
                pos[j].XOffset = Buffer.SaturateSub(pos[j].XOffset, d);
                break;
            case HarfBuzz.Direction.RightToLeft:
                d = Buffer.SaturateAdd(HbMath.RoundToPosition(exitX), pos[i].XOffset);
                pos[i].XAdvance = Buffer.SaturateSub(pos[i].XAdvance, d);
                pos[i].XOffset = Buffer.SaturateSub(pos[i].XOffset, d);
                pos[j].XAdvance = Buffer.SaturateAdd(HbMath.RoundToPosition(entryX), pos[j].XOffset);
                break;
            case HarfBuzz.Direction.TopToBottom:
                pos[i].YAdvance = Buffer.SaturateAdd(HbMath.RoundToPosition(exitY), pos[i].YOffset);
                d = Buffer.SaturateAdd(HbMath.RoundToPosition(entryY), pos[j].YOffset);
                pos[j].YAdvance = Buffer.SaturateSub(pos[j].YAdvance, d);
                pos[j].YOffset = Buffer.SaturateSub(pos[j].YOffset, d);
                break;
            case HarfBuzz.Direction.BottomToTop:
                d = Buffer.SaturateAdd(HbMath.RoundToPosition(exitY), pos[i].YOffset);
                pos[i].YAdvance = Buffer.SaturateSub(pos[i].YAdvance, d);
                pos[i].YOffset = Buffer.SaturateSub(pos[i].YOffset, d);
                pos[j].YAdvance = HbMath.RoundToPosition(entryY);
                break;
            default:
                break;
        }

        int child = i;
        int parent = j;
        int xOffset = HbMath.RoundToPosition(entryX - exitX);
        int yOffset = HbMath.RoundToPosition(entryY - exitY);
        if ((LookupProps & LookupFlag.RightToLeft) == 0)
        {
            (child, parent) = (parent, child);
            xOffset = SaturateNeg(xOffset);
            yOffset = SaturateNeg(yOffset);
        }
        ReverseCursiveMinorOffset(pos, buffer.Len, child, Direction, parent);
        int chain = parent - child;
        if (chain != (short)chain)
        {
            pos[child].AttachChain = 0;
            buffer.Idx++;
            return true;
        }
        pos[child].AttachChain = (short)chain;
        pos[child].AttachType = AttachType.Cursive;
        buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
        if (Direction.IsHorizontal())
        {
            pos[child].YOffset = yOffset;
        }
        else
        {
            pos[child].XOffset = xOffset;
        }
        if (pos[parent].AttachChain == -pos[child].AttachChain)
        {
            pos[parent].AttachChain = 0;
            if (Direction.IsHorizontal())
            {
                pos[parent].YOffset = 0;
            }
            else
            {
                pos[parent].XOffset = 0;
            }
        }
        buffer.Idx++;
        return true;
    }

    // ---- Mark attachment.

    internal static int ResolveCrossOffset(Buffer buffer, int glyphPos, Direction direction, bool reversed = false)
    {
        GlyphPosition[] pos = buffer.Pos;
        int len = buffer.Len;
        bool horizontal = direction.IsHorizontal();
        int offset = horizontal ? pos[glyphPos].YOffset : pos[glyphPos].XOffset;
        int count = 0;
        for (; count + 1 < len && (pos[glyphPos].AttachType & AttachType.Cursive) != 0; count++)
        {
            int chain = pos[glyphPos].AttachChain;
            if (chain == 0)
            {
                break;
            }
            // AAT keeps attachment chains in the original buffer order.
            int parent = glyphPos + (reversed ? -chain : chain);
            if ((uint)parent >= (uint)len)
            {
                break;
            }
            glyphPos = parent;
            offset = Buffer.SaturateAdd(offset, horizontal ? pos[glyphPos].YOffset : pos[glyphPos].XOffset);
        }
        if (buffer.MaxOps < count)
        {
            buffer.Successful = false;
            buffer.MaxOps = -1;
            return 0;
        }
        buffer.MaxOps -= count;
        return offset;
    }

    private bool ApplyMarkAttachment(int markAnchor, int glyphAnchor, int glyphPos)
    {
        Buffer buffer = Buffer;
        buffer.UnsafeToBreak(glyphPos, buffer.Idx + 1);
        GetAnchor(markAnchor, buffer.Cur().Codepoint, out float markX, out float markY);
        GetAnchor(glyphAnchor, buffer.Info[glyphPos].Codepoint, out float baseX, out float baseY);
        int baseOffset = ResolveCrossOffset(buffer, glyphPos, buffer.Direction);
        ref GlyphPosition mark = ref buffer.CurPos();
        int chain = glyphPos - buffer.Idx;
        if (chain != (short)chain)
        {
            mark.AttachChain = 0;
            buffer.Idx++;
            return true;
        }
        mark.AttachChain = (short)chain;
        mark.AttachType = AttachType.Mark;
        mark.XOffset = HbMath.RoundToPosition(baseX - markX);
        mark.YOffset = HbMath.RoundToPosition(baseY - markY);
        if (buffer.Direction.IsHorizontal())
        {
            mark.YOffset = Buffer.SaturateAdd(mark.YOffset, baseOffset);
        }
        else
        {
            mark.XOffset = Buffer.SaturateAdd(mark.XOffset, baseOffset);
        }
        buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
        buffer.Idx++;
        return true;
    }

    /// <summary><c>MarkArray::apply</c> with an AnchorMatrix at <paramref name="matrix"/>.</summary>
    /// <summary>
    /// <c>MarkArray::apply</c>: a <c>Types::ArrayOf</c> of (class, anchor offset) mark records, and an anchor matrix
    /// whose row count is <paramref name="rowsSize"/> bytes (<c>Types::HBUINT</c>, or 16-bit for ligature attaches
    /// and mark2 arrays).
    /// </summary>
    private bool MarkArrayApply<TT>(int markArray, int markIndex, int glyphIndex, int matrix, int rowsSize, uint classCount, int glyphPos)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        int record = markArray + TT.Size + (markIndex * (2 + TT.Size));
        if (markIndex >= TT.U(t, markArray))
        {
            record = -1;
        }
        uint markClass = record < 0 ? 0u : R.U16(t, record);
        int markAnchor = record < 0 ? 0 : LT.Off<TT>(t, markArray, record - markArray + 2);
        uint rows = matrix == 0 ? 0 : LT.Value(t, matrix, rowsSize);
        if ((uint)glyphIndex >= rows || markClass >= classCount)
        {
            return false;
        }
        int anchorAt = rowsSize + (int)(((glyphIndex * classCount) + markClass) * TT.Size);
        // AnchorMatrix::get_anchor: the offset is checked by the apply context's sanitizer (lazy_some_gpos skipped it).
        if (!LazySanitize(matrix + anchorAt, matrix, TT.Size, anchor: true))
        {
            return false;
        }
        int glyphAnchor = LT.Off<TT>(t, matrix, anchorAt);
        if (glyphAnchor == 0)
        {
            return false;
        }
        return ApplyMarkAttachment(markAnchor, glyphAnchor, glyphPos);
    }

    private static bool MarkBaseAccept(Buffer buffer, int idx)
    {
        GlyphInfo[] info = buffer.Info;
        return !GlyphInfoProps.Multiplied(info[idx]) ||
            GlyphInfoProps.GetLigComp(info[idx]) == 0 ||
            idx == 0 ||
            GlyphInfoProps.IsMark(info[idx - 1]) ||
            !GlyphInfoProps.Multiplied(info[idx - 1]) ||
            GlyphInfoProps.GetLigId(info[idx]) != GlyphInfoProps.GetLigId(info[idx - 1]) ||
            GlyphInfoProps.GetLigComp(info[idx]) != GlyphInfoProps.GetLigComp(info[idx - 1]) + 1;
    }

    private static bool MarkLigAccept(Buffer buffer, int idx) =>
        !GlyphInfoProps.Multiplied(buffer.Info[idx]) || GlyphInfoProps.GetLigComp(buffer.Info[idx]) == 0;

    /// <summary>The shared backward base search of MarkBase/MarkLig; returns false when no base.</summary>
    private bool FindMarkBase(int baseCoverage, bool lig, out int idx)
    {
        Buffer buffer = Buffer;
        ReadOnlySpan<byte> t = T;
        SkippyIter skippy = IterInput;
        skippy.SetLookupProps(LookupFlag.IgnoreMarks);
        if (LastBaseUntil > buffer.Idx)
        {
            LastBaseUntil = 0;
            LastBase = -1;
        }
        int j;
        for (j = buffer.Idx; j > LastBaseUntil; j--)
        {
            SkippyIter.MatchResult match = skippy.Match(ref buffer.Info[j - 1]);
            if (match == SkippyIter.MatchResult.Match)
            {
                bool accept = lig ? MarkLigAccept(buffer, j - 1) : MarkBaseAccept(buffer, j - 1);
                if (!accept && Coverage.Get(t, baseCoverage, buffer.Info[j - 1].Codepoint) == Coverage.NotCovered)
                {
                    match = SkippyIter.MatchResult.Skip;
                }
            }
            if (match != SkippyIter.MatchResult.Skip)
            {
                LastBase = match == SkippyIter.MatchResult.Match ? j - 1 : -1;
                break;
            }
        }
        buffer.MaxOps -= buffer.Idx - j;
        idx = 0;
        if (buffer.MaxOps < 0)
        {
            buffer.Successful = false;
            return false;
        }
        LastBaseUntil = buffer.Idx;
        if (LastBase == -1)
        {
            buffer.UnsafeToConcatFromOutBuffer(0, buffer.Idx + 1);
            return false;
        }
        idx = LastBase;
        return true;
    }

    private bool MarkBasePos(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => MarkBasePosFormat1<SmallTypes>(sub, cache),
        2 => MarkBasePosFormat1<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>MarkBasePosFormat1_2</c>: format, mark and base coverages, 16-bit class count, mark and base arrays.</summary>
    private bool MarkBasePosFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        Buffer buffer = Buffer;
        int markIndex = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), buffer.Cur().Codepoint, cache, 0);
        if (markIndex == Coverage.NotCovered)
        {
            return false;
        }
        int baseCoverage = LT.LOff<TT>(t, sub, 2 + TT.LSize);
        if (!FindMarkBase(baseCoverage, lig: false, out int idx))
        {
            return false;
        }
        int baseIndex = Coverage.Get(t, baseCoverage, buffer.Info[idx].Codepoint);
        if (baseIndex == Coverage.NotCovered)
        {
            buffer.UnsafeToConcatFromOutBuffer(idx, buffer.Idx + 1);
            return false;
        }
        int classCountAt = 2 + (2 * TT.LSize);
        return MarkArrayApply<TT>(LT.LOff<TT>(t, sub, classCountAt + 2), markIndex, baseIndex, LT.LOff<TT>(t, sub, classCountAt + 2 + TT.LSize), TT.Size,
            R.U16(t, sub + classCountAt), idx);
    }

    private bool MarkLigPos(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => MarkLigPosFormat1<SmallTypes>(sub, cache),
        2 => MarkLigPosFormat1<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>MarkLigPosFormat1_2</c>: format, mark and ligature coverages, 16-bit class count, mark and ligature arrays.</summary>
    private bool MarkLigPosFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        Buffer buffer = Buffer;
        int markIndex = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), buffer.Cur().Codepoint, cache, 0);
        if (markIndex == Coverage.NotCovered)
        {
            return false;
        }
        int ligCoverage = LT.LOff<TT>(t, sub, 2 + TT.LSize);
        if (!FindMarkBase(ligCoverage, lig: true, out int idx))
        {
            return false;
        }
        int ligIndex = Coverage.Get(t, ligCoverage, buffer.Info[idx].Codepoint);
        if (ligIndex == Coverage.NotCovered)
        {
            buffer.UnsafeToConcatFromOutBuffer(idx, buffer.Idx + 1);
            return false;
        }
        int classCountAt = 2 + (2 * TT.LSize);
        int ligArray = LT.LOff<TT>(t, sub, classCountAt + 2 + TT.LSize);
        int ligAttach = ligArray != 0 && ligIndex < TT.U(t, ligArray) ? LT.Off<TT>(t, ligArray, TT.Size + (ligIndex * TT.Size)) : 0;
        int compCount = ligAttach == 0 ? 0 : R.U16(t, ligAttach);
        if (compCount == 0)
        {
            buffer.UnsafeToConcatFromOutBuffer(idx, buffer.Idx + 1);
            return false;
        }
        uint ligId = GlyphInfoProps.GetLigId(buffer.Info[idx]);
        uint markId = GlyphInfoProps.GetLigId(buffer.Cur());
        uint markComp = GlyphInfoProps.GetLigComp(buffer.Cur());
        int compIndex = ligId != 0 && ligId == markId && markComp > 0
            ? (int)Math.Min((uint)compCount, markComp) - 1
            : compCount - 1;
        return MarkArrayApply<TT>(LT.LOff<TT>(t, sub, classCountAt + 2), markIndex, compIndex, ligAttach, 2, R.U16(t, sub + classCountAt), idx);
    }

    private bool MarkMarkPos(int sub, ushort[]? cache) => R.U16(T, sub) switch
    {
        1 => MarkMarkPosFormat1<SmallTypes>(sub, cache),
        2 => MarkMarkPosFormat1<MediumTypes>(sub, cache),
        _ => false,
    };

    /// <summary><c>MarkMarkPosFormat1_2</c>: format, mark1 and mark2 coverages, 16-bit class count, mark1 and mark2 arrays.</summary>
    private bool MarkMarkPosFormat1<TT>(int sub, ushort[]? cache)
        where TT : ILayoutTypes
    {
        ReadOnlySpan<byte> t = T;
        Buffer buffer = Buffer;
        int mark1Index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2), buffer.Cur().Codepoint, cache, 0);
        if (mark1Index == Coverage.NotCovered)
        {
            return false;
        }
        SkippyIter skippy = IterInput;
        skippy.ResetFast(buffer.Idx);
        skippy.SetLookupProps(LookupProps & ~LookupFlag.IgnoreFlags);
        if (!skippy.Prev(out int unsafeFrom))
        {
            buffer.UnsafeToConcatFromOutBuffer(unsafeFrom, buffer.Idx + 1);
            return false;
        }
        if (!GlyphInfoProps.IsMark(buffer.Info[skippy.Idx]))
        {
            buffer.UnsafeToConcatFromOutBuffer(skippy.Idx, buffer.Idx + 1);
            return false;
        }
        int j = skippy.Idx;
        uint id1 = GlyphInfoProps.GetLigId(buffer.Cur());
        uint id2 = GlyphInfoProps.GetLigId(buffer.Info[j]);
        uint comp1 = GlyphInfoProps.GetLigComp(buffer.Cur());
        uint comp2 = GlyphInfoProps.GetLigComp(buffer.Info[j]);
        bool good = id1 == id2 ? (id1 == 0 || comp1 == comp2) : ((id1 > 0 && comp1 == 0) || (id2 > 0 && comp2 == 0));
        if (!good)
        {
            buffer.UnsafeToConcatFromOutBuffer(skippy.Idx, buffer.Idx + 1);
            return false;
        }
        int mark2Index = Coverage.Get(t, LT.LOff<TT>(t, sub, 2 + TT.LSize), buffer.Info[j].Codepoint);
        if (mark2Index == Coverage.NotCovered)
        {
            buffer.UnsafeToConcatFromOutBuffer(skippy.Idx, buffer.Idx + 1);
            return false;
        }
        int classCountAt = 2 + (2 * TT.LSize);
        return MarkArrayApply<TT>(LT.LOff<TT>(t, sub, classCountAt + 2), mark1Index, mark2Index, LT.LOff<TT>(t, sub, classCountAt + 2 + TT.LSize), 2,
            R.U16(t, sub + classCountAt), j);
    }
}
