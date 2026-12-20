// Port of hb-aat-layout.cc (feature mapping, hb_aat_layout_* entry points used by hb-ot-shape) and of
// the small AAT tables: hb-aat-layout-trak-table.hh, hb-aat-layout-ankr-table.hh,
// hb-aat-layout-feat-table.hh and hb-aat-ltag-table.hh.
using HarfBuzz.OT.Layout;
using HarfBuzz.OT.Shape;

namespace HarfBuzz.OT.Aat;

/// <summary><c>hb_aat_layout_feature_type_t</c> values used by the shaper.</summary>
internal static class AatFeatureType
{
    public const uint LetterCase = 3;
    public const uint CharacterAlternatives = 17;
    public const uint LanguageTagType = 39;
    public const uint LowerCase = 37;
}

/// <summary><c>hb_aat_layout_feature_selector_t</c> values used by the shaper.</summary>
internal static class AatFeatureSelector
{
    public const uint Invalid = 0xFFFF;
    public const uint SmallCaps = 3;
    public const uint LowerCaseSmallCaps = 1;
}

/// <summary><c>hb_aat_feature_mapping_t</c>.</summary>
internal readonly record struct AatFeatureMapping(uint OtFeatureTag, uint AatFeatureType, uint SelectorToEnable, uint SelectorToDisable)
{
    public AatFeatureMapping(string tag, uint type, uint enable, uint disable) : this(OtTags.T(tag), type, enable, disable)
    {
    }
}

/// <summary>The sanitized AAT tables of a face (the morx/mort/kerx/kern accelerators and the small tables).</summary>
internal sealed class AatFace
{
    public readonly MortMorx Morx;
    public readonly MortMorx Mort;
    public readonly ReadOnlyMemory<byte> Kerx;
    public readonly ReadOnlyMemory<byte> Kern;
    public readonly ReadOnlyMemory<byte> Ankr;
    public readonly Trak Trak;
    public readonly Feat Feat;
    public readonly bool HasStat;
    private readonly uint _numGlyphs;
    private AatSubtableAccel[]? _kerxAccel;
    private AatSubtableAccel[]? _kernAccel;

    /// <summary>The kerx subtable glyph sets (<c>kerx::accelerator_t::accel_data</c>).</summary>
    public AatSubtableAccel[] KerxAccel => _kerxAccel ?? Interlocked.CompareExchange(ref _kerxAccel, KerxTable.CreateAccel(Kerx.Span, KerxFlavor.Kerx, _numGlyphs), null) ?? _kerxAccel;

    /// <summary>The kern subtable glyph sets (<c>kern::accelerator_t::accel_data</c>).</summary>
    public AatSubtableAccel[] KernAccel => _kernAccel ?? Interlocked.CompareExchange(ref _kernAccel, KerxTable.CreateKernAccel(Kern.Span, _numGlyphs), null) ?? _kernAccel;

    public AatFace(Face face)
    {
        uint numGlyphs = (uint)face.GlyphCount;
        _numGlyphs = numGlyphs;
        ReadOnlyMemory<byte> morx = face.ReferenceTable(new Tag(OtTags.T("morx")));
        if (!MortMorx.Sanitize(morx.Span, extended: true, numGlyphs) || IsMorxBlocklisted(face, morx.Length))
        {
            morx = ReadOnlyMemory<byte>.Empty;
        }
        Morx = new MortMorx(morx, extended: true, numGlyphs);
        ReadOnlyMemory<byte> mort = face.ReferenceTable(new Tag(OtTags.T("mort")));
        if (!MortMorx.Sanitize(mort.Span, extended: false, numGlyphs))
        {
            mort = ReadOnlyMemory<byte>.Empty;
        }
        Mort = new MortMorx(mort, extended: false, numGlyphs);
        ReadOnlyMemory<byte> kerx = face.ReferenceTable(new Tag(OtTags.T("kerx")));
        Kerx = KerxTable.Sanitize(kerx.Span, KerxFlavor.Kerx, numGlyphs) ? kerx : ReadOnlyMemory<byte>.Empty;
        ReadOnlyMemory<byte> kern = face.ReferenceTable(new Tag(OtTags.Kern));
        Kern = KerxTable.SanitizeKern(kern.Span, numGlyphs) ? kern : ReadOnlyMemory<byte>.Empty;
        ReadOnlyMemory<byte> ankr = face.ReferenceTable(new Tag(OtTags.T("ankr")));
        Ankr = AnkrTable.Sanitize(ankr.Span, numGlyphs) ? ankr : ReadOnlyMemory<byte>.Empty;
        Trak = new Trak(face.ReferenceTable(new Tag(OtTags.T("trak"))));
        Feat = new Feat(face.ReferenceTable(new Tag(OtTags.T("feat"))));
        HasStat = R.U32(face.Table(OtTags.T("STAT")), 0) != 0;
    }

