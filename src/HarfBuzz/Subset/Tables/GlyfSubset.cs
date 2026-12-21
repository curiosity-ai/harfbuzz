// Port of the subsetting parts of OT/glyf/{glyf.hh, Glyph.hh, SimpleGlyph.hh, CompositeGlyph.hh,
// composite-iter.hh, SubsetGlyph.hh, glyf-helpers.hh, loca.hh}.
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Tables;

internal enum GlyfGlyphType : byte
{
    Empty,
    Simple,
    Composite,
}

/// <summary>A component record of a composite glyph (<c>CompositeGlyphRecord</c>): its offset in the glyph and size.</summary>
internal readonly record struct GlyfComponent(int Offset, int Size, ushort Flags, uint Gid)
{
    public const ushort Arg1And2AreWords = 0x0001;
    public const ushort ArgsAreXyValues = 0x0002;
    public const ushort WeHaveAScale = 0x0008;
    public const ushort MoreComponents = 0x0020;
    public const ushort WeHaveAnXAndYScale = 0x0040;
    public const ushort WeHaveATwoByTwo = 0x0080;
    public const ushort WeHaveInstructions = 0x0100;
    public const ushort UseMyMetrics = 0x0200;
    public const ushort OverlapCompound = 0x0400;
    public const ushort ScaledComponentOffset = 0x0800;
    public const ushort UnscaledComponentOffset = 0x1000;
    public const ushort GidIs24Bit = 0x2000;

    public static int GetSize(ushort flags, bool extended)
    {
        int size = 4;
        if (extended && (flags & GidIs24Bit) != 0) size += 1;
        size += (flags & Arg1And2AreWords) != 0 ? 4 : 2;
        if ((flags & WeHaveAScale) != 0) size += 2;
        else if ((flags & WeHaveAnXAndYScale) != 0) size += 4;
        else if ((flags & WeHaveATwoByTwo) != 0) size += 8;
        return size;
    }

    public bool HasMore => (Flags & MoreComponents) != 0;
    public bool HasInstructions => (Flags & WeHaveInstructions) != 0;
    public bool IsAnchored => (Flags & ArgsAreXyValues) == 0;
}

