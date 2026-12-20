// Port of hb-aat-layout-morx-table.hh: the morx (extended) and mort (obsolete) glyph metamorphosis
// tables: rearrangement, contextual, ligature, noncontextual and insertion subtables, chains and their
// feature flags.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Aat;

/// <summary><c>AAT::mortmorx&lt;T, Types&gt;</c> over a sanitized table blob.</summary>
internal readonly struct MortMorx
{
    public readonly ReadOnlyMemory<byte> Blob;
    public readonly bool Extended;
    private readonly AatSubtableAccel[]?[] _accels;
    private readonly uint _numGlyphs;

    public MortMorx(ReadOnlyMemory<byte> blob, bool extended, uint numGlyphs = 0)
    {
        Blob = blob;
        Extended = extended;
        _numGlyphs = numGlyphs;
        _accels = R.U16(blob.Span, 0) != 0 ? new AatSubtableAccel[]?[R.U32(blob.Span, 4)] : [];
    }

    /// <summary><c>accelerator_t::get_accel</c>: the subtable glyph sets of chain <paramref name="index"/>, built on first use.</summary>
    private AatSubtableAccel[]? GetAccel(uint index, int chain)
    {
        if (index >= _accels.Length)
        {
            return null;
        }
        AatSubtableAccel[]? accel = Volatile.Read(ref _accels[index]);
        if (accel is null)
        {
            accel = CreateChainAccel(Blob.Span, chain);
            accel = Interlocked.CompareExchange(ref _accels[index], accel, null) ?? accel;
        }
        return accel;
    }

    /// <summary><c>hb_aat_layout_chain_accelerator_t::create</c> / <c>Chain::accelerate</c>.</summary>
    private AatSubtableAccel[] CreateChainAccel(ReadOnlySpan<byte> t, int chain)
    {
        ReadChain(t, chain, out _, out _, out uint featureCount, out uint count);
        var accels = new AatSubtableAccel[count];
        int subtable = After(chain + ChainHeaderSize, (long)featureCount * 12);
        uint numGlyphs = _numGlyphs;
        for (uint i = 0; i < count; i++)
        {
            var a = new AatSubtableAccel();
            accels[i] = a;
            int body = subtable + SubtableHeaderSize;
            switch (ReadHbUint(t, subtable + HbUintSize) & 0xFF)
            {
                case 0:
                {
                    var machine = new StateTable(t, body, Extended, 0);
                    var dc = new RearrangementContext();
                    AatCollect.InitialGlyphs(t, machine, numGlyphs, a.FirstSet, dc);
                    a.SecondSetGates = AatCollect.SecondGlyphs(t, machine, numGlyphs, a.SecondSet, dc);
                    break;
                }
                case 1:
                {
                    var machine = new StateTable(t, body, Extended, 4);
                    var dc = new ContextualContext(Extended, body, 0);
                    AatCollect.InitialGlyphs(t, machine, numGlyphs, a.FirstSet, dc);
                    a.SecondSetGates = AatCollect.SecondGlyphs(t, machine, numGlyphs, a.SecondSet, dc);
                    break;
                }
                case 2:
                {
                    var machine = new StateTable(t, body, Extended, Extended ? 2 : 0);
                    var dc = new LigatureContext(Extended, body, 0, 0, 0);
                    AatCollect.InitialGlyphs(t, machine, numGlyphs, a.FirstSet, dc);
                    a.SecondSetGates = AatCollect.SecondGlyphs(t, machine, numGlyphs, a.SecondSet, dc);
                    break;
                }
                case 4:
                    AatCollect.LookupGlyphs(t, body, numGlyphs, a.FirstSet, default, filtered: false);
                    break;
                case 5:
                {
                    var machine = new StateTable(t, body, Extended, 4);
                    var dc = new InsertionContext(0);
                    AatCollect.InitialGlyphs(t, machine, numGlyphs, a.FirstSet, dc);
                    a.SecondSetGates = AatCollect.SecondGlyphs(t, machine, numGlyphs, a.SecondSet, dc);
                    break;
                }
                default:
                    break;
            }
            subtable = After(subtable, ReadHbUint(t, subtable));
        }
        return accels;
    }

    public bool HasData => R.U16(Blob.Span, 0) != 0;

    /// <summary>
    /// The language-tag feature settings of every chain, ascending and distinct
    /// (<c>accelerator_t::language_selectors</c>, from <c>Chain::collect_language_selectors</c>).
    /// </summary>
    public uint[] LanguageSelectors()
    {
        ReadOnlySpan<byte> t = Blob.Span;
        if (!HasData)
        {
            return [];
        }
        var selectors = new SortedSet<uint>();
        int chain = 8;
        uint count = ChainCount;
        for (uint i = 0; i < count; i++)
        {
            ReadChain(t, chain, out _, out uint length, out uint featureCount, out _);
            int features = chain + ChainHeaderSize;
            for (uint f = 0; f < featureCount; f++)
            {
                int feature = features + ((int)f * 12);
                uint setting = R.U16(t, feature + 2);
                if (R.U16(t, feature) == AatFeatureType.LanguageTagType && setting != 0)
                {
                    selectors.Add(setting);
                }
            }
            chain = After(chain, length);
        }
        return [.. selectors];
    }

    public int HbUintSize => Extended ? 4 : 2;

    public uint ChainCount => R.U32(Blob.Span, 4);

    private uint ReadHbUint(ReadOnlySpan<byte> t, int o) => Extended ? R.U32(t, o) : R.U16(t, o);

    private int ChainHeaderSize => 8 + (2 * HbUintSize);

    private int SubtableHeaderSize => (2 * HbUintSize) + 4;

    /// <summary>Reads a chain at <paramref name="chain"/>.</summary>
    private void ReadChain(ReadOnlySpan<byte> t, int chain, out uint defaultFlags, out uint length, out uint featureCount, out uint subtableCount)
    {
        defaultFlags = R.U32(t, chain);
        length = R.U32(t, chain + 4);
        featureCount = ReadHbUint(t, chain + 8);
        subtableCount = ReadHbUint(t, chain + 8 + HbUintSize);
    }

    private static int After(int o, long length) => (int)Math.Min(o + length, int.MaxValue);

    /// <summary><c>mortmorx::sanitize</c>.</summary>
    public static bool Sanitize(ReadOnlySpan<byte> t, bool extended, uint numGlyphs)
    {
        var c = new AatSanitizer(t, numGlyphs, applying: false);
        var table = new MortMorx(default, extended);
        if (!c.CheckRange(0, 2) || R.U16(t, 0) == 0 || !c.CheckRange(4, 4))
        {
            return false;
        }
        int version = R.U16(t, 0);
        uint count = R.U32(t, 4);
        int chain = 8;
        uint subtableCount = 0;
        for (uint i = 0; i < count; i++)
        {
            if (!table.SanitizeChain(ref c, chain, version))
            {
                return false;
            }
            table.ReadChain(t, chain, out _, out uint length, out _, out uint n);
            subtableCount += n;
            if (subtableCount > AatConst.MaxSubtables)
            {
                return false;
            }
            chain = After(chain, length);
        }
        return true;
    }

    private bool SanitizeChain(ref AatSanitizer c, int chain, int version)
    {
        ReadOnlySpan<byte> t = c.Data;
        if (!c.CheckRange(chain, 8))
        {
            return false;
        }
        uint length = R.U32(t, chain + 4);
        if (!(length >= ChainHeaderSize && c.CheckRange(chain, length)))
        {
            return false;
        }
        ReadChain(t, chain, out _, out _, out uint featureCount, out uint subtableCount);
        int features = chain + ChainHeaderSize;
        if (!c.CheckArray(features, featureCount, 12))
        {
            return false;
        }
        int subtable = After(features, (long)featureCount * 12);
        for (uint i = 0; i < subtableCount; i++)
        {
            if (!SanitizeSubtable(ref c, subtable))
            {
                return false;
            }
            subtable = After(subtable, ReadHbUint(t, subtable));
        }
        if (version >= 3)
        {
            // SubtableGlyphCoverage
            if (!c.CheckArray(subtable, subtableCount, 4))
            {
                return false;
            }
            long bytes = (c.NumGlyphs + 7) / 8;
            for (uint i = 0; i < subtableCount; i++)
            {
                uint offset = R.U32(t, subtable + ((int)i * 4));
                if (offset is 0 or 0xFFFFFFFF)
                {
                    continue;
                }
                if (!c.CheckRange(subtable + ((int)i * 4), 4) || !c.CheckRange(subtable + (long)offset, bytes))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private bool SanitizeSubtable(ref AatSanitizer c, int subtable)
    {
        ReadOnlySpan<byte> t = c.Data;
        if (!c.CheckRange(subtable, HbUintSize))
        {
            return false;
        }
        uint length = ReadHbUint(t, subtable);
        if (!(length >= SubtableHeaderSize && c.CheckRange(subtable, length)))
        {
            return false;
        }
        int body = subtable + SubtableHeaderSize;
        uint type = ReadHbUint(t, subtable + HbUintSize) & 0xFF;
        switch (type)
        {
            case 0: // Rearrangement
                return new StateTable(t, body, Extended, 0).Sanitize(ref c, out _);
            case 1: // Contextual
            {
                var machine = new StateTable(t, body, Extended, 4);
                if (!machine.Sanitize(ref c, out uint numEntries))
                {
                    return false;
                }
                int offsetField = body + machine.HeaderSize;
                if (!c.CheckRange(offsetField, HbUintSize))
                {
                    return false;
                }
                long subs = body + (long)ReadHbUint(t, offsetField);
                if (!Extended)
                {
                    return c.CheckRange(body, subs - body) && c.CheckRange(subs, 0);
                }
                uint numLookups = 0;
                for (uint i = 0; i < numEntries; i++)
                {
                    int e = machine.EntryTable + ((int)i * machine.EntrySize);
                    uint markIndex = R.U16(t, e + 4), currentIndex = R.U16(t, e + 6);
                    if (markIndex != 0xFFFF)
                    {
                        numLookups = Math.Max(numLookups, 1u + markIndex);
                    }
                    if (currentIndex != 0xFFFF)
                    {
                        numLookups = Math.Max(numLookups, 1u + currentIndex);
                    }
                }
                if (!c.CheckRange(body, subs - body) || !c.CheckArray(subs, numLookups, 4))
                {
                    return false;
                }
                for (uint i = 0; i < numLookups; i++)
                {
                    long lookup = subs + R.U32(t, (int)subs + ((int)i * 4));
                    if (!c.CheckRange(subs, lookup - subs) || lookup > int.MaxValue || !AatLookup.Sanitize(ref c, (int)lookup, 2))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 2: // Ligature
            {
                var machine = new StateTable(t, body, Extended, Extended ? 2 : 0);
                int fields = body + machine.HeaderSize;
                return c.CheckRange(body, machine.HeaderSize + (3 * HbUintSize)) && machine.Sanitize(ref c, out _) &&
                    ReadHbUint(t, fields) != 0 && ReadHbUint(t, fields + HbUintSize) != 0 && ReadHbUint(t, fields + (2 * HbUintSize)) != 0;
            }
            case 4: // Noncontextual
                return AatLookup.Sanitize(ref c, body, 2);
            case 5: // Insertion
            {
                var machine = new StateTable(t, body, Extended, 4);
                return c.CheckRange(body, machine.HeaderSize + HbUintSize) && machine.Sanitize(ref c, out _) &&
                    ReadHbUint(t, body + machine.HeaderSize) != 0;
            }
            default:
                return true;
        }
    }

    /// <summary><c>mortmorx::compile_flags</c>.</summary>
    public void CompileFlags(AatMapBuilder mapper, AatMap map)
    {
        ReadOnlySpan<byte> t = Blob.Span;
        int chain = 8;
        uint count = ChainCount;
        map.EnsureChains((int)count);
        for (uint i = 0; i < count; i++)
        {
            uint flags = CompileChainFlags(t, chain, mapper);
            List<AatRangeFlags> ranges = map.ChainFlags[(int)i];
            if (ranges.Count > 0 && ranges[^1].Flags == flags)
            {
                ranges[^1] = ranges[^1] with { ClusterLast = mapper.RangeLast };
            }
            else
            {
                mapper.Budget -= 16;
                ranges.Add(new AatRangeFlags(flags, mapper.RangeFirst, mapper.RangeLast));
            }
            ReadChain(t, chain, out _, out uint length, out _, out _);
            chain = After(chain, length);
        }
    }

    /// <summary><c>Chain::compile_flags</c>.</summary>
    private uint CompileChainFlags(ReadOnlySpan<byte> t, int chain, AatMapBuilder map)
    {
        ReadChain(t, chain, out uint flags, out _, out uint count, out _);
        map.Budget -= 1 + (long)count;
        int features = chain + ChainHeaderSize;
        for (uint i = 0; i < count; i++)
        {
            int feature = features + ((int)i * 12);
            uint type = R.U16(t, feature);
            uint setting = R.U16(t, feature + 2);
            uint enableFlags = R.U32(t, feature + 4);
            uint disableFlags = R.U32(t, feature + 8);
        retry:
            if (map.HasCurrentFeature(type, setting))
            {
                flags &= disableFlags;
                flags |= enableFlags;
            }
            else if (type == AatFeatureType.LetterCase && setting == AatFeatureSelector.SmallCaps)
            {
                type = AatFeatureType.LowerCase;
                setting = AatFeatureSelector.LowerCaseSmallCaps;
                goto retry;
            }
            else if (type == AatFeatureType.LanguageTagType && setting != 0 &&
                Ltag.MatchingPrefix(map.Face.Table(OtTags.T("ltag")), setting - 1, map.Props.Language) >= 0)
            {
                flags &= disableFlags;
                flags |= enableFlags;
            }
        }
        return flags;
    }

    /// <summary><c>mortmorx::apply</c>.</summary>
    public void Apply(ref AatApplyContext c, AatMap map)
    {
        if (!c.Buffer.Successful)
        {
            return;
        }
        c.Buffer.UnsafeToConcat();
        c.BufferGlyphs?.Setup(c.Buffer);
        ReadOnlySpan<byte> t = c.Table;
        int chain = 8;
        uint count = ChainCount;
        int lookupIndex = 0;
        for (uint i = 0; i < count; i++)
        {
            AatSubtableAccel[]? accel = GetAccel(i, chain);
            List<AatRangeFlags>? ranges = i < map.ChainFlags.Count ? map.ChainFlags[(int)i] : null;
            c.RangeFlags = ranges is null ? default : System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ranges);
            c.HasRangeFlags = ranges is not null;
            ApplyChain(ref c, chain, accel, ref lookupIndex);
            if (!c.Buffer.Successful)
            {
                return;
            }
            ReadChain(t, chain, out _, out uint length, out _, out _);
            chain = After(chain, length);
        }
    }

    /// <summary><c>Chain::apply</c>.</summary>
    private void ApplyChain(ref AatApplyContext c, int chain, AatSubtableAccel[]? accel, ref int lookupIndex)
    {
        ReadOnlySpan<byte> t = c.Table;
        ReadChain(t, chain, out _, out _, out uint featureCount, out uint count);
        int subtable = After(chain + ChainHeaderSize, (long)featureCount * 12);
        Buffer buffer = c.Buffer;
        for (uint i = 0; i < count; i++)
        {
            uint coverageField = ReadHbUint(t, subtable + HbUintSize);
            uint coverage = coverageField >> ((HbUintSize * 8) - 8);
            uint subtableFlags = R.U32(t, subtable + (2 * HbUintSize));
            bool any = false;
            foreach (AatRangeFlags r in c.RangeFlags)
            {
                if ((subtableFlags & r.Flags) != 0)
                {
                    any = true;
                    break;
                }
            }
            if (!any)
            {
                goto skip;
            }
            if ((coverage & 0x20) == 0 && buffer.Direction.IsVertical() != ((coverage & 0x80) != 0))
            {
                goto skip;
            }
            c.SubtableFlags = subtableFlags;
            AatSubtableAccel? sa = accel is not null && i < accel.Length ? accel[i] : null;
            c.FirstSet = sa?.FirstSet;
            c.ClassCache = sa?.ClassCache;
            c.SecondSet = sa?.SecondSet;
            c.SecondSetGates = sa?.SecondSetGates ?? false;
            if (!c.BufferIntersectsMachine())
            {
                if (buffer.Messaging)
                {
                    buffer.Message(c.Font, $"skipped chainsubtable {lookupIndex} because no glyph matches");
                }
                goto skip;
            }
            if (!c.BufferIntersectsSecond())
            {
                if (buffer.Messaging)
                {
                    buffer.Message(c.Font, $"skipped chainsubtable {lookupIndex} because no completer glyph matches");
                }
                goto skip;
            }
            bool reverse = (coverage & 0x10) != 0
                ? (coverage & 0x40) != 0
                : ((coverage & 0x40) != 0) != buffer.Direction.IsBackward();
            if (buffer.Messaging && !buffer.Message(c.Font, $"start chainsubtable {lookupIndex}"))
            {
                goto skip;
            }
            if (reverse != c.BufferIsReversed)
            {
                c.ReverseBuffer();
            }
            ApplySubtable(ref c, subtable, coverageField & 0xFF);
            if (buffer.Messaging)
            {
                buffer.Message(c.Font, $"end chainsubtable {lookupIndex}");
            }
            if (!buffer.Successful)
            {
                break;
            }
        skip:
            subtable = After(subtable, ReadHbUint(t, subtable));
            lookupIndex++;
        }
        if (c.BufferIsReversed)
        {
            c.ReverseBuffer();
        }
    }

    private void ApplySubtable(ref AatApplyContext c, int subtable, uint type)
    {
        ReadOnlySpan<byte> t = c.Table;
        int body = subtable + SubtableHeaderSize;
        switch (type)
        {
            case 0:
            {
                var machine = new StateTable(t, body, Extended, 0);
                var dc = new RearrangementContext();
                StateTableDriver.Drive(machine, ref dc, ref c);
                break;
            }
            case 1:
            {
                var machine = new StateTable(t, body, Extended, 4);
                var dc = new ContextualContext(Extended, body, body + (int)Math.Min(ReadHbUint(t, body + machine.HeaderSize), int.MaxValue / 2));
                StateTableDriver.Drive(machine, ref dc, ref c);
                break;
            }
            case 2:
            {
                var machine = new StateTable(t, body, Extended, Extended ? 2 : 0);
                int fields = body + machine.HeaderSize;
                var dc = new LigatureContext(Extended, body, ReadHbUint(t, fields), ReadHbUint(t, fields + HbUintSize), ReadHbUint(t, fields + (2 * HbUintSize)));
                StateTableDriver.Drive(machine, ref dc, ref c);
                break;
            }
            case 4:
                ApplyNoncontextual(ref c, body);
                break;
            case 5:
            {
                var machine = new StateTable(t, body, Extended, 4);
                var dc = new InsertionContext(body + (int)Math.Min(ReadHbUint(t, body + machine.HeaderSize), int.MaxValue / 2));
                StateTableDriver.Drive(machine, ref dc, ref c);
                break;
            }
            default:
                break;
        }
    }

    /// <summary><c>NoncontextualSubtable::apply</c>.</summary>
    private static void ApplyNoncontextual(ref AatApplyContext c, int lookup)
    {
        ReadOnlySpan<byte> t = c.Table;
        uint numGlyphs = c.NumGlyphs;
        GlyphInfo[] info = c.Buffer.Info;
        int count = c.Buffer.Len;
        int lastRange = c.HasRangeFlags && c.RangeFlags.Length > 1 ? 0 : -1;
        for (int i = 0; i < count; i++)
        {
            if (lastRange >= 0 && !c.RangeEnabled(ref lastRange, info[i].Cluster))
            {
                continue;
            }
            int replacement = AatLookup.GetValue(t, lookup, info[i].Codepoint, numGlyphs, 2);
            if (replacement >= 0)
            {
                c.ReplaceGlyphInplace(i, R.U16(t, replacement));
            }
        }
    }

    /// <summary><c>ObsoleteTypes::offsetToIndex</c> for an array of <paramref name="itemSize"/>-byte items at <paramref name="arrayOffset"/> from the base.</summary>
    internal static long OffsetToIndex(long offset, long arrayOffset, int itemSize)
    {
        long badIndex = int.MaxValue / itemSize;
        if (offset < arrayOffset)
        {
            return badIndex;
        }
        long index = (offset - arrayOffset) / itemSize;
        return index > badIndex ? badIndex : index;
    }

    /// <summary><c>RearrangementSubtable::driver_context_t</c>.</summary>
    private struct RearrangementContext : IAatDriverContext
    {
        private const ushort MarkFirst = 0x8000;
        private const ushort MarkLast = 0x2000;
        private const ushort Verb = 0x000F;

        private int _start;
        private int _end;

        public readonly bool InPlace => true;

        public readonly bool IsActionInitiable(ReadOnlySpan<byte> t, int entry) => (StateTable.Flags(t, entry) & 0x8000) != 0;

        public readonly bool IsActionable(ReadOnlySpan<byte> t, int entry) => (StateTable.Flags(t, entry) & Verb) != 0;

        public void Transition(ref AatApplyContext c, in StateTable machine, int entry)
        {
            Buffer buffer = c.Buffer;
            ushort flags = StateTable.Flags(c.Table, entry);
            if ((flags & MarkFirst) != 0)
            {
                _start = buffer.Idx;
            }
            if ((flags & MarkLast) != 0)
            {
                _end = Math.Min(buffer.Idx + 1, buffer.Len);
            }
            if ((flags & Verb) != 0 && _start < _end)
            {
                PerformAction(buffer, flags);
            }
        }

        private static ReadOnlySpan<byte> Map =>
        [
            0x00, 0x10, 0x01, 0x11, 0x20, 0x30, 0x02, 0x03, 0x12, 0x13, 0x21, 0x31, 0x22, 0x32, 0x23, 0x33,
        ];

        private readonly void PerformAction(Buffer buffer, ushort flags)
        {
            int m = Map[flags & Verb];
            int l = Math.Min(2, m >> 4);
            int r = Math.Min(2, m & 0x0F);
            bool reverseL = (m >> 4) == 3;
            bool reverseR = (m & 0x0F) == 3;
            int start = _start, end = _end;
            if (end - start >= l + r && end - start <= AatConst.MaxContextLength)
            {
                buffer.MergeClusters(start, Math.Min(buffer.Idx + 1, buffer.Len));
                buffer.MergeClusters(start, end);
                GlyphInfo[] info = buffer.Info;
                Span<GlyphInfo> buf = stackalloc GlyphInfo[4];
                info.AsSpan(start, l).CopyTo(buf);
                info.AsSpan(end - r, r).CopyTo(buf[2..]);
                if (l != r)
                {
                    Array.Copy(info, start + l, info, start + r, end - start - l - r);
                }
                buf.Slice(2, r).CopyTo(info.AsSpan(start, r));
                buf[..l].CopyTo(info.AsSpan(end - l, l));
                if (reverseL)
                {
                    (info[end - 1], info[end - 2]) = (info[end - 2], info[end - 1]);
                }
                if (reverseR)
                {
                    (info[start], info[start + 1]) = (info[start + 1], info[start]);
                }
            }
        }
    }

    /// <summary><c>ContextualSubtable::driver_context_t</c>.</summary>
    private struct ContextualContext(bool extended, int table, int subs) : IAatDriverContext
    {
        private const ushort SetMark = 0x8000;

        private bool _markSet;
        private int _mark;

        public readonly bool InPlace => true;

        public readonly bool IsActionInitiable(ReadOnlySpan<byte> t, int entry) => (StateTable.Flags(t, entry) & 0x8000) != 0;

        public readonly bool IsActionable(ReadOnlySpan<byte> t, int entry) =>
            extended
                ? R.U16(t, entry + 4) != 0xFFFF || R.U16(t, entry + 6) != 0xFFFF
                : R.U16(t, entry + 4) != 0 || R.U16(t, entry + 6) != 0;

        public void Transition(ref AatApplyContext c, in StateTable machine, int entry)
        {
            Buffer buffer = c.Buffer;
            if (buffer.Idx == buffer.Len && !_markSet)
            {
                return;
            }
            ReadOnlySpan<byte> t = c.Table;
            if (IsActionable(t, entry))
            {
                PerformAction(ref c, entry);
            }
            if ((StateTable.Flags(t, entry) & SetMark) != 0)
            {
                _markSet = true;
                _mark = buffer.Idx;
            }
        }

        private readonly int Replacement(ref AatApplyContext c, int index, uint glyph)
        {
            ReadOnlySpan<byte> t = c.Table;
            if (extended)
            {
                if (index == 0xFFFF)
                {
                    return -1;
                }
                long lookup = subs + (long)R.U32(t, subs + (index * 4));
                return lookup > int.MaxValue ? -1 : AatLookup.GetValue(t, (int)lookup, glyph, c.NumGlyphs, 2);
            }
            short offsetIndex = (short)index;
            if (offsetIndex == 0)
            {
                return -1;
            }
            long offset = offsetIndex + (long)glyph;
            long i = OffsetToIndex(2 * offset, subs - table, 2);
            long p = subs + (i * 2);
            if (!c.Sanitizer.CheckRange(p, 2) || R.U16(t, (int)p) == 0)
            {
                return -1;
            }
            return (int)p;
        }

        private void PerformAction(ref AatApplyContext c, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            if ((StateTable.Flags(t, entry) & AatConst.DontAdvance) != 0 && (buffer.MaxOps -= 64) <= 0)
            {
                buffer.Successful = false;
                return;
            }
            int markIndex = R.U16(t, entry + 4);
            int currentIndex = R.U16(t, entry + 6);
            int replacement = Replacement(ref c, markIndex, buffer.Info[_mark].Codepoint);
            if (replacement >= 0)
            {
                buffer.UnsafeToBreak(_mark, Math.Min(buffer.Idx + 1, buffer.Len));
                c.ReplaceGlyphInplace(_mark, R.U16(t, replacement));
            }
            int idx = Math.Min(buffer.Idx, buffer.Len - 1);
            replacement = Replacement(ref c, currentIndex, buffer.Info[idx].Codepoint);
            if (replacement >= 0)
            {
                c.ReplaceGlyphInplace(idx, R.U16(t, replacement));
            }
        }
    }

    /// <summary><c>LigatureSubtable::driver_context_t</c>.</summary>
    private struct LigatureContext(bool extended, int table, uint ligAction, uint component, uint ligature) : IAatDriverContext
    {
        private const ushort SetComponent = 0x8000;
        private const uint LigActionLast = 0x80000000;
        private const uint LigActionStore = 0x40000000;
        private const uint LigActionOffset = 0x3FFFFFFF;

        private int _matchLength;
        private MatchPositions _matchPositions;

        [System.Runtime.CompilerServices.InlineArray(AatConst.MaxContextLength)]
        private struct MatchPositions
        {
            private int _e;
        }

        public readonly bool InPlace => false;

        public readonly bool IsActionInitiable(ReadOnlySpan<byte> t, int entry) => (StateTable.Flags(t, entry) & 0x8000) != 0;

        private readonly bool PerformsAction(ReadOnlySpan<byte> t, int entry) =>
            extended ? (StateTable.Flags(t, entry) & 0x2000) != 0 : (StateTable.Flags(t, entry) & 0x3FFF) != 0;

        public readonly bool IsActionable(ReadOnlySpan<byte> t, int entry) => PerformsAction(t, entry);

        public void Transition(ref AatApplyContext c, in StateTable machine, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            if ((StateTable.Flags(t, entry) & SetComponent) != 0)
            {
                if (_matchLength != 0 && _matchPositions[(_matchLength - 1) % AatConst.MaxContextLength] == buffer.OutLen)
                {
                    _matchLength--;
                }
                _matchPositions[_matchLength++ % AatConst.MaxContextLength] = buffer.OutLen;
            }
            if (PerformsAction(t, entry))
            {
                PerformAction(ref c, entry);
            }
        }

        private void PerformAction(ref AatApplyContext c, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            int end = buffer.OutLen;
            if (_matchLength == 0)
            {
                return;
            }
            if (buffer.Idx >= buffer.Len)
            {
                return;
            }
            ushort flags = StateTable.Flags(t, entry);
            if ((flags & AatConst.DontAdvance) != 0 && (buffer.MaxOps -= 16) <= 0)
            {
                return;
            }
            int cursor = _matchLength;
            long actionIdx = extended ? R.U16(t, entry + 4) : flags & 0x3FFF;
            if (!extended)
            {
                actionIdx = OffsetToIndex(actionIdx, ligAction, 4);
            }
            long actionData = table + (long)ligAction + (actionIdx * 4);
            uint ligatureIdx = 0;
            uint action;
            do
            {
                if (cursor == 0)
                {
                    _matchLength = 0;
                    break;
                }
                if (!c.MoveTo(_matchPositions[--cursor % AatConst.MaxContextLength]))
                {
                    return;
                }
                if (!c.Sanitizer.CheckRange(actionData, 4))
                {
                    break;
                }
                action = R.U32(t, (int)actionData);
                uint uoffset = action & LigActionOffset;
                if ((uoffset & 0x20000000) != 0)
                {
                    uoffset |= 0xC0000000;
                }
                int offset = (int)uoffset;
                uint componentIdx = unchecked(buffer.Cur().Codepoint + (uint)offset);
                long componentIndex = extended ? componentIdx : OffsetToIndex(2L * componentIdx, component, 2);
                long componentData = table + (long)component + (componentIndex * 2);
                if (!c.Sanitizer.CheckRange(componentData, 2))
                {
                    break;
                }
                ligatureIdx = unchecked(ligatureIdx + R.U16(t, (int)componentData));
                if ((action & (LigActionStore | LigActionLast)) != 0)
                {
                    long ligIndex = extended ? ligatureIdx : OffsetToIndex(ligatureIdx, ligature, 2);
                    long ligatureData = table + (long)ligature + (ligIndex * 2);
                    if (!c.Sanitizer.CheckRange(ligatureData, 2))
                    {
                        break;
                    }
                    uint lig = R.U16(t, (int)ligatureData);
                    if (!c.ReplaceGlyph(lig))
                    {
                        return;
                    }
                    int ligEnd = _matchPositions[(_matchLength - 1) % AatConst.MaxContextLength] + 1;
                    while (_matchLength - 1 > cursor)
                    {
                        if (!c.MoveTo(_matchPositions[--_matchLength % AatConst.MaxContextLength]))
                        {
                            return;
                        }
                        if (!c.DeleteGlyph())
                        {
                            return;
                        }
                    }
                    if (!c.MoveTo(ligEnd))
                    {
                        return;
                    }
                    buffer.MergeOutClusters(_matchPositions[cursor % AatConst.MaxContextLength], buffer.OutLen);
                }
                actionData += 4;
            }
            while ((action & LigActionLast) == 0);
            c.MoveTo(end);
        }
    }

    /// <summary><c>InsertionSubtable::driver_context_t</c>.</summary>
    private struct InsertionContext(int insertionAction) : IAatDriverContext
    {
        private const ushort SetMark = 0x8000;
        private const ushort CurrentInsertBefore = 0x0800;
        private const ushort MarkedInsertBefore = 0x0400;
        private const ushort CurrentInsertCount = 0x3E0;
        private const ushort MarkedInsertCount = 0x001F;

        private int _mark;

        public readonly bool InPlace => false;

        public readonly bool IsActionInitiable(ReadOnlySpan<byte> t, int entry) => (StateTable.Flags(t, entry) & 0x8000) != 0;

        public readonly bool IsActionable(ReadOnlySpan<byte> t, int entry) =>
            (StateTable.Flags(t, entry) & (CurrentInsertCount | MarkedInsertCount)) != 0 &&
            (R.U16(t, entry + 4) != 0xFFFF || R.U16(t, entry + 6) != 0xFFFF);

        public void Transition(ref AatApplyContext c, in StateTable machine, int entry)
        {
            ReadOnlySpan<byte> t = c.Table;
            if (R.U16(t, entry + 6) != 0xFFFF || R.U16(t, entry + 4) != 0xFFFF)
            {
                PerformAction(ref c, entry);
            }
            else if ((StateTable.Flags(t, entry) & SetMark) != 0)
            {
                _mark = c.Buffer.OutLen;
            }
        }

        private void PerformAction(ref AatApplyContext c, int entry)
        {
            Buffer buffer = c.Buffer;
            ReadOnlySpan<byte> t = c.Table;
            ushort flags = StateTable.Flags(t, entry);
            int markLoc = buffer.OutLen;
            int markedInsertIndex = R.U16(t, entry + 6);
            if (markedInsertIndex != 0xFFFF)
            {
                int count = flags & MarkedInsertCount;
                if ((buffer.MaxOps -= count) <= 0)
                {
                    return;
                }
                int glyphs = insertionAction + (markedInsertIndex * 2);
                if (!c.Sanitizer.CheckArray(glyphs, count, 2))
                {
                    count = 0;
                }
                bool before = (flags & MarkedInsertBefore) != 0;
                int end = buffer.OutLen;
                if (!c.MoveTo(_mark))
                {
                    return;
                }
                if (buffer.Idx < buffer.Len && !before && !buffer.CopyGlyph())
                {
                    return;
                }
                if (!c.OutputGlyphs(count, glyphs))
                {
                    return;
                }
                if (buffer.Idx < buffer.Len && !before)
                {
                    buffer.SkipGlyph();
                }
                if (!c.MoveTo(end + count))
                {
                    return;
                }
                buffer.UnsafeToBreakFromOutBuffer(_mark, Math.Min(buffer.Idx + 1, buffer.Len));
            }
            if ((flags & SetMark) != 0)
            {
                _mark = markLoc;
            }
            int currentInsertIndex = R.U16(t, entry + 4);
            if (currentInsertIndex != 0xFFFF)
            {
                int count = (flags & CurrentInsertCount) >> 5;
                if ((buffer.MaxOps -= count) <= 0)
                {
                    return;
                }
                int glyphs = insertionAction + (currentInsertIndex * 2);
                if (!c.Sanitizer.CheckArray(glyphs, count, 2))
                {
                    count = 0;
                }
                bool before = (flags & CurrentInsertBefore) != 0;
                int end = buffer.OutLen;
                if (buffer.Idx < buffer.Len && !before && !buffer.CopyGlyph())
                {
                    return;
                }
                if (!c.OutputGlyphs(count, glyphs))
                {
                    return;
                }
                if (buffer.Idx < buffer.Len && !before)
                {
                    buffer.SkipGlyph();
                }
                c.MoveTo((flags & AatConst.DontAdvance) != 0 ? end : end + count);
            }
        }
    }
}
