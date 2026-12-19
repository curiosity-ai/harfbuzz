using System.Globalization;
using System.Text;

namespace HarfBuzz.NativeTests;

/// <summary>
/// Compares the managed port with native HarfBuzz (HarfBuzzSharp) over the font corpus: cmap,
/// glyph metrics, outlines and seeded random shaping. Every mismatch is written to
/// <c>TestResults/native-*.txt</c> with a minimal reproducer in <c>.tests</c> form
/// (<c>font;options;unicodes;native-output</c>). Fonts with AAT tables are reported separately
/// (not implemented yet) and do not count. <c>HB_NATIVE_SEED</c> and <c>HB_NATIVE_ITERATIONS</c>
/// select the random strings; the run is deterministic for a given seed.
/// </summary>
public sealed partial class DifferentialTests
{
    // Maximum number of bundled and upstream test fonts allowed to mismatch (AAT fonts and the
    // machine's system fonts are reported but not counted); lower these as gaps close (TODO.md).
    private const int CmapBaseline = 3;
    private const int MetricsBaseline = 62;
    private const int OutlineBaseline = 82;
    private const int ShapingBaseline = 240;

    private static readonly uint[] Spice =
        [0x0020, 0x00A0, 0x00AD, 0x034F, 0x200B, 0x200C, 0x200D, 0x2060, 0x25CC, 0x0301, 0x0640, 0xFE0F, 0xFE00, 0x0308, 0x093C, 0x0651];

    private static readonly string[] RandomFeatures =
        ["-liga", "-kern", "smcp", "onum", "ss01", "-calt", "dlig", "frac", "salt", "aalt", "-mark", "-mkmk", "case", "zero", "tnum", "init[0]", "liga[1:3]"];

    private static readonly string[] RandomLanguages = ["en", "tr", "ro", "sr", "ur", "fa", "mr", "ne", "sa", "zh", "ja", "ko", "vi", "pl", "nl"];

    private static int Seed => int.TryParse(Environment.GetEnvironmentVariable("HB_NATIVE_SEED"), CultureInfo.InvariantCulture, out int s) ? s : 1;

    private static int Iterations =>
        int.TryParse(Environment.GetEnvironmentVariable("HB_NATIVE_ITERATIONS"), CultureInfo.InvariantCulture, out int n) ? n : 40;

    [Fact]
    public void NativeLibraryLoads() => Assert.False(string.IsNullOrEmpty(NativeFont.Version));

    [Fact]
    public void Cmap() => RunPerFont("cmap", CmapBaseline, (font, managed, native, report) =>
    {
        foreach (uint u in CodepointsToProbe())
        {
            bool m = managed.Font.TryGetNominalGlyph(u, out uint mg);
            bool n = native.TryGetNominalGlyph(u, out uint ng);
            if (m != n || (m && mg != ng))
            {
                report($"U+{u:X4}: native {(n ? ng.ToString(CultureInfo.InvariantCulture) : "none")}, managed {(m ? mg.ToString(CultureInfo.InvariantCulture) : "none")}");
                return;
            }
        }
    });

