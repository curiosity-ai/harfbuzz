// Differential tests of the hb-ot-layout public API (script/feature enumeration, lookup collection,
// glyph collection and GSUB closure) against native HarfBuzz on the corpus fonts with GSUB or GPOS.
// Run with HB_ORACLE_LIB pointing at a 15.2 build of .references/harfbuzz to compare with 15.2.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HarfBuzz.NativeTests;

internal static unsafe partial class OracleNative
{
    [LibraryImport(Lib)]
    public static partial nint hb_set_create();

    [LibraryImport(Lib)]
    public static partial void hb_set_destroy(nint set);

    [LibraryImport(Lib)]
    public static partial void hb_set_add(nint set, uint g);

    [LibraryImport(Lib)]
    public static partial int hb_set_next(nint set, uint* g);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_table_get_script_tags(nint face, uint table, uint start, uint* count, uint* tags);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_table_get_feature_tags(nint face, uint table, uint start, uint* count, uint* tags);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_script_get_language_tags(nint face, uint table, uint script, uint start, uint* count, uint* tags);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_language_get_feature_indexes(nint face, uint table, uint script, uint language, uint start, uint* count, uint* indexes);

    [LibraryImport(Lib)]
    public static partial int hb_ot_layout_language_get_required_feature(nint face, uint table, uint script, uint language, uint* index, uint* tag);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_feature_get_lookups(nint face, uint table, uint feature, uint start, uint* count, uint* lookups);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_table_get_lookup_count(nint face, uint table);

    [LibraryImport(Lib)]
    public static partial void hb_ot_layout_collect_lookups(nint face, uint table, uint* scripts, uint* languages, uint* features, nint lookups);

    [LibraryImport(Lib)]
    public static partial void hb_ot_layout_collect_features(nint face, uint table, uint* scripts, uint* languages, uint* features, nint featureIndexes);

    [LibraryImport(Lib)]
    public static partial void hb_ot_layout_lookup_collect_glyphs(nint face, uint table, uint lookup, nint before, nint input, nint after, nint output);

    [LibraryImport(Lib)]
    public static partial void hb_ot_layout_lookups_substitute_closure(nint face, nint lookups, nint glyphs);

    [LibraryImport(Lib)]
    public static partial void hb_ot_layout_lookup_substitute_closure(nint face, uint lookup, nint glyphs);

    [LibraryImport(Lib)]
    public static partial void hb_face_collect_unicodes(nint face, nint set);
}

public sealed class LayoutApiDifferentialTests
{
    private const uint GsubTag = 0x47535542, GposTag = 0x47504F53;

    // Lookups per font that get a per-lookup closure and collect_glyphs comparison.
    private const int MaxLookups = 80;

    private static IEnumerable<CorpusFont> SelectFonts() =>
        FontCorpus.All.Where(f => f.Group != "system");

