using System.Numerics;
using HarfBuzz.Raster;
using HarfBuzz.Shaping;
using HarfBuzz.Tests.ShapeSuite;

namespace HarfBuzz.Tests;

/// <summary>Variable font instances: gvar outlines, varied advances and the fvar axis API.</summary>
public class VariableFontTests
{
    private static FontFace NotoSansVf() =>
        FontFace.Load(File.ReadAllBytes(Path.Combine(ShapeTestFiles.ReferenceRoot, "in-house", "fonts", "NotoSans-VF.abc.ttf")));

    // VARC (variable composites) extents; expected values from HarfBuzz 15.2 (scripts/hbref.cc --metrics).
    [Theory]
    [InlineData("varc-ac00-ac01.ttf", 1u, "", 50, 803, 837, -885)]
    [InlineData("varc-ac00-ac01.ttf", 1u, "wght=700", 27, 818, 875, -915)]
    [InlineData("varc-ac00-ac01.ttf", 2u, "wght=700", 39, 818, 870, -926)]
    [InlineData("varc-6868.ttf", 1u, "", 43, 850, 915, -934)]
    [InlineData("varc-6868.ttf", 1u, "wght=700", 33, 864, 937, -956)]
    [InlineData("varc-ac01-conditional.ttf", 1u, "", 58, 746, 692, -840)]
    [InlineData("varc-ac01-conditional.ttf", 1u, "wght=700", 39, 818, 870, -926)]
    [InlineData("varc-short-cff2.otf", 3u, "", 600, 200, 200, -200)]
    public void VarcExtents(string file, uint glyph, string variations, int xBearing, int yBearing, int width, int height) =>
        Cff2ExtentsAtInstances(file, glyph, variations, xBearing, yBearing, width, height);

    // CFF2 extents (hb-ot-cff2 blend) at instances; expected values from HarfBuzz 15.2 (scripts/hbref.cc --metrics).
    [Theory]
    [InlineData("AdobeVFPrototype-Subset.otf", 1u, "", 51, 731, 472, -846)]
    [InlineData("AdobeVFPrototype-Subset.otf", 1u, "wght=500", 51, 747, 423, -862)]
    [InlineData("AdobeVFPrototype-Subset.otf", 2u, "wght=200,xxxx=50", 51, 756, 395, -871)]
    [InlineData("TestCFF2VF.otf", 1u, "wght=700", 8, 652, 584, -652)]
    [InlineData("TestCFF2VF.otf", 2u, "wght=700", 30, 652, 540, -652)]
    public void Cff2ExtentsAtInstances(string file, uint glyph, string variations, int xBearing, int yBearing, int width, int height)
    {
        string path = Path.Combine(ShapeTestFiles.ReferenceRoot, "..", "..", "api", "fonts", file);
        var font = new Font(new Face(File.ReadAllBytes(path), 0));
        if (variations.Length > 0)
        {
            font.SetVariations([.. variations.Split(',').Select(v => Variation.TryParse(v, out Variation x) ? x : throw new FormatException(v))]);
        }
        Assert.True(font.TryGetGlyphExtents(glyph, out GlyphExtents e));
        Assert.Equal(new GlyphExtents(xBearing, yBearing, width, height), e);
        var bounds = new BoundsSink();
        Assert.True(font.DrawGlyph(glyph, ref bounds));
        Assert.False(bounds.IsEmpty);
    }

    [Fact]
    public void AxesComeFromFvar()
    {
        FontFace face = NotoSansVf();
        Assert.True(face.IsVariable);
        Assert.Contains(new VariationAxis(Tag.Create("wght"), 100, 400, 900), face.VariationAxes);
        Assert.Contains(new VariationAxis(Tag.Create("wdth"), 62.5f, 100, 100), face.VariationAxes);
    }

    [Fact]
    public void InstancesVaryOutlinesAdvancesAndWeight()
    {
        FontFace regular = NotoSansVf();
        FontFace black = regular.WithVariations([new Variation(Tag.Create("wght"), 900)]);
        Assert.NotSame(regular, black);
        Assert.Equal(400, regular.Weight.Value);
        Assert.Equal(900, black.Weight.Value);
        Assert.Equal(900, black.Variations[0].Value);
        GlyphId a = regular.GetGlyphIndex('a');
        Assert.True(black.GetAdvanceWidth(a) > regular.GetAdvanceWidth(a));
        Assert.True(regular.TryGetGlyphBounds(a, out GlyphBounds rb));
        Assert.True(black.TryGetGlyphBounds(a, out GlyphBounds bb));
        Assert.True(bb.XMax - bb.XMin > rb.XMax - rb.XMin);
        // Shaping sees the instance's advances.
        float regularWidth = TextShaper.Shared.Shape("abc", regular, 100)[0].XAdvance;
        float blackWidth = TextShaper.Shared.Shape("abc", black, 100)[0].XAdvance;
        Assert.Equal(black.GetAdvanceWidth(a) / (float)black.UnitsPerEm * 100, blackWidth, 2);
        Assert.True(blackWidth > regularWidth);
        // And the rasterizer the instance's outline: a bolder 'a' covers more pixels.
        byte[] rm = GlyphRasterizer.Shared.Rasterize(regular, a, 64, Vector2.Zero, out _);
        byte[] bm = GlyphRasterizer.Shared.Rasterize(black, a, 64, Vector2.Zero, out _);
        Assert.True(bm.Sum(b => (long)b) > rm.Sum(b => (long)b) * 1.2);
    }