/// <summary><c>glyf_impl::Glyph</c> over a slice of glyf bytes.</summary>
internal readonly struct GlyfGlyph
{
    public readonly ReadOnlyMemory<byte> Bytes;
    public readonly uint Gid;
    public readonly GlyfGlyphType Type;
    public readonly bool Extended;

    public GlyfGlyph(ReadOnlyMemory<byte> bytes, uint gid, bool extended)
    {
        Bytes = bytes;
        Gid = gid;
        Extended = extended;
        // bytes.as<GlyphHeader> (): shorter than the 10-byte header is the Null header (no contours, EMPTY).
        short n = bytes.Length >= 10 ? R.I16(bytes.Span, 0) : (short)0;
        Type = n == 0 ? GlyfGlyphType.Empty : n > 0 ? GlyfGlyphType.Simple : GlyfGlyphType.Composite;
    }

    public int Length => Bytes.Length;

    public short NumberOfContours => Bytes.Length >= 10 ? R.I16(Bytes.Span, 0) : (short)0;

    /// <summary>The composite records (<c>get_composite_iterator</c>).</summary>
    public List<GlyfComponent> Components() => Type == GlyfGlyphType.Composite ? IterateComponents(Bytes.Span, 10, Extended) : [];

    public static List<GlyfComponent> IterateComponents(ReadOnlySpan<byte> glyph, int start, bool extended)
    {
        List<GlyfComponent> list = [];
        int p = start;
        while (true)
        {
            if (!R.Has(glyph, p, 4)) break;
            ushort flags = R.U16(glyph, p);
            int size = GlyfComponent.GetSize(flags, extended);
            if (!R.Has(glyph, p, size)) break;
            uint gid = extended && (flags & GlyfComponent.GidIs24Bit) != 0 ? R.U24(glyph, p + 2) : R.U16(glyph, p + 2);
            GlyfComponent c = new(p, size, flags, gid);
            list.Add(c);
            if (!c.HasMore) break;
            p += size;
        }
        return list;
    }

    private int InstructionLenOffset => 10 + (2 * NumberOfContours);

    private int SimpleLength(int instructionLen) => InstructionLenOffset + 2 + instructionLen;

    private bool HasInstructionsLength => InstructionLenOffset + 2 <= Bytes.Length;

    private int InstructionsLength
    {
        get
        {
            int off = InstructionLenOffset;
            if (off + 2 > Bytes.Length) return 0;
            int len = R.U16(Bytes.Span, off);
            if (SimpleLength(len) > Bytes.Length) return 0;
            return len;
        }
    }

    /// <summary><c>Glyph::trim_padding</c>.</summary>
    public ReadOnlyMemory<byte> TrimPadding()
    {
        if (Type != GlyfGlyphType.Simple) return Bytes;
        ReadOnlySpan<byte> b = Bytes.Span;
        int glyph = InstructionLenOffset;
        int glyphEnd = b.Length;
        if (glyph + 2 >= glyphEnd) return ReadOnlyMemory<byte>.Empty;
        uint numCoordinates = (uint)R.U16(b, glyph - 2) + 1;
        uint numInstructions = R.U16(b, glyph);
        glyph += 2 + (int)numInstructions;
        uint coordBytes = 0, coordsWithFlags = 0;
        while (glyph < glyphEnd)
        {
            byte flag = b[glyph];
            glyph++;
            uint repeat = 1;
            if ((flag & 0x08) != 0)
            {
                if (glyph >= glyphEnd) return ReadOnlyMemory<byte>.Empty;
                repeat = (uint)b[glyph] + 1;
                glyph++;
            }
            uint xBytes = 0, yBytes = 0;
            if ((flag & 0x02) != 0) xBytes = 1;
            else if ((flag & 0x10) == 0) xBytes = 2;
            if ((flag & 0x04) != 0) yBytes = 1;
            else if ((flag & 0x20) == 0) yBytes = 2;
            coordBytes += (xBytes + yBytes) * repeat;
            coordsWithFlags += repeat;
            if (coordsWithFlags >= numCoordinates) break;
        }
        if (coordsWithFlags != numCoordinates) return ReadOnlyMemory<byte>.Empty;
        long len = (long)b.Length + coordBytes - (glyphEnd - glyph);
        if (len > b.Length) len = b.Length; // sub_array clamps
        if (len < 0) len = 0;
        return Bytes[..(int)len];
    }

    /// <summary><c>Glyph::drop_hints_bytes</c>: the bytes to keep before and after the instructions.</summary>
    public void DropHintsBytes(out ReadOnlyMemory<byte> start, out ReadOnlyMemory<byte> end)
    {
        end = ReadOnlyMemory<byte>.Empty;
        switch (Type)
        {
            case GlyfGlyphType.Composite:
            {
                int instr = CompositeInstructionsLength();
                start = Bytes[..(Bytes.Length - instr)];
                return;
            }
            case GlyfGlyphType.Simple:
                SimpleDropHintsBytes(out start, out end);
                return;
            case GlyfGlyphType.Empty:
                start = Bytes;
                if (Bytes.Length >= 10 && HasInstructionsLength)
                    SimpleDropHintsBytes(out start, out end);
                return;
        }
        start = Bytes;
    }

    private void SimpleDropHintsBytes(out ReadOnlyMemory<byte> start, out ReadOnlyMemory<byte> end)
    {
        int instructionsLen = InstructionsLength;
        int glyphLength = SimpleLength(instructionsLen);
        start = SubArray(Bytes, 0, glyphLength - instructionsLen);
        end = SubArray(Bytes, glyphLength, Bytes.Length - glyphLength);
    }

    private static ReadOnlyMemory<byte> SubArray(ReadOnlyMemory<byte> b, int start, int count)
    {
        if (start < 0 || start > b.Length) return ReadOnlyMemory<byte>.Empty;
        count = Math.Max(0, Math.Min(count, b.Length - start));
        return b.Slice(start, count);
    }

    private int CompositeInstructionsLength()
    {
        List<GlyfComponent> comps = Components();
        if (comps.Count == 0) return 0;
        GlyfComponent last = comps[^1];
        int start = Bytes.Length, end = Bytes.Length;
        if (last.HasInstructions) start = last.Offset + last.Size;
        if (start > end) return 0;
        return end - start;
    }

    /// <summary><c>Glyph::drop_hints</c> on output bytes.</summary>
    public static void DropHints(Span<byte> glyph, GlyfGlyphType type, bool extended)
    {
        switch (type)
        {
            case GlyfGlyphType.Composite:
                foreach (GlyfComponent c in IterateComponents(glyph, 10, extended))
                {
                    ushort f = (ushort)(R.U16(glyph, c.Offset) & ~GlyfComponent.WeHaveInstructions);
                    glyph[c.Offset] = (byte)(f >> 8);
                    glyph[c.Offset + 1] = (byte)f;
                }
                return;
            case GlyfGlyphType.Simple:
            case GlyfGlyphType.Empty:
            {
                if (type == GlyfGlyphType.Empty && glyph.Length < 10) return;
                int off = 10 + (2 * R.I16(glyph, 0));
                if (off + 2 > glyph.Length) return;
                glyph[off] = 0;
                glyph[off + 1] = 0;
                return;
            }
        }
    }

    /// <summary><c>Glyph::set_overlaps_flag</c> on output bytes.</summary>
    public static void SetOverlapsFlag(Span<byte> glyph, GlyfGlyphType type)
    {
        switch (type)
        {
            case GlyfGlyphType.Composite:
                if (!R.Has(glyph, 10, 4)) return;
                glyph[10] |= (byte)(GlyfComponent.OverlapCompound >> 8);
                return;
            case GlyfGlyphType.Simple:
            {
                int n = R.I16(glyph, 0);
                if (n == 0) return;
                int off = 10 + (2 * n);
                int instr = 0;
                if (off + 2 <= glyph.Length)
                {
                    instr = R.U16(glyph, off);
                    if (off + 2 + instr > glyph.Length) instr = 0;
                }
                int flagsOffset = off + 2 + instr;
                if (flagsOffset + 1 > glyph.Length) return;
                glyph[flagsOffset] |= 0x40;
                return;
            }
            case GlyfGlyphType.Empty:
                return;
        }
    }
}

