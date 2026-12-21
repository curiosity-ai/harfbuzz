// The hb_face_* / hb_font_* / hb_ot_* part of the C-shaped test shim (see HbApi.cs).
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1707, IDE0060

internal static partial class HbApi
{
    private static readonly Face s_emptyFace = new(ReadOnlyMemory<byte>.Empty);
    private static readonly Font s_emptyFont = new(s_emptyFace);

    public static Face hb_test_open_font_file(string path) => ApiFonts.Face(path);
    public static Face hb_face_get_empty() => s_emptyFace;
    public static void hb_face_destroy(Face? f) { }
    public static Font hb_font_create(Face face) => new(face);
    public static Font hb_font_get_empty() => s_emptyFont;
    public static Face hb_font_get_face(Font font) => font.Face;
    public static void hb_font_destroy(Font? f) { }
    public static void hb_font_set_scale(Font font, int x, int y) => font.SetScale(x, y);
    public static void hb_font_set_scale(Font font, double x, double y) => font.SetScale((int)x, (int)y);
    public static bool hb_font_get_glyph_from_name(Font font, string name, int len, ref uint glyph)
    {
        bool ok = font.TryGetGlyphFromName(len < 0 ? name : name[..len], out uint g);
        glyph = g;
        return ok;
    }

    private static Span<T> Capacity<T>(T[] array, uint count) => array.AsSpan(0, (int)Math.Min(count, (uint)array.Length));

    // ---- hb-ot-layout.
    public static readonly Tag HB_OT_TAG_GSUB = OtLayoutInfo.GsubTableTag;
    public static readonly Tag HB_OT_TAG_GPOS = OtLayoutInfo.GposTableTag;
    public static void hb_ot_layout_lookup_collect_glyphs(Face face, Tag table, uint lookup, Set? before, Set? input, Set? after, Set? output) =>
        OtLayoutInfo.LookupCollectGlyphs(face, table, (int)lookup, before, input, after, output);

    // ---- hb-ot-math.
    public static bool hb_ot_math_has_data(Face face) => OtMath.HasData(face);
    public static int hb_ot_math_get_constant(Font font, MathConstant c) => OtMath.GetConstant(font, c);
    public static int hb_ot_math_get_glyph_italics_correction(Font font, uint g) => OtMath.GetGlyphItalicsCorrection(font, g);
    public static int hb_ot_math_get_glyph_top_accent_attachment(Font font, uint g) => OtMath.GetGlyphTopAccentAttachment(font, g);
    public static bool hb_ot_math_is_glyph_extended_shape(Face face, uint g) => OtMath.IsGlyphExtendedShape(face, g);
    public static int hb_ot_math_get_glyph_kerning(Font font, uint g, MathKern k, int h) => OtMath.GetGlyphKerning(font, g, k, h);
    public static uint hb_ot_math_get_glyph_kernings(Font font, uint g, MathKern k, uint start, object? count, object? entries) =>
        (uint)OtMath.GetGlyphKernings(font, g, k, (int)Math.Min(start, int.MaxValue), [], out _);
    public static uint hb_ot_math_get_glyph_kernings(Font font, uint g, MathKern k, uint start, ref uint count, MathKernEntry[] entries)
    {
        uint r = (uint)OtMath.GetGlyphKernings(font, g, k, (int)Math.Min(start, int.MaxValue), Capacity(entries, count), out int n);
        count = (uint)n;
        return r;
    }
    public static uint hb_ot_math_get_glyph_variants(Font font, uint g, Direction d, uint start, object? count, object? variants) =>
        (uint)OtMath.GetGlyphVariants(font, g, d, (int)Math.Min(start, int.MaxValue), [], out _);
    public static uint hb_ot_math_get_glyph_variants(Font font, uint g, Direction d, uint start, ref uint count, MathGlyphVariant[] variants)
    {
        uint r = (uint)OtMath.GetGlyphVariants(font, g, d, (int)Math.Min(start, int.MaxValue), Capacity(variants, count), out int n);
        count = (uint)n;
        return r;
    }
    public static int hb_ot_math_get_min_connector_overlap(Font font, Direction d) => OtMath.GetMinConnectorOverlap(font, d);
    public static uint hb_ot_math_get_glyph_assembly(Font font, uint g, Direction d, uint start, object? count, object? parts, object? corr) =>
        (uint)OtMath.GetGlyphAssembly(font, g, d, (int)Math.Min(start, int.MaxValue), [], out _, out _);
    public static uint hb_ot_math_get_glyph_assembly(Font font, uint g, Direction d, uint start, object? count, object? parts, ref int corr)
    {
        uint r = (uint)OtMath.GetGlyphAssembly(font, g, d, (int)Math.Min(start, int.MaxValue), [], out _, out int c);
        corr = c;
        return r;
    }
    public static uint hb_ot_math_get_glyph_assembly(Font font, uint g, Direction d, uint start, ref uint count, MathGlyphPart[] parts, ref int corr)
    {
        uint r = (uint)OtMath.GetGlyphAssembly(font, g, d, (int)Math.Min(start, int.MaxValue), Capacity(parts, count), out int n, out int c);
        count = (uint)n;
        corr = c;
        return r;
    }
    public static uint hb_ot_math_get_glyph_assembly(Font font, uint g, Direction d, uint start, ref uint count, MathGlyphPart[] parts, object? corr)
    {
        int unused = 0;
        return hb_ot_math_get_glyph_assembly(font, g, d, start, ref count, parts, ref unused);
    }
}

