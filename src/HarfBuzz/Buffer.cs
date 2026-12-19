// Port of hb-buffer.hh / hb-buffer.cc / hb-buffer-serialize.cc (text format).
using System.Runtime.CompilerServices;
using System.Text;
using HarfBuzz.Unicode;

namespace HarfBuzz;

/// <summary>Glyph flags stored in the low bits of <see cref="GlyphInfo.Mask"/> (<c>hb_glyph_flags_t</c>).</summary>
[Flags]
public enum GlyphFlags : uint
{
    None = 0,
    UnsafeToBreak = 0x1,
    UnsafeToConcat = 0x2,
    SafeToInsertTatweel = 0x4,
    Defined = 0x7,
}

/// <summary><c>hb_buffer_flags_t</c>.</summary>
[Flags]
public enum BufferFlags : uint
{
    Default = 0,
    BeginningOfText = 0x1,
    EndOfText = 0x2,
    PreserveDefaultIgnorables = 0x4,
    RemoveDefaultIgnorables = 0x8,
    DoNotInsertDottedCircle = 0x10,
    Verify = 0x20,
    ProduceUnsafeToConcat = 0x40,
    ProduceSafeToInsertTatweel = 0x80,
    Defined = 0xFF,
}

/// <summary><c>hb_buffer_cluster_level_t</c>.</summary>
public enum ClusterLevel : byte
{
    MonotoneGraphemes = 0,
    MonotoneCharacters = 1,
    Characters = 2,
    Graphemes = 3,
}

/// <summary><c>hb_buffer_content_type_t</c>.</summary>
public enum ContentType : byte
{
    Invalid = 0,
    Unicode,
    Glyphs,
}

[Flags]
internal enum ScratchFlags : uint
{
    Default = 0,
    HasFractionSlash = 0x1,
    HasDefaultIgnorables = 0x2,
    HasSpaceFallback = 0x4,
    HasGposAttachment = 0x8,
    HasCgj = 0x10,
    HasBrokenSyllable = 0x20,
    HasVariationSelectorFallback = 0x40,
    HasContinuations = 0x80,
    Shaper0 = 0x01000000,
    Shaper1 = 0x02000000,
    Shaper2 = 0x04000000,
    Shaper3 = 0x08000000,
}

/// <summary>A glyph (or, before shaping, a character) in a <see cref="Buffer"/> (<c>hb_glyph_info_t</c>).</summary>
public struct GlyphInfo
{
    /// <summary>The Unicode code point before shaping, the glyph index after.</summary>
    public uint Codepoint;
    /// <summary>Feature masks during shaping; <see cref="GlyphFlags"/> after.</summary>
    public uint Mask;
    /// <summary>The index of the character the glyph came from (the value given when adding text).</summary>
    public uint Cluster;
    internal uint Var1;
    internal uint Var2;

    public readonly GlyphFlags Flags => (GlyphFlags)(Mask & (uint)GlyphFlags.Defined);

    // var1 / var2 unions (hb-ot-layout.hh, hb-ot-shape-normalize.hh, hb-ot-shaper.hh).
    internal ushort GlyphProps { readonly get => (ushort)Var1; set => Var1 = (Var1 & 0xFFFF0000u) | value; }
    internal byte LigProps { readonly get => (byte)(Var1 >> 16); set => Var1 = (Var1 & 0xFF00FFFFu) | ((uint)value << 16); }
    internal byte Syllable { readonly get => (byte)(Var1 >> 24); set => Var1 = (Var1 & 0x00FFFFFFu) | ((uint)value << 24); }
    internal uint NormalizerGlyphIndex { readonly get => Var1; set => Var1 = value; }
    internal ushort UnicodeProps { readonly get => (ushort)Var2; set => Var2 = (Var2 & 0xFFFF0000u) | value; }
    internal byte ShaperCategory { readonly get => (byte)(Var2 >> 16); set => Var2 = (Var2 & 0xFF00FFFFu) | ((uint)value << 16); }
    internal byte ShaperAuxiliary { readonly get => (byte)(Var2 >> 24); set => Var2 = (Var2 & 0x00FFFFFFu) | ((uint)value << 24); }
}

/// <summary>The position of a glyph, in font scale units (<c>hb_glyph_position_t</c>).</summary>
public struct GlyphPosition
{
    public int XAdvance;
    public int YAdvance;
    public int XOffset;
    public int YOffset;
    internal uint Var;

    internal short AttachChain { readonly get => (short)Var; set => Var = (Var & 0xFFFF0000u) | (ushort)value; }
    internal byte AttachType { readonly get => (byte)(Var >> 16); set => Var = (Var & 0xFF00FFFFu) | ((uint)value << 16); }
    internal int StchAdvance { readonly get => (int)Var; set => Var = (uint)value; }
}

/// <summary>Direction, script and language of a buffer (<c>hb_segment_properties_t</c>).</summary>
public record struct SegmentProperties(Direction Direction, Script Script, Language Language);

/// <summary><c>hb_buffer_serialize_flags_t</c>.</summary>
[Flags]
public enum SerializeFlags : uint
{
    Default = 0,
    NoClusters = 0x1,
    NoPositions = 0x2,
    NoGlyphNames = 0x4,
    GlyphExtents = 0x8,
    GlyphFlags = 0x10,
    NoAdvances = 0x20,
}

/// <summary>
/// Text to shape and, after shaping, glyphs and positions (<c>hb_buffer_t</c>). Storage is reused,
/// so a buffer cleared and refilled does not allocate in steady state. Not thread-safe.
/// </summary>
public sealed class Buffer
{
    public const uint DefaultReplacementCodepoint = 0xFFFD;
    private static readonly System.Buffers.SearchValues<char> s_nameDelimiters = System.Buffers.SearchValues.Create("\\]=@+,#|<");
    internal const int ContextLength = 5;
    private const int MaxLenFactor = 512;
    private const int MaxLenMin = 65536;
    private const int MaxLenDefault = 0x3FFFFFFF;
    private const int MaxOpsFactor = 65536;
    private const int MaxOpsMin = 524288;
    private const int MaxOpsDefault = 0x3FFFFFFF;

