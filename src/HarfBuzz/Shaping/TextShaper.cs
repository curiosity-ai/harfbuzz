using System.Buffers;
using System.Globalization;
using System.Text;

namespace HarfBuzz.Shaping;

/// <summary>
/// A positioned glyph. Advances and offsets are in pixels at the requested font size, y up as in
/// OpenType (a positive <see cref="YOffset"/> raises the glyph). <see cref="Cluster"/> is the
/// UTF-16 index of the first character the glyph was produced from.
/// </summary>
public readonly record struct ShapedGlyph(GlyphId Glyph, int Cluster, float XAdvance, float YAdvance, float XOffset, float YOffset)
{
    /// <summary>True when the font had no glyph for the character (glyph 0, <c>.notdef</c>).</summary>
    public bool IsMissing => Glyph.IsNotDef;
}

/// <summary>
/// Convenience front end over the HarfBuzz port (<see cref="Shaper"/>): shapes UTF-16 text with a
/// <see cref="FontFace"/> at a pixel size and returns pixel-space glyphs in visual order (right to
/// left runs come out reversed, as from <c>hb_shape</c>). Font fallback and bidi itemization are the
/// caller's job; pass the run's direction and script when known. Instances reuse their buffers and
/// are not thread-safe; use <see cref="Shared"/> for a per-thread instance.
/// </summary>
public sealed class TextShaper : IDisposable
{
    [ThreadStatic]
    private static TextShaper? t_shared;

    private readonly Buffer _buffer = new();
    private ShapedGlyph[] _output = ArrayPool<ShapedGlyph>.Shared.Rent(64);
    private Feature[] _features = new Feature[8];

    public static TextShaper Shared => t_shared ??= new TextShaper();

    /// <summary>
    /// Shapes <paramref name="text"/> with <paramref name="face"/> at <paramref name="fontSize"/>
    /// pixels per em. The returned span is valid until this shaper is used again.
    /// </summary>
    /// <param name="features">Feature overrides; HarfBuzz's defaults stay on unless switched off here.</param>
    /// <param name="script">OpenType script tag (such as <c>latn</c>); <c>default</c> guesses it from the text.</param>
    public ReadOnlySpan<ShapedGlyph> Shape(ReadOnlySpan<char> text, FontFace face, float fontSize, ReadOnlySpan<FontFeature> features = default, Tag script = default) =>
        Shape(text, face, fontSize, Direction.Invalid, ScriptFromOtTag(script), Language.Invalid, features);

    /// <summary>Shapes one run with an explicit direction, script and language (any may be left invalid to guess).</summary>
    public ReadOnlySpan<ShapedGlyph> Shape(ReadOnlySpan<char> text, FontFace face, float fontSize, Direction direction, Script script,
        Language language, ReadOnlySpan<FontFeature> features = default) =>
        Shape(text, 0, text.Length, face, fontSize, direction, script, language, features);

    /// <summary>
    /// Shapes the item [<paramref name="itemOffset"/>, <paramref name="itemOffset"/> + <paramref name="itemLength"/>)
    /// of <paramref name="text"/>; the text around it is the pre/post context (as with
    /// <c>hb_buffer_add_utf16</c>), so Arabic joining and other contextual shaping see across item
    /// boundaries such as font changes. Clusters are UTF-16 indices into <paramref name="text"/>.
    /// </summary>
    public ReadOnlySpan<ShapedGlyph> Shape(ReadOnlySpan<char> text, int itemOffset, int itemLength, FontFace face, float fontSize, Direction direction,
        Script script, Language language, ReadOnlySpan<FontFeature> features = default)
    {
        ArgumentNullException.ThrowIfNull(face);
        Buffer buffer = _buffer;
        buffer.ClearContents();
        buffer.AddUtf16(text, itemOffset, itemLength);
        buffer.Direction = direction;
        buffer.Script = script;
        buffer.Language = language;
        buffer.GuessSegmentProperties();
        if (_features.Length < features.Length)
        {
            _features = new Feature[features.Length];
        }
        for (int i = 0; i < features.Length; i++)
        {
            _features[i] = new Feature(features[i].Tag, features[i].Value);
        }
        Font font = face.HbFont;
        Shaper.Shape(font, buffer, _features.AsSpan(0, features.Length));

        int n = buffer.Length;
        if (_output.Length < n)
        {
            ArrayPool<ShapedGlyph>.Shared.Return(_output);
            _output = ArrayPool<ShapedGlyph>.Shared.Rent(n);
        }
        float scale = fontSize / face.UnitsPerEm;
        ReadOnlySpan<GlyphInfo> info = buffer.GlyphInfos;
        ReadOnlySpan<GlyphPosition> pos = buffer.GlyphPositions;
        for (int i = 0; i < n; i++)
        {
            GlyphPosition p = pos[i];
            _output[i] = new ShapedGlyph(new GlyphId((ushort)info[i].Codepoint), (int)info[i].Cluster,
                p.XAdvance * scale, p.YAdvance * scale, p.XOffset * scale, p.YOffset * scale);
        }
        return _output.AsSpan(0, n);
    }

