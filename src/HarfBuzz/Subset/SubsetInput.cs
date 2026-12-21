// Port of hb-subset-input.cc / hb-subset-input.hh (hb_subset_input_t).
namespace HarfBuzz.Subset;

/// <summary><c>hb_subset_flags_t</c>.</summary>
[Flags]
public enum SubsetFlags : uint
{
    Default = 0,
    NoHinting = 0x1,
    RetainGids = 0x2,
    Desubroutinize = 0x4,
    NameLegacy = 0x8,
    SetOverlapsFlag = 0x10,
    PassthroughUnrecognized = 0x20,
    NotdefOutline = 0x40,
    GlyphNames = 0x80,
    NoPruneUnicodeRanges = 0x100,
    NoLayoutClosure = 0x200,
    OptimizeIupDeltas = 0x400,
    NoBidiClosure = 0x800,
    IftbRequirements = 0x1000,
    RetainNumGlyphs = 0x2000,
    DowngradeCff2 = 0x4000,
    CffIdentityCharset = 0x8000,
}

/// <summary><c>hb_subset_sets_t</c>.</summary>
public enum SubsetSets
{
    GlyphIndex = 0,
    Unicode,
    NoSubsetTableTag,
    DropTableTag,
    NameId,
    NameLangId,
    LayoutFeatureTag,
    LayoutScriptTag,
}

/// <summary>An axis range for partial instancing (<c>Triple</c>): minimum, default ("middle") and maximum.</summary>
public readonly record struct AxisRange(float Minimum, float Middle, float Maximum)
{
    public static AxisRange Pin(float v) => new(v, v, v);
    public bool IsPoint => Minimum == Middle && Middle == Maximum;
}

/// <summary>
/// What to keep in a subset (<c>hb_subset_input_t</c>): code points, glyphs, name ids and languages,
/// layout features and scripts, tables to drop or pass through, flags and axis locations.
/// </summary>
public sealed class SubsetInput
{
    private readonly Set[] _sets = new Set[8];

    /// <summary><c>hb_subset_input_create_or_fail</c> with HarfBuzz's defaults.</summary>
    public SubsetInput()
    {
        for (int i = 0; i < _sets.Length; i++) _sets[i] = new Set();
        Flags = SubsetFlags.Default;
        NameIds.AddRange(0, 6);
        NameLanguages.Add(0x0409);
        foreach (string t in DefaultDropTables) DropTables.Add(Tag.Create(t).Value);
        foreach (string t in DefaultNoSubsetTables) NoSubsetTables.Add(Tag.Create(t).Value);
        foreach (string t in DefaultLayoutFeatures) LayoutFeatures.Add(Tag.Create(t).Value);
        LayoutScripts.Invert();
    }

    private static readonly string[] DefaultDropTables =
    [
        "morx", "mort", "kerx", "kern",
        "JSTF", "DSIG", "EBDT", "EBLC", "EBSC", "SVG ", "PCLT", "LTSH",
        "Feat", "Glat", "Gloc", "Silf", "Sill",
    ];

    private static readonly string[] DefaultNoSubsetTables = ["gasp", "fpgm", "prep", "VDMX", "DSIG"];

    private static readonly string[] DefaultLayoutFeatures =
    [
        "rvrn", "ccmp", "liga", "locl", "mark", "mkmk", "rlig",
        "frac", "numr", "dnom",
        "calt", "clig", "curs", "kern", "rclt",
        "valt", "vert", "vkrn", "vpal", "vrt2",
        "ltra", "ltrm",
        "rtla", "rtlm",
        "rand",
        "jalt",
        "chws", "vchw", "halt", "vhal", "palt",
        "Harf", "HARF", "Buzz", "BUZZ",
        "init", "medi", "fina", "isol", "med2", "fin2", "fin3", "cswh", "mset", "stch",
        "ljmo", "vjmo", "tjmo",
        "abvs", "blws", "abvm", "blwm",
        "nukt", "akhn", "rphf", "rkrf", "pref", "blwf", "half", "abvf", "pstf", "cfar", "vatu", "cjct",
        "init", "pres", "abvs", "blws", "psts", "haln", "dist", "abvm", "blwm",
    ];

    /// <summary><c>hb_subset_input_set</c>.</summary>
    public Set GetSet(SubsetSets which) => _sets[(int)which];