    public BufferFlags Flags { get; set; }
    public ClusterLevel ClusterLevel { get; set; }
    public uint ReplacementCodepoint { get; set; } = DefaultReplacementCodepoint;
    public uint InvisibleGlyph { get; set; }
    public uint NotFoundGlyph { get; set; }
    public uint NotFoundVariationSelectorGlyph { get; set; } = uint.MaxValue;
    internal ScratchFlags ScratchFlags;
    internal int MaxLen = MaxLenDefault;
    internal int MaxOps = MaxOpsDefault;

    /// <summary>
    /// Whether a syllabic shaper keeps syllables in <see cref="GlyphInfo.Syllable"/> (HarfBuzz's allocated
    /// <c>syllable</c> var); while it does, lookups cannot borrow the byte for their class cache.
    /// </summary>
    internal bool SyllableAllocated;

    public ContentType ContentType { get; set; }
    private SegmentProperties _props;
    internal bool Successful = true;
    internal bool HaveOutput;
    internal bool HavePositions;
    internal int Idx;
    internal int Len;
    internal int OutLen;
    internal GlyphInfo[] Info = new GlyphInfo[32];
    internal GlyphInfo[] OutInfo;
    internal GlyphPosition[] Pos = new GlyphPosition[32];
    private GlyphInfo[] _spare = new GlyphInfo[32];

    internal readonly uint[][] Context = [new uint[ContextLength], new uint[ContextLength]];
    internal readonly int[] ContextLen = new int[2];

    internal byte Serial;
    internal uint RandomState = 1;
    internal SetDigest Digest;

    public Buffer()
    {
        OutInfo = Info;
        Reset();
    }

    public Direction Direction { get => _props.Direction; set => _props.Direction = value.IsValid() ? value : Direction.Invalid; }
    public Script Script { get => _props.Script; set => _props.Script = value; }
    public Language Language { get => _props.Language; set => _props.Language = value; }
    public SegmentProperties SegmentProperties { get => _props; set => _props = value; }

    public int Length => Len;

    /// <summary>
    /// <c>hb_buffer_set_message_func</c>: called with progress messages while shaping ("start lookup
    /// 3 feature 'liga'", ...). Return false to skip the step a "start" message announces.
    /// </summary>
    public Func<Buffer, Font, string, bool>? MessageFunc { get; set; }

    internal bool Messaging => MessageFunc is not null;

    internal bool Message(Font font, string message) => MessageFunc?.Invoke(this, font, message) ?? true;

    /// <summary>False after an allocation or operation limit was hit.</summary>
    public bool Ok => Successful;

    public Span<GlyphInfo> GlyphInfos => Info.AsSpan(0, Len);

    /// <summary>Glyph positions; valid after shaping.</summary>
    public Span<GlyphPosition> GlyphPositions
    {
        get
        {
            if (!HavePositions)
            {
                ClearPositions();
            }
            return Pos.AsSpan(0, Len);
        }
    }

    internal bool OutIsInfo => ReferenceEquals(OutInfo, Info);

    // ---- Lifecycle.

    public void Reset()
    {
        Flags = BufferFlags.Default;
        ClusterLevel = ClusterLevel.MonotoneGraphemes;
        ReplacementCodepoint = DefaultReplacementCodepoint;
        InvisibleGlyph = 0;
        NotFoundGlyph = 0;
        NotFoundVariationSelectorGlyph = uint.MaxValue;
        ClearContents();
    }

    public void ClearContents()
    {
        ContentType = ContentType.Invalid;
        _props = default;
        Successful = true;
        HaveOutput = false;
        HavePositions = false;
        Idx = 0;
        Len = 0;
        OutLen = 0;
        OutInfo = Info;
        Array.Clear(Context[0]);
        Array.Clear(Context[1]);
        ContextLen[0] = ContextLen[1] = 0;
        Serial = 0;
        RandomState = 1;
        ScratchFlags = ScratchFlags.Default;
    }

    /// <summary>Copies settings (flags, cluster level, replacement glyphs) from <paramref name="src"/>.</summary>
    public void Similar(Buffer src)
    {
        Flags = src.Flags;
        ClusterLevel = src.ClusterLevel;
        ReplacementCodepoint = src.ReplacementCodepoint;
        InvisibleGlyph = src.InvisibleGlyph;
        NotFoundGlyph = src.NotFoundGlyph;
        NotFoundVariationSelectorGlyph = src.NotFoundVariationSelectorGlyph;
    }

    internal void Enter()
    {
        Serial = 0;
        ScratchFlags = ScratchFlags.Default;
        long mul = (long)Len * MaxLenFactor;
        MaxLen = mul > MaxLenDefault ? MaxLenDefault : Math.Max((int)mul, MaxLenMin);
        MaxOps = (int)Math.Clamp((long)Len * MaxOpsFactor, MaxOpsMin, MaxOpsDefault);
    }

    internal void Leave()
    {
        MaxLen = MaxLenDefault;
        MaxOps = MaxOpsDefault;
        Serial = 0;
    }

    internal byte NextSerial()
    {
        Serial++;
        if (Serial == 0)
        {
            Serial++;
        }
        return Serial;
    }

    // ---- Storage. HarfBuzz keeps a separate out-buffer in the position array; here it is a spare array.

    internal bool Ensure(int size) => size == 0 || size < Info.Length || Enlarge(size);