    [Fact]
    public void GlyphMetrics() => RunPerFont("metrics", MetricsBaseline, (font, managed, native, report) =>
    {
        if (managed.Font.TryGetHExtents(out FontExtents me) != native.TryGetHExtents(out FontExtents ne) || me != ne)
        {
            report($"font h extents: native {ne}, managed {me}");
            return;
        }
        foreach (uint g in GlyphsToProbe(native.GlyphCount))
        {
            string? diff = null;
            if (managed.Font.GetGlyphHAdvance(g) is int ma && native.HAdvance(g) is int na && ma != na)
            {
                diff = $"h advance {na} vs {ma}";
            }
            else if (managed.Font.GetGlyphVAdvance(g) is int mv && native.VAdvance(g) is int nv && mv != nv)
            {
                diff = $"v advance {nv} vs {mv}";
            }
            else if (managed.Font.TryGetGlyphHOrigin(g, out int mhx, out int mhy) != native.TryGetHOrigin(g, out int nhx, out int nhy) || (mhx, mhy) != (nhx, nhy))
            {
                diff = $"h origin ({nhx},{nhy}) vs ({mhx},{mhy})";
            }
            else if (managed.Font.TryGetGlyphVOrigin(g, out int mvx, out int mvy) != native.TryGetVOrigin(g, out int nvx, out int nvy) || (mvx, mvy) != (nvx, nvy))
            {
                diff = $"v origin ({nvx},{nvy}) vs ({mvx},{mvy})";
            }
            else if (managed.Font.TryGetGlyphExtents(g, out GlyphExtents mx) is var mok && native.TryGetExtents(g, out GlyphExtents nx) is var nok && (mok != nok || mx != nx))
            {
                diff = $"extents {(nok ? nx : "none")} vs {(mok ? mx : "none")}";
            }
            if (diff is not null)
            {
                report($"glyph {g}: {diff} (native vs managed)");
                return;
            }
        }
    });

    [Fact]
    public void Outlines() => RunPerFont("outlines", OutlineBaseline, (font, managed, native, report) =>
    {
        bool cff = managed.Face.HasTable(Tag.Create("CFF ")) || managed.Face.HasTable(Tag.Create("CFF2"));
        if (!managed.Face.HasTable(Tag.Create("glyf")) && !cff)
        {
            return;
        }
        float tolerance = cff ? 0.05f : 0.001f;
        foreach (uint g in GlyphsToProbe(native.GlyphCount))
        {
            List<PathOp>? m = managed.Draw(g);
            if (m is null)
            {
                return;
            }
            var mc = PathNormalizer.Contours(m);
            var nc = PathNormalizer.Contours(native.Draw(g));
            string? diff = ComparePaths(nc, mc, tolerance);
            if (diff is not null)
            {
                report($"glyph {g}: {diff}");
                return;
            }
        }
    });

    [Fact]
    public void ShapingFuzz() => RunPerFont("shaping", ShapingBaseline, (font, managed, native, report) =>
    {
        uint[] alphabet = CodepointsToProbe().Where(u => native.TryGetNominalGlyph(u, out _)).ToArray();
        if (alphabet.Length == 0)
        {
            return;
        }
        // Not HashCode.Combine: it is seeded randomly per process, which made every run shape
        // different strings (and match a different number of fonts).
        var rng = new Random(unchecked((Seed * 1_000_003) + StableHash(font.Name)));
        for (int iteration = 0; iteration < Iterations; iteration++)
        {
            ShapeRequest request = RandomRequest(rng, alphabet);
            // A mismatch is confirmed, and minimized, on a fresh native font: native 15.0's
            // v-origin cache makes a long-lived font's results depend on earlier calls, and the
            // reproducer must hold for a fresh hb-shape run.
            if (!Matches(managed, native, request, out _, out _) && !Matches(managed, font, request, out _, out _))
            {
                ShapeRequest minimal = Minimize(managed, font, request);
                Matches(managed, font, minimal, out ShapedGlyph[] n, out ShapedGlyph[] m);
                report($"{font.Path};{minimal.Options};{minimal.Unicodes};{Serialize(n)}\n    managed: {Serialize(m)}\n    seed {Seed}, iteration {iteration}");
                return;
            }
        }
    });

