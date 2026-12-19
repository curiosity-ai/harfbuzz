using Xunit;

namespace HarfBuzz.Tests.ShapeSuite;

/// <summary>
/// The upstream shaping conformance suites. Each suite must keep at least its recorded pass count
/// (raise the baselines as the port progresses); failures are written to TestResults/shape-*.txt.
/// </summary>
public sealed class ShapeSuiteTests
{
    // Minimum number of passing tests per suite; see TODO.md's validation table.
    private static readonly Dictionary<string, int> Baselines = new()
    {
        ["in-house"] = 5482,
        ["aots"] = 276,
        ["text-rendering-tests"] = 334,
    };

    [Theory]
    [InlineData("in-house")]
    [InlineData("aots")]
    [InlineData("text-rendering-tests")]
    public void Suite(string suite)
    {
        SuiteResult result = ShapeSuiteRunner.Run(suite);
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, $"shape-{suite}.txt"), [result.ToString(), .. result.Failures]);
        TestContext.Current.SendDiagnosticMessage(result.ToString());
        Assert.True(result.Passed >= Baselines[suite], result.ToString());
    }
}
