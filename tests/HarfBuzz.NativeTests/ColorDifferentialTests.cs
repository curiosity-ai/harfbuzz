namespace HarfBuzz.NativeTests;

/// <summary>Color fonts against native HarfBuzz: palettes, COLRv0 layers, COLRv1 paint traces, PNG glyphs.</summary>
public sealed partial class DifferentialTests
{
    // Color fonts of the corpus that differ from native 15.0. All 6 are known: CBDT format 19
    // images (4 fonts, supported since HarfBuzz 15.2) and linear gradients with P1 or P2 at P0 that
    // 15.2 no longer paints (2). (colr-short-colorline.ttf matches since COLR is sanitized.)
    private const int ColorBaseline = 6;

    private static readonly Tag[] ColorTables = [Tag.Create("COLR"), Tag.Create("CPAL"), Tag.Create("CBDT"), Tag.Create("sbix")];

    private static bool IsColorFont(Face face) => ColorTables.Any(face.HasTable);

    [Fact]
    public void ColorFonts() => RunPerFont("color", Baselines.For(ColorBaseline), (font, managed, native, report) =>
    {
        Face face = managed.Face;
        if (!IsColorFont(face))
        {
            return;
        }
        if (OtColor.PaletteCount(face) != native.PaletteCount)
        {
            report($"palette count: native {native.PaletteCount}, managed {OtColor.PaletteCount(face)}");
            return;
        }
        for (int p = 0; p < OtColor.PaletteCount(face); p++)
        {
            uint[] expected = native.PaletteColors((uint)p);
            var colors = new Color[expected.Length + 1];
            int total = OtColor.GetPaletteColors(face, p, 0, colors, out int count);
            if (total != expected.Length || count != expected.Length || !colors.Take(count).Select(c => c.Value).SequenceEqual(expected))
            {
                report($"palette {p}: native [{string.Join(' ', expected.Select(c => c.ToString("X8")))}], managed [{string.Join(' ', colors.Take(count).Select(c => c.Value.ToString("X8")))}]");
                return;
            }
        }
        int glyphs = Math.Min(face.GlyphCount, 400);
        if (face.HasTable(Tag.Create("fvar")))
        {
            // A named instance first, so variable paints, clip boxes and color stops are compared too.
            native.SetNamedInstance(1);
            managed.Font.SetVariationNamedInstance(1);
            for (uint g = 0; g < glyphs; g++)
            {
                List<string> expected = native.Paint(g, 0, 0x000000FF);
                var trace = new PaintTrace();
                var recorder = new ManagedPaintRecorder(trace);
                managed.Font.PaintGlyph(g, ref recorder, 0, Color.Black);
                if (!trace.Lines.SequenceEqual(expected))
                {
                    int at = 0;
                    while (at < expected.Count && at < trace.Lines.Count && expected[at] == trace.Lines[at])
                    {
                        at++;
                    }
                    report($"glyph {g} at named instance 1: paint differs at call {at}: native '{expected.ElementAtOrDefault(at)}', managed '{trace.Lines.ElementAtOrDefault(at)}'");
                    return;
                }
            }
            native.SetNamedInstance(0xFFFF);
            managed.Font.SetVariationCoordsNormalized([]);
        }
        // Synthetic slant and bold (paint transforms, nested PaintColrGlyph, glyph extents through the paint), against
        // 15.2 only: 15.0 emboldens empty extents and differs on 38 more fonts.
        ReadOnlySpan<(float, float, float, bool)> synthetic = Baselines.OracleIsSpecVersion ? [(0.25f, 0.03f, 0.02f, false), (-0.2f, 0.04f, 0f, true)] : [];
        foreach ((float slant, float xb, float yb, bool inPlace) in synthetic)
        {
            native.SetSynthetic(slant, xb, yb, inPlace);
            managed.Font.SetSyntheticSlant(slant);
            managed.Font.SetSyntheticBold(xb, yb, inPlace);
            for (uint g = 0; g < glyphs; g++)
            {
                native.TryGetExtents(g, out GlyphExtents ne);
                managed.Font.TryGetGlyphExtents(g, out GlyphExtents me);
                if (ne != me)
                {
                    report($"glyph {g} synthetic {slant}/{xb}/{yb}/{inPlace}: extents native {ne}, managed {me}");
                    return;
                }
                List<string> expected = native.Paint(g, 0, 0x000000FF);
                var trace = new PaintTrace();
                var recorder = new ManagedPaintRecorder(trace);
                managed.Font.PaintGlyph(g, ref recorder, 0, Color.Black);
                if (!trace.Lines.SequenceEqual(expected))
                {
                    int at = 0;
                    while (at < expected.Count && at < trace.Lines.Count && expected[at] == trace.Lines[at])
                    {
                        at++;
                    }
                    report($"glyph {g} synthetic {slant}/{xb}/{yb}/{inPlace}: paint differs at call {at}: native '{expected.ElementAtOrDefault(at)}', managed '{trace.Lines.ElementAtOrDefault(at)}'");
                    return;
                }
            }
        }
        native.SetSynthetic(0, 0, 0, false);
        managed.Font.SetSyntheticSlant(0);
        managed.Font.SetSyntheticBold(0, 0, false);
        var layers = new ColorLayer[256];
        foreach (uint ppem in new uint[] { 0, 20, 109 })
        {
            native.SetPpem(ppem, ppem);
            managed.Font.XPpem = managed.Font.YPpem = ppem;
            for (uint g = 0; g < glyphs; g++)
            {
                if (ppem == 0)
                {
                    (uint Glyph, uint Color)[] expectedLayers = native.Layers(g);
                    int n = OtColor.GetGlyphLayers(face, g, 0, layers, out int got);
                    if (n != expectedLayers.Length || !layers.Take(got).Select(l => (l.Glyph, l.ColorIndex)).SequenceEqual(expectedLayers.Take(got)))
                    {
                        report($"glyph {g} layers: native {expectedLayers.Length}, managed {n}");
                        return;
                    }
                    if (OtColor.GlyphHasPaint(face, g) != native.GlyphHasPaint(g))
                    {
                        report($"glyph {g} has paint: native {native.GlyphHasPaint(g)}");
                        return;
                    }
                }
                byte[] png = native.ReferencePng(g);
                if (!OtColor.GlyphReferencePng(managed.Font, g).Span.SequenceEqual(png))
                {
                    report($"glyph {g} at ppem {ppem}: PNG differs (native {png.Length} bytes, managed {OtColor.GlyphReferencePng(managed.Font, g).Length})");
                    return;
                }
                foreach (uint palette in new uint[] { 0, 1 })
                {
                    const uint Foreground = 0x112233FF;
                    List<string> expected = native.Paint(g, palette, Foreground);
                    var trace = new PaintTrace();
                    var recorder = new ManagedPaintRecorder(trace);
                    managed.Font.PaintGlyph(g, ref recorder, palette, new Color(Foreground));
                    if (!trace.Lines.SequenceEqual(expected))
                    {
                        int at = 0;
                        while (at < expected.Count && at < trace.Lines.Count && expected[at] == trace.Lines[at])
                        {
                            at++;
                        }
                        report($"glyph {g} palette {palette} ppem {ppem}: paint differs at call {at}: native '{expected.ElementAtOrDefault(at)}', managed '{trace.Lines.ElementAtOrDefault(at)}'\n  native: {string.Join(" | ", expected.Skip(Math.Max(0, at - 3)).Take(8))}\n  managed: {string.Join(" | ", trace.Lines.Skip(Math.Max(0, at - 3)).Take(8))}");
                        return;
                    }
                }
            }
        }
    });