    private static ShapeRequest RandomRequest(Random rng, uint[] alphabet)
    {
        int length = rng.Next(1, 13);
        var cps = new uint[length];
        uint anchor = alphabet[rng.Next(alphabet.Length)];
        uint[] near = alphabet.Where(u => u >= anchor - Math.Min(anchor, 0x80) && u <= anchor + 0x80).ToArray();
        for (int i = 0; i < length; i++)
        {
            double r = rng.NextDouble();
            cps[i] = r < 0.1 ? Spice[rng.Next(Spice.Length)] : r < 0.75 ? near[rng.Next(near.Length)] : alphabet[rng.Next(alphabet.Length)];
        }
        Direction direction = rng.Next(10) switch
        {
            0 => Direction.TopToBottom,
            1 => Direction.RightToLeft,
            2 => Direction.LeftToRight,
            _ => Direction.Invalid,
        };
        string? language = rng.Next(4) == 0 ? RandomLanguages[rng.Next(RandomLanguages.Length)] : "en";
        var level = rng.Next(6) switch
        {
            0 => ClusterLevel.MonotoneCharacters,
            1 => ClusterLevel.Characters,
            2 => ClusterLevel.Graphemes,
            _ => ClusterLevel.MonotoneGraphemes,
        };
        string[] features = rng.Next(4) == 0 ? [RandomFeatures[rng.Next(RandomFeatures.Length)]] : [];
        return new ShapeRequest(cps, direction, language, level, features);
    }

    /// <summary>Compares with a native font opened just for this request.</summary>
    private static bool Matches(ManagedFont managed, CorpusFont font, ShapeRequest request, out ShapedGlyph[] n, out ShapedGlyph[] m)
    {
        var fresh = new NativeFont(font.Data, font.Index);
        try
        {
            return Matches(managed, fresh, request, out n, out m);
        }
        finally
        {
            fresh.Dispose();
        }
    }

    private static bool Matches(ManagedFont managed, NativeFont native, ShapeRequest request, out ShapedGlyph[] n, out ShapedGlyph[] m)
    {
        if (Environment.GetEnvironmentVariable("HB_NATIVE_VERBOSE") == "2")
        {
            Console.Error.WriteLine($"  {request.Options};{request.Unicodes}");
        }
        n = native.Shape(request);
        try
        {
            m = managed.Shape(request);
        }
        catch (Exception e)
        {
            m = [new ShapedGlyph(uint.MaxValue, 0, 0, 0, 0, 0, 0)];
            _ = e;
            return false;
        }
        return n.AsSpan().SequenceEqual(m);
    }

    /// <summary>Greedily drops characters, then options, while the engines still disagree.</summary>
    private static ShapeRequest Minimize(ManagedFont managed, CorpusFont native, ShapeRequest request)
    {
        bool changed = true;
        while (changed && request.Codepoints.Length > 1)
        {
            changed = false;
            for (int i = 0; i < request.Codepoints.Length; i++)
            {
                uint[] shorter = [.. request.Codepoints[..i], .. request.Codepoints[(i + 1)..]];
                if (!Matches(managed, native, request.WithCodepoints(shorter), out _, out _))
                {
                    request = request.WithCodepoints(shorter);
                    changed = true;
                    break;
                }
            }
        }
        ShapeRequest[] simpler =
        [
            request with { Features = [] },
            request with { ClusterLevel = ClusterLevel.MonotoneGraphemes },
            request with { Language = "en" },
            request with { Direction = Direction.Invalid },
        ];
        foreach (ShapeRequest s in simpler)
        {
            if (s != request && !Matches(managed, native, s, out _, out _))
            {
                request = s;
            }
        }
        return request;
    }

