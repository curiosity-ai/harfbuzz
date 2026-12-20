// Port of test/subset/run-tests.py + subset_test_suite.py and of util/hb-subset.cc's option parsing.
using System.Globalization;
using HarfBuzz.Subset;

namespace HarfBuzz.Tests.SubsetSuite;

/// <summary>One line of a <c>*.tests</c> file: font × profile × subset × instance.</summary>
public sealed record SubsetTest(string FontPath, string ProfilePath, string Subset, string Instance, bool IupOptimize, string Suite)
{
    public string Unicodes()
    {
        if (Subset == "*") return "*";
        if (Subset == "no-unicodes") return "";
        if (Subset.StartsWith("U+", StringComparison.Ordinal)) return Subset.Replace("U+", "", StringComparison.Ordinal);
        List<string> parts = [];
        for (int i = 0; i < Subset.Length; i += char.IsSurrogatePair(Subset, i) ? 2 : 1)
            parts.Add(char.ConvertToUtf32(Subset, i).ToString("X", CultureInfo.InvariantCulture));
        return string.Join(",", parts);
    }

    public string InstanceName()
    {
        if (Instance.Length == 0) return "";
        string[] axes = Instance.Replace(':', '-').Split(',');
        string s = "." + string.Join(",", axes.Take(6));
        if (IupOptimize) s += ".iup_optimize";
        return s;
    }

    public string ExpectedName()
    {
        string baseName = Path.GetFileNameWithoutExtension(FontPath);
        string ext = Path.GetExtension(FontPath);
        string profile = Path.GetFileNameWithoutExtension(ProfilePath);
        string u = Unicodes();
        string mid = u == "*" ? "all" : u.Length == 0 ? "no-unicodes" : u;
        return $"{baseName}.{profile}.{mid}{InstanceName()}{ext}";
    }

    public override string ToString() => $"{Suite}: {Path.GetFileName(FontPath)} {Path.GetFileName(ProfilePath)} {Subset} {Instance} {(IupOptimize ? "iup" : "")}";
}

public sealed record SubsetSuiteResult(string Suite, int Passed, int Total, List<string> Failures)
{
    public override string ToString() => $"{Suite}: {Passed}/{Total}";
}

