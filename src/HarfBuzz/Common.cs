// Port of hb-common.cc / hb-common.h: directions, scripts, languages, features and variations.
using System.Globalization;
using HarfBuzz.Unicode;

namespace HarfBuzz;

/// <summary>Text direction (<c>hb_direction_t</c>).</summary>
public enum Direction : byte
{
    Invalid = 0,
    LeftToRight = 4,
    RightToLeft = 5,
    TopToBottom = 6,
    BottomToTop = 7,
}

public static class DirectionExtensions
{
    public static bool IsValid(this Direction d) => ((uint)d & ~3u) == 4;

    public static bool IsHorizontal(this Direction d) => ((uint)d & ~1u) == 4;

    public static bool IsVertical(this Direction d) => ((uint)d & ~1u) == 6;

    public static bool IsForward(this Direction d) => ((uint)d & ~2u) == 4;

    public static bool IsBackward(this Direction d) => ((uint)d & ~2u) == 5;

    public static Direction Reverse(this Direction d) => (Direction)((uint)d ^ 1);

    /// <summary>Parses "ltr"/"rtl"/"ttb"/"btt" by first letter, like <c>hb_direction_from_string</c>.</summary>
    public static Direction Parse(ReadOnlySpan<char> s)
    {
        if (s.IsEmpty)
        {
            return Direction.Invalid;
        }
        return char.ToLowerInvariant(s[0]) switch
        {
            'l' => Direction.LeftToRight,
            'r' => Direction.RightToLeft,
            't' => Direction.TopToBottom,
            'b' => Direction.BottomToTop,
            _ => Direction.Invalid,
        };
    }

    /// <summary><c>hb_direction_to_string</c>: "ltr", "rtl", "ttb", "btt" or "invalid".</summary>
    public static string ToHbString(this Direction d) => d switch
    {
        Direction.LeftToRight => "ltr",
        Direction.RightToLeft => "rtl",
        Direction.TopToBottom => "ttb",
        Direction.BottomToTop => "btt",
        _ => "invalid",
    };
}

