// The upstream shaping suites on fonts in HarfBuzz's beyond-64k formats. Fonts/Beyond64k/beyond64k.tar.br holds
// two conversions of a selection of test/shape/data fonts, made with fontTools 4.69's ttLib.beyond64k:
//   upper/<suite>  every table converted to the beyond-64k family (MAXP, HHEA/HMTX, GLYF/LOCA, GDEF 1.4,
//                  GSUB/GPOS 1.2 with LookupList2 and every subtable in its MediumTypes format, VORG 2);
//   shift/<suite>  65536 empty glyphs inserted after .notdef first, so that every other glyph id needs 24 bits
//                  (cmap format 12, post format 3), then converted the same way.
// Each .tests line's expectation is native HarfBuzz 15.2's output on the converted font (hb-shape built from
// .references with its default configuration, where beyond-64k is on). Rebuild with the scripts described in
// TODO.md (beyond-64k section).
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace HarfBuzz.Tests.ShapeSuite;

public sealed class Beyond64kShapingTests
{
    private static readonly Lazy<string> s_root = new(Extract);

    /// <summary>The extracted fixture (also subset by <c>SubsetBeyond64kTests</c>).</summary>
    internal static string Root => s_root.Value;

    private static string Extract()
    {
        string archive = Path.Combine(AppContext.BaseDirectory, "Fonts", "Beyond64k", "beyond64k.tar.br");
        byte[] bytes = File.ReadAllBytes(archive);
        string dir = Path.Combine(Path.GetTempPath(), "hb-beyond64k-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16]);
        if (!File.Exists(Path.Combine(dir, ".done")))
        {
            string staging = dir + "." + Environment.ProcessId;
            Directory.CreateDirectory(staging);
            using (var input = new MemoryStream(bytes))
            using (var brotli = new BrotliStream(input, CompressionMode.Decompress))
            {
                TarFile.ExtractToDirectory(brotli, staging, overwriteFiles: true);
            }
            File.WriteAllText(Path.Combine(staging, ".done"), "");
            try
            {
                Directory.Move(staging, dir);
            }
            catch (IOException)
            {
                Directory.Delete(staging, recursive: true); // another process extracted it first
            }
        }
        return dir;
    }

    public static TheoryData<string> Groups() =>
    [
        "upper/in-house", "upper/aots", "upper/text-rendering-tests", "shift/in-house", "shift/text-rendering-tests",
    ];

    [Theory]
    [MemberData(nameof(Groups))]
    public void MatchesNative(string group)
    {
        string dir = Path.Combine(s_root.Value, group, "tests");
        int skipped = 0, passed = 0;
        var failures = new List<string>();
        foreach (string file in Directory.EnumerateFiles(dir, "*.tests").Order(StringComparer.Ordinal))
        {
            foreach (ShapeTestCase test in ShapeTestFiles.Parse(file, ref skipped))
            {
                string actual = HbShape.Run(test);
                if (test.Expected == "*" || actual == test.Expected)
                {
                    passed++;
                }
                else
                {
                    failures.Add(new StringBuilder().Append(test).Append("\n  actual:   ").Append(actual).Append("\n  expected: ").Append(test.Expected).ToString());
                }
            }
        }
        Assert.True(passed > 0, $"no tests in {dir}");
        Assert.True(failures.Count == 0, $"{group}: {passed} passed, {failures.Count} failed\n" + string.Join('\n', failures.Take(10)));
    }
}