internal static partial class HbApi
{
    public static Face hb_face_builder_create() => Face.CreateBuilder();
    public static void HB_FACE_ADD_TABLE(Face face, string tag, byte[] data) => face.BuilderAddTable(Tag.Create(tag), data);
    public static void hb_face_set_upem(Face face, uint upem) => face.SetUpem((int)upem);
}

internal static partial class HbApi
{
    public static uint HB_TAG(char a, char b, char c, char d) => Tag.Create(a, b, c, d).Value;
    public static float hb_style_get_value(Font font, StyleTag tag) => OtStyle.GetValue(font, tag);
    public static void hb_font_set_ptem(Font font, float ptem) => font.Ptem = ptem;
    public static void hb_font_set_var_named_instance(Font font, uint instance) => font.SetVariationNamedInstance(instance);
    public static void hb_font_set_synthetic_slant(Font font, float slant) => font.SetSyntheticSlant(slant);
}

internal static partial class HbApi
{
    public static bool hb_font_get_glyph_name(Font font, uint glyph, char[]? name, uint size) =>
        font.TryGetGlyphName(glyph, name is null ? [] : name.AsSpan(0, (int)size), out _);
    public static void g_assert_cmpstr(char[] a, string op, string b) => g_assert_cmpstr(new string(a, 0, Array.IndexOf(a, '\0') is int n and >= 0 ? n : a.Length), op, b);
    public static void g_assert_cmpint(char a, string op, long b) => g_assert_cmpint((long)a, op, b);
    public static Font hb_font_create_sub_font(Font parent) => Font.CreateSubFont(parent);
    public static void hb_face_set_glyph_count(Face face, uint count) => face.SetGlyphCount((int)count);
    public static void hb_face_set_index(Face face, uint index) => face.SetIndex((int)index);
}

internal static partial class HbApi
{
    public static uint hb_ot_fetch_bits(Face face, OtBitsTag tag) => OtFetch.GetBits(face, tag);
    public static int hb_ot_fetch_number(Face face, OtNumberTag tag) => OtFetch.GetNumber(face, tag);
}

internal static partial class HbApi
{
    public const uint HB_OT_TAG_DEFAULT_SCRIPT = 0x44464C54;
    public const uint HB_OT_TAG_DEFAULT_LANGUAGE = 0x64666C74;
    public static uint HB_TAG_CHAR4(string s) => Tag.Create(s).Value;
    public static uint hb_tag_from_string(string? s, int len) => Tag.FromString(len < 0 ? s : s.AsSpan(0, len)).Value;
    public static Script hb_script_from_string(string? s, int len) => Script.Parse(len < 0 ? s : s.AsSpan(0, len));
    public static Language hb_language_from_string(string? s, int len) => Language.FromString(len < 0 ? s : s.AsSpan(0, len));
    public static string? hb_language_to_string(Language l) => l.Value;
    public static Script hb_ot_tag_to_script(uint tag) => OtLayoutInfo.TagToScript(new Tag(tag));
    public static Language hb_ot_tag_to_language(uint tag) => OtLayoutInfo.TagToLanguage(new Tag(tag));
    public static void hb_ot_tags_from_script_and_language(Script script, Language language, ref uint scriptCount, uint[] scriptTags, object? languageCount, object? languageTags)
    {
        Tag[] t = new Tag[scriptCount];
        OtLayoutInfo.TagsFromScriptAndLanguage(script, language, t, out int n, [], out _);
        for (int i = 0; i < n; i++)
        {
            scriptTags[i] = t[i].Value;
        }
        scriptCount = (uint)n;
    }
    public static void g_assert_cmphex(Script a, string op, Script b) => Cmp(a.Tag, op, b.Tag);
}