/// <summary><c>glyf_accelerator_t</c> (the parts the subsetter uses).</summary>
internal sealed class GlyfAccelerator
{
    private readonly ReadOnlyMemory<byte> _glyf, _loca;
    private readonly bool _short;
    public readonly bool Extended;
    public readonly uint NumGlyphs;

    public GlyfAccelerator(Face face)
    {
        ReadOnlySpan<byte> head = face.Head;
        int indexToLocFormat = R.I16(head, 50), glyphDataFormat = R.I16(head, 52);
        if (!HasValidGlyfFormat(face)) return;
        _short = indexToLocFormat == 0;
        ReadOnlyMemory<byte> bigGlyf = face.ReferenceTable(new Tag(OtTags.T("GLYF"))), bigLoca = face.ReferenceTable(new Tag(OtTags.T("LOCA")));
        Extended = bigGlyf.Length > 0 && bigLoca.Length > 0;
        if (Extended)
        {
            _glyf = bigGlyf;
            _loca = bigLoca;
        }
        else
        {
            _glyf = face.ReferenceTable(new Tag(OtTags.Glyf));
            _loca = face.ReferenceTable(new Tag(OtTags.Loca));
        }
        _ = glyphDataFormat;
        NumGlyphs = (uint)Math.Max(1, _loca.Length / (_short ? 2 : 4)) - 1;
        NumGlyphs = Math.Min(NumGlyphs, (uint)face.GlyphCount);
    }

    /// <summary><c>glyf::has_valid_glyf_format</c> (the Null head reads as format 0).</summary>
    public static bool HasValidGlyfFormat(Face face)
    {
        ReadOnlySpan<byte> head = face.Head;
        return (ushort)R.I16(head, 50) <= 1 && (ushort)R.I16(head, 52) <= 1;
    }

    public bool HasData => NumGlyphs != 0;

    public int TableLength => _glyf.Length;

    public GlyfGlyph GlyphForGid(uint gid, bool needsPaddingRemoval = false)
    {
        // Glyph (): an empty glyph whose gid is -1 (its phantom points use the metrics of no glyph, and
        // update_mtx finds no new gid for it).
        if (gid >= NumGlyphs) return new GlyfGlyph(ReadOnlyMemory<byte>.Empty, uint.MaxValue, Extended);
        ReadOnlySpan<byte> loca = _loca.Span;
        uint start, end;
        if (_short)
        {
            start = 2u * R.U16(loca, (int)gid * 2);
            end = 2u * R.U16(loca, ((int)gid + 1) * 2);
        }
        else
        {
            start = R.U32(loca, (int)gid * 4);
            end = R.U32(loca, ((int)gid + 1) * 4);
        }
        if (start > end || end > _glyf.Length) return new GlyfGlyph(ReadOnlyMemory<byte>.Empty, uint.MaxValue, Extended);
        GlyfGlyph glyph = new(_glyf.Slice((int)start, (int)(end - start)), gid, Extended);
        return needsPaddingRemoval ? new GlyfGlyph(glyph.TrimPadding(), gid, Extended) : glyph;
    }
}

/// <summary><c>glyf::subset</c>, <c>SubsetGlyph</c> and <c>_add_loca_and_head</c>.</summary>
internal static class GlyfSubset
{
    private sealed class SubsetGlyph
    {
        public uint OldGid;
        public GlyfGlyph Source;
        public ReadOnlyMemory<byte> DestStart;
        public ReadOnlyMemory<byte> DestEnd;

