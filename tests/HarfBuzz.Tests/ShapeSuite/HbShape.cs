// Port of the parts of util/hb-shape (shape-options.hh, font-options.hh, text-options.hh,
// shape-format.hh) and test/shape/run-tests.py that the .tests files exercise.
using System.Globalization;
using System.Text;

namespace HarfBuzz.Tests.ShapeSuite;

/// <summary>One line of a <c>.tests</c> file.</summary>
public sealed record ShapeTestCase(string File, int Line, string FontPath, string Options, string Unicodes, string Expected)
{
    public override string ToString() => $"{Path.GetFileName(File)}:{Line}";
}

/// <summary>Reads <c>.tests</c> files like <c>run-tests.py</c>.</summary>
public static class ShapeTestFiles
{
    public static string ReferenceRoot
    {
        get
        {
            // HB_SHAPE_DATA points at another copy of test/shape/data (e.g. the fonts converted to the
            // beyond-64k tables by fontTools' ttLib.beyond64k, for differential runs against native).
            if (Environment.GetEnvironmentVariable("HB_SHAPE_DATA") is { Length: > 0 } custom)
            {
                return custom;
            }
            string? dir = AppContext.BaseDirectory;
            while (dir is not null)
            {
                string candidate = Path.Combine(dir, ".references", "harfbuzz", "test", "shape", "data");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = Path.GetDirectoryName(dir);
            }
            throw new DirectoryNotFoundException("test/shape/data not found above " + AppContext.BaseDirectory);
        }
    }

