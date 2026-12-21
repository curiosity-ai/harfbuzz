// hb_subset_depend_from_face_or_fail (HB_EXPERIMENTAL_API) against a native 15.2 built with it (HB_ORACLE_LIB): for the
// subset and api test fonts, and corrupt variants of the tables the graph reads, the graph must fail where HarfBuzz's
// fails and otherwise have the same edges per glyph, in the same order, and the same ligature and context sets under
// the same indices. Skipped when the oracle does not export hb_subset_depend_from_face_or_fail.
#pragma warning disable HBEXP001
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using HarfBuzz.Subset.Depend;

namespace HarfBuzz.NativeTests;

public sealed unsafe class DependDifferentialTests
{
    private static readonly string[] DependTables = ["GSUB", "MATH", "COLR", "glyf", "loca", "GLYF", "LOCA", "CFF ", "VARC", "maxp", "head"];

    private static readonly Lazy<bool> s_hasDepend = new(() =>
        SubsetDifferentialTests.OracleHasSubset && OracleNative.OracleLibrary is { } path && NativeLibrary.TryLoad(path, out nint h) &&
        NativeLibrary.TryGetExport(h, "hb_subset_depend_from_face_or_fail", out _));

    private static int Seed => int.TryParse(Environment.GetEnvironmentVariable("HB_NATIVE_SEED"), CultureInfo.InvariantCulture, out int s) ? s : 1;

