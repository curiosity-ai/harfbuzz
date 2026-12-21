// Port of hb_buffer_deserialize_glyphs / _unicode (hb-buffer-serialize.cc) and the Ragel machines of
// hb-buffer-deserialize-{json,text-glyphs,text-unicode}.rl, run from their generated state tables
// (BufferDeserialize.Generated.cs) so the accepted language and the end positions match HarfBuzz.
namespace HarfBuzz;

public sealed partial class Buffer
{
    /// <summary>
    /// <c>hb_buffer_deserialize_glyphs</c>: appends the glyphs <paramref name="text"/> describes (as
    /// <see cref="SerializeGlyphs(StringBuilder, int, int, Font?, SerializeFormat, SerializeFlags)"/>
    /// writes them; names are resolved with <paramref name="font"/>). Returns whether all of the text
    /// parsed; <paramref name="consumed"/> is where parsing stopped.
    /// </summary>
    public bool DeserializeGlyphs(ReadOnlySpan<char> text, out int consumed, Font? font, SerializeFormat format)
    {
        consumed = 0;
        if (_immutable || text.IsEmpty)
        {
            return false;
        }
        font ??= EmptyFont;
        switch (format)
        {
            case SerializeFormat.Text:
                ContentType = ContentType.Glyphs;
                return DeserializeTextGlyphs(text, ref consumed, font);
            case SerializeFormat.Json:
                ContentType = ContentType.Glyphs;
                return DeserializeJson(text, ref consumed, font);
            default:
                return false;
        }
    }

    /// <summary><c>hb_buffer_deserialize_unicode</c>: appends the code points <paramref name="text"/>
    /// describes; see <see cref="DeserializeGlyphs"/>.</summary>
    public bool DeserializeUnicode(ReadOnlySpan<char> text, out int consumed, SerializeFormat format)
    {
        consumed = 0;
        if (_immutable || text.IsEmpty)
        {
            return false;
        }
        switch (format)
        {
            case SerializeFormat.Text:
                ContentType = ContentType.Unicode;
                return DeserializeTextUnicode(text, ref consumed);
            case SerializeFormat.Json:
                ContentType = ContentType.Unicode;
                return DeserializeJson(text, ref consumed, EmptyFont);
            default:
                return false;
        }
    }

    /// <summary><c>buffer->ensure_glyphs ()</c>.</summary>
    private bool EnsureContent(ContentType type)
    {
        if (ContentType != type)
        {
            if (ContentType != ContentType.Invalid)
            {
                return false;
            }
            ContentType = type;
        }
        return true;
    }

    /// <summary>One transition of a Ragel flat-table machine: the new state and the action.</summary>
    private static int Step(ReadOnlySpan<byte> keys, ReadOnlySpan<byte> spans, ReadOnlySpan<short> offsets, ReadOnlySpan<byte> indicies,
        ReadOnlySpan<byte> targs, ReadOnlySpan<byte> actions, ref int cs, char c)
    {
        int slen = spans[cs];
        int lo = keys[cs << 1], hi = keys[(cs << 1) + 1];
        int trans = indicies[offsets[cs] + (slen > 0 && lo <= c && c <= hi ? c - lo : slen)];
        cs = targs[trans];
        return actions[trans];
    }

    private bool AddInfoAndPos(in GlyphInfo info, in GlyphPosition pos)
    {
        if (!Ensure(Len + 1))
        {
            return false;
        }
        Info[Len] = info;
        Pos[Len] = pos;
        Len++;
        return Successful;
    }

    private bool DeserializeTextUnicode(ReadOnlySpan<char> s, ref int end)
    {
        int p = 0, pe = s.Length, tok = 0;
        int cs = DeserializeTables.TextUnicodeStart;
        GlyphInfo info = default;
        while (p != pe)
        {
            int action = Step(DeserializeTables.TextUnicodeTransKeys, DeserializeTables.TextUnicodeKeySpans, DeserializeTables.TextUnicodeIndexOffsets,
                DeserializeTables.TextUnicodeIndicies, DeserializeTables.TextUnicodeTransTargs, DeserializeTables.TextUnicodeTransActions, ref cs, s[p]);
            switch (action)
            {
                case 4:
                    info = default;
                    break;
                case 1:
                    tok = p;
                    break;
                case 2:
                    if (!HbNumber.TryParseUInt(s[tok..p], 16, out info.Codepoint))
                    {
                        return false;
                    }
                    break;
                case 3:
                    if (!HbNumber.TryParseUInt(s[tok..p], 10, out info.Cluster))
                    {
                        return false;
                    }
                    break;
                case 6:
                    if (!AddUnicodeItem(info))
                    {
                        return false;
                    }
                    end = p;
                    info = default;
                    break;
            }
            if (cs == 0)
            {
                end = p;
                return false;
            }
            p++;
        }
        if (DeserializeTables.TextUnicodeEofActions[cs] == 5)
        {
            if (!AddUnicodeItem(info))
            {
                return false;
            }
        }
        end = p;
        return true;
    }

    private bool AddUnicodeItem(in GlyphInfo info)
    {
        if (!Ensure(Len + 1))
        {
            return false;
        }
        Info[Len] = info;
        if (HavePositions)
        {
            Pos[Len] = default;
        }
        Len++;
        return Successful;
    }

