// Vertical kerning against native HarfBuzz: GPOS 'vkrn' in vertical text, the legacy 'kern' table's
// vertical, cross-stream and horizontal subtables in both directions, and the choice between them
// (hb_ot_shape_plan: 'vkrn' replaces 'kern' as the kerning feature in vertical text, and the kern
// table applies when GPOS has no such feature). Fonts are built here; corpus fonts with vertical
// kerning (scan of 'kern'/'kerx' coverage bits and GPOS 'vkrn') are added when present.
using System.Buffers.Binary;

namespace HarfBuzz.NativeTests;

public sealed class VerticalKerningTests
{
    // Cases that differ from native 15.0; every case matches 15.2 (HB_ORACLE_LIB, TODO.md). 15.2 applies
    // the kern table in vertical text when vkrn is requested and GPOS lacks it, and fixed cross-stream
    // kerning from the kern table (the reset value, and the scale of the offset's axis).
    private const int Baseline = 77;

    private static byte[] Be16(params int[] v)
    {
        var b = new byte[v.Length * 2];
        for (int i = 0; i < v.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(i * 2), (ushort)v[i]);
        }
        return b;
    }

    private static byte[] Be32(params uint[] v)
    {
        var b = new byte[v.Length * 4];
        for (int i = 0; i < v.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(i * 4), v[i]);
        }
        return b;
    }

    private static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    private static uint T(string s) => Tag.Create(s).Value;

    private static byte[] Sfnt(params (string Tag, byte[] Data)[] tables)
    {
        tables = [.. tables.OrderBy(t => T(t.Tag))];
        int offset = 12 + (tables.Length * 16);
        var dir = new List<byte>(Be32(0x00010000));
        dir.AddRange(Be16(tables.Length, 0, 0, 0));
        var data = new List<byte>();
        foreach ((string tag, byte[] bytes) in tables)
        {
            dir.AddRange(Be32(T(tag), 0, (uint)(offset + data.Count), (uint)bytes.Length));
            data.AddRange(bytes);
            while (data.Count % 4 != 0)
            {
                data.Add(0);
            }
        }
        return [.. dir, .. data];
    }

    private const int Glyphs = 4; // .notdef, A, B, C

    private static List<(string, byte[])> BaseTables()
    {
        var head = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(head, 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), 0x5F0F3CF5);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18), 1000);
        var hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea, 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4), 800);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6), -200);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), Glyphs);
        var vhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(vhea, 0x00011000);
        BinaryPrimitives.WriteInt16BigEndian(vhea.AsSpan(4), 500);
        BinaryPrimitives.WriteInt16BigEndian(vhea.AsSpan(6), -500);
        BinaryPrimitives.WriteUInt16BigEndian(vhea.AsSpan(34), Glyphs);
        byte[] hmtx = Cat([.. Enumerable.Range(0, Glyphs).Select(g => Be16(500 + (g * 10), 0))]);
        byte[] vmtx = Cat([.. Enumerable.Range(0, Glyphs).Select(g => Be16(1000, 100))]);
        // cmap format 4: A–C → 1–3.
        byte[] format4 = Be16(4, 32, 0, 4, 4, 1, 0, 'C', 0xFFFF, 0, 'A', 0xFFFF, (1 - 'A') & 0xFFFF, 1, 0, 0);
        byte[] cmap = Cat(Be16(0, 1, 3, 1), Be32(12), format4);
        return
        [
            ("head", head), ("hhea", hhea), ("hmtx", hmtx), ("vhea", vhea), ("vmtx", vmtx), ("cmap", cmap),
            ("maxp", Cat(Be32(0x00005000), Be16(Glyphs))),
        ];
    }

    /// <summary>GPOS with one PairPosFormat1 lookup per feature, kerning A followed by B.</summary>
    private static byte[] Gpos(params (string Feature, int ValueFormat, short Value)[] features)
    {
        int n = features.Length;
        // ScriptList → DFLT → default LangSys with every feature.
        byte[] langSys = Be16([0, 0xFFFF, n, .. Enumerable.Range(0, n)]);
        byte[] script = Cat(Be16(4, 0), langSys);
        byte[] scriptList = Cat(Be16(1), Be32(T("DFLT")), Be16(8), script);
        // FeatureList.
        var featureList = new List<byte>(Be16(n));
        int featureOffset = 2 + (n * 6);
        for (int i = 0; i < n; i++)
        {
            featureList.AddRange(Be32(T(features[i].Feature)));
            featureList.AddRange(Be16(featureOffset + (i * 6)));
        }
        for (int i = 0; i < n; i++)
        {
            featureList.AddRange(Be16(0, 1, i));
        }
        // LookupList: Lookup (type 2) → PairPosFormat1 → coverage [A], one PairSet [B: value].
        var lookups = new List<byte[]>();
        foreach ((_, int valueFormat, short value) in features)
        {
            int valueCount = System.Numerics.BitOperations.PopCount((uint)valueFormat);
            byte[] values = Cat([.. Enumerable.Repeat(Be16(value), valueCount)]);
            byte[] pairSet = Cat(Be16(1, 2), values);
            byte[] coverage = Be16(1, 1, 1);
            int pairPosLength = 12;
            byte[] pairPos = Cat(Be16(1, pairPosLength, valueFormat, 0, 1, pairPosLength + coverage.Length), coverage, pairSet);
            lookups.Add(Cat(Be16(2, 0, 1, 8), pairPos));
        }
        var lookupList = new List<byte>(Be16(n));
        int lookupOffset = 2 + (n * 2);
        foreach (byte[] l in lookups)
        {
            lookupList.AddRange(Be16(lookupOffset));
            lookupOffset += l.Length;
        }
        foreach (byte[] l in lookups)
        {
            lookupList.AddRange(l);
        }
        int sl = 10, fl = sl + scriptList.Length, ll = fl + featureList.Count;
        return Cat(Be32(0x00010000), Be16(sl, fl, ll), scriptList, [.. featureList], [.. lookupList]);
    }

    /// <summary>A version 0 kern table with format 0 subtables (coverage flags: 1 horizontal, 4 cross-stream, 8 override).</summary>
    private static byte[] Kern(params (int Coverage, short Value)[] subtables)
    {
        var body = new List<byte>(Be16(0, subtables.Length));
        foreach ((int coverage, short value) in subtables)
        {
            byte[] pairs = Cat(Be16(2, 12, 1, 0), Be16(1, 2, value), Be16(2, 3, value / 2));
            body.AddRange(Be16(0, 6 + pairs.Length, coverage));
            body.AddRange(pairs);
        }
        return [.. body];
    }

    private static IEnumerable<(string Name, byte[] Font)> Fonts()
    {
        List<(string, byte[])> t = BaseTables();
        const int XAdvance = 0x4, YAdvance = 0x8, YPlacement = 0x2, XPlacement = 0x1;
        yield return ("gpos-kern-vkrn", Sfnt([.. t, ("GPOS", Gpos(("kern", XAdvance, -100), ("vkrn", YAdvance, -150)))]));
        yield return ("gpos-vkrn-placement", Sfnt([.. t, ("GPOS", Gpos(("vkrn", YAdvance | YPlacement | XPlacement, -40)))]));
        yield return ("gpos-kern-only", Sfnt([.. t, ("GPOS", Gpos(("kern", XAdvance | YAdvance, -100)))]));
        yield return ("kern-h-v", Sfnt([.. t, ("kern", Kern((0x0001, -100), (0x0000, -150)))]));
        yield return ("kern-v-cross", Sfnt([.. t, ("kern", Kern((0x0000, -150), (0x0004, 60), (0x0005, -30)))]));
        yield return ("kern-v-only", Sfnt([.. t, ("kern", Kern((0x0000, -150)))]));
        yield return ("gpos-kern-only+kern-v", Sfnt([.. t, ("GPOS", Gpos(("kern", XAdvance, -100))), ("kern", Kern((0x0001, -70), (0x0000, -150)))]));
        yield return ("gpos-vkrn+kern-v", Sfnt([.. t, ("GPOS", Gpos(("vkrn", YAdvance, -40))), ("kern", Kern((0x0000, -150)))]));
        foreach (CorpusFont font in FontCorpus.All.Where(f => f.Index == 0 && VerticalKerningFonts.Contains(Path.GetFileName(f.Path))))
        {
            yield return (font.Path, font.Data);
        }
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            string subset = Path.Combine(dir, ".references", "harfbuzz", "test", "subset", "data", "fonts", "SourceHanSans-Regular_subset.otf");
            if (File.Exists(subset))
            {
                yield return (subset, File.ReadAllBytes(subset));
                break;
            }
        }
    }

    // Corpus fonts with vertical or cross-stream kern/kerx subtables or GPOS 'vkrn'.
    private static readonly HashSet<string> VerticalKerningFonts =
    [
        "e671efb00d233d04699b796e0495015fa4e73335.ttf", "3e5f05f2524819d989682a3ee8d8c108d06cc190.ttf",
        "187957e1a42ebc0d7dbcdef988433f14e3d3cd48.ttf", "b6bf0ab0b0fc70ac196c46bbf1882762fc5704a7.ttf",
        "88065020d8006ae5481d47e53606efe967940b79.ttf", "993ffd0fb8064d5fcce6ffd90f1821e9012ad47e.ttf",
        "7834fd0341351d1e51332870432b51b3e66876ed.ttf", "e3fbfe1110e277b89dc44ad184c4362b6764b237.ttf",
        "5f3843826d8f616488c20235af056af189c6e9a3.ttf", "SourceHanSans-Regular_subset.otf", "FreeSerifItalic.ttf",
    ];

    private static readonly uint[][] Texts = [[0x41, 0x42], [0x41, 0x42, 0x43], [0x42, 0x41, 0x42, 0x43, 0x41, 0x42], [0x41, 0x0301, 0x42],
        [0x3042, 0x3001, 0x3044, 0x3002], [0x56, 0x41, 0x54, 0x6F]];

    // HarfBuzz enables only vert in vertical text: vkrn is the client's to request.
    private static readonly string[][] FeatureSets = [[], ["vkrn"], ["vkrn", "-kern"], ["kern"], ["-kern"], ["vkrn=0", "kern=0"], ["vkrn[1:2]"], ["vkrn[0:1]", "kern[1:3]"]];

    // A, B, C with vkrn requested, from HarfBuzz 15.2 (scripts/hbref.cc on the fonts above, written with
    // HB_VERTICAL_KERNING_DUMP): GPOS vkrn adjusts the y advance (and placements); without vkrn in GPOS
    // the kern table's vertical subtables apply; cross-stream subtables move glyphs along x.
    [Theory]
    [InlineData("gpos-kern-only+kern-v", "ttb", "[1=0@-255,-800+0,-925#2|2=1@-260,-725+0,-887#3|3=2@-265,-763+0,-963#3]")]
    [InlineData("gpos-kern-only+kern-v", "btt", "[3=2@-265,-800+0,-1000#2|2=1@-260,-800+0,-1000#2|1=0@-255,-800+0,-1000#2]")]
    [InlineData("gpos-kern-only", "ttb", "[1=0@-255,-800+0,-1000|2=1@-260,-800+0,-1000|3=2@-265,-800+0,-1000]")]
    [InlineData("gpos-kern-only", "btt", "[3=2@-265,-800+0,-1000|2=1@-260,-800+0,-1000|1=0@-255,-800+0,-1000]")]
    [InlineData("gpos-kern-vkrn", "ttb", "[1=0@-255,-800+0,-850|2=1@-260,-800+0,-1000#3|3=2@-265,-800+0,-1000]")]
    [InlineData("gpos-kern-vkrn", "btt", "[3=2@-265,-800+0,-1000|2=1@-260,-800+0,-1000|1=0@-255,-800+0,-1000#2]")]
    [InlineData("gpos-vkrn+kern-v", "ttb", "[1=0@-255,-800+0,-960|2=1@-260,-800+0,-1000#3|3=2@-265,-800+0,-1000]")]
    [InlineData("gpos-vkrn+kern-v", "btt", "[3=2@-265,-800+0,-1000|2=1@-260,-800+0,-1000|1=0@-255,-800+0,-1000#2]")]
    [InlineData("gpos-vkrn-placement", "ttb", "[1=0@-295,-840+0,-960|2=1@-260,-800+0,-1000#3|3=2@-265,-800+0,-1000]")]
    [InlineData("gpos-vkrn-placement", "btt", "[3=2@-265,-800+0,-1000|2=1@-260,-800+0,-1000|1=0@-255,-800+0,-1000#2]")]
    [InlineData("kern-h-v", "ttb", "[1=0@-255,-800+0,-925#2|2=1@-260,-725+0,-887#3|3=2@-265,-763+0,-963#3]")]
    [InlineData("kern-h-v", "btt", "[3=2@-265,-800+0,-1000#2|2=1@-260,-800+0,-1000#2|1=0@-255,-800+0,-1000#2]")]
    [InlineData("kern-v-cross", "ttb", "[1=0@-255,-800+0,-925#2|2=1@-195,-725+0,-887#3|3=2@-165,-763+0,-963#3]")]
    [InlineData("kern-v-cross", "btt", "[3=2@-265,-800+0,-1000#2|2=1@-260,-800+0,-1000#2|1=0@-255,-800+0,-1000#2]")]
    [InlineData("kern-v-only", "ttb", "[1=0@-255,-800+0,-925#2|2=1@-260,-725+0,-887#3|3=2@-265,-763+0,-963#3]")]
    [InlineData("kern-v-only", "btt", "[3=2@-265,-800+0,-1000#2|2=1@-260,-800+0,-1000#2|1=0@-255,-800+0,-1000#2]")]
    public void VerticalKerningMatchesHarfBuzz152(string font, string direction, string expected)
    {
        (_, byte[] data) = Fonts().First(f => f.Name == font);
        var buffer = new Buffer();
        buffer.AddCodepoints([0x41, 0x42, 0x43]);
        buffer.Direction = direction == "ttb" ? Direction.TopToBottom : Direction.BottomToTop;
        buffer.Flags = ManagedFont.ShapeFlags;
        buffer.GuessSegmentProperties();
        Shaper.Shape(new Font(new Face(data)), buffer, [Feature.Parse("vkrn")]);
        var parts = new List<string>();
        for (int i = 0; i < buffer.GlyphInfos.Length; i++)
        {
            GlyphInfo g = buffer.GlyphInfos[i];
            GlyphPosition p = buffer.GlyphPositions[i];
            string s = $"{g.Codepoint}={g.Cluster}";
            if (p.XOffset != 0 || p.YOffset != 0)
            {
                s += $"@{p.XOffset},{p.YOffset}";
            }
            s += $"+{p.XAdvance}" + (p.YAdvance != 0 ? $",{p.YAdvance}" : "") + ((uint)g.Flags != 0 ? $"#{(uint)g.Flags:X}" : "");
            parts.Add(s);
        }
        Assert.Equal(expected, "[" + string.Join('|', parts) + "]");
    }

    [Fact]
    public void VerticalKerningMatchesNative()
    {
        var failures = new List<string>();
        int cases = 0;
        string? dump = Environment.GetEnvironmentVariable("HB_VERTICAL_KERNING_DUMP");
        foreach ((string name, byte[] data) in Fonts())
        {
            if (!string.IsNullOrEmpty(dump) && !name.Contains('/', StringComparison.Ordinal))
            {
                System.IO.Directory.CreateDirectory(dump);
                File.WriteAllBytes(Path.Combine(dump, name + ".ttf"), data);
            }
            var face = new Face(data);
            var font = new Font(face);
            var buffer = new Buffer();
            foreach (uint[] text in Texts)
            {
                foreach (Direction direction in new[] { Direction.TopToBottom, Direction.BottomToTop, Direction.LeftToRight })
                {
                    foreach (string[] features in FeatureSets)
                    {
                        cases++;
                        string native = OracleNative.Shape(data, text, direction, features);
                        buffer.ClearContents();
                        buffer.AddCodepoints(text);
                        buffer.Direction = direction;
                        buffer.Flags = ManagedFont.ShapeFlags;
                        buffer.GuessSegmentProperties();
                        Shaper.Shape(font, buffer, [.. features.Select(f => Feature.Parse(f))]);
                        string managed = "[" + string.Join('|', Enumerable.Range(0, buffer.GlyphInfos.Length).Select(i =>
                        {
                            GlyphInfo gi = buffer.GlyphInfos[i];
                            GlyphPosition gp = buffer.GlyphPositions[i];
                            return OracleNative.Format(gi.Codepoint, gi.Cluster, gp.XAdvance, gp.YAdvance, gp.XOffset, gp.YOffset, (uint)gi.Flags);
                        })) + "]";
                        if (managed != native)
                        {
                            failures.Add($"{name}: {string.Join(',', text.Select(c => $"U+{c:X4}"))} {direction} [{string.Join(',', features)}]\n  native  {native}\n  managed {managed}");
                        }
                    }
                }
            }
        }
        string summary = $"vertical kerning: {cases} cases, {failures.Count} differ from native HarfBuzz {OracleNative.Version}";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "native-vertical-kerning.txt"), [summary, "", .. failures]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count <= Baselines.For(Baseline), summary + "\n" + string.Join('\n', failures.Take(10)));
    }
}