    /// <summary><c>AAT::morx::is_blocklisted</c>.</summary>
    private static bool IsMorxBlocklisted(Face face, int length) =>
        // https://github.com/harfbuzz/harfbuzz/issues/4108 (AALMAGHRIBI.ttf)
        length == 19892 && face.Ot.Gsub.Table.Length == 2794 && face.Table(OtTags.T("GDEF")).Length == 340;
}

/// <summary>The <c>hb_aat_layout_*</c> functions of hb-aat-layout.cc.</summary>
internal static class AatLayout
{
    // Mapping from OpenType feature tags to AAT feature names and selectors (sorted by tag).
    private static readonly AatFeatureMapping[] FeatureMappings =
    [
        new("afrc", 11, 1, 0),
        new("c2pc", 38, 2, 0),
        new("c2sc", 38, 1, 0),
        new("calt", 36, 0, 1),
        new("case", 33, 0, 1),
        new("clig", 1, 18, 19),
        new("cpsp", 33, 2, 3),
        new("cswh", 36, 4, 5),
        new("dlig", 1, 4, 5),
        new("expt", 20, 10, 16),
        new("frac", 11, 2, 0),
        new("fwid", 22, 1, 7),
        new("halt", 22, 6, 7),
        new("hist", 40, 0, 1),
        new("hkna", 34, 0, 1),
        new("hlig", 1, 20, 21),
        new("hngl", 23, 1, 0),
        new("hojo", 20, 12, 16),
        new("hwid", 22, 2, 7),
        new("ital", 32, 2, 3),
        new("jp04", 20, 11, 16),
        new("jp78", 20, 2, 16),
        new("jp83", 20, 3, 16),
        new("jp90", 20, 4, 16),
        new("liga", 1, 2, 3),
        new("lnum", 21, 1, 2),
        new("mgrk", 15, 10, 11),
        new("nlck", 20, 13, 16),
        new("onum", 21, 0, 2),
        new("ordn", 10, 3, 0),
        new("palt", 22, 5, 7),
        new("pcap", 37, 2, 0),
        new("pkna", 22, 0, 7),
        new("pnum", 6, 1, 4),
        new("pwid", 22, 0, 7),
        new("qwid", 22, 4, 7),
        new("rlig", 1, 0, 1),
        new("ruby", 28, 2, 3),
        new("sinf", 10, 4, 0),
        new("smcp", 37, 1, 0),
        new("smpl", 20, 1, 16),
        new("ss01", 35, 2, 3),
        new("ss02", 35, 4, 5),
        new("ss03", 35, 6, 7),
        new("ss04", 35, 8, 9),
        new("ss05", 35, 10, 11),
        new("ss06", 35, 12, 13),
        new("ss07", 35, 14, 15),
        new("ss08", 35, 16, 17),
        new("ss09", 35, 18, 19),
        new("ss10", 35, 20, 21),
        new("ss11", 35, 22, 23),
        new("ss12", 35, 24, 25),
        new("ss13", 35, 26, 27),
        new("ss14", 35, 28, 29),
        new("ss15", 35, 30, 31),
        new("ss16", 35, 32, 33),
        new("ss17", 35, 34, 35),
        new("ss18", 35, 36, 37),
        new("ss19", 35, 38, 39),
        new("ss20", 35, 40, 41),
        new("subs", 10, 2, 0),
        new("sups", 10, 1, 0),
        new("swsh", 36, 2, 3),
        new("titl", 19, 4, 0),
        new("tnam", 20, 14, 16),
        new("tnum", 6, 0, 4),
        new("trad", 20, 0, 16),
        new("twid", 22, 3, 7),
        new("unic", 3, 14, 15),
        new("valt", 22, 5, 7),
        new("vert", 4, 0, 1),
        new("vhal", 22, 6, 7),
        new("vkna", 34, 2, 3),
        new("vpal", 22, 5, 7),
        new("vrt2", 4, 0, 1),
        new("vrtr", 4, 2, 3),
        new("zero", 14, 4, 5),
    ];

