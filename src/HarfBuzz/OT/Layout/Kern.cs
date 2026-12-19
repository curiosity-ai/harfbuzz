// Port of hb-ot-kern-table.hh, hb-kern.hh and the kern-relevant parts of hb-aat-layout-kerx-table.hh
// (KerxTable::apply, KerxSubTableFormat0/2, KernSubTableFormat3). Format 1 (state machine) is not yet ported.
using HarfBuzz.OT.Shape;

namespace HarfBuzz.OT.Layout;

internal static class Kern
{
    private readonly record struct SubTable(int Offset, int Length, int Format, uint Coverage, int DataStart);

    private static bool IsAat(ReadOnlySpan<byte> t) => R.U16(t, 0) == 1;

    public static bool HasData(Face face)
    {
        ReadOnlySpan<byte> t = face.Table(OtTags.Kern);
        return R.U32(t, 0) != 0 && (R.U16(t, 0) is 0 or 1);
    }

    private static List<SubTable> SubTables(ReadOnlySpan<byte> t)
    {
        var list = new List<SubTable>();
        int type = R.U16(t, 0);
        if (type == 0)
        {
            int count = R.U16(t, 2);
            int o = 4;
            for (int i = 0; i < count && o + 6 <= t.Length; i++)
            {
                int length = R.U16(t, o + 2);
                int format = R.U8(t, o + 4);
                uint coverage = R.U8(t, o + 5);
                // The OpenType header's length is 16-bit; the last subtable may overflow it (HarfBuzz allows that).
                int len = i == count - 1 ? t.Length - o : length;
                if (len < 6)
                {
                    break;
                }
                list.Add(new SubTable(o, len, format, coverage, o + 6));
                o += len;
            }
        }
        else if (type == 1)
        {
            uint count = R.U32(t, 4);
            int o = 8;
            for (uint i = 0; i < count && o + 8 <= t.Length; i++)
            {
                int length = (int)Math.Min(R.U32(t, o), (uint)(t.Length - o));
                uint coverage = R.U8(t, o + 4);
                int format = R.U8(t, o + 5);
                if (length < 8)
                {
                    break;
                }
                list.Add(new SubTable(o, length, format, coverage, o + 8));
                o += length;
            }
        }
        return list;
    }

    private static uint CrossStreamFlag(bool aat) => aat ? 0x40u : 0x04u;

    private static bool IsHorizontal(bool aat, uint coverage) => aat ? (coverage & 0x80u) == 0 : (coverage & 0x01u) != 0;

    public static bool HasStateMachine(Face face)
    {
        ReadOnlySpan<byte> t = face.Table(OtTags.Kern);
        foreach (SubTable st in SubTables(t))
        {
            if (st.Format == 1)
            {
                return true;
            }
        }
        return false;
    }

    public static bool HasCrossStream(Face face)
    {
        ReadOnlySpan<byte> t = face.Table(OtTags.Kern);
        bool aat = IsAat(t);
        foreach (SubTable st in SubTables(t))
        {
            if ((st.Coverage & CrossStreamFlag(aat)) != 0)
            {
                return true;
            }
        }
        return false;
    }