    private bool DeserializeTextGlyphs(ReadOnlySpan<char> s, ref int end, Font font)
    {
        if (!HavePositions)
        {
            ClearPositions();
        }
        int p = 0, pe = s.Length, tok = 0;
        int cs = DeserializeTables.TextGlyphsStart;
        GlyphInfo info = default;
        GlyphPosition pos = default;
        while (p != pe)
        {
            int action = Step(DeserializeTables.TextGlyphsTransKeys, DeserializeTables.TextGlyphsKeySpans, DeserializeTables.TextGlyphsIndexOffsets,
                DeserializeTables.TextGlyphsIndicies, DeserializeTables.TextGlyphsTransTargs, DeserializeTables.TextGlyphsTransActions, ref cs, s[p]);
            // Each case runs the .rl actions in the order the generated code does.
            switch (action)
            {
                case 2:
                    tok = p;
                    break;
                case 1:
                    if (!font.TryGlyphFromString(s[tok..p], out info.Codepoint))
                    {
                        return false;
                    }
                    break;
                case 6:
                    if (!HbNumber.TryParseUInt(s[tok..p], 10, out info.Cluster))
                    {
                        return false;
                    }
                    break;
                case 7:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.XOffset))
                    {
                        return false;
                    }
                    break;
                case 8:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.YOffset))
                    {
                        return false;
                    }
                    break;
                case 4:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.XAdvance))
                    {
                        return false;
                    }
                    break;
                case 5:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.YAdvance))
                    {
                        return false;
                    }
                    break;
                case 3:
                    if (!HbNumber.TryParseUInt(s[tok..p], 10, out info.Mask))
                    {
                        return false;
                    }
                    break;
                case 9:
                    info = default;
                    pos = default;
                    tok = p;
                    break;
                case 10:
                    info = default;
                    pos = default;
                    tok = p;
                    if (!font.TryGlyphFromString(s[tok..p], out info.Codepoint))
                    {
                        return false;
                    }
                    break;
                case 12:
                case 13:
                    if (!AddInfoAndPos(info, pos))
                    {
                        return false;
                    }
                    end = p;
                    info = default;
                    pos = default;
                    tok = p;
                    if (action == 13 && !font.TryGlyphFromString(s[tok..p], out info.Codepoint))
                    {
                        return false;
                    }
                    break;
                case 14:
                    if (!font.TryGlyphFromString(s[tok..p], out info.Codepoint))
                    {
                        return false;
                    }
                    info = default;
                    pos = default;
                    tok = p;
                    break;
            }
            if (cs == 0)
            {
                end = p;
                return false;
            }
            p++;
        }
        if (DeserializeTables.TextGlyphsEofActions[cs] == 11)
        {
            if (!AddInfoAndPos(info, pos))
            {
                return false;
            }
        }
        end = p;
        return true;
    }

    private bool DeserializeJson(ReadOnlySpan<char> s, ref int end, Font font)
    {
        if (!HavePositions)
        {
            ClearPositions();
        }
        int p = 0, pe = s.Length, tok = 0;
        int cs = DeserializeTables.JsonStart;
        GlyphInfo info = default;
        GlyphPosition pos = default;
        while (p != pe)
        {
            int action = Step(DeserializeTables.JsonTransKeys, DeserializeTables.JsonKeySpans, DeserializeTables.JsonIndexOffsets,
                DeserializeTables.JsonIndicies, DeserializeTables.JsonTransTargs, DeserializeTables.JsonTransActions, ref cs, s[p]);
            switch (action)
            {
                case 15:
                    info = default;
                    pos = default;
                    break;
                case 3:
                    if (!AddInfoAndPos(info, pos))
                    {
                        return false;
                    }
                    end = p;
                    break;
                case 1:
                    tok = p;
                    break;
                case 10:
                    if (!EnsureContent(ContentType.Glyphs))
                    {
                        return false;
                    }
                    break;
                case 14:
                    if (!EnsureContent(ContentType.Unicode))
                    {
                        return false;
                    }
                    break;
                case 11:
                    // The name without its quotes (escapes are not undone, as in HarfBuzz).
                    if (!font.TryGlyphFromString(s[(tok + 1)..(p - 1)], out info.Codepoint))
                    {
                        return false;
                    }
                    break;
                case 12:
                    if (!HbNumber.TryParseUInt(s[tok..p], 10, out info.Codepoint))
                    {
                        return false;
                    }
                    break;
                case 5:
                    if (!HbNumber.TryParseUInt(s[tok..p], 10, out info.Cluster))
                    {
                        return false;
                    }
                    break;
                case 6:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.XOffset))
                    {
                        return false;
                    }
                    break;
                case 7:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.YOffset))
                    {
                        return false;
                    }
                    break;
                case 2:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.XAdvance))
                    {
                        return false;
                    }
                    break;
                case 4:
                    if (!HbNumber.TryParseInt(s[tok..p], out pos.YAdvance))
                    {
                        return false;
                    }
                    break;
                case 8:
                    if (!HbNumber.TryParseUInt(s[tok..p], 10, out info.Mask))
                    {
                        return false;
                    }
                    break;
                case 9:
                    tok = p;
                    if (!EnsureContent(ContentType.Glyphs))
                    {
                        return false;
                    }
                    break;
                case 13:
                    tok = p;
                    if (!EnsureContent(ContentType.Unicode))
                    {
                        return false;
                    }
                    break;
            }
            if (cs == 0)
            {
                end = p;
                return false;
            }
            p++;
        }
        end = p;
        return true;
    }
}
