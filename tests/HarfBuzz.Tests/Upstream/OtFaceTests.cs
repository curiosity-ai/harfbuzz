// Port of test/api/test-ot-face.c: every face/font query on the empty font (and, as upstream's fuzzer
// does with test_font, on a few real fonts) must neither throw nor read out of bounds.
using HarfBuzz;
using static HarfBuzz.Tests.Upstream.ApiFonts;

namespace HarfBuzz.Tests.Upstream;

public sealed class OtFaceTests
{
    private struct NullSink : IGlyphOutlineSink
    {
        public void MoveTo(float x, float y) { }
        public void LineTo(float x, float y) { }
        public void QuadraticTo(float cx, float cy, float x, float y) { }
        public void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) { }
        public void Close() { }
    }

    private static long TestFont(Font font, uint cp)
    {
        long result = 0;
        Face face = font.Face;
        var set = new Set();
        face.CollectUnicodes(set);
        face.CollectVariationSelectors(set);
        face.CollectVariationUnicodes(cp, set);
        font.TryGetNominalGlyph(cp, out uint g);
        font.TryGetVariationGlyph(cp, cp, out g);
        font.GetGlyphHAdvance(cp);
        font.GetGlyphVAdvance(cp);
        font.TryGetGlyphHOrigin(cp, out int x, out int y);
        font.TryGetGlyphVOrigin(cp, out x, out y);
        font.TryGetGlyphExtents(cp, out GlyphExtents extents);
        font.TryGetGlyphContourPoint(cp, 0, out x, out y);
        char[] buf = new char[5];
        font.TryGetGlyphName(cp, buf, out int len);
        font.TryGetGlyphFromName(buf.AsSpan(0, len), out g);

        OtColor.HasPalettes(face);
        OtColor.PaletteCount(face);
        OtColor.PaletteNameId(face, (int)cp);
        OtColor.PaletteColorNameId(face, (int)cp);
        OtColor.PaletteFlags(face, (int)cp);
        OtColor.GetPaletteColors(face, (int)cp, 0, [], out _);
        OtColor.HasLayers(face);
        OtColor.GetGlyphLayers(face, cp, 0, [], out _);
        OtColor.HasSvg(face);
        OtColor.GlyphReferenceSvg(face, cp);
        OtColor.HasPng(face);
        OtColor.GlyphReferencePng(font, cp);

        uint[] feature = [0];
        AatLayoutInfo.GetFeatureTypes(face, 0, feature, out int count);
        AatLayoutInfo.FeatureTypeGetNameId(face, 3);
        var setting = new AatFeatureSelectorInfo[1];
        AatLayoutInfo.FeatureTypeGetSelectorInfos(face, 18, 0, setting, out count, out _);
        result += count + feature[0];

        OtLayoutInfo.TryGetBaseline(font, LayoutBaselineTag.Hanging, Direction.RightToLeft, Script.Hangul, Language.Invalid, out _);
        OtLayoutInfo.HasGlyphClasses(face);
        OtLayoutInfo.HasSubstitution(face);
        OtLayoutInfo.HasPositioning(face);
        Tag gsub = OtLayoutInfo.GsubTableTag;
        OtLayoutInfo.GetScriptTags(face, gsub, 0, [], out _);
        OtLayoutInfo.GetFeatureTags(face, gsub, 0, [], out _);
        OtLayoutInfo.TableFindScript(face, gsub, new Tag(Script.Hangul.Tag), out _);
        OtLayoutInfo.GetLanguageTags(face, gsub, 0, 0, [], out _);
        OtLayoutInfo.GetFeatureTags(face, gsub, 0, 0, 0, [], out _);
        uint[] glyphs = new uint[1];
        OtLayoutInfo.GetExtenderGlyphs(face, Script.Arabic, Language.Invalid, 0, glyphs, out count);
        if (count != 0)
        {
            result += glyphs[0];
        }
        OtLayoutInfo.GetLigatureCarets(font, Direction.LeftToRight, cp, 0, [], out _);
        OtLayoutInfo.TryGetSizeParams(face, out _);
        OtLayoutInfo.LanguageFindFeature(face, gsub, 0, OtLayoutInfo.DefaultLanguageIndex, "cv01", out int featureIndex);
        OtLayoutInfo.TryGetFeatureNameIds(face, gsub, featureIndex, out _);
        OtLayoutInfo.GetFeatureCharacters(face, gsub, featureIndex, 0, new uint[1], out _);
        OtLayoutInfo.GetFeatureIndexes(face, gsub, 0, 0, 0, new int[1], out _);

        OtMath.HasData(face);
        for (int c = 0; c <= (int)MathConstant.RadicalDegreeBottomRaisePercent; c++)
        {
            OtMath.GetConstant(font, (MathConstant)c);
        }
        OtMath.GetGlyphItalicsCorrection(font, cp);
        OtMath.GetGlyphTopAccentAttachment(font, cp);
        OtMath.IsGlyphExtendedShape(face, cp);
        OtMath.GetGlyphKerning(font, cp, MathKern.BottomRight, 0);
        OtMath.GetGlyphKernings(font, cp, MathKern.BottomRight, 0, new MathKernEntry[5], out _);
        OtMath.GetGlyphVariants(font, cp, Direction.LeftToRight, 0, new MathGlyphVariant[5], out _);
        OtMath.GetGlyphVariants(font, cp, Direction.TopToBottom, 0, [], out _);
        OtMath.GetMinConnectorOverlap(font, Direction.LeftToRight);
        OtMath.GetGlyphAssembly(font, cp, Direction.LeftToRight, 0, new MathGlyphPart[5], out _, out _);
        OtMath.GetGlyphAssembly(font, cp, Direction.TopToBottom, 0, [], out _, out _);

        OtMeta.GetEntryTags(face, 0, [], out _);
        OtMeta.ReferenceEntry(face, OtMetaTag.DesignLanguages);

        OtMetricsInfo.TryGetPosition(font, MetricsTag.HorizontalAscender, out _);
        OtMetricsInfo.GetVariation(font, MetricsTag.UnderlineOffset);
        OtMetricsInfo.GetXVariation(font, MetricsTag.StrikeoutOffset);
        OtMetricsInfo.GetYVariation(font, MetricsTag.SuperscriptEmXOffset);

        OtName.ListNames(face);
        byte[] name = new byte[5];
        OtName.GetUtf8(face, (OtNameId)cp, Language.Invalid, name, out len);
        OtName.GetUtf16(face, (OtNameId)cp, Language.Invalid, [], out _);
        OtName.GetUtf32(face, (OtNameId)cp, Language.Invalid, [], out _);

        OtVar.GetAxisCount(face);
        OtVar.GetAxisInfos(face, 0, [], out _);
        OtVar.NormalizeVariations(face, [], []);
        OtVar.NormalizeCoords(face, [], []);

        var sink = new NullSink();
        font.DrawGlyph(cp, ref sink);

        return result + g + x + y + len + extents.Height + extents.Width + extents.XBearing + extents.YBearing;
    }

    [Fact]
    public void test_ot_face_empty() => TestFont(new Font(new Face(ReadOnlyMemory<byte>.Empty)), 0);

    [Theory]
    [InlineData("fonts/MathTestFontFull.otf")]
    [InlineData("fonts/cv01.otf")]
    [InlineData("fonts/meta.ttf")]
    [InlineData("fonts/Estedad-VF.ttf")]
    [InlineData("fonts/NotoNastaliqUrdu-Regular.ttf")]
    public void TestFontOnRealFonts(string path)
    {
        var font = new Font(Face(path));
        for (uint cp = 0; cp < 64; cp += 7)
        {
            TestFont(font, cp);
        }
    }

    [Fact]
    public void test_ot_var_axis_on_zero_named_instance() => Assert.NotEqual(0, OtVar.GetAxisCount(Face("fonts/Zycon.ttf")));

    [Fact]
    public void test_ot_font_v_origin_extents_overflow()
    {
        byte[] data =
        [
            0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00,
            0x43, 0x4f, 0x4c, 0x52, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1c,
            0x00, 0x00, 0x00, 0x46, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x22, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x31, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0a,
            0x02, 0xff, 0xff, 0x40, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x0c, 0x01, 0x00, 0x00, 0x80, 0x00, 0x00, 0x01,
            0x7f, 0xff,
        ];
        var face = new Face(data);
        face.SetUpem(1);
        var font = new Font(face);
        font.SetScale(65536, 65536);
        Assert.True(font.TryGetGlyphExtents(0, out GlyphExtents extents));
        Assert.Equal(int.MinValue, extents.Height);
        Assert.True(font.TryGetGlyphVOrigin(0, out _, out int y));
        Assert.Equal(1073709056, y);
    }

    [Fact]
    public void test_ot_font_v_origin_cache_invalidated_by_scale()
    {
        var font = new Font(Face("fonts/Mplus1p-Regular.660E.ttf"));
        Assert.True(font.TryGetNominalGlyph(0x660E, out uint glyph));
        font.SetScale(1000, 1000);
        Assert.True(font.TryGetGlyphVOrigin(glyph, out _, out int y1));
        font.SetScale(1000, 2000);
        Assert.True(font.TryGetGlyphVOrigin(glyph, out _, out int y2));
        Assert.Equal(y1 * 2, y2);
    }
}
