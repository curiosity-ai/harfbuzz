// Port of the rest of the public hb-ot-layout API: GDEF attach points and ligature carets, feature
// params ('size', ssXX, cvXX), glyph alternates, optical bounds, BASE baselines and extents, JSTF
// extender glyphs, and the hb-ot-tag conversions declared in hb-ot-layout.h.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;

namespace HarfBuzz;

/// <summary>Baseline tags (<c>hb_ot_layout_baseline_tag_t</c>).</summary>
public enum LayoutBaselineTag : uint
{
    /// <summary>'romn'.</summary>
    Roman = 0x726F6D6E,

    /// <summary>'hang'.</summary>
    Hanging = 0x68616E67,

    /// <summary>'icfb'.</summary>
    IdeoFaceBottomOrLeft = 0x69636662,

    /// <summary>'icft'.</summary>
    IdeoFaceTopOrRight = 0x69636674,

    /// <summary>'Icfc'.</summary>
    IdeoFaceCentral = 0x49636663,

    /// <summary>'ideo'.</summary>
    IdeoEmboxBottomOrLeft = 0x6964656F,

    /// <summary>'idtp'.</summary>
    IdeoEmboxTopOrRight = 0x69647470,

    /// <summary>'Idce'.</summary>
    IdeoEmboxCentral = 0x49646365,

    /// <summary>'math'.</summary>
    Math = 0x6D617468,
}

/// <summary>The 'size' feature parameters (<c>hb_ot_layout_get_size_params</c>).</summary>
public readonly record struct SizeParams(uint DesignSize, uint SubfamilyId, OtNameId SubfamilyNameId, uint RangeStart, uint RangeEnd);

/// <summary>The UI name ids of an ssXX or cvXX feature (<c>hb_ot_layout_feature_get_name_ids</c>).</summary>
public readonly record struct FeatureNameIds(OtNameId LabelId, OtNameId TooltipId, OtNameId SampleId, uint NamedParameterCount, OtNameId FirstParamId);

public static partial class OtLayoutInfo
{
    private const OtNameId NameIdInvalid = OtNameId.Invalid;

    /// <summary><c>HB_OT_MAX_TAGS_PER_SCRIPT</c>.</summary>
    public const int MaxTagsPerScript = OtTag.MaxTagsPerScript;

    /// <summary><c>HB_OT_MAX_TAGS_PER_LANGUAGE</c>.</summary>
    public const int MaxTagsPerLanguage = OtTag.MaxTagsPerLanguage;

    // ---- GDEF.

    /// <summary><c>hb_ot_layout_get_attach_points</c>: the contour point indices of <paramref name="glyph"/>'s attach points.</summary>
    public static int GetAttachPoints(Face face, uint glyph, int start, Span<uint> points, out int count)
    {
        count = 0;
        Gdef gdef = face.Ot.Gdef;
        ReadOnlySpan<byte> t = gdef.Table;
        int list = gdef.AttachList;
        int index = list == 0 ? Coverage.NotCovered : Coverage.Get(t, LayoutClosure.Off16(t, list, 0), glyph);
        if (index == Coverage.NotCovered)
        {
            return 0;
        }
        int ap = index < R.U16(t, list + 2) ? LayoutClosure.Off16(t, list, 4 + (index * 2)) : 0;
        int total = ap == 0 ? 0 : R.U16(t, ap);
        return Page(total, start, points, out count, i => (uint)R.U16(gdef.Table, ap + 2 + (i * 2)));
    }

    /// <summary>
    /// <c>hb_ot_layout_get_ligature_carets</c>: the caret positions of ligature <paramref name="glyph"/> in
    /// font units along <paramref name="direction"/>.
    /// </summary>
    public static int GetLigatureCarets(Font font, Direction direction, uint glyph, int start, Span<int> carets, out int count)
    {
        count = 0;
        Gdef gdef = font.Face.Ot.Gdef;
        ReadOnlySpan<byte> t = gdef.Table;
        int list = gdef.LigCaretList;
        int ligGlyph = gdef.LigCaretListMedium ? LigGlyph<MediumTypes>(t, list, glyph) : LigGlyph<SmallTypes>(t, list, glyph);
        if (ligGlyph < 0)
        {
            return 0;
        }
        int total = ligGlyph == 0 ? 0 : R.U16(t, ligGlyph);
        if ((uint)start < (uint)total)
        {
            count = Math.Min(carets.Length, total - start);
            for (int i = 0; i < count; i++)
            {
                carets[i] = CaretValue(font, direction, glyph, gdef, LayoutClosure.Off16(t, ligGlyph, 2 + ((start + i) * 2)));
            }
        }
        return total;
    }