    public Set Glyphs => _sets[(int)SubsetSets.GlyphIndex];
    public Set Unicodes => _sets[(int)SubsetSets.Unicode];
    public Set NoSubsetTables => _sets[(int)SubsetSets.NoSubsetTableTag];
    public Set DropTables => _sets[(int)SubsetSets.DropTableTag];
    public Set NameIds => _sets[(int)SubsetSets.NameId];
    public Set NameLanguages => _sets[(int)SubsetSets.NameLangId];
    public Set LayoutFeatures => _sets[(int)SubsetSets.LayoutFeatureTag];
    public Set LayoutScripts => _sets[(int)SubsetSets.LayoutScriptTag];

    public SubsetFlags Flags { get; set; }

    /// <summary>User-space axis locations (<c>axes_location</c>), keyed by axis tag.</summary>
    public Dictionary<uint, AxisRange> AxesLocation { get; } = [];

    /// <summary>A custom old → new glyph mapping (<c>hb_subset_input_old_to_new_glyph_mapping</c>).</summary>
    public Dictionary<uint, uint> GlyphMap { get; } = [];

    /// <summary>Name table overrides: (platform, encoding, language, name id) → UTF-8 bytes; empty removes.</summary>
    public Dictionary<(ushort Platform, ushort Encoding, ushort Language, ushort NameId), byte[]> NameTableOverrides { get; } = [];

    /// <summary>
    /// <c>hb_subset_input_override_name_table</c>: replaces (or with empty <paramref name="utf8"/>, removes) a name
    /// record. Returns false when a Macintosh (platform 1) string is not ASCII.
    /// </summary>
    public bool OverrideNameTable(ushort nameId, ushort platformId, ushort encodingId, ushort languageId, ReadOnlySpan<byte> utf8)
    {
        if (platformId == 1)
        {
            foreach (byte b in utf8)
            {
                if (b >= 0x80) return false;
            }
        }
        NameTableOverrides[(platformId, encodingId, languageId, nameId)] = utf8.ToArray();
        return true;
    }

    /// <summary><c>hb_subset_input_override_name_table</c> with a string (null removes the record).</summary>
    public bool OverrideNameTable(ushort nameId, ushort platformId, ushort encodingId, ushort languageId, string? name) =>
        OverrideNameTable(nameId, platformId, encodingId, languageId, name is null ? [] : System.Text.Encoding.UTF8.GetBytes(name));

    internal bool AttachAcceleratorData { get; set; }

    /// <summary>Always use long loca offsets (<c>force_long_loca</c>).</summary>
    public bool ForceLongLoca { get; set; }

    /// <summary><c>hb_subset_input_keep_everything</c>.</summary>
    public void KeepEverything()
    {
        foreach (SubsetSets s in (ReadOnlySpan<SubsetSets>)[SubsetSets.Unicode, SubsetSets.GlyphIndex, SubsetSets.NameId,
                     SubsetSets.NameLangId, SubsetSets.LayoutFeatureTag, SubsetSets.LayoutScriptTag])
        {
            Set set = GetSet(s);
            set.Clear();
            set.Invert();
        }
        DropTables.Clear();
        Flags = SubsetFlags.NotdefOutline | SubsetFlags.GlyphNames | SubsetFlags.NameLegacy |
                SubsetFlags.NoPruneUnicodeRanges | SubsetFlags.PassthroughUnrecognized;
    }

    /// <summary><c>hb_subset_input_pin_all_axes_to_default</c>.</summary>
    public bool PinAllAxesToDefault(Face face)
    {
        OT.Var.Fvar fvar = new(face);
        if (fvar.AxisCount == 0) return false;
        for (int i = 0; i < fvar.AxisCount; i++)
        {
            fvar.GetAxis(i, out _, out float def, out _);
            AxesLocation[fvar.AxisTag(i).Value] = AxisRange.Pin(def);
        }
        return true;
    }

    private readonly record struct AxisInfo(uint Tag, float Min, float Default, float Max);

    private static bool TryFindAxis(Face face, uint tag, out AxisInfo info)
    {
        OT.Var.Fvar fvar = new(face);
        for (int i = 0; i < fvar.AxisCount; i++)
        {
            if (fvar.AxisTag(i).Value != tag) continue;
            fvar.GetAxis(i, out float min, out float def, out float max);
            info = new AxisInfo(tag, min, def, max);
            return true;
        }
        info = default;
        return false;
    }

