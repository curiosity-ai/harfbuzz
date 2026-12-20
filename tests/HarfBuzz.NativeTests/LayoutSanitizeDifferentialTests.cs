// Differential test of the GSUB, GPOS and GDEF sanitizers (incl. the beyond-64k formats and lists): copies of the
// corpus fonts with one of those tables cut short or with a field overwritten are compared with native HarfBuzz
// through the layout API digest of LayoutApiDifferentialTests and a few shaped strings. A table the sanitizer
// rejects reads as empty, so any difference in what is accepted shows. Run with HB_ORACLE_LIB pointing at a 15.2
// build of .references/harfbuzz (and HB_NATIVE_EXTRA_FONTS at fonts converted to the beyond-64k tables).
using System.Buffers.Binary;
using System.Globalization;

namespace HarfBuzz.NativeTests;

public sealed class LayoutSanitizeDifferentialTests
{
    private static readonly string[] LayoutTables = ["GSUB", "GPOS", "GDEF"];

    private static int Seed => int.TryParse(Environment.GetEnvironmentVariable("HB_NATIVE_SEED"), CultureInfo.InvariantCulture, out int s) ? s : 1;

    private static int Mutations =>
        int.TryParse(Environment.GetEnvironmentVariable("HB_LAYOUT_MUTATIONS"), CultureInfo.InvariantCulture, out int n) ? n : 4;

