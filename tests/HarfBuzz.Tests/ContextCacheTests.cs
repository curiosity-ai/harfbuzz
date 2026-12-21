using System.Text;
using HarfBuzz.OT.Layout;

namespace HarfBuzz.Tests;

/// <summary>
/// The (Chain)ContextFormat2 caches (HarfBuzz's mapping caches for input/lookahead classes, the per-rule-set
/// first-class digests and the hot subtable's class cache in the syllable byte) must not change shaping:
/// random strings over each font's characters shape the same with and without them. Likewise the Indic plan's
/// consonant position cache.
/// </summary>
public sealed class ContextCacheTests
{
    private static string Shape => Path.Combine(HintingOracleTests.RepositoryRoot, ".references", "harfbuzz", "test", "shape", "data");

    public static TheoryData<string> Fonts() =>
    [
        // Arabic with 52 ChainContextFormat2 subtables (the hot subtable cache applies in GSUB and GPOS).
        "in-house/fonts/NotoNastaliqUrdu-Regular.ttf",
        "text-rendering-tests/fonts/TestShapeAran.ttf",
        // USE and Indic: syllables are in use during GSUB, so only the mapping caches and digests apply there.
        "text-rendering-tests/fonts/TestShapeLana.ttf",
        "text-rendering-tests/fonts/NotoSansKannada-Regular.ttf",
        "in-house/fonts/f70f345188472b93f565d1d7fae8c668dd6a3244.ttf",
        "in-house/fonts/3e46c3b84c1370a06594736c7f8acebf810bbb3b.ttf",
        "aots/fonts/gsub_chaining2_multiple_subrules_f1.otf",
        "aots/fonts/gpos_chaining2_multiple_subrules_f1.otf",
        "aots/fonts/gsub_context2_multiple_subrules_f1.otf",
        "aots/fonts/gpos_context2_successive_f1.otf",
        // Installed fonts with many format 2 subtables (skipped when missing).
        "/usr/share/fonts/truetype/noto/NotoSansDevanagari-Regular.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansMyanmar-Regular.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansGrantha-Regular.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansNewa-Regular.ttf",
    ];