    /// <summary><c>hb_aat_layout_find_feature_mapping</c>.</summary>
    public static bool FindFeatureMapping(uint tag, out AatFeatureMapping mapping)
    {
        int lo = 0, hi = FeatureMappings.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint t = FeatureMappings[mid].OtFeatureTag;
            if (tag < t)
            {
                hi = mid - 1;
            }
            else if (tag > t)
            {
                lo = mid + 1;
            }
            else
            {
                mapping = FeatureMappings[mid];
                return true;
            }
        }
        mapping = default;
        return false;
    }

    /// <summary><c>hb_aat_layout_compile_map</c>.</summary>
    public static void CompileMap(AatMapBuilder mapper, AatMap map)
    {
        AatFace aat = mapper.Face.Aat;
        if (aat.Morx.HasData)
        {
            aat.Morx.CompileFlags(mapper, map);
            return;
        }
        if (aat.Mort.HasData)
        {
            aat.Mort.CompileFlags(mapper, map);
        }
    }

    /// <summary><c>hb_aat_layout_has_substitution</c>.</summary>
    public static bool HasSubstitution(Face face) => face.Aat.Morx.HasData || face.Aat.Mort.HasData;

    /// <summary><c>hb_aat_layout_select_language</c>.</summary>
    public static uint SelectLanguage(Face face, Language language)
    {
        uint[] selectors = face.Aat.Morx.HasData ? face.Aat.Morx.LanguageSelectors() : face.Aat.Mort.LanguageSelectors();
        return Ltag.SelectLanguage(face.Table(OtTags.T("ltag")), language, selectors);
    }

    /// <summary><c>hb_aat_layout_substitute</c>.</summary>
    public static void Substitute(ShapePlan plan, Font font, Buffer buffer, ReadOnlySpan<Feature> features)
    {
        AatMap map = features.Length > 0 ? plan.GetAatUserMap(font.Face, features) : plan.AatMap;
        AatFace aat = font.Face.Aat;
        MortMorx table = aat.Morx.HasData ? aat.Morx : aat.Mort;
        if (!table.HasData)
        {
            return;
        }
        string name = table.Extended ? "morx" : "mort";
        if (buffer.Messaging && !buffer.Message(font, $"start table {name}"))
        {
            return;
        }
        var c = new AatApplyContext(plan, font, buffer, table.Blob.Span);
        AatBufferGlyphs? glyphs = table.Extended ? AatBufferGlyphs.Rent() : null;
        c.BufferGlyphs = glyphs;
        table.Apply(ref c, map);
        if (glyphs is not null)
        {
            AatBufferGlyphs.Return(glyphs);
        }
        if (buffer.Messaging)
        {
            buffer.Message(font, $"end table {name}");
        }
    }

    private static bool IsDeletedGlyph(in GlyphInfo info) => GlyphInfoProps.IsAatDeleted(info);

    /// <summary><c>hb_aat_layout_remove_deleted_glyphs</c>.</summary>
    public static void RemoveDeletedGlyphs(Buffer buffer)
    {
        if ((buffer.ScratchFlags & AatConst.AatHasDeleted) != 0)
        {
            buffer.DeleteGlyphsInplace(IsDeletedGlyph);
        }
    }

    /// <summary><c>hb_aat_layout_has_positioning</c>.</summary>
    public static bool HasPositioning(Face face) => R.U16(face.Aat.Kerx.Span, 0) != 0;

    /// <summary><c>hb_aat_layout_position</c>.</summary>
    public static void Position(ShapePlan plan, Font font, Buffer buffer)
    {
        AatFace aat = font.Face.Aat;
        if (buffer.Messaging && !buffer.Message(font, "start table kerx"))
        {
            return;
        }
        var c = new AatApplyContext(plan, font, buffer, aat.Kerx.Span);
        c.AnkrTable = aat.Ankr.Span;
        KerxTable.Apply(ref c, KerxFlavor.Kerx, aat.KerxAccel);
        if (buffer.Messaging)
        {
            buffer.Message(font, "end table kerx");
        }
    }

    /// <summary><c>hb_aat_layout_has_tracking</c>.</summary>
    public static bool HasTracking(Face face) => face.Aat.Trak.HasData;

    /// <summary><c>hb_aat_layout_track</c>.</summary>
    public static void Track(ShapePlan plan, Font font, Buffer buffer) => font.Face.Aat.Trak.Apply(font, buffer);
}

