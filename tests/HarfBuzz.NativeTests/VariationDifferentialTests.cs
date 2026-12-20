namespace HarfBuzz.NativeTests;

/// <summary>Variable glyf fonts at a named instance: gvar outlines, advances and extents against native HarfBuzz.</summary>
public sealed partial class DifferentialTests
{
    // Variable glyf fonts of the corpus that differ from native 15.0 at named instance 1, all known:
    // VARC glyphs (10 fonts, not ported), COLR glyph extents (3, not ported) and one anchored
    // composite that 15.0 places differently from 15.2 (27b2c982…, whose variations.tests pass).
    private const int VariationBaseline = 1;

    [Fact]
    public void VariableGlyphs() => RunPerFont("variations", Baselines.For(VariationBaseline), (font, managed, native, report) =>
    {
        Face face = managed.Face;
        if (!face.HasTable(Tag.Create("fvar")) || !face.HasTable(Tag.Create("gvar")) || !face.HasTable(Tag.Create("glyf")))
        {
            return;
        }
        native.SetNamedInstance(1);
        managed.Font.SetVariationNamedInstance(1);
        foreach (uint g in GlyphsToProbe(native.GlyphCount))
        {
            var nc = PathNormalizer.Contours(native.Draw(g));
            var mc = PathNormalizer.Contours(managed.DrawWithFont(g));
            string? diff = ComparePaths(nc, mc, 0.01f);
            if (diff is not null)
            {
                report($"glyph {g} outline: {diff}");
                return;
            }
            if (managed.Font.GetGlyphHAdvance(g) is int ma && native.HAdvance(g) is int na && ma != na)
            {
                report($"glyph {g}: h advance {na} vs {ma} (native vs managed)");
                return;
            }
            // Native 15.0 rounds variable glyf extents; 15.2 (the spec) floors and ceils them: allow a unit.
            if (managed.Font.TryGetGlyphExtents(g, out GlyphExtents mx) is var mok && native.TryGetExtents(g, out GlyphExtents nx) is var nok &&
                (mok != nok || Math.Abs(mx.XBearing - nx.XBearing) > 1 || Math.Abs(mx.YBearing - nx.YBearing) > 1 || Math.Abs(mx.Width - nx.Width) > 2 || Math.Abs(mx.Height - nx.Height) > 2))
            {
                report($"glyph {g}: extents {(nok ? nx : "none")} vs {(mok ? mx : "none")} (native vs managed)");
                return;
            }
        }
    });
}
