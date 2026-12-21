// Generates the Unicode property tables used for bidi and script itemization:
//   src/HarfBuzz/Unicode/UnicodeScript.Generated.cs  (Script enum + ISO 15924 tags)
//   src/HarfBuzz/Unicode/UnicodeData.Generated.cs    (Script and Bidi_Class tries,
//                                                              paired brackets, bidi mirroring)
// Fetch the UCD files into a scratch directory first (they are not committed):
//   mkdir -p /tmp/ucd && cd /tmp/ucd && for f in Scripts.txt PropertyValueAliases.txt BidiBrackets.txt \
//     BidiMirroring.txt extracted/DerivedBidiClass.txt UnicodeData.txt \
//     DerivedNormalizationProps.txt emoji/emoji-data.txt; do curl -sSfLO https://www.unicode.org/Public/UCD/latest/ucd/$f; done
// Run: dotnet run scripts/GenerateUnicodeData.cs -- /tmp/ucd
using System.Globalization;
using System.Text;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: dotnet run scripts/GenerateUnicodeData.cs -- <ucd-dir> [repo-root]");
    return 1;
}
string ucd = args[0];
string root = args.Length > 1 ? args[1] : Directory.GetCurrentDirectory();
string outDir = Path.Combine(root, "src/HarfBuzz/Unicode");
Directory.CreateDirectory(outDir);
const int MaxCodepoint = 0x110000;

string version = File.ReadLines(Path.Combine(ucd, "Scripts.txt")).First().TrimStart('#', ' ').Replace("Scripts-", "").Replace(".txt", "");

// ---- Script names and ISO 15924 codes.
var isoByName = new Dictionary<string, string>();
foreach (var (fields, _) in Records(Path.Combine(ucd, "PropertyValueAliases.txt")))
{
    if (fields[0] == "sc")
    {
        isoByName[fields[2]] = fields[1];
    }
}
var scriptNames = new List<string> { "Unknown", "Common", "Inherited" };
scriptNames.AddRange(isoByName.Keys.Where(n => n is not ("Unknown" or "Common" or "Inherited")).Order(StringComparer.Ordinal));
// Katakana_Or_Hiragana has a code but no characters; keep it so every ISO code has a value.
var scriptIndex = scriptNames.Select((n, i) => (n, i)).ToDictionary(p => p.n, p => (byte)p.i);
if (scriptNames.Count > 255)
{
    throw new InvalidOperationException("too many scripts for a byte table");
}

byte[] scripts = new byte[MaxCodepoint]; // Unknown = 0 by default (@missing)
foreach (var (fields, _) in Records(Path.Combine(ucd, "Scripts.txt")))
{
    var (lo, hi) = Range(fields[0]);
    byte s = scriptIndex[fields[1]];
    for (int c = lo; c <= hi; c++)
    {
        scripts[c] = s;
    }
}

// ---- Bidi_Class. Order must match the hand-written BidiClass enum.
string[] bidiNames = ["L", "R", "AL", "EN", "ES", "ET", "AN", "CS", "NSM", "BN", "B", "S", "WS", "ON", "LRE", "LRO", "RLE", "RLO", "PDF", "LRI", "RLI", "FSI", "PDI"];
var bidiLong = new Dictionary<string, string>();
foreach (var (fields, _) in Records(Path.Combine(ucd, "PropertyValueAliases.txt")))
{
    if (fields[0] == "bc")
    {
        bidiLong[fields[2]] = fields[1];
    }
}
byte BidiValue(string name) => (byte)Array.IndexOf(bidiNames, bidiLong.TryGetValue(name, out var s) ? s : name);
byte[] bidi = new byte[MaxCodepoint];
string bidiPath = Path.Combine(ucd, "DerivedBidiClass.txt");
foreach (string line in File.ReadLines(bidiPath))
{
    const string Missing = "# @missing:";
    if (line.StartsWith(Missing, StringComparison.Ordinal))
    {
        var parts = line[Missing.Length..].Split(';', StringSplitOptions.TrimEntries);
        var (lo, hi) = Range(parts[0]);
        byte v = BidiValue(parts[1]);
        for (int c = lo; c <= hi; c++)
        {
            bidi[c] = v;
        }
    }
}
foreach (var (fields, _) in Records(bidiPath))
{
    var (lo, hi) = Range(fields[0]);
    byte v = BidiValue(fields[1]);
    if (v == 255)
    {
        throw new InvalidOperationException("unknown bidi class " + fields[1]);
    }
    for (int c = lo; c <= hi; c++)
    {
        bidi[c] = v;
    }
}

