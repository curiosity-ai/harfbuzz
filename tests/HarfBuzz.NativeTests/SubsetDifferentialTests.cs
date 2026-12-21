// hb_subset_or_fail on corrupt and truncated fonts against a native HarfBuzz built with hb-subset (HB_ORACLE_LIB pointing
// at a shared build of .references/harfbuzz/src/harfbuzz-subset.cc): every table the subsetter handles is cut short or
// overwritten, and the subset must fail where HarfBuzz's fails (`_hb_subset_table`: the source table does not sanitize)
// and be byte-identical where it succeeds. Skipped when the oracle has no hb_subset_or_fail (HarfBuzzSharp does not
// export it). HB_SUBSET_DIFF_DUMP=dir writes the mismatching fonts, HB_SUBSET_DIFF_FILTER=substring picks fonts.
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using HarfBuzz.Subset;

namespace HarfBuzz.NativeTests;

public sealed unsafe class SubsetDifferentialTests
{
    private static readonly string[] TargetTables =
        ["glyf", "hdmx", "name", "hmtx", "vmtx", "maxp", "cmap", "DMAP", "OS/2", "post", "HVAR", "VVAR", "gvar", "VARC", "fvar",
         "avar", "cvar", "MVAR", "CFF ", "CFF2", "VORG", "sbix", "COLR", "CPAL", "CBLC", "GDEF", "GSUB", "GPOS", "BASE", "MATH",
         "head", "STAT", "hhea", "vhea", "loca", "CBDT", "cvt ",
         "GLYF", "HMTX", "VMTX", "MAXP", "LOCA", "HHEA", "VHEA", "GVAR"];


    private static int Seed => int.TryParse(Environment.GetEnvironmentVariable("HB_NATIVE_SEED"), CultureInfo.InvariantCulture, out int s) ? s : 1;

    private static int Mutations =>
        int.TryParse(Environment.GetEnvironmentVariable("HB_SUBSET_MUTATIONS"), CultureInfo.InvariantCulture, out int n) ? n : 4;

    private static readonly Lazy<nint> s_lib = new(() =>
        OracleNative.OracleLibrary is { } path && NativeLibrary.TryLoad(path, out nint h) && NativeLibrary.TryGetExport(h, "hb_subset_or_fail", out _) ? h : 0);

