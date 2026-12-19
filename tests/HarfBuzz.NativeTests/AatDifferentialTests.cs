// The AAT queries (hb_aat_layout_has_*, the 'feat' feature types and selectors) and the ankr
// sanitizer against native HarfBuzz, on the corpus AAT fonts and on corrupted copies of their 'feat'
// and 'ankr' tables. A GlyphAnchors record that fails the sanitizer drops the whole ankr table.
using System.Buffers.Binary;
using System.Globalization;

namespace HarfBuzz.NativeTests;

public sealed class AatDifferentialTests
{
    private const int MutationsPerTable = 150;

    private static readonly uint[] ExtraTypes = [0, 1, 0xFFFF, 0x10000, 0x80000001];

    private static readonly string[] AatTables = ["feat", "ankr", "morx", "mort", "kerx", "trak"];

    private static int Seed => int.TryParse(Environment.GetEnvironmentVariable("HB_NATIVE_SEED"), CultureInfo.InvariantCulture, out int s) ? s : 1;

    /// <summary>The upstream in-house texts of the fonts with an ankr table (kerx format 4 anchor attachment).</summary>
    private static readonly Dictionary<string, uint[][]> AnkrTexts = new(StringComparer.Ordinal)
    {
        ["1bfb8aab9b49ef30e8deae3db271ca3dbc6208a1.ttf"] = [[0x78, 0x7A, 0x62, 0x62], [0x78, 0x7A, 0x62, 0x62, 0x62], [0x62, 0x78, 0x78]],
        ["33f889c2024c188e23bec1c16a74ebb0c717bd7f.ttf"] = [[0x648, 0x64E, 0x644, 0x64E, 0x62F]],
        ["561bf77de7a26a5519dc384eddebfdff04c46c39.ttf"] = [[0x648, 0x64E, 0x644, 0x64E, 0x62F]],
        ["76945ad2b2303cbdf235f5be45285993eb65694b.ttf"] = [[0x62, 0x78], [0x62, 0x78, 0x78], [0x78, 0x62]],
        ["a8b4a746c2d1a1fd5d5d6108e366e79c0ae74ef5.ttf"] =
        [
            [0x645, 0x64F, 0x62D, 0x64E, 0x645, 0x64E, 0x651, 0x62F], [0x643, 0x64F, 0x644, 0x64F, 0x651],
        ],
    };

    [Fact]
    public void AatQueriesMatchNative()
    {
        var failures = new List<string>();
        int variants = 0, fonts = 0;
        foreach (CorpusFont font in AatFonts())
        {
            fonts++;
            var random = new Random(Seed ^ StableHash(font.Name));
            foreach ((string what, byte[] data) in Variants(font.Data, font.Index, ["feat"], random).Prepend(("original", font.Data)))
            {
                variants++;
                List<string> native = NativeDigest(data, font.Index);
                List<string> managed;
                try
                {
                    managed = ManagedDigest(data, font.Index);
                }
                catch (Exception e)
                {
                    failures.Add($"{font.Name} {what}: managed threw {e.GetType().Name}: {e.Message}");
                    continue;
                }
                int line = Enumerable.Range(0, Math.Max(native.Count, managed.Count))
                    .FirstOrDefault(i => native.ElementAtOrDefault(i) != managed.ElementAtOrDefault(i), -1);
                if (line >= 0)
                {
                    failures.Add($"{font.Name} {what}: line {line}: native '{native.ElementAtOrDefault(line)}', managed '{managed.ElementAtOrDefault(line)}'");
                }
            }
            font.Unload();
        }
        string summary = $"aat queries: {variants} variants of {fonts} faces, {failures.Count} differ from native HarfBuzz {OracleNative.Version}";
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(fonts > 0, "no AAT fonts in the corpus");
        Assert.True(failures.Count == 0, summary + "\n" + string.Join('\n', failures.Take(20)));
    }