public static class SubsetSuiteRunner
{
    public static string DataRoot
    {
        get
        {
            string? dir = AppContext.BaseDirectory;
            while (dir is not null)
            {
                string candidate = Path.Combine(dir, ".references", "harfbuzz", "test", "subset", "data");
                if (Directory.Exists(candidate)) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            throw new DirectoryNotFoundException("test/subset/data not found above " + AppContext.BaseDirectory);
        }
    }

    /// <summary>The suites meson.build runs (with the experimental-API ones).</summary>
    public static List<string> SuiteNames()
    {
        string meson = File.ReadAllText(Path.Combine(DataRoot, "..", "meson.build"));
        List<string> names = [];
        int start = meson.IndexOf("tests = [", StringComparison.Ordinal);
        int end = meson.IndexOf("repack_tests", StringComparison.Ordinal);
        foreach (string line in meson[start..end].Split('\n'))
        {
            string l = line.Trim();
            if (l.StartsWith('#')) continue;
            int q = l.IndexOf('\'');
            if (q < 0) continue;
            int q2 = l.IndexOf('\'', q + 1);
            names.Add(l[(q + 1)..q2]);
        }
        return names;
    }

    public static IEnumerable<SubsetTest> ParseSuite(string suite)
    {
        string path = Path.Combine(DataRoot, "tests", suite + ".tests");
        List<string> fonts = [], profiles = [], subsets = [], instances = [], iup = [];
        List<string>? cur = null;
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith('#') || line.Length == 0) continue;
            switch (line)
            {
                case "FONTS:": cur = fonts; continue;
                case "PROFILES:": cur = profiles; continue;
                case "SUBSETS:": cur = subsets; continue;
                case "INSTANCES:": cur = instances; continue;
                case "OPTIONS:": cur = []; continue;
                case "IUP_OPTIONS:": cur = iup; continue;
            }
            cur?.Add(line);
        }
        foreach (string font in fonts)
            foreach (string profile in profiles)
                foreach (string subset in subsets)
                {
                    string fp = Path.Combine(DataRoot, "fonts", font), pp = Path.Combine(DataRoot, "profiles", profile);
                    if (instances.Count == 0)
                    {
                        yield return new SubsetTest(fp, pp, subset, "", false, suite);
                        continue;
                    }
                    foreach (string inst in instances)
                    {
                        if (iup.Count == 0) yield return new SubsetTest(fp, pp, subset, inst, false, suite);
                        else
                            foreach (string o in iup) yield return new SubsetTest(fp, pp, subset, inst, o == "Yes", suite);
                    }
                }
    }

    /// <summary>The hb-subset arguments run-tests.py passes for <paramref name="test"/>.</summary>
    public static List<string> Arguments(SubsetTest test)
    {
        List<string> args = [$"--unicodes={test.Unicodes()}", "--drop-tables+=DSIG,BASE", "--drop-tables-=sbix"];
        args.AddRange(File.ReadAllLines(test.ProfilePath).Where(l => l.Length > 0));
        if (test.Instance.Length > 0) args.Add("--instance=" + test.Instance);
        if (test.IupOptimize) args.Add("--optimize");
        return args;
    }

    public static byte[]? RunOne(SubsetTest test)
    {
        Face face = Face.FromFile(test.FontPath);
        SubsetInput input = new();
        if (!SubsetOptions.Apply(input, face, Arguments(test), out _)) return null;
        return Subsetter.Subset(face, input);
    }

    public static SubsetSuiteResult Run(string suite)
    {
        int passed = 0, total = 0;
        List<string> failures = [];
        foreach (SubsetTest test in ParseSuite(suite))
        {
            total++;
            string expectedPath = Path.Combine(DataRoot, "expected", suite, test.ExpectedName());
            byte[]? actual;
            try
            {
                actual = RunOne(test);
            }
            catch (Exception e)
            {
                failures.Add($"{test}: exception {e.GetType().Name}: {e.Message}");
                continue;
            }
            if (actual is null)
            {
                failures.Add($"{test}: subset failed");
                continue;
            }
            if (!File.Exists(expectedPath))
            {
                failures.Add($"{test}: no expected file {test.ExpectedName()}");
                continue;
            }
            byte[] expected = File.ReadAllBytes(expectedPath);
            if (expected.AsSpan().SequenceEqual(actual)) passed++;
            else failures.Add($"{test}: differs from {test.ExpectedName()} ({DiffTables(expected, actual)})");
        }
        return new SubsetSuiteResult(suite, passed, total, failures);
    }

    /// <summary>The tags of tables whose bytes differ.</summary>
    public static string DiffTables(byte[] expected, byte[] actual)
    {
        Dictionary<string, byte[]> a = Tables(expected), b = Tables(actual);
        List<string> diff = [];
        foreach (string t in a.Keys.Union(b.Keys).Order(StringComparer.Ordinal))
        {
            if (!a.TryGetValue(t, out byte[]? x)) diff.Add("+" + t);
            else if (!b.TryGetValue(t, out byte[]? y)) diff.Add("-" + t);
            else if (!x.AsSpan().SequenceEqual(y)) diff.Add(t);
        }
        return diff.Count == 0 ? "directory/order" : string.Join(",", diff);
    }

    public static Dictionary<string, byte[]> Tables(byte[] font)
    {
        Dictionary<string, byte[]> r = [];
        if (font.Length < 12) return r;
        int n = (font[4] << 8) | font[5];
        for (int i = 0; i < n; i++)
        {
            int rec = 12 + (i * 16);
            if (rec + 16 > font.Length) break;
            string tag = System.Text.Encoding.ASCII.GetString(font, rec, 4);
            int off = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(rec + 8));
            int len = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(rec + 12));
            if (off + (long)len <= font.Length) r[tag] = font.AsSpan(off, len).ToArray();
        }
        return r;
    }
}

