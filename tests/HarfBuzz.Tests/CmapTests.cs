using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>cmap subtable selection and the legacy Mac mappings of hb-ot-cmap-table.</summary>
public sealed class CmapTests
{
    private static Font Font(string relative) =>
        new(new Face(File.ReadAllBytes(Path.Combine(ShapeTestFiles.ReferenceRoot, relative))));

    /// <summary>
    /// A (1, 0) MacRoman subtable maps ASCII directly and other code points through unicode_to_macroman,
    /// whose 16-bit comparison truncates the code point (HarfBuzz 15.2 maps U+100A0 like U+00A0).
    /// </summary>
    [Theory]
    [InlineData(0x41u, true)]
    [InlineData(0xA0u, true)]
    [InlineData(0x100A0u, true)]
    [InlineData(0x0100u, false)]
    public void MacRomanSubtable(uint unicode, bool mapped)
    {
        Font font = Font("text-rendering-tests/fonts/TestCMAPMacTurkish.ttf");
        Assert.Equal(mapped, font.TryGetNominalGlyph(unicode, out uint glyph));
        if (unicode is 0xA0 or 0x100A0)
        {
            Assert.Equal(96u, glyph);
        }
    }
}