/// <summary>An ISO 15924 script (<c>hb_script_t</c>): the tag with its first letter upper case, e.g. 'Arab'.</summary>
public readonly partial record struct Script(uint Tag)
{
    public static Script Invalid => default;
    public static readonly Script Common = FromIso("Zyyy");
    public static readonly Script Inherited = FromIso("Zinh");
    public static readonly Script Unknown = FromIso("Zzzz");
    public static readonly Script Arabic = FromIso("Arab");
    public static readonly Script Armenian = FromIso("Armn");
    public static readonly Script Bengali = FromIso("Beng");
    public static readonly Script Cyrillic = FromIso("Cyrl");
    public static readonly Script Devanagari = FromIso("Deva");
    public static readonly Script Georgian = FromIso("Geor");
    public static readonly Script Greek = FromIso("Grek");
    public static readonly Script Gujarati = FromIso("Gujr");
    public static readonly Script Gurmukhi = FromIso("Guru");
    public static readonly Script Hangul = FromIso("Hang");
    public static readonly Script Han = FromIso("Hani");
    public static readonly Script Hebrew = FromIso("Hebr");
    public static readonly Script Hiragana = FromIso("Hira");
    public static readonly Script Kannada = FromIso("Knda");
    public static readonly Script Katakana = FromIso("Kana");
    public static readonly Script Khmer = FromIso("Khmr");
    public static readonly Script Lao = FromIso("Laoo");
    public static readonly Script Latin = FromIso("Latn");
    public static readonly Script Malayalam = FromIso("Mlym");
    public static readonly Script Mongolian = FromIso("Mong");
    public static readonly Script Myanmar = FromIso("Mymr");
    public static readonly Script Nko = FromIso("Nkoo");
    public static readonly Script Oriya = FromIso("Orya");
    public static readonly Script PhagsPa = FromIso("Phag");
    public static readonly Script Sinhala = FromIso("Sinh");
    public static readonly Script Syriac = FromIso("Syrc");
    public static readonly Script Tamil = FromIso("Taml");
    public static readonly Script Telugu = FromIso("Telu");
    public static readonly Script Thaana = FromIso("Thaa");
    public static readonly Script Thai = FromIso("Thai");
    public static readonly Script Tibetan = FromIso("Tibt");
    public static readonly Script Mandaic = FromIso("Mand");
    public static readonly Script Manichaean = FromIso("Mani");
    public static readonly Script PsalterPahlavi = FromIso("Phlp");
    public static readonly Script Adlam = FromIso("Adlm");
    public static readonly Script HanifiRohingya = FromIso("Rohg");
    public static readonly Script Sogdian = FromIso("Sogd");
    public static readonly Script OldUyghur = FromIso("Ougr");
    public static readonly Script Chakma = FromIso("Cakm");
    public static readonly Script Javanese = FromIso("Java");
    public static readonly Script Kaithi = FromIso("Kthi");
    public static readonly Script Myanmar2 = FromIso("Mymr");

    public static Script FromIso(string tag) => new(((uint)tag[0] << 24) | ((uint)tag[1] << 16) | ((uint)tag[2] << 8) | tag[3]);

    public static Script FromUnicode(UnicodeScript script) => new(UnicodeScripts.GetIsoTag(script));

    /// <summary>Port of <c>hb_script_from_iso15924_tag</c>.</summary>
    public static Script FromIso15924Tag(uint tag)
    {
        if (tag == 0)
        {
            return Invalid;
        }
        tag = (tag & 0xDFDFDFDFu) | 0x00202020u;
        switch (tag)
        {
            case 0x4172616E: return Arabic; // Aran
            case 0x43797273: return Cyrillic; // Cyrs
            case 0x47656F6B: return Georgian; // Geok
            case 0x48616E73: return Han; // Hans
            case 0x48616E74: return Han; // Hant
            case 0x4A616D6F: return Hangul; // Jamo
            case 0x4C617466: return Latin; // Latf
            case 0x4C617467: return Latin; // Latg
            case 0x53797265: return Syriac; // Syre
            case 0x5379726A: return Syriac; // Syrj
            case 0x5379726E: return Syriac; // Syrn
            default: break;
        }
        return (tag & 0xE0E0E0E0u) == 0x40606060u ? new Script(tag) : Unknown;
    }

    /// <summary>Port of <c>hb_script_from_string</c>.</summary>
    public static Script Parse(ReadOnlySpan<char> s) => FromIso15924Tag(HarfBuzz.Tag.FromString(s).Value);

    /// <summary>Port of <c>hb_script_get_horizontal_direction</c>.</summary>
    public Direction HorizontalDirection
    {
        get
        {
            if (Contains(s_rtlScripts, Tag))
            {
                return Direction.RightToLeft;
            }
            return Contains(s_bidiScripts, Tag) ? Direction.Invalid : Direction.LeftToRight;
        }
    }

    // A plain binary search: Array.BinarySearch goes through the generic comparer helpers (once per shaping call).
    private static bool Contains(uint[] sorted, uint tag)
    {
        int lo = 0, hi = sorted.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint v = sorted[mid];
            if (v == tag)
            {
                return true;
            }
            if (v < tag)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return false;
    }

    private static uint[] SortedTags(params ReadOnlySpan<string> tags)
    {
        var result = new uint[tags.Length];
        for (int i = 0; i < tags.Length; i++)
        {
            result[i] = HarfBuzz.Tag.FromString(tags[i]).Value;
        }
        Array.Sort(result);
        return result;
    }

    private static readonly uint[] s_rtlScripts = SortedTags("Arab", "Hebr", "Syrc", "Thaa", "Cprt", "Khar", "Phnx", "Nkoo", "Lydi",
        "Avst", "Armi", "Phli", "Prti", "Sarb", "Orkh", "Samr", "Mand", "Merc", "Mero",
        "Mani", "Mend", "Nbat", "Narb", "Palm", "Phlp", "Hatr", "Adlm", "Rohg", "Sogo",
        "Sogd", "Elym", "Chrs", "Yezi", "Ougr", "Gara", "Sidt");

    private static readonly uint[] s_bidiScripts = SortedTags("Hung", "Ital", "Runr", "Tfng");

    public override string ToString() => Tag == 0 ? "" : new string([(char)(Tag >> 24), (char)((Tag >> 16) & 0xFF), (char)((Tag >> 8) & 0xFF), (char)(Tag & 0xFF)]);
}

