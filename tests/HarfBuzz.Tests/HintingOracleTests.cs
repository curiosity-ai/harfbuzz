using System.Globalization;
using System.Text;
using HarfBuzz.Raster.Hinting;

namespace HarfBuzz.Tests;

/// <summary>
/// Compares <see cref="GlyphHinter"/> with swash 0.2.10 / skrifa 0.40.0, which GPUI uses on Linux: the
/// fixtures in <c>Hinting/</c> hold the hinted outlines swash produces (verbs and points), written by
/// <c>scripts/hinting-oracle/generate.sh</c>. Every point must match exactly.
/// </summary>
public sealed class HintingOracleTests
{
    public static TheoryData<string> Fixtures()
    {
        var data = new TheoryData<string>();
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Hinting"), "*.txt").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(file));
        }
        return data;
    }

    internal static string RepositoryRoot
    {
        get
        {
            string? dir = AppContext.BaseDirectory;
            while (dir is not null && !File.Exists(Path.Combine(dir, "HarfBuzz.slnx")))
            {
                dir = Path.GetDirectoryName(dir);
            }
            return dir ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void OutlinesMatchSwash(string fixture) => Compare(Path.Combine(AppContext.BaseDirectory, "Hinting", fixture + ".txt"));

    /// <summary>
    /// By-hand sweeps: set <c>HINTING_SWEEP_DIR</c> to a directory of oracle outputs in the fixture format (for
    /// example every glyph of a font: <c>hinting-oracle font 0 13 0-999</c>; font paths may be absolute).
    /// </summary>
    [Fact]
    public void SweepMatchesSwash()
    {
        string? dir = Environment.GetEnvironmentVariable("HINTING_SWEEP_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            Assert.Skip("HINTING_SWEEP_DIR is not set");
        }
        var failures = new StringBuilder();
        foreach (string file in Directory.GetFiles(dir, "*.txt").Order(StringComparer.Ordinal))
        {
            try
            {
                Compare(file);
            }
            catch (Exception e) when (e is not Xunit.Sdk.SkipException)
            {
                failures.Append(Path.GetFileName(file)).Append(": ").Append(e.Message).Append('\n');
            }
        }
        Assert.True(failures.Length == 0, failures.ToString());
    }

    private static void Compare(string fixturePath)
    {
        string[] lines = File.ReadAllLines(fixturePath);
        FontFace? face = null;
        float size = 0;
        var hinter = new GlyphHinter();
        var actual = new StringBuilder();
        int glyphs = 0, mismatches = 0;
        var report = new StringBuilder();
        foreach (string line in lines)
        {
            if (line.StartsWith('#') || line.Length == 0)
            {
                continue;
            }
            string[] fields = line.Split(' ');
            switch (fields[0])
            {
                case "font":
                    string path = Path.Combine(RepositoryRoot, fields[1]);
                    if (!File.Exists(path))
                    {
                        Assert.Skip($"{fields[1]} is not available");
                    }
                    face = FontFace.Load(File.ReadAllBytes(path), int.Parse(fields[2], CultureInfo.InvariantCulture));
                    break;
                case "size":
                    size = float.Parse(fields[1], CultureInfo.InvariantCulture);
                    break;
                case "g":
                    Assert.NotNull(face);
                    glyphs++;
                    actual.Clear();
                    actual.Append("g ").Append(fields[1]);
                    var glyph = new GlyphId(ushort.Parse(fields[1], CultureInfo.InvariantCulture));
                    if (!hinter.TryGetOutline(face, glyph, size, out HintedOutline outline))
                    {
                        actual.Append(" none");
                    }
                    else
                    {
                        Format(outline, actual);
                    }
                    if (!SameOutline(line, actual.ToString()) && mismatches++ < 5)
                    {
                        report.Append($"size {size} glyph {fields[1]}:\n  swash: {Truncate(line)}\n  ours:  {Truncate(actual.ToString())}\n");
                    }
                    break;
            }
        }
        Assert.True(glyphs > 0);
        Assert.True(mismatches == 0, $"{mismatches} of {glyphs} outlines differ from swash:\n{report}");
    }

    private static string Truncate(string s) => s.Length > 400 ? s[..400] + "…" : s;

    /// <summary>Writes the outline like the oracle: verbs, coordinates in 1/64 pixel when exact, otherwise in pixels.</summary>
    internal static void Format(HintedOutline outline, StringBuilder sb)
    {
        ReadOnlySpan<float> c = outline.Coordinates;
        int p = 0;
        foreach (OutlineVerb verb in outline.Verbs)
        {
            (string name, int n) = verb switch
            {
                OutlineVerb.MoveTo => (" M", 1),
                OutlineVerb.LineTo => (" L", 1),
                OutlineVerb.QuadTo => (" Q", 2),
                OutlineVerb.CurveTo => (" C", 3),
                OutlineVerb.Close => (" Z", 0),
            };
            sb.Append(name);
            for (int i = 0; i < 2 * n; i++)
            {
                sb.Append(' ').Append(FormatCoordinate(c[p++]));
            }
        }
    }

    private static string FormatCoordinate(float v)
    {
        double s = (double)v * 64;
        if (s == Math.Floor(s))
        {
            return ((long)s).ToString(CultureInfo.InvariantCulture);
        }
        string r = v.ToString("R", CultureInfo.InvariantCulture);
        return r.Contains('.') || r.Contains('E') ? r : r + ".0";
    }

    /// <summary>Compares token by token; decimal coordinates are compared as parsed floats (shortest round-trip forms differ between Rust and .NET).</summary>
    private static bool SameOutline(string expected, string actual)
    {
        string[] e = expected.Split(' ');
        string[] a = actual.Split(' ');
        if (e.Length != a.Length)
        {
            return false;
        }
        for (int i = 0; i < e.Length; i++)
        {
            if (e[i] == a[i])
            {
                continue;
            }
            bool eDecimal = e[i].Contains('.') || e[i].Contains('e');
            bool aDecimal = a[i].Contains('.') || a[i].Contains('E');
            if (eDecimal != aDecimal
                || !float.TryParse(e[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float ef)
                || !float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float af)
                || ef != af)
            {
                return false;
            }
        }
        return true;
    }
}