    /// <summary><c>LigCaretList&lt;Types&gt;</c>: the LigGlyph of <paramref name="glyph"/>, 0 for a null one, -1 when not covered.</summary>
    private static int LigGlyph<TT>(ReadOnlySpan<byte> t, int list, uint glyph)
        where TT : ILayoutTypes
    {
        int index = list == 0 ? Coverage.NotCovered : Coverage.Get(t, LT.LOff<TT>(t, list, 0), glyph);
        if (index == Coverage.NotCovered)
        {
            return -1;
        }
        return index < TT.U(t, list + TT.LSize) ? LT.Off<TT>(t, list, TT.LSize + TT.Size + (index * TT.Size)) : 0;
    }

    private static int CaretValue(Font font, Direction direction, uint glyph, Gdef gdef, int cv)
    {
        ReadOnlySpan<byte> t = gdef.Table;
        bool h = direction.IsHorizontal();
        switch (cv == 0 ? 0 : R.U16(t, cv))
        {
            case 1:
            {
                int v = (short)R.U16(t, cv + 2);
                return h ? font.EmScaleX(v) : font.EmScaleY(v);
            }
            case 2:
            {
                // get_glyph_contour_point_for_origin
                int x = 0, y = 0;
                if (font.TryGetGlyphContourPoint(glyph, R.U16(t, cv + 2), out x, out y))
                {
                    font.SubtractGlyphOriginForDirection(glyph, direction, ref x, ref y);
                }
                return h ? x : y;
            }
            case 3:
            {
                int v = (short)R.U16(t, cv + 2);
                int device = LayoutClosure.Off16(t, cv, 4);
                return h
                    ? BaseTable.SaturateAdd(font.EmScaleX(v), Device.GetXDelta(t, device, font, t, gdef.VarStore))
                    : BaseTable.SaturateAdd(font.EmScaleY(v), Device.GetYDelta(t, device, font, t, gdef.VarStore));
            }
            default:
                return 0;
        }
    }

    // ---- Feature params.

    private static int FeatureParams(GsubGpos g, int featureIndex)
    {
        int f = g.FeatureOffset(featureIndex);
        return LayoutClosure.Off16(g.Table, f, 0);
    }

    /// <summary><c>hb_ot_layout_get_size_params</c>: the first GPOS 'size' feature with a design size.</summary>
    public static bool TryGetSizeParams(Face face, out SizeParams sizeParams)
    {
        GsubGpos gpos = face.Ot.Gpos;
        ReadOnlySpan<byte> t = gpos.Table;
        for (int i = 0; i < gpos.FeatureCount; i++)
        {
            if (gpos.FeatureTag(i) != 0x73697A65)
            {
                continue;
            }
            int p = FeatureParams(gpos, i);
            if (p != 0 && R.U16(t, p) != 0)
            {
                sizeParams = new SizeParams(R.U16(t, p), R.U16(t, p + 2), (OtNameId)R.U16(t, p + 4), R.U16(t, p + 6), R.U16(t, p + 8));
                return true;
            }
        }
        sizeParams = new SizeParams(0, 0, NameIdInvalid, 0, 0);
        return false;
    }

