// The hb-subset, face, blob and font parts of the C-shaped shim (see HbApi.cs), used by the ports of
// test/api/test-subset*.c.
using System.Runtime.CompilerServices;
using HarfBuzz.Subset;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1707

/// <summary><c>hb_blob_t</c>: an immutable byte range.</summary>
internal sealed class Blob(ReadOnlyMemory<byte> data)
{
    public ReadOnlyMemory<byte> Data { get; } = data;
}

internal static partial class HbApi
{
    public const int HB_MEMORY_MODE_DUPLICATE = 0, HB_MEMORY_MODE_READONLY = 1, HB_MEMORY_MODE_WRITABLE = 2, HB_MEMORY_MODE_READONLY_MAY_MAKE_WRITABLE = 3;

    public const SubsetFlags HB_SUBSET_FLAGS_DEFAULT = SubsetFlags.Default;
    public const SubsetFlags HB_SUBSET_FLAGS_NO_HINTING = SubsetFlags.NoHinting;
    public const SubsetFlags HB_SUBSET_FLAGS_RETAIN_GIDS = SubsetFlags.RetainGids;
    public const SubsetFlags HB_SUBSET_FLAGS_DESUBROUTINIZE = SubsetFlags.Desubroutinize;
    public const SubsetFlags HB_SUBSET_FLAGS_NAME_LEGACY = SubsetFlags.NameLegacy;
    public const SubsetFlags HB_SUBSET_FLAGS_SET_OVERLAPS_FLAG = SubsetFlags.SetOverlapsFlag;
    public const SubsetFlags HB_SUBSET_FLAGS_PASSTHROUGH_UNRECOGNIZED = SubsetFlags.PassthroughUnrecognized;
    public const SubsetFlags HB_SUBSET_FLAGS_NOTDEF_OUTLINE = SubsetFlags.NotdefOutline;
    public const SubsetFlags HB_SUBSET_FLAGS_GLYPH_NAMES = SubsetFlags.GlyphNames;
    public const SubsetFlags HB_SUBSET_FLAGS_NO_PRUNE_UNICODE_RANGES = SubsetFlags.NoPruneUnicodeRanges;
    public const SubsetFlags HB_SUBSET_FLAGS_NO_LAYOUT_CLOSURE = SubsetFlags.NoLayoutClosure;
    public const SubsetFlags HB_SUBSET_FLAGS_OPTIMIZE_IUP_DELTAS = SubsetFlags.OptimizeIupDeltas;
    public const SubsetFlags HB_SUBSET_FLAGS_NO_BIDI_CLOSURE = SubsetFlags.NoBidiClosure;
    public const SubsetFlags HB_SUBSET_FLAGS_IFTB_REQUIREMENTS = SubsetFlags.IftbRequirements;
    public const SubsetFlags HB_SUBSET_FLAGS_RETAIN_NUM_GLYPHS = SubsetFlags.RetainNumGlyphs;
    public const SubsetFlags HB_SUBSET_FLAGS_DOWNGRADE_CFF2 = SubsetFlags.DowngradeCff2;
    public const SubsetFlags HB_SUBSET_FLAGS_CFF_IDENTITY_CHARSET = SubsetFlags.CffIdentityCharset;

    public const SubsetSets HB_SUBSET_SETS_GLYPH_INDEX = SubsetSets.GlyphIndex;
    public const SubsetSets HB_SUBSET_SETS_UNICODE = SubsetSets.Unicode;
    public const SubsetSets HB_SUBSET_SETS_NO_SUBSET_TABLE_TAG = SubsetSets.NoSubsetTableTag;
    public const SubsetSets HB_SUBSET_SETS_DROP_TABLE_TAG = SubsetSets.DropTableTag;
    public const SubsetSets HB_SUBSET_SETS_NAME_ID = SubsetSets.NameId;
    public const SubsetSets HB_SUBSET_SETS_NAME_LANG_ID = SubsetSets.NameLangId;
    public const SubsetSets HB_SUBSET_SETS_LAYOUT_FEATURE_TAG = SubsetSets.LayoutFeatureTag;
    public const SubsetSets HB_SUBSET_SETS_LAYOUT_SCRIPT_TAG = SubsetSets.LayoutScriptTag;

    public static uint HB_TAG(char a, char b, char c, char d) => ((uint)(byte)a << 24) | ((uint)(byte)b << 16) | ((uint)(byte)c << 8) | (byte)d;