    [Fact]
    public void CorruptLayoutTablesMatchNative()
    {
        Assert.SkipUnless(OracleNative.Version.StartsWith("15.2", StringComparison.Ordinal), $"needs HB_ORACLE_LIB = HarfBuzz 15.2 (have {OracleNative.Version})");
        var failures = new List<string>();
        int variants = 0, fonts = 0, n = 0;
        foreach (CorpusFont font in FontCorpus.All)
        {
            if (font.Group == "system" || new FileInfo(font.Path).Length > (4 << 20))
            {
                continue;
            }
            Face face;
            try
            {
                face = new Face(font.Data, font.Index);
            }
            catch (FontFormatException)
            {
                continue;
            }
            if (!LayoutTables.Any(t => face.HasTable(Tag.Create(t))) || (n++ % (font.Group == "extra" ? 2 : 6)) != 0)
            {
                font.Unload();
                continue;
            }
            fonts++;
            var random = new Random(Seed ^ StableHash(Path.GetFileName(font.Path)));
            uint[] alphabet = Alphabet(face);
            foreach ((string what, byte[] data) in Variants(font.Data, font.Index, random))
            {
                variants++;
                string? failure = Compare(data, font.Index, alphabet, random);
                if (failure is not null)
                {
                    if (Environment.GetEnvironmentVariable("HB_LAYOUT_DUMP") is { Length: > 0 } dump)
                    {
                        // Triage aid: the variant and both layout digests.
                        System.IO.Directory.CreateDirectory(dump);
                        string name = Path.Combine(dump, $"{Path.GetFileNameWithoutExtension(font.Path)}-{font.Index}");
                        File.WriteAllBytes(name + ".bin", data);
                        File.WriteAllText(name + ".native.txt", LayoutApiDifferentialTests.NativeDigest(data, font.Index));
                        File.WriteAllText(name + ".managed.txt", LayoutApiDifferentialTests.ManagedDigest(new Face(data, font.Index)));
                    }
                    failures.Add($"{font.Path}#{font.Index} [{font.Group}] {what}: {failure}");
                    break;
                }
            }
            font.Unload();
        }
        string summary = $"layout sanitize: {variants} corrupt variants of {fonts} faces, {failures.Count} faces mismatch native HarfBuzz {OracleNative.Version}; seed {Seed}, {Mutations} mutations per table";
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "native-layout-sanitize.txt"), [summary, "", .. failures]);
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(failures.Count == 0, summary + "\n" + string.Join('\n', failures.Take(20)));
    }

    private static uint[] Alphabet(Face face)
    {
        var set = new Set();
        face.CollectUnicodes(set);
        uint[] all = set.ToArray();
        return all.Length == 0 ? [0x41] : all;
    }

    private static string? Compare(byte[] data, int index, uint[] alphabet, Random random)
    {
        string native = LayoutApiDifferentialTests.NativeDigest(data, index);
        string managed;
        try
        {
            managed = LayoutApiDifferentialTests.ManagedDigest(new Face(data, index));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return "managed threw " + e.GetType().Name + ": " + e.Message;
        }
        if (native != managed)
        {
            string[] a = managed.Split('\n'), b = native.Split('\n');
            int i = 0;
            while (i < Math.Min(a.Length, b.Length) && a[i] == b[i])
            {
                i++;
            }
            string Trim(string[] l) => i < l.Length ? (l[i].Length > 200 ? l[i][..200] + "…" : l[i]) : "<end>";
            return $"layout digest line {i}: managed «{Trim(a)}» native «{Trim(b)}»";
        }
        using var nativeFont = new NativeFont(data, index);
        var managedFont = new ManagedFont(data, index);
        for (int k = 0; k < 3; k++)
        {
            var cps = new uint[random.Next(1, 9)];
            for (int j = 0; j < cps.Length; j++)
            {
                cps[j] = alphabet[random.Next(alphabet.Length)];
            }
            var request = new ShapeRequest(cps, k == 2 ? Direction.RightToLeft : Direction.Invalid, "en", ClusterLevel.MonotoneGraphemes, []);
            ShapedGlyph[] ng = nativeFont.Shape(request), mg = managedFont.Shape(request);
            if (!ng.AsSpan().SequenceEqual(mg))
            {
                return $"shaping {request.Unicodes}: native {string.Join(' ', ng)} managed {string.Join(' ', mg)}";
            }
        }
        return null;
    }

    private static int StableHash(string s)
    {
        int h = 29;
        foreach (char c in s)
        {
            h = unchecked((h * 31) + c);
        }
        return h;
    }

    private static readonly uint[] Interesting = [0, 1, 2, 3, 4, 0x7F, 0x80, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFF, 0x10000, 0xFFFFFF, 0x7FFFFFFF, 0xFFFFFFFF];

    private static uint Pick(Random r, uint old) => r.Next(4) switch
    {
        0 => Interesting[r.Next(Interesting.Length)],
        1 => old + (uint)r.Next(1, 9),
        2 => old - (uint)r.Next(1, 9),
        _ => (uint)r.Next(),
    };

    /// <summary>Copies of the font with GSUB, GPOS or GDEF cut short or with a field overwritten.</summary>
    private static IEnumerable<(string What, byte[] Data)> Variants(byte[] original, int index, Random r)
    {
        int dir = 0;
        if (original.Length >= 16 && BinaryPrimitives.ReadUInt32BigEndian(original) == 0x74746366)
        {
            dir = (int)BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(12 + (index * 4)));
        }
        int tables = BinaryPrimitives.ReadUInt16BigEndian(original.AsSpan(dir + 4));
        for (int i = 0; i < tables; i++)
        {
            int rec = dir + 12 + (i * 16);
            string tag = new Tag(BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(rec))).ToString();
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(rec + 8));
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(rec + 12));
            if (!LayoutTables.Contains(tag) || length < 4 || (long)offset + length > original.Length)
            {
                continue;
            }
            for (int m = 0; m < Mutations; m++)
            {
                byte[] d = (byte[])original.Clone();
                string what;
                switch (r.Next(5))
                {
                    case 0:
                        int cut = r.Next(0, length);
                        BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(rec + 12), (uint)cut);
                        what = $"{tag} cut to {cut}";
                        break;
                    case 1:
                        int at = offset + (r.Next(0, length / 2) * 2);
                        uint v = Pick(r, BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at))) & 0xFFFF;
                        BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(at), (ushort)v);
                        what = $"{tag} u16 @{at - offset}={v}";
                        break;
                    case 2:
                        int at32 = Math.Min(offset + (r.Next(0, length / 2) * 2), offset + length - 4);
                        uint v32 = Pick(r, BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at32)));
                        BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(at32), v32);
                        what = $"{tag} u32 @{at32 - offset}={v32}";
                        break;
                    case 3:
                        int at24 = Math.Min(offset + r.Next(0, length), offset + length - 3);
                        uint v24 = Pick(r, (uint)((d[at24] << 16) | (d[at24 + 1] << 8) | d[at24 + 2])) & 0xFFFFFF;
                        d[at24] = (byte)(v24 >> 16);
                        d[at24 + 1] = (byte)(v24 >> 8);
                        d[at24 + 2] = (byte)v24;
                        what = $"{tag} u24 @{at24 - offset}={v24}";
                        break;
                    default:
                        int at8 = offset + r.Next(0, length);
                        byte b = (byte)r.Next(256);
                        d[at8] = b;
                        what = $"{tag} u8 @{at8 - offset}={b}";
                        break;
                }
                yield return (what, d);
            }
        }
    }
}