    /// <summary>
    /// A glyph substituted while the hot subtable's cache is in use gets its class looked up again: the second "a"
    /// sees the "b" before it as a backtrack glyph of class B, not the class cached for the "a" it replaced
    /// (scripts/make-context-cache-test-font.py; native HarfBuzz gives x b d).
    /// </summary>
    [Fact]
    public void SubstitutedGlyphsLeaveTheClassCache()
    {
        var font = new Font(new Face(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "ShapingFonts", "ContextClassCacheTest.ttf"))));
        var buffer = new Buffer();
        Assert.Equal("1=0#0@0,0+500,0 3=1#0@0,0+500,0 4=2#1@0,0+500,0 ", ShapeToString(font, buffer, "xaa", BufferFlags.Default, disableCaches: false));
        Assert.Equal("1=0#0@0,0+500,0 3=1#0@0,0+500,0 4=2#1@0,0+500,0 ", ShapeToString(font, buffer, "xaa", BufferFlags.Default, disableCaches: true));
    }

    /// <summary>
    /// HarfBuzz tests a rule set's first-class digest right after the first glyph, before it looks at the second, so a
    /// skippable second glyph (here a default ignorable) does not send the match down the slow path, and the miss marks
    /// the first two glyphs unsafe to concat. The digests live in HarfBuzz's external caches, which only the first 8
    /// subtables of a lookup get; they are part of the output, so disabling the class caches keeps them. Expected
    /// output from HarfBuzz 15.2 (installed font, skipped when missing).
    /// </summary>
    [Fact]
    public void RuleSetDigestIsTestedBeforeTheSecondGlyph()
    {
        const string path = "/usr/share/fonts/truetype/noto/NotoSansJavanese-Bold.ttf";
        Assert.SkipUnless(File.Exists(path), $"{path} is not available");
        var font = new Font(new Face(File.ReadAllBytes(path)));
        var buffer = new Buffer();
        foreach (bool disableCaches in (ReadOnlySpan<bool>)[false, true])
        {
            buffer.ClearContents();
            buffer.Flags = BufferFlags.ProduceUnsafeToConcat;
            buffer.ClusterLevel = ClusterLevel.Graphemes;
            buffer.AddUtf32([0xA9AD, 0x25CC, 0x25CC, 0x00AD]);
            buffer.GuessSegmentProperties();
            buffer.Language = Language.FromString("en");
            ApplyContext.ClassCachesDisabled = disableCaches;
            try
            {
                Shaper.Shape(font, buffer);
            }
            finally
            {
                ApplyContext.ClassCachesDisabled = false;
            }
            Assert.Equal("56=0#2 8=1#2 8=2#2 3=3#0", string.Join(' ', buffer.GlyphInfos.ToArray().Select(i => $"{i.Codepoint}={i.Cluster}#{(uint)i.Flags}")));
        }
    }

    /// <summary>The caches are built with the lookups: steady-state shaping through them does not allocate.</summary>
    [Fact]
    public void CachedContextShapingDoesNotAllocate()
    {
        var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(
            typeof(Shaper).Assembly, typeof(System.Diagnostics.DebuggableAttribute));
        Assert.SkipWhen(debuggable?.IsJITOptimizerDisabled == true, "Allocation-free shaping is only guaranteed for optimized builds; run with -c Release.");
        var font = new Font(new Face(File.ReadAllBytes(Path.Combine(Shape, "in-house/fonts/NotoNastaliqUrdu-Regular.ttf"))));
        var buffer = new Buffer();
        void Run()
        {
            buffer.ClearContents();
            buffer.AddUtf16("اردو زبان کی خوبصورتی اس کے رسم الخط میں ہے");
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);
        }
        Run();
        Run();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            Run();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    public static TheoryData<string> IndicFonts() =>
    [
        "text-rendering-tests/fonts/NotoSansKannada-Regular.ttf",
        "text-rendering-tests/fonts/TestShapeKndaV3.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansDevanagari-Regular.ttf",
        "/usr/share/fonts/truetype/noto/NotoSansBengali-Regular.ttf",
    ];

    /// <summary>
    /// The Indic plan's cache of consonant positions (the per-syllable would-substitute tests) answers as the tests
    /// do: random syllables (consonant, virama + consonant up to twice, a vowel sign) shape the same with and without it.
    /// </summary>
    [Theory]
    [MemberData(nameof(IndicFonts))]
    public void ConsonantPositionCacheDoesNotChangeShaping(string relative)
    {
        string path = Path.IsPathRooted(relative) ? relative : Path.Combine(Shape, relative);
        Assert.SkipUnless(File.Exists(path), $"{relative} is not available");
        var font = new Font(new Face(File.ReadAllBytes(path)));
        // The Indic block whose virama (block + 0x4D) the font has.
        uint block = 0;
        for (uint b = 0x0900; b < 0x0D80; b += 0x80)
        {
            if (font.HasGlyph(b + 0x4D) && font.HasGlyph(b + 0x15))
            {
                block = b;
                break;
            }
        }
        Assert.NotEqual(0u, block);
        List<uint> consonants = [.. Enumerable.Range(0x15, 0x25).Select(i => block + (uint)i).Where(font.HasGlyph)];
        List<uint> signs = [.. Enumerable.Range(0x3E, 0x0F).Select(i => block + (uint)i).Where(font.HasGlyph)];
        var random = new Random(77);
        var buffer = new Buffer();
        var text = new StringBuilder();
        for (int n = 0; n < 300; n++)
        {
            text.Clear();
            for (int syllables = random.Next(1, 4); syllables > 0; syllables--)
            {
                text.Append((char)consonants[random.Next(consonants.Count)]);
                for (int k = random.Next(0, 3); k > 0; k--)
                {
                    text.Append((char)(block + 0x4D));
                    if (random.Next(8) == 0)
                    {
                        text.Append(random.Next(2) == 0 ? '\u200D' : '\u200C');
                    }
                    text.Append((char)consonants[random.Next(consonants.Count)]);
                }
                if (signs.Count > 0 && random.Next(2) == 0)
                {
                    text.Append((char)signs[random.Next(signs.Count)]);
                }
            }
            string cached = ShapeToString(font, buffer, text.ToString(), BufferFlags.Default, disableCaches: false);
            HarfBuzz.OT.Shape.IndicShaper.ConsonantPositionCacheDisabled = true;
            string uncached;
            try
            {
                uncached = ShapeToString(font, buffer, text.ToString(), BufferFlags.Default, disableCaches: false);
            }
            finally
            {
                HarfBuzz.OT.Shape.IndicShaper.ConsonantPositionCacheDisabled = false;
            }
            Assert.True(uncached == cached, $"{relative}: \"{text}\"\n  without the cache: {uncached}\n  with the cache:    {cached}");
        }
    }

    [Theory]
    [MemberData(nameof(Fonts))]
    public void ClassCachesDoNotChangeShaping(string relative)
    {
        string path = Path.IsPathRooted(relative) ? relative : Path.Combine(Shape, relative);
        Assert.SkipUnless(File.Exists(path), $"{relative} is not available");
        var font = new Font(new Face(File.ReadAllBytes(path)));
        var chars = new List<uint>();
        for (uint u = 0x21; u < 0x20000; u++)
        {
            if (font.HasGlyph(u))
            {
                chars.Add(u);
            }
        }
        // Joiners and marks that change matching (skipped glyphs, ZWJ/ZWNJ) whether or not the font maps them.
        chars.AddRange([0x200C, 0x200D, 0x25CC, 0x0020]);
        var random = new Random(4242);
        var buffer = new Buffer();
        var text = new StringBuilder();
        for (int n = 0; n < 300; n++)
        {
            text.Clear();
            int length = random.Next(1, 24);
            for (int i = 0; i < length; i++)
            {
                text.Append(char.ConvertFromUtf32((int)chars[random.Next(chars.Count)]));
            }
            BufferFlags flags = (n & 1) == 0 ? BufferFlags.Default : BufferFlags.ProduceUnsafeToConcat;
            string cached = ShapeToString(font, buffer, text.ToString(), flags, disableCaches: false);
            string uncached = ShapeToString(font, buffer, text.ToString(), flags, disableCaches: true);
            Assert.True(uncached == cached, $"{relative}: \"{text}\" ({string.Join(' ', text.ToString().EnumerateRunes().Select(r => $"U+{r.Value:X4}"))})\n  without caches: {uncached}\n  with caches:    {cached}");
        }
    }

    private static string ShapeToString(Font font, Buffer buffer, string text, BufferFlags flags, bool disableCaches)
    {
        buffer.ClearContents();
        buffer.Flags = flags;
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        ApplyContext.ClassCachesDisabled = disableCaches;
        try
        {
            Shaper.Shape(font, buffer);
        }
        finally
        {
            ApplyContext.ClassCachesDisabled = false;
        }
        var sb = new StringBuilder();
        ReadOnlySpan<GlyphInfo> infos = buffer.GlyphInfos;
        ReadOnlySpan<GlyphPosition> positions = buffer.GlyphPositions;
        for (int i = 0; i < infos.Length; i++)
        {
            GlyphPosition p = positions[i];
            sb.Append($"{infos[i].Codepoint}={infos[i].Cluster}#{(uint)infos[i].Flags}@{p.XOffset},{p.YOffset}+{p.XAdvance},{p.YAdvance} ");
        }
        return sb.ToString();
    }
}