/// <summary><c>AAT::trak</c>; an invalid track data offset reads as absent, like the sanitizer's neutering.</summary>
internal readonly struct Trak
{
    private const float CoreTextDefaultFontSize = 12f;

    private readonly ReadOnlyMemory<byte> _table;
    private readonly int _horizData;
    private readonly int _vertData;

    public Trak(ReadOnlyMemory<byte> table)
    {
        ReadOnlySpan<byte> t = table.Span;
        if (t.Length < 12 || R.U16(t, 0) != 1)
        {
            table = ReadOnlyMemory<byte>.Empty;
            t = default;
        }
        _table = table;
        _horizData = SanitizeTrackData(t, R.U16(t, 6)) ? R.U16(t, 6) : 0;
        _vertData = SanitizeTrackData(t, R.U16(t, 8)) ? R.U16(t, 8) : 0;
    }

    public bool HasData => R.U32(_table.Span, 0) != 0;

    private static bool SanitizeTrackData(ReadOnlySpan<byte> t, int offset)
    {
        if (offset == 0)
        {
            return true;
        }
        var c = new AatSanitizer(t, 0, applying: false);
        if (!c.CheckRange(offset, 8))
        {
            return false;
        }
        int nTracks = R.U16(t, offset);
        int nSizes = R.U16(t, offset + 2);
        if (!c.CheckArray(R.U32(t, offset + 4), nSizes, 4) || !c.CheckArray(offset + 8, nTracks, 8))
        {
            return false;
        }
        for (int i = 0; i < nTracks; i++)
        {
            int entry = offset + 8 + (i * 8);
            if (!c.CheckArray(R.U16(t, entry + 6), nSizes, 2))
            {
                return false;
            }
        }
        return true;
    }

    private static float Fixed(ReadOnlySpan<byte> t, int o) => R.I32(t, o) / 65536f;

    /// <summary><c>TrackTableEntry::interpolate_at</c>.</summary>
    private static float InterpolateAt(ReadOnlySpan<byte> t, int values, int sizeTable, int idx, float ptem)
    {
        float s0 = Fixed(t, sizeTable + (idx * 4));
        float s1 = Fixed(t, sizeTable + ((idx + 1) * 4));
        int v0 = R.I16(t, values + (idx * 2));
        int v1 = R.I16(t, values + ((idx + 1) * 2));
        if (s1 < s0)
        {
            (s0, s1) = (s1, s0);
            (v0, v1) = (v1, v0);
        }
        if (ptem < s0)
        {
            return v0;
        }
        if (ptem > s1)
        {
            return v1;
        }
        if (s0 == s1)
        {
            return (v0 + v1) * 0.5f;
        }
        float tt = (ptem - s0) / (s1 - s0);
        return v0 + (tt * (v1 - v0));
    }

    /// <summary><c>TrackTableEntry::get_value</c>.</summary>
    private static float GetValue(ReadOnlySpan<byte> t, int entry, int sizeTable, int nSizes, float ptem)
    {
        int values = R.U16(t, entry + 6);
        if (nSizes == 0)
        {
            return 0f;
        }
        if (nSizes == 1)
        {
            return R.I16(t, values);
        }
        int i;
        for (i = 0; i < nSizes; i++)
        {
            if (Fixed(t, sizeTable + (i * 4)) >= ptem)
            {
                break;
            }
        }
        if (i == 0)
        {
            return R.I16(t, values);
        }
        if (i == nSizes)
        {
            return R.I16(t, values + ((nSizes - 1) * 2));
        }
        if (Fixed(t, sizeTable + (i * 4)) == ptem)
        {
            return R.I16(t, values + (i * 2));
        }
        return InterpolateAt(t, values, sizeTable, i - 1, ptem);
    }

    /// <summary><c>TrackData::get_tracking</c>.</summary>
    private static float GetTracking(ReadOnlySpan<byte> t, int data, float ptem, float track)
    {
        int count = R.U16(t, data);
        int nSizes = R.U16(t, data + 2);
        int sizeTable = (int)Math.Min(R.U32(t, data + 4), int.MaxValue / 2);
        int trackTable = data + 8;
        if (count == 0)
        {
            return 0f;
        }
        if (count == 1)
        {
            return GetValue(t, trackTable, sizeTable, nSizes, ptem);
        }
        int i = 0, j = count - 1;
        while (i + 1 < count && Fixed(t, trackTable + ((i + 1) * 8)) <= track)
        {
            i++;
        }
        while (j > 0 && Fixed(t, trackTable + ((j - 1) * 8)) >= track)
        {
            j--;
        }
        if (i == j)
        {
            return GetValue(t, trackTable + (i * 8), sizeTable, nSizes, ptem);
        }
        float t0 = Fixed(t, trackTable + (i * 8));
        float t1 = Fixed(t, trackTable + (j * 8));
        float a = GetValue(t, trackTable + (i * 8), sizeTable, nSizes, ptem);
        float b = GetValue(t, trackTable + (j * 8), sizeTable, nSizes, ptem);
        if (t0 == t1)
        {
            return (a + b) * 0.5f;
        }
        float tt = (track - t0) / (t1 - t0);
        return a + (tt * (b - a));
    }

    private float Tracking(int data, float ptem, float track) =>
        data == 0 ? 0f : GetTracking(_table.Span, data, ptem, track);

    private static bool GraphemeGroup(in GlyphInfo a, in GlyphInfo b) => GlyphInfoProps.IsContinuation(b);

    /// <summary><c>trak::apply</c>.</summary>
    public void Apply(Font font, Buffer buffer, float track = 0f)
    {
        float ptem = font.Ptem;
        if (ptem <= 0f)
        {
            ptem = CoreTextDefaultFontSize;
        }
        int count = buffer.Len;
        GlyphPosition[] pos = buffer.Pos;
        if (buffer.Direction.IsHorizontal())
        {
            int advanceToAdd = font.EmScalefX(Tracking(_horizData, ptem, track));
            for (int start = 0, end = buffer.GroupEnd(0, GraphemeGroup); start < count; start = end, end = buffer.GroupEnd(start, GraphemeGroup))
            {
                pos[start].XAdvance = Buffer.SaturateAdd(pos[start].XAdvance, advanceToAdd);
            }
        }
        else
        {
            int advanceToAdd = font.EmScalefY(Tracking(_vertData, ptem, track));
            for (int start = 0, end = buffer.GroupEnd(0, GraphemeGroup); start < count; start = end, end = buffer.GroupEnd(start, GraphemeGroup))
            {
                pos[start].YAdvance = Buffer.SaturateSub(pos[start].YAdvance, advanceToAdd);
            }
        }
    }
}