    /// <summary><c>hb_ot_layout_feature_get_name_ids</c>: the UI name ids of an ssXX or cvXX feature.</summary>
    public static bool TryGetFeatureNameIds(Face face, Tag tableTag, int featureIndex, out FeatureNameIds nameIds)
    {
        GsubGpos g = Table(face, tableTag);
        ReadOnlySpan<byte> t = g.Table;
        uint tag = g.FeatureTag(featureIndex);
        int p = FeatureParams(g, featureIndex);
        if (p != 0)
        {
            if ((tag & 0xFFFF0000u) == 0x73730000)
            {
                nameIds = new FeatureNameIds((OtNameId)R.U16(t, p + 2), NameIdInvalid, NameIdInvalid, 0, NameIdInvalid);
                return true;
            }
            if ((tag & 0xFFFF0000u) == 0x63760000)
            {
                nameIds = new FeatureNameIds((OtNameId)R.U16(t, p + 2), (OtNameId)R.U16(t, p + 4), (OtNameId)R.U16(t, p + 6), R.U16(t, p + 8), (OtNameId)R.U16(t, p + 10));
                return true;
            }
        }
        nameIds = new FeatureNameIds(NameIdInvalid, NameIdInvalid, NameIdInvalid, 0, NameIdInvalid);
        return false;
    }

    /// <summary><c>hb_ot_layout_feature_get_characters</c>: the characters a cvXX feature applies to.</summary>
    public static int GetFeatureCharacters(Face face, Tag tableTag, int featureIndex, int start, Span<uint> characters, out int count)
    {
        GsubGpos g = Table(face, tableTag);
        int p = (g.FeatureTag(featureIndex) & 0xFFFF0000u) == 0x63760000 ? FeatureParams(g, featureIndex) : 0;
        int total = p == 0 ? 0 : R.U16(g.Table, p + 12);
        return Page(total, start, characters, out count, i => R.U24(g.Table, p + 14 + (i * 3)));
    }

    // ---- Glyph alternates.

    /// <summary>
    /// <c>hb_ot_layout_lookup_get_glyph_alternates</c>: the alternates of <paramref name="glyph"/> in a GSUB
    /// single or alternate lookup (the first subtable that covers it).
    /// </summary>
    public static int GetGlyphAlternates(Face face, int lookupIndex, uint glyph, int start, Span<uint> alternates, out int count)
    {
        count = 0;
        GsubGpos gsub = face.Ot.Gsub;
        LookupInfo? l = gsub.GetLookup(lookupIndex);
        if (l is null)
        {
            return 0;
        }
        ReadOnlySpan<byte> t = gsub.Table;
        for (int s = 0; s < l.Subtables.Length; s++)
        {
            int sub = l.Subtables[s];
            if (sub == 0)
            {
                continue;
            }
            // w: Types::size, l: Types::LOffset (the beyond-64k formats are SingleSubst 3/4, AlternateSubst 2).
            int format = GsubGpos.SubtableFormat(gsub: true, t, sub, l.SubtableTypes[s], out bool medium);
            int w = medium ? 3 : 2, lo = medium ? 4 : 2;
            int index = Coverage.Get(t, LayoutClosure.Off(t, sub, 2, lo), glyph);
            int array = sub + 2 + lo;
            switch (l.SubtableTypes[s])
            {
                case 1 when format is 1 or 2:
                {
                    if (index == Coverage.NotCovered)
                    {
                        continue;
                    }
                    // The substitute is the only alternate; nothing is past it.
                    uint alt = format == 1 ? (glyph + LT.Value(t, array, w)) & ((1u << (8 * w)) - 1)
                        : (uint)index < LT.Value(t, array, w) ? LT.Value(t, array + w + (index * w), w) : 0u;
                    if (start == 0 && alternates.Length != 0)
                    {
                        alternates[0] = alt;
                        count = 1;
                    }
                    return 1;
                }
                case 3 when format == 1:
                {
                    int set = index != Coverage.NotCovered && index < LT.Value(t, array, w) ? LayoutClosure.Off(t, sub, 2 + lo + w + (index * w), w) : 0;
                    int total = set == 0 ? 0 : R.U16(t, set);
                    if (total == 0)
                    {
                        continue;
                    }
                    return Page(total, start, alternates, out count, i => LT.Value(gsub.Table, set + 2 + (i * w), w));
                }
                default:
                    continue;
            }
        }
        return 0;
    }