/// <summary>A BCP 47 language (<c>hb_language_t</c>), canonicalized to lower case with '-' separators.</summary>
public readonly record struct Language
{
    private Language(string? value) => Value = value;

    /// <summary>The canonical tag, or null for <see cref="Invalid"/>.</summary>
    public string? Value { get; }

    public static Language Invalid => default;

    /// <summary>The process default language (<c>hb_language_get_default</c>); "c" like the C locale.</summary>
    public static Language Default { get; set; } = FromString("c");

    public bool IsInvalid => Value is null;

    /// <summary>Port of <c>hb_language_from_string</c>.</summary>
    public static Language FromString(ReadOnlySpan<char> s)
    {
        if (s.IsEmpty)
        {
            return Invalid;
        }
        Span<char> buf = s.Length <= 255 ? stackalloc char[s.Length] : new char[255];
        int n = 0;
        foreach (char c in s)
        {
            if (n == buf.Length)
            {
                break;
            }
            char m = Canon(c);
            if (m == '\0')
            {
                break;
            }
            buf[n++] = m;
        }
        return n == 0 ? Invalid : new Language(new string(buf[..n]));
    }

    internal static char Canon(char c) => c switch
    {
        >= 'a' and <= 'z' => c,
        >= 'A' and <= 'Z' => (char)(c + 32),
        >= '0' and <= '9' => c,
        '-' or '_' => '-',
        _ => '\0',
    };

    /// <summary><c>hb_language_matches</c>: whether this language is <paramref name="specific"/> or a
    /// prefix of it at a '-' boundary ("en" matches "en-us").</summary>
    public bool Matches(Language specific)
    {
        if (this == specific)
        {
            return true;
        }
        if (Value is null || specific.Value is null)
        {
            return false;
        }
        string l = Value, s = specific.Value;
        return l.Length <= s.Length && s.StartsWith(l, StringComparison.Ordinal) && (s.Length == l.Length || s[l.Length] == '-');
    }

    public override string ToString() => Value ?? "";
}

/// <summary>A font feature setting (<c>hb_feature_t</c>).</summary>
public readonly record struct Feature(Tag Tag, uint Value, uint Start = Feature.GlobalStart, uint End = Feature.GlobalEnd)
{
    public const uint GlobalStart = 0;
    public const uint GlobalEnd = uint.MaxValue;

    /// <summary>Port of <c>hb_feature_from_string</c> (CSS and HarfBuzz syntax).</summary>
    public static bool TryParse(ReadOnlySpan<char> s, out Feature feature)
    {
        feature = default;
        var p = new Parser(s);
        uint value;
        if (p.Char('-'))
        {
            value = 0;
        }
        else
        {
            p.Char('+');
            value = 1;
        }
        if (!p.Tag(out Tag tag))
        {
            return false;
        }
        p.Space();
        uint start = GlobalStart, end = GlobalEnd;
        if (p.Char('['))
        {
            bool hasStart = p.UInt(out start);
            if (p.Char(':') || p.Char(';'))
            {
                if (!p.UInt(out end))
                {
                    end = GlobalEnd;
                }
            }
            else if (hasStart)
            {
                end = start + 1;
            }
            if (!hasStart)
            {
                start = GlobalStart;
            }
            if (!p.Char(']'))
            {
                return false;
            }
        }
        bool hadEqual = p.Char('=');
        bool hadValue = false;
        if (p.Int(out int v))
        {
            value = (uint)v;
            hadValue = true;
        }
        else if (p.Bool(out uint b))
        {
            value = b;
            hadValue = true;
        }
        if (hadEqual && !hadValue)
        {
            return false;
        }
        p.Space();
        if (!p.AtEnd)
        {
            return false;
        }
        feature = new Feature(tag, value, start, end);
        return true;
    }

    public static Feature Parse(ReadOnlySpan<char> s) =>
        TryParse(s, out var f) ? f : throw new FormatException($"Invalid feature '{s}'.");

    public bool IsGlobal => Start == GlobalStart && End == GlobalEnd;

    /// <summary><c>hb_feature_to_string</c>: the syntax <see cref="TryParse"/> reads ("-liga", "kern[3:5]=2").</summary>
    public override string ToString()
    {
        var sb = new System.Text.StringBuilder();
        if (Value == 0)
        {
            sb.Append('-');
        }
        sb.Append(Tag.ToString().TrimEnd(' '));
        if (!IsGlobal)
        {
            sb.Append('[');
            if (Start != 0)
            {
                sb.Append(Start);
            }
            if (End != unchecked(Start + 1))
            {
                sb.Append(':');
                if (End != GlobalEnd)
                {
                    sb.Append(End);
                }
            }
            sb.Append(']');
        }
        if (Value > 1)
        {
            sb.Append('=').Append(Value);
        }
        return sb.ToString();
    }
}

