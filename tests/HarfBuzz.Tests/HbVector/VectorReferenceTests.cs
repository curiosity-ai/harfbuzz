using System.Globalization;
using System.IO.Compression;
using System.Text;
using HarfBuzz.Tests.HbRaster;
using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>
/// hb-vector's SVG and PDF output against HarfBuzz 15.2 (<c>scripts/vector-oracle/vectordump.c</c>
/// built against <c>.references/harfbuzz</c> with zlib): every glyph of the fonts in
/// <c>scripts/raster-oracle/fonts.txt</c> is drawn and painted, upright with set extents and sheared
/// with expanding extents, and the document's length, FNV-1a hash and the budget left must be equal.
/// Documents with deflated image streams are compared by <see cref="CanonicalHash"/>.
/// </summary>
public sealed class VectorReferenceTests
{
    private static string ReferencePath => Path.Combine(AppContext.BaseDirectory, "VectorReference.txt");

    private static string TestRoot => Path.Combine(HintingOracleTests.RepositoryRoot, ".references", "harfbuzz", "test");

    public static TheoryData<string> Sections()
    {
        var data = new TheoryData<string>();
        foreach (string line in File.ReadLines(ReferencePath))
        {
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                data.Add(line[2..]);
            }
        }
        return data;
    }

    private const ulong FnvBasis = 1469598103934665603UL;

    private static ulong Fnv(ReadOnlySpan<byte> p, ulong h)
    {
        foreach (byte b in p)
        {
            h ^= b;
            h *= 1099511628211UL;
        }
        return h;
    }

    private static ReadOnlySpan<byte> DeflatedKey => "/Filter /FlateDecode\n/Length "u8;

    /// <summary>
    /// zlib's <c>compress2</c> and the runtime's deflater produce different bytes for the same image
    /// data: hash the inflated data in place of each deflated stream and its <c>/Length</c>, and stop
    /// at the xref table, whose offsets move with the stream sizes.
    /// </summary>
    internal static ulong CanonicalHash(ReadOnlySpan<byte> p)
    {
        ReadOnlySpan<byte> kw = " >>\nstream\n"u8;
        int end = p.LastIndexOf("\nxref\n"u8);
        if (end < 0)
        {
            end = p.Length;
        }
        ulong h = FnvBasis;
        int pos = 0;
        while (pos < end)
        {
            int i = p[pos..end].IndexOf(DeflatedKey);
            if (i < 0)
            {
                break;
            }
            i += pos;
            h = Fnv(p[pos..(i + DeflatedKey.Length)], h);
            int j = i + DeflatedKey.Length;
            int digits = j;
            while (char.IsAsciiDigit((char)p[j]))
            {
                j++;
            }
            int len = int.Parse(Encoding.ASCII.GetString(p[digits..j]), CultureInfo.InvariantCulture);
            h = Fnv(p.Slice(j, kw.Length), h);
            j += kw.Length;
            using (var z = new ZLibStream(new MemoryStream(p.Slice(j, len).ToArray()), CompressionMode.Decompress))
            {
                var ms = new MemoryStream();
                z.CopyTo(ms);
                h = Fnv(ms.ToArray(), h);
            }
            pos = j + len;
        }
        return Fnv(p[pos..end], h);
    }

    private static string Dump(string tag, uint gid, bool ok, byte[]? doc, long budget)
    {
        ReadOnlySpan<byte> p = doc ?? [];
        if (p.IndexOf(DeflatedKey[..^1]) >= 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{tag};{gid};{(ok ? 1 : 0)};z;{CanonicalHash(p):x16};{budget}");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{tag};{gid};{(ok ? 1 : 0)};{p.Length};{Fnv(p, FnvBasis):x16};{budget}");
    }

    internal static List<string> Run(string fontPath, int size, int maxGlyphs)
    {
        var font = new Font(new Face(File.ReadAllBytes(fontPath)));
        font.SetScale(size * 64, size * 64);
        int n = Math.Min(font.Face.GlyphCount, maxGlyphs);
        var lines = new List<string>();
        foreach (VectorFormat format in new[] { VectorFormat.Svg, VectorFormat.Pdf })
        {
            char f = format == VectorFormat.Pdf ? 'p' : 's';
            VectorDraw d = VectorDraw.CreateOrFail(format)!;
            VectorPaint p = VectorPaint.CreateOrFail(format)!;
            for (int variant = 0; variant < 2; variant++)
            {
                for (uint g = 0; g < n; g++)
                {
                    float[] t = variant == 0 ? [1, 0, 0, 1, 0, 0] : [0.9f, 0.3f, -0.2f, 1.1f, 5.5f * 64, -3.25f * 64];
                    VectorExtentsMode mode = variant != 0 ? VectorExtentsMode.Expand : VectorExtentsMode.None;
                    bool has = font.TryGetGlyphExtents(g, out GlyphExtents ge);
                    Color background = variant != 0 ? Color.FromBgra(0x10, 0x20, 0x30, 0x40) : Color.FromBgra(0, 0, 0, 0);

                    d.SetScaleFactor(64, 64);
                    d.SetTransform(t[0], t[1], t[2], t[3], t[4], t[5]);
                    d.Precision = variant != 0 ? 3u : 2u;
                    d.Background = background;
                    if (variant == 0)
                    {
                        if (has)
                        {
                            d.SetGlyphExtents(ge);
                        }
                        else
                        {
                            d.SetExtents(new VectorExtents(-4, -4, 8, 8));
                        }
                    }
                    bool ok = d.DrawGlyphOrFail(font, g, mode);
                    long rem = d.BudgetRemaining;
                    lines.Add(Dump($"{f}d{variant}", g, ok, d.Render(), rem));
                    d.Clear();

                    p.SetScaleFactor(64, 64);
                    p.SetTransform(t[0], t[1], t[2], t[3], t[4], t[5]);
                    p.Precision = variant != 0 ? 3u : 2u;
                    p.Foreground = variant != 0 ? Color.FromBgra(0x80, 0x40, 0x20, 0xC0) : Color.FromBgra(0, 0, 0, 255);
                    p.Background = background;
                    if (variant == 0)
                    {
                        if (has)
                        {
                            p.SetGlyphExtents(ge);
                        }
                        else
                        {
                            p.SetExtents(new VectorExtents(-4, -4, 8, 8));
                        }
                    }
                    ok = p.PaintGlyphOrFail(font, g, mode);
                    rem = p.BudgetRemaining;
                    lines.Add(Dump($"{f}p{variant}", g, ok, p.Render(), rem));
                    p.Clear();
                }
            }
        }
        return lines;
    }

    [Theory]
    [MemberData(nameof(Sections))]
    public void MatchesHarfBuzz(string section)
    {
        string[] all = File.ReadAllLines(ReferencePath);
        int start = Array.IndexOf(all, "# " + section) + 1;
        int end = start;
        while (end < all.Length && !all[end].StartsWith("# ", StringComparison.Ordinal))
        {
            end++;
        }
        string[] parts = section.Split(' ');
        List<string> actual = Run(Path.Combine(TestRoot, parts[0]), int.Parse(parts[1], CultureInfo.InvariantCulture), 160);
        var diffs = new StringBuilder();
        int count = 0;
        for (int i = 0; i < Math.Max(actual.Count, end - start); i++)
        {
            string exp = start + i < end ? all[start + i] : "(none)";
            string act = i < actual.Count ? actual[i] : "(none)";
            if (exp != act && count++ < 20)
            {
                diffs.AppendLine(CultureInfo.InvariantCulture, $"expected {exp}\n  actual {act}");
            }
        }
        Assert.True(count == 0, $"{count} of {end - start} differ:\n{diffs}");
    }
}