    /// <summary>
    /// <c>hb_ot_layout_lookup_collect_glyph_alternates</c>: for every glyph of a GSUB single or alternate
    /// lookup, appends its alternates: <paramref name="alternateCount"/> maps glyph → count and
    /// <paramref name="alternateGlyphs"/> maps <c>glyph | (i &lt;&lt; 24)</c> → the i-th alternate. Returns
    /// false, as HarfBuzz does (its dispatch never stops on a subtable).
    /// </summary>
    public static bool CollectGlyphAlternates(Face face, int lookupIndex, Map alternateCount, Map alternateGlyphs)
    {
        GsubGpos gsub = face.Ot.Gsub;
        LookupInfo? l = gsub.GetLookup(lookupIndex);
        if (l is null)
        {
            return false;
        }
        ReadOnlySpan<byte> t = gsub.Table;
        var glyphs = new List<uint>();
        for (int s = 0; s < l.Subtables.Length; s++)
        {
            int sub = l.Subtables[s];
            if (sub == 0)
            {
                continue;
            }
            int format = GsubGpos.SubtableFormat(gsub: true, t, sub, l.SubtableTypes[s], out bool medium);
            int w = medium ? 3 : 2, lo = medium ? 4 : 2;
            int array = sub + 2 + lo;
            CoverageSet.Iterate(t, LayoutClosure.Off(t, sub, 2, lo), glyphs);
            switch (l.SubtableTypes[s])
            {
                case 1 when format == 1:
                    foreach (uint g in glyphs)
                    {
                        AddAlternate(g, (g + LT.Value(t, array, w)) & ((1u << (8 * w)) - 1), alternateCount, alternateGlyphs);
                    }
                    break;
                case 1 when format == 2:
                    for (int i = 0, n = (int)LT.Value(t, array, w); i < glyphs.Count && i < n; i++)
                    {
                        AddAlternate(glyphs[i], LT.Value(t, array + w + (i * w), w), alternateCount, alternateGlyphs);
                    }
                    break;
                case 3 when format == 1:
                    for (int i = 0, n = (int)LT.Value(t, array, w); i < glyphs.Count && i < n; i++)
                    {
                        int set = LayoutClosure.Off(t, sub, 2 + lo + w + (i * w), w);
                        for (int k = 0, m = set == 0 ? 0 : R.U16(t, set); k < m; k++)
                        {
                            AddAlternate(glyphs[i], LT.Value(t, set + 2 + (k * w), w), alternateCount, alternateGlyphs);
                        }
                    }
                    break;
                default:
                    break;
            }
        }
        return false;
    }

    /// <summary><c>_hb_collect_glyph_alternates_add</c>.</summary>
    private static void AddAlternate(uint from, uint to, Map alternateCount, Map alternateGlyphs)
    {
        if (!alternateCount.TryGetValue(from, out uint i))
        {
            i = 0;
        }
        alternateGlyphs.Set(from | (i << 24), to);
        alternateCount.Set(from, i + 1);
    }

    /// <summary>
    /// <c>hb_ot_layout_lookup_get_optical_bound</c>: the side bearing adjustment a GPOS single lookup (such as
    /// 'lfbd'/'rtbd') applies to <paramref name="glyph"/> along <paramref name="direction"/>.
    /// </summary>
    public static int GetOpticalBound(Font font, int lookupIndex, Direction direction, uint glyph)
    {
        GsubGpos gpos = font.Face.Ot.Gpos;
        LookupInfo? l = gpos.GetLookup(lookupIndex);
        var pos = default(GlyphPosition);
        if (l is not null)
        {
            var buffer = new Buffer { Direction = direction };
            var c = new ApplyContext(1, font, buffer, gpos);
            for (int s = 0; s < l.Subtables.Length; s++)
            {
                if (l.Subtables[s] != 0 && l.SubtableTypes[s] == 1 && c.PositionSingle(l.Subtables[s], glyph, ref pos))
                {
                    break;
                }
            }
        }
        return direction switch
        {
            Direction.LeftToRight => pos.XOffset,
            Direction.RightToLeft => Buffer.SaturateSub(pos.XAdvance, pos.XOffset),
            Direction.TopToBottom => pos.YOffset,
            Direction.BottomToTop => Buffer.SaturateSub(pos.YAdvance, pos.YOffset),
            _ => 0,
        };
    }

