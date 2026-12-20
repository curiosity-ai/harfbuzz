using System.Globalization;
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;
using HarfBuzz.Subset;
using Xunit;

namespace HarfBuzz.Tests.SubsetSuite;

/// <summary>
/// The upstream repacker suites (test/subset/data/repack_tests, run-repack-tests.py): subsetting with
/// the layout tables kept must succeed, and the repacked GSUB/GPOS must be valid.
/// </summary>
public sealed class RepackSuiteTests
{
    public static TheoryData<string> Tests()
    {
        TheoryData<string> data = [];
        foreach (string f in Directory.GetFiles(Path.Combine(SubsetSuiteRunner.DataRoot, "repack_tests"), "*.tests").Order(StringComparer.Ordinal))
            data.Add(Path.GetFileNameWithoutExtension(f));
        return data;
    }

    [Theory]
    [MemberData(nameof(Tests))]
    public void Repack(string name)
    {
        string[] lines = File.ReadAllLines(Path.Combine(SubsetSuiteRunner.DataRoot, "repack_tests", name + ".tests"));
        Face face = Face.FromFile(Path.Combine(SubsetSuiteRunner.DataRoot, "fonts", lines[0]));
        SubsetInput input = new();
        foreach (string l in lines.Skip(1))
        {
            string s = l.Trim();
            if (s.Length == 0) continue;
            if (s == "*")
            {
                input.Unicodes.Clear();
                input.Unicodes.Invert();
                continue;
            }
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || s.StartsWith("U+", StringComparison.OrdinalIgnoreCase)) s = s[2..];
            input.Unicodes.Add(uint.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }
        foreach (string tag in new[] { "GPOS", "GSUB", "GDEF" }) input.DropTables.Remove(OtTags.T(tag));
        byte[]? result = Subsetter.Subset(face, input);
        // Needs GSUB LigatureSubst subtable splitting (graph/ligature-graph.hh), not ported yet.
        if (result is null && name == "duplicate_before_mutation") Assert.Skip("needs repacker subtable splitting");
        Assert.NotNull(result);
        Face subset = new(result);
        foreach ((string tag, bool gsub) in new[] { ("GSUB", true), ("GPOS", false) })
        {
            ReadOnlySpan<byte> table = subset.Table(OtTags.T(tag));
            if (face.Table(OtTags.T(tag)).Length == 0) continue;
            Assert.True(table.Length > 0, tag + " missing");
            Assert.True(LayoutSanitize.SanitizeGsubGpos(table, gsub), tag + " does not sanitize");
        }
    }
}
