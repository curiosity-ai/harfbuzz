// The rest of hb-buffer.h: the empty buffer, UTF-8/Latin-1 input, set_length, append, diff, and
// hb-buffer-serialize.cc (text and JSON serialization and the Ragel deserializers).
using System.Globalization;
using System.Text;

namespace HarfBuzz;

/// <summary>How two buffers differ (<c>hb_buffer_diff_flags_t</c>).</summary>
[Flags]
public enum BufferDiffFlags : uint
{
    Equal = 0,
    ContentTypeMismatch = 0x0001,
    LengthMismatch = 0x0002,
    NotdefPresent = 0x0004,
    DottedCirclePresent = 0x0008,
    CodepointMismatch = 0x0010,
    ClusterMismatch = 0x0020,
    GlyphFlagsMismatch = 0x0040,
    PositionMismatch = 0x0080,
}

/// <summary>Buffer serialization formats (<c>hb_buffer_serialize_format_t</c>).</summary>
public enum SerializeFormat : uint
{
    Invalid = 0,
    /// <summary>'TEXT': the hb-shape text format.</summary>
    Text = 0x54455854,
    /// <summary>'JSON'.</summary>
    Json = 0x4A534F4E,
}

public static class SegmentPropertiesExtensions
{
    /// <summary><c>hb_segment_properties_overlay</c>: fills unset fields of <paramref name="p"/> from
    /// <paramref name="src"/>, as long as the fields set so far agree.</summary>
    public static SegmentProperties Overlay(this SegmentProperties p, SegmentProperties src)
    {
        if (p.Direction == Direction.Invalid)
        {
            p.Direction = src.Direction;
        }
        if (p.Direction != src.Direction)
        {
            return p;
        }
        if (p.Script == Script.Invalid)
        {
            p.Script = src.Script;
        }
        if (p.Script != src.Script)
        {
            return p;
        }
        if (p.Language.IsInvalid)
        {
            p.Language = src.Language;
        }
        return p;
    }
}

public sealed partial class Buffer
{
    private static readonly System.Buffers.SearchValues<char> s_nameDelimiters = System.Buffers.SearchValues.Create("\\]=@+,#|<");

    private Buffer(bool immutable)
    {
        OutInfo = Info;
        Reset();
        Successful = false;
        _immutable = immutable;
    }

    /// <summary><c>hb_buffer_get_empty</c>: a shared buffer that is always empty and ignores changes.</summary>
    public static Buffer Empty { get; } = new(immutable: true);

    /// <summary><c>hb_buffer_create_similar</c>: a new buffer with <paramref name="src"/>'s settings.</summary>
    public static Buffer CreateSimilar(Buffer src)
    {
        var buffer = new Buffer();
        buffer.Similar(src);
        return buffer;
    }

    /// <summary><c>hb_buffer_pre_allocate</c>: makes room for <paramref name="size"/> items.</summary>
    public bool PreAllocate(int size) => !_immutable && size >= 0 && Ensure(size);

    /// <summary><c>hb_buffer_has_positions</c>: whether the buffer holds glyph positions.</summary>
    public bool HasPositions => HavePositions;

    /// <summary><c>hb_buffer_reverse_range</c>.</summary>
    public void Reverse(int start, int end)
    {
        end = Math.Min(end, Len);
        if (start < 0 || end - start < 2)
        {
            return;
        }
        ReverseRange(start, end);
    }

    /// <summary><c>hb_buffer_set_length</c>: truncates, or extends with zeroed items.</summary>
    public bool SetLength(int length)
    {
        if (_immutable)
        {
            return length == 0;
        }
        if (length < 0 || !Ensure(length))
        {
            return false;
        }
        if (length > Len)
        {
            Array.Clear(Info, Len, length - Len);
            if (HavePositions)
            {
                Array.Clear(Pos, Len, length - Len);
            }
        }
        Len = length;
        if (length == 0)
        {
            ContentType = ContentType.Invalid;
            ContextLen[0] = 0;
        }
        ContextLen[1] = 0;
        return true;
    }

