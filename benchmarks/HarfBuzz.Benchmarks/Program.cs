// Shapes the same text with the managed port and with native HarfBuzz (HarfBuzzSharp) and prints
// the time per call. Run: dotnet run -c Release --project benchmarks/HarfBuzz.Benchmarks [filter]
using System.Diagnostics;
using System.Globalization;
using Hbs = HarfBuzzSharp;

string repo = Environment.GetEnvironmentVariable("HB_BENCH_REPO") ?? FindRepo();
// HB_BENCH_MANAGED_ONLY=1 skips native shaping (for before/after comparisons of the port).
bool managedOnly = Environment.GetEnvironmentVariable("HB_BENCH_MANAGED_ONLY") == "1";
string bundled = Path.Combine(repo, "tests", "HarfBuzz.Tests", "Fonts");
Workload[] workloads =
[
    new("latin-paragraph", Path.Combine(bundled, "ibm-plex-sans", "IBMPlexSans-Regular.ttf"),
        "The quick brown fox jumps over the lazy dog. Typography matters: kerning, ligatures (fi, fl) and marks like é, ñ, ü."),
    new("latin-word", Path.Combine(bundled, "ibm-plex-sans", "IBMPlexSans-Regular.ttf"), "Hello"),
    new("code-ligatures", Path.Combine(bundled, "lilex", "Lilex-Regular.ttf"),
        "fn main() { let x => y != z; if a >= b && c <= d { return x |> f; } } // -> ==> <!-- -->"),
    new("cff-latin", Path.Combine(bundled, "inter", "Inter-Regular-subset.otf"), "The quick brown fox jumps over the lazy dog."),
    new("arabic", "/usr/share/fonts/truetype/noto/NotoNaskhArabic-Regular.ttf", "اللغة العربية جميلة جدا، وهي لغة القرآن الكريم والشعر العربي"),
    new("devanagari", "/usr/share/fonts/truetype/noto/NotoSansDevanagari-Regular.ttf", "हिन्दी भाषा में संयुक्ताक्षर जैसे क्ष त्र ज्ञ और श्र बनते हैं"),
    new("thai", "/usr/share/fonts/truetype/noto/NotoSansThai-Regular.ttf", "ภาษาไทยเป็นภาษาที่มีวรรณยุกต์และสระที่ซับซ้อน"),
    // 52 ChainContextFormat2 subtables: the class caches' workload.
    // A variable instance: advances and GPOS deltas through the variation caches.
    new("roboto-var", Path.Combine(repo, ".references", "harfbuzz", "test", "subset", "data", "fonts", "Roboto-Variable.ttf"),
        "The quick brown fox jumps over the lazy dog. Typography matters: kerning, ligatures (fi, fl) and marks like é, ñ, ü.", "wght=700"),
    // AAT (morx) state machines.
    new("aat-tamil", Path.Combine(repo, ".references", "harfbuzz", "test", "shape", "data", "in-house", "fonts", "e6185e88b04432fbf373594d5971686bb7dd698d.ttf"),
        "கணினி தமிழ் மொழி வணக்கம் உலகம் க்ஷ ஸ்ரீ கொ கோ கௌ"),
    new("nastaliq", "/usr/share/fonts/truetype/noto/NotoNastaliqUrdu-Regular.ttf", "اردو زبان کی خوبصورتی اس کے رسم الخط میں ہے، جو نستعلیق کہلاتا ہے"),
];

string? filter = args.Length > 0 ? args[0] : null;
Console.WriteLine($"HarfBuzz.Net (managed) vs native HarfBuzz (HarfBuzzSharp), .NET {Environment.Version}, {Environment.ProcessorCount} cores");
Console.WriteLine($"{"workload",-18} {"chars",5} {"managed µs",11} {"native µs",10} {"ratio",6}");
foreach (Workload w in workloads)
{
    if (!File.Exists(w.FontPath) || (filter is not null && !w.Name.Contains(filter, StringComparison.Ordinal)))
    {
        continue;
    }
    byte[] data = File.ReadAllBytes(w.FontPath);
    var face = new HarfBuzz.Face(data);
    var font = new HarfBuzz.Font(face);
    if (w.Variation is not null && HarfBuzz.Variation.TryParse(w.Variation, out HarfBuzz.Variation variation))
    {
        font.SetVariations([variation]);
    }
    var buffer = new HarfBuzz.Buffer();
    void Managed()
    {
        buffer.ClearContents();
        buffer.AddUtf16(w.Text);
        buffer.GuessSegmentProperties();
        HarfBuzz.Shaper.Shape(font, buffer);
    }

    using var blob = Hbs.Blob.FromFile(w.FontPath);
    using var nface = new Hbs.Face(blob, 0);
    using var nfont = new Hbs.Font(nface);
    if (w.Variation is not null)
    {
        string[] kv = w.Variation.Split('=');
        nfont.SetVariations([new Hbs.Variation { Tag = Hbs.Tag.Parse(kv[0]), Value = float.Parse(kv[1], CultureInfo.InvariantCulture) }]);
    }
    using var nbuffer = new Hbs.Buffer();
    Hbs.Feature[] none = [];
    void Native()
    {
        nbuffer.ClearContents();
        nbuffer.AddUtf16(w.Text);
        nbuffer.GuessSegmentProperties();
        nfont.Shape(nbuffer, none);
    }

    double m = Measure(Managed);
    double n = managedOnly ? double.NaN : Measure(Native);
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{w.Name,-18} {w.Text.Length,5} {m,11:F2} {n,10:F2} {m / n,6:F2}"));
}

// Median of 15 rounds of ~50 ms each, after warm-up (long enough for tiered PGO to settle);
// microseconds per call.
static double Measure(Action action)
{
    var sw = Stopwatch.StartNew();
    while (sw.ElapsedMilliseconds < 1000)
    {
        action();
    }
    int perRound = 1;
    for (sw.Restart(); sw.ElapsedMilliseconds < 50; perRound *= 2)
    {
        for (int i = 0; i < perRound; i++)
        {
            action();
        }
    }
    var rounds = new double[15];
    for (int r = 0; r < rounds.Length; r++)
    {
        sw.Restart();
        for (int i = 0; i < perRound; i++)
        {
            action();
        }
        rounds[r] = sw.Elapsed.TotalMicroseconds / perRound;
    }
    Array.Sort(rounds);
    return rounds[rounds.Length / 2];
}

static string FindRepo()
{
    for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
    {
        if (File.Exists(Path.Combine(dir, "HarfBuzz.slnx")))
        {
            return dir;
        }
    }
    throw new InvalidOperationException("Run from inside the repository.");
}

internal sealed record Workload(string Name, string FontPath, string Text, string? Variation = null);