    private bool Enlarge(int size)
    {
        if (size > MaxLen)
        {
            Successful = false;
            return false;
        }
        if (!Successful)
        {
            return false;
        }
        long newAllocated = Info.Length;
        while (size >= newAllocated)
        {
            newAllocated += (newAllocated >> 1) + 32;
        }
        if (newAllocated > int.MaxValue / 64)
        {
            Successful = false;
            return false;
        }
        bool separate = !OutIsInfo;
        Array.Resize(ref Info, (int)newAllocated);
        Array.Resize(ref Pos, (int)newAllocated);
        if (separate)
        {
            Array.Resize(ref OutInfo, (int)newAllocated);
            _spare = new GlyphInfo[newAllocated];
        }
        else
        {
            OutInfo = Info;
            _spare = new GlyphInfo[newAllocated];
        }
        return true;
    }

    internal bool MakeRoomFor(int numIn, int numOut)
    {
        if (!Ensure(OutLen + numOut))
        {
            return false;
        }
        if (OutIsInfo && OutLen + numOut > Idx + numIn)
        {
            if (_spare.Length < Info.Length)
            {
                _spare = new GlyphInfo[Info.Length];
            }
            Array.Copy(Info, _spare, OutLen);
            OutInfo = _spare;
        }
        return true;
    }

    internal bool ShiftForward(int count)
    {
        if (!Ensure(Len + count))
        {
            return false;
        }
        MaxOps -= Len - Idx;
        if (MaxOps < 0)
        {
            Successful = false;
            return false;
        }
        Array.Copy(Info, Idx, Info, Idx + count, Len - Idx);
        if (Idx + count > Len)
        {
            Array.Clear(Info, Len, Idx + count - Len);
        }
        Len += count;
        Idx += count;
        return true;
    }

    internal bool Resize(int length)
    {
        if (!Ensure(length))
        {
            return false;
        }
        Len = length;
        return true;
    }

    // ---- Cursor.

    internal ref GlyphInfo Cur(int i = 0) => ref Info[Idx + i];

    internal ref GlyphPosition CurPos(int i = 0) => ref Pos[Idx + i];

    internal ref GlyphInfo Prev() => ref OutInfo[OutLen > 0 ? OutLen - 1 : 0];

    internal int BacktrackLen => HaveOutput ? OutLen : Idx;

    internal int LookaheadLen => Len - Idx;

    internal void ClearOutput()
    {
        HaveOutput = true;
        HavePositions = false;
        Idx = 0;
        OutLen = 0;
        OutInfo = Info;
    }

    internal void ClearPositions()
    {
        HaveOutput = false;
        HavePositions = true;
        OutLen = 0;
        OutInfo = Info;
        Array.Clear(Pos, 0, Len);
    }

    internal bool Sync()
    {
        bool ret = false;
        if (!Successful || !NextGlyphs(Len - Idx))
        {
            goto reset;
        }
        if (!OutIsInfo)
        {
            _spare = Info;
            Info = OutInfo;
        }
        Len = OutLen;
        ret = true;
    reset:
        HaveOutput = false;
        OutLen = 0;
        OutInfo = Info;
        Idx = 0;
        return ret;
    }

    internal int SyncSoFar()
    {
        bool hadOutput = HaveOutput;
        int outI = OutLen;
        int i = Idx;
        int oldIdx = Idx;
        Idx = Sync() ? outI : i;
        if (hadOutput)
        {
            HaveOutput = true;
            OutLen = Idx;
        }
        return Idx - oldIdx;
    }

    internal bool MoveTo(int i)
    {
        if (!HaveOutput)
        {
            Idx = i;
            return true;
        }
        if (!Successful)
        {
            return false;
        }
        if (OutLen < i)
        {
            int count = i - OutLen;
            if (!MakeRoomFor(count, count))
            {
                return false;
            }
            MaxOps -= count;
            if (MaxOps < 0)
            {
                Successful = false;
                return false;
            }
            Array.Copy(Info, Idx, OutInfo, OutLen, count);
            Idx += count;
            OutLen += count;
        }
        else if (OutLen > i)
        {
            int count = OutLen - i;
            if (Idx < count && !ShiftForward(count - Idx))
            {
                return false;
            }
            MaxOps -= count;
            if (MaxOps < 0)
            {
                Successful = false;
                return false;
            }
            Idx -= count;
            OutLen -= count;
            Array.Copy(OutInfo, OutLen, Info, Idx, count);
        }
        return true;
    }

    internal bool ReplaceGlyphs(int numIn, int numOut, ReadOnlySpan<uint> glyphData)
    {
        if (!MakeRoomFor(numIn, numOut))
        {
            return false;
        }
        MergeClusters(Idx, Idx + numIn);
        GlyphInfo orig = Idx < Len ? Cur() : Prev();
        for (int i = 0; i < numOut; i++)
        {
            ref GlyphInfo p = ref OutInfo[OutLen + i];
            p = orig;
            p.Codepoint = glyphData[i];
        }
        Idx += numIn;
        OutLen += numOut;
        return true;
    }

    internal bool ReplaceGlyph(uint glyphIndex)
    {
        ReadOnlySpan<uint> g = [glyphIndex];
        return ReplaceGlyphs(1, 1, g);
    }

    internal bool OutputGlyph(uint glyphIndex)
    {
        ReadOnlySpan<uint> g = [glyphIndex];
        return ReplaceGlyphs(0, 1, g);
    }

    internal bool OutputInfo(GlyphInfo info)
    {
        if (!MakeRoomFor(0, 1))
        {
            return false;
        }
        OutInfo[OutLen] = info;
        OutLen++;
        return true;
    }

    internal bool CopyGlyph() => OutputInfo(Cur());

    internal bool NextGlyph()
    {
        if (HaveOutput)
        {
            if (!OutIsInfo || OutLen != Idx)
            {
                if (!Ensure(OutLen + 1))
                {
                    return false;
                }
                OutInfo[OutLen] = Info[Idx];
            }
            OutLen++;
        }
        Idx++;
        return true;
    }

