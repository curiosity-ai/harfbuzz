using System.Security.Cryptography;
using HarfBuzz.Subset;
using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests.Upstream.Subset;

/// <summary>
/// <c>hb_subset_or_fail</c> on fonts in HarfBuzz's beyond-64k formats, as HarfBuzz 15.2 (whose default configuration
/// subsets them: GSUB/GPOS 1.2 with LookupList2, every MediumTypes subtable format, GDEF 1.4, Coverage/ClassDef formats
/// 3 and 4, and 24-bit glyph ids). The fonts are the beyond-64k shaping fixture (<see cref="Beyond64kShapingTests"/>:
/// upper/ converts every table, shift/ also moves every glyph past 65535) and upstream's context-format6.ttf. Each font is
/// subset in three modes: mode 0 keeps every third of its first 144 code points and glyphs 0-3; mode 1 also sets
/// RETAIN_GIDS | NO_HINTING | DESUBROUTINIZE | NAME_LEGACY and pins every axis to its default (with shift/ fonts this
/// writes 24-bit glyph ids, so Coverage formats 3/4 and SingleSubst/SinglePos formats 3/4); mode 2 keeps every code
/// point. <c>Fonts/Beyond64k/subset-expected.txt</c> holds the first 8 bytes of the SHA-256 of 15.2's output (or "fail"); it is written by
/// <c>SubsetDifferentialTests.PinBeyond64kSubsets</c> in tests/HarfBuzz.NativeTests against a 15.2 build with hb-subset.
/// </summary>
public sealed class SubsetBeyond64kTests
{
    private const uint Flags1 = 0x1 | 0x2 | 0x4 | 0x8;

    internal static uint[] Unicodes(Face face, int mode)
    {
        var collected = new Set();
        face.CollectUnicodes(collected);
        var list = new List<uint>();
        int i = 0;
        foreach (uint u in collected)
        {
            if (mode == 2 || (i % 3 == 0 && i < 144))
            {
                list.Add(u);
            }
            i++;
        }
        return [.. list];
    }

    private static string? Subset(byte[] data, int mode)
    {
        var face = new Face(data);
        var input = new SubsetInput();
        foreach (uint u in Unicodes(face, mode))
        {
            input.Unicodes.Add(u);
        }
        if (mode != 2)
        {
            for (uint g = 0; g < 4; g++)
            {
                input.Glyphs.Add(g);
            }
        }
        if (mode == 1)
        {
            input.Flags = (SubsetFlags)Flags1;
            input.PinAllAxesToDefault(face);
        }
        byte[]? result = Subsetter.Subset(face, input);
        return result is null ? "fail" : Convert.ToHexStringLower(SHA256.HashData(result))[..16];
    }

    public static TheoryData<string> Groups() => ["upper/in-house", "upper/aots", "upper/text-rendering-tests", "shift/in-house", "shift/text-rendering-tests", "api"];

    [Theory]
    [MemberData(nameof(Groups))]
    public void SubsetsLikeHarfBuzz(string group)
    {
        string expectedFile = Path.Combine(AppContext.BaseDirectory, "Fonts", "Beyond64k", "subset-expected.txt");
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(expectedFile))
        {
            string[] parts = line.Split(' ');
            if (parts.Length == 3)
            {
                expected[parts[0] + " " + parts[1]] = parts[2];
            }
        }
        string apiFonts = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts");
        IEnumerable<string> files = group == "api"
            ? [Path.Combine(apiFonts, "context-format6.ttf")]
            : Directory.EnumerateFiles(Path.Combine(Beyond64kShapingTests.Root, group, "fonts")).Order(StringComparer.Ordinal);
        int checkedCount = 0;
        var failures = new List<string>();
        foreach (string file in files)
        {
            string name = group == "api" ? "api/" + Path.GetFileName(file) : group + "/" + Path.GetFileName(file);
            byte[] data = File.ReadAllBytes(file);
            for (int mode = 0; mode < 3; mode++)
            {
                string key = name + " " + mode;
                Assert.True(expected.TryGetValue(key, out string? want), $"no expectation for {key}");
                string? got = Subset(data, mode);
                checkedCount++;
                if (got != want)
                {
                    failures.Add($"{key}: {got} vs 15.2 {want}");
                }
            }
        }
        Assert.True(checkedCount > 0);
        Assert.True(failures.Count == 0, $"{group}: {failures.Count} of {checkedCount} subsets differ from 15.2\n" + string.Join('\n', failures.Take(20)));
    }
}