    /// <summary>Shapes into <paramref name="output"/> and returns the number of glyphs written.</summary>
    public int Shape(ReadOnlySpan<char> text, FontFace face, float fontSize, IBufferWriter<ShapedGlyph> output, ReadOnlySpan<FontFeature> features = default, Tag script = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        var glyphs = Shape(text, face, fontSize, features, script);
        glyphs.CopyTo(output.GetSpan(glyphs.Length));
        output.Advance(glyphs.Length);
        return glyphs.Length;
    }

    /// <summary>Maps an OpenType script tag (<c>latn</c>, <c>cyrl</c>, <c>dev2</c>, ...) to a Unicode script.</summary>
    public static Script ScriptFromOtTag(Tag tag)
    {
        if (tag == default || tag == Tags.ScriptDefault)
        {
            return Script.Invalid;
        }
        return HarfBuzz.OT.OtTag.ScriptFromOtTag(tag.Value);
    }

    /// <summary>Returns the OpenType script tag of the first character with a distinctive script.</summary>
    public static Tag DetectScript(ReadOnlySpan<char> text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            int c = rune.Value;
            Tag? tag = c switch
            {
                (>= 0x41 and <= 0x5A) or (>= 0x61 and <= 0x7A) or (>= 0xC0 and <= 0x24F) or (>= 0x1E00 and <= 0x1EFF) => (Tag?)Tags.ScriptLatin,
                >= 0x370 and <= 0x3FF => Tag.Create('g', 'r', 'e', 'k'),
                >= 0x400 and <= 0x52F => Tag.Create('c', 'y', 'r', 'l'),
                >= 0x530 and <= 0x58F => Tag.Create('a', 'r', 'm', 'n'),
                >= 0x590 and <= 0x5FF => Tag.Create('h', 'e', 'b', 'r'),
                (>= 0x600 and <= 0x6FF) or (>= 0x750 and <= 0x77F) => Tag.Create('a', 'r', 'a', 'b'),
                >= 0x900 and <= 0x97F => Tag.Create('d', 'e', 'v', '2'),
                >= 0xE00 and <= 0xE7F => Tag.Create('t', 'h', 'a', 'i'),
                (>= 0x10A0 and <= 0x10FF) => Tag.Create('g', 'e', 'o', 'r'),
                (>= 0x1100 and <= 0x11FF) or (>= 0xAC00 and <= 0xD7AF) => Tag.Create('h', 'a', 'n', 'g'),
                >= 0x3040 and <= 0x30FF => Tag.Create('k', 'a', 'n', 'a'),
                (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0x20000 and <= 0x2FFFF) => Tag.Create('h', 'a', 'n', 'i'),
                _ => null,
            };
            if (tag is { } t)
            {
                return t;
            }
        }
        return Tags.ScriptDefault;
    }

    public void Dispose()
    {
        ArrayPool<ShapedGlyph>.Shared.Return(_output);
        _output = [];
    }
}