// ---- General_Category (bits 0-4, HarfBuzz's hb_unicode_general_category_t order), Extended_Pictographic (bit 7),
// Canonical_Combining_Class, canonical decompositions and primary compositions.
string[] gcNames = ["Cc", "Cf", "Cn", "Co", "Cs", "Ll", "Lm", "Lo", "Lt", "Lu", "Mc", "Me", "Mn", "Nd", "Nl", "No", "Pc", "Pd", "Pe", "Pf", "Pi", "Po", "Ps", "Sc", "Sk", "Sm", "So", "Zl", "Zp", "Zs"];
byte[] gc = new byte[MaxCodepoint];
Array.Fill(gc, (byte)Array.IndexOf(gcNames, "Cn"));
byte[] ccc = new byte[MaxCodepoint];
var decompositions = new SortedDictionary<int, (int A, int B)>();
{
    int rangeStart = -1;
    foreach (var (fields, _) in Records(Path.Combine(ucd, "UnicodeData.txt")))
    {
        int cp = Hex(fields[0]);
        byte g = (byte)Array.IndexOf(gcNames, fields[2]);
        byte c = byte.Parse(fields[3], CultureInfo.InvariantCulture);
        if (fields[1].EndsWith(", First>", StringComparison.Ordinal))
        {
            rangeStart = cp;
            continue;
        }
        int lo = fields[1].EndsWith(", Last>", StringComparison.Ordinal) ? rangeStart : cp;
        for (int i = lo; i <= cp; i++)
        {
            gc[i] = g;
            ccc[i] = c;
        }
        string dm = fields[5];
        if (dm.Length > 0 && dm[0] != '<' && !(cp >= 0xAC00 && cp < 0xAC00 + 11172))
        {
            var parts = dm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Hex).ToArray();
            if (parts.Length is not (1 or 2))
            {
                throw new InvalidOperationException("unexpected decomposition length");
            }
            decompositions[cp] = (parts[0], parts.Length > 1 ? parts[1] : 0);
        }
    }
}
var compositionExcluded = new HashSet<int>();
foreach (var (fields, _) in Records(Path.Combine(ucd, "DerivedNormalizationProps.txt")))
{
    if (fields.Length > 1 && fields[1] == "Full_Composition_Exclusion")
    {
        var (lo, hi) = Range(fields[0]);
        for (int c = lo; c <= hi; c++)
        {
            compositionExcluded.Add(c);
        }
    }
}
var compositions = decompositions
    .Where(d => d.Value.B != 0 && !compositionExcluded.Contains(d.Key) && ccc[d.Key] == 0)
    .Select(d => (Key: ((ulong)d.Value.A << 21) | (uint)d.Value.B, Composite: d.Key))
    .OrderBy(c => c.Key)
    .ToList();
foreach (var (fields, _) in Records(Path.Combine(ucd, "emoji-data.txt")))
{
    if (fields[1] == "Extended_Pictographic")
    {
        var (lo, hi) = Range(fields[0]);
        for (int c = lo; c <= hi; c++)
        {
            gc[c] |= 0x80;
        }
    }
}

// ---- Brackets and mirroring.
var brackets = new List<(int Cp, int Pair, char Type)>();
foreach (var (fields, _) in Records(Path.Combine(ucd, "BidiBrackets.txt")))
{
    brackets.Add((Hex(fields[0]), Hex(fields[1]), fields[2][0]));
}
brackets.Sort((a, b) => a.Cp.CompareTo(b.Cp));
var mirrors = new List<(int Cp, int Mirror)>();
foreach (var (fields, _) in Records(Path.Combine(ucd, "BidiMirroring.txt")))
{
    mirrors.Add((Hex(fields[0]), Hex(fields[1])));
}
mirrors.Sort((a, b) => a.Cp.CompareTo(b.Cp));