    private static int GetKerning(ReadOnlySpan<byte> t, in SubTable st, uint left, uint right, int numGlyphs)
    {
        int d = st.DataStart;
        switch (st.Format)
        {
            case 0:
            {
                int n = R.U16(t, d);
                int pairs = d + 8;
                int lo = 0, hi = n - 1;
                uint key = (left << 16) | right;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    uint k = R.U32(t, pairs + (mid * 6));
                    if (key < k)
                    {
                        hi = mid - 1;
                    }
                    else if (key > k)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return R.I16(t, pairs + (mid * 6) + 4);
                    }
                }
                return 0;
            }
            case 2:
            {
                int leftTable = st.Offset + R.U16(t, d + 2);
                int rightTable = st.Offset + R.U16(t, d + 4);
                int l = ClassOf(t, leftTable, left);
                int r = ClassOf(t, rightTable, right);
                // Types::byteOffsetToIndex: (offset - arrayOffset) / 2, unsigned; out-of-range reads fail sanitize.
                int arrayOffset = R.U16(t, d + 6);
                uint index = unchecked((uint)(l + r - arrayOffset)) / 2;
                long v = st.Offset + arrayOffset + ((long)index * 2);
                if (v + 2 > t.Length)
                {
                    return 0;
                }
                return R.I16(t, (int)v);
            }
            case 3:
            {
                int glyphCount = R.U16(t, d);
                int kernValueCount = R.U8(t, d + 2);
                int leftClassCount = R.U8(t, d + 3);
                int rightClassCount = R.U8(t, d + 4);
                int kernValue = d + 6;
                int leftClass = kernValue + (kernValueCount * 2);
                int rightClass = leftClass + glyphCount;
                int kernIndex = rightClass + glyphCount;
                if (left >= glyphCount || right >= glyphCount)
                {
                    return 0;
                }
                int leftC = R.U8(t, leftClass + (int)left);
                int rightC = R.U8(t, rightClass + (int)right);
                if (leftC >= leftClassCount || rightC >= rightClassCount)
                {
                    return 0;
                }
                int idx = R.U8(t, kernIndex + (leftC * rightClassCount) + rightC);
                return idx < kernValueCount ? R.I16(t, kernValue + (idx * 2)) : 0;
            }
            default:
                return 0;
        }
    }

    /// <summary>AAT obsolete ClassTable: firstGlyph, nGlyphs, then 16-bit values (byte offsets here).</summary>
    private static int ClassOf(ReadOnlySpan<byte> t, int table, uint glyph)
    {
        uint first = R.U16(t, table);
        uint n = R.U16(t, table + 2);
        if (glyph < first || glyph - first >= n)
        {
            return 0;
        }
        return R.U16(t, table + 4 + (int)((glyph - first) * 2));
    }

    /// <summary><c>hb_ot_layout_kern</c> → <c>KerxTable::apply</c> for the kern table.</summary>
    public static void Apply(ShapePlan plan, Font font, Buffer buffer)
    {
        ReadOnlySpan<byte> t = font.Face.Table(OtTags.Kern);
        bool aat = IsAat(t);
        buffer.UnsafeToConcat();
        bool seenCrossStream = false;
        bool reversed = false;
        int numGlyphs = font.Face.GlyphCount;
        foreach (SubTable st in SubTables(t))
        {
            bool crossStream = (st.Coverage & CrossStreamFlag(aat)) != 0;
            if (plan.ApplyGpos && (st.Format == 1 || crossStream))
            {
                continue;
            }
            if (aat && (st.Coverage & 0x20u) != 0)
            {
                continue;
            }
            if (buffer.Direction.IsHorizontal() != IsHorizontal(aat, st.Coverage))
            {
                continue;
            }
            bool reverse = buffer.Direction.IsBackward();
            if (!seenCrossStream && crossStream)
            {
                seenCrossStream = true;
                GlyphPosition[] pos = buffer.Pos;
                for (int i = 0; i < buffer.Len; i++)
                {
                    pos[i].AttachType = AttachType.Cursive;
                    pos[i].AttachChain = (short)(buffer.Direction.IsForward() ? -1 : +1);
                }
            }
            if (reverse != reversed)
            {
                buffer.Reverse();
                reversed = !reversed;
            }
            if (st.Format is 0 or 2 or 3)
            {
                if (!plan.RequestedKerning)
                {
                    continue;
                }
                KernMachine(t, st, font, buffer, plan.KernMask, crossStream, numGlyphs);
            }
            if (!buffer.Successful)
            {
                break;
            }
        }
        if (reversed)
        {
            buffer.Reverse();
        }
        if (seenCrossStream && (buffer.ScratchFlags & ScratchFlags.HasGposAttachment) != 0)
        {
            buffer.UnsafeToBreak();
        }
    }

    /// <summary><c>hb_kern_machine_t::kern</c>.</summary>
    private static void KernMachine(ReadOnlySpan<byte> t, in SubTable st, Font font, Buffer buffer, uint kernMask, bool crossStream, int numGlyphs)
    {
        buffer.UnsafeToConcat();
        var c = new ApplyContext(1, font, buffer, font.Face.Ot.Gpos);
        c.SetLookupMask(kernMask);
        c.SetLookupProps(LookupFlag.IgnoreMarks);
        SkippyIter skippy = c.IterInput;
        bool horizontal = buffer.Direction.IsHorizontal();
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        for (int idx = 0; idx < count;)
        {
            if ((info[idx].Mask & kernMask) == 0)
            {
                idx++;
                continue;
            }
            int i = idx;
            int j = i + 1;
            if (j == count || (info[j].Mask & kernMask) == 0 || GlyphInfoProps.IsMark(info[j]) || GlyphInfoProps.IsDefaultIgnorable(info[j]))
            {
                skippy.ResetFast(i);
                if (!skippy.Next(out int unsafeTo))
                {
                    idx = unsafeTo;
                    continue;
                }
                j = skippy.Idx;
            }
            int kern = GetKerning(t, st, info[i].Codepoint, info[j].Codepoint, numGlyphs);
            if (kern != 0)
            {
                if (crossStream && kern == -0x8000)
                {
                    pos[j].AttachType = AttachType.None;
                    pos[j].AttachChain = 0;
                    if (horizontal)
                    {
                        pos[j].YOffset = 0;
                    }
                    else
                    {
                        pos[j].XOffset = 0;
                    }
                }
                else if (horizontal)
                {
                    if (crossStream)
                    {
                        pos[j].YOffset = font.EmScaleY(kern);
                        buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
                    }
                    else
                    {
                        kern = font.EmScaleX(kern);
                        int kern1 = kern >> 1;
                        int kern2 = kern - kern1;
                        pos[i].XAdvance = Buffer.SaturateAdd(pos[i].XAdvance, kern1);
                        pos[j].XAdvance = Buffer.SaturateAdd(pos[j].XAdvance, kern2);
                        pos[j].XOffset = Buffer.SaturateAdd(pos[j].XOffset, kern2);
                    }
                }
                else
                {
                    if (crossStream)
                    {
                        pos[j].XOffset = font.EmScaleX(kern);
                        buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
                    }
                    else
                    {
                        kern = font.EmScaleY(kern);
                        int kern1 = kern >> 1;
                        int kern2 = kern - kern1;
                        pos[i].YAdvance = Buffer.SaturateSub(pos[i].YAdvance, kern1);
                        pos[j].YAdvance = Buffer.SaturateSub(pos[j].YAdvance, kern2);
                        pos[j].YOffset = Buffer.SaturateSub(pos[j].YOffset, kern2);
                    }
                }
                buffer.UnsafeToBreak(i, j + 1);
            }
            idx = j;
        }
    }
}