/// <summary><c>AAT::ankr</c>.</summary>
internal static class AnkrTable
{
    /// <summary>
    /// <c>ankr::sanitize</c>: the header, the anchor data range, and the lookup with every value's
    /// GlyphAnchors (an <c>NNOffset16To</c> from the anchor data). One failing record fails the table.
    /// </summary>
    public static bool Sanitize(ReadOnlySpan<byte> t, uint numGlyphs)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new AatSanitizer(t, numGlyphs, applying: false);
        if (!c.CheckRange(0, 12) || R.U16(t, 0) != 0 || !c.CheckRange(0, R.U32(t, 8)))
        {
            return false;
        }
        uint lookup = R.U32(t, 4);
        if (lookup == 0)
        {
            return true;
        }
        if (lookup > int.MaxValue)
        {
            return false;
        }
        // Lookup<T>::sanitize (c, base): format 10 is refused for offset values.
        if (!AatLookup.Sanitize(ref c, (int)lookup, 2, allowFormat10: false))
        {
            return false;
        }
        return AatLookup.ForEachValue(ref c, (int)lookup, 2, R.U32(t, 8), static (ref AatSanitizer c, int value, long anchorData) =>
        {
            long anchors = anchorData + R.U16(c.Data, value);
            return c.CheckRange(anchors, 4) && c.CheckRange(anchors + 4, R.U32(c.Data, (int)anchors), 4);
        });
    }

    /// <summary><c>ankr::get_anchor</c>: (x, y) of anchor <paramref name="i"/> of <paramref name="glyph"/>, or (0, 0).</summary>
    public static void GetAnchor(ReadOnlySpan<byte> t, uint glyph, uint i, uint numGlyphs, out int x, out int y)
    {
        x = y = 0;
        uint lookupOffset = R.U32(t, 4);
        if (t.IsEmpty || lookupOffset == 0)
        {
            return;
        }
        // The table passed Sanitize, so the lookup and every GlyphAnchors it reaches are in range.
        if (!AatLookup.TryGetValue(t, (int)lookupOffset, glyph, numGlyphs, 2, out uint offset))
        {
            return;
        }
        int anchors = (int)R.U32(t, 8) + (int)offset;
        if (i >= R.U32(t, anchors))
        {
            return;
        }
        int a = anchors + 4 + ((int)i * 4);
        x = R.I16(t, a);
        y = R.I16(t, a + 2);
    }
}