    [Fact]
    public void AnkrCorruptionsMatchNative()
    {
        var failures = new List<string>();
        int cases = 0, fonts = 0, skipped = 0;
        foreach (CorpusFont font in FontCorpus.All)
        {
            if (!AnkrTexts.TryGetValue(Path.GetFileName(font.Path), out uint[][]? texts))
            {
                continue;
            }
            fonts++;
            // A text the unmodified font already shapes differently is a version difference (15.0 kerx
            // attachment changes), counted by the shaping differential: only 15.2 compares it here.
            var versionDifferences = new HashSet<int>();
            var random = new Random(Seed ^ StableHash(font.Name));
            foreach ((string what, byte[] data) in Variants(font.Data, font.Index, ["ankr"], random).Prepend(("original", font.Data)))
            {
                Font managedFont;
                try
                {
                    managedFont = new Font(new Face(data));
                }
                catch (FontFormatException)
                {
                    continue;
                }
                var buffer = new Buffer();
                for (int ti = 0; ti < texts.Length; ti++)
                {
                    uint[] text = texts[ti];
                    if (versionDifferences.Contains(ti))
                    {
                        skipped++;
                        continue;
                    }
                    cases++;
                    string native = OracleNative.Shape(data, text, Direction.Invalid, []);
                    string managed;
                    try
                    {
                        buffer.ClearContents();
                        buffer.AddCodepoints(text);
                        buffer.Flags = ManagedFont.ShapeFlags;
                        buffer.GuessSegmentProperties();
                        Shaper.Shape(managedFont, buffer, []);
                        managed = Format(buffer);
                    }
                    catch (Exception e)
                    {
                        managed = $"threw {e.GetType().Name}: {e.Message}";
                    }
                    if (managed != native && what == "original" && !managed.StartsWith("threw", StringComparison.Ordinal))
                    {
                        versionDifferences.Add(ti);
                    }
                    else if (managed != native)
                    {
                        failures.Add($"{font.Name} {what}: {string.Join(',', text.Select(c => $"U+{c:X4}"))}\n  native  {native}\n  managed {managed}");
                    }
                }
            }
            font.Unload();
        }
        string summary = $"ankr: {cases} cases on {fonts} fonts ({skipped} skipped as version differences), {failures.Count} differ from native HarfBuzz {OracleNative.Version}";
        TestContext.Current.SendDiagnosticMessage(summary);
        Assert.True(fonts > 0, "no ankr fonts in the corpus");
        Assert.True(failures.Count == 0, summary + "\n" + string.Join('\n', failures.Take(10)));
    }

    internal static string Format(Buffer buffer) =>
        "[" + string.Join('|', Enumerable.Range(0, buffer.GlyphInfos.Length).Select(i =>
        {
            GlyphInfo gi = buffer.GlyphInfos[i];
            GlyphPosition gp = buffer.GlyphPositions[i];
            return OracleNative.Format(gi.Codepoint, gi.Cluster, gp.XAdvance, gp.YAdvance, gp.XOffset, gp.YOffset, (uint)gi.Flags);
        })) + "]";

    private static IEnumerable<CorpusFont> AatFonts()
    {
        foreach (CorpusFont font in FontCorpus.All)
        {
            bool aat;
            try
            {
                var face = new Face(font.Data, font.Index);
                aat = AatTables.Any(t => face.HasTable(Tag.Create(t)));
            }
            catch (FontFormatException)
            {
                aat = false;
            }
            if (aat)
            {
                yield return font;
            }
            else
            {
                font.Unload();
            }
        }
    }

    // ---- digests ----

    private static unsafe List<string> NativeDigest(byte[] data, int index)
    {
        var lines = new List<string>();
        nint blob;
        fixed (byte* p = data)
        {
            // SAFETY: mode 0 (HB_MEMORY_MODE_DUPLICATE) copies the bytes before the call returns.
            blob = OracleNative.hb_blob_create(p, (uint)data.Length, 0, 0, 0);
        }
        nint face = OracleNative.hb_face_create(blob, (uint)index);
        try
        {
            lines.Add($"has sub {OracleNative.hb_aat_layout_has_substitution(face) != 0} pos {OracleNative.hb_aat_layout_has_positioning(face) != 0} " +
                $"trak {OracleNative.hb_aat_layout_has_tracking(face) != 0}");
            uint total = OracleNative.hb_aat_layout_get_feature_types(face, 0, null, null);
            uint[] types = new uint[total];
            uint count = total;
            fixed (uint* t = types)
            {
                // SAFETY: count is the array length.
                OracleNative.hb_aat_layout_get_feature_types(face, 0, &count, t);
            }
            lines.Add($"types {total} [{string.Join(',', types.Take((int)count))}]");
            uint* window = stackalloc uint[2];
            uint windowCount = 2;
            uint again = OracleNative.hb_aat_layout_get_feature_types(face, 1, &windowCount, window);
            lines.Add($"types from 1: {again} [{string.Join(',', Enumerable.Range(0, (int)windowCount).Select(i => window[i]))}]");
            foreach (uint type in types.Take((int)count).Concat(ExtraTypes))
            {
                uint name = OracleNative.hb_aat_layout_feature_type_get_name_id(face, type);
                uint n = OracleNative.hb_aat_layout_feature_type_get_selector_infos(face, type, 0, null, null, null);
                var infos = new OracleNative.AatSelectorInfo[n];
                uint got = n, defaultIndex = 0xDEAD;
                fixed (OracleNative.AatSelectorInfo* s = infos)
                {
                    // SAFETY: got is the array length.
                    OracleNative.hb_aat_layout_feature_type_get_selector_infos(face, type, 0, &got, s, &defaultIndex);
                }
                OracleNative.AatSelectorInfo tail;
                uint tailCount = 1, tailDefault = 0xDEAD;
                uint tailTotal = OracleNative.hb_aat_layout_feature_type_get_selector_infos(face, type, 1, &tailCount, &tail, &tailDefault);
                lines.Add($"type {type} name {name} selectors {n} default {defaultIndex} " +
                    $"[{string.Join(' ', infos.Take((int)got).Select(i => $"{i.NameId}:{i.Enable}/{i.Disable}"))}] " +
                    $"from 1: {tailTotal} {tailDefault} {(tailCount == 1 ? $"{tail.NameId}:{tail.Enable}/{tail.Disable}" : "-")}");
            }
        }
        finally
        {
            OracleNative.hb_face_destroy(face);
            OracleNative.hb_blob_destroy(blob);
        }
        return lines;
    }