// ---- Emit.
var sb = new StringBuilder();
sb.AppendLine("// <auto-generated>");
sb.AppendLine($"// Generated by scripts/GenerateUnicodeData.cs from the Unicode Character Database {version} (Scripts.txt, PropertyValueAliases.txt).");
sb.AppendLine("// </auto-generated>");
sb.AppendLine("namespace HarfBuzz.Unicode;");
sb.AppendLine();
sb.AppendLine("/// <summary>The Unicode Script property (UAX #24). <see cref=\"Unknown\"/>, <see cref=\"Common\"/> and <see cref=\"Inherited\"/> come first.</summary>");
sb.AppendLine("public enum UnicodeScript : byte");
sb.AppendLine("{");
foreach (string name in scriptNames)
{
    sb.AppendLine($"    /// <summary>{name.Replace('_', ' ')} ({isoByName[name]}).</summary>");
    sb.AppendLine($"    {name.Replace("_", "")},");
}
sb.AppendLine("}");
sb.AppendLine();
sb.AppendLine("public static partial class UnicodeScripts");
sb.AppendLine("{");
sb.AppendLine("    /// <summary>ISO 15924 codes indexed by <see cref=\"UnicodeScript\"/>, as big-endian tags ('Latn' = 0x4C61746E).</summary>");
sb.AppendLine("    private static ReadOnlySpan<uint> IsoTags =>");
sb.AppendLine("    [");
AppendValues(sb, scriptNames.Select(n => (long)IsoTag(isoByName[n])), hex: true);
sb.AppendLine("    ];");
sb.AppendLine("}");
File.WriteAllText(Path.Combine(outDir, "UnicodeScript.Generated.cs"), sb.ToString());

sb.Clear();
sb.AppendLine("// <auto-generated>");
sb.AppendLine($"// Generated by scripts/GenerateUnicodeData.cs from the Unicode Character Database {version}");
sb.AppendLine("// (Scripts.txt, DerivedBidiClass.txt, BidiBrackets.txt, BidiMirroring.txt, UnicodeData.txt,\n// DerivedNormalizationProps.txt, emoji-data.txt).");
sb.AppendLine("// Property tries: value = Blocks[(Index[cp >> Shift] << Shift) | (cp & Mask)].");
sb.AppendLine("// </auto-generated>");
sb.AppendLine("namespace HarfBuzz.Unicode;");
sb.AppendLine();
sb.AppendLine("internal static class UnicodeData");
sb.AppendLine("{");
EmitTrie(sb, "Script", scripts);
EmitTrie(sb, "Bidi", bidi);
EmitTrie(sb, "Gc", gc);
EmitTrie(sb, "Ccc", ccc);
sb.AppendLine("    /// <summary>Code points with a canonical decomposition (Hangul syllables excluded), sorted.</summary>");
sb.AppendLine("    public static ReadOnlySpan<uint> DecompositionCodepoints =>");
sb.AppendLine("    [");
AppendValues(sb, decompositions.Keys.Select(k => (long)k), hex: true);
sb.AppendLine("    ];");
sb.AppendLine();
sb.AppendLine("    /// <summary>Decomposition of each entry in <see cref=\"DecompositionCodepoints\"/>: first << 21 | second (0 for singletons).</summary>");
sb.AppendLine("    public static ReadOnlySpan<ulong> Decompositions =>");
sb.AppendLine("    [");
AppendValues(sb, decompositions.Values.Select(v => (long)(((ulong)v.A << 21) | (uint)v.B)), hex: true);
sb.AppendLine("    ];");
sb.AppendLine();
sb.AppendLine("    /// <summary>Primary composition pairs (first << 21 | second), sorted.</summary>");
sb.AppendLine("    public static ReadOnlySpan<ulong> CompositionPairs =>");
sb.AppendLine("    [");
AppendValues(sb, compositions.Select(c => (long)c.Key), hex: true);
sb.AppendLine("    ];");
sb.AppendLine();
sb.AppendLine("    /// <summary>The composite of each entry in <see cref=\"CompositionPairs\"/>.</summary>");
sb.AppendLine("    public static ReadOnlySpan<uint> Composites =>");
sb.AppendLine("    [");
AppendValues(sb, compositions.Select(c => (long)c.Composite), hex: true);
sb.AppendLine("    ];");
sb.AppendLine();
sb.AppendLine("    /// <summary>Code points with a Bidi_Paired_Bracket, sorted.</summary>");
sb.AppendLine("    public static ReadOnlySpan<uint> BracketCodepoints =>");
sb.AppendLine("    [");
AppendValues(sb, brackets.Select(b => (long)b.Cp), hex: true);
sb.AppendLine("    ];");
sb.AppendLine();
sb.AppendLine("    /// <summary>Bidi_Paired_Bracket of each entry in <see cref=\"BracketCodepoints\"/>, with bit 31 set for opening brackets.</summary>");
sb.AppendLine("    public static ReadOnlySpan<uint> BracketPairs =>");
sb.AppendLine("    [");
AppendValues(sb, brackets.Select(b => (long)((uint)b.Pair | (b.Type == 'o' ? 0x8000_0000u : 0u))), hex: true);
sb.AppendLine("    ];");
sb.AppendLine();
sb.AppendLine("    /// <summary>Code points with a Bidi_Mirroring_Glyph, sorted.</summary>");
sb.AppendLine("    public static ReadOnlySpan<uint> MirrorCodepoints =>");
sb.AppendLine("    [");
AppendValues(sb, mirrors.Select(m => (long)m.Cp), hex: true);
sb.AppendLine("    ];");
sb.AppendLine();
sb.AppendLine("    /// <summary>Bidi_Mirroring_Glyph of each entry in <see cref=\"MirrorCodepoints\"/>.</summary>");
sb.AppendLine("    public static ReadOnlySpan<uint> MirrorGlyphs =>");
sb.AppendLine("    [");
AppendValues(sb, mirrors.Select(m => (long)m.Mirror), hex: true);
sb.AppendLine("    ];");
sb.AppendLine("}");
File.WriteAllText(Path.Combine(outDir, "UnicodeData.Generated.cs"), sb.ToString());
Console.WriteLine($"Unicode {version}: {scriptNames.Count} scripts, {brackets.Count} brackets, {mirrors.Count} mirrors → {outDir}");
return 0;