    private delegate nint PtrToPtr(nint a);
    private delegate void PtrToVoid(nint a);
    private delegate nint VoidToPtr();
    private delegate uint PtrToU32(nint a);
    private delegate uint LookupGlyph(nint depend, uint gid, uint start, uint* count, NativeEntry* entries);
    private delegate int LookupSet(nint depend, uint index, nint set);
    private delegate int SetNext(nint set, uint* codepoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeEntry
    {
        public uint TableTag, Dependent, LayoutTag, LigatureSet, ContextSet;
        public int Flags;
    }

    [Fact]
    public void DependGraphsMatchNative()
    {
        Assert.SkipUnless(s_hasDepend.Value, "needs HB_ORACLE_LIB = a HarfBuzz 15.2 build with HB_EXPERIMENTAL_API and hb-subset");
        var failures = new List<string>();
        int fonts = 0, variants = 0, nativeNull = 0, edges = 0;
        string? filter = Environment.GetEnvironmentVariable("HB_DEPEND_DIFF_FILTER");
        bool corrupt = Environment.GetEnvironmentVariable("HB_DEPEND_DIFF_CORRUPT") != "0";
        // HB_DEPEND_DIFF_DIR=dir runs every file of dir instead (e.g. test/fuzzing/fonts).
        string? dirOverride = Environment.GetEnvironmentVariable("HB_DEPEND_DIFF_DIR");
        IEnumerable<string> paths = string.IsNullOrEmpty(dirOverride)
            ? SubsetDifferentialTests.Fonts()
            : Directory.EnumerateFiles(dirOverride).Where(f => new FileInfo(f).Length < (1 << 20)).Order(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            if (!string.IsNullOrEmpty(filter) && !path.Contains(filter, StringComparison.Ordinal))
            {
                continue;
            }
            fonts++;
            byte[] original = File.ReadAllBytes(path);
            var random = new Random(Seed ^ SubsetDifferentialTests.StableHash(Path.GetFileName(path)));
            IEnumerable<(string What, byte[] Data)> all = corrupt ? SubsetDifferentialTests.Variants(original, random, DependTables) : [("original", original)];
            foreach ((string what, byte[] data) in all)
            {
                variants++;
                string expected = NativeDump(data, out bool nNull, ref edges);
                nativeNull += nNull ? 1 : 0;
                string actual;
                try
                {
                    actual = ManagedDump(data);
                }
                catch (Exception e)
                {
                    actual = $"threw {e.GetType().Name}: {e.Message} {e.StackTrace}";
                }
                if (expected != actual)
                {
                    failures.Add($"{path} {what}: {FirstDifference(expected, actual)}");
                    break;
                }
            }
        }
        string summary = $"depend: {variants} graphs of {fonts} fonts and corrupt variants ({nativeNull} fail natively, {edges} edges), {failures.Count} fonts mismatch native HarfBuzz {OracleNative.Version}; seed {Seed}";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "native-depend.txt"), [summary, "", .. failures]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count == 0, summary + "\n" + string.Join('\n', failures.Take(20)));
    }

    private static string FirstDifference(string expected, string actual)
    {
        string[] e = expected.Split('\n'), a = actual.Split('\n');
        for (int i = 0; i < Math.Max(e.Length, a.Length); i++)
        {
            string x = i < e.Length ? e[i] : "<end>", y = i < a.Length ? a[i] : "<end>";
            if (x != y)
            {
                return $"line {i}: native `{x}` managed `{y}`";
            }
        }
        return "?";
    }

    private static string NativeDump(byte[] data, out bool isNull, ref int edges)
    {
        var fn = SubsetDifferentialTests.Fn<PtrToPtr>("hb_subset_depend_from_face_or_fail");
        var lookupGlyph = SubsetDifferentialTests.Fn<LookupGlyph>("hb_subset_depend_lookup_glyph");
        var lookupSet = SubsetDifferentialTests.Fn<LookupSet>("hb_subset_depend_lookup_set");
        var setCreate = SubsetDifferentialTests.Fn<VoidToPtr>("hb_set_create");
        var setDestroy = SubsetDifferentialTests.Fn<PtrToVoid>("hb_set_destroy");
        var setNext = SubsetDifferentialTests.Fn<SetNext>("hb_set_next");
        var sb = new StringBuilder();
        fixed (byte* p = data)
        {
            nint blob = OracleNative.hb_blob_create(p, (uint)data.Length, 1, 0, 0);
            nint face = OracleNative.hb_face_create(blob, 0);
            uint numGlyphs = SubsetDifferentialTests.Fn<PtrToU32>("hb_face_get_glyph_count")(face);
            nint depend = fn(face);
            isNull = depend == 0;
            if (depend == 0)
            {
                sb.Append("null");
            }
            else
            {
                for (uint g = 0; g < numGlyphs; g++)
                {
                    uint total = lookupGlyph(depend, g, 0, null, null);
                    if (total == 0)
                    {
                        continue;
                    }
                    var entries = new NativeEntry[total];
                    uint count = total;
                    fixed (NativeEntry* e = entries)
                    {
                        lookupGlyph(depend, g, 0, &count, e);
                    }
                    edges += (int)count;
                    for (int i = 0; i < count; i++)
                    {
                        NativeEntry x = entries[i];
                        Line(sb, g, x.TableTag, x.Dependent, x.LayoutTag, x.LigatureSet, x.ContextSet, x.Flags);
                    }
                }
                nint set = setCreate();
                for (uint index = 0; lookupSet(depend, index, set) != 0; index++)
                {
                    sb.Append("set ").Append(index).Append(':');
                    uint cp = uint.MaxValue;
                    while (setNext(set, &cp) != 0)
                    {
                        sb.Append(' ').Append(cp);
                    }
                    sb.Append('\n');
                }
                setDestroy(set);
                SubsetDifferentialTests.Fn<PtrToVoid>("hb_subset_depend_destroy")(depend);
            }
            OracleNative.hb_face_destroy(face);
            OracleNative.hb_blob_destroy(blob);
        }
        return sb.ToString();
    }

    private static string ManagedDump(byte[] data)
    {
        var face = new Face(data);
        SubsetDepend? depend = SubsetDepend.FromFaceOrFail(face);
        var sb = new StringBuilder();
        if (depend is null)
        {
            return "null";
        }
        for (uint g = 0; g < (uint)face.GlyphCount; g++)
        {
            foreach (SubsetDependEntry x in depend.GetEntries(g))
            {
                Line(sb, g, x.TableTag, x.Dependent, x.LayoutTag, x.LigatureSetIndex, x.ContextSetIndex, (int)x.Flags);
            }
        }
        var set = new Set();
        for (uint index = 0; depend.LookupSet(index, set); index++)
        {
            sb.Append("set ").Append(index).Append(':');
            foreach (uint cp in set)
            {
                sb.Append(' ').Append(cp);
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void Line(StringBuilder sb, uint g, uint table, uint dependent, uint layout, uint lig, uint ctx, int flags) =>
        sb.Append(CultureInfo.InvariantCulture, $"{g} {new Tag(table)} {dependent} {layout:X8} {(int)lig} {(int)ctx} {flags}\n");
}
