using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HarfBuzz.Tests.HbRaster;
using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>Helpers shared by the ports of HarfBuzz's <c>test/vector/test-vector-*.c</c> programs.</summary>
internal static class VectorTestUtil
{
    public static string Doc(byte[]? blob)
    {
        Assert.NotNull(blob);
        return Encoding.Latin1.GetString(blob);
    }

    public static int Count(string doc, string needle)
    {
        int found = 0;
        for (int i = doc.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = doc.IndexOf(needle, i + 1, StringComparison.Ordinal))
        {
            found++;
        }
        return found;
    }

    public static bool Has(string doc, string needle) => doc.Contains(needle, StringComparison.Ordinal);

    public static Font OpenFont(string name) => RasterApiTests.OpenFont(name);

    public static uint Glyph(Font font, uint unicode)
    {
        Assert.True(font.TryGetNominalGlyph(unicode, out uint glyph));
        return glyph;
    }

    public static VectorPaint Paint(VectorFormat format, VectorExtents? extents = null)
    {
        VectorPaint paint = VectorPaint.CreateOrFail(format)!;
        Assert.NotNull(paint);
        if (extents is { } e)
        {
            paint.SetExtents(e);
        }
        return paint;
    }

    /// <summary>Paints <paramref name="glyph"/> with expanding extents and renders it.</summary>
    public static string RenderGlyph(VectorFormat format, Font font, uint glyph)
    {
        VectorPaint paint = Paint(format);
        paint.PaintGlyph(font, glyph, VectorExtentsMode.Expand);
        return Doc(paint.Render());
    }

    public static float ParseFloat(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>The numbers that follow <paramref name="prefix"/> in <paramref name="doc"/> (<c>sscanf</c> "%f %f ...").</summary>
    public static float[] Floats(string doc, int at, int count, string separators = " ")
    {
        var values = new float[count];
        var m = Regex.Match(doc[at..], @"^[^-0-9.]*");
        int pos = at + m.Length;
        for (int i = 0; i < count; i++)
        {
            var n = Regex.Match(doc[pos..], @"^[-+]?[0-9]*\.?[0-9]+(e[-+]?[0-9]+)?");
            Assert.True(n.Success, $"no number at {doc[pos..Math.Min(doc.Length, pos + 20)]}");
            values[i] = ParseFloat(n.Value);
            pos += n.Length;
            while (pos < doc.Length && separators.Contains(doc[pos], StringComparison.Ordinal))
            {
                pos++;
            }
        }
        return values;
    }
}

/// <summary>Ports of the small programs of HarfBuzz's <c>test/vector</c>.</summary>
public sealed class VectorProgramTests
{
    private static readonly VectorExtents Extents100 = new(0, 0, 100, 100);

    // ---- test-vector-svg-clip.c

    private static string RenderClipRect(float x0, float y0, float x1, float y1)
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Svg, Extents100);
        paint.PushClipRectangle(x0, y0, x1, y1);
        paint.Color(false, Color.FromBgra(0, 0, 255, 255));
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    [Fact]
    public void SvgClipRectangleCornersInAnyOrder()
    {
        float[][] corners = [[20, 30, 80, 70], [80, 30, 20, 70], [20, 70, 80, 30], [80, 70, 20, 30]];
        string first = RenderClipRect(corners[0][0], corners[0][1], corners[0][2], corners[0][3]);
        Assert.Contains("<rect x=\"20\" y=\"30\" width=\"60\" height=\"40\"/></clipPath>", first, StringComparison.Ordinal);
        for (int i = 1; i < 4; i++)
        {
            string doc = RenderClipRect(corners[i][0], corners[i][1], corners[i][2], corners[i][3]);
            Assert.DoesNotContain("width=\"-", doc, StringComparison.Ordinal);
            Assert.DoesNotContain("height=\"-", doc, StringComparison.Ordinal);
            Assert.Equal(first, doc);
        }
    }

    // ---- test-vector-svg-prefix.c