    // ---- hb-ot-tag.

    /// <summary>
    /// <c>hb_ot_tags_from_script_and_language</c>: the OpenType script and language tags for a script and
    /// BCP 47 language, most preferred first; fills up to the span lengths.
    /// </summary>
    public static void TagsFromScriptAndLanguage(Script script, Language language, Span<Tag> scriptTags, out int scriptCount, Span<Tag> languageTags, out int languageCount)
    {
        Span<uint> s = stackalloc uint[Math.Min(scriptTags.Length, 16)];
        Span<uint> l = stackalloc uint[Math.Min(languageTags.Length, 16)];
        s.Clear();
        l.Clear();
        scriptCount = s.Length;
        languageCount = l.Length;
        OtTag.TagsFromScriptAndLanguage(script, language, ref scriptCount, s, ref languageCount, l);
        for (int i = 0; i < scriptCount; i++)
        {
            scriptTags[i] = new Tag(s[i]);
        }
        for (int i = 0; i < languageCount; i++)
        {
            languageTags[i] = new Tag(l[i]);
        }
    }

    /// <summary><c>hb_ot_tag_to_script</c>.</summary>
    public static Script TagToScript(Tag tag) => OtTag.ScriptFromOtTag(tag.Value);

    /// <summary><c>hb_ot_tag_to_language</c>: a BCP 47 language for an OpenType language tag (invalid for 'dflt').</summary>
    public static Language TagToLanguage(Tag tag) => OtTag.TagToLanguage(tag.Value);

    /// <summary><c>hb_ot_tags_to_script_and_language</c>.</summary>
    public static (Script Script, Language Language) TagsToScriptAndLanguage(Tag scriptTag, Tag languageTag) =>
        OtTag.TagsToScriptAndLanguage(scriptTag.Value, languageTag.Value);

    // ---- BASE.

    /// <summary><c>choose_layout_tags</c>: the script and language tags BASE (or JSTF) lookups use.</summary>
    private static void ChooseLayoutTags(Script script, Language language, ReadOnlySpan<byte> @base, int axis, bool useAxis, out uint scriptTag, out uint languageTag)
    {
        Span<uint> s = stackalloc uint[OtTag.MaxTagsPerScript];
        Span<uint> l = stackalloc uint[OtTag.MaxTagsPerLanguage];
        s.Clear();
        l.Clear();
        int sc = s.Length, lc = l.Length;
        OtTag.TagsFromScriptAndLanguage(script, language, ref sc, s, ref lc, l);
        scriptTag = useAxis ? BaseTable.SelectScript(@base, axis, s[..sc]) : sc != 0 ? s[sc - 1] : OtTag.DefaultScript;
        languageTag = lc != 0 ? l[lc - 1] : OtTag.DefaultLanguage;
    }

    /// <summary>
    /// <c>hb_ot_layout_get_font_extents</c>: the BASE min/max extents for a script and language
    /// (false, with the font's extents, when BASE has none).
    /// </summary>
    public static bool GetFontExtents(Font font, Direction direction, Tag scriptTag, Tag languageTag, out FontExtents extents)
    {
        ReadOnlySpan<byte> b = BaseJstfTables.Get(font.Face).Base.Span;
        if (BaseTable.GetMinMax(b, font, direction, scriptTag.Value, languageTag.Value, 0, out int min, out int max))
        {
            extents = new FontExtents(max, min, 0);
            return true;
        }
        extents = font.GetExtentsForDirection(direction);
        return false;
    }

    /// <summary><c>hb_ot_layout_get_font_extents2</c>.</summary>
    public static bool GetFontExtents(Font font, Direction direction, Script script, Language language, out FontExtents extents)
    {
        ReadOnlySpan<byte> b = BaseJstfTables.Get(font.Face).Base.Span;
        ChooseLayoutTags(script, language, b, BaseTable.Axis(b, direction), true, out uint s, out uint l);
        return GetFontExtents(font, direction, new Tag(s), new Tag(l), out extents);
    }

