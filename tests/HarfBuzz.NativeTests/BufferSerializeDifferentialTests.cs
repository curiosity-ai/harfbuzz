// Differential tests of hb_buffer_deserialize_{glyphs,unicode} and hb_buffer_serialize (text and JSON)
// against native HarfBuzz, on the upstream test strings, all their prefixes and random mutations.
using System.Runtime.InteropServices;
using System.Text;

namespace HarfBuzz.NativeTests;

internal static unsafe partial class OracleNative
{
    [LibraryImport(Lib)]
    public static partial int hb_buffer_deserialize_glyphs(nint buffer, byte* buf, int len, byte** end, nint font, uint format);

    [LibraryImport(Lib)]
    public static partial int hb_buffer_deserialize_unicode(nint buffer, byte* buf, int len, byte** end, uint format);

    [LibraryImport(Lib)]
    public static partial uint hb_buffer_get_length(nint buffer);

    [LibraryImport(Lib)]
    public static partial uint hb_buffer_get_content_type(nint buffer);

    [LibraryImport(Lib)]
    public static partial int hb_buffer_has_positions(nint buffer);

    [LibraryImport(Lib)]
    public static partial uint hb_buffer_serialize(nint buffer, uint start, uint end, byte* buf, uint size, uint* consumed, nint font, uint format, uint flags);
}

public sealed class BufferSerializeDifferentialTests
{
    private static readonly string[] s_seeds =
    [
        "<U+0640=0|U+0635=1>", "[{\"u\":1600,\"cl\":0},{\"u\":1589,\"cl\":1}]", "<U+0041=0|U+0042=?>",
        "[1=0@2,3+4,5|2=1+6]", "[{\"g\":1,\"cl\":0,\"dx\":2,\"dy\":3,\"ax\":4,\"ay\":5},{\"g\":2,\"cl\":1}]",
        "[gid1=0+10#3<1,2,3,4>|uni0041=1]", "[{\"g\":\"gid7\",\"fl\":1,\"xb\":-1,\"yb\":2,\"w\":3,\"h\":-4}]",
        " [ {\"u\" : 65 , \"cl\":3} , {\"u\":66} ] ", "<u0041|U+1F600=12>", "[1=4294967295|2=-1+2147483647,-2147483648]",
        "[a\\=b=0|c\\|d]", "[{\"u\":65},?]", "[5@-0,0]", "[05=00]", "[1=0|2=4294967296]",
    ];

    private const string Alphabet = "[]{}<>|=@+,#:\"\\ U+u0123456789abcdefgixlhwy-AzZ\t?";

    private static IEnumerable<string> Inputs()
    {
        var rng = new Random(20261220);
        foreach (string seed in s_seeds)
        {
            for (int n = 0; n <= seed.Length; n++)
            {
                yield return seed[..n];
            }
            for (int k = 0; k < 200; k++)
            {
                var sb = new StringBuilder(seed);
                for (int e = rng.Next(1, 4); e > 0; e--)
                {
                    int at = rng.Next(sb.Length + 1);
                    switch (rng.Next(3))
                    {
                        case 0:
                            sb.Insert(at, Alphabet[rng.Next(Alphabet.Length)]);
                            break;
                        case 1 when at < sb.Length:
                            sb.Remove(at, 1);
                            break;
                        default:
                            if (at < sb.Length)
                            {
                                sb[at] = Alphabet[rng.Next(Alphabet.Length)];
                            }
                            break;
                    }
                }
                yield return sb.ToString();
            }
        }
    }

    private static string Describe(Buffer b, bool ret, int consumed)
    {
        var sb = new StringBuilder($"{ret} {consumed} {(int)b.ContentType} {b.HasPositions} {b.Length}:");
        for (int i = 0; i < b.Length; i++)
        {
            GlyphInfo g = b.GlyphInfos[i];
            sb.Append($" {g.Codepoint}/{g.Cluster}/{g.Mask}");
            if (b.HasPositions)
            {
                GlyphPosition p = b.GlyphPositions[i];
                sb.Append($"@{p.XOffset},{p.YOffset}+{p.XAdvance},{p.YAdvance}");
            }
        }
        foreach (SerializeFormat f in new[] { SerializeFormat.Text, SerializeFormat.Json })
        {
            foreach (SerializeFlags flags in new[] { SerializeFlags.Default, SerializeFlags.NoGlyphNames | SerializeFlags.GlyphFlags, SerializeFlags.NoAdvances | SerializeFlags.NoClusters })
            {
                char[] buf = new char[4096];
                int items = b.Serialize(0, b.Length, buf, out int n, null, f, flags);
                sb.Append($" | {items} {new string(buf, 0, n)}");
            }
        }
        return sb.ToString();
    }