    // ---- test helpers (hb-test.h, hb-subset-test.h).

    private static string? s_apiDir;

    /// <summary>test/api in the upstream checkout, or null when the references are missing.</summary>
    public static string? ApiDir => s_apiDir ??= FindApiDir();

    private static string? FindApiDir()
    {
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            string candidate = Path.Combine(dir, ".references", "harfbuzz", "test", "api");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    public static Face hb_test_open_font_file(string path)
    {
        string? dir = ApiDir;
        if (dir is null) Assert.Skip("upstream test/api fonts not found");
        return new Face(File.ReadAllBytes(Path.Combine(dir, path)));
    }

    public static SubsetInput hb_subset_test_create_input(Set codepoints)
    {
        SubsetInput input = new();
        input.Unicodes.Union(codepoints);
        return input;
    }

    public static SubsetInput hb_subset_test_create_input_from_glyphs(Set glyphs)
    {
        SubsetInput input = new();
        input.Glyphs.Union(glyphs);
        return input;
    }

    public static SubsetInput hb_subset_test_create_input_from_nameids(Set nameIds)
    {
        SubsetInput input = new();
        input.NameIds.SetFrom(nameIds);
        input.NameLanguages.AddRange(0, 0x5FFF);
        input.Flags = SubsetFlags.NameLegacy;
        return input;
    }

    public static Face hb_subset_test_create_subset(Face source, SubsetInput input)
    {
        Face? subset = hb_subset_or_fail(source, input);
        Assert.NotNull(subset);
        return subset;
    }

    public static Face hb_subset_test_create_subset_keep_notdef(Face source, SubsetInput input)
    {
        input.Flags |= SubsetFlags.NotdefOutline;
        return hb_subset_test_create_subset(source, input);
    }

    public static void hb_subset_test_check(Face expected, Face actual, uint table)
    {
        ReadOnlyMemory<byte> e = Resolve(expected).ReferenceTable(new Tag(table));
        ReadOnlyMemory<byte> a = Resolve(actual).ReferenceTable(new Tag(table));
        if (e.Length != 0 || a.Length != 0) hb_test_assert_blobs_equal(new Blob(e), new Blob(a));
    }

    public static void hb_subset_test_check_notdef_outline(Face source, SubsetInput input)
    {
        bool keep = (input.Flags & SubsetFlags.NotdefOutline) != 0;
        Face? subset = hb_subset_or_fail(source, input);
        Assert.NotNull(subset);
        Font sourceFont = hb_font_create(source);
        Font font = hb_font_create(subset);
        Assert.Equal(sourceFont.GetGlyphHAdvance(0), font.GetGlyphHAdvance(0));
        font.TryGetGlyphExtents(0, out GlyphExtents extents);
        if (keep)
        {
            Assert.True(extents.Width > 0);
        }
        else
        {
            Assert.Equal(0, extents.Width);
            Assert.Equal(0, extents.Height);
        }
        Assert.True(font.TryGetNominalGlyph('a', out uint glyph));
        Assert.True(font.TryGetGlyphExtents(glyph, out extents));
        Assert.True(extents.Width > 0);
    }

    public static void hb_test_assert_blobs_equal(Blob expected, Blob actual)
    {
        Assert.Equal(expected.Data.Length, actual.Data.Length);
        Assert.True(expected.Data.Span.SequenceEqual(actual.Data.Span), "blobs differ");
    }

    /// <summary><c>HB_FACE_ADD_TABLE</c> (hb-test.h).</summary>
    public static void HB_FACE_ADD_TABLE(Face face, string tag, byte[] data) =>
        hb_face_builder_add_table(face, HB_TAG(tag[0], tag[1], tag[2], tag[3]), new Blob(data));

    /// <summary>A C <c>char name[size] = "..."</c> array: <paramref name="init"/> zero-padded to <paramref name="size"/>.</summary>
    public static byte[] CBytes(int size, byte[] init)
    {
        byte[] a = new byte[size];
        init.AsSpan(0, Math.Min(size, init.Length)).CopyTo(a);
        return a;
    }

    public static void g_assert_cmpmem(ReadOnlySpan<byte> a, int alen, ReadOnlySpan<byte> b, int blen)
    {
        Assert.Equal(alen, blen);
        Assert.True(a[..alen].SequenceEqual(b[..blen]), "memory differs");
    }

    // ---- hb-blob.

    public static Blob hb_blob_create(byte[] data, uint length, int mode, object? userData, object? destroy) => new(data.AsMemory(0, (int)length));
    public static Blob hb_blob_create(byte[] data, int length, int mode, object? userData, object? destroy) => new(data.AsMemory(0, length));
    public static Blob? hb_blob_create_or_fail(byte[] data, uint length, int mode, object? userData, object? destroy) => new(data.AsMemory(0, (int)length));
    public static Blob? hb_blob_create_or_fail(byte[] data, int length, int mode, object? userData, object? destroy) => new(data.AsMemory(0, length));
    public static Blob hb_blob_create_sub_blob(Blob b, uint offset, uint length)
    {
        int o = (int)Math.Min(offset, (uint)b.Data.Length);
        return new(b.Data.Slice(o, (int)Math.Min(length, (uint)(b.Data.Length - o))));
    }
    public static void hb_blob_destroy(Blob? b) { }
    public static uint hb_blob_get_length(Blob b) => (uint)b.Data.Length;
    public static byte[] hb_blob_get_data(Blob b, ref uint length)
    {
        length = (uint)b.Data.Length;
        return b.Data.ToArray();
    }
    public static byte[] hb_blob_get_data(Blob b, object? length) => b.Data.ToArray();

    // ---- hb-face (with hb-face-builder).

    private static readonly ConditionalWeakTable<Face, Dictionary<uint, byte[]>> s_builders = new();

    public static Face hb_face_builder_create()
    {
        Face face = new(ReadOnlyMemory<byte>.Empty);
        s_builders.Add(face, []);
        return face;
    }

    public static bool hb_face_builder_add_table(Face builder, uint tag, Blob blob)
    {
        if (!s_builders.TryGetValue(builder, out Dictionary<uint, byte[]>? tables)) return false;
        tables[tag] = blob.Data.ToArray();
        return true;
    }

    /// <summary>A builder face becomes the font file built from its tables; any other face is itself.</summary>
    private static Face Resolve(Face face) =>
        s_builders.TryGetValue(face, out Dictionary<uint, byte[]>? tables) ? new Face(FaceBuilder.Build(tables) ?? []) : face;

    public static Face hb_face_create(Blob blob, uint index) => new(blob.Data, (int)index);
    public static Face hb_face_reference(Face face) => face;
    public static void hb_face_destroy(Face? face) { }
    public static Blob hb_face_reference_table(Face face, uint tag) => new(Resolve(face).ReferenceTable(new Tag(tag)));
    public static Blob hb_face_reference_blob(Face face) => new(Resolve(face).Data);
    public static uint hb_face_get_glyph_count(Face face) => (uint)Resolve(face).GlyphCount;

    public static uint hb_face_get_table_tags(Face face, uint startOffset, ref uint count, uint[] tags)
    {
        Tag[] all = Resolve(face).TableTags.ToArray();
        uint n = 0;
        for (uint i = startOffset; i < all.Length && n < count; i++) tags[n++] = all[i].Value;
        count = n;
        return (uint)all.Length;
    }

    public static void hb_face_collect_variation_selectors(Face face, Set output) => Resolve(face).CollectVariationSelectors(output);
    public static void hb_face_collect_variation_unicodes(Face face, uint selector, Set output) => Resolve(face).CollectVariationUnicodes(selector, output);
    public static void hb_face_collect_nominal_glyph_mapping(Face face, Map mapping, Set? unicodes) => Resolve(face).CollectNominalGlyphMapping(mapping, unicodes);

    // ---- hb-font.

    public static Font hb_font_create(Face face) => new(Resolve(face));
    public static void hb_font_destroy(Font? font) { }
    public static void hb_ot_font_set_funcs(Font font) { }
    public static void hb_font_set_scale(Font font, int x, int y) => font.SetScale(x, y);
    public static void hb_font_set_ppem(Font font, uint x, uint y) { font.XPpem = x; font.YPpem = y; }

    public static bool hb_font_get_nominal_glyph(Font font, uint unicode, ref uint glyph)
    {
        bool found = font.TryGetNominalGlyph(unicode, out uint g);
        glyph = g;
        return found;
    }

    public static bool hb_font_get_variation_glyph(Font font, uint unicode, uint selector, ref uint glyph)
    {
        bool found = font.TryGetVariationGlyph(unicode, selector, out uint g);
        glyph = g;
        return found;
    }

    public static int hb_font_get_glyph_h_advance(Font font, uint glyph) => font.GetGlyphHAdvance(glyph);

    public static bool hb_font_get_glyph_extents(Font font, uint glyph, ref GlyphExtents extents)
    {
        bool found = font.TryGetGlyphExtents(glyph, out GlyphExtents e);
        extents = e;
        return found;
    }

    public static bool hb_font_get_glyph_name(Font font, uint glyph, ref string name, int size)
    {
        bool found = font.TryGetGlyphName(glyph, out string n);
        name = found && n.Length >= size ? n[..(size - 1)] : n;
        return found;
    }

    public static void hb_font_set_variations(Font font, Variation[] variations, uint count) => font.SetVariations(variations.AsSpan(0, (int)count));

    // ---- hb-subset.

    public static SubsetInput hb_subset_input_create_or_fail() => new();
    public static void hb_subset_input_destroy(SubsetInput? input) { }
    public static Set hb_subset_input_unicode_set(SubsetInput input) => input.Unicodes;
    public static Set hb_subset_input_glyph_set(SubsetInput input) => input.Glyphs;
    public static Set hb_subset_input_set(SubsetInput input, SubsetSets which) => input.GetSet(which);
    public static SubsetFlags hb_subset_input_get_flags(SubsetInput input) => input.Flags;
    public static void hb_subset_input_set_flags(SubsetInput input, SubsetFlags flags) => input.Flags = flags;
    public static void hb_subset_input_set_flags(SubsetInput input, uint flags) => input.Flags = (SubsetFlags)flags;
    public static void hb_subset_input_keep_everything(SubsetInput input) => input.KeepEverything();
    public static bool hb_subset_input_pin_all_axes_to_default(SubsetInput input, Face face) => input.PinAllAxesToDefault(Resolve(face));
    public static bool hb_subset_input_pin_axis_to_default(SubsetInput input, Face face, uint tag) => input.PinAxisToDefault(Resolve(face), new Tag(tag));
    public static bool hb_subset_input_pin_axis_location(SubsetInput input, Face face, uint tag, float value) => input.PinAxisLocation(Resolve(face), new Tag(tag), value);
    public static bool hb_subset_input_set_axis_range(SubsetInput input, Face face, uint tag, float min, float max, float def) =>
        input.SetAxisRange(Resolve(face), new Tag(tag), min, max, def);

    public static bool hb_subset_input_override_name_table(SubsetInput input, uint nameId, uint platformId, uint encodingId, uint languageId, string? name, int length)
    {
        byte[] utf8 = name is null ? [] : System.Text.Encoding.UTF8.GetBytes(name);
        if (length >= 0) utf8 = utf8.AsSpan(0, Math.Min(length, utf8.Length)).ToArray();
        return input.OverrideNameTable((ushort)nameId, (ushort)platformId, (ushort)encodingId, (ushort)languageId, utf8);
    }

    /// <summary>The input's custom glyph mapping, written through <c>hb_map_*</c>.</summary>
    internal sealed class InputGlyphMap(Dictionary<uint, uint> map)
    {
        public Dictionary<uint, uint> Map { get; } = map;
    }

    public static InputGlyphMap hb_subset_input_old_to_new_glyph_mapping(SubsetInput input) => new(input.GlyphMap);
    public static void hb_map_set(InputGlyphMap m, uint k, uint v) => m.Map[k] = v;
    public static uint hb_map_get(InputGlyphMap m, uint k) => m.Map.TryGetValue(k, out uint v) ? v : Map.Invalid;
    public static bool hb_map_has(InputGlyphMap m, uint k) => m.Map.ContainsKey(k);
    public static void hb_map_clear(InputGlyphMap m) => m.Map.Clear();

    public static Face? hb_subset_or_fail(Face source, SubsetInput input) => Subsetter.SubsetFace(Resolve(source), input);
    public static Face hb_subset_preprocess(Face source) => Subsetter.Preprocess(Resolve(source));

    public static SubsetPlan? hb_subset_plan_create_or_fail(Face face, SubsetInput input) => SubsetPlan.Create(Resolve(face), input);
    public static void hb_subset_plan_destroy(SubsetPlan? plan) { }

    public static Map hb_subset_plan_old_to_new_glyph_mapping(SubsetPlan plan)
    {
        Map m = new();
        foreach ((uint k, uint v) in plan.OldToNewGlyphMapping) m.Set(k, v);
        return m;
    }
}