        public int Length => DestStart.Length + DestEnd.Length;
        public int Padding => Length % 2;
        public int PaddedSize => Length + Padding;
    }

    public static bool Subset(SubsetContext c)
    {
        SubsetPlan plan = c.Plan;
        GlyfAccelerator glyf = new(plan.Source);
        bool extended = glyf.Extended;
        if (extended != (c.TableTag == OtTags.T("GLYF"))) return false;
        if (!GlyfAccelerator.HasValidGlyfFormat(plan.Source)) return false;

        GlyfInstancer? instancer = null;
        if (plan.HasNormalizedCoords)
        {
            instancer = GlyfInstancer.Create(plan);
            if (instancer is null) return false;
        }

        List<SubsetGlyph> glyphs = new(plan.NewToOldGidList.Count);
        foreach ((uint newGid, uint oldGid) in plan.NewToOldGidList)
        {
            SubsetGlyph g = new() { OldGid = oldGid };
            if (oldGid == 0 && newGid == 0 && (plan.Flags & SubsetFlags.NotdefOutline) == 0 && !plan.HasNormalizedCoords)
                g.Source = new GlyfGlyph(ReadOnlyMemory<byte>.Empty, oldGid, extended);
            else
                g.Source = glyf.GlyphForGid(oldGid, true);

            if ((plan.Flags & SubsetFlags.NoHinting) != 0)
                g.Source.DropHintsBytes(out g.DestStart, out g.DestEnd);
            else
                g.DestStart = g.Source.Bytes;

            if (instancer is not null)
            {
                if (!instancer.CompileBytesWithDeltas(g.Source, ref g.DestStart, ref g.DestEnd, ref c.BudgetRemaining))
                    return false;
            }
            glyphs.Add(g);
        }
        if (instancer is not null && plan.HeadMaxpInfo.XMin > plan.HeadMaxpInfo.XMax)
        {
            plan.HeadMaxpInfo.XMin = plan.HeadMaxpInfo.XMax = 0;
            plan.HeadMaxpInfo.YMin = plan.HeadMaxpInfo.YMax = 0;
        }

        List<int> paddedOffsets = new(glyphs.Count);
        long maxOffset = 0;
        foreach (SubsetGlyph g in glyphs)
        {
            paddedOffsets.Add(g.PaddedSize);
            maxOffset += g.PaddedSize;
        }
        bool useShortLoca = false;
        if (!plan.ForceLongLoca) useShortLoca = maxOffset < 0x1FFFF;
        if (!useShortLoca)
        {
            paddedOffsets.Clear();
            foreach (SubsetGlyph g in glyphs) paddedOffsets.Add(g.Length);
        }

        Serializer s = c.Serializer;
        int initLen = s.Length;
        bool result = true;
        foreach (SubsetGlyph g in glyphs)
        {
            if (!SerializeGlyph(s, g, useShortLoca, plan))
            {
                result = false;
                break;
            }
        }
        if (result && initLen == s.Length) s.WriteU8(0);

        if (!s.CheckSuccess(AddLocaAndHead(c, paddedOffsets, useShortLoca, extended))) return false;
        return result;
    }

    private static bool SerializeGlyph(Serializer c, SubsetGlyph g, bool useShortLoca, SubsetPlan plan)
    {
        int destPos = c.Embed(g.DestStart.Span);
        int endPos = c.Embed(g.DestEnd.Span);
        if (destPos < 0 || endPos < 0) return false;
        int len = g.Length;
        int pad = useShortLoca ? g.Padding : 0;
        for (; pad > 0; pad--) c.WriteU8(0);
        if (len == 0) return true;

        bool extended = g.Source.Extended;
        Span<byte> dest = c.Span(destPos, len);
        short n = R.I16(dest, 0);
        GlyfGlyphType type = n == 0 ? GlyfGlyphType.Empty : n > 0 ? GlyfGlyphType.Simple : GlyfGlyphType.Composite;
        if (type == GlyfGlyphType.Composite)
        {
            foreach (GlyfComponent comp in GlyfGlyph.IterateComponents(dest, 10, extended))
            {
                if (!c.CheckSuccess(plan.NewGidForOldGid(comp.Gid, out uint newGid))) return false;
                if (extended && (comp.Flags & GlyfComponent.GidIs24Bit) != 0)
                {
                    dest[comp.Offset + 2] = (byte)(newGid >> 16);
                    dest[comp.Offset + 3] = (byte)(newGid >> 8);
                    dest[comp.Offset + 4] = (byte)newGid;
                }
                else
                {
                    dest[comp.Offset + 2] = (byte)(newGid >> 8);
                    dest[comp.Offset + 3] = (byte)newGid;
                }
            }
            if (extended) LowerGid24To16(dest);
        }

        if ((plan.Flags & SubsetFlags.NoHinting) != 0) GlyfGlyph.DropHints(dest, type, extended);
        if ((plan.Flags & SubsetFlags.SetOverlapsFlag) != 0) GlyfGlyph.SetOverlapsFlag(dest, type);
        return true;
    }

