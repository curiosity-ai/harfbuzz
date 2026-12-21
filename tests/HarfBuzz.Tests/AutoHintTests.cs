using HarfBuzz.Raster.Hinting;
using HarfBuzz.Raster.Hinting.AutoHint;
using HarfBuzz.Raster.Hinting.TrueType;

namespace HarfBuzz.Tests;

/// <summary>
/// Unit tests of the automatic hinter's building blocks (skrifa 0.40 outline/autohint); the outlines themselves are
/// compared with swash by <see cref="HintingOracleTests"/> (the autohint-* fixtures).
/// </summary>
public sealed class AutoHintTests
{
    private static string UnhintedFont(string name) => Path.Combine(AppContext.BaseDirectory, "HintingFonts", name);

    private static FontFace Load(string path) => FontFace.Load(File.ReadAllBytes(path));

    // skrifa metrics/mod.rs tests::sort_widths (thresholds 10 and 20 are units_per_em / 100).
    [Theory]
    [InlineData(new[] { 1 }, 10, new[] { 1 })]
    [InlineData(new[] { 1 }, 20, new[] { 1 })]
    [InlineData(new[] { 60, 20, 40, 35 }, 10, new[] { 20, 35, 13, 60 })]
    [InlineData(new[] { 60, 20, 40, 35 }, 20, new[] { 31, 60 })]
    public void SortAndQuantizeWidthsMatchesFreeType(int[] widths, int threshold, int[] expected)
    {
        int[] copy = [.. widths];
        int count = AhMath.SortAndQuantizeWidths(copy, threshold);
        Assert.Equal(expected, copy[..count]);
    }

    [Fact]
    public void DirectionsAreClassifiedLikeFreeType()
    {
        Assert.Equal(AhDirection.Right, DirectionOps.FromVector(100, 1));
        Assert.Equal(AhDirection.Left, DirectionOps.FromVector(-100, 1));
        Assert.Equal(AhDirection.Up, DirectionOps.FromVector(1, 100));
        Assert.Equal(AhDirection.Down, DirectionOps.FromVector(1, -100));
        // Arms that do not differ by more than 14x have no direction.
        Assert.Equal(AhDirection.None, DirectionOps.FromVector(14, 1));
        Assert.Equal(AhDirection.Right, DirectionOps.FromVector(15, 1));
        Assert.True(AhDirection.Up.IsOpposite(AhDirection.Down));
        Assert.True(AhDirection.Left.IsSameAxis(AhDirection.Right));
    }

    [Fact]
    public void CharmapMatchesTheFontsCmap()
    {
        var face = Load(UnhintedFont("IBMPlexSans-Regular-unhinted.ttf"));
        var outlines = TtOutlines.TryCreate(face)!;
        var charmap = new AhCharmap(new SfntTables(face).Get("cmap"), outlines.GlyphCount);
        Assert.True(charmap.HasMap);
        Assert.False(charmap.IsSymbol);
        int count = 0;
        var mappings = charmap.Mappings();
        uint previous = 0;
        while (mappings.MoveNext(out uint ch, out uint gid))
        {
            Assert.True(ch > previous || count == 0);
            previous = ch;
            Assert.Equal(gid, (uint)face.GetGlyphIndex((int)ch).Value);
            Assert.Equal(gid, charmap.Map(ch));
            count++;
        }
        Assert.True(count > 300);
        Assert.Equal(0u, charmap.Map(0x4E00));
    }

    [Fact]
    public void GlyphStylesFollowTheCmapAndMarkDigits()
    {
        var face = Load(Path.Combine(HintingOracleTests.RepositoryRoot, ".references/harfbuzz/test/subset/data/fonts/NotoIKEAHebrewLatin-Regular.ttf"));
        var outlines = TtOutlines.TryCreate(face)!;
        var charmap = new AhCharmap(new SfntTables(face).Get("cmap"), outlines.GlyphCount);
        var map = new GlyphStyleMap(outlines.GlyphCount, charmap, null);
        Assert.True(map.TryGetStyle((int)charmap.Map('A'), out var latin));
        Assert.Equal("Latin", latin.StyleClass!.Name);
        Assert.False(latin.IsDigit);
        Assert.True(map.TryGetStyle((int)charmap.Map('7'), out var digit));
        Assert.True(digit.IsDigit);
        Assert.True(map.TryGetStyle((int)charmap.Map(0x05E9), out var hebrew));
        Assert.Equal("Hebrew", hebrew.StyleClass!.Name);
        Assert.True(map.TryGetStyle((int)charmap.Map(0x0416), out var cyrillic));
        Assert.Equal("Cyrillic", cyrillic.StyleClass!.Name);
        // A combining mark is a non-base glyph of its script.
        Assert.True(map.TryGetStyle((int)charmap.Map(0x0301), out var mark));
        Assert.True(mark.IsNonBase);
        // Glyphs outside the cmap fall back to the CJK style, like FreeType.
        Assert.True(map.TryGetStyle(0, out var notdef));
        Assert.Equal("CJKV ideographs", notdef.StyleClass!.Name);
        Assert.True(map.MetricsIndex(notdef) >= 0);
        Assert.True(map.MetricsCount >= 4);
    }

    [Fact]
    public void FontsWithoutInstructionsAreAutohinted()
    {
        var face = Load(UnhintedFont("IBMPlexSans-Regular-unhinted.ttf"));
        Assert.False(TtOutlines.TryCreate(face)!.PreferInterpreter);
        var hinter = new GlyphHinter();
        var glyph = face.GetGlyphIndex('H');
        Assert.True(hinter.TryGetOutline(face, glyph, 13, out HintedOutline outline));
        // The cap height (581/64 unhinted) snaps to the pixel grid: 9 pixels.
        float top = float.MinValue;
        var c = outline.Coordinates;
        for (int i = 1; i < c.Length; i += 2)
        {
            top = Math.Max(top, c[i]);
        }
        Assert.Equal(9f, top);
    }
}
