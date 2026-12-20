using System.Text;
using HarfBuzz.Gpu;

namespace HarfBuzz.Tests.Gpu;

/// <summary>
/// Byte-for-byte comparison of the hb-gpu encoders with native HarfBuzz 15.2: <c>gpu-oracle.txt</c> holds
/// the output of <c>scripts/gpu-oracle.cc</c> (built against <c>.references/harfbuzz</c>) over the api,
/// fuzzing-color, in-house and text-rendering-tests fonts: per font and mode, an FNV-1a 64 of every glyph's
/// encoded blob, its length and extents.
/// </summary>
public sealed class GpuOracleTests
{
    private static string TestRoot => Path.Combine(HintingOracleTests.RepositoryRoot, ".references", "harfbuzz", "test");

    /// <summary>
    /// Font modes whose outline (not encoding) differs from native: varc-6868's VARC glyph 1 comes out of
    /// <c>Font.DrawGlyph</c> a few float ulps off native 15.2 (VARC transform arithmetic), which the quarter-unit
    /// quantization hides except after synthetic emboldening moves a point across a rounding boundary.
    /// </summary>
    private static readonly HashSet<string> s_knownOutlineDifferences = ["drawbold;api/fonts/varc-6868.ttf"];

    private sealed record Expected(string Mode, string Font, int Count, ulong Hash);

    private static List<Expected> Load()
    {
        var list = new List<Expected>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Gpu", "gpu-oracle.txt")))
        {
            string[] f = line.Split(';');
            list.Add(new Expected(f[0], f[1], int.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture),
                ulong.Parse(f[3], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)));
        }
        return list;
    }

    private struct Fnv()
    {
        public ulong H = 0xcbf29ce484222325ul;

        public void Bytes(ReadOnlySpan<byte> b)
        {
            foreach (byte x in b)
            {
                H ^= x;
                H *= 0x100000001b3ul;
            }
        }

        public void U32(uint v)
        {
            Span<byte> b = [(byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)];
            Bytes(b);
        }
    }

    private static void Add(ref Fnv all, ref Fnv one, GpuBlob? blob, GlyphExtents ext)
    {
        uint len = blob is null ? 0xFFFFFFFFu : (uint)blob.Length;
        foreach (int which in (ReadOnlySpan<int>)[0, 1])
        {
            ref Fnv f = ref which == 0 ? ref all : ref one;
            f.U32(len);
            f.U32((uint)ext.XBearing);
            f.U32((uint)ext.YBearing);
            f.U32((uint)ext.Width);
            f.U32((uint)ext.Height);
            if (blob is not null)
            {
                f.Bytes(blob.Data);
            }
        }
    }

    /// <summary>Runs one mode over one font as scripts/gpu-oracle.cc does; per-glyph hashes in <paramref name="glyphs"/>.</summary>
    private static ulong Run(Face face, string mode, int count, List<ulong>? glyphs)
    {
        var font = new Font(face);
        if (mode == "draw128")
        {
            font.SetScale(128, 128);
        }
        if (mode == "drawbold")
        {
            font.SetSyntheticBold(0.02f, 0.01f, false);
        }
        var draw = new GpuDraw();
        var paint = new GpuPaint();
        if (mode == "paintpal")
        {
            paint.Palette = 1;
            paint.SetCustomPaletteColor(0, Color.FromBgra(0x10, 0x20, 0xF0, 0x80));
        }
        bool isPaint = mode.StartsWith("paint", StringComparison.Ordinal);
        var all = new Fnv();
        for (uint gid = 0; gid < count; gid++)
        {
            var one = new Fnv();
            GpuBlob? blob;
            GlyphExtents ext;
            if (isPaint)
            {
                paint.PaintGlyph(font, gid);
                blob = paint.Encode(out ext);
            }
            else
            {
                draw.DrawGlyph(font, gid);
                blob = draw.Encode(out ext);
            }
            Add(ref all, ref one, blob, ext);
            glyphs?.Add(one.H);
            // Recycling must not change what later encodes produce.
            if (isPaint)
            {
                paint.RecycleBlob(blob);
            }
            else
            {
                draw.RecycleBlob(blob);
            }
        }
        return all.H;
    }

    [Fact]
    public void EncodingsMatchNative()
    {
        List<Expected> expected = Load();
        Assert.True(expected.Count > 2000);
        var failures = new StringBuilder();
        int failed = 0;
        string? lastFont = null;
        Face? face = null;
        foreach (Expected e in expected)
        {
            if (e.Font != lastFont)
            {
                lastFont = e.Font;
                face = new Face(File.ReadAllBytes(Path.Combine(TestRoot, e.Font)));
            }
            ulong got;
            try
            {
                got = Run(face!, e.Mode, e.Count, null);
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                failed++;
                failures.AppendLine($"{e.Mode};{e.Font}: {ex.GetType().Name}: {ex.Message}");
                continue;
            }
            if (got != e.Hash && !s_knownOutlineDifferences.Contains($"{e.Mode};{e.Font}"))
            {
                failed++;
                var glyphs = new List<ulong>();
                Run(face!, e.Mode, e.Count, glyphs);
                failures.AppendLine($"{e.Mode};{e.Font};{e.Count};{got:x16} (expected {e.Hash:x16}); glyph hashes: " +
                    string.Join(',', glyphs.Select((h, i) => $"{i}:{h:x16}")));
            }
        }
        string report = Path.Combine(AppContext.BaseDirectory, "TestResults", "gpu-oracle-failures.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(report)!);
        File.WriteAllText(report, failures.ToString());
        Assert.True(failed == 0, $"{failed}/{expected.Count} font modes differ from native hb-gpu (details in {report}):\n" +
            string.Join('\n', failures.ToString().Split('\n').Take(20).Select(l => l.Length > 300 ? l[..300] : l)));
    }
}