    private static string Serialize(ShapedGlyph[] glyphs)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < glyphs.Length; i++)
        {
            ShapedGlyph g = glyphs[i];
            if (i > 0)
            {
                sb.Append('|');
            }
            sb.Append(CultureInfo.InvariantCulture, $"{g.Glyph}={g.Cluster}");
            if (g.XOffset != 0 || g.YOffset != 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $"@{g.XOffset},{g.YOffset}");
            }
            sb.Append(CultureInfo.InvariantCulture, $"+{g.XAdvance}");
            if (g.YAdvance != 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $",{g.YAdvance}");
            }
            if (g.Flags != 0)
            {
                sb.Append(CultureInfo.InvariantCulture, $"#{g.Flags:X}");
            }
        }
        return sb.Append(']').ToString();
    }

    private static string? ComparePaths(List<List<PathOp>> native, List<List<PathOp>> managed, float tolerance)
    {
        if (native.Count != managed.Count)
        {
            return $"{native.Count} contours natively, {managed.Count} managed";
        }
        for (int c = 0; c < native.Count; c++)
        {
            List<PathOp> n = native[c], m = managed[c];
            int count = Math.Min(n.Count, m.Count);
            for (int i = 0; i < count; i++)
            {
                if (!n[i].Near(m[i], tolerance))
                {
                    return $"contour {c} op {i}: native {n[i]}, managed {m[i]}";
                }
            }
            if (n.Count != m.Count)
            {
                return $"contour {c}: {n.Count} ops natively, {m.Count} managed";
            }
        }
        return null;
    }

    private static IEnumerable<uint> CodepointsToProbe()
    {
        for (uint u = 0; u <= 0x1FFFF; u++)
        {
            yield return u;
        }
        for (uint u = 0xE0000; u <= 0xE01EF; u++)
        {
            yield return u;
        }
    }

    private static IEnumerable<uint> GlyphsToProbe(int glyphCount)
    {
        // Every glyph of small fonts; an even sample of large ones; one past the end.
        int step = Math.Max(1, glyphCount / 1500);
        for (int g = 0; g < glyphCount; g += step)
        {
            yield return (uint)g;
        }
        yield return (uint)glyphCount;
    }

    private static int StableHash(string s)
    {
        int h = 17;
        foreach (char c in s)
        {
            h = unchecked((h * 31) + c);
        }
        return h;
    }

    private delegate void FontCheck(CorpusFont font, ManagedFont managed, NativeFont native, Action<string> report);

    private static void RunPerFont(string name, int baseline, FontCheck check)
    {
        var failures = new List<string>();
        var aatFailures = new List<string>();
        var nativeHangs = new List<string>();
        var systemFailures = new List<string>();
        int fonts = 0;
        foreach (CorpusFont font in FontCorpus.All)
        {
            ManagedFont managed;
            NativeFont native;
            try
            {
                managed = new ManagedFont(font.Data, font.Index);
            }
            catch (Exception e)
            {
                failures.Add($"{font.Path}#{font.Index} [{font.Group}]: managed face failed to load: {e.GetType().Name}: {e.Message}");
                continue;
            }
            if (Environment.GetEnvironmentVariable("HB_NATIVE_VERBOSE") == "1")
            {
                Console.Error.WriteLine($"{name}: {font.Path}#{font.Index}");
            }
            using (native = new NativeFont(font.Data, font.Index))
            {
                fonts++;
                bool aat = font.HasAat(managed.Face);
                string? failure = null;
                try
                {
                    check(font, managed, native, message => failure ??= message);
                }
                catch (NativeTimeoutException e)
                {
                    nativeHangs.Add($"{font.Path}#{font.Index} [{font.Group}]: {e.Message}");
                    continue;
                }
                catch (Exception e)
                {
                    failure = $"managed threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}";
                }
                if (failure is not null)
                {
                    (aat ? aatFailures : font.Group == "system" ? systemFailures : failures).Add($"{font.Path}#{font.Index} [{font.Group}]: {failure}");
                }
            }
            font.Unload();
        }
        string summary = $"{name}: {fonts - failures.Count - aatFailures.Count - systemFailures.Count - nativeHangs.Count}/{fonts} fonts match native HarfBuzz {NativeFont.Version}; " +
            $"{failures.Count} mismatch, {systemFailures.Count} system fonts and {aatFailures.Count} AAT fonts mismatch (not counted), {nativeHangs.Count} native timeouts; " +
            $"seed {Seed}, {Iterations} iterations";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, $"native-{name}.txt"), [summary, "", .. failures, "", "# System fonts", .. systemFailures, "", "# AAT fonts", .. aatFailures, "", "# Native timeouts", .. nativeHangs]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count <= baseline, summary + "\n" + string.Join('\n', failures.Take(20)));
    }
}
