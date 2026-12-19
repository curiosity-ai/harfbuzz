// A small hb-shape: `HbShape FONT --unicodes=U+0041 [options]`, or `HbShape --suite NAME [file-filter]`.
using HarfBuzz.Tests.ShapeSuite;

if (args.Length >= 2 && args[0] == "--suite")
{
    string[] suites = args[1] == "all" ? ShapeSuiteRunner.Suites : [args[1]];
    foreach (string suite in suites)
    {
        SuiteResult r = ShapeSuiteRunner.Run(suite, args.Length > 2 ? args[2] : null);
        bool quiet = args.Contains("-q");
        if (!quiet)
        {
            foreach (string f in r.Failures)
            {
                Console.WriteLine(f);
            }
        }
        Console.WriteLine(r);
    }
    return 0;
}
if (args.Length < 1)
{
    Console.Error.WriteLine("usage: HbShape FONT --unicodes=LIST [options] | --suite in-house|aots|text-rendering-tests|all [filter] [-q]");
    return 1;
}
string font = args[0];
string? unicodes = null;
var rest = new List<string>();
for (int i = 1; i < args.Length; i++)
{
    if (args[i].StartsWith("--unicodes=", StringComparison.Ordinal))
    {
        unicodes = args[i]["--unicodes=".Length..];
    }
    else if (args[i] is "--unicodes" or "-u")
    {
        unicodes = args[++i];
    }
    else
    {
        rest.Add(args[i]);
    }
}
Console.WriteLine(HbShape.Run(font, unicodes ?? "", rest));
return 0;
