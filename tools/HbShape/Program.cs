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
if (args.Length >= 3 && args[0] == "--debug-coords")
{
    var dface = new HarfBuzz.Face(File.ReadAllBytes(args[1]));
    var dfont = new HarfBuzz.Font(dface);
    HarfBuzz.Variation.TryParse(args[2], out HarfBuzz.Variation v);
    dfont.SetVariations([v]);
    Console.WriteLine(string.Join(" ", dfont.Coords.ToArray()));
    dfont.TryGetNominalGlyph(65, out uint g);
    Console.WriteLine("adv " + dfont.GetGlyphHAdvance(g));
    return 0;
}
if (args.Length >= 3 && args[0] == "--debug-glyph")
{
    var gface = new HarfBuzz.Face(File.ReadAllBytes(args[1]));
    var gfont = new HarfBuzz.Font(gface);
    uint gid = uint.Parse(args[2]);
    bool ok = gfont.TryGetGlyphExtents(gid, out HarfBuzz.GlyphExtents ge);
    gfont.TryGetGlyphVOrigin(gid, out int vx, out int vy);
    Console.WriteLine($"extents {ok} {ge} vorigin {vx},{vy} h {gfont.GetHExtentsWithFallback()} hadv {gfont.GetGlyphHAdvance(gid)} vadv {gfont.GetGlyphVAdvance(gid)}");
    return 0;
}
if (args.Length >= 3 && args[0] == "--debug-drawbits")
{
    // --debug-drawbits FONT GLYPH: the outline with every coordinate as its float bits (bit-exact comparisons).
    var bface = new HarfBuzz.Face(File.ReadAllBytes(args[1]));
    var bfont = new HarfBuzz.Font(bface);
    if (args.Length > 3)
    {
        bfont.SetVariationCoordsNormalized(args[3..].Select(a => int.Parse(a, System.Globalization.CultureInfo.InvariantCulture)).ToArray());
    }
    var bits = new BitsSink();
    bfont.DrawGlyph(uint.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture), ref bits);
    return 0;
}
if (args.Length >= 5 && args[0] == "--debug-extents")
{
    // --debug-extents FONT SLANT XBOLD YBOLD [INPLACE]: every glyph's extents with synthetic slant/bold.
    var xface = new HarfBuzz.Face(File.ReadAllBytes(args[1]));
    var xfont = new HarfBuzz.Font(xface);
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    xfont.SetSyntheticSlant(float.Parse(args[2], inv));
    xfont.SetSyntheticBold(float.Parse(args[3], inv), float.Parse(args[4], inv), args.Length > 5 && args[5] == "1");
    for (uint g = 0; g < xface.GlyphCount; g++)
    {
        bool ok = xfont.TryGetGlyphExtents(g, out HarfBuzz.GlyphExtents xe);
        Console.WriteLine($"{g} {(ok ? 1 : 0)} {xe.XBearing} {xe.YBearing} {xe.Width} {xe.Height}");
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

internal struct BitsSink : HarfBuzz.IGlyphOutlineSink
{
    private static string B(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);

    public readonly void MoveTo(float x, float y) => Console.WriteLine($"M {B(x)} {B(y)}");

    public readonly void LineTo(float x, float y) => Console.WriteLine($"L {B(x)} {B(y)}");

    public readonly void QuadraticTo(float cx, float cy, float x, float y) => Console.WriteLine($"Q {B(cx)} {B(cy)} {B(x)} {B(y)}");

    public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => Console.WriteLine($"C {B(c1x)} {B(c1y)} {B(c2x)} {B(c2y)} {B(x)} {B(y)}");

    public readonly void Close() => Console.WriteLine("Z");
}