    private static string RenderWithPrefix(string prefix, string stored)
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Svg, Extents100);
        paint.SetSvgPrefix(Encoding.UTF8.GetBytes(prefix));
        Assert.Equal(stored, paint.SvgPrefix);
        paint.PushClipRectangle(20, 30, 80, 70);
        paint.Color(false, Color.FromBgra(0, 0, 255, 255));
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    [Theory]
    [InlineData("glyph.1-", "glyph.1-")]
    [InlineData("glyph:1-", "glyph:1-")]
    [InlineData("glyph_1-", "glyph_5F1-")]
    [InlineData("a b", "a_20b")]
    [InlineData("a_20b", "a_5F20b")]
    [InlineData(".notdef", "_2Enotdef")]
    [InlineData("123-", "_3123-")]
    public void SvgPrefixIds(string prefix, string stored)
    {
        string doc = RenderWithPrefix(prefix, stored);
        Assert.Contains($"<clipPath id=\"{stored}c0\">", doc, StringComparison.Ordinal);
        Assert.Contains($"clip-path=\"url(#{stored}c0)\"", doc, StringComparison.Ordinal);
    }

    [Fact]
    public void SvgPrefixEncodingIsInjective()
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Svg);
        string Store(string p)
        {
            paint.SetSvgPrefix(Encoding.UTF8.GetBytes(p));
            return paint.SvgPrefix;
        }
        Assert.NotEqual(Store("glyph.1-"), Store("glyph:1-"));
        Assert.NotEqual(Store("glyph_1-"), Store("glyph:1-"));
        Assert.NotEqual(Store("glyph_1-"), Store("glyph.1-"));
        Assert.NotEqual(Store("a b"), Store("a_20b"));

        string doc = RenderWithPrefix("x\" onload=\"alert(1)", "x_22_20onload_3D_22alert_281_29");
        Assert.Contains("<clipPath id=\"x_22_20onload_3D_22alert_281_29c0\">", doc, StringComparison.Ordinal);
        Assert.Contains("clip-path=\"url(#x_22_20onload_3D_22alert_281_29c0)\"", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("onload=", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("x\" ", doc, StringComparison.Ordinal);
    }

    // ---- test-vector-svg-repeat.c

    private static string RenderRepeat(bool radial, PaintExtend extend)
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Svg);
        paint.SetScaleFactor(64f, 64f);
        paint.SetExtents(new VectorExtents(0, 0, 16, 16));
        ReadOnlySpan<ColorStop> stops = [new(0, false, Color.FromBgra(0, 0, 255, 255)), new(1, false, Color.FromBgra(255, 0, 0, 255))];
        paint.PushClipRectangle(0, 0, 1000, 1000);
        if (radial)
        {
            paint.RadialGradient(new ColorLine(stops, extend), 1000, 0, 50, 1000, 0, 87);
        }
        else
        {
            paint.LinearGradient(new ColorLine(stops, extend), 480, 512, 511, 519, 480 - 7, 512 + 31);
        }
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    [Fact]
    public void SvgRepeatWritesPeriodsFinely()
    {
        Assert.Contains(" x1=\"7.5\" y1=\"8\" x2=\"7.984375\" y2=\"8.109375\" spreadMethod=\"repeat\"", RenderRepeat(false, PaintExtend.Repeat), StringComparison.Ordinal);
        Assert.Contains(" x1=\"7.5\" y1=\"8\" x2=\"7.984375\" y2=\"8.109375\" spreadMethod=\"reflect\"", RenderRepeat(false, PaintExtend.Reflect), StringComparison.Ordinal);
        Assert.Contains(" x1=\"7.5\" y1=\"8\" x2=\"7.98\" y2=\"8.11\" spreadMethod=\"pad\"", RenderRepeat(false, PaintExtend.Pad), StringComparison.Ordinal);
        Assert.Contains(" cx=\"15.625\" cy=\"0\" r=\"1.359375\" fx=\"15.625\" fy=\"0\" fr=\"0.78125\" spreadMethod=\"repeat\"", RenderRepeat(true, PaintExtend.Repeat), StringComparison.Ordinal);
        Assert.Contains(" cx=\"15.625\" cy=\"0\" r=\"1.359375\" fx=\"15.625\" fy=\"0\" fr=\"0.78125\" spreadMethod=\"reflect\"", RenderRepeat(true, PaintExtend.Reflect), StringComparison.Ordinal);
        Assert.Contains(" cx=\"15.62\" cy=\"0\" r=\"1.36\" fx=\"15.62\" fy=\"0\" fr=\"0.78\" spreadMethod=\"pad\"", RenderRepeat(true, PaintExtend.Pad), StringComparison.Ordinal);
    }

    // ---- test-vector-sweep-svg.c

    private static int CheckSweepWedges(float o0, float o1, Color c0, Color c1)
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Svg, Extents100);
        ReadOnlySpan<ColorStop> stops = [new(o0, false, c0), new(o1, false, c1)];
        paint.PushClipRectangle(0, 0, 100, 100);
        paint.SweepGradient(new ColorLine(stops, PaintExtend.Pad), 50, 50, 0f, 6.2831853f);
        paint.PopClip();
        string doc = VectorTestUtil.Doc(paint.Render());

        bool opaque = c0.Alpha == 255 && c1.Alpha == 255;
        int n = 0, overlapping = 0, groups = 0;
        const string Group = "<g shape-rendering=\"crispEdges\">";
        for (int g = doc.IndexOf(Group, StringComparison.Ordinal); g >= 0; g = doc.IndexOf(Group, g + 1, StringComparison.Ordinal))
        {
            int gEnd = doc.IndexOf("</g>", g, StringComparison.Ordinal);
            Assert.True(gEnd >= 0);
            groups++;
            int inGroup = 0;
            int[] prev = new int[3];
            for (int p = doc.IndexOf("<path d=\"M", g, StringComparison.Ordinal); p >= 0 && p < gEnd; p = doc.IndexOf("<path d=\"M", p + 1, StringComparison.Ordinal))
            {
                int end = doc.IndexOf('>', p);
                int corners = 1 + doc[p..end].Count(ch => ch == 'L');
                Assert.True(corners is 3 or 4);
                if (corners == 4)
                {
                    overlapping++;
                }
                int fill = doc.IndexOf("fill=\"#", p, StringComparison.Ordinal);
                Assert.True(fill >= 0 && fill < end);
                fill += "fill=\"#".Length;
                string hex = doc[fill..doc.IndexOf('"', fill)];
                uint v = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                int[] c = hex.Length == 3
                    ? [(int)((v >> 8) & 0xF) * 17, (int)((v >> 4) & 0xF) * 17, (int)(v & 0xF) * 17]
                    : [(int)((v >> 16) & 0xFF), (int)((v >> 8) & 0xFF), (int)(v & 0xFF)];
                Assert.True(hex.Length is 3 or 6);
                if (inGroup != 0)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        Assert.InRange(c[k] - prev[k], -8, 8);
                    }
                }
                prev = c;
                inGroup++;
                n++;
            }
            Assert.True(inGroup != 0);
        }
        Assert.True(groups != 0);
        if (opaque)
        {
            Assert.True(overlapping * 2 > n);
        }
        else
        {
            Assert.Equal(0, overlapping);
        }
        return n;
    }

    [Fact]
    public void SvgSweepWedges()
    {
        Color red = Color.FromBgra(0, 0, 255, 255), blue = Color.FromBgra(255, 0, 0, 255);
        Assert.True(CheckSweepWedges(0f, 1f, red, blue) >= 60);
        Assert.True(CheckSweepWedges(.4f, .5f, red, blue) >= 60);
        Assert.True(CheckSweepWedges(0f, 1f, Color.FromBgra(0, 0, 255, 128), Color.FromBgra(255, 0, 0, 128)) >= 60);
    }

    // ---- test-vector-sweep.c

    [Fact]
    public void SweepIsSizedToTheGlyph()
    {
        Font font = VectorTestUtil.OpenFont("test_glyphs-glyf_colr_1.ttf");
        uint glyph = VectorTestUtil.Glyph(font, 0xF0200);

        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Pdf);
        paint.PaintGlyph(font, glyph, VectorExtentsMode.Expand);
        byte[] blob = paint.Render()!;
        string data = VectorTestUtil.Doc(blob);
        int shading = data.IndexOf("/ShadingType 6", StringComparison.Ordinal);
        Assert.True(shading >= 0);
        int decode = data.IndexOf("/Decode [", shading, StringComparison.Ordinal);
        Assert.True(decode >= 0);
        float[] d = VectorTestUtil.Floats(data, decode + "/Decode [".Length, 4);
        float xlo = d[0], xhi = d[1], ylo = d[2], yhi = d[3];
        Assert.True(xhi - xlo > 2 * 495 && xhi - xlo < 2 * 510);
        Assert.True(yhi - ylo > 2 * 495 && yhi - ylo < 2 * 510);
        int stream = data.IndexOf("stream\n", shading, StringComparison.Ordinal) + "stream\n".Length;
        Assert.Equal(0, blob[stream]);
        float x = xlo + ((blob[stream + 1] << 8) | blob[stream + 2]) / 65535f * (xhi - xlo);
        float y = ylo + ((blob[stream + 3] << 8) | blob[stream + 4]) / 65535f * (yhi - ylo);
        Assert.True(MathF.Abs(x - 500f) < 0.1f);
        Assert.True(MathF.Abs(y - 600f) < 0.1f);

        paint = VectorTestUtil.Paint(VectorFormat.Svg);
        paint.PaintGlyph(font, glyph, VectorExtentsMode.Expand);
        data = VectorTestUtil.Doc(paint.Render());
        int body = data.IndexOf("</defs>", StringComparison.Ordinal);
        Assert.True(body >= 0);
        int wedge = data.IndexOf("<path d=\"M", body, StringComparison.Ordinal);
        Assert.True(wedge >= 0);
        float[] w = VectorTestUtil.Floats(data, wedge + "<path d=\"M".Length, 4, ",L");
        Assert.True(MathF.Abs(w[0] - 500f) < 0.1f);
        Assert.True(MathF.Abs(w[1] - 600f) < 0.1f);
        float r = MathF.Sqrt(((w[2] - w[0]) * (w[2] - w[0])) + ((w[3] - w[1]) * (w[3] - w[1])));
        Assert.True(r > 495 && r < 510);
    }

    // ---- test-vector-color-line.c

    [Fact]
    public void ColorLineWithoutLength()
    {
        Font font = VectorTestUtil.OpenFont("colr-color-line-no-length.ttf");
        string doc = "";
        int Count(string needle) => VectorTestUtil.Count(doc, needle);
        void Render(VectorFormat format, char unicode) => doc = VectorTestUtil.RenderGlyph(format, font, VectorTestUtil.Glyph(font, unicode));

        Render(VectorFormat.Svg, 'a');
        Assert.Equal(1, Count("<linearGradient "));
        Assert.Equal(2, Count("<stop "));
        Assert.Equal(2, Count("stop-color=\"rgb(255,0,0)\""));
        Render(VectorFormat.Pdf, 'a');
        Assert.Equal(1, Count("/ShadingType 2"));
        Assert.True(Count("/C0 [1 0 0]") == 1 && Count("/C1 [1 0 0]") == 1);
        Assert.Equal(1, Count("/Extend [true true]"));

        Render(VectorFormat.Svg, 'b');
        Assert.Equal(1, Count(" x1=\"50\" y1=\"500\" x2=\"650\" y2=\"500\" spreadMethod=\"pad\""));
        Assert.Equal(1, Count("<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0.5\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0.5\" stop-color=\"rgb(0,76,255)\"/>\n<stop offset=\"1\" stop-color=\"rgb(0,76,255)\"/>"));
        Render(VectorFormat.Pdf, 'b');
        Assert.Equal(1, Count("/Coords [50 500 650 500]"));
        Assert.Equal(1, Count("/Bounds [0.5]"));
        Assert.Equal(2, Count("/FunctionType 2"));
        Assert.Equal(1, Count("/C0 [1 0 0]\n/C1 [1 0 0]"));
        Assert.Equal(1, Count("/C0 [0 0.298 1]\n/C1 [0 0.298 1]"));
        Assert.Equal(1, Count("/Extend [true true]"));

        Render(VectorFormat.Svg, 'c');
        Assert.Equal(1, Count(" cx=\"500\" cy=\"500\" r=\"350\" fx=\"500\" fy=\"500\" spreadMethod=\"pad\""));
        Assert.Equal(1, Count("<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0.4286\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0.4286\" stop-color=\"rgb(0,76,255)\"/>\n<stop offset=\"1\" stop-color=\"rgb(0,76,255)\"/>"));
        Render(VectorFormat.Pdf, 'c');
        Assert.Equal(1, Count("/Coords [500 500 0 500 500 350]"));
        Assert.Equal(1, Count("/Bounds [0.4286]"));
        Assert.Equal(1, Count("/Extend [true true]"));

        foreach (char c in "de")
        {
            Render(VectorFormat.Svg, c);
            Assert.Equal(0, Count("Gradient"));
            Render(VectorFormat.Pdf, c);
            Assert.Equal(0, Count("/ShadingType"));
        }

        Render(VectorFormat.Svg, 'f');
        Assert.Equal(1, Count("<radialGradient "));
        Assert.Equal(2, Count("<stop "));
        Assert.Equal(2, Count("stop-color=\"rgb(255,0,0)\""));
        Render(VectorFormat.Pdf, 'f');
        Assert.Equal(1, Count("/ShadingType 3"));
        Assert.True(Count("/C0 [1 0 0]") == 1 && Count("/C1 [1 0 0]") == 1);

        foreach (char c in "ghj")
        {
            Render(VectorFormat.Svg, c);
            Assert.Equal(0, Count("Gradient"));
            Render(VectorFormat.Pdf, c);
            Assert.Equal(0, Count("/ShadingType"));
        }

        Render(VectorFormat.Svg, 'i');
        Assert.Equal(1, Count("<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0.5\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0.5\" stop-color=\"rgb(0,76,255)\"/>\n<stop offset=\"1\" stop-color=\"rgb(0,76,255)\"/>"));
        Assert.Equal(4, Count("<stop "));
        Render(VectorFormat.Pdf, 'i');
        Assert.Equal(1, Count("/Bounds [0.5]"));
        Assert.Equal(1, Count("/C0 [1 0 0]\n/C1 [1 0 0]"));
        Assert.Equal(1, Count("/C0 [0 0.298 1]\n/C1 [0 0.298 1]"));
        Assert.True(Count("/C0 [0 1 0]") == 0 && Count("/C1 [0 1 0]") == 0);
    }
}