    internal bool NextGlyphs(int n)
    {
        if (HaveOutput)
        {
            if (!OutIsInfo || OutLen != Idx)
            {
                if (!Ensure(OutLen + n))
                {
                    return false;
                }
                Array.Copy(Info, Idx, OutInfo, OutLen, n);
            }
            OutLen += n;
        }
        Idx += n;
        return true;
    }

    internal void SkipGlyph() => Idx++;

    internal void AddMasks(uint mask)
    {
        for (int j = 0; j < Len; j++)
        {
            Info[j].Mask |= mask;
        }
    }

    // ---- Adding text.

    /// <summary>Adds one code point (or glyph) with the given cluster value (<c>hb_buffer_add</c>).</summary>
    public void Add(uint codepoint, uint cluster)
    {
        if (!Ensure(Len + 1))
        {
            return;
        }
        Info[Len] = new GlyphInfo { Codepoint = codepoint, Cluster = cluster };
        if (HavePositions)
        {
            Pos[Len] = default;
        }
        Len++;
    }

    internal void AddInfo(in GlyphInfo info)
    {
        if (!Ensure(Len + 1))
        {
            return;
        }
        Info[Len] = info;
        Len++;
    }

    /// <summary>
    /// Adds <paramref name="itemLength"/> UTF-16 code units of <paramref name="text"/> starting at
    /// <paramref name="itemOffset"/>; the text around the item becomes pre/post context. Clusters are
    /// UTF-16 indices into <paramref name="text"/> (<c>hb_buffer_add_utf16</c>).
    /// </summary>
    public void AddUtf16(ReadOnlySpan<char> text, int itemOffset = 0, int itemLength = -1)
    {
        if (itemLength == -1)
        {
            itemLength = text.Length - itemOffset;
        }
        itemOffset = Math.Clamp(itemOffset, 0, text.Length);
        itemLength = Math.Clamp(itemLength, 0, text.Length - itemOffset);
        if (!Ensure(Len + (itemLength / 2)))
        {
            return;
        }
        uint replacement = ReplacementCodepoint;
        if (Len == 0 && itemOffset > 0)
        {
            ContextLen[0] = 0;
            int prev = itemOffset;
            while (prev > 0 && ContextLen[0] < ContextLength)
            {
                uint u;
                char c = text[prev - 1];
                if (char.IsLowSurrogate(c) && prev >= 2 && char.IsHighSurrogate(text[prev - 2]))
                {
                    u = (uint)char.ConvertToUtf32(text[prev - 2], c);
                    prev -= 2;
                }
                else
                {
                    u = char.IsSurrogate(c) ? replacement : c;
                    prev--;
                }
                Context[0][ContextLen[0]++] = u;
            }
        }
        int next = itemOffset;
        int end = itemOffset + itemLength;
        while (next < end)
        {
            int start = next;
            uint u = NextUtf16(text, ref next, end, replacement);
            if (!Ensure(Len + 1))
            {
                break;
            }
            Info[Len] = new GlyphInfo { Codepoint = u, Cluster = (uint)start };
            if (HavePositions)
            {
                Pos[Len] = default;
            }
            Len++;
        }
        ContextLen[1] = 0;
        end = text.Length;
        while (next < end && ContextLen[1] < ContextLength)
        {
            Context[1][ContextLen[1]++] = NextUtf16(text, ref next, end, replacement);
        }
        ContentType = ContentType.Unicode;
    }

    private static uint NextUtf16(ReadOnlySpan<char> text, ref int i, int end, uint replacement)
    {
        char c = text[i++];
        if (char.IsHighSurrogate(c))
        {
            if (i < end && char.IsLowSurrogate(text[i]))
            {
                return (uint)char.ConvertToUtf32(c, text[i++]);
            }
            return replacement;
        }
        return char.IsLowSurrogate(c) ? replacement : c;
    }

    /// <summary>Adds code points; clusters are indices into <paramref name="text"/> (<c>hb_buffer_add_codepoints</c>).</summary>
    public void AddCodepoints(ReadOnlySpan<uint> text, int itemOffset = 0, int itemLength = -1) => AddUtf32Core(text, itemOffset, itemLength, validate: false);

    /// <summary>Adds UTF-32 text, replacing invalid code points (<c>hb_buffer_add_utf32</c>).</summary>
    public void AddUtf32(ReadOnlySpan<uint> text, int itemOffset = 0, int itemLength = -1) => AddUtf32Core(text, itemOffset, itemLength, validate: true);

    private void AddUtf32Core(ReadOnlySpan<uint> text, int itemOffset, int itemLength, bool validate)
    {
        if (itemLength == -1)
        {
            itemLength = text.Length - itemOffset;
        }
        itemOffset = Math.Clamp(itemOffset, 0, text.Length);
        itemLength = Math.Clamp(itemLength, 0, text.Length - itemOffset);
        if (!Ensure(Len + itemLength))
        {
            return;
        }
        uint r = ReplacementCodepoint;
        if (Len == 0 && itemOffset > 0)
        {
            ContextLen[0] = 0;
            for (int p = itemOffset; p > 0 && ContextLen[0] < ContextLength; p--)
            {
                Context[0][ContextLen[0]++] = Valid(text[p - 1], validate, r);
            }
        }
        for (int i = itemOffset; i < itemOffset + itemLength; i++)
        {
            Add(Valid(text[i], validate, r), (uint)i);
        }
        ContextLen[1] = 0;
        for (int i = itemOffset + itemLength; i < text.Length && ContextLen[1] < ContextLength; i++)
        {
            Context[1][ContextLen[1]++] = Valid(text[i], validate, r);
        }
        ContentType = ContentType.Unicode;
    }

    private static uint Valid(uint u, bool validate, uint replacement) =>
        !validate || (u <= 0x10FFFF && (u < 0xD800 || u > 0xDFFF)) ? u : replacement;

    /// <summary>Adds a string (UTF-16).</summary>
    public void AddString(string text) => AddUtf16(text.AsSpan());