/// <summary><c>AAT::feat</c>.</summary>
internal readonly struct Feat
{
    private readonly ReadOnlyMemory<byte> _table;

    public Feat(ReadOnlyMemory<byte> table)
    {
        ReadOnlySpan<byte> t = table.Span;
        if (!Sanitize(t))
        {
            table = ReadOnlyMemory<byte>.Empty;
        }
        _table = table;
    }

    private static bool Sanitize(ReadOnlySpan<byte> t)
    {
        var c = new AatSanitizer(t, 0, applying: false);
        if (!c.CheckRange(0, 12) || R.U16(t, 0) != 1)
        {
            return false;
        }
        int count = R.U16(t, 4);
        if (!c.CheckArray(12, count, 12))
        {
            return false;
        }
        for (int i = 0; i < count; i++)
        {
            int name = 12 + (i * 12);
            if (!c.CheckArray(R.U32(t, name + 4), R.U16(t, name + 2), 4))
            {
                return false;
            }
        }
        return true;
    }

    public bool HasData => R.U32(_table.Span, 0) != 0;

    /// <summary><c>feat::get_feature</c>: the position of the FeatureName for <paramref name="type"/>, or -1 (Null).</summary>
    public int GetFeature(uint type)
    {
        ReadOnlySpan<byte> t = _table.Span;
        int lo = 0, hi = R.U16(t, 4) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int name = 12 + (mid * 12);
            // FeatureName::cmp: (int) key - (int) feature.
            int cmp = (int)type - R.U16(t, name);
            if (cmp < 0)
            {
                hi = mid - 1;
            }
            else if (cmp > 0)
            {
                lo = mid + 1;
            }
            else
            {
                return name;
            }
        }
        return -1;
    }

    public bool FeatureHasData(int name) => name >= 0 && R.U16(_table.Span, name + 2) != 0;

    public bool IsExclusive(int name) => name >= 0 && (R.U16(_table.Span, name + 8) & 0x8000) != 0;

    public bool ExposesFeature(uint type) => FeatureHasData(GetFeature(type));

    /// <summary><c>feat::get_feature_types</c>.</summary>
    public int GetFeatureTypes(int start, Span<uint> features, out int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ReadOnlySpan<byte> t = _table.Span;
        int total = R.U16(t, 4);
        count = Math.Min(Math.Max(total - start, 0), features.Length);
        for (int i = 0; i < count; i++)
        {
            features[i] = R.U16(t, 12 + ((start + i) * 12));
        }
        return total;
    }

    /// <summary><c>feat::get_feature_name_id</c>: the FeatureName's signed nameIndex, as <c>hb_ot_name_id_t</c>.</summary>
    public uint GetFeatureNameId(uint type)
    {
        int name = GetFeature(type);
        return name < 0 ? 0 : (uint)R.I16(_table.Span, name + 10);
    }

    /// <summary><c>feat::get_selector_infos</c> (<c>FeatureName::get_selector_infos</c>).</summary>
    public int GetSelectorInfos(uint type, int start, Span<AatFeatureSelectorInfo> selectors, out int count, out uint defaultIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ReadOnlySpan<byte> t = _table.Span;
        int name = GetFeature(type);
        if (name < 0)
        {
            count = 0;
            defaultIndex = AatLayoutInfo.NoSelectorIndex;
            return 0;
        }
        int total = R.U16(t, name + 2);
        int settings = (int)R.U32(t, name + 4);
        uint flags = R.U16(t, name + 8);
        uint defaultSelector = AatLayoutInfo.InvalidSelector;
        defaultIndex = AatLayoutInfo.NoSelectorIndex;
        if ((flags & 0x8000) != 0)
        {
            defaultIndex = (flags & 0x4000) != 0 ? flags & 0xFF : 0;
            // Past the end: Null (SettingName), whose bytes are all 0xFF.
            defaultSelector = defaultIndex < (uint)total ? R.U16(t, settings + ((int)defaultIndex * 4)) : AatLayoutInfo.InvalidSelector;
        }
        count = Math.Min(Math.Max(total - start, 0), selectors.Length);
        for (int i = 0; i < count; i++)
        {
            int s = settings + ((start + i) * 4);
            uint setting = R.U16(t, s);
            selectors[i] = new AatFeatureSelectorInfo(R.U16(t, s + 2), setting,
                defaultSelector == AatLayoutInfo.InvalidSelector ? setting + 1 : defaultSelector);
        }
        return total;
    }
}