    private static unsafe string DescribeNative(nint b, bool ret, int consumed)
    {
        uint len = OracleNative.hb_buffer_get_length(b);
        bool hasPos = OracleNative.hb_buffer_has_positions(b) != 0;
        uint ct = OracleNative.hb_buffer_get_content_type(b);
        var sb = new StringBuilder($"{ret} {consumed} {ct} {hasPos} {len}:");
        uint n;
        var info = OracleNative.hb_buffer_get_glyph_infos(b, &n);
        for (int i = 0; i < len; i++)
        {
            sb.Append($" {info[i].Codepoint}/{info[i].Cluster}/{info[i].Mask}");
            if (hasPos)
            {
                var p = OracleNative.hb_buffer_get_glyph_positions(b, &n);
                sb.Append($"@{p[i].XOffset},{p[i].YOffset}+{p[i].XAdvance},{p[i].YAdvance}");
            }
        }
        byte* serialized = stackalloc byte[4096];
        foreach (SerializeFormat f in new[] { SerializeFormat.Text, SerializeFormat.Json })
        {
            foreach (SerializeFlags flags in new[] { SerializeFlags.Default, SerializeFlags.NoGlyphNames | SerializeFlags.GlyphFlags, SerializeFlags.NoAdvances | SerializeFlags.NoClusters })
            {
                uint c = 0;
                uint items = OracleNative.hb_buffer_serialize(b, 0, len, serialized, 4096, &c, 0, (uint)f, (uint)flags);
                sb.Append($" | {items} {Encoding.ASCII.GetString(serialized, (int)c)}");
            }
        }
        return sb.ToString();
    }

    [Fact]
    public unsafe void DeserializeAndSerializeMatchNative()
    {
        // These APIs changed after 15.0 (metrics fallbacks, STAT, glyph-name escaping...); compare with 15.2 only.
        Assert.SkipUnless(OracleNative.Version.StartsWith("15.2", StringComparison.Ordinal), $"needs HB_ORACLE_LIB = HarfBuzz 15.2 (have {OracleNative.Version})");
        var failures = new List<string>();
        int count = 0;
        foreach (string input in Inputs())
        {
            byte[] bytes = Encoding.ASCII.GetBytes(input);
            foreach (SerializeFormat format in new[] { SerializeFormat.Text, SerializeFormat.Json })
            {
                for (int glyphs = 0; glyphs < 2; glyphs++)
                {
                    count++;
                    var managed = new Buffer();
                    bool ret = glyphs != 0
                        ? managed.DeserializeGlyphs(input, out int consumed, null, format)
                        : managed.DeserializeUnicode(input, out consumed, format);
                    string m = Describe(managed, ret, consumed);
                    nint native = OracleNative.hb_buffer_create();
                    string n;
                    fixed (byte* p = bytes)
                    {
                        byte* end = p;
                        bool nret = glyphs != 0
                            ? OracleNative.hb_buffer_deserialize_glyphs(native, p, bytes.Length, &end, 0, (uint)format) != 0
                            : OracleNative.hb_buffer_deserialize_unicode(native, p, bytes.Length, &end, (uint)format) != 0;
                        n = DescribeNative(native, nret, (int)(end - p));
                    }
                    OracleNative.hb_buffer_destroy(native);
                    if (m != n)
                    {
                        failures.Add($"{format} {(glyphs != 0 ? "glyphs" : "unicode")} «{input}»\n  managed {m}\n  native  {n}");
                    }
                }
            }
        }
        TestContext.Current.SendDiagnosticMessage($"buffer (de)serialization: {count} cases, {failures.Count} mismatch native HarfBuzz {OracleNative.Version}");
        Assert.True(failures.Count == 0, string.Join('\n', failures.Take(10)));
    }
}
