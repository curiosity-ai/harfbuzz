using System.Buffers;
using HarfBuzz.Shaping;

namespace HarfBuzz.Tests;

public sealed class ShapingTests
{
    // Expected (glyph, cluster, x advance[, x offset, y offset]) in font units come from HarfBuzz
    // (uharfbuzz 0.57, default features) shaping the same strings with the same files.

    private static (int Glyph, int Cluster, int Advance, int XOffset, int YOffset)[] ShapeUnits(
        FontFace face, string text, ReadOnlySpan<FontFeature> features = default)
    {
        var glyphs = TextShaper.Shared.Shape(text, face, face.UnitsPerEm, features);
        var result = new (int, int, int, int, int)[glyphs.Length];
        for (int i = 0; i < glyphs.Length; i++)
        {
            var g = glyphs[i];
            result[i] = (g.Glyph.Value, g.Cluster, (int)MathF.Round(g.XAdvance), (int)MathF.Round(g.XOffset), (int)MathF.Round(g.YOffset));
        }
        return result;
    }

    private static void AssertShaped(FontFace face, string text, (int Glyph, int Cluster, int Advance)[] expected)
    {
        var actual = ShapeUnits(face, text);
        Assert.Equal(expected, actual.Select(g => (g.Glyph, g.Cluster, g.Advance)).ToArray());
    }

    [Fact]
    public void PlexKerningAndLigature()
    {
        AssertShaped(TestFonts.PlexRegular, "AVATAR To fi",
        [
            (33, 0, 600), (54, 1, 568), (33, 2, 576), (52, 3, 507), (33, 4, 641), (50, 5, 640),
            (3, 6, 236), (52, 7, 507), (21, 8, 560), (3, 9, 236), (197, 10, 567),
        ]);
    }

    [Fact]
    public void LigatureCanBeDisabled()
    {
        var face = TestFonts.PlexRegular;
        var glyphs = ShapeUnits(face, "fi", [FontFeature.Off(Tags.Liga)]);
        Assert.Equal(2, glyphs.Length);
        Assert.Equal(face.Glyph('f').Value, glyphs[0].Glyph);
        Assert.Equal(1, glyphs[1].Cluster);

        var unkerned = ShapeUnits(face, "AV", [FontFeature.Off(Tags.KernFeature)]);
        Assert.Equal(641, unkerned[0].Advance);
    }

    [Fact]
    public void CffFontShaping()
    {
        AssertShaped(TestFonts.InterCff, "AVATAR To fi office",
        [
            (1, 0, 1273), (50, 1, 1273), (1, 2, 1239), (44, 3, 1148), (1, 4, 1413), (42, 5, 1318),
            (188, 6, 576), (44, 7, 1162), (89, 8, 1228), (188, 9, 576), (74, 10, 758), (77, 11, 496),
            (188, 12, 576), (89, 13, 1228), (74, 14, 678), (74, 15, 758), (77, 16, 496), (66, 17, 1170), (69, 18, 1194),
        ]);
    }

    [Fact]
    public void ContextualAlternatesInLilex()
    {
        // Lilex draws "=>", "!=" and "->" with chained contextual substitutions (calt).
        AssertShaped(TestFonts.LilexRegular, "a => b != c -> d",
        [
            (188, 0, 600), (788, 1, 600), (990, 2, 600), (994, 3, 600), (788, 4, 600), (214, 5, 600),
            (788, 6, 600), (890, 7, 600), (827, 8, 600), (788, 9, 600), (215, 10, 600), (788, 11, 600),
            (851, 12, 600), (991, 13, 600), (788, 14, 600), (221, 15, 600),
        ]);
        var plain = ShapeUnits(TestFonts.LilexRegular, "=>", [FontFeature.Off(Tags.Calt)]);
        Assert.Equal([TestFonts.LilexRegular.Glyph('=').Value, TestFonts.LilexRegular.Glyph('>').Value], plain.Select(g => g.Glyph));
    }

    [Fact]
    public void MarkPositioning()
    {
        // x + U+0302 COMBINING CIRCUMFLEX: the mark joins the base's cluster and is attached by GPOS.
        var actual = ShapeUnits(TestFonts.PlexRegular, "x\u0302é");
        Assert.Equal([(30, 0, 507, 0, 0), (942, 0, 0, -253, 0), (255, 2, 549, 0, 0)], actual);
    }

    [Theory]
    [InlineData("e\u0301", new[] { 255, 0, 549 })] // Composed to the precomposed é glyph.
    [InlineData("a\u0323\u0302", new[] { 218, 0, 534 })] // Reordered by combining class, composed to ậ.
    [InlineData("\u0439", new[] { 643, 0, 588 })]
    [InlineData("a\u200Db", new[] { 4, 0, 534, 3, 0, 0, 6, 2, 580 })] // ZWJ hidden as a zero-width space in a's cluster.
    [InlineData("x\u200Cy", new[] { 30, 0, 507, 3, 1, 0, 31, 2, 499 })] // ZWNJ keeps its own cluster.
    [InlineData("\u2764\uFE0F!", new[] { 0, 0, 472, 3, 0, 0, 112, 2, 284 })] // VS16 joins the (missing) heart.
    [InlineData("\U0001F44D\U0001F3FD.", new[] { 0, 0, 472, 0, 0, 472, 93, 4, 272 })] // Skin tone modifier continues the cluster.
    public void NormalizationAndClusters(string text, int[] expected)
    {
        var actual = ShapeUnits(TestFonts.PlexRegular, System.Text.RegularExpressions.Regex.Unescape(text));
        Assert.Equal(expected, actual.SelectMany(g => new[] { g.Glyph, g.Cluster, g.Advance }));
    }