/// <summary>A font variation setting (<c>hb_variation_t</c>).</summary>
public readonly record struct Variation(Tag Tag, float Value)
{
    /// <summary>Port of <c>hb_variation_from_string</c>.</summary>
    public static bool TryParse(ReadOnlySpan<char> s, out Variation variation)
    {
        variation = default;
        var p = new Parser(s);
        if (!p.Tag(out Tag tag))
        {
            return false;
        }
        p.Space();
        p.Char('=');
        p.Space();
        if (!p.Double(out double value))
        {
            return false;
        }
        p.Space();
        if (!p.AtEnd)
        {
            return false;
        }
        variation = new Variation(tag, (float)value);
        return true;
    }

    /// <summary><c>hb_variation_to_string</c>: "wght=500" (the value as C's %g prints it).</summary>
    public override string ToString() =>
        Tag.ToString().TrimEnd(' ') + "=" + FormatG((double)Value);

    /// <summary>printf's %g: six significant digits, trailing zeros dropped.</summary>
    internal static string FormatG(double v)
    {
        string s = v.ToString("G6", System.Globalization.CultureInfo.InvariantCulture);
        int e = s.IndexOf('E');
        if (e < 0)
        {
            return s;
        }
        // .NET writes 1E+06 / 1E-05; C writes 1e+06 / 1e-05 (at least two exponent digits).
        string mantissa = s[..e];
        char sign = s[e + 1];
        string digits = s[(e + 2)..].TrimStart('0').PadLeft(2, '0');
        return mantissa + "e" + sign + digits;
    }
}