    // fill_glyph and push_group_for (hb_paint_funcs 14.2/14.3): native paint funcs that set them against a managed
    // struct recorder that implements them, so the trace shows where COLR calls each (COLRv0 layers and solid
    // PaintGlyph fills; the two groups of PaintComposite) rather than their default decomposition.
    [Fact]
    public void ColorFontsFullPaintFuncs() => RunPerFont("color full paint funcs", Baselines.For(ColorBaseline), (font, managed, native, report) =>
    {
        if (!IsColorFont(managed.Face))
        {
            return;
        }
        int glyphs = Math.Min(managed.Face.GlyphCount, 400);
        foreach (uint palette in new uint[] { 0, 1 })
        {
            for (uint g = 0; g < glyphs; g++)
            {
                const uint Foreground = 0x112233FF;
                List<string> expected = native.Paint(g, palette, Foreground, full: true);
                var trace = new PaintTrace();
                var recorder = new ManagedFullPaintRecorder(trace);
                managed.Font.PaintGlyph(g, ref recorder, palette, new Color(Foreground));
                if (!trace.Lines.SequenceEqual(expected))
                {
                    int at = 0;
                    while (at < expected.Count && at < trace.Lines.Count && expected[at] == trace.Lines[at])
                    {
                        at++;
                    }
                    report($"glyph {g} palette {palette}: paint differs at call {at}: native '{expected.ElementAtOrDefault(at)}', managed '{trace.Lines.ElementAtOrDefault(at)}'");
                    return;
                }
            }
        }
    });
}
