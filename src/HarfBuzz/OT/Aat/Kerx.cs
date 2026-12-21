// Port of hb-aat-layout-kerx-table.hh (kerx formats 0, 1, 2, 4 and 6, KerxTable::apply), the kern
// table of hb-ot-kern-table.hh (OpenType and Apple versions, formats 0, 1, 2 and 3, which run through
// the same KerxTable template) and hb-kern.hh (hb_kern_machine_t).
using HarfBuzz.OT.Layout;
using HarfBuzz.OT.Shape;

namespace HarfBuzz.OT.Aat;

/// <summary>Which <c>KerxTable&lt;T&gt;</c>: <c>kerx</c>, <c>OT::KernOT</c> or <c>OT::KernAAT</c>.</summary>
internal enum KerxFlavor
{
    Kerx,
    KernOT,
    KernAAT,
}

/// <summary><c>AAT::KerxTable&lt;T&gt;</c> and its subtables.</summary>
internal static class KerxTable
{
    /// <summary>The subtable header fields of a flavor.</summary>
    private readonly ref struct Header
    {
        public readonly int Offset;
        public readonly uint Length;
        public readonly uint Type;
        public readonly bool Vertical;
        public readonly bool CrossStream;
        public readonly bool Variation;
        public readonly bool Backwards;
        public readonly uint TupleCount;
        public readonly int Size;

        public Header(ReadOnlySpan<byte> t, int o, KerxFlavor flavor)
        {
            Offset = o;
            switch (flavor)
            {
                case KerxFlavor.Kerx:
                {
                    Length = R.U32(t, o);
                    uint coverage = R.U32(t, o + 4);
                    Type = coverage & 0xFF;
                    Vertical = (coverage & 0x80000000u) != 0;
                    CrossStream = (coverage & 0x40000000u) != 0;
                    Variation = (coverage & 0x20000000u) != 0;
                    Backwards = (coverage & 0x10000000u) != 0;
                    TupleCount = R.U32(t, o + 8);
                    Size = 12;
                    break;
                }
                case KerxFlavor.KernOT:
                {
                    Length = R.U16(t, o + 2);
                    Type = R.U8(t, o + 4);
                    uint coverage = R.U8(t, o + 5);
                    Vertical = (coverage & 0x01u) == 0;
                    CrossStream = (coverage & 0x04u) != 0;
                    Size = 6;
                    break;
                }
                default:
                {
                    Length = R.U32(t, o);
                    uint coverage = R.U8(t, o + 4);
                    Type = R.U8(t, o + 5);
                    Vertical = (coverage & 0x80u) != 0;
                    CrossStream = (coverage & 0x40u) != 0;
                    Variation = (coverage & 0x20u) != 0;
                    Size = 8;
                    break;
                }
            }
        }

        public bool IsHorizontal => !Vertical;
    }

    private static bool Extended(KerxFlavor flavor) => flavor == KerxFlavor.Kerx;

    private static int HbUintSize(KerxFlavor flavor) => flavor == KerxFlavor.Kerx ? 4 : 2;

    private static uint ReadHbUint(ReadOnlySpan<byte> t, int o, KerxFlavor flavor) => flavor == KerxFlavor.Kerx ? R.U32(t, o) : R.U16(t, o);

    private static void ReadTableHeader(ReadOnlySpan<byte> t, KerxFlavor flavor, out uint count, out int first)
    {
        switch (flavor)
        {
            case KerxFlavor.Kerx:
                count = R.U32(t, 4);
                first = 8;
                break;
            case KerxFlavor.KernOT:
                count = R.U16(t, 2);
                first = 4;
                break;
            default:
                count = R.U32(t, 4);
                first = 8;
                break;
        }
    }

    private static int After(int o, long length) => (int)Math.Min(o + length, int.MaxValue);

    private static bool IsMachineKern(KerxFlavor flavor, uint type) => type == 1 || (flavor == KerxFlavor.Kerx && type == 4);

    /// <summary><c>OT::kern::sanitize</c>: dispatches on the major version.</summary>
    public static bool SanitizeKern(ReadOnlySpan<byte> t, uint numGlyphs)
    {
        if (t.Length < 4)
        {
            return false;
        }
        return R.U16(t, 0) switch
        {
            0 => Sanitize(t, KerxFlavor.KernOT, numGlyphs),
            1 => Sanitize(t, KerxFlavor.KernAAT, numGlyphs),
            _ => true,
        };
    }

    private static KerxFlavor? KernFlavor(ReadOnlySpan<byte> t) => R.U16(t, 0) switch
    {
        0 => KerxFlavor.KernOT,
        1 => KerxFlavor.KernAAT,
        _ => null,
    };

