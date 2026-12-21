namespace HarfBuzz.NativeTests;

/// <summary>A font file and face index from the corpus.</summary>
public sealed record CorpusFont(string Path, int Index, string Group)
{
    private byte[]? _data;

    public byte[] Data => _data ??= File.ReadAllBytes(Path);

    public string Name => Index == 0 ? System.IO.Path.GetFileName(Path) : $"{System.IO.Path.GetFileName(Path)}#{Index}";

    public void Unload() => _data = null;
}

/// <summary>
/// The fonts compared against native HarfBuzz: the bundled test fonts, every font of the upstream
/// test suites in <c>.references/harfbuzz/test</c>, and installed system fonts. Set
/// <c>HB_NATIVE_FONTS</c> to a substring to restrict the run.
/// </summary>
public static class FontCorpus
{
    private const long MaxFileSize = 40L << 20;
    private static readonly string[] Extensions = [".ttf", ".otf", ".ttc", ".otc"];

    public static IReadOnlyList<CorpusFont> All { get; } = Build();

    private static List<CorpusFont> Build()
    {
        var result = new List<CorpusFont>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddDir(string dir, string group)
        {
            if (!Directory.Exists(dir))
            {
                return;
            }
            foreach (string path in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                if (!Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()) || new FileInfo(path).Length > MaxFileSize)
                {
                    continue;
                }
                string full = Path.GetFullPath(path);
                if (!seen.Add(full))
                {
                    continue;
                }
                int count;
                try
                {
                    count = Math.Clamp(Face.Count(File.ReadAllBytes(full)), 1, 4);
                }
                catch (Exception)
                {
                    count = 1;
                }
                for (int i = 0; i < count; i++)
                {
                    result.Add(new CorpusFont(full, i, group));
                }
            }
        }

        AddDir(Path.Combine(AppContext.BaseDirectory, "Fonts"), "bundled");
        string? root = FindReferences();
        if (root is not null)
        {
            foreach (string suite in new[] { "in-house", "aots", "text-rendering-tests" })
            {
                AddDir(Path.Combine(root, "test", "shape", "data", suite, "fonts"), suite);
            }
            AddDir(Path.Combine(root, "test", "api", "fonts"), "api");
        }
        // Extra font directories (path-separated), e.g. the corpus converted to the beyond-64k tables.
        foreach (string dir in (Environment.GetEnvironmentVariable("HB_NATIVE_EXTRA_FONTS") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            AddDir(dir, "extra");
        }
        if (Environment.GetEnvironmentVariable("HB_NATIVE_SYSTEM_FONTS") != "0")
        {
            foreach (string dir in SystemFontDirectories())
            {
                AddDir(dir, "system");
            }
        }

        string? filter = Environment.GetEnvironmentVariable("HB_NATIVE_FONTS");
        if (!string.IsNullOrEmpty(filter))
        {
            result.RemoveAll(f => !f.Path.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }
        return result;
    }

    /// <summary>The <c>.references/harfbuzz</c> checkout.</summary>
    public static string ReferencesRoot => FindReferences() ?? throw new DirectoryNotFoundException(".references/harfbuzz");

    private static string? FindReferences()
    {
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            string candidate = Path.Combine(dir, ".references", "harfbuzz");
            if (Directory.Exists(Path.Combine(candidate, "test")))
            {
                return candidate;
            }
        }
        return null;
    }

    private static IEnumerable<string> SystemFontDirectories()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return "/System/Library/Fonts";
            yield return "/Library/Fonts";
        }
        else
        {
            yield return "/usr/share/fonts";
            yield return "/usr/local/share/fonts";
        }
    }
}
