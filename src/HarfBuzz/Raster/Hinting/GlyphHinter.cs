// Port of swash 0.2.10 scale/hinting_cache.rs (the 8-entry LRU of hinting instances) and of the parts of
// skrifa 0.40 outline/hint.rs (HintingInstance) that swash's options reach: Engine::AutoFallback picks
// the TrueType interpreter for glyf fonts with hinting instructions, CFF hinting for CFF fonts and the
// automatic hinter otherwise.
using System.Runtime.CompilerServices;
using HarfBuzz.Raster.Hinting.AutoHint;
using HarfBuzz.Raster.Hinting.Cff;
using HarfBuzz.Raster.Hinting.TrueType;

namespace HarfBuzz.Raster.Hinting;

/// <summary>How <see cref="GlyphRasterizer"/> fits glyph outlines to the pixel grid.</summary>
public enum GlyphHinting : byte
{
    /// <summary>Outlines are scaled exactly (the default).</summary>
    None,

    /// <summary>
    /// Hinted like swash/skrifa with <c>HintingMode::Smooth { lcd_subpixel: Horizontal, preserve_linear_metrics: true }</c>
    /// (what GPUI uses on Linux): the font's TrueType instructions in FreeType's v40 backward compatibility mode
    /// (vertical hinting only), CFF stem hinting, or, for TrueType fonts without instructions, skrifa's automatic
    /// hinter (FreeType's autofit).
    /// </summary>
    Smooth,
}

/// <summary>How the automatic hinter maps characters to glyphs for its glyph styles and metrics.</summary>
public enum AutohintShaping : byte
{
    /// <summary>
    /// skrifa's <c>ShaperMode::Nominal</c> (FreeType without HarfBuzz; swash 0.2.10, which GPUI uses, builds skrifa
    /// so): styles come from the character map, a cluster maps to its nominal glyph. The default.
    /// </summary>
    Nominal,

    /// <summary>
    /// skrifa's <c>ShaperMode::BestEffort</c> (its <c>autohint_shaping</c> feature): GSUB outputs reachable from a
    /// style's scripts and features get that style, and feature styles (small caps, superscripts, ...) take their
    /// blue zones from the feature's single substitutions.
    /// </summary>
    BestEffort,
}

/// <summary>
/// Produces hinted glyph outlines in pixels, caching up to eight hinting instances per outline format
/// (font, size, variation) like swash's <c>HintingCache</c>. Not thread-safe; <see cref="GlyphRasterizer"/>
/// owns one per instance.
/// </summary>
public sealed class GlyphHinter
{
    private const int MaxCachedInstances = 8;

    private readonly List<Entry> _glyfEntries = new(MaxCachedInstances);
    private readonly List<Entry> _cffEntries = new(MaxCachedInstances);
    private readonly CffGlyphDrawer _cffDrawer = new();
    private readonly CffSubfont _scratchSubfont = new();
    private ulong _serial;
    private readonly TtGlyphLoader _ttLoader = new();
    private AutoHinter? _autoHinter;

    // The last outline, so that bounds and rasterization of the same glyph hint it once.
    private readonly HintedOutline _last = new();
    private FontFace? _lastFace;
    private ushort _lastGlyph;
    private float _lastSize;
    private bool _lastOk;

    private static readonly ConditionalWeakTable<FontFace, FaceData> s_faces = new();

    private sealed class FaceData(FontFace face)
    {
        public readonly TtOutlines? Glyf = face.OutlineFormat == OutlineFormat.TrueType ? TtOutlines.TryCreate(face) : null;

        public readonly CffOutlines? Cff = face.OutlineFormat == OutlineFormat.Cff ? CffOutlines.TryCreate(face) : null;

        /// <summary>
        /// The normalized coordinates of the face's variation settings as swash computes them, empty at the
        /// default location (skrifa's effective coordinates).
        /// </summary>
        public readonly short[] Coords = EffectiveCoords(HintingCoords.Compute(face));

        private static short[] EffectiveCoords(short[] coords) => coords.AsSpan().ContainsAnyExcept((short)0) ? coords : [];

        private AutoHintFace? _auto, _autoShaped;

