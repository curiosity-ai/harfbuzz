using HarfBuzz.Tests.ShapeSuite;
using Xunit;

namespace HarfBuzz.Tests;

/// <summary>AAT shaping (morx/mort, kerx, kern state machines, trak) beyond the upstream suites.</summary>
public sealed class AatTests
{
    private static Font LoadFont(string suite, string name) =>
        new(new Face(File.ReadAllBytes(Path.Combine(ShapeTestFiles.ReferenceRoot, suite, "fonts", name))));

    private static string ShapeGlyphs(Font font, string text, params Feature[] features)
    {
        var buffer = new Buffer();
        buffer.AddString(text);
        buffer.GuessSegmentProperties();
        Shaper.Shape(font, buffer, features);
        return string.Join("|", buffer.GlyphInfos.ToArray().Select(g => $"{g.Codepoint}={g.Cluster}"));
    }

    [Fact]
    public void SubtableWithoutInitialGlyphsIsSkipped()
    {
        // HarfBuzz skips a chain subtable when the buffer holds none of the glyphs that start its machine
        // (collect_initial_glyphs); TestMORXEleven's rearrangement would otherwise act at end of text.
        Font font = LoadFont("text-rendering-tests", "TestMORXEleven.ttf");
        Assert.Equal("1=0|3=1", ShapeGlyphs(font, " B"));
    }

