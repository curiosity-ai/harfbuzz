using System.Globalization;
using System.Text;
using HarfBuzz.Unicode;

namespace HarfBuzz.Tests;

/// <summary>
/// Runs the Unicode bidi conformance tests. <c>Unicode/BidiCharacterTest.subset.txt</c> is every
/// 30th case of the UCD's BidiCharacterTest.txt. Set <c>UCD_DIR</c> to a directory with the
/// full BidiCharacterTest.txt and BidiTest.txt to run all of them.
/// </summary>
public sealed class BidiConformanceTests
{
    private static string? UcdFile(string name) =>
        Environment.GetEnvironmentVariable("UCD_DIR") is { Length: > 0 } dir && File.Exists(Path.Combine(dir, name)) ? Path.Combine(dir, name) : null;

    [Fact]
    public void BidiCharacterTestSubset() =>
        RunCharacterTests(Path.Combine(AppContext.BaseDirectory, "Unicode", "BidiCharacterTest.subset.txt"), expectAtLeast: 3000);

    [Fact]
    public void BidiCharacterTestFull()
    {
        if (UcdFile("BidiCharacterTest.txt") is not { } path)
        {
            Assert.Skip("UCD_DIR is not set.");
            return;
        }
        RunCharacterTests(path, expectAtLeast: 90000);
    }

    [Fact]
    public void BidiTestFull()
    {
        if (UcdFile("BidiTest.txt") is not { } path)
        {
            Assert.Skip("UCD_DIR is not set.");
            return;
        }
        int[] representative =
        [
            0x41, 0x5D0, 0x627, 0x30, 0x2B, 0x23, 0x660, 0x2C, 0x300, 0xAD, 0x2029, 0x09, 0x20, 0x21,
            0x202A, 0x202D, 0x202B, 0x202E, 0x202C, 0x2066, 0x2067, 0x2068, 0x2069,
        ];
        var bidi = new BidiParagraph();
        string[] levels = [];
        string[] reorder = [];
        int count = 0;
        var failures = new List<string>();
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            if (line.StartsWith("@Levels:", StringComparison.Ordinal))
            {
                levels = line["@Levels:".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                continue;
            }
            if (line.StartsWith("@Reorder:", StringComparison.Ordinal))
            {
                reorder = line["@Reorder:".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                continue;
            }
            if (line[0] == '@')
            {
                continue;
            }
            string[] parts = line.Split(';');
            int[] cps = [.. parts[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(c => representative[(int)Enum.Parse<BidiClass>(c)])];
            int set = int.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
            foreach ((int bit, BidiDirection direction) in new[] { (1, BidiDirection.Auto), (2, BidiDirection.LeftToRight), (4, BidiDirection.RightToLeft) })
            {
                if ((set & bit) == 0)
                {
                    continue;
                }
                count++;
                string? error = Check(bidi, cps, direction, null, levels, reorder);
                if (error is not null && failures.Count < 20)
                {
                    failures.Add($"{parts[0]} ({direction}): {error}");
                }
                else if (error is not null)
                {
                    failures.Add("");
                }
            }
        }
        Assert.True(count > 400000, $"only {count} cases");
        Assert.True(failures.Count == 0, $"{failures.Count} of {count} failed:\n{string.Join('\n', failures.Take(20))}");
    }

    private static void RunCharacterTests(string path, int expectAtLeast)
    {
        var bidi = new BidiParagraph();
        int count = 0;
        var failures = new List<string>();
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            string[] f = line.Split(';');
            int[] cps = [.. f[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(c => int.Parse(c, NumberStyles.HexNumber, CultureInfo.InvariantCulture))];
            BidiDirection direction = f[1] switch
            {
                "0" => BidiDirection.LeftToRight,
                "1" => BidiDirection.RightToLeft,
                _ => BidiDirection.Auto,
            };
            count++;
            string? error = Check(bidi, cps, direction, byte.Parse(f[2], CultureInfo.InvariantCulture),
                f[3].Split(' ', StringSplitOptions.RemoveEmptyEntries), f[4].Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (error is not null)
            {
                failures.Add($"{f[0]} ({direction}): {error}");
            }
        }
        Assert.True(count >= expectAtLeast, $"only {count} cases");
        Assert.True(failures.Count == 0, $"{failures.Count} of {count} failed:\n{string.Join('\n', failures.Take(20))}");
    }

    private static string? Check(BidiParagraph bidi, int[] cps, BidiDirection direction, byte? paragraphLevel, string[] levels, string[] reorder)
    {
        bidi.Compute(cps, direction);
        if (paragraphLevel is { } p && bidi.ParagraphLevel != p)
        {
            return $"paragraph level {bidi.ParagraphLevel}, expected {p}";
        }
        ReadOnlySpan<byte> actual = bidi.Levels;
        var actualLevels = new StringBuilder();
        for (int i = 0; i < cps.Length; i++)
        {
            actualLevels.Append(bidi.IsRemovedByX9(i) ? "x" : actual[i].ToString(CultureInfo.InvariantCulture)).Append(' ');
        }
        string expectedLevels = string.Join(' ', levels) + " ";
        if (actualLevels.ToString() != expectedLevels)
        {
            return $"levels [{actualLevels}], expected [{expectedLevels}]";
        }
        int[] order = new int[cps.Length];
        BidiParagraph.ReorderVisual(actual, order);
        string actualOrder = string.Join(' ', order.Where(i => !bidi.IsRemovedByX9(i)));
        string expectedOrder = string.Join(' ', reorder);
        return actualOrder == expectedOrder ? null : $"order [{actualOrder}], expected [{expectedOrder}]";
    }
}