/// <summary>util/hb-subset.cc's command-line options applied to a <see cref="SubsetInput"/>.</summary>
public static class SubsetOptions
{
    public static bool Apply(SubsetInput input, Face face, IEnumerable<string> args, out string? error)
    {
        error = null;
        foreach (string arg in args)
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                error = "bad argument " + arg;
                return false;
            }
            string name = arg[2..], value = "";
            int eq = name.IndexOf('=');
            if (eq >= 0)
            {
                value = name[(eq + 1)..];
                name = name[..eq];
            }
            char mode = name.EndsWith('+') ? '+' : name.EndsWith('-') ? '-' : '=';
            string baseName = mode == '=' ? name : name[..^1];
            switch (baseName)
            {
                case "gids": ParseNumbers(input.Glyphs, value, mode, 10, ranges: true); break;
                case "unicodes": ParseNumbers(input.Unicodes, value, mode, 16, ranges: true); break;
                case "name-IDs": ParseNumbers(input.NameIds, value, mode, 10, ranges: false); break;
                case "name-languages": ParseNumbers(input.NameLanguages, value, mode, 10, ranges: false); break;
                case "layout-features": ParseTags(input.LayoutFeatures, value, mode); break;
                case "layout-scripts": ParseTags(input.LayoutScripts, value, mode); break;
                case "drop-tables": ParseTags(input.DropTables, value, mode); break;
                case "gid-map":
                    foreach (string pair in value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] kv = pair.Split(':');
                        uint o = uint.Parse(kv[0], CultureInfo.InvariantCulture), n = uint.Parse(kv[1], CultureInfo.InvariantCulture);
                        input.Glyphs.Add(o);
                        input.GlyphMap[o] = n;
                    }
                    break;
                case "variations":
                case "instance":
                    if (!ParseInstancingSpec(value, face, input, out error)) return false;
                    break;
                case "keep-everything": input.KeepEverything(); break;
                case "no-hinting": input.Flags |= SubsetFlags.NoHinting; break;
                case "retain-gids": input.Flags |= SubsetFlags.RetainGids; break;
                case "desubroutinize": input.Flags |= SubsetFlags.Desubroutinize; break;
                case "downgrade-cff2": input.Flags |= SubsetFlags.DowngradeCff2; break;
                case "cff-identity-charset": input.Flags |= SubsetFlags.CffIdentityCharset; break;
                case "name-legacy": input.Flags |= SubsetFlags.NameLegacy; break;
                case "set-overlaps-flag": input.Flags |= SubsetFlags.SetOverlapsFlag; break;
                case "notdef-outline": input.Flags |= SubsetFlags.NotdefOutline; break;
                case "no-prune-unicode-ranges": input.Flags |= SubsetFlags.NoPruneUnicodeRanges; break;
                case "no-layout-closure": input.Flags |= SubsetFlags.NoLayoutClosure; break;
                case "no-bidi-closure": input.Flags |= SubsetFlags.NoBidiClosure; break;
                case "glyph-names": input.Flags |= SubsetFlags.GlyphNames; break;
                case "passthrough-tables": input.Flags |= SubsetFlags.PassthroughUnrecognized; break;
                case "iftb-requirements": input.Flags |= SubsetFlags.IftbRequirements; break;
                case "retain-num-glyphs": input.Flags |= SubsetFlags.RetainNumGlyphs; break;
                case "optimize": input.Flags |= SubsetFlags.OptimizeIupDeltas; break;
                case "preprocess":
                case "preprocess-face":
                    break;
                default:
                    error = "unknown option " + arg;
                    return false;
            }
        }
        return true;
    }

    private static void ParseNumbers(Set set, string value, char mode, int radix, bool ranges)
    {
        bool remove = mode == '-';
        if (mode == '=') set.Clear();
        if (value == "*")
        {
            set.Clear();
            if (!remove) set.Invert();
            return;
        }
        string delimiters = radix == 16 ? "<+->{},;&#\\xXuUnNiI\n\t\v\f\r " : ", ";
        int i = 0;
        while (i < value.Length)
        {
            while (i < value.Length && delimiters.Contains(value[i])) i++;
            if (i >= value.Length) break;
            int s = i;
            while (i < value.Length && Uri.IsHexDigit(value[i]) && (radix == 16 || char.IsAsciiDigit(value[i]))) i++;
            uint start = uint.Parse(value[s..i], radix == 16 ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture);
            if (ranges && i < value.Length && value[i] == '-')
            {
                i++;
                int s2 = i;
                while (i < value.Length && Uri.IsHexDigit(value[i]) && (radix == 16 || char.IsAsciiDigit(value[i]))) i++;
                uint end = uint.Parse(value[s2..i], radix == 16 ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture);
                if (!remove) set.AddRange(start, end); else set.RemoveRange(start, end);
            }
            else
            {
                if (!remove) set.Add(start); else set.Remove(start);
            }
        }
    }

    private static void ParseTags(Set set, string value, char mode)
    {
        bool remove = mode == '-';
        if (mode == '=') set.Clear();
        if (value == "*")
        {
            set.Clear();
            if (!remove) set.Invert();
            return;
        }
        foreach (string s in value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            uint tag = Tag.FromString(s).Value;
            if (!remove) set.Add(tag); else set.Remove(tag);
        }
    }

    private static bool ParseInstancingSpec(string arg, Face face, SubsetInput input, out string? error)
    {
        error = null;
        string[] items = arg.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        foreach (string item in items)
        {
            int eq = item.IndexOf('=');
            if (eq < 0)
            {
                error = "bad instance " + item;
                return false;
            }
            string tag = item[..eq], v = item[(eq + 1)..];
            if (tag == "*")
            {
                if (v != "drop" || !input.PinAllAxesToDefault(face))
                {
                    error = "cannot pin all axes";
                    return false;
                }
                continue;
            }
            Tag axis = Tag.FromString(tag);
            if (v == "drop")
            {
                if (!input.PinAxisToDefault(face, axis))
                {
                    error = "cannot pin " + tag;
                    return false;
                }
                continue;
            }
            if (!SubsetInput.TryParseAxisRange(v, out float min, out float max, out float def)) return false;
            if (!input.SetAxisRange(face, axis, min, max, def))
            {
                error = "cannot pin " + tag;
                return false;
            }
        }
        return true;
    }
}
