// HarfBuzz 15.2's HB_EXPERIMENTAL_API subset entry points: hb_subset_input_to_string_or_fail (hb-subset-input.cc) and
// the raw CFF/CFF2 charstring accessors (hb-subset-table-cff.cc). They are marked [Experimental] (diagnostic
// HBEXP001) because upstream may change or drop them; callers opt in with `#pragma warning disable HBEXP001`.
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace HarfBuzz.Subset;

/// <summary>Diagnostic ids of the experimental (HB_EXPERIMENTAL_API) subset API.</summary>
public static class SubsetExperimental
{
    /// <summary>The <see cref="ExperimentalAttribute"/> diagnostic id of every HB_EXPERIMENTAL_API port.</summary>
    public const string DiagnosticId = "HBEXP001";

    /// <summary>
    /// <c>hb_subset_input_to_string_or_fail</c>: the <c>hb-subset</c> command line options equivalent to
    /// <paramref name="input"/> (sets that differ from the defaults, flags, the glyph map and the axis locations), or
    /// null for a null input.
    /// </summary>
    [Experimental(DiagnosticId)]
    public static string? InputToStringOrFail(SubsetInput? input)
    {
        if (input is null)
        {
            return null;
        }
        var sb = new StringBuilder();
        ReadOnlySpan<(SubsetFlags Flag, string Option)> flagOptions =
        [
            (SubsetFlags.NoHinting, "no-hinting"),
            (SubsetFlags.RetainGids, "retain-gids"),
            (SubsetFlags.Desubroutinize, "desubroutinize"),
            (SubsetFlags.NameLegacy, "name-legacy"),
            (SubsetFlags.SetOverlapsFlag, "set-overlaps-flag"),
            (SubsetFlags.PassthroughUnrecognized, "passthrough-tables"),
            (SubsetFlags.NotdefOutline, "notdef-outline"),
            (SubsetFlags.GlyphNames, "glyph-names"),
            (SubsetFlags.NoPruneUnicodeRanges, "no-prune-unicode-ranges"),
            (SubsetFlags.NoLayoutClosure, "no-layout-closure"),
            (SubsetFlags.OptimizeIupDeltas, "optimize"),
            (SubsetFlags.NoBidiClosure, "no-bidi-closure"),
            (SubsetFlags.IftbRequirements, "iftb-requirements"),
            (SubsetFlags.RetainNumGlyphs, "retain-num-glyphs"),
            (SubsetFlags.DowngradeCff2, "downgrade-cff2"),
        ];
        foreach (var (flag, option) in flagOptions)
        {
            if ((input.Flags & flag) != 0)
            {
                AppendArg(sb, "--" + option);
            }
        }

        var defaults = new SubsetInput();
        NumberSetArg(input, defaults, SubsetSets.Unicode, "unicodes", sb, hex: true);
        NumberSetArg(input, defaults, SubsetSets.GlyphIndex, "gids", sb, hex: false);
        NumberSetArg(input, defaults, SubsetSets.NameId, "name-IDs", sb, hex: false);
        NumberSetArg(input, defaults, SubsetSets.NameLangId, "name-languages", sb, hex: false);
        TagSetArg(input, defaults, SubsetSets.LayoutFeatureTag, "layout-features", sb);
        TagSetArg(input, defaults, SubsetSets.LayoutScriptTag, "layout-scripts", sb);
        TagSetArg(input, defaults, SubsetSets.DropTableTag, "drop-tables", sb);
        TagSetArg(input, defaults, SubsetSets.NoSubsetTableTag, "passthrough-tables", sb);

        if (input.GlyphMap.Count != 0)
        {
            var pairs = new StringBuilder();
            foreach (uint key in input.GlyphMap.Keys.Order())
            {
                if (pairs.Length != 0)
                {
                    pairs.Append(',');
                }
                pairs.Append(CultureInfo.InvariantCulture, $"{key}:{input.GlyphMap[key]}");
            }
            AppendArg(sb, "--gid-map=" + pairs);
        }

        if (input.AxesLocation.Count != 0)
        {
            var specs = new StringBuilder();
            foreach (uint tag in input.AxesLocation.Keys.Order())
            {
                AxisRange r = input.AxesLocation[tag];
                if (specs.Length != 0)
                {
                    specs.Append(',');
                }
                FormatTag(tag, specs);
                specs.Append('=');
                if (r.Minimum == r.Middle && r.Middle == r.Maximum)
                {
                    specs.Append(FormatG(r.Middle));
                }
                else if (float.IsNaN(r.Minimum) && float.IsNaN(r.Middle) && float.IsNaN(r.Maximum))
                {
                    specs.Append("drop");
                }
                else
                {
                    specs.Append(FormatG(r.Minimum)).Append(':').Append(FormatG(r.Middle)).Append(':').Append(FormatG(r.Maximum));
                }
            }
            AppendArg(sb, "--variations=" + specs);
        }
        return sb.ToString();
    }

    /// <summary><c>hb_subset_cff_get_charstring_data</c>: the raw CFF charstring of a glyph (empty if none).</summary>
    [Experimental(DiagnosticId)]
    public static ReadOnlyMemory<byte> CffGetCharstringData(Face face, uint glyph) => face.Ot.Cff1.CharStringData(glyph);