    // The state machines' class caches (hb_aat_class_cache_t) live with the face: a second shaping call reads the
    // classes the first one stored. Expected output from HarfBuzz 15.2.
    [Fact]
    public void ClassCachesGiveTheSameOutputWarm()
    {
        Font font = LoadFont("in-house", "e6185e88b04432fbf373594d5971686bb7dd698d.ttf");
        var buffer = new Buffer();
        const string expected = "[ka-tamil+825|nna-tamil+1648|iMatra-tamil+262|nnna-tamil+1234|iMatra-tamil+262|space+260|ta-tamil+825|ma-tamil+858|iMatra-tamil+262|llla-tamil+858|pulli-tamil@-475,0+0|space+260|eMatra-tamil+901|ma-tamil+858|aaMatra-tamil+640|llla-tamil+858|iMatra-tamil+262|space+260|va-tamil+1044|nna-tamil+1603|ka-tamil+825#1|pulli-tamil@-392,0+0#1|ka-tamil+825|ma-tamil+858|pulli-tamil@-515,0+0|space+260|u-tamil+1067#1|la-tamil+1013|ka-tamil+825|ma-tamil+858|pulli-tamil@-515,0+0|space+260|k_ssa-tamil+1851|space+260|sh_ra_iiMatra-tamil+1514#1|space+260|eMatra-tamil+901|ka-tamil+825|aaMatra-tamil+640|space+260|eeMatra-tamil+720|ka-tamil+825|aaMatra-tamil+640|space+260|eMatra-tamil+901|ka-tamil+825|auLength-tamil+1070]";
        for (int i = 0; i < 3; i++)
        {
            buffer.ClearContents();
            buffer.AddUtf16("கணினி தமிழ் மொழி வணக்கம் உலகம் க்ஷ ஸ்ரீ கொ கோ கௌ");
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);
            Assert.Equal(expected, buffer.SerializeGlyphs(font, SerializeFlags.NoClusters | SerializeFlags.GlyphFlags));
        }
    }

    private static Face ApiFace(string name) =>
        new(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name)));

    [Fact]
    public void FeatureTypesComeFromTheFeatTable()
    {
        // test-aat-layout.c, test_aat_get_feature_types.
        Face face = ApiFace("aat-feat.ttf");
        Span<uint> features = stackalloc uint[3];
        Assert.Equal(11, AatLayoutInfo.GetFeatureTypes(face, 0, features, out int count));
        Assert.Equal(3, count);
        Assert.Equal([1u, 3, 6], features.ToArray());
        Assert.Equal(258u, AatLayoutInfo.FeatureTypeGetNameId(face, 1));
        Assert.Equal(261u, AatLayoutInfo.FeatureTypeGetNameId(face, 3));
        Assert.Equal(265u, AatLayoutInfo.FeatureTypeGetNameId(face, 6));
        Assert.Equal(11, AatLayoutInfo.GetFeatureTypes(face, 12, features, out count));
        Assert.Equal(0, count);
        Assert.False(AatLayoutInfo.HasSubstitution(face));
    }

    [Fact]
    public void FeatureSelectorsComeFromTheFeatTable()
    {
        // test-aat-layout.c, test_aat_get_feature_selectors.
        Face face = ApiFace("aat-feat.ttf");
        var settings = new AatFeatureSelectorInfo[3];
        const uint DesignComplexity = 18, TypographicExtras = 14;
        Assert.Equal(4, AatLayoutInfo.FeatureTypeGetSelectorInfos(face, DesignComplexity, 0, settings, out int count, out uint defaultIndex));
        Assert.Equal(3, count);
        Assert.Equal(0u, defaultIndex);
        Assert.Equal([new(294, 0, 0), new(295, 1, 0), new(296, 2, 0)], settings);

        Assert.Equal(4, AatLayoutInfo.FeatureTypeGetSelectorInfos(face, DesignComplexity, 3, settings, out count, out defaultIndex));
        Assert.Equal(1, count);
        Assert.Equal(0u, defaultIndex);
        Assert.Equal(new AatFeatureSelectorInfo(297, 3, 0), settings[0]);

        Assert.Equal(1, AatLayoutInfo.FeatureTypeGetSelectorInfos(face, TypographicExtras, 0, settings.AsSpan(0, 1), out count, out defaultIndex));
        Assert.Equal(1, count);
        Assert.Equal(AatLayoutInfo.NoSelectorIndex, defaultIndex);
        Assert.Equal(new AatFeatureSelectorInfo(308, 8, 9), settings[0]);

        Assert.Equal(0, AatLayoutInfo.FeatureTypeGetSelectorInfos(face, 0xFFFF, 0, settings, out count, out _));
        Assert.Equal(0, count);
    }

    [Theory]
    // GlyphAnchors of glyph 2 claims 3 anchors where 2 fit: HarfBuzz drops the whole ankr table, so the
    // mark attaches at (0, 0) anchors, also for glyph 1, whose record is intact.
    [InlineData(3u, "1=0+615|2=1@-615,0+150", "1=0+615|2=1@-615,0+150|2=2@-765,0+150")]
    [InlineData(2u, "1=0+615|2=1@-440,600+150", "1=0+615|2=1@-440,600+150|2=2@-590,800+150")]
    [InlineData(1u, "1=0+615|2=1@-440,600+150", "1=0+615|2=1@-440,600+150|2=2@-665,600+150")]
    public void AnkrRecordThatFailsDropsTheTable(uint secondGlyphAnchors, string bx, string bxx)
    {
        byte[] data = File.ReadAllBytes(Path.Combine(ShapeTestFiles.ReferenceRoot, "in-house", "fonts", "76945ad2b2303cbdf235f5be45285993eb65694b.ttf"));
        const int AnkrOffset = 2052, SecondRecord = 32;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(AnkrOffset + SecondRecord), secondGlyphAnchors);
        var font = new Font(new Face(data));
        Assert.Equal(bx, ShapePositions(font, "bx"));
        Assert.Equal(bxx, ShapePositions(font, "bxx"));
    }

    private static string ShapePositions(Font font, string text)
    {
        var buffer = new Buffer();
        buffer.AddString(text);
        buffer.GuessSegmentProperties();
        Shaper.Shape(font, buffer, []);
        return string.Join("|", Enumerable.Range(0, buffer.GlyphInfos.Length).Select(i =>
        {
            GlyphInfo g = buffer.GlyphInfos[i];
            GlyphPosition p = buffer.GlyphPositions[i];
            return $"{g.Codepoint}={g.Cluster}" + (p.XOffset != 0 || p.YOffset != 0 ? $"@{p.XOffset},{p.YOffset}" : "") + $"+{p.XAdvance}";
        }));
    }

    [Fact]
    public void SteadyStateAatShapingDoesNotAllocate()
    {
        var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(
            typeof(Shaper).Assembly, typeof(System.Diagnostics.DebuggableAttribute));
        if (debuggable?.IsJITOptimizerDisabled == true)
        {
            Assert.Skip("Allocation-free shaping is only guaranteed for optimized builds; run with -c Release.");
        }
        (Font Font, string Text, Feature[] Features)[] cases =
        [
            (LoadFont("text-rendering-tests", "TestMORXTwo.ttf"), "OOOABXYZCDE", []),
            (LoadFont("text-rendering-tests", "TestMORXTwentyfive.ttf"), "ABCDE", []),
            (LoadFont("text-rendering-tests", "TestMORXTwentynine.ttf"), "PQRMMNO", []),
            (LoadFont("text-rendering-tests", "TestAATMort.ttf"), "ABCDEFG", []),
            (LoadFont("in-house", "TRAK.ttf"), "ABC", []),
            (LoadFont("in-house", "76945ad2b2303cbdf235f5be45285993eb65694b.ttf"), "bxxb", []),
            (LoadFont("in-house", "a5baedaf2c0f467d6a08701309a177dbd7e6156d.ttf"), "abab", []),
        ];
        var buffer = new Buffer();
        void ShapeAll()
        {
            foreach ((Font font, string text, Feature[] features) in cases)
            {
                buffer.ClearContents();
                buffer.AddString(text);
                buffer.GuessSegmentProperties();
                Shaper.Shape(font, buffer, features);
            }
        }
        // Warm up past on-stack replacement: the second call of a Tier-0 method with a loop transitions to
        // OSR code, which allocates once (88 bytes for TestMORXTwo; none with DOTNET_TC_QuickJitForLoops=0).
        for (int i = 0; i < 3; i++)
        {
            ShapeAll();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 3; i++)
        {
            ShapeAll();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        // With user features the shape-plan cache key still allocates (TODO.md); the AAT map compiled for
        // the features is cached, so an AAT font allocates no more than an OpenType one.
        Feature[] ranged = [new Feature(Tag.Create("liga"), 0), new Feature(Tag.Create("liga"), 1, 0, 1)];
        long Allocated(Font font)
        {
            for (int i = 0; i < 2; i++)
            {
                buffer.ClearContents();
                buffer.AddString("ffff");
                buffer.GuessSegmentProperties();
                Shaper.Shape(font, buffer, ranged);
            }
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            buffer.ClearContents();
            buffer.AddString("ffff");
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer, ranged);
            return GC.GetAllocatedBytesForCurrentThread() - b0;
        }
        Assert.Equal(Allocated(TestFonts.PlexRegular.HbFont), Allocated(LoadFont("in-house", "ea89099cc8caaf464a5dc23119b01f2a8ebfdcc5.ttf")));
    }
}
