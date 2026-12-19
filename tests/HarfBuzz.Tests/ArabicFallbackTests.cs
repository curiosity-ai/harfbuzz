namespace HarfBuzz.Tests;

/// <summary>
/// The Arabic fallback shaper's Windows-1256 path (<c>arabic_fallback_plan_init_win1256</c>). Win1256Test.ttf
/// (scripts/make-win1256-test-font.py: 256 box glyphs, each Windows-1256 byte's character mapped to the glyph of that byte, no GSUB)
/// looks Windows-1256-encoded; the expected glyphs are HarfBuzz 15.2's (scripts/hbref.cc).
/// </summary>
public sealed class ArabicFallbackTests
{
    private static string Shape(Font font, string text)
    {
        var buffer = new Buffer();
        buffer.AddString(text);
        buffer.GuessSegmentProperties();
        Shaper.Shape(font, buffer, []);
        GlyphInfo[] infos = buffer.GlyphInfos.ToArray();
        GlyphPosition[] pos = buffer.GlyphPositions.ToArray();
        return string.Join("|", infos.Select((g, i) => $"{g.Codepoint}={g.Cluster}" + (pos[i].XOffset != 0 || pos[i].YOffset != 0 ? $"@{pos[i].XOffset},{pos[i].YOffset}" : "") + $"+{pos[i].XAdvance}"));
    }

    [Theory]
    [InlineData("\u0644\u0627", "165=0+500")]
    [InlineData("\u0628\u0628\u0628", "200=2+500|4=1+500|4=0+500")]
    [InlineData("\u0647\u0647 \u064A\u0651", "248=3@200,162+0|237=3+500|32=2+500|152=1+500|144=0+500")]
    public void Win1256EncodedFont(string text, string expected)
    {
        var font = new Font(new Face(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "ShapingFonts", "Win1256Test.ttf"))));
        Assert.Equal(expected, Shape(font, text));
    }
}