    /// <summary><c>hb_subset_input_pin_axis_to_default</c>.</summary>
    public bool PinAxisToDefault(Face face, Tag axisTag)
    {
        if (!TryFindAxis(face, axisTag.Value, out AxisInfo a)) return false;
        AxesLocation[a.Tag] = AxisRange.Pin(a.Default);
        return true;
    }

    /// <summary><c>hb_subset_input_pin_axis_location</c>.</summary>
    public bool PinAxisLocation(Face face, Tag axisTag, float value)
    {
        if (!TryFindAxis(face, axisTag.Value, out AxisInfo a)) return false;
        double v = Math.Clamp((double)value, a.Min, a.Max);
        AxesLocation[a.Tag] = AxisRange.Pin((float)v);
        return true;
    }

    /// <summary><c>hb_subset_input_set_axis_range</c>: NaN takes the axis' own value.</summary>
    public bool SetAxisRange(Face face, Tag axisTag, float min, float max, float def)
    {
        if (!TryFindAxis(face, axisTag.Value, out AxisInfo a)) return false;
        float mn = !float.IsNaN(min) ? min : a.Min;
        float mx = !float.IsNaN(max) ? max : a.Max;
        float df = !float.IsNaN(def) ? def : a.Default;
        if (mn > mx) return false;
        float newMin = Math.Clamp(mn, a.Min, a.Max);
        float newMax = Math.Clamp(mx, a.Min, a.Max);
        float newDef = Math.Clamp(df, newMin, newMax);
        AxesLocation[a.Tag] = new AxisRange(newMin, newDef, newMax);
        return true;
    }

    /// <summary><c>hb_subset_input_get_axis_range</c>.</summary>
    public bool TryGetAxisRange(Tag axisTag, out AxisRange range) => AxesLocation.TryGetValue(axisTag.Value, out range);

    /// <summary>
    /// <c>hb_subset_axis_range_from_string</c>: "v", "min:max", "min:def:max" (an empty part is NaN; parts past the
    /// third are ignored) or "drop" (NaNs). Numbers are read as <c>hb_parse_double</c> does: leading spaces skipped,
    /// the longest number prefix of each part.
    /// </summary>
    public static bool TryParseAxisRange(string s, out float min, out float max, out float def)
    {
        min = max = def = float.NaN;
        ReadOnlySpan<char> str = s;
        int end = str.Length, p = 0;
        int part = str.IndexOf(':');
        double v;
        if (part < 0)
        {
            if (s == "drop") return true;
            if (!HbNumberParser.ParseDouble(str, ref p, out v)) return false;
            min = def = max = (float)v;
            return true;
        }
        Span<float> values = stackalloc float[3];
        int count = 0;
        for (int i = 0; i < 3; i++)
        {
            count++;
            if (p == end || part == p)
            {
                values[i] = float.NaN;
                if (part < 0) break;
                p = part + 1;
                part = NextColon(str, p);
                continue;
            }
            int pieceEnd = part >= 0 ? part : end;
            if (!HbNumberParser.ParseDouble(str[..pieceEnd], ref p, out v)) return false;
            values[i] = (float)v;
            if (part < 0) break;
            p = part + 1;
            part = NextColon(str, p);
        }
        switch (count)
        {
            case 2:
                min = values[0];
                max = values[1];
                return true;
            case 3:
                min = values[0];
                def = values[1];
                max = values[2];
                return true;
            default:
                return false;
        }

        static int NextColon(ReadOnlySpan<char> str, int from)
        {
            int i = str[from..].IndexOf(':');
            return i < 0 ? -1 : from + i;
        }
    }

    /// <summary>
    /// <c>hb_subset_axis_range_to_string</c>: "min:def:max" of the axis' pinned or limited range in C's <c>%g</c>
    /// (the format <see cref="TryParseAxisRange"/> reads), or null when the input does not set the axis.
    /// </summary>
    public string? AxisRangeToString(Tag axisTag) =>
        AxesLocation.TryGetValue(axisTag.Value, out AxisRange r)
            ? $"{SubsetExperimental.FormatG(r.Minimum)}:{SubsetExperimental.FormatG(r.Middle)}:{SubsetExperimental.FormatG(r.Maximum)}"
            : null;
}