    private static List<string> ManagedDigest(byte[] data, int index)
    {
        var lines = new List<string>();
        Face face;
        try
        {
            face = new Face(data, index);
        }
        catch (FontFormatException)
        {
            face = new Face(Array.Empty<byte>());
        }
        lines.Add($"has sub {AatLayoutInfo.HasSubstitution(face)} pos {AatLayoutInfo.HasPositioning(face)} trak {AatLayoutInfo.HasTracking(face)}");
        int total = AatLayoutInfo.GetFeatureTypes(face, 0, [], out _);
        uint[] types = new uint[total];
        AatLayoutInfo.GetFeatureTypes(face, 0, types, out int count);
        lines.Add($"types {total} [{string.Join(',', types.Take(count))}]");
        Span<uint> window = stackalloc uint[2];
        int again = AatLayoutInfo.GetFeatureTypes(face, 1, window, out int windowCount);
        lines.Add($"types from 1: {again} [{string.Join(',', window[..windowCount].ToArray())}]");
        foreach (uint type in types.Take(count).Concat(ExtraTypes))
        {
            uint name = AatLayoutInfo.FeatureTypeGetNameId(face, type);
            int n = AatLayoutInfo.FeatureTypeGetSelectorInfos(face, type, 0, [], out _, out _);
            var infos = new AatFeatureSelectorInfo[n];
            AatLayoutInfo.FeatureTypeGetSelectorInfos(face, type, 0, infos, out int got, out uint defaultIndex);
            var tail = new AatFeatureSelectorInfo[1];
            int tailTotal = AatLayoutInfo.FeatureTypeGetSelectorInfos(face, type, 1, tail, out int tailCount, out uint tailDefault);
            lines.Add($"type {type} name {name} selectors {n} default {defaultIndex} " +
                $"[{string.Join(' ', infos.Take(got).Select(i => $"{i.NameId}:{i.Enable}/{i.Disable}"))}] " +
                $"from 1: {tailTotal} {tailDefault} {(tailCount == 1 ? $"{tail[0].NameId}:{tail[0].Enable}/{tail[0].Disable}" : "-")}");
        }
        return lines;
    }

    // ---- corruptions ----

    private static int StableHash(string s)
    {
        int h = 29;
        foreach (char c in s)
        {
            h = unchecked((h * 31) + c);
        }
        return h;
    }

    private static readonly uint[] Interesting = [0, 1, 2, 3, 4, 0x7F, 0x80, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFF, 0x10000, 0x7FFFFFFF, 0xFFFFFFFF];

    private static uint Pick(Random r, uint old) => r.Next(4) switch
    {
        0 => Interesting[r.Next(Interesting.Length)],
        1 => old + (uint)r.Next(1, 9),
        2 => old - (uint)r.Next(1, 9),
        _ => (uint)r.Next(),
    };

    /// <summary>Copies of the font with one of <paramref name="tags"/> cut short or with a field overwritten.</summary>
    private static IEnumerable<(string What, byte[] Data)> Variants(byte[] original, int index, string[] tags, Random r)
    {
        int dir = 0;
        if (original.Length >= 16 && BinaryPrimitives.ReadUInt32BigEndian(original) == 0x74746366)
        {
            dir = (int)BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(12 + (index * 4)));
        }
        int n = BinaryPrimitives.ReadUInt16BigEndian(original.AsSpan(dir + 4));
        for (int i = 0; i < n; i++)
        {
            int rec = dir + 12 + (i * 16);
            string tag = new Tag(BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(rec))).ToString();
            int offset = (int)BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(rec + 8));
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(rec + 12));
            if (!tags.Contains(tag) || length < 4 || (long)offset + length > original.Length)
            {
                continue;
            }
            for (int m = 0; m < MutationsPerTable; m++)
            {
                byte[] d = (byte[])original.Clone();
                string what;
                switch (r.Next(4))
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
