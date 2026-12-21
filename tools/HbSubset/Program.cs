// hb-subset-like CLI: `--suite name|all [filter]` runs upstream subset suites, otherwise
// `--font-file=F --output-file=O [hb-subset options]` subsets one font.
using HarfBuzz;
using HarfBuzz.Subset;
using HarfBuzz.Tests.SubsetSuite;

if (args.Length > 0 && args[0] == "--suite")
{
    List<string> suites = args.Length > 1 && args[1] != "all" ? [args[1]] : SubsetSuiteRunner.SuiteNames();
    int p = 0, t = 0;
    foreach (string s in suites)
    {
        SubsetSuiteResult r = SubsetSuiteRunner.Run(s);
        p += r.Passed;
        t += r.Total;
        Console.WriteLine(r);
        if (args.Length > 2 || suites.Count == 1)
            foreach (string f in r.Failures.Take(args.Length > 2 ? int.Parse(args[2]) : 20)) Console.WriteLine("  " + f);
    }
    Console.WriteLine($"TOTAL {p}/{t}");
    return 0;
}
if (args.Length > 0 && args[0] == "--dump")
{
    // --dump suite index outdir: writes actual and expected of one test.
    List<SubsetTest> tests = [.. SubsetSuiteRunner.ParseSuite(args[1])];
    SubsetTest test = tests[int.Parse(args[2])];
    Console.WriteLine(test + " -> " + test.ExpectedName());
    Console.WriteLine(string.Join(" ", SubsetSuiteRunner.Arguments(test)));
    byte[]? actual = SubsetSuiteRunner.RunOne(test);
    Directory.CreateDirectory(args[3]);
    if (actual is not null) File.WriteAllBytes(Path.Combine(args[3], "actual.ttf"), actual);
    File.Copy(Path.Combine(SubsetSuiteRunner.DataRoot, "expected", test.Suite, test.ExpectedName()), Path.Combine(args[3], "expected.ttf"), true);
    Console.WriteLine(actual is null ? "FAILED" : SubsetSuiteRunner.DiffTables(File.ReadAllBytes(Path.Combine(args[3], "expected.ttf")), actual));
    return 0;
}
string? font = null, output = null;
List<string> rest = [];
foreach (string a in args)
{
    if (a.StartsWith("--font-file=", StringComparison.Ordinal)) font = a[12..];
    else if (a.StartsWith("--output-file=", StringComparison.Ordinal)) output = a[14..];
    else rest.Add(a);
}
if (font is null || output is null)
{
    Console.Error.WriteLine("usage: HbSubset --font-file=F --output-file=O [options] | --suite name|all [filter] | --dump suite index dir");
    return 2;
}
Face face = Face.FromFile(font);
SubsetInput input = new();
if (!SubsetOptions.Apply(input, face, rest, out string? err))
{
    Console.Error.WriteLine(err);
    return 1;
}
byte[]? result = Subsetter.Subset(face, input);
if (result is null)
{
    Console.Error.WriteLine("subset failed");
    return 1;
}
File.WriteAllBytes(output, result);
return 0;