    /// <summary>Sets the pre-context (characters before the buffer's text, nearest first).</summary>
    public void SetPreContext(ReadOnlySpan<uint> nearestFirst)
    {
        ContextLen[0] = Math.Min(nearestFirst.Length, ContextLength);
        nearestFirst[..ContextLen[0]].CopyTo(Context[0]);
    }

    /// <summary>Sets the post-context (characters after the buffer's text, nearest first).</summary>
    public void SetPostContext(ReadOnlySpan<uint> nearestFirst)
    {
        ContextLen[1] = Math.Min(nearestFirst.Length, ContextLength);
        nearestFirst[..ContextLen[1]].CopyTo(Context[1]);
    }

    // ---- Segment properties.

    /// <summary>Fills unset direction, script and language from the contents (<c>hb_buffer_guess_segment_properties</c>).</summary>
    public void GuessSegmentProperties()
    {
        if (_props.Script == Script.Invalid)
        {
            for (int i = 0; i < Len; i++)
            {
                UnicodeScript s = UnicodeProperties.GetScript((int)Info[i].Codepoint);
                if (s is not (UnicodeScript.Common or UnicodeScript.Inherited or UnicodeScript.Unknown))
                {
                    _props.Script = Script.FromUnicode(s);
                    break;
                }
            }
        }
        if (_props.Direction == Direction.Invalid)
        {
            _props.Direction = _props.Script.HorizontalDirection;
            if (_props.Direction == Direction.Invalid)
            {
                _props.Direction = Direction.LeftToRight;
            }
        }
        if (_props.Language.IsInvalid)
        {
            _props.Language = Language.Default;
        }
    }

    // ---- Reordering.

    internal void ReverseRange(int start, int end)
    {
        Info.AsSpan(start, end - start).Reverse();
        if (HavePositions)
        {
            Pos.AsSpan(start, end - start).Reverse();
        }
    }

    public void Reverse() => ReverseRange(0, Len);

    internal delegate bool GroupFunc(in GlyphInfo a, in GlyphInfo b);

    internal static bool ClusterGroup(in GlyphInfo a, in GlyphInfo b) => a.Cluster == b.Cluster;

    internal void ReverseGroups(GroupFunc group, bool mergeClusters = false)
    {
        if (Len == 0)
        {
            return;
        }
        int start = 0;
        int i;
        for (i = 1; i < Len; i++)
        {
            if (!group(Info[i - 1], Info[i]))
            {
                if (mergeClusters)
                {
                    MergeClusters(start, i);
                }
                ReverseRange(start, i);
                start = i;
            }
        }
        if (mergeClusters)
        {
            MergeClusters(start, i);
        }
        ReverseRange(start, i);
        Reverse();
    }

    public void ReverseClusters() => ReverseGroups(ClusterGroup);

    internal int GroupEnd(int start, GroupFunc group)
    {
        while (++start < Len && group(Info[start - 1], Info[start]))
        {
        }
        return start;
    }

    internal int ClusterEnd(int start)
    {
        while (++start < Len && Info[start - 1].Cluster == Info[start].Cluster)
        {
        }
        return start;
    }

    internal enum ClusterOrder : byte
    {
        Unsorted,
        Ascending,
        Descending,
    }

    internal ClusterOrder GetClusterOrder()
    {
        bool descending = Len > 0 && Info[0].Cluster > Info[Len - 1].Cluster;
        for (int i = 1; i < Len; i++)
        {
            if (descending ? Info[i - 1].Cluster < Info[i].Cluster : Info[i - 1].Cluster > Info[i].Cluster)
            {
                return ClusterOrder.Unsorted;
            }
        }
        return descending ? ClusterOrder.Descending : ClusterOrder.Ascending;
    }

    internal void SetMasks(uint value, uint mask, uint clusterStart, uint clusterEnd, ClusterOrder order)
    {
        if (mask == 0 || !Successful)
        {
            return;
        }
        uint notMask = ~mask;
        value &= mask;
        MaxOps -= Len;
        if (MaxOps < 0)
        {
            Successful = false;
        }
        int count = Len;
        int start = 0, end = count;
        if (!(clusterStart == Feature.GlobalStart && clusterEnd == Feature.GlobalEnd))
        {
            if (order == ClusterOrder.Unsorted)
            {
                for (int i = 0; i < count; i++)
                {
                    if (clusterStart <= Info[i].Cluster && Info[i].Cluster < clusterEnd)
                    {
                        Info[i].Mask = (Info[i].Mask & notMask) | value;
                    }
                }
                return;
            }
            bool descending = order == ClusterOrder.Descending;
            if (descending)
            {
                (clusterStart, clusterEnd) = (clusterEnd, clusterStart);
            }
            start = LowerBound(clusterStart, descending);
            end = LowerBound(clusterEnd, descending);
        }
        for (int i = start; i < end; i++)
        {
            Info[i].Mask = (Info[i].Mask & notMask) | value;
        }
    }

    /// <summary>First index whose cluster is &gt;= key (ascending) or &lt; key (descending).</summary>
    private int LowerBound(uint key, bool descending)
    {
        int lo = 0, hi = Len;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if ((Info[mid].Cluster < key) != descending)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        return lo;
    }

    // ---- Clusters.

    internal static bool IsMonotone(ClusterLevel l) => l is ClusterLevel.MonotoneGraphemes or ClusterLevel.MonotoneCharacters;

    internal static bool IsGraphemes(ClusterLevel l) => l is ClusterLevel.MonotoneGraphemes or ClusterLevel.Graphemes;

    internal static void SetCluster(ref GlyphInfo inf, uint cluster, uint mask = 0)
    {
        if (inf.Cluster != cluster)
        {
            inf.Mask = (inf.Mask & ~(uint)GlyphFlags.Defined) | (mask & (uint)GlyphFlags.Defined);
        }
        inf.Cluster = cluster;
    }