static void EmitTrie(StringBuilder sb, string name, byte[] values)
{
    int bestShift = 0;
    long bestSize = long.MaxValue;
    for (int shift = 4; shift <= 10; shift++)
    {
        var (index, blocks) = BuildTrie(values, shift);
        long size = (index.Length * 2L) + blocks.Count;
        if (size < bestSize)
        {
            bestSize = size;
            bestShift = shift;
        }
    }
    var (idx, data) = BuildTrie(values, bestShift);
    sb.AppendLine($"    public const int {name}Shift = {bestShift};");
    sb.AppendLine();
    sb.AppendLine($"    /// <summary>{name} trie index ({idx.Length} entries, {bestSize} bytes in all).</summary>");
    sb.AppendLine($"    public static ReadOnlySpan<ushort> {name}Index =>");
    sb.AppendLine("    [");
    AppendValues(sb, idx.Select(v => (long)v), hex: false);
    sb.AppendLine("    ];");
    sb.AppendLine();
    sb.AppendLine($"    public static ReadOnlySpan<byte> {name}Blocks =>");
    sb.AppendLine("    [");
    AppendValues(sb, data.Select(v => (long)v), hex: false);
    sb.AppendLine("    ];");
    sb.AppendLine();
}

static (ushort[] Index, List<byte> Blocks) BuildTrie(byte[] values, int shift)
{
    int blockSize = 1 << shift;
    var index = new ushort[values.Length >> shift];
    var blocks = new List<byte>();
    var seen = new Dictionary<string, ushort>();
    for (int b = 0; b < index.Length; b++)
    {
        var block = values.AsSpan(b * blockSize, blockSize);
        string key = Convert.ToBase64String(block);
        if (!seen.TryGetValue(key, out ushort id))
        {
            id = checked((ushort)(blocks.Count >> shift));
            seen[key] = id;
            blocks.AddRange(block.ToArray());
        }
        index[b] = id;
    }
    return (index, blocks);
}

static void AppendValues(StringBuilder sb, IEnumerable<long> values, bool hex)
{
    int perLine = hex ? 8 : 24;
    int n = 0;
    foreach (long v in values)
    {
        if (n % perLine == 0)
        {
            sb.Append("        ");
        }
        sb.Append(hex ? "0x" + v.ToString("X", CultureInfo.InvariantCulture) : v.ToString(CultureInfo.InvariantCulture)).Append(',');
        n++;
        sb.Append(n % perLine == 0 ? "\n" : " ");
    }
    if (n % perLine != 0)
    {
        sb.Length--;
        sb.Append('\n');
    }
}

static uint IsoTag(string code) => ((uint)code[0] << 24) | ((uint)code[1] << 16) | ((uint)code[2] << 8) | code[3];

static int Hex(string s) => int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

static (int Lo, int Hi) Range(string s)
{
    int dots = s.IndexOf("..", StringComparison.Ordinal);
    return dots < 0 ? (Hex(s), Hex(s)) : (Hex(s[..dots]), Hex(s[(dots + 2)..]));
}

static IEnumerable<(string[] Fields, string Comment)> Records(string path)
{
    foreach (string raw in File.ReadLines(path))
    {
        int hash = raw.IndexOf('#');
        string data = hash < 0 ? raw : raw[..hash];
        if (string.IsNullOrWhiteSpace(data))
        {
            continue;
        }
        yield return (data.Split(';', StringSplitOptions.TrimEntries), hash < 0 ? "" : raw[(hash + 1)..]);
    }
}