    internal static T Fn<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(s_lib.Value, name));

    internal static bool OracleHasSubset => s_lib.Value != 0;

    [Fact]
    public void CorruptFontsSubsetLikeNative()
    {
        Assert.SkipUnless(OracleHasSubset, "needs HB_ORACLE_LIB = a HarfBuzz 15.2 build with hb-subset");
        var failures = new List<string>();
        int variants = 0, fonts = 0, nativeNull = 0;
        string? dumpDir = Environment.GetEnvironmentVariable("HB_SUBSET_DIFF_DUMP");
        string? filter = Environment.GetEnvironmentVariable("HB_SUBSET_DIFF_FILTER");
        foreach (string path in Fonts())
        {
            if (!string.IsNullOrEmpty(filter) && !path.Contains(filter, StringComparison.Ordinal))
            {
                continue;
            }
            byte[] original = File.ReadAllBytes(path);
            fonts++;
            var random = new Random(Seed ^ StableHash(Path.GetFileName(path)));
            uint[] unicodes = Unicodes(original, random);
            foreach ((string what, byte[] data) in Variants(original, random))
            {
                for (int mode = 0; mode < 2; mode++)
                {
                    variants++;
                    byte[]? expected = NativeSubset(data, unicodes, mode);
                    if (expected is null)
                    {
                        nativeNull++;
                    }
                    string? failure;
                    try
                    {
                        byte[]? actual = ManagedSubset(data, unicodes, mode);
                        failure = (expected, actual) switch
                        {
                            (null, null) => null,
                            (null, _) => $"native fails, managed gives {actual.Length} bytes",
                            (_, null) => $"managed fails, native gives {expected.Length} bytes",
                            _ when !expected.AsSpan().SequenceEqual(actual) => $"outputs differ ({expected.Length} vs {actual.Length} bytes{FirstDifference(expected, actual)})",
                            _ => null,
                        };
                    }
                    catch (Exception e)
                    {
                        failure = $"managed threw {e.GetType().Name}: {e.Message} at {string.Join(" < ", (e.StackTrace ?? "").Split('\n').Take(4).Select(l => l.Trim()))}";
                    }
                    if (failure is not null)
                    {
                        string name = $"{Path.GetFileNameWithoutExtension(path)}-{failures.Count}.bin";
                        if (!string.IsNullOrEmpty(dumpDir))
                        {
                            Directory.CreateDirectory(dumpDir);
                            File.WriteAllBytes(Path.Combine(dumpDir, name), data);
                        }
                        failures.Add($"{path} {what} mode {mode} ({name}): {failure}");
                        goto nextFont;
                    }
                }
            }
        nextFont:;
        }
        string summary = $"subset: {variants} subsets of corrupt variants of {fonts} fonts ({nativeNull} fail natively), {failures.Count} fonts mismatch native HarfBuzz {OracleNative.Version}; seed {Seed}, {Mutations} mutations per table";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "native-subset.txt"), [summary, "", .. failures]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count == 0, summary + "\n" + string.Join('\n', failures.Take(30)));
    }

    /// <summary>Triage aid: <c>HB_SUBSET_DIFF_FILE=font</c> writes both subsets (mode 0 and 1) to <c>TestResults/</c>.</summary>
    [Fact]
    public void SubsetOneFile()
    {
        string? file = Environment.GetEnvironmentVariable("HB_SUBSET_DIFF_FILE");
        if (string.IsNullOrEmpty(file) || !OracleHasSubset)
        {
            return;
        }
        byte[] data = File.ReadAllBytes(file);
        uint[] unicodes = Unicodes(data, new Random(Seed ^ StableHash(Path.GetFileName(file))));
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        for (int mode = 0; mode < 2; mode++)
        {
            File.WriteAllBytes(Path.Combine(dir, $"subset-native-{mode}.ttf"), NativeSubset(data, unicodes, mode) ?? []);
            File.WriteAllBytes(Path.Combine(dir, $"subset-managed-{mode}.ttf"), ManagedSubset(data, unicodes, mode) ?? []);
        }
    }

    /// <summary>
    /// Writes tests/HarfBuzz.Tests/Fonts/Beyond64k/subset-expected.txt (<c>SubsetBeyond64kTests</c>): with
    /// <c>HB_SUBSET_PIN_DIR</c> = the extracted beyond-64k fixture and <c>HB_SUBSET_PIN_OUT</c> = the file to write, the
    /// SHA-256 of 15.2's subset of each font in its three modes (the same code points and flags as that test).
    /// </summary>
    [Fact]
    public void PinBeyond64kSubsets()
    {
        string? root = Environment.GetEnvironmentVariable("HB_SUBSET_PIN_DIR");
        string? output = Environment.GetEnvironmentVariable("HB_SUBSET_PIN_OUT");
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(output) || !OracleHasSubset)
        {
            return;
        }
        var lines = new List<string>();
        var files = new List<(string Name, string Path)>();
        foreach (string group in new[] { "upper/in-house", "upper/aots", "upper/text-rendering-tests", "shift/in-house", "shift/text-rendering-tests" })
        {
            foreach (string f in Directory.EnumerateFiles(Path.Combine(root, group, "fonts")).Order(StringComparer.Ordinal))
            {
                files.Add((group + "/" + Path.GetFileName(f), f));
            }
        }
        files.Add(("api/context-format6.ttf", Path.Combine(FontCorpus.ReferencesRoot, "test", "api", "fonts", "context-format6.ttf")));
        foreach ((string name, string path) in files)
        {
            byte[] data = File.ReadAllBytes(path);
            for (int mode = 0; mode < 3; mode++)
            {
                var collected = new Set();
                new Face(data).CollectUnicodes(collected);
                var unicodes = new List<uint>();
                int i = 0;
                foreach (uint u in collected)
                {
                    if (mode == 2 || (i % 3 == 0 && i < 144))
                    {
                        unicodes.Add(u);
                    }
                    i++;
                }
                byte[]? result = NativeSubset(data, [.. unicodes], mode == 1 ? 1 : 0, glyphs: mode != 2);
                lines.Add($"{name} {mode} {(result is null ? "fail" : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(result))[..16])}");
            }
        }
        File.WriteAllLines(output, lines);
    }

    private static string FirstDifference(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        int i = 0;
        while (i < n && a[i] == b[i])
        {
            i++;
        }
        return $", first at {i}";
    }

    internal static IEnumerable<string> Fonts()
    {
        string root = FontCorpus.ReferencesRoot;
        // HB_SUBSET_DIFF_DIRS (path-list) replaces the corpus, e.g. with fonts converted to the beyond-64k formats
        // (scripts/beyond64k/mksubset.py).
        string[] dirs = Environment.GetEnvironmentVariable("HB_SUBSET_DIFF_DIRS") is { Length: > 0 } extra
            ? extra.Split(Path.PathSeparator)
            : [Path.Combine(root, "test", "subset", "data", "fonts"), Path.Combine(root, "test", "api", "fonts")];
        foreach (string dir in dirs)
        {
            foreach (string path in Directory.EnumerateFiles(dir).Order(StringComparer.Ordinal))
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if ((ext is ".ttf" or ".otf") && new FileInfo(path).Length < (1 << 20))
                {
                    yield return path;
                }
            }
        }
    }

    /// <summary>A few of the font's own code points (from the uncorrupted cmap) and some ASCII.</summary>
    private static uint[] Unicodes(byte[] original, Random r)
    {
        var set = new SortedSet<uint> { 0x20, 0x41, 0x61, 0x2C };
        try
        {
            var face = new Face(original);
            var collected = new Set();
            face.CollectUnicodes(collected);
            var all = new List<uint>();
            foreach (uint u in collected)
            {
                all.Add(u);
            }
            for (int i = 0; i < 12 && all.Count > 0; i++)
            {
                set.Add(all[r.Next(all.Count)]);
            }
        }
        catch (Exception)
        {
        }
        return [.. set];
    }

    // mode 0: unicodes and glyphs 0-3, default flags. mode 1: RETAIN_GIDS | NO_HINTING | DESUBROUTINIZE | NAME_LEGACY,
    // every axis pinned to its default (instancing).
    private const uint Flags1 = 0x1 | 0x2 | 0x4 | 0x8;

    private static byte[]? ManagedSubset(byte[] data, uint[] unicodes, int mode)
    {
        Face face;
        try
        {
            face = new Face(data);
        }
        catch (Exception)
        {
            return null;
        }
        var input = new SubsetInput();
        foreach (uint u in unicodes)
        {
            input.Unicodes.Add(u);
        }
        for (uint g = 0; g < 4; g++)
        {
            input.Glyphs.Add(g);
        }
        if (mode == 1)
        {
            input.Flags = (SubsetFlags)Flags1;
            input.PinAllAxesToDefault(face);
        }
        return Subsetter.Subset(face, input);
    }

    private delegate nint VoidToPtr();
    private delegate nint PtrToPtr(nint a);
    private delegate nint PtrPtrToPtr(nint a, nint b);
    private delegate void PtrToVoid(nint a);
    private delegate void PtrU32ToVoid(nint a, uint b);
    private delegate nint PtrU32ToPtr(nint a, uint b);
    private delegate int PtrPtrToInt(nint a, nint b);

    private static byte[]? NativeSubset(byte[] data, uint[] unicodes, int mode, bool glyphs = true)
    {
        fixed (byte* p = data)
        {
            nint blob = OracleNative.hb_blob_create(p, (uint)data.Length, 1, 0, 0);
            nint face = OracleNative.hb_face_create(blob, 0);
            nint input = Fn<VoidToPtr>("hb_subset_input_create_or_fail")();
            var setAdd = Fn<PtrU32ToVoid>("hb_set_add");
            nint uset = Fn<PtrToPtr>("hb_subset_input_unicode_set")(input);
            foreach (uint u in unicodes)
            {
                setAdd(uset, u);
            }
            nint gset = Fn<PtrToPtr>("hb_subset_input_glyph_set")(input);
            for (uint g = 0; g < (glyphs ? 4u : 0u); g++)
            {
                setAdd(gset, g);
            }
            if (mode == 1)
            {
                Fn<PtrU32ToVoid>("hb_subset_input_set_flags")(input, Flags1);
                Fn<PtrPtrToInt>("hb_subset_input_pin_all_axes_to_default")(input, face);
            }
            nint result = Fn<PtrPtrToPtr>("hb_subset_or_fail")(face, input);
            byte[]? bytes = null;
            if (result != 0)
            {
                nint outBlob = Fn<PtrToPtr>("hb_face_reference_blob")(result);
                uint length;
                byte* d = OracleNative.hb_blob_get_data(outBlob, &length);
                bytes = new ReadOnlySpan<byte>(d, (int)length).ToArray();
                OracleNative.hb_blob_destroy(outBlob);
                OracleNative.hb_face_destroy(result);
            }
            Fn<PtrToVoid>("hb_subset_input_destroy")(input);
            OracleNative.hb_face_destroy(face);
            OracleNative.hb_blob_destroy(blob);
            return bytes;
        }
    }

    // ---- corruptions ----

    private readonly record struct TableRecord(int Record, uint Tag, int Offset, int Length);

    private static List<TableRecord> ReadDirectory(byte[] d)
    {
        var tables = new List<TableRecord>();
        if (d.Length < 12)
        {
            return tables;
        }
        int n = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(4));
        for (int i = 0; i < n && 12 + (i * 16) + 16 <= d.Length; i++)
        {
            int rec = 12 + (i * 16);
            tables.Add(new TableRecord(rec, BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec)),
                (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec + 8)), (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(rec + 12))));
        }
        return tables;
    }

    private static readonly uint[] Interesting = [0, 1, 2, 3, 4, 0x7F, 0x80, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFF];

    private static uint Pick(Random r, uint old) => r.Next(4) switch
    {
        0 => Interesting[r.Next(Interesting.Length)],
        1 => old + (uint)r.Next(1, 9),
        2 => old - (uint)r.Next(1, 9),
        _ => (uint)r.Next(),
    };

    internal static IEnumerable<(string What, byte[] Data)> Variants(byte[] original, Random r, string[]? tables = null)
    {
        yield return ("original", original);
        foreach (TableRecord t in ReadDirectory(original))
        {
            string tag = new Tag(t.Tag).ToString();
            if (!(tables ?? TargetTables).Contains(tag) || t.Length < 2 || t.Offset < 0 || (long)t.Offset + t.Length > original.Length)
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
                    {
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
                            parts.Add($"+{at - t.Offset}={v}");
                        }
                        what = $"{tag} header u16 {string.Join(',', parts)}";
                        break;
                    }
                    case 2:
                    {
                        int at = t.Offset + (r.Next(0, Math.Max(1, t.Length / 2)) * 2);
                        if (at + 2 > t.Offset + t.Length)
                        {
                            at = t.Offset;
                        }
                        uint v = Pick(r, BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at))) & 0xFFFF;
                        BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), (ushort)v);
                        what = $"{tag} u16 +{at - t.Offset}={v}";
                        break;
                    }
                    default:
                    {
                        int at = t.Offset + r.Next(0, t.Length);
                        byte v = (byte)r.Next(256);
                        d[at] = v;
                        what = $"{tag} byte +{at - t.Offset}={v}";
                        break;
                    }
                }
                yield return (what, d);
            }
        }
    }

    internal static int StableHash(string s)
    {
        int h = 17;
        foreach (char c in s)
        {
            h = (h * 31) + c;
        }
        return h;
    }
}
