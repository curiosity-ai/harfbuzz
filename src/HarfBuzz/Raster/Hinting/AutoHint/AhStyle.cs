// Port of skrifa 0.40 outline/autohint/style.rs (scripts, styles and the glyph style map) and the
// BlueZones flags of outline/autohint/metrics/blues.rs.
namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>Which algorithms hint a script (FreeType's writing systems: latin, cjk, indic).</summary>
internal enum ScriptGroup : byte
{
    Default,
    Cjk,
    Indic,
}

/// <summary>The zone(s) a blue string defines (FreeType's <c>AF_BLUE_PROPERTY_*</c>, as aflatin.h numbers them).</summary>
[Flags]
internal enum BlueZones : ushort
{
    None = 0,
    Top = 1 << 1,
    SubTop = 1 << 2,
    Neutral = 1 << 3,
    Adjustment = 1 << 4,
    XHeight = 1 << 5,
    Long = 1 << 6,
    Horizontal = 1 << 2,
    Right = Top,
}

internal static class BlueZonesExtensions
{
    public static bool IsTopLike(this BlueZones z) => (z & (BlueZones.Top | BlueZones.SubTop)) != BlueZones.None;

    public static bool IsTop(this BlueZones z) => (z & BlueZones.Top) != 0;

    public static bool IsSubTop(this BlueZones z) => (z & BlueZones.SubTop) != 0;

    public static bool IsNeutral(this BlueZones z) => (z & BlueZones.Neutral) != 0;

    public static bool IsXHeight(this BlueZones z) => (z & BlueZones.XHeight) != 0;

    public static bool IsLong(this BlueZones z) => (z & BlueZones.Long) != 0;

    public static bool IsHorizontal(this BlueZones z) => (z & BlueZones.Horizontal) != 0;

    public static bool IsRight(this BlueZones z) => (z & BlueZones.Right) != 0;

    public static BlueZones RetainTopLikeOrNeutral(this BlueZones z) => z & (BlueZones.Top | BlueZones.SubTop | BlueZones.Neutral);
}

/// <summary>A blue string: clusters of code points (split on spaces like Rust's <c>str::split(' ')</c>) and its zones.</summary>
internal sealed class BlueString(int[][] clusters, BlueZones zones)
{
    public readonly int[][] Clusters = clusters;
    public readonly BlueZones Zones = zones;
}

/// <summary>skrifa's <c>ScriptClass</c>.</summary>
internal sealed class ScriptClass(string name, ScriptGroup group, string tag, bool hintTopToBottom, int[][] stdChars, BlueString[] blues)
{
    public readonly string Name = name;
    public readonly ScriptGroup Group = group;
    public readonly string Tag = tag;

    /// <summary>True if outline edges are processed top to bottom.</summary>
    public readonly bool HintTopToBottom = hintTopToBottom;

    /// <summary>Clusters used to define the standard stem widths.</summary>
    public readonly int[][] StdChars = stdChars;

    public readonly BlueString[] Blues = blues;
}

/// <summary>skrifa's <c>StyleClass</c>: a script, possibly restricted to an OpenType feature's coverage.</summary>
internal sealed class StyleClass(string name, int index, ScriptClass script, string? feature)
{
    public readonly string Name = name;
    public readonly int Index = index;
    public readonly ScriptClass Script = script;
    public readonly string? Feature = feature;
}

/// <summary>The script and style of a glyph (skrifa's <c>GlyphStyle</c>).</summary>
internal readonly record struct GlyphStyle(ushort Value)
{
    public const ushort StyleIndexMask = 0xFF;
    public const ushort Unassigned = StyleIndexMask;
    public const ushort NonBase = 0x100;
    public const ushort Digit = 0x200;

    /// <summary>Marks a glyph output by a GSUB lookup while a style's coverage is computed (best-effort shaping).</summary>
    public const ushort FromGsubOutput = 0x8000;

    public static GlyphStyle Default => new(Unassigned);

    public bool IsUnassigned => (Value & StyleIndexMask) == Unassigned;

    public bool IsNonBase => (Value & NonBase) != 0;

    public bool IsDigit => (Value & Digit) != 0;

    /// <summary>The style index, or -1 when unassigned.</summary>
    public int StyleIndex => (Value & StyleIndexMask) != Unassigned ? Value & StyleIndexMask : -1;

    public StyleClass? StyleClass => StyleIndex is >= 0 and var i && i < AhTables.StyleClasses.Length ? AhTables.StyleClasses[i] : null;

    /// <summary>
    /// FreeType walks styles in order so earlier styles win; skrifa walks the cmap instead and replaces a style
    /// when the new index is lower, keeping the other bits (a mark may be assigned an already mapped style).
    /// </summary>
    public GlyphStyle MaybeAssign(GlyphStyle other) =>
        (other.Value & StyleIndexMask) <= (Value & StyleIndexMask) ? new((ushort)((Value & ~StyleIndexMask) | other.Value)) : this;

    public GlyphStyle WithFromGsubOutput() => new((ushort)(Value | FromGsubOutput));

    public GlyphStyle WithoutFromGsubOutput() => new((ushort)(Value & ~FromGsubOutput));

    /// <summary>
    /// <c>maybe_assign_gsub_output_style</c>: a glyph marked as GSUB output and not yet assigned takes
    /// <paramref name="style"/> (and loses the mark); returns whether it did.
    /// </summary>
    public bool MaybeAssignGsubOutputStyle(StyleClass style, out GlyphStyle result)
    {
        if ((Value & FromGsubOutput) != 0 && IsUnassigned)
        {
            ushort cleared = (ushort)(Value & ~FromGsubOutput);
            result = new((ushort)((cleared & ~StyleIndexMask) | style.Index));
            return true;
        }
        result = this;
        return false;
    }
}

/// <summary>
/// Maps glyphs to styles (skrifa's <c>GlyphStyleMap</c>) and tracks the styles in use, whose metrics are
/// computed on demand.
/// </summary>
/// <remarks>
/// swash builds skrifa without its <c>autohint_shaping</c> feature, so by default styles come from the character
/// map alone (<c>ShaperMode::Nominal</c>, FreeType without HarfBuzz); with <see cref="AutohintShaping.BestEffort"/>
/// the GSUB coverage passes (steps 1, 3a and 3b) run too.
/// </remarks>
internal sealed class GlyphStyleMap
{
    private const byte UnmappedStyle = 0xFF;

    private readonly GlyphStyle[] _styles;
    private readonly byte[] _metricsMap = new byte[AhTables.StyleClasses.Length];

    public int MetricsCount { get; private set; }

    public GlyphStyleMap(int glyphCount, AhCharmap charmap, AhShaper? shaper)
    {
        _styles = new GlyphStyle[glyphCount];
        _styles.AsSpan().Fill(GlyphStyle.Default);
        _metricsMap.AsSpan().Fill(UnmappedStyle);
        // The visited lookup set of the coverage passes (one bit per lookup).
        byte[] visited = new byte[shaper is null ? 0 : (shaper.LookupCount + 7) / 8];
        // Step 1: styles for glyphs covered by OpenType features (the nominal mode has no GSUB).
        if (shaper is not null)
        {
            foreach (StyleClass style in AhTables.StyleClasses)
            {
                if (style.Feature is not null && shaper.ComputeCoverage(style, defaultKind: false, _styles, visited))
                {
                    UseStyle(style.Index);
                }
            }
        }
        // Step 2: styles for glyphs in the cmap.
        var ranges = AhTables.StyleRanges;
        int rangeCount = ranges.Length / 3;
        int last = -1;
        var mappings = charmap.Mappings();
        while (mappings.MoveNext(out uint ch, out uint gid))
        {
            if (gid >= (uint)_styles.Length)
            {
                continue;
            }
            ref GlyphStyle style = ref _styles[gid];
            if (last >= 0 && ch >= ranges[last * 3] && ch <= ranges[last * 3 + 1])
            {
                style = style.MaybeAssign(new GlyphStyle((ushort)ranges[last * 3 + 2]));
                continue;
            }
            // binary_search_by(first.cmp(ch)): Ok(i) => i, Err(i) => i - 1 (saturating).
            int lo = 0, hi = rangeCount, ix = -1;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                uint first = ranges[mid * 3];
                if (first < ch)
                {
                    lo = mid + 1;
                }
                else if (first > ch)
                {
                    hi = mid;
                }
                else
                {
                    ix = mid;
                    break;
                }
            }
            if (ix < 0)
            {
                ix = Math.Max(lo - 1, 0);
            }
            if (ix >= rangeCount)
            {
                continue;
            }
            if (ch >= ranges[ix * 3] && ch <= ranges[ix * 3 + 1])
            {
                var rangeStyle = new GlyphStyle((ushort)ranges[ix * 3 + 2]);
                style = style.MaybeAssign(rangeStyle);
                if (rangeStyle.StyleIndex >= 0)
                {
                    UseStyle(rangeStyle.StyleIndex);
                }
                last = ix;
            }
        }
        if (shaper is not null)
        {
            // Step 3a: script coverage from GSUB.
            foreach (StyleClass style in AhTables.StyleClasses)
            {
                if (style.Feature is null && shaper.ComputeCoverage(style, defaultKind: false, _styles, visited))
                {
                    UseStyle(style.Index);
                }
            }
            // Step 3b: the "default" script, Latin in FreeType.
            StyleClass latin = AhTables.StyleClasses[AhTables.Latn];
            if (shaper.ComputeCoverage(latin, defaultKind: true, _styles, visited))
            {
                UseStyle(latin.Index);
            }
        }
        // Step 4: FreeType's fallback style for the remaining glyphs is Hani.
        bool needHani = false;
        for (int i = 0; i < _styles.Length; i++)
        {
            if (_styles[i].IsUnassigned)
            {
                _styles[i] = new GlyphStyle((ushort)((_styles[i].Value & ~GlyphStyle.StyleIndexMask) | AhTables.Hani));
                needHani = true;
            }
        }
        if (needHani)
        {
            UseStyle(AhTables.Hani);
        }
        // Step 5: mark ASCII digits.
        for (int c = '0'; c <= '9'; c++)
        {
            if (charmap.Map((uint)c) is var gid && gid != 0 && gid < (uint)_styles.Length)
            {
                _styles[gid] = new GlyphStyle((ushort)(_styles[gid].Value | GlyphStyle.Digit));
            }
        }
    }

    public int GlyphCount => _styles.Length;

    public bool TryGetStyle(int glyph, out GlyphStyle style)
    {
        if ((uint)glyph < (uint)_styles.Length)
        {
            style = _styles[glyph];
            return true;
        }
        style = default;
        return false;
    }

    /// <summary>The compacted metrics index of <paramref name="style"/>, or -1.</summary>
    public int MetricsIndex(GlyphStyle style)
    {
        int ix = style.StyleIndex;
        if (ix < 0 || ix >= _metricsMap.Length)
        {
            return -1;
        }
        byte mapped = _metricsMap[ix];
        return mapped != UnmappedStyle ? mapped : -1;
    }

    private void UseStyle(int styleIndex)
    {
        if (_metricsMap[styleIndex] == UnmappedStyle)
        {
            _metricsMap[styleIndex] = (byte)MetricsCount;
            MetricsCount++;
        }
    }
}