    /// <summary>
    /// <c>hb_buffer_add_utf8</c>: adds <paramref name="itemLength"/> bytes of <paramref name="text"/> from
    /// <paramref name="itemOffset"/>; ill-formed bytes become the replacement code point. Clusters are
    /// byte offsets into <paramref name="text"/>.
    /// </summary>
    public void AddUtf8(ReadOnlySpan<byte> text, int itemOffset = 0, int itemLength = -1) => AddBytes(text, itemOffset, itemLength, latin1: false);

    /// <summary><c>hb_buffer_add_latin1</c>: each byte is a code point.</summary>
    public void AddLatin1(ReadOnlySpan<byte> text, int itemOffset = 0, int itemLength = -1) => AddBytes(text, itemOffset, itemLength, latin1: true);

    private void AddBytes(ReadOnlySpan<byte> text, int itemOffset, int itemLength, bool latin1)
    {
        if (_immutable)
        {
            return;
        }
        if (itemLength == -1)
        {
            itemLength = text.Length - itemOffset;
        }
        itemOffset = Math.Clamp(itemOffset, 0, text.Length);
        itemLength = Math.Clamp(itemLength, 0, text.Length - itemOffset);
        if (!Ensure(Len + (itemLength / 4)))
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
                if (latin1)
                {
                    u = text[--prev];
                }
                else
                {
                    prev = PrevUtf8(text, prev, out u, replacement);
                }
                Context[0][ContextLen[0]++] = u;
            }
        }
        int next = itemOffset, end = itemOffset + itemLength;
        while (next < end)
        {
            int start = next;
            uint u = latin1 ? text[next++] : NextUtf8(text, ref next, end, replacement);
            if (!Ensure(Len + 1))
            {
                next = end;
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
            Context[1][ContextLen[1]++] = latin1 ? text[next++] : NextUtf8(text, ref next, end, replacement);
        }
        ContentType = ContentType.Unicode;
    }

    /// <summary><c>hb_utf8_t::next</c>: one replacement per ill-formed byte.</summary>
    internal static uint NextUtf8(ReadOnlySpan<byte> text, ref int i, int end, uint replacement)
    {
        uint c = text[i++];
        if (c <= 0x7F)
        {
            return c;
        }
        if (c is >= 0xC2 and <= 0xDF)
        {
            uint t1;
            if (i < end && (t1 = text[i] - 0x80u) <= 0x3F)
            {
                i++;
                return ((c & 0x1F) << 6) | t1;
            }
        }
        else if (c is >= 0xE0 and <= 0xEF)
        {
            uint t1, t2;
            if (1 < end - i && (t1 = text[i] - 0x80u) <= 0x3F && (t2 = text[i + 1] - 0x80u) <= 0x3F)
            {
                c = ((c & 0xF) << 12) | (t1 << 6) | t2;
                if (c >= 0x800 && c is not (>= 0xD800 and <= 0xDFFF))
                {
                    i += 2;
                    return c;
                }
            }
        }
        else if (c is >= 0xF0 and <= 0xF4)
        {
            uint t1, t2, t3;
            if (2 < end - i && (t1 = text[i] - 0x80u) <= 0x3F && (t2 = text[i + 1] - 0x80u) <= 0x3F && (t3 = text[i + 2] - 0x80u) <= 0x3F)
            {
                c = ((c & 0x7) << 18) | (t1 << 12) | (t2 << 6) | t3;
                if (c is >= 0x10000 and <= 0x10FFFF)
                {
                    i += 3;
                    return c;
                }
            }
        }
        return replacement;
    }

    /// <summary><c>hb_utf8_t::prev</c>: the start of the character ending at <paramref name="end"/>.</summary>
    private static int PrevUtf8(ReadOnlySpan<byte> text, int end, out uint unicode, uint replacement)
    {
        int p = end - 1;
        while (0 < p && (text[p] & 0xC0) == 0x80 && end - p < 4)
        {
            p--;
        }
        int q = p;
        unicode = NextUtf8(text, ref q, end, replacement);
        if (q == end)
        {
            return p;
        }
        unicode = replacement;
        return end - 1;
    }

    /// <summary><c>hb_buffer_append</c>: appends items <paramref name="start"/> to <paramref name="end"/> of
    /// <paramref name="source"/>, with its context and (unset) segment properties.</summary>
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
        SetLength(Len + (end - start));
        if (!Successful || _immutable)
        {
            return;
        }
        if (origLen == 0)
        {
            ContentType = source.ContentType;
        }
        if (!HavePositions && source.HavePositions)
        {
            ClearPositions();
        }
        _props = _props.Overlay(source._props);
        Array.Copy(source.Info, start, Info, origLen, end - start);
        if (HavePositions)
        {
            Array.Copy(source.Pos, start, Pos, origLen, end - start);
        }
        if (source.ContentType == ContentType.Unicode)
        {
            if (origLen == 0 && start + source.ContextLen[0] > 0)
            {
                ContextLen[0] = 0;
                while (start > 0 && ContextLen[0] < ContextLength)
                {
                    Context[0][ContextLen[0]++] = source.Info[--start].Codepoint;
                }
                for (int i = 0; i < source.ContextLen[0] && ContextLen[0] < ContextLength; i++)
                {
                    Context[0][ContextLen[0]++] = source.Context[0][i];
                }
            }
            ContextLen[1] = 0;
            while (end < source.Len && ContextLen[1] < ContextLength)
            {
                Context[1][ContextLen[1]++] = source.Info[end++].Codepoint;
            }
            for (int i = 0; i < source.ContextLen[1] && ContextLen[1] < ContextLength; i++)
            {
                Context[1][ContextLen[1]++] = source.Context[1][i];
            }
        }
    }

    /// <summary>
    /// <c>hb_buffer_diff</c>: how this buffer differs from <paramref name="reference"/>. A
    /// <paramref name="dottedCircleGlyph"/> of <see cref="uint.MaxValue"/> skips the dotted-circle and
    /// .notdef checks; positions may differ by up to <paramref name="positionFuzz"/>.
    /// </summary>
    public BufferDiffFlags Diff(Buffer reference, uint dottedCircleGlyph, uint positionFuzz)
    {
        if (ContentType != reference.ContentType && Len != 0 && reference.Len != 0)
        {
            return BufferDiffFlags.ContentTypeMismatch;
        }
        BufferDiffFlags result = BufferDiffFlags.Equal;
        bool contains = dottedCircleGlyph != uint.MaxValue;
        int count = reference.Len;
        if (Len != count)
        {
            for (int i = 0; i < count; i++)
            {
                if (contains && reference.Info[i].Codepoint == dottedCircleGlyph)
                {
                    result |= BufferDiffFlags.DottedCirclePresent;
                }
                if (contains && reference.Info[i].Codepoint == 0)
                {
                    result |= BufferDiffFlags.NotdefPresent;
                }
            }
            return result | BufferDiffFlags.LengthMismatch;
        }
        if (count == 0)
        {
            return result;
        }
        for (int i = 0; i < count; i++)
        {
            ref GlyphInfo a = ref Info[i];
            ref GlyphInfo b = ref reference.Info[i];
            if (a.Codepoint != b.Codepoint)
            {
                result |= BufferDiffFlags.CodepointMismatch;
            }
            if (a.Cluster != b.Cluster)
            {
                result |= BufferDiffFlags.ClusterMismatch;
            }
            if (((a.Mask ^ b.Mask) & (uint)GlyphFlags.Defined) != 0)
            {
                result |= BufferDiffFlags.GlyphFlagsMismatch;
            }
            if (contains && b.Codepoint == dottedCircleGlyph)
            {
                result |= BufferDiffFlags.DottedCirclePresent;
            }
            if (contains && b.Codepoint == 0)
            {
                result |= BufferDiffFlags.NotdefPresent;
            }
        }
        if (ContentType == ContentType.Glyphs)
        {
            for (int i = 0; i < count; i++)
            {
                GlyphPosition a = HavePositions ? Pos[i] : default;
                GlyphPosition b = reference.HavePositions ? reference.Pos[i] : default;
                if (Fuzz(a.XAdvance, b.XAdvance) > positionFuzz || Fuzz(a.YAdvance, b.YAdvance) > positionFuzz
                    || Fuzz(a.XOffset, b.XOffset) > positionFuzz || Fuzz(a.YOffset, b.YOffset) > positionFuzz)
                {
                    result |= BufferDiffFlags.PositionMismatch;
                    break;
                }
            }
        }
        return result;

        static ulong Fuzz(int a, int b) => (ulong)Math.Abs((long)a - b);
    }

    // ---- hb-buffer-serialize.cc.

    /// <summary><c>hb_buffer_serialize_list_formats</c>.</summary>
    public static IReadOnlyList<string> SerializeFormats { get; } = ["text", "json"];

    /// <summary><c>hb_buffer_serialize_format_from_string</c>: the tag of <paramref name="s"/>, upper-cased
    /// (<see cref="SerializeFormat.Text"/> for "text", <see cref="SerializeFormat.Json"/> for "json").</summary>
    public static SerializeFormat ParseSerializeFormat(ReadOnlySpan<char> s) =>
        (SerializeFormat)(Tag.FromString(s).Value & ~0x20202020u);

    /// <summary><c>hb_buffer_serialize_format_to_string</c>: "text", "json" or null.</summary>
    public static string? SerializeFormatToString(SerializeFormat format) => format switch
    {
        SerializeFormat.Text => "text",
        SerializeFormat.Json => "json",
        _ => null,
    };

    /// <summary>The glyphs in the hb-shape text format (<c>hb_buffer_serialize_glyphs</c>, all of them).</summary>
    public string SerializeGlyphs(Font? font, SerializeFlags flags)
    {
        var sb = new StringBuilder();
        SerializeGlyphs(sb, font, flags);
        return sb.ToString();
    }

    /// <summary>Appends the glyphs in the hb-shape text format; an empty buffer gives "[]".</summary>
    public void SerializeGlyphs(StringBuilder sb, Font? font, SerializeFlags flags)
    {
        if (Len == 0)
        {
            sb.Append("[]");
            return;
        }
        SerializeGlyphs(sb, 0, Len, font, SerializeFormat.Text, flags);
    }

    /// <summary>
    /// <c>hb_buffer_serialize</c>: appends items <paramref name="start"/> to <paramref name="end"/>, as glyphs
    /// or code points by <see cref="ContentType"/> (an empty buffer of no content type gives "!!" or "[]").
    /// Returns the number of items serialized.
    /// </summary>
    public int Serialize(StringBuilder sb, int start, int end, Font? font, SerializeFormat format, SerializeFlags flags)
    {
        switch (ContentType)
        {
            case ContentType.Glyphs:
                return SerializeGlyphs(sb, start, end, font, format, flags);
            case ContentType.Unicode:
                return SerializeUnicode(sb, start, end, format, flags);
            default:
                sb.Append(format switch
                {
                    SerializeFormat.Json => "[]",
                    SerializeFormat.Text => "!!",
                    _ => "",
                });
                return 0;
        }
    }

    /// <summary>The whole buffer as <see cref="Serialize(StringBuilder, int, int, Font?, SerializeFormat, SerializeFlags)"/> writes it.</summary>
    public string Serialize(Font? font = null, SerializeFormat format = SerializeFormat.Text, SerializeFlags flags = SerializeFlags.Default)
    {
        var sb = new StringBuilder();
        Serialize(sb, 0, Len, font, format, flags);
        return sb.ToString();
    }

    /// <summary>
    /// <c>hb_buffer_serialize</c> into a fixed buffer: writes whole items while they fit (keeping room for
    /// a NUL, which is written after them), sets <paramref name="consumed"/> to the characters written and
    /// returns the number of items written.
    /// </summary>
    public int Serialize(int start, int end, Span<char> buffer, out int consumed, Font? font, SerializeFormat format, SerializeFlags flags)
    {
        consumed = 0;
        if (ContentType is not (ContentType.Glyphs or ContentType.Unicode))
        {
            if (buffer.Length < 3)
            {
                return 0;
            }
            string s = format switch
            {
                SerializeFormat.Json => "[]",
                SerializeFormat.Text => "!!",
                _ => "",
            };
            s.CopyTo(buffer);
            buffer[s.Length] = '\0';
            consumed = 2;
            return 0;
        }
        if (!buffer.IsEmpty)
        {
            buffer[0] = '\0';
        }
        var sb = new StringBuilder();
        var ends = new List<int>();
        int n = ContentType == ContentType.Glyphs
            ? SerializeGlyphs(sb, start, end, font, format, flags, ends)
            : SerializeUnicode(sb, start, end, format, flags, ends);
        int items = 0;
        for (; items < n; items++)
        {
            if (ends[items] >= buffer.Length)
            {
                break;
            }
            consumed = ends[items];
        }
        sb.CopyTo(0, buffer, consumed);
        if (consumed < buffer.Length)
        {
            buffer[consumed] = '\0';
        }
        return items;
    }

    private void ClampRange(ref int start, ref int end)
    {
        end = Math.Clamp(end, Math.Max(start, 0), Len);
        start = Math.Clamp(start, 0, end);
    }

    /// <summary><c>hb_buffer_serialize_glyphs</c>: appends glyphs <paramref name="start"/> to
    /// <paramref name="end"/>; returns the number serialized.</summary>
    public int SerializeGlyphs(StringBuilder sb, int start, int end, Font? font, SerializeFormat format, SerializeFlags flags) =>
        SerializeGlyphs(sb, start, end, font, format, flags, null);

    private int SerializeGlyphs(StringBuilder sb, int start, int end, Font? font, SerializeFormat format, SerializeFlags flags, List<int>? ends)
    {
        ClampRange(ref start, ref end);
        if (!HavePositions)
        {
            flags |= SerializeFlags.NoPositions;
        }
        if (start == end || format is not (SerializeFormat.Text or SerializeFormat.Json))
        {
            return 0;
        }
        font ??= EmptyFont;
        bool json = format == SerializeFormat.Json;
        bool positions = (flags & SerializeFlags.NoPositions) == 0;
        int x = 0, y = 0;
        if (positions && (flags & SerializeFlags.NoAdvances) != 0)
        {
            for (int i = 0; i < start; i++)
            {
                x = SaturateAdd(x, Pos[i].XAdvance);
                y = SaturateAdd(y, Pos[i].YAdvance);
            }
        }
        int baseLength = sb.Length;
        for (int i = start; i < end; i++)
        {
            ref GlyphInfo info = ref Info[i];
            sb.Append(i != 0 ? (json ? ',' : '|') : '[');
            if (json)
            {
                sb.Append("{\"g\":");
            }
            if ((flags & SerializeFlags.NoGlyphNames) == 0)
            {
                string name = GlyphString(font, info.Codepoint);
                if (json)
                {
                    sb.Append('"');
                    foreach (char ch in name)
                    {
                        if (ch is '"' or '\\')
                        {
                            sb.Append('\\');
                        }
                        sb.Append(ch);
                    }
                    sb.Append('"');
                }
                else if (name.AsSpan().IndexOfAny(s_nameDelimiters) < 0)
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
                sb.Append(json ? ",\"cl\":" : "=").Append(info.Cluster);
            }
            if (positions)
            {
                ref GlyphPosition pos = ref Pos[i];
                int dx = SaturateAdd(x, pos.XOffset);
                int dy = SaturateAdd(y, pos.YOffset);
                if (json)
                {
                    sb.Append(",\"dx\":").Append(dx).Append(",\"dy\":").Append(dy);
                    if ((flags & SerializeFlags.NoAdvances) == 0)
                    {
                        sb.Append(",\"ax\":").Append(pos.XAdvance).Append(",\"ay\":").Append(pos.YAdvance);
                    }
                }
                else
                {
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
                }
            }
            if ((flags & SerializeFlags.GlyphFlags) != 0 && (info.Mask & (uint)GlyphFlags.Defined) != 0)
            {
                uint fl = info.Mask & (uint)GlyphFlags.Defined;
                if (json)
                {
                    sb.Append(",\"fl\":").Append(fl);
                }
                else
                {
                    sb.Append('#').Append(fl.ToString("X", CultureInfo.InvariantCulture));
                }
            }
            if ((flags & SerializeFlags.GlyphExtents) != 0 && font.TryGetGlyphExtents(info.Codepoint, out GlyphExtents e))
            {
                if (json)
                {
                    sb.Append(",\"xb\":").Append(e.XBearing).Append(",\"yb\":").Append(e.YBearing)
                        .Append(",\"w\":").Append(e.Width).Append(",\"h\":").Append(e.Height);
                }
                else
                {
                    sb.Append('<').Append(e.XBearing).Append(',').Append(e.YBearing).Append(',').Append(e.Width).Append(',').Append(e.Height).Append('>');
                }
            }
            if (json)
            {
                sb.Append('}');
            }
            if (i == end - 1)
            {
                sb.Append(']');
            }
            ends?.Add(sb.Length - baseLength);
            if (positions && (flags & SerializeFlags.NoAdvances) != 0)
            {
                x = SaturateAdd(x, Pos[i].XAdvance);
                y = SaturateAdd(y, Pos[i].YAdvance);
            }
        }
        return end - start;
    }

    /// <summary><c>hb_font_glyph_to_string</c> into HarfBuzz's 128-byte buffer.</summary>
    private static string GlyphString(Font font, uint glyph)
    {
        string s = font.GlyphToString(glyph);
        return s.Length > 127 ? s[..127] : s;
    }

    private static Font? s_emptyFont;

    /// <summary><c>hb_font_get_empty</c>.</summary>
    private static Font EmptyFont => s_emptyFont ??= new Font(new Face(ReadOnlyMemory<byte>.Empty));

    /// <summary><c>hb_buffer_serialize_unicode</c>: appends code points <paramref name="start"/> to
    /// <paramref name="end"/>; returns the number serialized.</summary>
    public int SerializeUnicode(StringBuilder sb, int start, int end, SerializeFormat format, SerializeFlags flags) =>
        SerializeUnicode(sb, start, end, format, flags, null);

    private int SerializeUnicode(StringBuilder sb, int start, int end, SerializeFormat format, SerializeFlags flags, List<int>? ends)
    {
        ClampRange(ref start, ref end);
        if (start == end || format is not (SerializeFormat.Text or SerializeFormat.Json))
        {
            return 0;
        }
        bool json = format == SerializeFormat.Json;
        int baseLength = sb.Length;
        for (int i = start; i < end; i++)
        {
            ref GlyphInfo info = ref Info[i];
            if (json)
            {
                sb.Append(i != 0 ? ',' : '[').Append("{\"u\":").Append(info.Codepoint);
                if ((flags & SerializeFlags.NoClusters) == 0)
                {
                    sb.Append(",\"cl\":").Append(info.Cluster);
                }
                sb.Append('}');
                if (i == end - 1)
                {
                    sb.Append(']');
                }
            }
            else
            {
                sb.Append(i != 0 ? '|' : '<').Append("U+").Append(info.Codepoint.ToString("X4", CultureInfo.InvariantCulture));
                if ((flags & SerializeFlags.NoClusters) == 0)
                {
                    sb.Append('=').Append(info.Cluster);
                }
                if (i == end - 1)
                {
                    sb.Append('>');
                }
            }
            ends?.Add(sb.Length - baseLength);
        }
        return end - start;
    }
}
