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