internal static partial class HbApi
{
    public static readonly Language HB_LANGUAGE_INVALID = Language.Invalid;
    public const uint HB_OT_MAX_TAGS_PER_SCRIPT = (uint)OtLayoutInfo.MaxTagsPerScript;
    public const uint HB_OT_MAX_TAGS_PER_LANGUAGE = (uint)OtLayoutInfo.MaxTagsPerLanguage;
}

internal static partial class HbApi
{
    public static bool hb_ot_metrics_get_position(Font font, MetricsTag tag, ref int position)
    {
        bool ok = OtMetricsInfo.TryGetPosition(font, tag, out int p);
        if (ok)
        {
            position = p;
        }
        return ok;
    }
    public static bool hb_ot_metrics_get_position(Font font, MetricsTag tag, object? position) => OtMetricsInfo.TryGetPosition(font, tag, out _);
    public static void hb_ot_metrics_get_position_with_fallback(Font font, MetricsTag tag, ref int position) => position = OtMetricsInfo.GetPositionWithFallback(font, tag);
    public static void hb_ot_metrics_get_position_with_fallback(Font font, MetricsTag tag, object? position) => OtMetricsInfo.GetPositionWithFallback(font, tag);
    public static float hb_ot_metrics_get_variation(Font font, MetricsTag tag) => OtMetricsInfo.GetVariation(font, tag);
    public static int hb_ot_metrics_get_x_variation(Font font, MetricsTag tag) => OtMetricsInfo.GetXVariation(font, tag);
    public static int hb_ot_metrics_get_y_variation(Font font, MetricsTag tag) => OtMetricsInfo.GetYVariation(font, tag);
    public static void hb_font_set_var_coords_design(Font font, float[] coords, uint n) => font.SetVariationCoordsDesign(coords.AsSpan(0, (int)n));
    public static void hb_font_set_var_coords_normalized(Font font, int[] coords, uint n) => font.SetVariationCoordsNormalized(coords.AsSpan(0, (int)n));
    public static void hb_font_get_extents_for_direction(Font font, Direction d, ref FontExtents e) => e = font.GetExtentsForDirection(d);
    public static bool hb_font_get_glyph_extents(Font font, uint glyph, ref GlyphExtents e)
    {
        bool ok = font.TryGetGlyphExtents(glyph, out GlyphExtents x);
        e = x;
        return ok;
    }
    public static int hb_font_get_glyph_h_advance(Font font, uint glyph) => font.GetGlyphHAdvance(glyph);
    public static int hb_font_get_glyph_v_advance(Font font, uint glyph) => font.GetGlyphVAdvance(glyph);
    public static void hb_font_get_glyph_advance_for_direction(Font font, uint glyph, Direction d, ref int x, ref int y) => font.GetGlyphAdvanceForDirection(glyph, d, out x, out y);
    public static bool hb_font_get_glyph_v_origin(Font font, uint glyph, ref int x, ref int y) => font.TryGetGlyphVOrigin(glyph, out x, out y);
    public static bool hb_font_get_glyph_h_origin(Font font, uint glyph, ref int x, ref int y) => font.TryGetGlyphHOrigin(glyph, out x, out y);
    public static uint hb_face_get_upem(Face face) => (uint)face.Upem;
    public static uint hb_face_get_glyph_count(Face face) => (uint)face.GlyphCount;
    public static Face hb_test_open_font_file_with_index(string path, uint index) => ApiFonts.Face(path, (int)index);
}

internal static partial class HbApi
{
    public static void hb_font_get_glyph_origin_for_direction(Font font, uint glyph, Direction d, ref int x, ref int y) => font.GetGlyphOriginForDirection(glyph, d, out x, out y);
    public static void hb_font_set_variations(Font font, ref Variation v, uint n) => font.SetVariations(n == 0 ? [] : [v]);
    public static void hb_font_set_variations(Font font, Variation[] v, uint n) => font.SetVariations(v.AsSpan(0, (int)n));
}
