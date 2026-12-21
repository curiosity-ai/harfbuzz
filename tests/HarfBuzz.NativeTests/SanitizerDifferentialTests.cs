// Corrupt and truncated fonts against native HarfBuzz: a text digest of what the face exposes
// (face count, upem, glyph count, tables, cmap, advances, extents, outlines, fvar, CPAL, COLR
// layers and paint, PNG glyphs) for fonts whose sfnt directory, cmap, glyf/loca, hmtx/hhea,
// head/maxp, fvar, CPAL, COLR and sbix tables are cut short or overwritten, so the sanitizer
// emulation drops (or keeps) the same tables HarfBuzz does.
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HarfBuzz.NativeTests;

public sealed class SanitizerDifferentialTests
{
    // Fonts with a corrupted variant whose digest differs from native 15.0: 104 since the digest also covers glyph
    // names and a variation location (HVAR/VVAR/MVAR, gvar, VARC), mostly 15.0's variable extents and v-origins. All
    // are 15.0 → 15.2 changes: with HB_ORACLE_LIB set to a build of .references/harfbuzz (15.2) the baseline is 0
    // and seeds 1–7 match (TODO.md). HB_SANITIZE_ALL=1 reports every mismatching variant, HB_SANITIZE_DUMP=dir
    // writes them.
    private const int SanitizeBaseline = 104;

    private static readonly string[] TargetTables =
        ["cmap", "glyf", "loca", "hmtx", "hhea", "vmtx", "head", "maxp", "fvar", "CPAL", "COLR", "sbix",
         "VARC", "HVAR", "VVAR", "MVAR", "avar", "gvar", "post", "OS/2", "vhea",
         // The beyond-64k companion tables (in the extra corpus of converted fonts, HB_NATIVE_EXTRA_FONTS).
         "MAXP", "HHEA", "HMTX", "GLYF", "LOCA", "GVAR", "VHEA", "VMTX", "VORG", "CFF ", "CFF2"];

    private static readonly Tag[] SpecialTables = [Tag.Create("COLR"), Tag.Create("CPAL"), Tag.Create("sbix"), Tag.Create("fvar"), Tag.Create("VARC")];

    private static int Seed => int.TryParse(Environment.GetEnvironmentVariable("HB_NATIVE_SEED"), CultureInfo.InvariantCulture, out int s) ? s : 1;

    private static int Mutations =>
        int.TryParse(Environment.GetEnvironmentVariable("HB_SANITIZE_MUTATIONS"), CultureInfo.InvariantCulture, out int n) ? n : 6;

    [Fact]
    public void OracleLibraryLoads() => Assert.False(string.IsNullOrEmpty(OracleNative.Version));