    /// <summary><c>hb_ot_layout_get_horizontal_baseline_tag_for_script</c>.</summary>
    public static LayoutBaselineTag GetHorizontalBaselineTagForScript(Script script) => script.ToString() switch
    {
        "Beng" or "Deva" or "Gujr" or "Guru" or "Tibt" or "Limb" or "Sylo" or "Phag" or "Mtei" or "Shrd" or "Takr"
            or "Modi" or "Sidd" or "Tirh" or "Marc" or "Newa" or "Soyo" or "Zanb" or "Dogr" or "Gong" or "Nand" => LayoutBaselineTag.Hanging,
        "Hang" or "Hani" or "Hira" or "Kana" or "Bopo" or "Tang" or "Nshu" or "Kits" or "Jurc" or "Seal" => LayoutBaselineTag.IdeoFaceBottomOrLeft,
        _ => LayoutBaselineTag.Roman,
    };

    /// <summary><c>hb_ot_layout_get_baseline</c>: the BASE coordinate of a baseline for a script and language.</summary>
    public static bool TryGetBaseline(Font font, LayoutBaselineTag baselineTag, Direction direction, Tag scriptTag, Tag languageTag, out int coord) =>
        BaseTable.GetBaseline(BaseJstfTables.Get(font.Face).Base.Span, font, (uint)baselineTag, direction, scriptTag.Value, out coord);

    /// <summary><c>hb_ot_layout_get_baseline2</c>.</summary>
    public static bool TryGetBaseline(Font font, LayoutBaselineTag baselineTag, Direction direction, Script script, Language language, out int coord)
    {
        ReadOnlySpan<byte> b = BaseJstfTables.Get(font.Face).Base.Span;
        ChooseLayoutTags(script, language, b, BaseTable.Axis(b, direction), true, out uint s, out uint l);
        return TryGetBaseline(font, baselineTag, direction, new Tag(s), new Tag(l), out coord);
    }

    /// <summary><c>hb_ot_layout_get_baseline_with_fallback2</c>.</summary>
    public static int GetBaselineWithFallback(Font font, LayoutBaselineTag baselineTag, Direction direction, Script script, Language language)
    {
        ReadOnlySpan<byte> b = BaseJstfTables.Get(font.Face).Base.Span;
        ChooseLayoutTags(script, language, b, BaseTable.Axis(b, direction), true, out uint s, out uint l);
        return GetBaselineWithFallback(font, baselineTag, direction, new Tag(s), new Tag(l));
    }

    private static int ClampToInt(long v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);