    /// <summary>The beyond-64K lowering of 24-bit component glyph ids to 16-bit ones, padding with ROFF.</summary>
    private static void LowerGid24To16(Span<byte> dest)
    {
        List<GlyfComponent> comps = GlyfGlyph.IterateComponents(dest, 10, true);
        if (comps.Count == 0) return;
        byte[] copy = dest.ToArray();
        int p = comps[0].Offset;
        int q = p;
        foreach (GlyfComponent rec in comps)
        {
            q += rec.Size;
            ushort flags = rec.Flags;
            ReadOnlySpan<byte> src = copy.AsSpan(rec.Offset, rec.Size);
            if ((flags & GlyfComponent.GidIs24Bit) != 0 && rec.Gid <= 0xFFFF)
            {
                ushort nf = (ushort)(flags & ~GlyfComponent.GidIs24Bit);
                dest[p] = (byte)(nf >> 8);
                dest[p + 1] = (byte)nf;
                dest[p + 2] = (byte)(rec.Gid >> 8);
                dest[p + 3] = (byte)rec.Gid;
                src[5..].CopyTo(dest[(p + 4)..]);
                p += rec.Size - 1;
            }
            else
            {
                src.CopyTo(dest[p..]);
                p += rec.Size;
            }
        }
        copy.AsSpan(q).CopyTo(dest[p..]);
        p += copy.Length - q;
        dest[p..].Fill(0x7A);
    }

    private static bool AddLocaAndHead(SubsetContext c, List<int> paddedOffsets, bool useShortLoca, bool extended)
    {
        SubsetPlan plan = c.Plan;
        uint numOffsets = plan.NumOutputGlyphs + 1;
        int entrySize = useShortLoca ? 2 : 4;
        byte[] loca = new byte[numOffsets * entrySize];
        int rightShift = useShortLoca ? 1 : 0;
        uint offset = 0, value = 0;
        int d = 0;
        void Put(uint v)
        {
            if (useShortLoca)
            {
                loca[d] = (byte)(v >> 8);
                loca[d + 1] = (byte)v;
            }
            else
            {
                loca[d] = (byte)(v >> 24);
                loca[d + 1] = (byte)(v >> 16);
                loca[d + 2] = (byte)(v >> 8);
                loca[d + 3] = (byte)v;
            }
            d += entrySize;
        }
        Put(0);
        uint last = 0;
        int k = 0;
        foreach ((uint gid, _) in plan.NewToOldGidList)
        {
            for (; last < gid; last++) Put(value);
            offset += (uint)paddedOffsets[k++];
            value = offset >> rightShift;
            Put(value);
            last++;
        }
        uint numGlyphs = numOffsets - 1;
        for (; last < numGlyphs; last++) Put(value);

        if (!plan.AddTable(extended ? OtTags.T("LOCA") : OtTags.Loca, loca)) return false;

        // _add_head_and_set_loca_version
        ReadOnlySpan<byte> srcHead = plan.Source.Head;
        if (srcHead.Length == 0) return false;
        byte[] head = srcHead.ToArray();
        head[50] = 0;
        head[51] = (byte)(useShortLoca ? 0 : 1);
        if (plan.HasNormalizedCoords)
        {
            HeadMaxpInfo info = plan.HeadMaxpInfo;
            PutI16(head, 36, info.XMin);
            PutI16(head, 38, info.YMin);
            PutI16(head, 40, info.XMax);
            PutI16(head, 42, info.YMax);
            uint flags = (uint)((head[16] << 8) | head[17]);
            if (info.AllXMinIsLsb) flags |= 1 << 1; else flags &= ~(1u << 1);
            head[16] = (byte)(flags >> 8);
            head[17] = (byte)flags;
        }
        return plan.AddTable(OtTags.Head, head);
    }

    internal static void PutI16(byte[] b, int o, int v)
    {
        b[o] = (byte)(v >> 8);
        b[o + 1] = (byte)v;
    }
}