    [Fact]
    public void SurrogatePairsAndMissingGlyphs()
    {
        var face = TestFonts.PlexRegular;
        const string text = "a😀b\U0001F44Dc";
        var glyphs = TextShaper.Shared.Shape(text, face, 16);
        Assert.Equal(5, glyphs.Length);
        Assert.Equal([0, 1, 3, 4, 6], glyphs.ToArray().Select(g => g.Cluster));
        Assert.True(glyphs[1].IsMissing);
        Assert.True(glyphs[3].IsMissing);
        Assert.False(glyphs[0].IsMissing);
        Assert.False(glyphs[4].IsMissing);
        // A lone surrogate becomes U+FFFD and keeps its own cluster.
        var lone = TextShaper.Shared.Shape("a\uD800b", face, 16);
        Assert.Equal([0, 1, 2], lone.ToArray().Select(g => g.Cluster));
    }

    [Fact]
    public void ItemContextKeepsArabicJoiningAcrossItems()
    {
        var arabic = TestFonts.TryLoadSystem("/usr/share/fonts/truetype/noto/NotoSansArabic-Regular.ttf");
        Assert.SkipWhen(arabic is null, "Noto Sans Arabic is not installed.");
        const string word = "\u0633\u0644\u0627\u0645";
        var whole = TextShaper.Shared.Shape(word, arabic, 20, Direction.RightToLeft, Script.Arabic, Language.Invalid).ToArray();
        // Seen alone, with the rest of the word as post-context: still the initial form.
        var first = TextShaper.Shared.Shape(word, 0, 1, arabic, 20, Direction.RightToLeft, Script.Arabic, Language.Invalid).ToArray();
        Assert.Equal(whole[^1].Glyph, Assert.Single(first).Glyph);
        Assert.NotEqual(TextShaper.Shared.Shape(word.AsSpan(0, 1), arabic, 20, Direction.RightToLeft, Script.Arabic, Language.Invalid)[0].Glyph,
            first[0].Glyph);
        // The rest, with seen as pre-context: lam-alef joins to the right; clusters index the whole text.
        var rest = TextShaper.Shared.Shape(word, 1, 3, arabic, 20, Direction.RightToLeft, Script.Arabic, Language.Invalid).ToArray();
        Assert.Equal(whole[..^1].Select(g => g.Glyph), rest.Select(g => g.Glyph));
        Assert.Equal(whole[..^1].Select(g => g.Cluster), rest.Select(g => g.Cluster));
    }

    [Fact]
    public void SystemFontWithEmojiAndMarks()
    {
        var dejavu = TestFonts.TryLoadSystem("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf");
        Assert.SkipWhen(dejavu is null, "DejaVu Sans is not installed.");
        var actual = ShapeUnits(dejavu, "AVATAR 😀x\u0302");
        Assert.Equal(
            [
                (36, 0, 1270, 0, 0), (57, 1, 1270, 0, 0), (36, 2, 1242, 0, 0), (55, 3, 1092, 0, 0),
                (36, 4, 1401, 0, 0), (53, 5, 1423, 0, 0), (3, 6, 651, 0, 0), (5857, 7, 2135, 0, 0),
                (91, 9, 1212, 0, 0), (691, 9, 0, -90, 0),
            ],
            actual);
    }

    [Fact]
    public void ScalesToFontSize()
    {
        var face = TestFonts.PlexRegular;
        var glyphs = TextShaper.Shared.Shape("AV", face, 20);
        Assert.Equal(600 * 20 / 1000f, glyphs[0].XAdvance, 0.001f);
        Assert.Equal(609 * 20 / 1000f, glyphs[1].XAdvance, 0.001f);
    }

    [Fact]
    public void BufferWriterOverload()
    {
        var writer = new ArrayBufferWriter<ShapedGlyph>();
        int n = TextShaper.Shared.Shape("Hello", TestFonts.PlexRegular, 12, writer);
        Assert.Equal(5, n);
        Assert.Equal(5, writer.WrittenCount);
        Assert.Equal(TestFonts.PlexRegular.Glyph('H'), writer.WrittenSpan[0].Glyph);
        Assert.Empty(TextShaper.Shared.Shape("", TestFonts.PlexRegular, 12).ToArray());
    }

    [Fact]
    public void ScriptDetection()
    {
        Assert.Equal(Tags.ScriptLatin, TextShaper.DetectScript("123 abc"));
        Assert.Equal(Tag.Create("cyrl"), TextShaper.DetectScript("— Привет"));
        Assert.Equal(Tag.Create("grek"), TextShaper.DetectScript("αβγ"));
        Assert.Equal(Tags.ScriptDefault, TextShaper.DetectScript("123 !?"));
    }

