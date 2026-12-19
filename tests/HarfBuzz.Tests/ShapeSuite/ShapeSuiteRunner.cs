// Runs the upstream test/shape/data suites (port of the loop in run-tests.py).
using System.Text;

namespace HarfBuzz.Tests.ShapeSuite;

public sealed record SuiteResult(string Suite, int Passed, int Failed, int Skipped, IReadOnlyList<string> Failures)
{
    public int Total => Passed + Failed;

    public override string ToString() => $"{Suite}: {Passed}/{Total} passed ({(Total == 0 ? 0 : 100.0 * Passed / Total):F1}%), {Failed} failed, {Skipped} skipped";
}

public static class ShapeSuiteRunner
{
    public static readonly string[] Suites = ["in-house", "aots", "text-rendering-tests"];

    public static SuiteResult Run(string suite, string? fileFilter = null)
    {
        int passed = 0, failed = 0, skipped = 0;
        var failures = new List<string>();
        foreach (string file in ShapeTestFiles.SuiteFiles(suite))
        {
            if (fileFilter is not null && !Path.GetFileName(file).Contains(fileFilter, StringComparison.Ordinal))
            {
                continue;
            }
            foreach (ShapeTestCase test in ShapeTestFiles.Parse(file, ref skipped))
            {
                string actual;
                try
                {
                    actual = HbShape.Run(test);
                }
                catch (NotSupportedException e)
                {
                    skipped++;
                    failures.Add($"SKIP {test}: {e.Message}");
                    continue;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    actual = "EXCEPTION " + e.GetType().Name + ": " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault()?.Trim();
                }
                if (test.Expected == "*" ? !actual.StartsWith("EXCEPTION", StringComparison.Ordinal) : actual == test.Expected)
                {
                    passed++;
                }
                else
                {
                    failed++;
                    var sb = new StringBuilder();
                    sb.Append("FAIL ").Append(test).Append('\n');
                    sb.Append("  font:     ").Append(Path.GetFileName(test.FontPath)).Append('\n');
                    sb.Append("  options:  ").Append(test.Options).Append('\n');
                    sb.Append("  unicodes: ").Append(test.Unicodes).Append('\n');
                    sb.Append("  actual:   ").Append(actual).Append('\n');
                    sb.Append("  expected: ").Append(test.Expected);
                    failures.Add(sb.ToString());
                }
            }
        }
        return new SuiteResult(suite, passed, failed, skipped, failures);
    }
}
