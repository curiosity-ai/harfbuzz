using System.Globalization;
using System.Text;
using HarfBuzz.Raster.Hinting;

namespace HarfBuzz.Tests;

/// <summary>
/// Compares <see cref="GlyphHinter"/> with swash 0.2.10 / skrifa 0.40.0, which GPUI uses on Linux: the
/// fixtures in <c>Hinting/</c> hold the hinted outlines swash produces (verbs and points), written by
/// <c>scripts/hinting-oracle/generate.sh</c>. The <c>freetype-*</c> fixtures hold FreeType's own outlines and advances
/// for the other <see cref="HintingMode"/>s. Every point must match exactly.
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

    [Fact]
    public void ModeChangesDropCachedOutlines()
    {
        var face = FontFace.Load(File.ReadAllBytes(Path.Combine(RepositoryRoot, "tests/HarfBuzz.Tests/Fonts/ibm-plex-sans/IBMPlexSans-Regular.ttf")));
        var glyph = face.GetGlyphIndex('a');
        var hinter = new GlyphHinter();
        Assert.Equal(HintingMode.Subpixel, hinter.Mode);
        string subpixel = Outline(HintingMode.Subpixel), light = Outline(HintingMode.Light), mono = Outline(HintingMode.Mono);
        Assert.Equal(3, new HashSet<string> { subpixel, light, mono }.Count);
        Assert.Equal(subpixel, Outline(HintingMode.Subpixel));
        Assert.Equal(mono, Outline(HintingMode.Mono));

        string Outline(HintingMode mode)
        {
            hinter.Mode = mode;
            Assert.True(hinter.TryGetOutline(face, glyph, 13, out HintedOutline outline));
            var sb = new StringBuilder();
            Format(outline, sb);
            return sb.ToString();
        }
    }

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
        FontFace? face = null, baseFace = null;
        float size = 0;
        var hinter = new GlyphHinter();
        using var colorRasterizer = new HarfBuzz.Raster.ColorGlyphRasterizer();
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
                    face = baseFace = FontFace.Load(File.ReadAllBytes(path), int.Parse(fields[2], CultureInfo.InvariantCulture));
                    break;
                case "var":
                    // Design-space settings, drawn like GPUI draws a variable face (WithVariations).
                    Assert.NotNull(baseFace);
                    face = baseFace.WithVariations(fields[1].Split(',').Select(ParseVariation).ToArray());
                    break;
                case "coords":
                    // swash's normalized coordinates for the settings.
                    Assert.NotNull(face);
                    Assert.Equal(fields[1], string.Join(",", GlyphHinter.NormalizedCoords(face)));
                    break;
                case "size":
                    size = float.Parse(fields[1], CultureInfo.InvariantCulture);
                    break;
                case "shaping":
                    // An oracle built with skrifa's autohint_shaping feature (scripts/hinting-oracle/generate.sh --shaping).
                    hinter.AutohintShaping = AutohintShaping.BestEffort;
                    break;
                case "mode":
                    // FreeType's outlines for a load target (scripts/hinting-oracle/freetype.c).
                    hinter.Mode = Enum.Parse<HintingMode>(fields[1], ignoreCase: true);
                    break;
                case "a":
                    {
                        // The hinted advance of a TrueType outline, in 1/64 pixel.
                        Assert.NotNull(face);
                        glyphs++;
                        int advance = hinter.TryGetOutline(face, new GlyphId(ushort.Parse(fields[1], CultureInfo.InvariantCulture)), size, out HintedOutline hinted) ? hinted.Advance : -1;
                        if (advance != int.Parse(fields[2], CultureInfo.InvariantCulture) && mismatches++ < 5)
                        {
                            report.Append($"size {size} advance of glyph {fields[1]}:\n  expected: {fields[2]}\n  ours:     {advance}\n");
                        }
                    }
                    break;
                case "c":
                    {
                        // COLRv0 layers as swash's scale_color_outline gives them with hint(true): every point must match.
                        Assert.NotNull(face);
                        glyphs++;
                        actual.Clear();
                        actual.Append("c ").Append(fields[1]);
                        var layers = HarfBuzz.Raster.ColorGlyphRasterizer.V0Layers(face, new GlyphId(ushort.Parse(fields[1], CultureInfo.InvariantCulture)));
                        bool ok = layers is not null;
                        foreach (var (layerGlyph, colorIndex) in layers ?? [])
                        {
                            actual.Append(" l ").Append(colorIndex);
                            if (!hinter.TryGetOutline(face, new GlyphId(layerGlyph), size, out HintedOutline layerOutline))
                            {
                                ok = false;
                                break;
                            }
                            Format(layerOutline, actual);
                        }
                        if (!ok)
                        {
                            actual.Clear().Append("c ").Append(fields[1]).Append(" none");
                        }
                        if (!SameOutline(line, actual.ToString()) && mismatches++ < 5)
                        {
                            report.Append($"size {size} color glyph {fields[1]}:\n  expected: {Truncate(line)}\n  ours:     {Truncate(actual.ToString())}\n");
                        }
                    }
                    break;
                case "ci":
                    {
                        // The color image swash's Source::ColorOutline renders with hint(true): the placement must match;
                        // pixels within the difference between our coverage rasterizer and zeno's.
                        Assert.NotNull(face);
                        glyphs++;
                        string ours = ColorImage(colorRasterizer, face, ushort.Parse(fields[1], CultureInfo.InvariantCulture), size);
                        if (!SameImage(line, ours) && mismatches++ < 5)
                        {
                            report.Append($"size {size} color glyph {fields[1]}:\n  expected: {Truncate(line)}\n  ours:     {Truncate(ours)}\n");
                        }
                    }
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
                        report.Append($"size {size} glyph {fields[1]}:\n  expected: {Truncate(line)}\n  ours:     {Truncate(actual.ToString())}\n");
                    }
                    break;
            }
        }
        Assert.True(glyphs > 0);
        Assert.True(mismatches == 0, $"{mismatches} of {glyphs} outlines or images differ from the oracle:\n{report}");
    }

    /// <summary>Formats our hinted color image like the oracle's <c>ci</c> lines (swash's gray 128 foreground, RGBA).</summary>
    private static string ColorImage(HarfBuzz.Raster.ColorGlyphRasterizer rasterizer, FontFace face, ushort glyph, float size)
    {
        var id = new GlyphId(glyph);
        var bounds = rasterizer.GetRasterBounds(face, id, size, System.Numerics.Vector2.Zero, GlyphHinting.Smooth);
        var sb = new StringBuilder("ci ").Append(glyph);
        if (bounds.IsEmpty)
        {
            return sb.Append(" none").ToString();
        }
        byte[] bgra = new byte[bounds.Width * bounds.Height * 4];
        if (!rasterizer.Rasterize(face, id, size, System.Numerics.Vector2.Zero, GlyphHinting.Smooth, bounds, bgra, bounds.Width * 4, 0, Color.FromRgba(128, 128, 128, 255)))
        {
            return sb.Append(" none").ToString();
        }
        sb.Append(CultureInfo.InvariantCulture, $" {bounds.X} {-bounds.Y} {bounds.Width} {bounds.Height} ");
        for (int i = 0; i < bgra.Length; i += 4)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{bgra[i + 2]:x2}{bgra[i + 1]:x2}{bgra[i]:x2}{bgra[i + 3]:x2}");
        }
        return sb.ToString();
    }

    /// <summary>Maximum per-channel difference between our coverage masks and zeno's (antialiasing, not hinting; GPUI's parity threshold).</summary>
    private const int CoverageTolerance = 32;

    private static bool SameImage(string expected, string actual)
    {
        if (expected == actual)
        {
            return true;
        }
        // swash's empty image (layers without points) draws nothing in GPUI, as empty bounds do.
        if (actual.EndsWith(" none", StringComparison.Ordinal) && expected.EndsWith(" 0 0 0 0 ", StringComparison.Ordinal))
        {
            return true;
        }
        string[] e = expected.Split(' '), a = actual.Split(' ');
        if (e.Length != a.Length || e.Length < 3)
        {
            return false;
        }
        for (int i = 0; i < e.Length - 1; i++)
        {
            if (e[i] != a[i])
            {
                return false;
            }
        }
        string eh = e[^1], ah = a[^1];
        if (eh.Length != ah.Length)
        {
            return false;
        }
        for (int i = 0; i < eh.Length; i += 2)
        {
            int x = Convert.ToInt32(eh.Substring(i, 2), 16), y = Convert.ToInt32(ah.Substring(i, 2), 16);
            if (Math.Abs(x - y) > CoverageTolerance)
            {
                return false;
            }
        }
        return true;
    }

    private static Variation ParseVariation(string setting)
    {
        string[] kv = setting.Split('=');
        return new Variation(Tag.Create(kv[0]), float.Parse(kv[1], CultureInfo.InvariantCulture));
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