    /// <summary><c>hb_subset_cff_get_charstrings_index</c>: the raw CFF CharStrings INDEX (empty if invalid).</summary>
    [Experimental(DiagnosticId)]
    public static ReadOnlyMemory<byte> CffGetCharstringsIndex(Face face) => face.Ot.Cff1.CharStringsIndex();

    /// <summary><c>hb_subset_cff2_get_charstring_data</c>: the raw CFF2 charstring of a glyph (empty if none).</summary>
    [Experimental(DiagnosticId)]
    public static ReadOnlyMemory<byte> Cff2GetCharstringData(Face face, uint glyph) => face.Ot.Cff2.CharStringData(glyph);

    /// <summary><c>hb_subset_cff2_get_charstrings_index</c>: the raw CFF2 CharStrings INDEX (empty if invalid).</summary>
    [Experimental(DiagnosticId)]
    public static ReadOnlyMemory<byte> Cff2GetCharstringsIndex(Face face) => face.Ot.Cff2.CharStringsIndex();

    private static void AppendArg(StringBuilder sb, string arg)
    {
        if (sb.Length != 0)
        {
            sb.Append(' ');
        }
        sb.Append(arg);
    }

    private static bool IsDefault(Set set, Set defaultSet) => set.IsInverted == defaultSet.IsInverted && set.IsEqual(defaultSet);

    private static void NumberSetArg(SubsetInput input, SubsetInput defaults, SubsetSets which, string name, StringBuilder sb, bool hex)
    {
        if (!IsDefault(input.GetSet(which), defaults.GetSet(which)))
        {
            SetArg(input.GetSet(which), name, sb, (s, o) => FormatNumberSet(s, o, hex));
        }
    }

    private static void TagSetArg(SubsetInput input, SubsetInput defaults, SubsetSets which, string name, StringBuilder sb)
    {
        if (!IsDefault(input.GetSet(which), defaults.GetSet(which)))
        {
            SetArg(input.GetSet(which), name, sb, FormatTagSet);
        }
    }

    /// <summary><c>_format_set_arg</c>.</summary>
    private static void SetArg(Set set, string name, StringBuilder sb, Action<Set, StringBuilder> formatter)
    {
        if (set.IsInverted)
        {
            Set excluded = set.Copy();
            excluded.Invert();
            AppendArg(sb, "--" + name + "=*");
            if (!excluded.IsEmpty)
            {
                var formatted = new StringBuilder();
                formatter(excluded, formatted);
                if (formatted.Length != 0)
                {
                    AppendArg(sb, "--" + name + "-=" + formatted);
                }
            }
        }
        else if (set.IsEmpty)
        {
            AppendArg(sb, "--" + name + "-=*");
        }
        else
        {
            var formatted = new StringBuilder();
            formatter(set, formatted);
            if (formatted.Length != 0)
            {
                AppendArg(sb, "--" + name + "=" + formatted);
            }
        }
    }

    private static void FormatNumberSet(Set set, StringBuilder o, bool hex)
    {
        uint first = Set.Invalid, last = Set.Invalid;
        bool firstRange = true;
        string fmt = hex ? "X" : "D";
        while (set.NextRange(ref first, ref last))
        {
            if (!firstRange)
            {
                o.Append(',');
            }
            firstRange = false;
            o.Append(first.ToString(fmt, CultureInfo.InvariantCulture));
            if (first != last)
            {
                o.Append('-').Append(last.ToString(fmt, CultureInfo.InvariantCulture));
            }
        }
    }

    private static void FormatTagSet(Set set, StringBuilder o)
    {
        bool firstTag = true;
        foreach (uint tag in set)
        {
            if (!firstTag)
            {
                o.Append(',');
            }
            firstTag = false;
            FormatTag(tag, o);
        }
    }

    /// <summary><c>_format_tag</c>: trailing spaces trimmed, anything but [A-Za-z0-9_-] replaced by '_'.</summary>
    private static void FormatTag(uint tag, StringBuilder o)
    {
        Span<char> buf = [(char)(byte)(tag >> 24), (char)(byte)(tag >> 16), (char)(byte)(tag >> 8), (char)(byte)tag];
        int len = 4;
        while (len > 0 && buf[len - 1] == ' ')
        {
            len--;
        }
        for (int i = 0; i < len; i++)
        {
            char c = buf[i];
            o.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        }
    }

    /// <summary>C's <c>%g</c> (6 significant digits, trailing zeros removed, two-digit exponent minimum).</summary>
    internal static string FormatG(double v)
    {
        if (double.IsNaN(v))
        {
            return double.IsNegative(v) ? "-nan" : "nan";
        }
        if (double.IsInfinity(v))
        {
            return v < 0 ? "-inf" : "inf";
        }
        if (v == 0)
        {
            return double.IsNegative(v) ? "-0" : "0";
        }
        // The exponent after rounding to 6 significant digits.
        string e = v.ToString("E5", CultureInfo.InvariantCulture);
        int x = int.Parse(e.AsSpan(e.IndexOf('E') + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        if (x is >= -4 and < 6)
        {
            string f = v.ToString("F" + (5 - x).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return f.Contains('.') ? f.TrimEnd('0').TrimEnd('.') : f;
        }
        string mantissa = e[..e.IndexOf('E')];
        if (mantissa.Contains('.'))
        {
            mantissa = mantissa.TrimEnd('0').TrimEnd('.');
        }
        return mantissa + "e" + (x < 0 ? "-" : "+") + Math.Abs(x).ToString("00", CultureInfo.InvariantCulture);
    }
}
