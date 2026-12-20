// Differential tests of the face/font query API against native HarfBuzz on the corpus: hb-ot-name,
// hb-ot-math, hb-ot-meta, hb-ot-var, hb-style, glyph names, GDEF glyph classes and ligature carets,
// hb-ot-metrics positions and BASE baselines.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HarfBuzz.NativeTests;

internal static unsafe partial class OracleNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MathPart
    {
        public uint Glyph;
        public int Start;
        public int End;
        public int Full;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NameEntry
    {
        public uint NameId;
        public uint Var;
        public nint Language;
    }

    [LibraryImport(Lib)]
    public static partial NameEntry* hb_ot_name_list_names(nint face, uint* count);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_name_get_utf16(nint face, uint nameId, nint language, uint* size, ushort* text);

    [LibraryImport(Lib)]
    public static partial nint hb_language_to_string(nint language);

    [LibraryImport(Lib)]
    public static partial int hb_ot_math_has_data(nint face);

    [LibraryImport(Lib)]
    public static partial int hb_ot_math_get_constant(nint font, int constant);

    [LibraryImport(Lib)]
    public static partial int hb_ot_math_get_glyph_italics_correction(nint font, uint glyph);

    [LibraryImport(Lib)]
    public static partial int hb_ot_math_get_glyph_top_accent_attachment(nint font, uint glyph);

    [LibraryImport(Lib)]
    public static partial int hb_ot_math_is_glyph_extended_shape(nint face, uint glyph);

    [LibraryImport(Lib)]
    public static partial int hb_ot_math_get_glyph_kerning(nint font, uint glyph, int kern, int height);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_math_get_glyph_kernings(nint font, uint glyph, int kern, uint start, uint* count, (int, int)* entries);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_math_get_glyph_variants(nint font, uint glyph, int direction, uint start, uint* count, (uint, int)* variants);

    [LibraryImport(Lib)]
    public static partial int hb_ot_math_get_min_connector_overlap(nint font, int direction);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_math_get_glyph_assembly(nint font, uint glyph, int direction, uint start, uint* count, MathPart* parts, int* italics);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_meta_get_entry_tags(nint face, uint start, uint* count, uint* entries);

    [LibraryImport(Lib)]
    public static partial nint hb_ot_meta_reference_entry(nint face, uint tag);

    [LibraryImport(Lib)]
    public static partial uint hb_blob_get_length(nint blob);

    [LibraryImport(Lib)]
    public static partial int hb_ot_var_has_data(nint face);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_var_named_instance_get_subfamily_name_id(nint face, uint instance);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_var_named_instance_get_postscript_name_id(nint face, uint instance);

    [LibraryImport(Lib)]
    public static partial void hb_ot_var_normalize_coords(nint face, uint length, float* design, int* normalized);

    [LibraryImport(Lib)]
    public static partial float hb_style_get_value(nint font, uint tag);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_get_glyph_class(nint face, uint glyph);

    [LibraryImport(Lib)]
    public static partial uint hb_ot_layout_get_ligature_carets(nint font, int direction, uint glyph, uint start, uint* count, int* carets);

    [LibraryImport(Lib)]
    public static partial int hb_ot_metrics_get_position(nint font, uint tag, int* position);

    [LibraryImport(Lib)]
    public static partial void hb_ot_metrics_get_position_with_fallback(nint font, uint tag, int* position);

    [LibraryImport(Lib)]
    public static partial int hb_ot_layout_get_baseline2(nint font, uint baseline, int direction, uint script, nint language, int* coord);

    [LibraryImport(Lib)]
    public static partial void hb_ot_layout_get_baseline_with_fallback2(nint font, uint baseline, int direction, uint script, nint language, int* coord);
}

public sealed class FaceApiDifferentialTests
{
    private const int MaxGlyphs = 300;

    private static readonly uint[] s_metrics =
    [
        0x68617363, 0x68647363, 0x686C6770, 0x68636C61, 0x68636C64, 0x76617363, 0x76647363, 0x766C6770, 0x68637273, 0x6863726E,
        0x68636F66, 0x76637273, 0x7663726E, 0x76636F66, 0x78686774, 0x63706874, 0x73627873, 0x73627973, 0x7362786F, 0x7362796F,
        0x73707873, 0x73707973, 0x7370786F, 0x7370796F, 0x73747273, 0x7374726F, 0x756E6473, 0x756E646F,
    ];

    private static readonly uint[] s_styles = [0x6974616C, 0x6F70737A, 0x736C6E74, 0x536C6E74, 0x77647468, 0x77676874];