    internal void MergeClusters(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }
        if (!IsMonotone(ClusterLevel))
        {
            UnsafeToBreak(start, end);
            return;
        }
        MergeClustersImpl(start, end);
    }

    internal void MergeGraphemeClusters(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }
        if (!IsGraphemes(ClusterLevel))
        {
            UnsafeToBreak(start, end);
            return;
        }
        MergeClustersImpl(start, end);
    }

    private void MergeClustersImpl(int start, int end)
    {
        if (!Successful)
        {
            return;
        }
        uint cluster = Info[start].Cluster;
        for (int i = start + 1; i < end; i++)
        {
            cluster = Math.Min(cluster, Info[i].Cluster);
        }
        if (cluster != Info[end - 1].Cluster)
        {
            while (end < Len && Info[end - 1].Cluster == Info[end].Cluster)
            {
                end++;
            }
        }
        if (cluster != Info[start].Cluster)
        {
            while (Idx < start && Info[start - 1].Cluster == Info[start].Cluster)
            {
                start--;
            }
        }
        int j = OutLen;
        if (Idx == start && Info[start].Cluster != cluster)
        {
            for (; j > 0 && OutInfo[j - 1].Cluster == Info[start].Cluster; j--)
            {
                SetCluster(ref OutInfo[j - 1], cluster);
            }
        }
        MaxOps -= (end - start) + (OutLen - j);
        if (MaxOps < 0)
        {
            Successful = false;
        }
        for (int i = start; i < end; i++)
        {
            SetCluster(ref Info[i], cluster);
        }
    }

    internal void MergeOutClusters(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }
        if (!IsMonotone(ClusterLevel))
        {
            return;
        }
        MergeOutClustersImpl(start, end);
    }

    internal void MergeOutGraphemeClusters(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }
        if (!IsGraphemes(ClusterLevel))
        {
            UnsafeToBreakInOutBuffer(start, end);
            return;
        }
        MergeOutClustersImpl(start, end);
    }

    private void MergeOutClustersImpl(int start, int end)
    {
        if (!Successful)
        {
            return;
        }
        uint cluster = OutInfo[start].Cluster;
        for (int i = start + 1; i < end; i++)
        {
            cluster = Math.Min(cluster, OutInfo[i].Cluster);
        }
        if (cluster != OutInfo[start].Cluster)
        {
            while (start > 0 && OutInfo[start - 1].Cluster == OutInfo[start].Cluster)
            {
                start--;
            }
        }
        if (cluster != OutInfo[end - 1].Cluster)
        {
            while (end < OutLen && OutInfo[end - 1].Cluster == OutInfo[end].Cluster)
            {
                end++;
            }
        }
        int j = Idx;
        if (end == OutLen)
        {
            for (; j < Len && Info[j].Cluster == OutInfo[end - 1].Cluster; j++)
            {
                SetCluster(ref Info[j], cluster);
            }
        }
        MaxOps -= (end - start) + (j - Idx);
        if (MaxOps < 0)
        {
            Successful = false;
        }
        for (int i = start; i < end; i++)
        {
            SetCluster(ref OutInfo[i], cluster);
        }
    }

    internal void DeleteGlyph()
    {
        uint cluster = Info[Idx].Cluster;
        if ((Idx + 1 < Len && cluster == Info[Idx + 1].Cluster) || (OutLen > 0 && cluster == OutInfo[OutLen - 1].Cluster))
        {
            goto done;
        }
        if (OutLen > 0)
        {
            if (cluster < OutInfo[OutLen - 1].Cluster && Successful)
            {
                uint mask = Info[Idx].Mask;
                uint oldCluster = OutInfo[OutLen - 1].Cluster;
                int i;
                for (i = OutLen; i > 0 && OutInfo[i - 1].Cluster == oldCluster; i--)
                {
                    SetCluster(ref OutInfo[i - 1], cluster, mask);
                }
                MaxOps -= OutLen - i;
                if (MaxOps < 0)
                {
                    Successful = false;
                }
            }
            goto done;
        }
        if (Idx + 1 < Len)
        {
            MergeClusters(Idx, Idx + 2);
        }
    done:
        SkipGlyph();
    }

    internal delegate bool GlyphFilter(in GlyphInfo info);

    internal void DeleteGlyphsInplace(GlyphFilter filter)
    {
        int j = 0;
        int count = Len;
        for (int i = 0; i < count; i++)
        {
            if (filter(Info[i]))
            {
                uint cluster = Info[i].Cluster;
                if (i + 1 < count && cluster == Info[i + 1].Cluster)
                {
                    continue;
                }
                if (j > 0)
                {
                    if (cluster < Info[j - 1].Cluster && Successful)
                    {
                        uint mask = Info[i].Mask;
                        uint oldCluster = Info[j - 1].Cluster;
                        int k;
                        for (k = j; k > 0 && Info[k - 1].Cluster == oldCluster; k--)
                        {
                            SetCluster(ref Info[k - 1], cluster, mask);
                        }
                        MaxOps -= j - k;
                        if (MaxOps < 0)
                        {
                            Successful = false;
                        }
                    }
                    continue;
                }
                if (i + 1 < count)
                {
                    MergeClusters(i, i + 2);
                }
                continue;
            }
            if (j != i)
            {
                Info[j] = Info[i];
                Pos[j] = Pos[i];
            }
            j++;
        }
        Len = j;
    }

    internal delegate int GlyphComparison(in GlyphInfo a, in GlyphInfo b);

    /// <summary>Insertion sort that merges clusters of moved glyphs (<c>hb_buffer_t::sort</c>).</summary>
    internal void Sort(int start, int end, GlyphComparison compare)
    {
        for (int i = start + 1; i < end; i++)
        {
            int j = i;
            while (j > start && compare(Info[j - 1], Info[i]) > 0)
            {
                j--;
            }
            if (i == j)
            {
                continue;
            }
            MergeClusters(j, i + 1);
            GlyphInfo t = Info[i];
            Array.Copy(Info, j, Info, j + 1, i - j);
            Info[j] = t;
        }
    }

    // ---- Glyph flags.

    private void SetGlyphFlagsImpl(uint mask, int start, int end, bool interior, bool fromOutBuffer)
    {
        if (!fromOutBuffer || !HaveOutput)
        {
            if (!interior)
            {
                for (int i = start; i < end; i++)
                {
                    Info[i].Mask |= mask;
                }
            }
            else
            {
                uint cluster = FindMinCluster(Info, start, end);
                SetGlyphFlagsInInfos(Info, start, end, cluster, mask);
            }
        }
        else if (!interior)
        {
            for (int i = start; i < OutLen; i++)
            {
                OutInfo[i].Mask |= mask;
            }
            for (int i = Idx; i < end; i++)
            {
                Info[i].Mask |= mask;
            }
        }
        else
        {
            uint cluster = FindMinCluster(Info, Idx, end);
            cluster = FindMinCluster(OutInfo, start, OutLen, cluster);
            SetGlyphFlagsInInfos(OutInfo, start, OutLen, cluster, mask);
            SetGlyphFlagsInInfos(Info, Idx, end, cluster, mask);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetGlyphFlags(uint mask, int start, int end, bool interior, bool fromOutBuffer)
    {
        if (end != -1 && (uint)(end - start) > 255)
        {
            return;
        }
        end = end == -1 ? Len : Math.Min(end, Len);
        if (interior && !fromOutBuffer && end - start < 2)
        {
            return;
        }
        SetGlyphFlagsImpl(mask, start, end, interior, fromOutBuffer);
    }

    internal void UnsafeToBreak(int start = 0, int end = -1) =>
        SetGlyphFlags((uint)(GlyphFlags.UnsafeToBreak | GlyphFlags.UnsafeToConcat), start, end, interior: true, fromOutBuffer: false);

    internal void SafeToInsertTatweel(int start = 0, int end = -1)
    {
        if ((Flags & BufferFlags.ProduceSafeToInsertTatweel) == 0)
        {
            UnsafeToBreak(start, end);
            return;
        }
        SetGlyphFlags((uint)GlyphFlags.SafeToInsertTatweel, start, end, interior: true, fromOutBuffer: false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void UnsafeToConcat(int start = 0, int end = -1)
    {
        if ((Flags & BufferFlags.ProduceUnsafeToConcat) == 0)
        {
            return;
        }
        SetGlyphFlags((uint)GlyphFlags.UnsafeToConcat, start, end, interior: false, fromOutBuffer: false);
    }

    internal void UnsafeToBreakFromOutBuffer(int start = 0, int end = -1) =>
        SetGlyphFlags((uint)(GlyphFlags.UnsafeToBreak | GlyphFlags.UnsafeToConcat), start, end, interior: true, fromOutBuffer: true);

    internal void UnsafeToBreakInOutBuffer(int start, int end)
    {
        if (end - start < 2)
        {
            return;
        }
        uint cluster = FindMinCluster(OutInfo, start, end);
        SetGlyphFlagsInInfos(OutInfo, start, end, cluster, (uint)(GlyphFlags.UnsafeToBreak | GlyphFlags.UnsafeToConcat));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void UnsafeToConcatFromOutBuffer(int start = 0, int end = -1)
    {
        if ((Flags & BufferFlags.ProduceUnsafeToConcat) == 0)
        {
            return;
        }
        SetGlyphFlags((uint)GlyphFlags.UnsafeToConcat, start, end, interior: false, fromOutBuffer: true);
    }

    private void SetGlyphFlagsInInfos(GlyphInfo[] infos, int start, int end, uint cluster, uint mask)
    {
        if (start == end)
        {
            return;
        }
        MaxOps -= end - start;
        if (MaxOps < 0)
        {
            Successful = false;
        }
        uint clusterFirst = infos[start].Cluster;
        uint clusterLast = infos[end - 1].Cluster;
        if (!IsMonotone(ClusterLevel) || (cluster != clusterFirst && cluster != clusterLast))
        {
            for (int i = start; i < end; i++)
            {
                if (cluster != infos[i].Cluster)
                {
                    infos[i].Mask |= mask;
                }
            }
            return;
        }
        if (cluster == clusterFirst)
        {
            for (int i = end; start < i && infos[i - 1].Cluster != clusterFirst; i--)
            {
                infos[i - 1].Mask |= mask;
            }
        }
        else
        {
            for (int i = start; i < end && infos[i].Cluster != clusterLast; i++)
            {
                infos[i].Mask |= mask;
            }
        }
    }

    private uint FindMinCluster(GlyphInfo[] infos, int start, int end, uint cluster = uint.MaxValue)
    {
        if (start == end)
        {
            return cluster;
        }
        if (!IsMonotone(ClusterLevel))
        {
            for (int i = start; i < end; i++)
            {
                cluster = Math.Min(cluster, infos[i].Cluster);
            }
            return cluster;
        }
        return Math.Min(cluster, Math.Min(infos[start].Cluster, infos[end - 1].Cluster));
    }

    internal void ClearGlyphFlags(uint mask = 0)
    {
        for (int i = 0; i < Len; i++)
        {
            Info[i].Mask = (Info[i].Mask & ~(uint)GlyphFlags.Defined) | (mask & (uint)GlyphFlags.Defined);
        }
    }

    internal void UpdateDigest()
    {
        Digest = default;
        for (int i = 0; i < Len; i++)
        {
            Digest.Add(Info[i].Codepoint);
        }
    }

    // ---- Public helpers.

    /// <summary>Reorders glyphs within clusters into nominal order (<c>hb_buffer_normalize_glyphs</c>).</summary>
    public void NormalizeGlyphs()
    {
        bool backward = Direction.IsBackward();
        for (int start = 0; start < Len;)
        {
            int end = ClusterEnd(start);
            NormalizeGlyphsCluster(start, end, backward);
            start = end;
        }
    }

    private void NormalizeGlyphsCluster(int start, int end, bool backward)
    {
        int totalX = 0, totalY = 0;
        for (int i = start; i < end; i++)
        {
            totalX = SaturateAdd(totalX, Pos[i].XAdvance);
            totalY = SaturateAdd(totalY, Pos[i].YAdvance);
        }
        int x = 0, y = 0;
        for (int i = start; i < end; i++)
        {
            Pos[i].XOffset = SaturateAdd(Pos[i].XOffset, x);
            Pos[i].YOffset = SaturateAdd(Pos[i].YOffset, y);
            x = SaturateAdd(x, Pos[i].XAdvance);
            y = SaturateAdd(y, Pos[i].YAdvance);
            Pos[i].XAdvance = 0;
            Pos[i].YAdvance = 0;
        }
        if (backward)
        {
            Pos[end - 1].XAdvance = totalX;
            Pos[end - 1].YAdvance = totalY;
            StableSortByCodepoint(start, end - 1);
        }
        else
        {
            Pos[start].XAdvance = SaturateAdd(Pos[start].XAdvance, totalX);
            Pos[start].YAdvance = SaturateAdd(Pos[start].YAdvance, totalY);
            for (int i = start + 1; i < end; i++)
            {
                Pos[i].XOffset = SaturateSub(Pos[i].XOffset, totalX);
                Pos[i].YOffset = SaturateSub(Pos[i].YOffset, totalY);
            }
            StableSortByCodepoint(start + 1, end);
        }
    }

    private void StableSortByCodepoint(int start, int end)
    {
        for (int i = start + 1; i < end; i++)
        {
            int j = i;
            GlyphInfo ti = Info[i];
            GlyphPosition tp = Pos[i];
            while (j > start && Info[j - 1].Codepoint > ti.Codepoint)
            {
                Info[j] = Info[j - 1];
                Pos[j] = Pos[j - 1];
                j--;
            }
            Info[j] = ti;
            Pos[j] = tp;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int SaturateAdd(int a, int b) => (int)Math.Clamp((long)a + b, int.MinValue, int.MaxValue);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int SaturateSub(int a, int b) => (int)Math.Clamp((long)a - b, int.MinValue, int.MaxValue);

    /// <summary>Appends <paramref name="source"/>[start, end) (<c>hb_buffer_append</c>).</summary>
    public void Append(Buffer source, int start = 0, int end = -1)
    {
        if (end < 0 || end > source.Len)
        {
            end = source.Len;
        }
        if (start > end)
        {
            start = end;
        }
        if (start == end)
        {
            return;
        }
        int origLen = Len;
        if (!Resize(Len + (end - start)))
        {
            return;
        }
        if (origLen == 0)
        {
            ContentType = source.ContentType;
        }
        if (!HavePositions && source.HavePositions)
        {
            HavePositions = true;
            Array.Clear(Pos, 0, Len);
        }
        Array.Copy(source.Info, start, Info, origLen, end - start);
        if (HavePositions)
        {
            Array.Copy(source.Pos, start, Pos, origLen, end - start);
        }
    }

    /// <summary>Serializes glyphs like <c>hb_buffer_serialize_glyphs</c> in text format.</summary>
    public string SerializeGlyphs(Font? font, SerializeFlags flags)
    {
        var sb = new StringBuilder();
        SerializeGlyphs(sb, font, flags);
        return sb.ToString();
    }

    public void SerializeGlyphs(StringBuilder sb, Font? font, SerializeFlags flags)
    {
        bool positions = (flags & SerializeFlags.NoPositions) == 0 && HavePositions;
        int x = 0, y = 0;
        if (Len == 0)
        {
            sb.Append("[]");
            return;
        }
        for (int i = 0; i < Len; i++)
        {
            sb.Append(i == 0 ? '[' : '|');
            ref GlyphInfo info = ref Info[i];
            if ((flags & SerializeFlags.NoGlyphNames) == 0 && font is not null)
            {
                string name = font.GlyphToString(info.Codepoint);
                if (name.AsSpan().IndexOfAny(s_nameDelimiters) < 0)
                {
                    sb.Append(name);
                }
                else
                {
                    sb.Append("gid").Append(info.Codepoint);
                }
            }
            else
            {
                sb.Append(info.Codepoint);
            }
            if ((flags & SerializeFlags.NoClusters) == 0)
            {
                sb.Append('=').Append(info.Cluster);
            }
            if (positions)
            {
                ref GlyphPosition pos = ref Pos[i];
                int dx = SaturateAdd(x, pos.XOffset);
                int dy = SaturateAdd(y, pos.YOffset);
                if (dx != 0 || dy != 0)
                {
                    sb.Append('@').Append(dx).Append(',').Append(dy);
                }
                if ((flags & SerializeFlags.NoAdvances) == 0)
                {
                    sb.Append('+').Append(pos.XAdvance);
                    if (pos.YAdvance != 0)
                    {
                        sb.Append(',').Append(pos.YAdvance);
                    }
                }
                else
                {
                    x = SaturateAdd(x, pos.XAdvance);
                    y = SaturateAdd(y, pos.YAdvance);
                }
            }
            if ((flags & SerializeFlags.GlyphFlags) != 0 && (info.Mask & (uint)GlyphFlags.Defined) != 0)
            {
                sb.Append('#').Append((info.Mask & (uint)GlyphFlags.Defined).ToString("X", System.Globalization.CultureInfo.InvariantCulture));
            }
            if ((flags & SerializeFlags.GlyphExtents) != 0)
            {
                GlyphExtents e = default;
                font?.TryGetGlyphExtents(info.Codepoint, out e);
                sb.Append('<').Append(e.XBearing).Append(',').Append(e.YBearing).Append(',').Append(e.Width).Append(',').Append(e.Height).Append('>');
            }
        }
        sb.Append(']');
    }
}