    [Fact]
    public void SteadyStateShapingDoesNotAllocate()
    {
        // Unoptimized (Debug) JIT code allocates a RuntimeFieldInfoStub every time it reads a
        // ReadOnlySpan<T> table over static data (T wider than a byte); optimized code does not.
        var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(
            typeof(Shaper).Assembly, typeof(System.Diagnostics.DebuggableAttribute));
        if (debuggable?.IsJITOptimizerDisabled == true)
        {
            Assert.Skip("Allocation-free shaping is only guaranteed for optimized builds; run with -c Release.");
        }
        var face = TestFonts.LilexRegular;
        var shaper = new TextShaper();
        const string text = "fn main() { let x => y != z; } // ligatures -> everywhere";
        shaper.Shape(text, face, 14);
        shaper.Shape(text, TestFonts.PlexRegular, 14);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            shaper.Shape(text, face, 14);
            shaper.Shape(text, TestFonts.PlexRegular, 14);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void SteadyStateShapingWithUserFeaturesDoesNotAllocate()
    {
        var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(
            typeof(Shaper).Assembly, typeof(System.Diagnostics.DebuggableAttribute));
        if (debuggable?.IsJITOptimizerDisabled == true)
        {
            Assert.Skip("Allocation-free shaping is only guaranteed for optimized builds; run with -c Release.");
        }
        var font = new Font(new Face(File.ReadAllBytes(TestFonts.PathOf("lilex/Lilex-Regular.ttf"))));
        var buffer = new Buffer();
        Feature[] features = [Feature.Parse("-liga"), Feature.Parse("ss01"), Feature.Parse("calt[2:5]")];
        void Shape()
        {
            buffer.ClearContents();
            buffer.AddUtf16("fn main() { let x => y != z; }");
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer, features);
        }
        Shape();
        Shape();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            Shape();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>The Indic shaper, with scripts it treats specially (Knda, Mlym) and one it does not (Beng).</summary>
    [Theory]
    [InlineData("text-rendering-tests/fonts/NotoSansKannada-Regular.ttf", "ಕನ್ನಡ ಭಾಷೆ ರ್ಕ")]
    [InlineData("in-house/fonts/270b89df543a7e48e206a2d830c0e10e5265c630.ttf", "സ്റ്റ്")]
    [InlineData("in-house/fonts/1a3d8f381387dd29be1e897e4b5100ac8b4829e1.ttf", "বেবে")]
    public void SteadyStateIndicShapingDoesNotAllocate(string fontPath, string text)
    {
        var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(
            typeof(Shaper).Assembly, typeof(System.Diagnostics.DebuggableAttribute));
        if (debuggable?.IsJITOptimizerDisabled == true)
        {
            Assert.Skip("Allocation-free shaping is only guaranteed for optimized builds; run with -c Release.");
        }
        string path = Path.Combine(HintingOracleTests.RepositoryRoot, ".references/harfbuzz/test/shape/data", fontPath);
        var font = new Font(new Face(File.ReadAllBytes(path)));
        var buffer = new Buffer();
        void Shape()
        {
            buffer.ClearContents();
            buffer.AddUtf16(text);
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);
        }
        Shape();
        Shape();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            Shape();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void AlternatingShapePlansGiveTheirOwnOutputWithoutAllocating()
    {
        // The face remembers the last plan used; switching plans every call must still find each one's own plan.
        var font = new Font(new Face(File.ReadAllBytes(TestFonts.PathOf("lilex/Lilex-Regular.ttf"))));
        var buffer = new Buffer();
        Feature[] noLiga = [Feature.Parse("-calt")];
        uint[] Shape(ReadOnlySpan<Feature> features, string language)
        {
            buffer.ClearContents();
            buffer.AddUtf16("let x => y != z;");
            buffer.Language = Language.FromString(language);
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer, features);
            return [.. buffer.GlyphInfos.ToArray().Select(g => g.Codepoint)];
        }
        uint[] withCalt = Shape(default, "en");
        uint[] withoutCalt = Shape(noLiga, "en");
        Assert.NotEqual(withCalt, withoutCalt);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(withCalt, Shape(default, "en"));
            Assert.Equal(withoutCalt, Shape(noLiga, "en"));
            Assert.Equal(withCalt, Shape(default, "de"));
        }

        var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(
            typeof(Shaper).Assembly, typeof(System.Diagnostics.DebuggableAttribute));
        if (debuggable?.IsJITOptimizerDisabled == true)
        {
            return; // allocation-free shaping is only guaranteed for optimized builds
        }
        Language en = Language.FromString("en"), de = Language.FromString("de");
        void ShapeIn(Language language)
        {
            buffer.ClearContents();
            buffer.AddUtf16("let x => y != z;");
            buffer.Language = language;
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);
        }
        ShapeIn(en);
        ShapeIn(de);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            ShapeIn(en);
            ShapeIn(de);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