    [Fact]
    public void LayoutQueriesMatchNative()
    {
        var failures = new List<string>();
        int fonts = 0;
        foreach (CorpusFont font in SelectFonts())
        {
            byte[] data = font.Data;
            Face face;
            try
            {
                face = new Face(data, font.Index);
            }
            catch (FontFormatException)
            {
                continue;
            }
            if (!face.HasTable(Tags.Gsub) && !face.HasTable(Tags.Gpos))
            {
                font.Unload();
                continue;
            }
            fonts++;
            string managed = ManagedDigest(face);
            string native = NativeDigest(data, font.Index);
            if (managed != native)
            {
                failures.Add($"{font.Path}#{font.Index}: {FirstDifference(managed, native)}");
            }
            font.Unload();
        }
        string summary = $"layout API: {fonts} faces with GSUB/GPOS, {failures.Count} mismatch native HarfBuzz {OracleNative.Version}";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "native-layout.txt"), [summary, "", .. failures]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count <= Baseline, summary + "\n" + string.Join('\n', failures.Take(20)));
    }

    // Against 15.2 every face matches (context-format6.ttf, a beyond-64k ContextFormat6, included). Native 15.0
    // differs on 5, all 15.0 → 15.2 changes: context-format6.ttf (15.0 has no beyond-64k support), an
    // empty-directory face whose script list 15.0 still reads, two per-lookup closures where 15.2 stops contextual
    // recursion at non-1:1 lookups (covered sequence indices), and gsub-closure-stages.ttf, which 15.2 closes one
    // stage further.
    private static int Baseline => OracleNative.Version.StartsWith("15.2", StringComparison.Ordinal) ? 0 : 5;

    private static string FirstDifference(string a, string b)
    {
        string[] la = a.Split('\n'), lb = b.Split('\n');
        for (int i = 0; i < Math.Max(la.Length, lb.Length); i++)
        {
            string x = i < la.Length ? la[i] : "<end>", y = i < lb.Length ? lb[i] : "<end>";
            if (x != y)
            {
                return $"line {i}: managed «{Trim(x)}» native «{Trim(y)}»";
            }
        }
        return "?";
    }

    private static string Trim(string s) => s.Length > 300 ? s[..300] + "…" : s;

    private static string Format(IEnumerable<uint> values) => string.Join(',', values.Select(v => v.ToString(CultureInfo.InvariantCulture)));

    private static string Ranges(IEnumerable<uint> values)
    {
        var sb = new StringBuilder();
        uint start = 0, prev = 0;
        bool any = false;
        foreach (uint v in values)
        {
            if (any && v == prev + 1)
            {
                prev = v;
                continue;
            }
            if (any)
            {
                sb.Append(start == prev ? $"{start}," : $"{start}-{prev},");
            }
            start = prev = v;
            any = true;
        }
        if (any)
        {
            sb.Append(start == prev ? $"{start}" : $"{start}-{prev}");
        }
        return sb.ToString();
    }

    // ---- Managed.

    internal static string ManagedDigest(Face face)
    {
        var sb = new StringBuilder();
        foreach (uint table in new[] { GsubTag, GposTag })
        {
            var t = new Tag(table);
            var scripts = OtLayoutInfo.GetScriptTags(face, t);
            sb.Append("scripts ").AppendLine(Format(scripts.Select(s => s.Value)));
            for (int s = 0; s < scripts.Length; s++)
            {
                var langs = OtLayoutInfo.GetLanguageTags(face, t, s);
                sb.Append(" langs ").AppendLine(Format(langs.Select(l => l.Value)));
                for (int l = -1; l < langs.Length; l++)
                {
                    int li = l < 0 ? OtLayoutInfo.DefaultLanguageIndex : l;
                    bool req = OtLayoutInfo.TryGetRequiredFeature(face, t, s, li, out int rfi, out Tag rft);
                    sb.Append("  ").Append(req ? 1 : 0).Append(' ').Append(rfi).Append(' ').Append(rft.Value).Append(' ')
                        .AppendLine(Format(OtLayoutInfo.GetFeatureIndexes(face, t, s, li).Select(i => (uint)i)));
                }
            }
            var features = OtLayoutInfo.GetFeatureTags(face, t);
            sb.Append("features ").AppendLine(Format(features.Select(f => f.Value)));
            for (int f = 0; f < features.Length; f++)
            {
                sb.Append(' ').AppendLine(Format(OtLayoutInfo.GetFeatureLookups(face, t, f).Select(i => (uint)i)));
            }
            int lookupCount = OtLayoutInfo.GetLookupCount(face, t);
            sb.Append("lookups ").Append(lookupCount).AppendLine();
            var all = new Set();
            OtLayoutInfo.CollectLookups(face, t, null, null, null, all);
            sb.Append("collect ").AppendLine(Ranges(all));
            var fi = new Set();
            OtLayoutInfo.CollectFeatures(face, t, null, null, null, fi);
            sb.Append("features ").AppendLine(Ranges(fi));
            for (int l = 0; l < Math.Min(lookupCount, MaxLookups); l++)
            {
                Set b = new(), i = new(), a = new(), o = new();
                OtLayoutInfo.LookupCollectGlyphs(face, t, l, b, i, a, o);
                sb.Append(" cg ").Append(Ranges(b)).Append(" | ").Append(Ranges(i)).Append(" | ").Append(Ranges(a)).Append(" | ").AppendLine(Ranges(o));
            }
        }
        // GSUB closure of the cmap glyphs.
        var font = new Font(face);
        var cmapGlyphs = new Set();
        var unicodes = new Set();
        face.CollectUnicodes(unicodes);
        foreach (uint u in unicodes)
        {
            if (font.TryGetNominalGlyph(u, out uint g))
            {
                cmapGlyphs.Add(g);
            }
        }
        int gsubLookups = OtLayoutInfo.GetLookupCount(face, new Tag(GsubTag));
        var closure = cmapGlyphs.Copy();
        OtLayoutInfo.LookupsSubstituteClosure(face, null, closure);
        sb.Append("closure ").AppendLine(Ranges(closure));
        for (int l = 0; l < Math.Min(gsubLookups, MaxLookups); l++)
        {
            var one = cmapGlyphs.Copy();
            OtLayoutInfo.LookupSubstituteClosure(face, l, one);
            sb.Append(" lc ").AppendLine(Ranges(one));
        }
        return sb.ToString();
    }

    // ---- Native.

    private static unsafe uint[] NativeSet(nint set)
    {
        var r = new List<uint>();
        uint g = uint.MaxValue;
        while (OracleNative.hb_set_next(set, &g) != 0)
        {
            r.Add(g);
        }
        return [.. r];
    }

    private static unsafe uint[] Paged(Func<uint, nint, nint, uint> get)
    {
        var r = new List<uint>();
        uint* buf = stackalloc uint[7];
        uint start = 0;
        while (true)
        {
            uint count = 7;
            uint total = get(start, (nint)(&count), (nint)buf);
            for (uint i = 0; i < count; i++)
            {
                r.Add(buf[i]);
            }
            start += count;
            if (count == 0 || start >= total)
            {
                break;
            }
        }
        return [.. r];
    }

    internal static unsafe string NativeDigest(byte[] data, int index)
    {
        var sb = new StringBuilder();
        fixed (byte* p = data)
        {
            nint blob = OracleNative.hb_blob_create(p, (uint)data.Length, 1, 0, 0);
            nint face = OracleNative.hb_face_create(blob, (uint)index);
            try
            {
                foreach (uint table in new[] { GsubTag, GposTag })
                {
                    uint[] scripts = Paged((s, c, b) => OracleNative.hb_ot_layout_table_get_script_tags(face, table, s, (uint*)c, (uint*)b));
                    sb.Append("scripts ").AppendLine(Format(scripts));
                    for (uint s = 0; s < scripts.Length; s++)
                    {
                        uint[] langs = Paged((st, c, b) => OracleNative.hb_ot_layout_script_get_language_tags(face, table, s, st, (uint*)c, (uint*)b));
                        sb.Append(" langs ").AppendLine(Format(langs));
                        for (int l = -1; l < langs.Length; l++)
                        {
                            uint li = l < 0 ? 0xFFFFu : (uint)l;
                            uint rfi = 0, rft = 0;
                            bool req = OracleNative.hb_ot_layout_language_get_required_feature(face, table, s, li, &rfi, &rft) != 0;
                            uint[] fis = Paged((st, c, b) => OracleNative.hb_ot_layout_language_get_feature_indexes(face, table, s, li, st, (uint*)c, (uint*)b));
                            sb.Append("  ").Append(req ? 1 : 0).Append(' ').Append(rfi).Append(' ').Append(rft).Append(' ').AppendLine(Format(fis));
                        }
                    }
                    uint[] features = Paged((s, c, b) => OracleNative.hb_ot_layout_table_get_feature_tags(face, table, s, (uint*)c, (uint*)b));
                    sb.Append("features ").AppendLine(Format(features));
                    for (uint f = 0; f < features.Length; f++)
                    {
                        sb.Append(' ').AppendLine(Format(Paged((s, c, b) => OracleNative.hb_ot_layout_feature_get_lookups(face, table, f, s, (uint*)c, (uint*)b))));
                    }
                    uint lookupCount = OracleNative.hb_ot_layout_table_get_lookup_count(face, table);
                    sb.Append("lookups ").Append(lookupCount).AppendLine();
                    nint all = OracleNative.hb_set_create();
                    OracleNative.hb_ot_layout_collect_lookups(face, table, null, null, null, all);
                    sb.Append("collect ").AppendLine(Ranges(NativeSet(all)));
                    OracleNative.hb_set_destroy(all);
                    nint fi = OracleNative.hb_set_create();
                    OracleNative.hb_ot_layout_collect_features(face, table, null, null, null, fi);
                    sb.Append("features ").AppendLine(Ranges(NativeSet(fi)));
                    OracleNative.hb_set_destroy(fi);
                    for (uint l = 0; l < Math.Min(lookupCount, (uint)MaxLookups); l++)
                    {
                        nint b = OracleNative.hb_set_create(), i = OracleNative.hb_set_create(), a = OracleNative.hb_set_create(), o = OracleNative.hb_set_create();
                        OracleNative.hb_ot_layout_lookup_collect_glyphs(face, table, l, b, i, a, o);
                        sb.Append(" cg ").Append(Ranges(NativeSet(b))).Append(" | ").Append(Ranges(NativeSet(i))).Append(" | ").Append(Ranges(NativeSet(a))).Append(" | ").AppendLine(Ranges(NativeSet(o)));
                        OracleNative.hb_set_destroy(b);
                        OracleNative.hb_set_destroy(i);
                        OracleNative.hb_set_destroy(a);
                        OracleNative.hb_set_destroy(o);
                    }
                }
                nint font = OracleNative.hb_font_create(face);
                nint unicodes = OracleNative.hb_set_create();
                OracleNative.hb_face_collect_unicodes(face, unicodes);
                var cmapGlyphs = new List<uint>();
                foreach (uint u in NativeSet(unicodes))
                {
                    uint g = 0;
                    if (OracleNative.hb_font_get_nominal_glyph(font, u, &g) != 0)
                    {
                        cmapGlyphs.Add(g);
                    }
                }
                OracleNative.hb_set_destroy(unicodes);
                nint closure = OracleNative.hb_set_create();
                foreach (uint g in cmapGlyphs)
                {
                    OracleNative.hb_set_add(closure, g);
                }
                OracleNative.hb_ot_layout_lookups_substitute_closure(face, 0, closure);
                sb.Append("closure ").AppendLine(Ranges(NativeSet(closure)));
                OracleNative.hb_set_destroy(closure);
                uint gsubLookups = OracleNative.hb_ot_layout_table_get_lookup_count(face, GsubTag);
                for (uint l = 0; l < Math.Min(gsubLookups, (uint)MaxLookups); l++)
                {
                    nint one = OracleNative.hb_set_create();
                    foreach (uint g in cmapGlyphs)
                    {
                        OracleNative.hb_set_add(one, g);
                    }
                    OracleNative.hb_ot_layout_lookup_substitute_closure(face, l, one);
                    sb.Append(" lc ").AppendLine(Ranges(NativeSet(one)));
                    OracleNative.hb_set_destroy(one);
                }
                OracleNative.hb_font_destroy(font);
            }
            finally
            {
                OracleNative.hb_face_destroy(face);
                OracleNative.hb_blob_destroy(blob);
            }
        }
        return sb.ToString();
    }
}