    /// <summary>The files a suite's meson.build enables (lists named <c>disabled_*</c> are left out).</summary>
    public static IEnumerable<string> SuiteFiles(string suite)
    {
        string dir = Path.Combine(ReferenceRoot, suite);
        string meson = File.ReadAllText(Path.Combine(dir, "meson.build"));
        var enabled = new SortedSet<string>(StringComparer.Ordinal);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(meson, @"(\w+)\s*=\s*\[(.*?)\]", System.Text.RegularExpressions.RegexOptions.Singleline))
        {
            if (m.Groups[1].Value.StartsWith("disabled", StringComparison.Ordinal))
            {
                continue;
            }
            foreach (System.Text.RegularExpressions.Match f in System.Text.RegularExpressions.Regex.Matches(m.Groups[2].Value, @"'([^']+\.tests)'"))
            {
                enabled.Add(f.Groups[1].Value);
            }
        }
        foreach (string name in enabled)
        {
            string file = Path.Combine(dir, "tests", name);
            if (File.Exists(file))
            {
                yield return file;
            }
        }
    }

    /// <summary>Parses a file; disabled (#) lines and unsupported backends are skipped and counted.</summary>
    public static List<ShapeTestCase> Parse(string file, ref int skipped)
    {
        var cases = new List<ShapeTestCase>();
        bool fontFuncsOt = true;
        bool shaperOt = true, faceLoaderOt = true;
        string[] lines = File.ReadAllLines(file, Encoding.UTF8);
        for (int n = 0; n < lines.Length; n++)
        {
            string line = lines[n];
            if (line.StartsWith('#'))
            {
                continue;
            }
            if (line.StartsWith('@'))
            {
                string directive = line.Split('#')[0].Trim()[1..];
                if (directive.StartsWith("font-funcs", StringComparison.Ordinal))
                {
                    string[] kv = directive.Split('=');
                    string[] values = kv[1].Trim().Split(',');
                    fontFuncsOt = kv[0].EndsWith('-') ? !values.Contains("ot") : values.Contains("ot");
                }
                else if (directive.StartsWith("shaper", StringComparison.Ordinal) || directive.StartsWith("face-loader", StringComparison.Ordinal))
                {
                    // We only have the "ot" shaper and face loader (and "fallback", which the suites
                    // never select by directive). run-tests.py intersects the list with the supported
                    // backends and runs nothing when the intersection is empty.
                    string[] kv = directive.Split('=');
                    string[] values = [.. kv[1].Split(',').Select(v => v.Trim())];
                    bool ot = kv[0].EndsWith('-') ? !values.Contains("ot") : values.Contains("ot");
                    if (directive.StartsWith("shaper", StringComparison.Ordinal))
                    {
                        shaperOt = ot;
                    }
                    else
                    {
                        faceLoaderOt = ot;
                    }
                }
                continue;
            }
            if (line.Trim().Length == 0)
            {
                continue;
            }
            string[] parts = line.Split(';');
            if (parts.Length != 4)
            {
                continue;
            }
            string fontFile = parts[0];
            if (fontFile.StartsWith('/') || fontFile.StartsWith("\"/", StringComparison.Ordinal))
            {
                // System fonts with a hash; not available here.
                skipped++;
                continue;
            }
            string options = parts[1];
            if (!fontFuncsOt || !shaperOt || !faceLoaderOt || HasUnsupportedBackend(options))
            {
                skipped++;
                continue;
            }
            string fontPath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, fontFile));
            cases.Add(new ShapeTestCase(file, n + 1, fontPath, options, parts[2], parts[3]));
        }
        return cases;
    }

    private static bool HasUnsupportedBackend(string options)
    {
        foreach (string o in options.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string what in (string[])["--font-funcs", "--face-loader", "--shaper"])
            {
                if (o.StartsWith(what, StringComparison.Ordinal))
                {
                    int eq = o.IndexOf('=', StringComparison.Ordinal);
                    string v = eq >= 0 ? o[(eq + 1)..] : "";
                    bool ok = what switch
                    {
                        "--font-funcs" => v == "ot",
                        "--face-loader" => v == "ot",
                        _ => v is "ot" or "fallback",
                    };
                    if (!ok)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }
}

/// <summary>Emulates <c>hb-shape FONT --unicodes U OPTIONS</c> with the text output format.</summary>
public static class HbShape
{
    private static readonly Dictionary<string, byte[]> FontCache = [];

    private static byte[] LoadFont(string path)
    {
        lock (FontCache)
        {
            if (!FontCache.TryGetValue(path, out byte[]? data))
            {
                data = File.ReadAllBytes(path);
                FontCache[path] = data;
            }
            return data;
        }
    }

    private static List<string> SplitArgs(string options)
    {
        var args = new List<string>();
        foreach (string a in options.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            args.Add(a);
        }
        return args;
    }

    private static uint[] ParseUnicodes(string s)
    {
        const string delimiters = "<+-|>{},;&#\\xXuUnNiI\n\t\v\f\r ";
        var list = new List<uint>();
        int i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && delimiters.Contains(s[i], StringComparison.Ordinal))
            {
                i++;
            }
            if (i >= s.Length)
            {
                break;
            }
            int start = i;
            while (i < s.Length && Uri.IsHexDigit(s[i]))
            {
                i++;
            }
            if (start == i)
            {
                throw new FormatException("Failed parsing Unicode value at: " + s[start..]);
            }
            ulong v = ulong.Parse(s.AsSpan(start, i - start), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            list.Add(v > uint.MaxValue ? uint.MaxValue : (uint)v);
        }
        return [.. list];
    }

    /// <summary>What <c>hb_buffer_add_utf8</c> makes of glib's UTF-8 encoding of <paramref name="u"/>.</summary>
    private static uint Sanitize(uint u) => u is > 0x10FFFF or (>= 0xD800 and <= 0xDFFF) ? Buffer.DefaultReplacementCodepoint : u;

    private static List<Feature> ParseList<T>(string s)
    {
        var features = new List<Feature>();
        if (s.Length >= 2 && s[0] == s[^1] && (s[0] == '"' || s[0] == '\'') && s.IndexOf(s[0], 1) == s.Length - 1)
        {
            s = s[1..^1];
        }
        foreach (string item in s.Split(','))
        {
            if (Feature.TryParse(item, out Feature f))
            {
                features.Add(f);
                continue;
            }
            foreach (string part in item.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Feature.TryParse(part, out Feature g))
                {
                    features.Add(g);
                }
            }
        }
        return features;
    }

    private static List<Variation> ParseVariations(string s)
    {
        var list = new List<Variation>();
        foreach (string item in s.Split(','))
        {
            if (Variation.TryParse(item, out Variation v))
            {
                list.Add(v);
                continue;
            }
            foreach (string part in item.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Variation.TryParse(part, out Variation w))
                {
                    list.Add(w);
                }
            }
        }
        return list;
    }

    private static (double, double) ParseTwo(string v)
    {
        string[] p = v.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        double a = double.Parse(p[0], CultureInfo.InvariantCulture);
        double b = p.Length > 1 ? double.Parse(p[1], CultureInfo.InvariantCulture) : a;
        return (a, b);
    }

    /// <summary>Runs one test line the way <c>run-tests.py</c> does and returns the serialized glyphs.</summary>
    public static string Run(ShapeTestCase test)
    {
        List<string> args = SplitArgs(test.Options);
        bool expectedStar = test.Expected == "*";
        if (!expectedStar)
        {
            args.Add("--verify");
            args.Add("--unsafe-to-concat");
            args.Add("--safe-to-insert-tatweel");
        }
        return Run(test.FontPath, test.Unicodes, args);
    }

    public static string Run(string fontPath, string unicodes, IReadOnlyList<string> args)
    {
        string? direction = null, script = null, language = null;
        var features = new List<Feature>();
        var variations = new List<Variation>();
        string[]? shapers = null;
        bool bot = false, eot = false, preserve = false, remove = false, verify = false, unsafeToConcat = false, tatweel = false;
        bool glyphNames = true, positions = true, advances = true, clusters = true, extents = false, flags = false, singlePar = false;
        int clusterLevel = 0, faceIndex = 0, namedInstance = -1;
        uint invisible = 0, notFound = 0, notFoundVs = uint.MaxValue;
        double sizeX = double.NaN, sizeY = double.NaN, ptem = 0, slant = 0, boldX = 0, boldY = 0;
        int ppemX = 0, ppemY = 0;
        uint[]? before = null, after = null;
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            string name = a, value = "";
            int eq = a.IndexOf('=', StringComparison.Ordinal);
            if (eq >= 0)
            {
                name = a[..eq];
                value = a[(eq + 1)..];
            }
            bool NeedValue() => eq >= 0 || i + 1 < args.Count;
            string V()
            {
                if (eq >= 0)
                {
                    return value;
                }
                return args[++i];
            }
            switch (name)
            {
                case "--direction": direction = V(); break;
                case "--script": script = V(); break;
                case "--language": language = V(); break;
                case "--features": features.AddRange(ParseList<Feature>(V())); break;
                case "--variations": variations = ParseVariations(V()); break;
                case "--shaper" or "--shapers": shapers = V().Split(','); break;
                case "--font-funcs" or "--face-loader": V(); break;
                case "--bot": bot = true; break;
                case "--eot": eot = true; break;
                case "--preserve-default-ignorables": preserve = true; break;
                case "--remove-default-ignorables": remove = true; break;
                case "--verify": verify = true; break;
                case "--unsafe-to-concat": unsafeToConcat = true; break;
                case "--safe-to-insert-tatweel": tatweel = true; break;
                case "--no-glyph-names": glyphNames = false; break;
                case "--no-positions": positions = false; break;
                case "--no-advances": advances = false; break;
                case "--no-clusters": clusters = false; break;
                case "--ned": clusters = false; advances = false; break;
                case "--show-extents": extents = true; break;
                case "--show-flags": flags = true; break;
                case "--single-par": singlePar = true; break;
                case "--cluster-level": clusterLevel = int.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--face-index": faceIndex = int.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--named-instance": namedInstance = int.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--invisible-glyph": invisible = uint.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--not-found-glyph": notFound = uint.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--not-found-variation-selector-glyph": notFoundVs = uint.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--font-size":
                {
                    string v = V();
                    if (v == "upem")
                    {
                        sizeX = sizeY = double.NaN;
                    }
                    else
                    {
                        (sizeX, sizeY) = ParseTwo(v);
                    }
                    break;
                }
                case "--font-ppem":
                {
                    (double x, double y) = ParseTwo(V());
                    ppemX = (int)x;
                    ppemY = (int)y;
                    break;
                }
                case "--font-ptem": ptem = double.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--font-slant": slant = double.Parse(V(), CultureInfo.InvariantCulture); break;
                case "--font-bold": (boldX, boldY) = ParseTwo(V()); break;
                case "--unicodes-before": before = ParseUnicodes(V()); break;
                case "--unicodes-after": after = ParseUnicodes(V()); break;
                default:
                    _ = NeedValue();
                    throw new NotSupportedException("Unsupported hb-shape option " + a);
            }
        }

        var face = new Face(LoadFont(fontPath), faceIndex);
        var font = new Font(face);
        int upem = face.Upem;
        int scaleX = double.IsNaN(sizeX) ? upem : (int)sizeX;
        int scaleY = double.IsNaN(sizeY) ? upem : (int)sizeY;
        font.XPpem = (uint)ppemX;
        font.YPpem = (uint)ppemY;
        font.Ptem = (float)ptem;
        font.SetSyntheticBold((float)boldX, (float)boldY, inPlace: false);
        font.SetSyntheticSlant((float)slant);
        font.SetScale(scaleX, scaleY);
        if (namedInstance >= 0)
        {
            font.SetVariationNamedInstance(namedInstance);
        }
        font.SetVariations(variations.ToArray());

        uint[] text = ParseUnicodes(unicodes);
        var sb = new StringBuilder();
        var lines = new List<uint[]>();
        if (singlePar)
        {
            lines.Add(text);
        }
        else
        {
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i == text.Length || text[i] == '\n')
                {
                    lines.Add(text[start..i]);
                    start = i + 1;
                }
            }
        }
        for (int l = 0; l < lines.Count; l++)
        {
            if (l > 0)
            {
                sb.Append('\n');
            }
            uint[] line = lines[l];
            var buffer = new Buffer();
            if (before is not null)
            {
                uint[] ctx = Array.ConvertAll(before, Sanitize);
                buffer.AddCodepoints(ctx, ctx.Length, 0);
            }
            uint[] main = Array.ConvertAll(line, Sanitize);
            buffer.AddCodepoints(main, 0, main.Length);
            if (after is not null)
            {
                uint[] ctx = Array.ConvertAll(after, Sanitize);
                buffer.AddCodepoints(ctx, 0, 0);
            }
            Span<GlyphInfo> infos = buffer.GlyphInfos;
            for (int i = 0; i < infos.Length; i++)
            {
                infos[i].Cluster = (uint)i;
            }
            buffer.Direction = direction is null ? Direction.Invalid : DirectionExtensions.Parse(direction);
            buffer.Script = script is null ? Script.Invalid : Script.Parse(script);
            buffer.Language = language is null ? Language.Invalid : Language.FromString(language);
            buffer.Flags = (bot ? BufferFlags.BeginningOfText : 0) | (eot ? BufferFlags.EndOfText : 0) |
                (verify ? BufferFlags.Verify : 0) | (unsafeToConcat ? BufferFlags.ProduceUnsafeToConcat : 0) |
                (tatweel ? BufferFlags.ProduceSafeToInsertTatweel : 0) |
                (preserve ? BufferFlags.PreserveDefaultIgnorables : 0) | (remove ? BufferFlags.RemoveDefaultIgnorables : 0);
            buffer.InvisibleGlyph = invisible;
            buffer.NotFoundGlyph = notFound;
            buffer.NotFoundVariationSelectorGlyph = notFoundVs;
            buffer.ClusterLevel = (ClusterLevel)clusterLevel;
            buffer.GuessSegmentProperties();

            if (!Shaper.ShapeFull(font, buffer, features.ToArray(), shapers))
            {
                return "Shaping failed.";
            }
            SerializeFlags sf = SerializeFlags.Default;
            if (!glyphNames)
            {
                sf |= SerializeFlags.NoGlyphNames;
            }
            if (!positions)
            {
                sf |= SerializeFlags.NoPositions;
            }
            if (!advances)
            {
                sf |= SerializeFlags.NoAdvances;
            }
            if (!clusters)
            {
                sf |= SerializeFlags.NoClusters;
            }
            if (extents)
            {
                sf |= SerializeFlags.GlyphExtents;
            }
            if (flags)
            {
                sf |= SerializeFlags.GlyphFlags;
            }
            buffer.SerializeGlyphs(sb, font, sf);
        }
        return sb.ToString();
    }
}