        /// <summary>The automatic hinter's state, for glyf fonts without hinting instructions (one per shaping mode).</summary>
        public AutoHintFace AutoHint(TtOutlines glyf, AutohintShaping shaping)
        {
            ref AutoHintFace? slot = ref shaping == AutohintShaping.BestEffort ? ref _autoShaped : ref _auto;
            if (Volatile.Read(ref slot) is { } auto)
            {
                return auto;
            }
            Interlocked.CompareExchange(ref slot, new AutoHintFace(face, glyf, Coords, shaping), null);
            return slot!;
        }
    }

    private AutohintShaping _autohintShaping;

    /// <summary>
    /// How the automatic hinter finds glyph styles and metrics glyphs: <see cref="AutohintShaping.Nominal"/> (the
    /// default, what swash 0.2.10 and so GPUI do) or skrifa's <c>autohint_shaping</c> GSUB-based coverage.
    /// </summary>
    public AutohintShaping AutohintShaping
    {
        get => _autohintShaping;
        set
        {
            _autohintShaping = value;
            _lastFace = null;
        }
    }

    private HintingMode _mode;

    /// <summary>
    /// The kind of rendering to hint for: <see cref="HintingMode.Subpixel"/> (the default, what swash and so GPUI do), or
    /// one of FreeType's load targets. Setting another mode drops the cached TrueType hinting instances.
    /// </summary>
    public HintingMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
            {
                return;
            }
            _mode = value;
            _lastFace = null;
            _glyfEntries.Clear();
        }
    }

    /// <summary>The normalized coordinates the hinter uses for <paramref name="face"/> (all axes; for tests).</summary>
    internal static short[] NormalizedCoords(FontFace face) => HintingCoords.Compute(face);

    private sealed class Entry
    {
        public FontFace? Face;
        public float Size;
        public ulong Serial;
        public bool Enabled;
        public readonly TtHintInstance Instance = new();
        public readonly List<CffSubfont> Subfonts = [];
    }

    /// <summary>
    /// Scales <paramref name="glyph"/> to <paramref name="pixelSize"/> pixels per em and hints it. The outline is
    /// in pixels with y up, relative to the glyph origin, and stays valid until the next call. Returns false when
    /// the glyph has no outline or the hinter does not support the font (then <paramref name="outline"/> is empty).
    /// </summary>
    public bool TryGetOutline(FontFace face, GlyphId glyph, float pixelSize, out HintedOutline outline)
    {
        ArgumentNullException.ThrowIfNull(face);
        outline = _last;
        if (ReferenceEquals(face, _lastFace) && glyph.Value == _lastGlyph && pixelSize == _lastSize)
        {
            return _lastOk;
        }
        _lastFace = face;
        _lastGlyph = glyph.Value;
        _lastSize = pixelSize;
        _lastOk = Draw(face, glyph, pixelSize, _last);
        return _lastOk;
    }

    /// <summary>True when <see cref="TryGetOutline"/> supports <paramref name="face"/>; otherwise callers draw it unhinted.</summary>
    public static bool Supports(FontFace face)
    {
        FaceData data = s_faces.GetValue(face, f => new FaceData(f));
        return data.Glyf is not null || data.Cff is not null;
    }

    private bool Draw(FontFace face, GlyphId glyph, float pixelSize, HintedOutline output)
    {
        FaceData data = s_faces.GetValue(face, f => new FaceData(f));
        output.Clear();
        if (data.Glyf is { } glyf)
        {
            // swash: a size of 0 (or a font without units per em) means unscaled.
            float? ppem = pixelSize > 0 ? pixelSize : null;
            if (!glyf.PreferInterpreter || _mode == HintingMode.Light)
            {
                // skrifa's Engine::AutoFallback: the automatic hinter for glyf fonts without instructions.
                _autoHinter ??= new AutoHinter();
                return _autoHinter.Draw(data.AutoHint(glyf, _autohintShaping), glyph.Value, glyf.UnitsPerEm > 0 ? ppem : null, HintingTarget.For(_mode), output);
            }
            Entry entry = GetEntry(_glyfEntries, face, pixelSize > 0 ? pixelSize : 0, glyf, null, data.Coords);
            if (!entry.Enabled)
            {
                return _ttLoader.Draw(glyf, glyph.Value, ppem, null, data.Coords, output);
            }
            return _ttLoader.Draw(glyf, glyph.Value, ppem, entry.Instance, data.Coords, output);
        }
        if (data.Cff is { } cff)
        {
            if (glyph.Value >= cff.GlyphCount)
            {
                return false;
            }
            float? ppem = pixelSize > 0 && cff.UnitsPerEm > 0 ? pixelSize : null;
            Entry entry = GetEntry(_cffEntries, face, pixelSize > 0 ? pixelSize : 0, null, cff, data.Coords);
            int subfontIndex = cff.SubfontIndex(glyph.Value);
            if (entry.Enabled)
            {
                return subfontIndex < entry.Subfonts.Count && _cffDrawer.Draw(cff, entry.Subfonts[subfontIndex], glyph.Value, data.Coords, true, output);
            }
            // Unhinted, as skrifa's draw_unhinted: a subfont for this glyph only.
            try
            {
                cff.SetupSubfont(_scratchSubfont, subfontIndex, ppem, data.Coords);
            }
            catch (Exception e) when (e is CffException or IndexOutOfRangeException or ArgumentOutOfRangeException)
            {
                return false;
            }
            return _cffDrawer.Draw(cff, _scratchSubfont, glyph.Value, data.Coords, false, output);
        }
        return false;
    }

    /// <summary>skrifa's <c>HintingInstance::reconfigure</c> for CFF: one subfont per font DICT; any failure disables hinting.</summary>
    private static bool ConfigureCff(Entry entry, CffOutlines cff, float? ppem, short[] coords)
    {
        int count = cff.SubfontCount;
        while (entry.Subfonts.Count < count)
        {
            entry.Subfonts.Add(new CffSubfont());
        }
        try
        {
            for (int i = 0; i < count; i++)
            {
                cff.SetupSubfont(entry.Subfonts[i], i, ppem, coords);
            }
        }
        catch (Exception e) when (e is CffException or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            entry.Subfonts.Clear();
            return false;
        }
        if (entry.Subfonts.Count > count)
        {
            entry.Subfonts.RemoveRange(count, entry.Subfonts.Count - count);
        }
        return true;
    }

    private Entry GetEntry(List<Entry> entries, FontFace face, float size, TtOutlines? glyf, CffOutlines? cff, short[] coords)
    {
        ulong foundSerial = ulong.MaxValue;
        int foundIndex = 0;
        Entry? entry = null;
        for (int i = 0; i < entries.Count; i++)
        {
            Entry e = entries[i];
            if (ReferenceEquals(e.Face, face) && e.Size == size)
            {
                entry = e;
                break;
            }
            if (e.Serial < foundSerial)
            {
                foundSerial = e.Serial;
                foundIndex = i;
            }
        }
        bool isCurrent = entry is not null;
        if (entry is null)
        {
            if (entries.Count < MaxCachedInstances)
            {
                entry = new Entry();
                entries.Add(entry);
            }
            else
            {
                entry = entries[foundIndex];
            }
        }
        _serial++;
        entry.Serial = _serial;
        if (!isCurrent)
        {
            entry.Face = face;
            entry.Size = size;
            // skrifa: an instance whose fpgm or prep fails is not created, and one whose prep disables
            // hinting draws unhinted; swash then draws unhinted either way.
            entry.Enabled = glyf is not null ? Configure(entry.Instance, glyf, size, coords, HintingTarget.For(_mode)) : ConfigureCff(entry, cff!, size > 0 && cff!.UnitsPerEm > 0 ? size : null, coords);
        }
        return entry;
    }

    /// <summary>skrifa's <c>HintingInstance::reconfigure</c> for the interpreter; false when hinting is disabled or fails.</summary>
    private static bool Configure(TtHintInstance instance, TtOutlines outlines, float size, short[] coords, HintingTarget target)
    {
        float? ppem = size > 0 ? size : null;
        int scale = outlines.ComputeHintedScale(ppem).Scale;
        int roundedPpem = (HintMath.Mul(scale, outlines.UnitsPerEm) + 32) >> 6;
        if (!instance.Reconfigure(outlines, scale, roundedPpem, target, coords, coords.Length))
        {
            return false;
        }
        return instance.IsEnabled;
    }
}