    [Fact]
    public void DefaultInstanceOutlinesMatchTheStaticPath()
    {
        FontFace regular = NotoSansVf();
        FontFace atDefault = regular.WithVariations([new Variation(Tag.Create("wght"), 400)]);
        foreach (char c in "abc")
        {
            GlyphId g = regular.GetGlyphIndex(c);
            var expected = new BoundsSink();
            var actual = new BoundsSink();
            regular.GetGlyphOutline(g, ref expected);
            atDefault.GetGlyphOutline(g, ref actual);
            Assert.Equal(expected.Bounds, actual.Bounds);
            Assert.Equal(regular.GetAdvanceWidth(g), atDefault.GetAdvanceWidth(g));
        }
    }

    [Fact]
    public void StaticFacesIgnoreVariations()
    {
        FontFace plex = TestFonts.PlexRegular;
        Assert.Same(plex, plex.WithVariations([new Variation(Tag.Create("wght"), 700)]));
        Assert.Empty(plex.VariationAxes);
    }

    private static byte[] ApiFontBytes(string name) =>
        File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShapeSuite.ShapeTestFiles.ReferenceRoot))!, "api", "fonts", name));

    /// <summary>avar2 (hb-ot-var-avar-table v2): normalized coordinates as HarfBuzz 15.2 computes them.</summary>
    [Theory]
    [InlineData(new float[] { 100, 50, -200, 10, 8, 0 }, new[] { -13926, -16384, -16384, -16384, -16384, -16384 })]
    [InlineData(new float[] { 300, 87.5f, -112.5f, 47.5f, 42, 250 }, new[] { -3208, -4096, -9598, -6311, 3529, -8956 })]
    [InlineData(new float[] { 700, 162.5f, 62.5f, 122.5f, 110, 750 }, new[] { 8213, 10240, 9186, 10210, 12099, 11731 })]
    [InlineData(new float[] { 900, 200, 150, 160, 144, 1000 }, new[] { 10650, 16384, 16384, 16384, 16384, 16384 })]
    public void Avar2Normalization(float[] design, int[] expected)
    {
        var fvar = new OT.Var.Fvar(new Face(ApiFontBytes("TestAvar2Instance.ttf")));
        Assert.Equal(expected, fvar.Normalize(design));
    }

    /// <summary>An avar table that fails the sanitizer is ignored: coordinates are only fvar-normalized.</summary>
    [Fact]
    public void TruncatedAvarIsIgnored()
    {
        byte[] data = ApiFontBytes("TestAvar2Instance.ttf");
        int tables = (data[4] << 8) | data[5];
        for (int i = 0; i < tables; i++)
        {
            int record = 12 + (i * 16);
            if (data[record] == 'a' && data[record + 1] == 'v' && data[record + 2] == 'a' && data[record + 3] == 'r')
            {
                // One byte short: the avar2 ItemVariationStore at the end no longer fits.
                int length = (data[record + 12] << 24) | (data[record + 13] << 16) | (data[record + 14] << 8) | data[record + 15];
                length--;
                (data[record + 12], data[record + 13], data[record + 14], data[record + 15]) = ((byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length);
            }
        }
        var fvar = new OT.Var.Fvar(new Face(data));
        float[] design = [300, 87.5f, -112.5f, 47.5f, 42, 250];
        int[] expected = new int[design.Length];
        for (int a = 0; a < design.Length; a++)
        {
            expected[a] = ((int)MathF.Round(fvar.NormalizeAxisValue(a, design[a]) * 65536f, MidpointRounding.AwayFromZero) + 2) >> 2;
        }
        Assert.Equal(expected, fvar.Normalize(design));
    }

    /// <summary>
    /// Outlines are bit-identical to HarfBuzz 15.2's floats: gvar tuples that apply to all points (with no private
    /// point numbers anywhere) add straight onto the points one tuple at a time (<c>decompile_deltas_add_to_points</c>),
    /// and VARC leaves are scaled first and then transformed point by point (<c>hb_transforming_pen</c>) with
    /// <c>translate</c>'s <c>x0 += xx * x + xy * y</c>. Expected bits from scripts like the GPU oracle's, against 15.2.
    /// </summary>
    [Fact]
    public void OutlinesAreBitIdenticalToHarfBuzz()
    {
        var gvar = new Font(new Face(ApiFontBytes("varc-ac00-ac01.ttf")));
        gvar.SetVariationCoordsNormalized([5000, -3000, 2000, 1000, -7000]);
        Assert.Equal(["Q 43c14184 42eec988 43e10322 434e6aeb", "Q 44006260 4392b889 4408bc4f 43ca1650"], Bits(gvar, 4)[2..4]);
        var varc = new Font(new Face(ApiFontBytes("varc-6868.ttf")));
        Assert.Equal("M 43e358bf 440fa9bc", Bits(varc, 1)[0]);
    }

    // The advance and variation-store scalar caches belong to one set of coordinates: shaping with one font while
    // its variations change gives each instance's own advances and GPOS deltas. Expected output from HarfBuzz 15.2.
    [Fact]
    public void VariationCachesFollowCoordinateChanges()
    {
        string path = Path.Combine(HintingOracleTests.RepositoryRoot, ".references/harfbuzz/test/subset/data/fonts/Roboto-Variable.ttf");
        var font = new Font(new Face(File.ReadAllBytes(path)));
        var buffer = new Buffer();
        string Shape(string variations)
        {
            font.SetVariations([.. variations.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => Variation.TryParse(v, out Variation x) ? x : throw new FormatException(v))]);
            buffer.ClearContents();
            buffer.AddUtf16("AVATAR Typography: Wave, Tower");
            buffer.GuessSegmentProperties();
            Shaper.Shape(font, buffer);
            return buffer.SerializeGlyphs(font, SerializeFlags.NoClusters | SerializeFlags.GlyphFlags);
        }
        const string bold = "[gid37+1296|gid58+1263#1|gid37+1253#1|gid56+1162#1|gid37+1376#1|gid54+1312|gid4+455|gid56+1190#1|gid93+1031#1|gid84+1152|gid83+1156|gid75+1170|gid86+717|gid69+1096#1|gid84+1152|gid76+1147|gid93+1031|gid30+577|gid4+509|gid59+1759|gid69+1081#1|gid90+1024#1|gid73+1106#1|gid16+504|gid4+455|gid56+1096#1|gid83+1156#1|gid91+1504|gid73+1106|gid86+750]";
        const string regular = "[gid37+1249|gid58+1229#1|gid37+1207#1|gid56+1143#1|gid37+1336#1|gid54+1262|gid4+468|gid56+1150#1|gid93+969#1|gid84+1150|gid83+1168|gid75+1150|gid86+654|gid69+1114#1|gid84+1150|gid76+1128|gid93+969|gid30+496|gid4+508|gid59+1784|gid69+1099#1|gid90+979#1|gid73+1086#1|gid16+403|gid4+468|gid56+1123#1|gid83+1168#1|gid91+1539|gid73+1086|gid86+694]";
        const string lightCondensed = "[gid37+1068|gid58+1064#1|gid37+1026#1|gid56+1019#1|gid37+1155#1|gid54+1161|gid4+428|gid56+1026#1|gid93+880#1|gid84+1024|gid83+1034|gid75+1025|gid86+594|gid69+991#1|gid84+1024|gid76+1013|gid93+880|gid30+416|gid4+468|gid59+1597|gid69+976#1|gid90+879#1|gid73+962#1|gid16+393|gid4+428|gid56+999#1|gid83+1034#1|gid91+1379|gid73+962|gid86+634]";
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(bold, Shape("wght=700"));
            Assert.Equal(regular, Shape(""));
            Assert.Equal(lightCondensed, Shape("wght=300,wdth=80"));
        }
    }

    [Fact]
    public void SteadyStateShapingOfAVariableInstanceDoesNotAllocate()
    {
        var debuggable = (System.Diagnostics.DebuggableAttribute?)Attribute.GetCustomAttribute(
            typeof(Shaper).Assembly, typeof(System.Diagnostics.DebuggableAttribute));
        if (debuggable?.IsJITOptimizerDisabled == true)
        {
            Assert.Skip("Allocation-free shaping is only guaranteed for optimized builds; run with -c Release.");
        }
        string path = Path.Combine(HintingOracleTests.RepositoryRoot, ".references/harfbuzz/test/subset/data/fonts/Roboto-Variable.ttf");
        var font = new Font(new Face(File.ReadAllBytes(path)));
        font.SetVariations([new Variation(Tag.Create("wght"), 700)]);
        var buffer = new Buffer();
        void Shape()
        {
            buffer.ClearContents();
            buffer.AddUtf16("AVATAR Typography: Wave, Tower");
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

    private static List<string> Bits(Font font, uint glyph)
    {
        var sink = new BitsSink { Lines = [] };
        font.DrawGlyph(glyph, ref sink);
        return sink.Lines;
    }

    private struct BitsSink : IGlyphOutlineSink
    {
        public List<string> Lines;

        private static string B(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);

        public readonly void MoveTo(float x, float y) => Lines.Add($"M {B(x)} {B(y)}");

        public readonly void LineTo(float x, float y) => Lines.Add($"L {B(x)} {B(y)}");

        public readonly void QuadraticTo(float cx, float cy, float x, float y) => Lines.Add($"Q {B(cx)} {B(cy)} {B(x)} {B(y)}");

        public readonly void CubicTo(float c1x, float c1y, float c2x, float c2y, float x, float y) => Lines.Add($"C {B(c1x)} {B(c1y)} {B(c2x)} {B(c2y)} {B(x)} {B(y)}");

        public readonly void Close() => Lines.Add("Z");
    }
}