    /// <summary>
    /// <c>hb_ot_layout_get_baseline_with_fallback</c>: the BASE baseline, else one synthesized from the font
    /// (CSS Inline Layout's baseline synthesis).
    /// </summary>
    public static int GetBaselineWithFallback(Font font, LayoutBaselineTag baselineTag, Direction direction, Tag scriptTag, Tag languageTag)
    {
        if (TryGetBaseline(font, baselineTag, direction, scriptTag, languageTag, out int coord))
        {
            return coord;
        }
        (int xScale, int yScale) = font.Scale;
        switch (baselineTag)
        {
            case LayoutBaselineTag.Roman:
                return 0;
            case LayoutBaselineTag.Math:
            {
                if (direction.IsHorizontal() &&
                    (font.TryGetNominalGlyph(0x2212, out uint glyph) || font.TryGetNominalGlyph('-', out glyph)) &&
                    font.TryGetGlyphExtents(glyph, out GlyphExtents e))
                {
                    return BaseTable.SaturateAdd(e.YBearing, e.Height / 2);
                }
                int xHeight = yScale / 2;
                OtMetricsInfo.TryGetPositionWithFallback(font, MetricsTag.XHeight, out xHeight);
                return xHeight / 2;
            }
            case LayoutBaselineTag.IdeoFaceTopOrRight or LayoutBaselineTag.IdeoFaceBottomOrLeft:
            {
                int top = GetBaselineWithFallback(font, LayoutBaselineTag.IdeoEmboxTopOrRight, direction, scriptTag, languageTag);
                int bottom = GetBaselineWithFallback(font, LayoutBaselineTag.IdeoEmboxBottomOrLeft, direction, scriptTag, languageTag);
                return baselineTag == LayoutBaselineTag.IdeoFaceTopOrRight
                    ? BaseTable.SaturateAdd(top, ClampToInt(((long)bottom - top) / 10))
                    : BaseTable.SaturateAdd(bottom, ClampToInt(((long)top - bottom) / 10));
            }
            case LayoutBaselineTag.IdeoEmboxTopOrRight:
                if (TryGetBaseline(font, LayoutBaselineTag.IdeoEmboxBottomOrLeft, direction, scriptTag, languageTag, out coord))
                {
                    return BaseTable.SaturateAdd(coord, direction.IsHorizontal() ? yScale : xScale);
                }
                return font.GetExtentsForDirection(direction).Ascender;
            case LayoutBaselineTag.IdeoEmboxBottomOrLeft:
                if (TryGetBaseline(font, LayoutBaselineTag.IdeoEmboxTopOrRight, direction, scriptTag, languageTag, out coord))
                {
                    return Buffer.SaturateSub(coord, direction.IsHorizontal() ? yScale : xScale);
                }
                return font.GetExtentsForDirection(direction).Descender;
            case LayoutBaselineTag.Hanging:
            {
                if (!direction.IsHorizontal())
                {
                    return ClampToInt((long)xScale * 6 / 10);
                }
                uint ch = OtTag.ScriptFromOtTag(scriptTag.Value).ToString() switch
                {
                    "Beng" => 0x0995, "Deva" => 0x0915, "Gujr" => 0x0a95, "Guru" => 0x0a15, "Tibt" => 0x0f40,
                    "Limb" => 0x1901, "Sylo" => 0xa807, "Phag" => 0xa840, "Mtei" => 0xabc0, "Shrd" => 0x11191,
                    "Takr" => 0x1168c, "Modi" => 0x1160e, "Sidd" => 0x11590, "Tirh" => 0x1148f, "Marc" => 0x11c72,
                    "Newa" => 0x1140e, "Soyo" => 0x11a5c, "Zanb" => 0x11a0b, "Dogr" => 0x1180a, "Gong" => 0x11d6c,
                    "Nand" => 0x119b0, _ => 0,
                };
                if (ch != 0 && font.TryGetNominalGlyph(ch, out uint glyph) && font.TryGetGlyphExtents(glyph, out GlyphExtents e))
                {
                    return e.YBearing;
                }
                return ClampToInt((long)yScale * 6 / 10);
            }
            case LayoutBaselineTag.IdeoEmboxCentral:
            {
                int top = GetBaselineWithFallback(font, LayoutBaselineTag.IdeoEmboxTopOrRight, direction, scriptTag, languageTag);
                int bottom = GetBaselineWithFallback(font, LayoutBaselineTag.IdeoEmboxBottomOrLeft, direction, scriptTag, languageTag);
                return ClampToInt(((long)top + bottom) / 2);
            }
            case LayoutBaselineTag.IdeoFaceCentral:
            {
                int top = GetBaselineWithFallback(font, LayoutBaselineTag.IdeoFaceTopOrRight, direction, scriptTag, languageTag);
                int bottom = GetBaselineWithFallback(font, LayoutBaselineTag.IdeoFaceBottomOrLeft, direction, scriptTag, languageTag);
                return ClampToInt(((long)top + bottom) / 2);
            }
            default:
                return 0;
        }
    }

    // ---- JSTF.

    /// <summary><c>hb_ot_layout_get_extender_glyphs</c>: the JSTF extender glyphs of the script.</summary>
    public static int GetExtenderGlyphs(Face face, Script script, Language language, int start, Span<uint> glyphs, out int count)
    {
        ChooseLayoutTags(script, language, default, 0, false, out uint scriptTag, out _);
        ReadOnlySpan<byte> j = BaseJstfTables.Get(face).Jstf.Span;
        int e = BaseTable.JstfExtenders(j, scriptTag, out int w);
        ReadOnlyMemory<byte> mem = BaseJstfTables.Get(face).Jstf;
        int total = e == 0 ? 0 : R.U16(j, e);
        return Page(total, start, glyphs, out count, i => w == 3 ? R.U24(mem.Span, e + 2 + (i * 3)) : R.U16(mem.Span, e + 2 + (i * 2)));
    }
}