/// <summary><c>AAT::ltag</c>.</summary>
internal static class Ltag
{
    private static bool Sanitize(ReadOnlySpan<byte> t)
    {
        var c = new AatSanitizer(t, 0, applying: false);
        if (!c.CheckRange(0, 12) || R.U32(t, 0) < 1)
        {
            return false;
        }
        uint count = R.U32(t, 8);
        if (!c.CheckArray(12, count, 4))
        {
            return false;
        }
        for (uint i = 0; i < count; i++)
        {
            int range = 12 + ((int)i * 4);
            if (!c.CheckRange(R.U16(t, range), R.U16(t, range + 2)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// <c>ltag::select_language</c>: the selector among <paramref name="selectors"/> whose tag is the longest
    /// prefix of <paramref name="language"/>, 0 when none matches.
    /// </summary>
    public static uint SelectLanguage(ReadOnlySpan<byte> t, Language language, ReadOnlySpan<uint> selectors)
    {
        uint match = 0;
        int longest = -1;
        foreach (uint setting in selectors)
        {
            int length = MatchingPrefix(t, setting - 1, language);
            if (length > longest)
            {
                longest = length;
                match = setting;
            }
        }
        return match;
    }

    /// <summary><c>ltag::matching_prefix</c> (<c>hb_language_matching_prefix</c> on tag <paramref name="i"/>).</summary>
    public static int MatchingPrefix(ReadOnlySpan<byte> t, uint i, Language specific)
    {
        if (!Sanitize(t))
        {
            t = default;
        }
        int start = 0, len = 0;
        if (i < R.U32(t, 8))
        {
            int range = 12 + ((int)i * 4);
            start = R.U16(t, range);
            len = R.U16(t, range + 2);
        }
        ReadOnlySpan<byte> str = R.Slice(t, start, len);
        if (str.IsEmpty || str[0] == 0)
        {
            return specific.IsInvalid ? 0 : -1;
        }
        if (specific.IsInvalid)
        {
            return -1;
        }
        string s = specific.Value!;
        int n = Math.Min(str.Length, 255);
        int l = 0;
        for (; l < n; l++)
        {
            char m = Language.Canon((char)str[l]);
            if (m == '\0' || str[l] >= 0x80)
            {
                break;
            }
            if (l >= s.Length || m != s[l])
            {
                return -1;
            }
        }
        return l == s.Length || s[l] == '-' ? l : -1;
    }
}