    [Fact]
    public void CorruptFontsMatchNative()
    {
        var failures = new List<string>();
        int variants = 0, fonts = 0;
        string? dumpDir = Environment.GetEnvironmentVariable("HB_SANITIZE_DUMP");
        foreach (CorpusFont font in SelectFonts())
        {
            byte[] original = font.Data;
            fonts++;
            var random = new Random(Seed ^ StableHash(font.Name));
            foreach ((string what, byte[] data) in Variants(original, font.Index, random))
            {
                variants++;
                string? failure = Compare(data, font.Index);
                if (failure is not null)
                {
                    string name = $"{Path.GetFileNameWithoutExtension(font.Path)}-{font.Index}-{failures.Count}.bin";
                    if (!string.IsNullOrEmpty(dumpDir))
                    {
                        System.IO.Directory.CreateDirectory(dumpDir);
                        File.WriteAllBytes(Path.Combine(dumpDir, name), data);
                    }
                    failures.Add($"{font.Path}#{font.Index} [{font.Group}] {what} ({name}): {failure}");
                    if (Environment.GetEnvironmentVariable("HB_SANITIZE_ALL") != "1")
                    {
                        break;
                    }
                }
            }
            font.Unload();
        }
        string summary = $"sanitize: {variants} corrupt variants of {fonts} faces, {failures.Count} faces mismatch native HarfBuzz {OracleNative.Version}; seed {Seed}, {Mutations} mutations per table";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "native-sanitize.txt"), [summary, "", .. failures]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count <= Baselines.For(SanitizeBaseline), summary + "\n" + string.Join('\n', failures.Take(20)));
    }

    /// <summary>Triage aid: <c>HB_SANITIZE_FILE=font[#index]</c> writes both digests to <c>TestResults/sanitize-{native,managed}.txt</c>.</summary>
    [Fact]
    public void DigestOneFile()
    {
        string? file = Environment.GetEnvironmentVariable("HB_SANITIZE_FILE");
        if (string.IsNullOrEmpty(file))
        {
            return;
        }
        int hash = file.LastIndexOf('#');
        int index = hash > 0 ? int.Parse(file[(hash + 1)..], CultureInfo.InvariantCulture) : 0;
        byte[] data = File.ReadAllBytes(hash > 0 ? file[..hash] : file);
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "sanitize-native.txt"), NativeDigest(data, index));
        File.WriteAllLines(Path.Combine(dir, "sanitize-managed.txt"), ManagedDigest(data, index));
    }

    /// <summary>Every face with a color, fvar or collection structure, and an even sample of the rest.</summary>
    private static IEnumerable<CorpusFont> SelectFonts()
    {
        int n = 0;
        foreach (CorpusFont font in FontCorpus.All)
        {
            if (font.Group == "system" || new FileInfo(font.Path).Length > (4 << 20))
            {
                continue;
            }
            Face face;
            try
            {
                face = new Face(font.Data, font.Index);
            }
            catch (Exception)
            {
                continue;
            }
            bool special = font.Index > 0 || Face.Count(font.Data) > 1 ||
                SpecialTables.Any(face.HasTable);
            // The extra corpus (e.g. fonts converted to the beyond-64k tables) is sampled more densely.
            if (special || (n++ % (font.Group == "extra" ? 4 : 12)) == 0)
            {
                yield return font;
            }
            else
            {
                font.Unload();
            }
        }
    }

    /// <summary>The digest lines of both engines; null when they agree.</summary>
    internal static string? Compare(byte[] data, int index)
    {
        List<string> native = NativeDigest(data, index);
        List<string> managed;
        try
        {
            managed = ManagedDigest(data, index);
        }
        catch (Exception e)
        {
            return $"managed threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}";
        }
        for (int i = 0; i < Math.Max(native.Count, managed.Count); i++)
        {
            string? n = native.ElementAtOrDefault(i), m = managed.ElementAtOrDefault(i);
            if (n != m && !(n is not null && m is not null && n.StartsWith("draw ", StringComparison.Ordinal) && NearlyEqual(n, m))
                && !NullGvarDataOffset(data, index, n))
            {
                return $"line {i}: native '{n}', managed '{m}'";
            }
        }
        return null;
    }

    /// <summary>
    /// A glyph whose GlyphVariationData has a null data offset with shared point numbers: HarfBuzz decodes them from
    /// its Null pool and compares that address with the end of the font's bytes (undefined; it depends on where the
    /// allocator put the blob), so its outline at a variation location is not comparable. The port treats the data
    /// as unreadable (no tuples apply), what 15.2 does when the blob lies below the library.
    /// </summary>
    private static bool NullGvarDataOffset(byte[] font, int index, string? line)
    {
        if (line is null || !(line.StartsWith("var glyph ", StringComparison.Ordinal) || line.StartsWith("draw var ", StringComparison.Ordinal)))
        {
            return false;
        }
        string[] parts = line.Split(' ');
        if (!uint.TryParse(parts[2], CultureInfo.InvariantCulture, out uint glyph))
        {
            return false;
        }
        try
        {
            var face = new Face(font, index);
            // GVAR (beyond 64k, used when it sanitizes) has a 24-bit glyph count, which moves the later header fields
            // by one byte, and 24-bit GlyphVariationData data offsets.
            ReadOnlySpan<byte> t = face.ReferenceTable(Tag.Create("GVAR")).Span;
            int w = 1;
            if (t.Length < 21)
            {
                t = face.ReferenceTable(Tag.Create("gvar")).Span;
                w = 0;
            }
            if (t.Length < 20 + w || glyph >= (uint)face.GlyphCount)
            {
                return false;
            }
            bool longOffsets = (BinaryPrimitives.ReadUInt16BigEndian(t[(14 + w)..]) & 1) != 0;
            long Offset(ReadOnlySpan<byte> t, uint i) =>
                longOffsets ? BinaryPrimitives.ReadUInt32BigEndian(t[(20 + w + ((int)i * 4))..]) : BinaryPrimitives.ReadUInt16BigEndian(t[(20 + w + ((int)i * 2))..]) * 2L;
            long array = BinaryPrimitives.ReadUInt32BigEndian(t[(16 + w)..]);
            long start = array + Offset(t, glyph), end = array + Offset(t, glyph + 1);
            return end - start >= 4 + w && end <= t.Length && (BinaryPrimitives.ReadUInt16BigEndian(t[(int)start..]) & 0x8000) != 0
                && (w == 0 ? BinaryPrimitives.ReadUInt16BigEndian(t[((int)start + 2)..]) : (t[(int)start + 2] << 16) | BinaryPrimitives.ReadUInt16BigEndian(t[((int)start + 3)..])) == 0;
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>Outlines through VARC transforms differ in float rounding: compare their numbers within 0.15.</summary>
    private static bool NearlyEqual(string a, string b)
    {
        string[] x = a.Split(OutlineSeparators), y = b.Split(OutlineSeparators);
        if (x.Length != y.Length)
        {
            return false;
        }
        for (int i = 0; i < x.Length; i++)
        {
            if (x[i] != y[i] && !(double.TryParse(x[i], CultureInfo.InvariantCulture, out double u) &&
                double.TryParse(y[i], CultureInfo.InvariantCulture, out double v) && Math.Abs(u - v) <= 0.15))
            {
                return false;
            }
        }
        return true;
    }

    private static readonly char[] OutlineSeparators = ['|', ',', 'M', 'L', 'Q', 'C', ' '];

    // ---- corruptions ----

    private readonly record struct TableRecord(int Record, uint Tag, int Offset, int Length);

    private static List<TableRecord> ReadDirectory(byte[] d, int index, out int dir)
    {
        dir = 0;
        if (d.Length >= 16 && BinaryPrimitives.ReadUInt32BigEndian(d) == 0x74746366)
        {
            int at = 12 + (index * 4);
            dir = at + 4 <= d.Length ? (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at)) : -1;
        }
        var tables = new List<TableRecord>();
        if (dir < 0 || dir + 12 > d.Length)
        {
            return tables;
        }
        int n = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(dir + 4));
        for (int i = 0; i < n && dir + 12 + (i * 16) + 16 <= d.Length; i++)
        {
            int rec = dir + 12 + (i * 16);
            tables.Add(new TableRecord(rec, BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec)),
                (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec + 8)), (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec + 12))));
        }
        return tables;
    }

    private static readonly uint[] Interesting = [0, 1, 2, 3, 4, 0x7F, 0x80, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFF, 0x10000, 0x7FFFFFFF, 0xFFFFFFFF];

    private static uint Pick(Random r, uint old) => r.Next(4) switch
    {
        0 => Interesting[r.Next(Interesting.Length)],
        1 => old + (uint)r.Next(1, 9),
        2 => old - (uint)r.Next(1, 9),
        _ => (uint)r.Next(),
    };

    private static IEnumerable<(string What, byte[] Data)> Variants(byte[] original, int index, Random r)
    {
        List<TableRecord> tables = ReadDirectory(original, index, out int dir);
        if (dir < 0)
        {
            yield break;
        }
        // The sfnt directory and collection header.
        for (int m = 0; m < Mutations; m++)
        {
            byte[] d = (byte[])original.Clone();
            string what;
            switch (r.Next(5))
            {
                case 0:
                    int cut = r.Next(0, Math.Min(d.Length, dir + 12 + (tables.Count * 16) + 1));
                    d = d.AsSpan(0, cut).ToArray();
                    what = $"file cut at {cut}";
                    break;
                case 1:
                    uint n = Pick(r, (uint)tables.Count) & 0xFFFF;
                    BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(dir + 4), (ushort)n);
                    what = $"numTables {n}";
                    break;
                case 2 when tables.Count > 0:
                    TableRecord t = tables[r.Next(tables.Count)];
                    int field = r.Next(2) == 0 ? 8 : 12;
                    uint v = Pick(r, BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(t.Record + field)));
                    BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(t.Record + field), v);
                    what = $"{new Tag(t.Tag)} record {(field == 8 ? "offset" : "length")} {v}";
                    break;
                case 3 when dir > 0:
                    int at = r.Next(2) == 0 ? 4 : 8;
                    uint w = Pick(r, BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at)));
                    BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(at), w);
                    what = $"ttc {(at == 4 ? "version" : "numFonts")} {w:X}";
                    break;
                default:
                    int cut2 = r.Next(0, d.Length);
                    d = d.AsSpan(0, cut2).ToArray();
                    what = $"file cut at {cut2}";
                    break;
            }
            yield return (what, d);
        }
        foreach (TableRecord t in tables)
        {
            string tag = new Tag(t.Tag).ToString();
            if (!TargetTables.Contains(tag) || t.Length <= 0 || (long)t.Offset + t.Length > original.Length)
            {
                continue;
            }
            for (int m = 0; m < Mutations; m++)
            {
                byte[] d = (byte[])original.Clone();
                string what;
                switch (r.Next(4))
                {
                    case 0:
                        int length = r.Next(0, t.Length);
                        BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(t.Record + 12), (uint)length);
                        what = $"{tag} cut to {length}";
                        break;
                    case 1:
                        var parts = new List<string>();
                        for (int k = r.Next(1, 4); k > 0; k--)
                        {
                            int at = t.Offset + (r.Next(0, Math.Max(1, Math.Min(t.Length, 64) / 2)) * 2);
                            if (at + 2 > t.Offset + t.Length)
                            {
                                continue;
                            }
                            uint v = Pick(r, BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at))) & 0xFFFF;
                            BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), (ushort)v);
                            parts.Add($"u16 @{at - t.Offset}={v}");
                        }
                        what = $"{tag} header {string.Join(' ', parts)}";
                        break;
                    case 2:
                        if (t.Length < 4)
                        {
                            goto default;
                        }
                        int at32 = t.Offset + (r.Next(0, (t.Length - 2) / 2) * 2);
                        at32 = Math.Min(at32, t.Offset + t.Length - 4);
                        uint v32 = Pick(r, BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at32)));
                        BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(at32), v32);
                        what = $"{tag} u32 @{at32 - t.Offset}={v32}";
                        break;
                    default:
                        int at8 = t.Offset + r.Next(0, t.Length);
                        byte b = (byte)r.Next(256);
                        d[at8] = b;
                        what = $"{tag} u8 @{at8 - t.Offset}={b}";
                        break;
                }
                yield return (what, d);
            }
        }
    }

    // ---- digests ----

    private static IEnumerable<uint> Codepoints()
    {
        for (uint u = 0; u < 0x800; u++)
        {
            yield return u;
        }
        for (uint u = 0x3000; u < 0x3100; u++)
        {
            yield return u;
        }
        for (uint u = 0x4E00; u < 0x4E40; u++)
        {
            yield return u;
        }
        for (uint u = 0xFE00; u < 0xFF00; u++)
        {
            yield return u;
        }
        for (uint u = 0x1F300; u < 0x1F700; u++)
        {
            yield return u;
        }
    }

    private static readonly uint[] Selectors = [0xFE00, 0xFE0E, 0xFE0F, 0xE0100];

    /// <summary>Normalized coordinates (F2DOT14) away from the named instances: 0.6, -0.35, 0.8, ...</summary>
    private static int[] VariationLocation(int axes)
    {
        ReadOnlySpan<int> values = [9830, -5734, 13107, 4096];
        var location = new int[axes];
        for (int a = 0; a < axes; a++)
        {
            location[a] = values[a % values.Length];
        }
        return location;
    }

    private static IEnumerable<uint> Glyphs(uint glyphCount)
    {
        uint step = Math.Max(1, glyphCount / 48);
        for (uint g = 0; g < Math.Min(glyphCount, 32); g++)
        {
            yield return g;
        }
        for (uint g = 32; g < glyphCount; g += step)
        {
            yield return g;
        }
        yield return glyphCount;
    }

    private static string F(float v) => MathF.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private static string Path_(List<PathOp> ops)
    {
        var sb = new StringBuilder();
        foreach (List<PathOp> contour in PathNormalizer.Contours(ops))
        {
            sb.Append('|');
            foreach (PathOp op in contour)
            {
                sb.Append(op.Kind).Append(F(op.X)).Append(',').Append(F(op.Y));
                if (op.Kind is 'Q' or 'C')
                {
                    sb.Append(',').Append(F(op.C1X)).Append(',').Append(F(op.C1Y));
                }
                if (op.Kind == 'C')
                {
                    sb.Append(',').Append(F(op.C2X)).Append(',').Append(F(op.C2Y));
                }
            }
        }
        return sb.ToString();
    }

    private static bool DrawGlyf(IEnumerable<string> tags) => (tags.Contains("glyf") || tags.Contains("GLYF")) && !tags.Contains("CFF ") && !tags.Contains("CFF2");

    internal static unsafe List<string> NativeDigest(byte[] data, int index)
    {
        var lines = new List<string>();
        nint blob;
        fixed (byte* p = data)
        {
            // SAFETY: mode 0 (HB_MEMORY_MODE_DUPLICATE) copies the bytes before the call returns.
            blob = OracleNative.hb_blob_create(p, (uint)data.Length, 0, 0, 0);
        }
        lines.Add($"faces {OracleNative.hb_face_count(blob)}");
        nint face = OracleNative.hb_face_create(blob, (uint)index);
        nint font = OracleNative.hb_font_create(face);
        try
        {
            uint glyphs = OracleNative.hb_face_get_glyph_count(face);
            uint tagCount = OracleNative.hb_face_get_table_tags(face, 0, null, null);
            var tags = new uint[tagCount];
            fixed (uint* t = tags)
            {
                // SAFETY: room for tagCount tags.
                OracleNative.hb_face_get_table_tags(face, 0, &tagCount, t);
            }
            string[] tagNames = [.. tags.Select(t => new Tag(t).ToString())];
            lines.Add($"upem {OracleNative.hb_face_get_upem(face)} glyphs {glyphs} tables {string.Join(',', tagNames)}");
            foreach (uint u in Codepoints())
            {
                uint g;
                if (OracleNative.hb_font_get_nominal_glyph(font, u, &g) != 0)
                {
                    lines.Add($"cmap {u:X}={g}");
                    foreach (uint vs in Selectors)
                    {
                        uint vg;
                        if (OracleNative.hb_font_get_variation_glyph(font, u, vs, &vg) != 0)
                        {
                            lines.Add($"uvs {u:X} {vs:X}={vg}");
                        }
                    }
                }
            }
            bool draw = DrawGlyf(tagNames);
            foreach (uint g in Glyphs(glyphs))
            {
                GlyphExtents e;
                bool ok = OracleNative.hb_font_get_glyph_extents(font, g, &e) != 0;
                lines.Add($"glyph {g} adv {OracleNative.hb_font_get_glyph_h_advance(font, g)} {OracleNative.hb_font_get_glyph_v_advance(font, g)} ext {(ok ? e : "none")}");
                if (draw)
                {
                    var ops = new List<PathOp>();
                    GCHandle h = GCHandle.Alloc(ops);
                    // SAFETY: the handle outlives the synchronous draw call.
                    OracleNative.hb_font_draw_glyph(font, g, OracleNative.DrawFuncs, GCHandle.ToIntPtr(h));
                    h.Free();
                    lines.Add($"draw {g} {Path_(ops)}");
                }
            }
            byte* nameBuffer = stackalloc byte[128];
            foreach (uint g in Glyphs(glyphs))
            {
                if (OracleNative.hb_font_get_glyph_name(font, g, nameBuffer, 128) != 0)
                {
                    // SAFETY: HarfBuzz wrote a NUL-terminated name of at most 127 bytes.
                    string name = Encoding.Latin1.GetString(new ReadOnlySpan<byte>(nameBuffer, 128)[..new ReadOnlySpan<byte>(nameBuffer, 128).IndexOf((byte)0)]);
                    uint back = 0xFFFFFFFF;
                    OracleNative.hb_font_get_glyph_from_name(font, nameBuffer, -1, &back);
                    lines.Add($"name {g} '{name}' -> {(int)back}");
                }
            }
            uint axes = OracleNative.hb_ot_var_get_axis_count(face);
            var infos = new OracleNative.AxisInfo[axes];
            fixed (OracleNative.AxisInfo* a = infos)
            {
                uint n = axes;
                // SAFETY: room for axes infos.
                OracleNative.hb_ot_var_get_axis_infos(face, 0, &n, a);
            }
            uint instances = OracleNative.hb_ot_var_get_named_instance_count(face);
            lines.Add($"fvar {axes} axes, {instances} instances");
            foreach (OracleNative.AxisInfo a in infos)
            {
                lines.Add($"axis {new Tag(a.Tag)} {F(a.Min)} {F(a.Default)} {F(a.Max)}");
            }
            for (uint i = 0; i < instances; i++)
            {
                var coords = new float[axes];
                uint n = axes;
                fixed (float* c = coords)
                {
                    // SAFETY: room for axes coordinates.
                    OracleNative.hb_ot_var_named_instance_get_design_coords(face, i, &n, c);
                }
                lines.Add($"instance {i} {string.Join(' ', coords.Take((int)n).Select(F))}");
            }
            if (axes > 0)
            {
                // A location off every named instance: HVAR/VVAR/MVAR, gvar and VARC deltas.
                int[] location = VariationLocation((int)axes);
                fixed (int* l = location)
                {
                    // SAFETY: one coordinate per axis.
                    OracleNative.hb_font_set_var_coords_normalized(font, l, axes);
                }
                OracleNative.FontExtentsNative h, v;
                bool hok = OracleNative.hb_font_get_h_extents(font, &h) != 0, vok = OracleNative.hb_font_get_v_extents(font, &v) != 0;
                lines.Add($"var hext {hok} {h.Ascender} {h.Descender} {h.LineGap} vext {vok} {v.Ascender} {v.Descender} {v.LineGap}");
                foreach (uint g in Glyphs(glyphs))
                {
                    GlyphExtents e;
                    bool ok = OracleNative.hb_font_get_glyph_extents(font, g, &e) != 0;
                    int ox, oy;
                    bool ook = OracleNative.hb_font_get_glyph_v_origin(font, g, &ox, &oy) != 0;
                    lines.Add($"var glyph {g} adv {OracleNative.hb_font_get_glyph_h_advance(font, g)} {OracleNative.hb_font_get_glyph_v_advance(font, g)} ext {(ok ? e : "none")} vorg {(ook ? $"{ox},{oy}" : "none")}");
                    if (draw)
                    {
                        var ops = new List<PathOp>();
                        GCHandle hd = GCHandle.Alloc(ops);
                        // SAFETY: the handle outlives the synchronous draw call.
                        OracleNative.hb_font_draw_glyph(font, g, OracleNative.DrawFuncs, GCHandle.ToIntPtr(hd));
                        hd.Free();
                        lines.Add($"draw var {g} {Path_(ops)}");
                    }
                }
                OracleNative.hb_font_set_var_coords_normalized(font, null, 0);
            }
            uint palettes = OracleNative.hb_ot_color_palette_get_count(face);
            lines.Add($"cpal {palettes}");
            for (uint p = 0; p < palettes; p++)
            {
                uint count = OracleNative.hb_ot_color_palette_get_colors(face, p, 0, null, null);
                var colors = new uint[count];
                fixed (uint* c = colors)
                {
                    // SAFETY: room for count colors.
                    OracleNative.hb_ot_color_palette_get_colors(face, p, 0, &count, c);
                }
                lines.Add($"palette {p} flags {OracleNative.hb_ot_color_palette_get_flags(face, p)} name {OracleNative.hb_ot_color_palette_get_name_id(face, p)} " +
                    $"[{string.Join(' ', colors.Take((int)count).Select(c => c.ToString("X8", CultureInfo.InvariantCulture)))}]");
            }
            lines.Add($"color name {OracleNative.hb_ot_color_palette_color_get_name_id(face, 0)} {OracleNative.hb_ot_color_palette_color_get_name_id(face, 1)}");
            lines.Add($"colr layers {OracleNative.hb_ot_color_has_layers(face) != 0} paint {OracleNative.hb_ot_color_has_paint(face) != 0} png {OracleNative.hb_ot_color_has_png(face) != 0}");
            foreach (uint g in Glyphs(glyphs))
            {
                uint count = OracleNative.hb_ot_color_glyph_get_layers(face, g, 0, null, null);
                var layers = new (uint, uint)[count];
                fixed ((uint, uint)* l = layers)
                {
                    // SAFETY: room for count layers.
                    OracleNative.hb_ot_color_glyph_get_layers(face, g, 0, &count, l);
                }
                var trace = new PaintTrace();
                GCHandle h = GCHandle.Alloc(trace);
                // SAFETY: the handle outlives the synchronous paint call.
                OracleNative.hb_font_paint_glyph(font, g, OracleNative.PaintFuncs, GCHandle.ToIntPtr(h), 0, 0x112233FF);
                h.Free();
                nint png = OracleNative.hb_ot_color_glyph_reference_png(font, g);
                uint length;
                byte* bytes = OracleNative.hb_blob_get_data(png, &length);
                // SAFETY: the blob owns length bytes until destroyed.
                int hash = bytes is null ? 0 : PaintTrace.Hash(new ReadOnlySpan<byte>(bytes, (int)length));
                OracleNative.hb_blob_destroy(png);
                lines.Add($"color {g} layers [{string.Join(' ', layers.Take((int)count))}] has paint {OracleNative.hb_ot_color_glyph_has_paint(face, g) != 0} " +
                    $"png {(bytes is null ? 0 : length)}:{hash:X8} paint {string.Join(" | ", trace.Lines)}");
            }
        }
        finally
        {
            OracleNative.hb_font_destroy(font);
            OracleNative.hb_face_destroy(face);
            OracleNative.hb_blob_destroy(blob);
        }
        return lines;
    }

    internal static List<string> ManagedDigest(byte[] data, int index)
    {
        var lines = new List<string> { $"faces {Face.Count(data)}" };
        var face = new Face(data, index);
        var font = new Font(face);
        uint glyphs = (uint)face.GlyphCount;
        string[] tagNames = [.. face.TableTags.Select(t => t.ToString())];
        lines.Add($"upem {face.Upem} glyphs {glyphs} tables {string.Join(',', tagNames)}");
        foreach (uint u in Codepoints())
        {
            if (font.TryGetNominalGlyph(u, out uint g))
            {
                lines.Add($"cmap {u:X}={g}");
                foreach (uint vs in Selectors)
                {
                    if (font.TryGetVariationGlyph(u, vs, out uint vg))
                    {
                        lines.Add($"uvs {u:X} {vs:X}={vg}");
                    }
                }
            }
        }
        bool draw = DrawGlyf(tagNames);
        foreach (uint g in Glyphs(glyphs))
        {
            bool ok = font.TryGetGlyphExtents(g, out GlyphExtents e);
            lines.Add($"glyph {g} adv {font.GetGlyphHAdvance(g)} {font.GetGlyphVAdvance(g)} ext {(ok ? e : "none")}");
            if (draw)
            {
                var sink = new Sink([]);
                font.DrawGlyph(g, ref sink);
                lines.Add($"draw {g} {Path_(sink.Ops)}");
            }
        }
        foreach (uint g in Glyphs(glyphs))
        {
            if (font.TryGetGlyphName(g, out string name))
            {
                name = name.Length > 127 ? name[..127] : name; // as hb_font_get_glyph_name into 128 bytes
                lines.Add($"name {g} '{name}' -> {(font.TryGetGlyphFromName(name, out uint back) ? (int)back : 0)}"); // hb sets 0 on failure
            }
        }
        var fvar = new OT.Var.Fvar(face);
        lines.Add($"fvar {fvar.AxisCount} axes, {fvar.InstanceCount} instances");
        for (int a = 0; a < fvar.AxisCount; a++)
        {
            fvar.GetAxis(a, out float min, out float def, out float max);
            lines.Add($"axis {fvar.AxisTag(a)} {F(min)} {F(def)} {F(max)}");
        }
        for (int i = 0; i < fvar.InstanceCount; i++)
        {
            fvar.TryGetNamedInstance(i, out float[] coords);
            lines.Add($"instance {i} {string.Join(' ', coords.Select(F))}");
        }
        if (fvar.AxisCount > 0)
        {
            font.SetVariationCoordsNormalized(VariationLocation(fvar.AxisCount));
            bool hok = font.TryGetHExtents(out FontExtents h), vok = font.TryGetVExtents(out FontExtents v);
            lines.Add($"var hext {hok} {(hok ? h.Ascender : 0)} {(hok ? h.Descender : 0)} {(hok ? h.LineGap : 0)} vext {vok} {(vok ? v.Ascender : 0)} {(vok ? v.Descender : 0)} {(vok ? v.LineGap : 0)}");
            foreach (uint g in Glyphs(glyphs))
            {
                bool ok = font.TryGetGlyphExtents(g, out GlyphExtents e);
                bool ook = font.TryGetGlyphVOrigin(g, out int ox, out int oy);
                lines.Add($"var glyph {g} adv {font.GetGlyphHAdvance(g)} {font.GetGlyphVAdvance(g)} ext {(ok ? e : "none")} vorg {(ook ? $"{ox},{oy}" : "none")}");
                if (draw)
                {
                    var sink = new Sink([]);
                    font.DrawGlyph(g, ref sink);
                    lines.Add($"draw var {g} {Path_(sink.Ops)}");
                }
            }
            font.SetVariationCoordsNormalized([]);
        }
        int palettes = OtColor.PaletteCount(face);
        lines.Add($"cpal {palettes}");
        for (int p = 0; p < palettes; p++)
        {
            var colors = new Color[OtColor.GetPaletteColors(face, p, 0, [], out _)];
            OtColor.GetPaletteColors(face, p, 0, colors, out int count);
            lines.Add($"palette {p} flags {(uint)OtColor.PaletteFlags(face, p)} name {OtColor.PaletteNameId(face, p)} " +
                $"[{string.Join(' ', colors.Take(count).Select(c => c.Value.ToString("X8", CultureInfo.InvariantCulture)))}]");
        }
        lines.Add($"color name {OtColor.PaletteColorNameId(face, 0)} {OtColor.PaletteColorNameId(face, 1)}");
        lines.Add($"colr layers {OtColor.HasLayers(face)} paint {OtColor.HasPaint(face)} png {OtColor.HasPng(face)}");
        foreach (uint g in Glyphs(glyphs))
        {
            var layers = new ColorLayer[OtColor.GetGlyphLayers(face, g, 0, [], out _)];
            OtColor.GetGlyphLayers(face, g, 0, layers, out int count);
            var trace = new PaintTrace();
            var recorder = new ManagedPaintRecorder(trace);
            font.PaintGlyph(g, ref recorder, 0, new Color(0x112233FF));
            ReadOnlyMemory<byte> png = OtColor.GlyphReferencePng(font, g);
            lines.Add($"color {g} layers [{string.Join(' ', layers.Take(count).Select(l => (l.Glyph, l.ColorIndex)))}] has paint {OtColor.GlyphHasPaint(face, g)} " +
                $"png {png.Length}:{(png.IsEmpty ? 0 : PaintTrace.Hash(png.Span)):X8} paint {string.Join(" | ", trace.Lines)}");
        }
        return lines;
    }

    private struct Sink(List<PathOp> ops) : IGlyphOutlineSink
    {
        public readonly List<PathOp> Ops = ops;

        public readonly void MoveTo(float x, float y) => Ops.Add(new PathOp('M', x, y));

        public readonly void LineTo(float x, float y) => Ops.Add(new PathOp('L', x, y));

        public readonly void QuadraticTo(float cx, float cy, float x, float y) => Ops.Add(new PathOp('Q', x, y, cx, cy));

        public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => Ops.Add(new PathOp('C', x, y, c1x, c1y, c2x, c2y));

        public readonly void Close() => Ops.Add(new PathOp('Z', 0, 0));
    }

    private static int StableHash(string s)
    {
        int h = 23;
        foreach (char c in s)
        {
            h = unchecked((h * 31) + c);
        }
        return h;
    }
}