    private static readonly uint[] s_baselines = [0x726F6D6E, 0x68616E67, 0x69636662, 0x69636674, 0x49636663, 0x6964656F, 0x69647470, 0x49646365, 0x6D617468];

    private static readonly Script[] s_scripts = [Script.Latin, Script.Han, Script.Devanagari, Script.Arabic];

    private static readonly Direction[] s_directions = [Direction.LeftToRight, Direction.TopToBottom];

    private static int NativeDirection(Direction d) => d == Direction.LeftToRight ? 4 : 6;

    [Fact]
    public void FaceQueriesMatchNative()
    {
        // These APIs changed after 15.0 (metrics fallbacks, STAT, glyph-name escaping...); compare with 15.2 only.
        Assert.SkipUnless(OracleNative.Version.StartsWith("15.2", StringComparison.Ordinal), $"needs HB_ORACLE_LIB = HarfBuzz 15.2 (have {OracleNative.Version})");
        var failures = new List<string>();
        int faces = 0;
        foreach (CorpusFont font in FontCorpus.All.Where(f => f.Group != "system"))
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
            faces++;
            string managed = ManagedDigest(face);
            string native = NativeDigest(data, font.Index);
            if (managed != native)
            {
                failures.Add($"{font.Path}#{font.Index}: {FirstDifference(managed, native)}");
            }
            font.Unload();
        }
        string summary = $"face API: {faces} faces, {failures.Count} mismatch native HarfBuzz {OracleNative.Version}";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "native-face-api.txt"), [summary, "", .. failures]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count == 0, summary + "\n" + string.Join('\n', failures.Take(20)));
    }

    private static string FirstDifference(string a, string b)
    {
        string[] la = a.Split('\n'), lb = b.Split('\n');
        for (int i = 0; i < Math.Max(la.Length, lb.Length); i++)
        {
            string x = i < la.Length ? la[i] : "<end>", y = i < lb.Length ? lb[i] : "<end>";
            if (x != y)
            {
                return $"line {i}: managed «{Trunc(x)}» native «{Trunc(y)}»";
            }
        }
        return "?";
    }

    private static string Trunc(string s) => s.Length > 300 ? s[..300] + "…" : s;

    private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string ManagedDigest(Face face)
    {
        var sb = new StringBuilder();
        var font = new Font(face);
        // name
        foreach (OtNameEntry e in OtName.ListNames(face))
        {
            sb.Append("name ").Append((uint)e.NameId).Append(' ').Append(e.Language.ToString()).Append(' ')
                .AppendLine(OtName.GetString(face, e.NameId, e.Language));
        }
        int glyphs = Math.Min(face.GlyphCount, MaxGlyphs);
        // math
        sb.Append("math ").Append(OtMath.HasData(face)).AppendLine();
        if (OtMath.HasData(face))
        {
            for (int c = 0; c <= 56; c++)
            {
                sb.Append(OtMath.GetConstant(font, (MathConstant)c)).Append(',');
            }
            sb.Append(OtMath.GetMinConnectorOverlap(font, Direction.LeftToRight)).Append(',').Append(OtMath.GetMinConnectorOverlap(font, Direction.TopToBottom)).AppendLine();
            var kern = new MathKernEntry[64];
            var variants = new MathGlyphVariant[64];
            var parts = new MathGlyphPart[64];
            for (uint g = 0; g < glyphs; g++)
            {
                sb.Append(g).Append(": ").Append(OtMath.GetGlyphItalicsCorrection(font, g)).Append(' ').Append(OtMath.GetGlyphTopAccentAttachment(font, g))
                    .Append(' ').Append(OtMath.IsGlyphExtendedShape(face, g));
                for (int k = 0; k < 4; k++)
                {
                    foreach (int h in new[] { -100, 0, 250, 1000 })
                    {
                        sb.Append(' ').Append(OtMath.GetGlyphKerning(font, g, (MathKern)k, h));
                    }
                    int total = OtMath.GetGlyphKernings(font, g, (MathKern)k, 0, kern, out int n);
                    sb.Append(" k").Append(total).Append(':');
                    for (int i = 0; i < n; i++)
                    {
                        sb.Append(kern[i].MaxCorrectionHeight).Append('/').Append(kern[i].KernValue).Append(',');
                    }
                }
                foreach (Direction d in s_directions)
                {
                    int total = OtMath.GetGlyphVariants(font, g, d, 0, variants, out int n);
                    sb.Append(" v").Append(total).Append(':');
                    for (int i = 0; i < n; i++)
                    {
                        sb.Append(variants[i].Glyph).Append('/').Append(variants[i].Advance).Append(',');
                    }
                    total = OtMath.GetGlyphAssembly(font, g, d, 0, parts, out n, out int ic);
                    sb.Append(" a").Append(total).Append('/').Append(ic).Append(':');
                    for (int i = 0; i < n; i++)
                    {
                        MathGlyphPart p = parts[i];
                        sb.Append($"{p.Glyph}/{p.StartConnectorLength}/{p.EndConnectorLength}/{p.FullAdvance}/{(uint)p.Flags},");
                    }
                }
                sb.AppendLine();
            }
        }
        // meta
        var metaTags = new OtMetaTag[32];
        int metaTotal = OtMeta.GetEntryTags(face, 0, metaTags, out int metaCount);
        sb.Append("meta ").Append(metaTotal);
        for (int i = 0; i < metaCount; i++)
        {
            sb.Append(' ').Append((uint)metaTags[i]).Append('=').Append(OtMeta.ReferenceEntry(face, metaTags[i]).Length);
        }
        sb.AppendLine();
        // var
        OtVarAxisInfo[] axes = OtVar.GetAxisInfos(face);
        sb.Append("var ").Append(OtVar.HasData(face)).Append(' ').Append(axes.Length).AppendLine();
        foreach (OtVarAxisInfo a in axes)
        {
            sb.AppendLine($" axis {a.AxisIndex} {a.Tag.Value} {(uint)a.NameId} {(uint)a.Flags} {F(a.MinValue)} {F(a.DefaultValue)} {F(a.MaxValue)}");
        }
        int instances = OtVar.GetNamedInstanceCount(face);
        for (int i = 0; i <= instances; i++)
        {
            float[] coords = new float[axes.Length];
            int total = OtVar.GetNamedInstanceDesignCoords(face, i, coords, out int n);
            int[] norm = new int[axes.Length];
            OtVar.NormalizeCoords(face, coords, norm);
            sb.AppendLine($" inst {i} {(uint)OtVar.GetNamedInstanceSubfamilyNameId(face, i)} {(uint)OtVar.GetNamedInstancePostscriptNameId(face, i)} {total} {n} {string.Join(',', coords.Take(n).Select(F))} {string.Join(',', norm)}");
        }
        // style, at the default and the first two named instances
        for (int i = -1; i < Math.Min(instances, 2); i++)
        {
            var f = new Font(face);
            if (i >= 0)
            {
                f.SetVariationNamedInstance(i);
            }
            sb.Append("style");
            foreach (uint tag in s_styles)
            {
                sb.Append(' ').Append(F(OtStyle.GetValue(f, (StyleTag)tag)));
            }
            sb.AppendLine();
        }
        // glyph names, classes, carets
        var carets = new int[16];
        for (uint g = 0; g < glyphs; g++)
        {
            bool has = font.TryGetGlyphName(g, out string name);
            sb.Append(g).Append(' ').Append(has).Append(' ').Append(has ? name : "");
            if (has && name.Length > 0 && name.Length < 64)
            {
                bool back = font.TryGetGlyphFromName(name, out uint gg);
                sb.Append(' ').Append(back).Append(' ').Append(back ? gg : 0);
            }
            sb.Append(" c").Append((uint)OtLayoutInfo.GetGlyphClass(face, g));
            int total = OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, g, 0, carets, out int n);
            sb.Append(" l").Append(total).Append(':').Append(string.Join(',', carets.Take(n))).AppendLine();
        }
        // metrics
        sb.Append("metrics");
        foreach (uint tag in s_metrics)
        {
            bool ok = OtMetricsInfo.TryGetPosition(font, (MetricsTag)tag, out int pos);
            sb.Append(' ').Append(ok).Append('/').Append(ok ? pos : 0).Append('/').Append(OtMetricsInfo.GetPositionWithFallback(font, (MetricsTag)tag));
        }
        sb.AppendLine();
        // baselines
        sb.Append("base");
        foreach (uint tag in s_baselines)
        {
            foreach (Direction d in s_directions)
            {
                foreach (Script s in s_scripts)
                {
                    bool ok = OtLayoutInfo.TryGetBaseline(font, (LayoutBaselineTag)tag, d, s, Language.Invalid, out int c);
                    sb.Append(' ').Append(ok).Append('/').Append(ok ? c : 0).Append('/').Append(OtLayoutInfo.GetBaselineWithFallback(font, (LayoutBaselineTag)tag, d, s, Language.Invalid));
                }
            }
        }
        sb.AppendLine();
        return sb.ToString();
    }

    private static unsafe string NativeDigest(byte[] data, int index)
    {
        var sb = new StringBuilder();
        fixed (byte* p = data)
        {
            nint blob = OracleNative.hb_blob_create(p, (uint)data.Length, 1, 0, 0);
            nint face = OracleNative.hb_face_create(blob, (uint)index);
            nint font = OracleNative.hb_font_create(face);
            try
            {
                uint count;
                var names = OracleNative.hb_ot_name_list_names(face, &count);
                ushort[] textBuf = new ushort[65536];
                for (uint i = 0; i < count; i++)
                {
                    uint size = 65536;
                    fixed (ushort* text = textBuf)
                    {
                        OracleNative.hb_ot_name_get_utf16(face, names[i].NameId, names[i].Language, &size, text);
                    }
                    sb.Append("name ").Append(names[i].NameId).Append(' ').Append(Marshal.PtrToStringUTF8(OracleNative.hb_language_to_string(names[i].Language)))
                        .Append(' ').AppendLine(new string(System.Runtime.InteropServices.MemoryMarshal.Cast<ushort, char>(textBuf.AsSpan(0, (int)size))));
                }
                uint glyphs = Math.Min(OracleNative.hb_face_get_glyph_count(face), MaxGlyphs);
                bool math = OracleNative.hb_ot_math_has_data(face) != 0;
                sb.Append("math ").Append(math).AppendLine();
                if (math)
                {
                    for (int c = 0; c <= 56; c++)
                    {
                        sb.Append(OracleNative.hb_ot_math_get_constant(font, c)).Append(',');
                    }
                    sb.Append(OracleNative.hb_ot_math_get_min_connector_overlap(font, 4)).Append(',').Append(OracleNative.hb_ot_math_get_min_connector_overlap(font, 6)).AppendLine();
                    var kern = stackalloc (int, int)[64];
                    var variants = stackalloc (uint, int)[64];
                    var parts = stackalloc OracleNative.MathPart[64];
                    for (uint g = 0; g < glyphs; g++)
                    {
                        sb.Append(g).Append(": ").Append(OracleNative.hb_ot_math_get_glyph_italics_correction(font, g)).Append(' ')
                            .Append(OracleNative.hb_ot_math_get_glyph_top_accent_attachment(font, g)).Append(' ').Append(OracleNative.hb_ot_math_is_glyph_extended_shape(face, g) != 0);
                        for (int k = 0; k < 4; k++)
                        {
                            foreach (int h in new[] { -100, 0, 250, 1000 })
                            {
                                sb.Append(' ').Append(OracleNative.hb_ot_math_get_glyph_kerning(font, g, k, h));
                            }
                            uint n = 64;
                            uint total = OracleNative.hb_ot_math_get_glyph_kernings(font, g, k, 0, &n, kern);
                            sb.Append(" k").Append(total).Append(':');
                            for (int i = 0; i < n; i++)
                            {
                                sb.Append(kern[i].Item1).Append('/').Append(kern[i].Item2).Append(',');
                            }
                        }
                        foreach (int d in new[] { 4, 6 })
                        {
                            uint n = 64;
                            uint total = OracleNative.hb_ot_math_get_glyph_variants(font, g, d, 0, &n, variants);
                            sb.Append(" v").Append(total).Append(':');
                            for (int i = 0; i < n; i++)
                            {
                                sb.Append(variants[i].Item1).Append('/').Append(variants[i].Item2).Append(',');
                            }
                            n = 64;
                            int ic;
                            total = OracleNative.hb_ot_math_get_glyph_assembly(font, g, d, 0, &n, parts, &ic);
                            sb.Append(" a").Append(total).Append('/').Append(ic).Append(':');
                            for (int i = 0; i < n; i++)
                            {
                                var q = parts[i];
                                sb.Append($"{q.Glyph}/{q.Start}/{q.End}/{q.Full}/{q.Flags},");
                            }
                        }
                        sb.AppendLine();
                    }
                }
                uint* metaTags = stackalloc uint[32];
                uint metaCount = 32;
                uint metaTotal = OracleNative.hb_ot_meta_get_entry_tags(face, 0, &metaCount, metaTags);
                sb.Append("meta ").Append(metaTotal);
                for (int i = 0; i < metaCount; i++)
                {
                    nint b = OracleNative.hb_ot_meta_reference_entry(face, metaTags[i]);
                    sb.Append(' ').Append(metaTags[i]).Append('=').Append(OracleNative.hb_blob_get_length(b));
                    OracleNative.hb_blob_destroy(b);
                }
                sb.AppendLine();
                uint axisCount = OracleNative.hb_ot_var_get_axis_count(face);
                var axes = new OracleNative.AxisInfo[axisCount];
                fixed (OracleNative.AxisInfo* ap = axes)
                {
                    uint n = axisCount;
                    OracleNative.hb_ot_var_get_axis_infos(face, 0, &n, ap);
                }
                sb.Append("var ").Append(OracleNative.hb_ot_var_has_data(face) != 0).Append(' ').Append(axisCount).AppendLine();
                foreach (var a in axes)
                {
                    sb.AppendLine($" axis {a.AxisIndex} {a.Tag} {a.NameId} {a.Flags} {F(a.Min)} {F(a.Default)} {F(a.Max)}");
                }
                uint instances = OracleNative.hb_ot_var_get_named_instance_count(face);
                for (uint i = 0; i <= instances; i++)
                {
                    float[] coords = new float[axisCount];
                    int[] norm = new int[axisCount];
                    uint n = axisCount;
                    uint total;
                    fixed (float* cp = coords)
                    fixed (int* np = norm)
                    {
                        total = OracleNative.hb_ot_var_named_instance_get_design_coords(face, i, &n, cp);
                        OracleNative.hb_ot_var_normalize_coords(face, axisCount, cp, np);
                    }
                    sb.AppendLine($" inst {i} {OracleNative.hb_ot_var_named_instance_get_subfamily_name_id(face, i)} {OracleNative.hb_ot_var_named_instance_get_postscript_name_id(face, i)} {total} {n} {string.Join(',', coords.Take((int)n).Select(F))} {string.Join(',', norm)}");
                }
                for (int i = -1; i < Math.Min((int)instances, 2); i++)
                {
                    nint f = OracleNative.hb_font_create(face);
                    if (i >= 0)
                    {
                        OracleNative.hb_font_set_var_named_instance(f, (uint)i);
                    }
                    sb.Append("style");
                    foreach (uint tag in s_styles)
                    {
                        sb.Append(' ').Append(F(OracleNative.hb_style_get_value(f, tag)));
                    }
                    sb.AppendLine();
                    OracleNative.hb_font_destroy(f);
                }
                byte* name = stackalloc byte[256];
                int* carets = stackalloc int[16];
                for (uint g = 0; g < glyphs; g++)
                {
                    bool has = OracleNative.hb_font_get_glyph_name(font, g, name, 256) != 0;
                    string s = has ? Marshal.PtrToStringUTF8((nint)name) ?? "" : "";
                    sb.Append(g).Append(' ').Append(has).Append(' ').Append(s);
                    if (has && s.Length > 0 && s.Length < 64)
                    {
                        uint gg;
                        bool back = OracleNative.hb_font_get_glyph_from_name(font, name, -1, &gg) != 0;
                        sb.Append(' ').Append(back).Append(' ').Append(back ? gg : 0);
                    }
                    sb.Append(" c").Append(OracleNative.hb_ot_layout_get_glyph_class(face, g));
                    uint n = 16;
                    uint total = OracleNative.hb_ot_layout_get_ligature_carets(font, 4, g, 0, &n, carets);
                    sb.Append(" l").Append(total).Append(':');
                    for (int i = 0; i < n; i++)
                    {
                        sb.Append(i == 0 ? "" : ",").Append(carets[i]);
                    }
                    sb.AppendLine();
                }
                sb.Append("metrics");
                foreach (uint tag in s_metrics)
                {
                    int pos = 0, fb = 0;
                    bool ok = OracleNative.hb_ot_metrics_get_position(font, tag, &pos) != 0;
                    OracleNative.hb_ot_metrics_get_position_with_fallback(font, tag, &fb);
                    sb.Append(' ').Append(ok).Append('/').Append(ok ? pos : 0).Append('/').Append(fb);
                }
                sb.AppendLine();
                sb.Append("base");
                foreach (uint tag in s_baselines)
                {
                    foreach (Direction d in s_directions)
                    {
                        foreach (Script s in s_scripts)
                        {
                            int c = 0, fb = 0;
                            bool ok = OracleNative.hb_ot_layout_get_baseline2(font, tag, NativeDirection(d), s.Tag, 0, &c) != 0;
                            OracleNative.hb_ot_layout_get_baseline_with_fallback2(font, tag, NativeDirection(d), s.Tag, 0, &fb);
                            sb.Append(' ').Append(ok).Append('/').Append(ok ? c : 0).Append('/').Append(fb);
                        }
                    }
                }
                sb.AppendLine();
            }
            finally
            {
                OracleNative.hb_font_destroy(font);
                OracleNative.hb_face_destroy(face);
                OracleNative.hb_blob_destroy(blob);
            }
        }
        return sb.ToString();
    }
}
