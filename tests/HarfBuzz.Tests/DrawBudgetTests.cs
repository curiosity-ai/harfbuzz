using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>
/// The draw session's live budget (<c>hb_draw_session_t::get_budget</c>): VARC records and every glyf,
/// CFF2 and CFF leaf they reach spend one budget, as do a paint-extents session's glyph clips.
/// Expected costs measured with a build of <c>.references/harfbuzz</c> (draw funcs with a
/// <c>get_budget_remaining</c> callback, budget left after <c>hb_font_draw_glyph_or_fail</c>).
/// </summary>
public sealed class DrawBudgetTests
{
    private static string ApiFont(string name) =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name);

    private struct Counter : IGlyphOutlineSink
    {
        public int Segments;

        public void MoveTo(float x, float y) => Segments++;

        public void LineTo(float x, float y) => Segments++;

        public void QuadraticTo(float cx, float cy, float x, float y) => Segments++;

        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => Segments++;

        public readonly void Close() { }
    }

    [Theory]
    [InlineData("varc-short-cff2.otf", 1u, true, 9, 4)]
    [InlineData("varc-short-cff2.otf", 3u, true, 13, 4)]
    [InlineData("varc-short-cff2.otf", 2u, true, 2, 0)]
    [InlineData("varc-ac00-ac01.ttf", 1u, true, 550, 25)]
    [InlineData("varc-ac00-ac01.ttf", 2u, true, 794, 34)]
    [InlineData("varc-ac00-ac01.ttf", 3u, true, 407, 15)]
    [InlineData("varc-ac00-ac01.ttf", 4u, true, 61, 15)]
    public void VarcLeavesSpendTheSessionBudget(string font, uint glyph, bool ok, long spent, int segments) =>
        Spent(new Font(new Face(File.ReadAllBytes(ApiFont(font)))), glyph, ok, spent, segments);

    [Theory]
    [InlineData(0u, 166, 83)]
    [InlineData(1u, 20, 0)]
    [InlineData(2u, 316, 112)]
    [InlineData(3u, 226, 98)]
    [InlineData(4u, 306, 109)]
    public void GvarDeltasSpendTheSessionBudget(uint glyph, long spent, int segments)
    {
        string path = Path.Combine(ShapeTestFiles.ReferenceRoot, "text-rendering-tests", "fonts", "TestGVARTwo.ttf");
        var f = new Font(new Face(File.ReadAllBytes(path)));
        f.SetVariationNamedInstance(1);
        Spent(f, glyph, true, spent, segments);
    }

    private static void Spent(Font f, uint glyph, bool ok, long spent, int segments)
    {
        const long Start = 1L << 24;
        long budget = Start;
        var sink = new Counter();
        Assert.Equal(ok, f.DrawGlyph(glyph, ref sink, ref budget));
        Assert.Equal(segments, sink.Segments);
        Assert.Equal(spent, Start - budget);
    }

    [Fact]
    public void PaintExtentsShareTheOutlineBudget()
    {
        // COLR::get_extents paints into hb_paint_extents, whose live budget is also the paint context's
        // (hb_paint_context_t::budget) and the draw session's of each glyph clip: loading the clip
        // glyph's outline spends it, not only the segments the extents sink receives.
        var font = new Font(new Face(File.ReadAllBytes(ApiFont("test_glyphs-glyf_colr_1.ttf"))));
        const uint Glyph = 10, Clip = 10; // PaintGlyph (clip glyph 10) of a two-stop linear gradient
        var counter = new Counter();
        long draw = 1L << 24;
        Assert.True(font.DrawGlyph(Clip, ref counter, ref draw));
        long outline = (1L << 24) - draw + counter.Segments;
        const long Stops = 2 * 16; // ColorLine::get_color_stops spends HB_BUDGET_16 per stop

        PaintExtentsContext c = PaintExtentsContext.Rent();
        try
        {
            Assert.True(OT.Color.Colr.PaintGlyph(font, Glyph, ref c, 0, Color.Black, clip: false));
            Assert.Equal(outline + Stops, PaintExtentsContext.GlyphBudget - c.BudgetRemaining);
            Assert.False(c.Extents.IsVoid);

            // Too little for the clip glyph's points: the outline is not loaded and the clip is empty.
            c.Clear();
            c.BudgetRemaining = 10;
            Assert.True(OT.Color.Colr.PaintGlyph(font, Glyph, ref c, 0, Color.Black, clip: false));
            Assert.True(c.Extents.IsVoid);
        }
        finally
        {
            c.Return();
        }
    }
}
