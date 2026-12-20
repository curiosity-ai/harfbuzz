using System.Globalization;
using System.Text;
using HarfBuzz.Raster;

namespace HarfBuzz.Tests.HbRaster;

/// <summary>
/// hb-raster's draw and paint output against HarfBuzz 15.2 (<c>scripts/raster-oracle/rasterdump.c</c>
/// built against <c>.references/harfbuzz</c> with libpng): for every glyph of the fonts in
/// <c>scripts/raster-oracle/fonts.txt</c>, at an upright and a sheared transform, the image extents,
/// an FNV-1a hash of the pixels and the budget left must be equal.
/// </summary>
public sealed class RasterReferenceTests
{
    private static string ReferencePath => Path.Combine(AppContext.BaseDirectory, "RasterReference.txt");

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

    private static ulong Fnv(ReadOnlySpan<byte> p, ulong h)
    {
        foreach (byte b in p)
        {
            h ^= b;
            h *= 1099511628211UL;
        }
        return h;
    }

    private static string Dump(string tag, uint gid, bool ok, RasterImage? img, long budget)
    {
        if (img is null)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{tag};{gid};{(ok ? 1 : 0)};null;{budget}");
        }
        RasterExtents e = img.Extents;
        uint bpp = img.Format == RasterFormat.Bgra32 ? 4u : 1u;
        ulong h = 1469598103934665603UL;
        for (uint y = 0; y < e.Height; y++)
        {
            h = Fnv(img.Buffer.Slice((int)(y * e.Stride), (int)(e.Width * bpp)), h);
        }
        return string.Create(CultureInfo.InvariantCulture,
            $"{tag};{gid};{(ok ? 1 : 0)};{e.XOrigin} {e.YOrigin} {e.Width} {e.Height} {e.Stride};{h:x16};{budget}");
    }

    internal static List<string> Run(string fontPath, int size, int maxGlyphs)
    {
        var font = new Font(new Face(File.ReadAllBytes(fontPath)));
        font.SetScale(size * 64, size * 64);
        int n = Math.Min(font.Face.GlyphCount, maxGlyphs);
        var d = RasterDraw.CreateOrFail()!;
        var p = RasterPaint.CreateOrFail()!;
        var lines = new List<string>();
        for (int variant = 0; variant < 2; variant++)
        {
            for (uint g = 0; g < n; g++)
            {
                float[] t = variant == 0 ? [1, 0, 0, 1, 0, 0] : [0.9f, 0.3f, -0.2f, 1.1f, 5.5f * 64, -3.25f * 64];
                bool has = font.TryGetGlyphExtents(g, out GlyphExtents ge);
                d.SetScaleFactor(64, 64);
                d.SetTransform(t[0], t[1], t[2], t[3], t[4], t[5]);
                if (has)
                {
                    d.SetGlyphExtents(ge);
                }
                bool ok = d.DrawGlyphOrFail(font, g);
                long rem = d.BudgetRemaining;
                RasterImage? img = d.Render();
                lines.Add(Dump("d" + variant, g, ok, img, rem));
                d.RecycleImage(img);

                p.SetScaleFactor(64, 64);
                p.SetTransform(t[0], t[1], t[2], t[3], t[4], t[5]);
                p.Foreground = Color.FromBgra(0x80, 0x40, 0x20, 0xC0);
                if (has)
                {
                    p.SetGlyphExtents(ge);
                }
                else
                {
                    p.SetExtents(new RasterExtents(-4, -4, 8, 8, 0));
                }
                p.PaintGlyph(font, g);
                rem = p.BudgetRemaining;
                img = p.Render();
                lines.Add(Dump("p" + variant, g, true, img, rem));
                p.RecycleImage(img);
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
        List<string> actual = Run(Path.Combine(TestRoot, parts[0]), int.Parse(parts[1], CultureInfo.InvariantCulture), 400);
        var diffs = new StringBuilder();
        int count = 0;
        for (int i = 0; i < Math.Max(actual.Count, end - start); i++)
        {
            string exp = start + i < end ? all[start + i] : "(none)";
            string act = i < actual.Count ? actual[i] : "(none)";
            if (exp != act)
            {
                if (count++ < 20)
                {
                    diffs.AppendLine(CultureInfo.InvariantCulture, $"expected {exp}\n  actual {act}");
                }
            }
        }
        Assert.True(count == 0, $"{count} of {end - start} differ:\n{diffs}");
    }
}