    /// <summary><c>KerxTable::sanitize</c>.</summary>
    public static bool Sanitize(ReadOnlySpan<byte> t, KerxFlavor flavor, uint numGlyphs)
    {
        if (t.IsEmpty)
        {
            return false;
        }
        var c = new AatSanitizer(t, numGlyphs, applying: false);
        uint version = flavor == KerxFlavor.KernOT ? R.U16(t, 0) : flavor == KerxFlavor.Kerx ? R.U16(t, 0) : R.U32(t, 0);
        uint minVersion = flavor switch
        {
            KerxFlavor.Kerx => 2u,
            KerxFlavor.KernOT => 0u,
            _ => 0x00010000u,
        };
        ReadTableHeader(t, flavor, out uint count, out int st);
        if (!(c.CheckRange(0, st) && version >= minVersion))
        {
            return false;
        }
        if (count > AatConst.MaxSubtables)
        {
            return false;
        }
        for (uint i = 0; i < count; i++)
        {
            var header = new Header(t, st, flavor);
            if (!c.CheckRange(st, header.Size))
            {
                return false;
            }
            c.SetObject(i < count - 1 ? st : -1, header.Length);
            if (!SanitizeSubtable(ref c, st, flavor))
            {
                return false;
            }
            c.ResetObject();
            st = After(st, header.Length);
        }
        uint majorVersion = flavor == KerxFlavor.KernAAT ? version >> 16 : version;
        if (majorVersion >= 3)
        {
            if (!c.CheckArray(st, count, 4))
            {
                return false;
            }
            long bytes = (numGlyphs + 7) / 8;
            for (uint i = 0; i < count; i++)
            {
                uint offset = R.U32(t, st + ((int)i * 4));
                if (offset is 0 or 0xFFFFFFFF)
                {
                    continue;
                }
                if (!c.CheckRange(st + ((int)i * 4), 4) || !c.CheckRange(st + (long)offset, bytes))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static bool SanitizeSubtable(ref AatSanitizer c, int st, KerxFlavor flavor)
    {
        ReadOnlySpan<byte> t = c.Data;
        var h = new Header(t, st, flavor);
        if (!(c.CheckRange(st, h.Size) && h.Length >= h.Size && c.CheckRange(st, h.Length)))
        {
            return false;
        }
        int u = HbUintSize(flavor);
        int body = st + h.Size;
        bool extended = Extended(flavor);
        switch (h.Type)
        {
            case 0:
                return c.CheckRange(body, 4 * u) && c.CheckArray(body + (4 * u), ReadHbUint(t, body, flavor), 6);
            case 1:
            {
                var machine = new StateTable(t, body, extended, extended ? 2 : 0);
                return c.CheckRange(st, h.Size + machine.HeaderSize + u) && machine.Sanitize(ref c, out _);
            }
            case 2:
            {
                if (!c.CheckRange(st, h.Size + (4 * u)))
                {
                    return false;
                }
                long left = st + (long)ReadHbUint(t, body + u, flavor);
                long right = st + (long)ReadHbUint(t, body + (2 * u), flavor);
                uint array = ReadHbUint(t, body + (3 * u), flavor);
                if (left > int.MaxValue || right > int.MaxValue)
                {
                    return false;
                }
                bool ok = extended
                    ? AatLookup.Sanitize(ref c, (int)left, 2) && AatLookup.Sanitize(ref c, (int)right, 2)
                    : AatClassTable.Sanitize(ref c, (int)left, 2) && AatClassTable.Sanitize(ref c, (int)right, 2);
                return ok && c.CheckRange(st, array);
            }
            case 3:
                if (flavor == KerxFlavor.Kerx)
                {
                    return true;
                }
                {
                    if (!c.CheckRange(st, h.Size + 6))
                    {
                        return false;
                    }
                    int glyphCount = R.U16(t, body);
                    int kernValueCount = R.U8(t, body + 2);
                    int leftClassCount = R.U8(t, body + 3);
                    int rightClassCount = R.U8(t, body + 4);
                    return c.CheckRange(body + 6, (kernValueCount * 2) + (glyphCount * 2) + (leftClassCount * rightClassCount));
                }
            case 4:
            {
                if (flavor != KerxFlavor.Kerx)
                {
                    return true;
                }
                var machine = new StateTable(t, body, true, 2);
                return c.CheckRange(st, h.Size + machine.HeaderSize + 4) && machine.Sanitize(ref c, out _);
            }
            case 6:
            {
                if (flavor != KerxFlavor.Kerx)
                {
                    return true;
                }
                if (!c.CheckRange(st, h.Size + 24))
                {
                    return false;
                }
                bool isLong = (R.U32(t, body) & 1) != 0;
                int valueSize = isLong ? 4 : 2;
                long row = st + (long)R.U32(t, body + 8);
                long column = st + (long)R.U32(t, body + 12);
                uint array = R.U32(t, body + 16);
                uint vector = R.U32(t, body + 20);
                if (row > int.MaxValue || column > int.MaxValue)
                {
                    return false;
                }
                return AatLookup.Sanitize(ref c, (int)row, valueSize, allowFormat10: true) &&
                    AatLookup.Sanitize(ref c, (int)column, valueSize, allowFormat10: true) &&
                    c.CheckRange(st, array) &&
                    (h.TupleCount == 0 || c.CheckRange(st, vector));
            }
            default:
                return true;
        }
    }

    /// <summary><c>kern::has_state_machine</c>.</summary>
    public static bool KernHasStateMachine(ReadOnlySpan<byte> t)
    {
        if (KernFlavor(t) is not KerxFlavor flavor)
        {
            return false;
        }
        ReadTableHeader(t, flavor, out uint count, out int st);
        for (uint i = 0; i < count; i++)
        {
            var h = new Header(t, st, flavor);
            if (h.Type == 1)
            {
                return true;
            }
            st = After(st, h.Length);
        }
        return false;
    }

    /// <summary><c>kern::has_cross_stream</c>.</summary>
    public static bool KernHasCrossStream(ReadOnlySpan<byte> t)
    {
        if (KernFlavor(t) is not KerxFlavor flavor)
        {
            return false;
        }
        ReadTableHeader(t, flavor, out uint count, out int st);
        for (uint i = 0; i < count; i++)
        {
            var h = new Header(t, st, flavor);
            if (h.CrossStream)
            {
                return true;
            }
            st = After(st, h.Length);
        }
        return false;
    }

    /// <summary><c>hb_ot_layout_kern</c> → <c>kern::apply</c>.</summary>
    public static void ApplyKern(ref AatApplyContext c, AatSubtableAccel[] accels)
    {
        if (KernFlavor(c.Table) is KerxFlavor flavor)
        {
            Apply(ref c, flavor, accels);
        }
    }

    /// <summary><c>kern::create_accelerator_data</c>.</summary>
    public static AatSubtableAccel[] CreateKernAccel(ReadOnlySpan<byte> t, uint numGlyphs) =>
        KernFlavor(t) is KerxFlavor flavor ? CreateAccel(t, flavor, numGlyphs) : [];

    /// <summary><c>KerxTable::create_accelerator_data</c> (<c>KerxSubTable::collect_glyphs</c> per subtable).</summary>
    public static AatSubtableAccel[] CreateAccel(ReadOnlySpan<byte> t, KerxFlavor flavor, uint numGlyphs)
    {
        if (t.IsEmpty)
        {
            return [];
        }
        ReadTableHeader(t, flavor, out uint count, out int st);
        var accels = new AatSubtableAccel[count];
        bool extended = Extended(flavor);
        int u = HbUintSize(flavor);
        for (uint i = 0; i < count; i++)
        {
            var a = new AatSubtableAccel();
            accels[i] = a;
            var h = new Header(t, st, flavor);
            int body = st + h.Size;
            switch (h.Type)
            {
                case 0:
                {
                    uint n = ReadHbUint(t, body, flavor);
                    int pairs = body + (4 * u);
                    for (uint p = 0; p < n; p++)
                    {
                        a.FirstSet.Add(R.U16(t, pairs + ((int)p * 6)));
                        a.SecondSet.Add(R.U16(t, pairs + ((int)p * 6) + 2));
                    }
                    break;
                }
                case 1:
                {
                    var machine = new StateTable(t, body, extended, extended ? 2 : 0);
                    var dc = new Format1Context(extended, body, 0, false, 0);
                    AatCollect.InitialGlyphs(t, machine, numGlyphs, a.FirstSet, dc);
                    a.SecondSetGates = AatCollect.SecondGlyphs(t, machine, numGlyphs, a.SecondSet, dc);
                    break;
                }
                case 2:
                {
                    int left = st + (int)Math.Min(ReadHbUint(t, body + u, flavor), int.MaxValue / 2);
                    int right = st + (int)Math.Min(ReadHbUint(t, body + (2 * u), flavor), int.MaxValue / 2);
                    if (extended)
                    {
                        AatCollect.LookupGlyphs(t, left, numGlyphs, a.FirstSet, default, filtered: false);
                        AatCollect.LookupGlyphs(t, right, numGlyphs, a.SecondSet, default, filtered: false);
                    }
                    else
                    {
                        AatCollect.ClassTableGlyphs(t, left, a.FirstSet, default, filtered: false, 2);
                        AatCollect.ClassTableGlyphs(t, right, a.SecondSet, default, filtered: false, 2);
                    }
                    break;
                }
                case 3:
                    if (!extended && R.U16(t, body) != 0 && numGlyphs > 0)
                    {
                        a.FirstSet.AddRange(0, numGlyphs - 1);
                        a.SecondSet.AddRange(0, numGlyphs - 1);
                    }
                    break;
                case 4:
                    if (extended)
                    {
                        var machine = new StateTable(t, body, true, 2);
                        var dc = new Format4Context(0, 0);
                        AatCollect.InitialGlyphs(t, machine, numGlyphs, a.FirstSet, dc);
                        a.SecondSetGates = AatCollect.SecondGlyphs(t, machine, numGlyphs, a.SecondSet, dc);
                    }
                    break;
                case 6:
                    if (extended)
                    {
                        bool isLong = (R.U32(t, body) & 1) != 0;
                        int row = st + (int)Math.Min(R.U32(t, body + 8), int.MaxValue / 2);
                        int column = st + (int)Math.Min(R.U32(t, body + 12), int.MaxValue / 2);
                        AatCollect.LookupGlyphs(t, row, numGlyphs, a.FirstSet, default, filtered: false, isLong ? 4 : 2);
                        AatCollect.LookupGlyphs(t, column, numGlyphs, a.SecondSet, default, filtered: false, isLong ? 4 : 2);
                    }
                    break;
                default:
                    break;
            }
            st = After(st, h.Length);
        }
        return accels;
    }

    /// <summary><c>KerxTable::apply</c>.</summary>
    public static bool Apply(ref AatApplyContext c, KerxFlavor flavor, AatSubtableAccel[] accels)
    {
        Buffer buffer = c.Buffer;
        buffer.UnsafeToConcat();
        ReadOnlySpan<byte> t = c.Table;
        bool ret = false;
        bool seenCrossStream = false;
        ReadTableHeader(t, flavor, out uint count, out int st);
        for (uint i = 0; i < count; i++)
        {
            var h = new Header(t, st, flavor);
            if (c.Plan.ApplyGpos && (IsMachineKern(flavor, h.Type) || h.CrossStream))
            {
                goto skip;
            }
            if (!Extended(flavor) && h.Variation)
            {
                goto skip;
            }
            if (buffer.Direction.IsHorizontal() != h.IsHorizontal)
            {
                goto skip;
            }
            AatSubtableAccel? accel = i < accels.Length ? accels[i] : null;
            c.FirstSet = accel?.FirstSet;
            c.ClassCache = accel?.ClassCache;
            c.SecondSet = accel?.SecondSet;
            c.SecondSetGates = accel?.SecondSetGates ?? false;
            if (!c.BufferIntersectsMachine())
            {
                if (buffer.Messaging)
                {
                    buffer.Message(c.Font, $"skipped subtable {i} because no glyph matches");
                }
                goto skip;
            }
            if (!c.BufferIntersectsSecond())
            {
                if (buffer.Messaging)
                {
                    buffer.Message(c.Font, $"skipped subtable {i} because no completer glyph matches");
                }
                goto skip;
            }
            bool reverse = h.Backwards != buffer.Direction.IsBackward();
            if (buffer.Messaging && !buffer.Message(c.Font, $"start subtable {i}"))
            {
                goto skip;
            }
            if (!seenCrossStream && h.CrossStream)
            {
                seenCrossStream = true;
                GlyphPosition[] pos = buffer.Pos;
                for (int j = 0; j < buffer.Len; j++)
                {
                    pos[j].AttachType = AttachType.Cursive;
                    pos[j].AttachChain = (short)(buffer.Direction.IsForward() ? -1 : +1);
                }
            }
            if (reverse != c.BufferIsReversed)
            {
                c.ReverseBuffer();
            }
            c.Sanitizer.SetObject(i < count - 1 ? st : -1, h.Length);
            ret |= ApplySubtable(ref c, st, flavor);
            c.Sanitizer.ResetObject();
            if (buffer.Messaging)
            {
                buffer.Message(c.Font, $"end subtable {i}");
            }
            if (!buffer.Successful)
            {
                break;
            }
        skip:
            st = After(st, h.Length);
        }
        if (c.BufferIsReversed)
        {
            c.ReverseBuffer();
        }
        if (seenCrossStream && (buffer.ScratchFlags & ScratchFlags.HasGposAttachment) != 0)
        {
            buffer.UnsafeToBreak();
        }
        return ret;
    }

    private static bool ApplySubtable(ref AatApplyContext c, int st, KerxFlavor flavor)
    {
        ReadOnlySpan<byte> t = c.Table;
        var h = new Header(t, st, flavor);
        int body = st + h.Size;
        bool extended = Extended(flavor);
        switch (h.Type)
        {
            case 0:
            {
                if (!c.Plan.RequestedKerning || h.Backwards)
                {
                    return false;
                }
                var driver = new Format0(st, body, flavor, h.TupleCount);
                KernMachine(ref c, ref driver, h.CrossStream);
                return true;
            }
            case 1:
            {
                if (!c.Plan.RequestedKerning && !h.CrossStream)
                {
                    return false;
                }
                var machine = new StateTable(t, body, extended, extended ? 2 : 0);
                uint kernAction = ReadHbUint(t, body + machine.HeaderSize, flavor);
                var dc = new Format1Context(extended, body, kernAction, h.CrossStream, h.TupleCount);
                StateTableDriver.Drive(machine, ref dc, ref c);
                return true;
            }
            case 2:
            {
                if (!c.Plan.RequestedKerning || h.Backwards)
                {
                    return false;
                }
                int u = HbUintSize(flavor);
                var driver = new Format2(st, flavor, h.TupleCount,
                    st + (int)Math.Min(ReadHbUint(t, body + u, flavor), int.MaxValue / 2),
                    st + (int)Math.Min(ReadHbUint(t, body + (2 * u), flavor), int.MaxValue / 2),
                    st + (long)ReadHbUint(t, body + (3 * u), flavor));
                KernMachine(ref c, ref driver, h.CrossStream);
                return true;
            }
            case 3:
            {
                if (flavor == KerxFlavor.Kerx)
                {
                    return false;
                }
                if (!c.Plan.RequestedKerning || h.Backwards)
                {
                    return false;
                }
                var driver = new Format3(body);
                KernMachine(ref c, ref driver, h.CrossStream);
                return true;
            }
            case 4:
            {
                if (flavor != KerxFlavor.Kerx)
                {
                    return false;
                }
                var machine = new StateTable(t, body, true, 2);
                uint flags = R.U32(t, body + machine.HeaderSize);
                var dc = new Format4Context(flags >> 30, body + (int)(flags & 0x00FFFFFF));
                StateTableDriver.Drive(machine, ref dc, ref c);
                return true;
            }
            case 6:
            {
                if (flavor != KerxFlavor.Kerx)
                {
                    return false;
                }
                if (!c.Plan.RequestedKerning || h.Backwards)
                {
                    return false;
                }
                var driver = new Format6(st, body, h.TupleCount);
                KernMachine(ref c, ref driver, h.CrossStream);
                return true;
            }
            default:
                return false;
        }
    }

    /// <summary><c>kerxTupleKern</c>.</summary>
    private static int TupleKern(ref AatApplyContext c, int value, uint tupleCount, long @base)
    {
        if (tupleCount == 0)
        {
            return value;
        }
        long pv = @base + (uint)value;
        if (!c.Sanitizer.CheckArray(pv, tupleCount, 2))
        {
            return 0;
        }
        return R.I16(c.Table, (int)pv);
    }

    /// <summary>The <c>get_kerning</c> of a pair-kerning subtable accelerator.</summary>
    private interface IKernDriver
    {
        int GetKerning(ref AatApplyContext c, uint left, uint right);
    }

    /// <summary><c>KerxSubTableFormat0</c>.</summary>
    private readonly struct Format0(int st, int body, KerxFlavor flavor, uint tupleCount) : IKernDriver
    {
        public int GetKerning(ref AatApplyContext c, uint left, uint right)
        {
            ReadOnlySpan<byte> t = c.Table;
            int u = HbUintSize(flavor);
            uint n = ReadHbUint(t, body, flavor);
            int pairs = body + (4 * u);
            long lo = 0, hi = (long)n - 1;
            uint key = (left << 16) | right;
            int v = 0;
            while (lo <= hi)
            {
                long mid = (lo + hi) >> 1;
                int p = (int)(pairs + (mid * 6));
                uint k = R.U32(t, p);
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
                    v = R.I16(t, p + 4);
                    break;
                }
            }
            return TupleKern(ref c, v, tupleCount, st);
        }
    }

    /// <summary><c>KerxSubTableFormat2</c> with its accelerator's left/right glyph-set gate.</summary>
    private readonly struct Format2(int st, KerxFlavor flavor, uint tupleCount, int leftClassTable, int rightClassTable, long array) : IKernDriver
    {
        public int GetKerning(ref AatApplyContext c, uint left, uint right)
        {
            ReadOnlySpan<byte> t = c.Table;
            uint numGlyphs = c.NumGlyphs;
            uint l, r;
            if (!c.FirstSet!.Has(left) || !c.SecondSet!.Has(right))
            {
                return 0;
            }
            if (flavor == KerxFlavor.Kerx)
            {
                l = AatLookup.GetClass(t, leftClassTable, left, numGlyphs, 0);
                r = AatLookup.GetClass(t, rightClassTable, right, numGlyphs, 0);
            }
            else
            {
                l = AatClassTable.GetClass(t, leftClassTable, left, 0, 2);
                r = AatClassTable.GetClass(t, rightClassTable, right, 0, 2);
            }
            long kernIdx = (long)l + r;
            kernIdx = flavor == KerxFlavor.Kerx ? kernIdx / 2 : MortMorx.OffsetToIndex(kernIdx, array - st, 2);
            long v = array + (kernIdx * 2);
            if (!c.Sanitizer.CheckRange(v, 2))
            {
                return 0;
            }
            return TupleKern(ref c, R.I16(t, (int)v), tupleCount, st);
        }
    }

    /// <summary><c>OT::KernSubTableFormat3</c>.</summary>
    private readonly struct Format3(int body) : IKernDriver
    {
        public int GetKerning(ref AatApplyContext c, uint left, uint right)
        {
            ReadOnlySpan<byte> t = c.Table;
            int glyphCount = R.U16(t, body);
            int kernValueCount = R.U8(t, body + 2);
            int leftClassCount = R.U8(t, body + 3);
            int rightClassCount = R.U8(t, body + 4);
            int kernValue = body + 6;
            int leftClass = kernValue + (kernValueCount * 2);
            int rightClass = leftClass + glyphCount;
            int kernIndex = rightClass + glyphCount;
            int leftC = left < glyphCount ? R.U8(t, leftClass + (int)left) : 0;
            int rightC = right < glyphCount ? R.U8(t, rightClass + (int)right) : 0;
            if (leftC >= leftClassCount || rightC >= rightClassCount)
            {
                return 0;
            }
            int i = (leftC * rightClassCount) + rightC;
            int idx = i < leftClassCount * rightClassCount ? R.U8(t, kernIndex + i) : 0;
            return idx < kernValueCount ? R.I16(t, kernValue + (idx * 2)) : 0;
        }
    }

    /// <summary><c>KerxSubTableFormat6</c> with its accelerator's row/column glyph-set gate.</summary>
    private readonly struct Format6(int st, int body, uint tupleCount) : IKernDriver
    {
        public int GetKerning(ref AatApplyContext c, uint left, uint right)
        {
            ReadOnlySpan<byte> t = c.Table;
            uint numGlyphs = c.NumGlyphs;
            bool isLong = (R.U32(t, body) & 1) != 0;
            int valueSize = isLong ? 4 : 2;
            int row = st + (int)Math.Min(R.U32(t, body + 8), int.MaxValue / 2);
            int column = st + (int)Math.Min(R.U32(t, body + 12), int.MaxValue / 2);
            long array = st + (long)R.U32(t, body + 16);
            long vector = st + (long)R.U32(t, body + 20);
            if (!c.FirstSet!.Has(left) || !c.SecondSet!.Has(right))
            {
                return 0;
            }
            uint l = AatLookup.GetValueOrNull(t, row, left, numGlyphs, valueSize);
            uint r = AatLookup.GetValueOrNull(t, column, right, numGlyphs, valueSize);
            uint offset = unchecked(l + r);
            if (isLong)
            {
                if (offset < l)
                {
                    return 0;
                }
                long v = array + ((long)offset * 4);
                if ((long)offset * 4 > uint.MaxValue || !c.Sanitizer.CheckRange(v, 4))
                {
                    return 0;
                }
                return TupleKern(ref c, R.I32(t, (int)v), tupleCount, vector);
            }
            else
            {
                long v = array + ((long)offset * 2);
                if (!c.Sanitizer.CheckRange(v, 2))
                {
                    return 0;
                }
                return TupleKern(ref c, R.I16(t, (int)v), tupleCount, vector);
            }
        }
    }

    /// <summary><c>hb_kern_machine_t::kern</c>.</summary>
    private static void KernMachine<TDriver>(ref AatApplyContext ac, ref TDriver driver, bool crossStream)
        where TDriver : struct, IKernDriver
    {
        Buffer buffer = ac.Buffer;
        Font font = ac.Font;
        uint kernMask = ac.Plan.KernMask;
        if (buffer.Messaging && !buffer.Message(font, "start kern"))
        {
            return;
        }
        buffer.UnsafeToConcat();
        ApplyContext c = ApplyContext.Rent(1, font, buffer, font.Face.Ot.Gpos);
        try
        {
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
                int kern = driver.GetKerning(ref ac, info[i].Codepoint, info[j].Codepoint);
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
        finally
        {
            ApplyContext.Return(c);
        }
        if (buffer.Messaging)
        {
            buffer.Message(font, "end kern");
        }
    }

    /// <summary><c>KerxSubTableFormat1::driver_context_t</c>.</summary>
    private struct Format1Context(bool extended, int machineBase, uint kernAction, bool crossStream, uint tupleCountField) : IAatDriverContext
    {
        private const ushort Push = 0x8000;
        private const int StackSize = 8;

        private Stack _stack;
        private int _depth;
        private int _stackPos;

        [System.Runtime.CompilerServices.InlineArray(StackSize)]
        private struct Stack
        {
            private int _e;
        }

        public readonly bool InPlace => true;

        public readonly bool IsActionInitiable(ReadOnlySpan<byte> t, int entry) => (StateTable.Flags(t, entry) & 0x8000) != 0;

        private readonly bool PerformsAction(ReadOnlySpan<byte> t, int entry) =>
            extended ? R.U16(t, entry + 4) != 0xFFFF : (StateTable.Flags(t, entry) & 0x3FFF) != 0;

        public readonly bool IsActionable(ReadOnlySpan<byte> t, int entry) => PerformsAction(t, entry);

        public void Transition(ref AatApplyContext c, in StateTable machine, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            ushort flags = StateTable.Flags(t, entry);
            if ((flags & Push) != 0)
            {
                if (extended)
                {
                    _stack[_stackPos] = buffer.Idx;
                    _stackPos = (_stackPos + 1) % StackSize;
                    _depth = Math.Min(_depth + 1, StackSize);
                }
                else if (_depth < StackSize)
                {
                    _stack[_depth++] = buffer.Idx;
                }
                else
                {
                    _depth = 0;
                }
            }
            if (PerformsAction(t, entry) && _depth != 0)
            {
                PerformAction(ref c, entry);
            }
        }

        private void PerformAction(ref AatApplyContext c, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            uint tupleCount = Math.Max(1u, tupleCountField);
            long kernIdx = extended ? R.U16(t, entry + 4) : StateTable.Flags(t, entry) & 0x3FFF;
            if (!extended)
            {
                kernIdx = MortMorx.OffsetToIndex(kernIdx, kernAction, 2);
            }
            long actions = machineBase + (long)kernAction + (kernIdx * 2);
            if (!extended && !c.Sanitizer.CheckArray(actions, _depth, tupleCount, 2))
            {
                _depth = 0;
                return;
            }
            uint kernMask = c.Plan.KernMask;
            int cursor = _stackPos;
            bool last = false;
            while (!last && _depth != 0)
            {
                if (extended)
                {
                    if (buffer.MaxOps-- <= 0)
                    {
                        buffer.Successful = false;
                        return;
                    }
                    if (!c.Sanitizer.CheckRange(actions, 2))
                    {
                        _depth = 0;
                        return;
                    }
                    if (R.I16(t, (int)actions) == -1)
                    {
                        break;
                    }
                    if (tupleCount > 1 && !c.Sanitizer.CheckArray(actions, 1, tupleCount, 2))
                    {
                        _depth = 0;
                        return;
                    }
                }
                int idx;
                if (extended)
                {
                    cursor = (cursor + StackSize - 1) % StackSize;
                    idx = _stack[cursor];
                }
                else
                {
                    idx = _stack[--_depth];
                }
                int v = R.I16(t, (int)actions);
                actions += tupleCount * 2;
                if (idx >= buffer.Len)
                {
                    continue;
                }
                if (extended)
                {
                    buffer.UnsafeToBreak(idx, buffer.Idx + 1);
                }
                if (!extended)
                {
                    last = (v & 1) != 0;
                    v &= ~1;
                }
                ref GlyphPosition o = ref buffer.Pos[idx];
                if (buffer.Direction.IsHorizontal())
                {
                    if (crossStream)
                    {
                        if (v == -0x8000)
                        {
                            o.AttachType = AttachType.None;
                            o.AttachChain = 0;
                            o.YOffset = 0;
                        }
                        else if (o.AttachType != 0)
                        {
                            o.YOffset = Buffer.SaturateAdd(o.YOffset, c.Font.EmScaleY(v));
                            buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
                        }
                    }
                    else if ((buffer.Info[idx].Mask & kernMask) != 0)
                    {
                        int scaled = c.Font.EmScaleX(v);
                        o.XAdvance = Buffer.SaturateAdd(o.XAdvance, scaled);
                        o.XOffset = Buffer.SaturateAdd(o.XOffset, scaled);
                    }
                }
                else
                {
                    if (crossStream)
                    {
                        if (v == -0x8000)
                        {
                            o.AttachType = AttachType.None;
                            o.AttachChain = 0;
                            o.XOffset = 0;
                        }
                        else if (o.AttachType != 0)
                        {
                            o.XOffset = Buffer.SaturateAdd(o.XOffset, c.Font.EmScaleX(v));
                            buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
                        }
                    }
                    else if ((buffer.Info[idx].Mask & kernMask) != 0)
                    {
                        int scaled = c.Font.EmScaleY(v);
                        o.YAdvance = Buffer.SaturateSub(o.YAdvance, scaled);
                        o.YOffset = Buffer.SaturateSub(o.YOffset, scaled);
                    }
                }
            }
        }
    }

    /// <summary><c>KerxSubTableFormat4::driver_context_t</c>.</summary>
    private struct Format4Context(uint actionType, int ankrData) : IAatDriverContext
    {
        private const ushort Mark = 0x8000;

        private bool _markSet;
        private int _mark;

        public readonly bool InPlace => true;

        public readonly bool IsActionInitiable(ReadOnlySpan<byte> t, int entry) => (StateTable.Flags(t, entry) & 0x8000) != 0;

        public readonly bool IsActionable(ReadOnlySpan<byte> t, int entry) => R.U16(t, entry + 4) != 0xFFFF;

        public void Transition(ref AatApplyContext c, in StateTable machine, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            if (_markSet && R.U16(t, entry + 4) != 0xFFFF && buffer.Idx < buffer.Len && !PerformAction(ref c, entry))
            {
                return;
            }
            if ((StateTable.Flags(t, entry) & Mark) != 0)
            {
                _markSet = true;
                _mark = buffer.Idx;
            }
        }

        private readonly bool PerformAction(ref AatApplyContext c, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            ref GlyphPosition o = ref buffer.CurPos();
            int attachChain = _mark - buffer.Idx;
            if (c.BufferIsReversed)
            {
                attachChain = -attachChain;
            }
            if (attachChain != (short)attachChain)
            {
                o.AttachChain = 0;
                return true;
            }
            int index = R.U16(t, entry + 4);
            switch (actionType)
            {
                case 0:
                {
                    long data = ankrData + ((long)index * 4);
                    if (!c.Sanitizer.CheckArray(data, 2, 2))
                    {
                        return false;
                    }
                    if ((buffer.MaxOps -= 2 * 256) <= 0)
                    {
                        return false;
                    }
                    uint markControlPoint = R.U16(t, (int)data);
                    uint currControlPoint = R.U16(t, (int)data + 2);
                    if (!c.Font.GetGlyphContourPointForOrigin(buffer.Info[_mark].Codepoint, markControlPoint, Direction.LeftToRight, out int markX, out int markY) ||
                        !c.Font.GetGlyphContourPointForOrigin(buffer.Cur().Codepoint, currControlPoint, Direction.LeftToRight, out int currX, out int currY))
                    {
                        return false;
                    }
                    o.XOffset = Buffer.SaturateSub(markX, currX);
                    o.YOffset = Buffer.SaturateSub(markY, currY);
                    break;
                }
                case 1:
                {
                    long data = ankrData + ((long)index * 4);
                    if (!c.Sanitizer.CheckArray(data, 2, 2))
                    {
                        return false;
                    }
                    uint markAnchorPoint = R.U16(t, (int)data);
                    uint currAnchorPoint = R.U16(t, (int)data + 2);
                    AnkrTable.GetAnchor(c.AnkrTable, buffer.Info[_mark].Codepoint, markAnchorPoint, c.NumGlyphs, out int markX, out int markY);
                    AnkrTable.GetAnchor(c.AnkrTable, buffer.Cur().Codepoint, currAnchorPoint, c.NumGlyphs, out int currX, out int currY);
                    o.XOffset = Buffer.SaturateSub(c.Font.EmScaleX(markX), c.Font.EmScaleX(currX));
                    o.YOffset = Buffer.SaturateSub(c.Font.EmScaleY(markY), c.Font.EmScaleY(currY));
                    break;
                }
                case 2:
                {
                    long data = ankrData + ((long)index * 8);
                    if (!c.Sanitizer.CheckArray(data, 4, 2))
                    {
                        return false;
                    }
                    int markX = R.I16(t, (int)data);
                    int markY = R.I16(t, (int)data + 2);
                    int currX = R.I16(t, (int)data + 4);
                    int currY = R.I16(t, (int)data + 6);
                    o.XOffset = Buffer.SaturateSub(c.Font.EmScaleX(markX), c.Font.EmScaleX(currX));
                    o.YOffset = Buffer.SaturateSub(c.Font.EmScaleY(markY), c.Font.EmScaleY(currY));
                    break;
                }
                default:
                    break;
            }
            int baseOffset = ApplyContext.ResolveCrossOffset(buffer, _mark, buffer.Direction, c.BufferIsReversed);
            if (buffer.Direction.IsHorizontal())
            {
                o.YOffset = Buffer.SaturateAdd(o.YOffset, baseOffset);
            }
            else
            {
                o.XOffset = Buffer.SaturateAdd(o.XOffset, baseOffset);
            }
            o.AttachType = AttachType.Mark;
            o.AttachChain = (short)attachChain;
            buffer.ScratchFlags |= ScratchFlags.HasGposAttachment;
            return true;
        }
    }
}