/// <summary>The small recursive-descent helpers of hb-common.cc.</summary>
internal ref struct Parser(ReadOnlySpan<char> s)
{
    private readonly ReadOnlySpan<char> _s = s;
    private int _p;

    public readonly bool AtEnd => _p >= _s.Length;

    public void Space()
    {
        while (_p < _s.Length && _s[_p] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
        {
            _p++;
        }
    }

    public bool Char(char c)
    {
        Space();
        if (_p >= _s.Length || _s[_p] != c)
        {
            return false;
        }
        _p++;
        return true;
    }

    public bool Tag(out Tag tag)
    {
        tag = default;
        Space();
        char quote = '\0';
        if (_p < _s.Length && _s[_p] is '\'' or '"')
        {
            quote = _s[_p++];
        }
        int start = _p;
        while (_p < _s.Length && _s[_p] != ' ' && _s[_p] != '=' && _s[_p] != '[' && _s[_p] != quote)
        {
            _p++;
        }
        int len = _p - start;
        if (len == 0 || len > 4)
        {
            return false;
        }
        tag = HarfBuzz.Tag.FromString(_s.Slice(start, len));
        if (quote != '\0')
        {
            if (len != 4 || _p >= _s.Length || _s[_p] != quote)
            {
                return false;
            }
            _p++;
        }
        return true;
    }

    public bool UInt(out uint value)
    {
        value = 0;
        int save = _p;
        if (!Int(out int v))
        {
            _p = save;
            return false;
        }
        value = (uint)v;
        return true;
    }

    /// <summary>
    /// <c>hb_parse_int</c> (hb-number.cc): spaces, an optional sign and decimal digits; a value past the int range is a
    /// failure (not clamped). On failure nothing is consumed.
    /// </summary>
    public bool Int(out int value)
    {
        value = 0;
        int p = _p;
        while (p < _s.Length && _s[p] is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
        {
            p++;
        }
        bool neg = false;
        if (p < _s.Length && _s[p] is '+' or '-')
        {
            neg = _s[p] == '-';
            p++;
        }
        // _hb_scan_digits: a 64-bit accumulator that notes overflow and keeps reading digits.
        const ulong Cutoff = ulong.MaxValue / 10, Cutlim = ulong.MaxValue % 10;
        ulong v = 0;
        bool any = false, overflow = false;
        for (; p < _s.Length && char.IsAsciiDigit(_s[p]); p++)
        {
            ulong d = (ulong)(_s[p] - '0');
            any = true;
            if (v > Cutoff || (v == Cutoff && d > Cutlim))
            {
                overflow = true;
            }
            else
            {
                v = (v * 10) + d;
            }
        }
        ulong limit = neg ? (ulong)int.MaxValue + 1 : int.MaxValue;
        if (!any || overflow || v > limit)
        {
            return false;
        }
        value = (int)(neg ? -(long)v : (long)v);
        _p = p;
        return true;
    }

    public bool Bool(out uint value)
    {
        value = 0;
        Space();
        int start = _p;
        while (_p < _s.Length && char.IsAsciiLetter(_s[_p]))
        {
            _p++;
        }
        var word = _s[start.._p];
        if (word.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            value = 1;
            return true;
        }
        if (word.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            value = 0;
            return true;
        }
        _p = start;
        return false;
    }

    /// <summary><c>hb_parse_double</c>: HarfBuzz's own number parser and rounding.</summary>
    public bool Double(out double value) => HbNumberParser.ParseDouble(_s, ref _p, out value);
}

/// <summary>A small Bloom-like filter over glyph ids (<c>hb_set_digest_t</c>).</summary>
internal struct SetDigest
{
    private ulong _m0, _m1, _m2;

    public static SetDigest Full => new() { _m0 = ulong.MaxValue, _m1 = ulong.MaxValue, _m2 = ulong.MaxValue };

    public void Add(uint g)
    {
        _m0 |= 1UL << (int)((g >> 4) & 63);
        _m1 |= 1UL << (int)(g & 63);
        _m2 |= 1UL << (int)((g >> 6) & 63);
    }

    public void AddRange(uint a, uint b)
    {
        _m0 = AddRange(_m0, a, b, 4);
        _m1 = AddRange(_m1, a, b, 0);
        _m2 = AddRange(_m2, a, b, 6);
    }

    private static ulong AddRange(ulong m, uint a, uint b, int shift)
    {
        if (((b >> shift) - (a >> shift)) >= 63)
        {
            return ulong.MaxValue;
        }
        ulong ma = 1UL << (int)((a >> shift) & 63);
        ulong mb = 1UL << (int)((b >> shift) & 63);
        return m | (mb + (mb - ma) - (mb < ma ? 1UL : 0UL));
    }

    public void Union(in SetDigest o)
    {
        _m0 |= o._m0;
        _m1 |= o._m1;
        _m2 |= o._m2;
    }

    /// <summary>
    /// The first index from <paramref name="start"/> whose glyph may be in the set and has a bit of
    /// <paramref name="mask"/>, or the length: the lookup loops' scan, kept small so it stays in registers.
    /// </summary>
    public readonly int FindFirst(ReadOnlySpan<GlyphInfo> info, int start, uint mask)
    {
        ulong m0 = _m0, m1 = _m1, m2 = _m2;
        int j = start;
        for (; (uint)j < (uint)info.Length; j++)
        {
            uint g = info[j].Codepoint;
            if ((m0 & (1UL << (int)((g >> 4) & 63))) != 0 && (m1 & (1UL << (int)(g & 63))) != 0 && (m2 & (1UL << (int)((g >> 6) & 63))) != 0
                && (info[j].Mask & mask) != 0)
            {
                return j;
            }
        }
        return Math.Max(j, start);
    }

    public readonly bool MayHave(uint g) =>
        (_m0 & (1UL << (int)((g >> 4) & 63))) != 0 && (_m1 & (1UL << (int)(g & 63))) != 0 && (_m2 & (1UL << (int)((g >> 6) & 63))) != 0;

    public readonly bool MayIntersect(in SetDigest o) => (_m0 & o._m0) != 0 && (_m1 & o._m1) != 0 && (_m2 & o._m2) != 0;
}

/// <summary>C math helpers with C semantics.</summary>
internal static class HbMath
{
    /// <summary>HarfBuzz's <c>roundf</c> (<c>_hb_roundf</c>, hb-algs.hh): <c>floor (x + .5)</c>, rounding towards +infinity.</summary>
    public static float RoundF(float v) => (float)Math.Floor((double)v + 0.5);

    /// <summary>The double overload of <c>_hb_roundf</c>.</summary>
    public static double RoundF(double v) => Math.Floor(v + 0.5);

    /// <summary><c>hb_clamp_to&lt;hb_position_t&gt; (roundf (v))</c>.</summary>
    public static int RoundToPosition(float v)
    {
        float r = RoundF(v);
        return r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : float.IsNaN(r) ? 0 : (int)r;
    }
}
