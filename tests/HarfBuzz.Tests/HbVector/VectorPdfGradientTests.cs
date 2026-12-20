using System.Globalization;
using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>Ports of <c>test-vector-pdf-pad.c</c> and <c>test-vector-pdf-repeat.c</c> from HarfBuzz's <c>test/vector</c>.</summary>
public sealed class VectorPdfGradientTests
{
    // ---- test-vector-pdf-pad.c

    private static readonly Color[] PadColors =
    [
        Color.FromBgra(0, 0, 255, 255), Color.FromBgra(255, 0, 0, 255), Color.FromBgra(0, 255, 0, 255), Color.FromBgra(0, 0, 255, 255),
    ];

    /// <summary>
    /// Checks the stitching functions of the document: each has a piece more than it has /Bounds,
    /// which grow from each to the next and are inside its /Domain, and two /Encode numbers a piece.
    /// </summary>
    private static void CheckStitching(string doc)
    {
        const string Type = "/FunctionType 3";
        for (int i = doc.IndexOf(Type, StringComparison.Ordinal); i >= 0; i = doc.IndexOf(Type, i + 1, StringComparison.Ordinal))
        {
            string dict = doc[i..doc.IndexOf(">>", i, StringComparison.Ordinal)];
            double[] Numbers(string key)
            {
                int at = dict.IndexOf(key, StringComparison.Ordinal);
                Assert.True(at >= 0);
                at += key.Length;
                string list = dict[at..dict.IndexOf(']', at)];
                return [.. list.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, CultureInfo.InvariantCulture))];
            }
            double[] domain = Numbers("/Domain [");
            Assert.True(domain[0] < domain[1]);
            int functions = dict.IndexOf("/Functions [", StringComparison.Ordinal);
            int nFunctions = dict[functions..dict.IndexOf(']', functions)].Count(c => c == 'R');
            double[] bounds = Numbers("/Bounds [");
            double last = domain[0];
            foreach (double b in bounds)
            {
                Assert.True(b > last && b < domain[1]);
                last = b;
            }
            Assert.Equal(bounds.Length + 1, nFunctions);
            Assert.Equal(2 * nFunctions, Numbers("/Encode [").Length);
        }
    }

    private static string Render(VectorFormat format, float length, float r0, float r1, float[] offsets, PaintExtend extend)
    {
        var stops = new ColorStop[offsets.Length];
        for (int i = 0; i < offsets.Length; i++)
        {
            stops[i] = new ColorStop(offsets[i], false, PadColors[i]);
        }
        VectorPaint paint = VectorTestUtil.Paint(format, new VectorExtents(-200, -200, 400, 400));
        paint.PushClipRectangle(-200, -200, 200, 200);
        if (r1 < 0)
        {
            paint.LinearGradient(new ColorLine(stops, extend), 0, 0, length, 0, 0, length);
        }
        else
        {
            paint.RadialGradient(new ColorLine(stops, extend), 0, 0, r0, 0, 0, r1);
        }
        paint.PopClip();
        string doc = VectorTestUtil.Doc(paint.Render());
        if (format == VectorFormat.Pdf)
        {
            CheckStitching(doc);
        }
        return doc;
    }

    [Fact]
    public void PdfPad()
    {
        const VectorFormat Pdf = VectorFormat.Pdf, Svg = VectorFormat.Svg;
        float[] atStart = [0, 0, 1], atEnd = [0, 1, 1], atBoth = [0, 0, 1, 1], nearEnd = [0, 0.96f, 1], halfway = [0, 0.5f, 1];
        float[] atStartNearEnd = [0, 0, 0.96f, 1], inMiddle = [0, 0.5f, 0.5f, 1], close = [0, 0.5f, 0.50004f, 1];
        string doc = "";
        bool Has(string s) => doc.Contains(s, StringComparison.Ordinal);

        doc = Render(Pdf, 150, 0, -1, atStart, PaintExtend.Pad);
        Assert.True(Has("/Coords [-10 0 150 0]"));
        Assert.True(Has("/Bounds [0.0625]"));
        Assert.True(Has("/Encode [0 1 0 1] >>"));
        Assert.True(Has("/C0 [1 0 0]\n/C1 [1 0 0]"));
        Assert.True(Has("/C0 [0 0 1]\n/C1 [0 1 0]"));
        Assert.False(Has("/C0 [1 0 0]\n/C1 [0 0 1]"));
        Assert.True(Has("/Extend [true true]"));

        doc = Render(Pdf, 150, 0, -1, atEnd, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 160 0]"));
        Assert.True(Has("/Bounds [0.9375]"));
        Assert.True(Has("/C0 [0 1 0]\n/C1 [0 1 0]"));

        doc = Render(Pdf, 140, 0, -1, atBoth, PaintExtend.Pad);
        Assert.True(Has("/Coords [-10 0 150 0]"));
        Assert.True(Has("/Bounds [0.0625 0.9375]"));

        doc = Render(Pdf, 150, 0, -1, atStart, PaintExtend.Repeat);
        Assert.True(Has("/C0 [0 0 1]\n/C1 [0 1 0]"));
        Assert.False(Has("/C0 [1 0 0]"));
        Assert.False(Has("/FunctionType 3 /Domain [0 1]"));

        doc = Render(Pdf, 150, 0, -1, inMiddle, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 150 0]"));
        Assert.True(Has("/Bounds [0.5]"));
        Assert.True(Has("/Encode [0 1 0 1] >>"));
        Assert.True(Has("/C0 [1 0 0]\n/C1 [0 0 1]"));
        Assert.True(Has("/C0 [0 1 0]\n/C1 [1 0 0]"));
        Assert.False(Has("/C0 [0 0 1]\n/C1 [0 1 0]"));

        doc = Render(Pdf, 150, 0, -1, close, PaintExtend.Pad);
        Assert.True(Has("/Bounds [0.5]"));
        Assert.False(Has("/C0 [0 0 1]\n/C1 [0 1 0]"));

        doc = Render(Svg, 150, 0, -1, atStart, PaintExtend.Pad);
        Assert.True(Has(" x1=\"0\" y1=\"0\" x2=\"150\" y2=\"0\""));
        Assert.True(Has("<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0\" stop-color=\"rgb(0,0,255)\"/>\n<stop offset=\"1\" stop-color=\"rgb(0,255,0)\"/>"));

        doc = Render(Pdf, 0, 30, 180, atStart, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 20 0 0 180]"));
        Assert.True(Has("/Bounds [0.0625]"));

        doc = Render(Pdf, 0, 6, 156, atStart, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 3 0 0 156]"));
        Assert.True(Has("/Bounds [0.0196]"));

        doc = Render(Pdf, 0, 0, 150, atStart, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 0 0 0 150]"));
        Assert.False(Has("/Bounds"));
        Assert.True(Has("/C0 [0 0 1]\n/C1 [0 1 0]"));
        Assert.False(Has("/C0 [1 0 0]"));

        doc = Render(Pdf, 0, 150, 0, atEnd, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 150 0 0 0]"));
        Assert.False(Has("/Bounds"));
        Assert.True(Has("/C0 [1 0 0]\n/C1 [0 0 1]"));

        doc = Render(Pdf, 127, 0, -1, nearEnd, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 128 0]"));
        Assert.True(Has("/Bounds [0.9525 0.9922]"));
        Assert.True(Has("/C0 [0 1 0]\n/C1 [0 1 0]"));

        doc = Render(Pdf, 127, 0, -1, halfway, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 127 0]"));
        Assert.True(Has("/Bounds [0.5]"));
        Assert.False(Has("/C0 [0 1 0]\n/C1 [0 1 0]"));

        doc = Render(Pdf, 127, 0, -1, nearEnd, PaintExtend.Repeat);
        Assert.False(Has("/C0 [0 1 0]\n/C1 [0 1 0]"));
        doc = Render(Pdf, 0, 127, 0, nearEnd, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 127 0 0 0]"));
        Assert.True(Has("/Bounds [0.96]"));

        doc = Render(Pdf, 0, 53, 180, nearEnd, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 53 0 0 181]"));
        Assert.True(Has("/Bounds [0.9525 0.9922]"));

        doc = Render(Pdf, 119, 0, -1, atStartNearEnd, PaintExtend.Pad);
        Assert.True(Has("/Coords [-8 0 120 0]"));
        Assert.True(Has("/Bounds [0.0625 0.955 0.9922]"));

        doc = Render(Pdf, 0, 150, 0, atStartNearEnd, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 160 0 0 0]"));
        Assert.True(Has("/Bounds [0.0625 0.9625]"));

        doc = Render(Pdf, 0, 150, 0, atBoth, PaintExtend.Pad);
        Assert.True(Has("/Coords [0 0 160 0 0 0]"));
        Assert.True(Has("/Bounds [0.0625]"));

        doc = Render(Svg, 127, 0, -1, nearEnd, PaintExtend.Pad);
        Assert.True(Has(" x1=\"0\" y1=\"0\" x2=\"127\" y2=\"0\""));
        Assert.True(Has("<stop offset=\"0.96\" stop-color=\"rgb(0,0,255)\"/>"));
    }

    // ---- test-vector-pdf-repeat.c

    private sealed class Picture
    {
        private readonly VectorPaint _paint;
        private readonly ColorStop[] _stops;
        private readonly PaintExtend _extend;
        public string Doc = "", Page = "";

        public Picture(PaintExtend extend, byte alpha)
        {
            _paint = VectorTestUtil.Paint(VectorFormat.Pdf, new VectorExtents(-100, -100, 200, 200));
            _stops = [new(0, false, Color.FromBgra(0, 0, 255, 255)), new(1, false, Color.FromBgra(255, 0, 0, alpha))];
            _extend = extend;
        }

        public VectorPaint Paint => _paint;

        public ColorLine Line => new(_stops, _extend);

        public void Linear(float x0, float x1) => _paint.LinearGradient(Line, x0, 0, x1, 0, x0, x1 - x0);

        public void Radial(float x0, float y0, float r0, float x1, float y1, float r1) => _paint.RadialGradient(Line, x0, y0, r0, x1, y1, r1);

        public void End()
        {
            Doc = VectorTestUtil.Doc(_paint.Render());
            int page = Doc.IndexOf("\n4 0 obj\n", StringComparison.Ordinal);
            Assert.True(page >= 0);
            page = Doc.IndexOf("stream\n", page, StringComparison.Ordinal) + "stream\n".Length;
            Page = Doc[page..Doc.IndexOf("endstream", page, StringComparison.Ordinal)];
        }

        public bool InPage(string s) => Page.Contains(s, StringComparison.Ordinal);

        public bool InDoc(string s) => Doc.Contains(s, StringComparison.Ordinal);

        public int PageCount(string s) => VectorTestUtil.Count(Page, s);

        public int DocCount(string s) => VectorTestUtil.Count(Doc, s);

        public void AssertBefore(string a, string b)
        {
            int i = Doc.IndexOf(a, StringComparison.Ordinal), j = Doc.IndexOf(b, StringComparison.Ordinal);
            Assert.True(i >= 0 && j >= 0 && i < j, $"{a} before {b}");
        }
    }

    private static Picture LinearUnderClip(PaintExtend extend, float x0, float x1, float cx0, float cx1, byte alpha = 255)
    {
        var p = new Picture(extend, alpha);
        p.Paint.PushClipRectangle(cx0, 0, cx1, 10);
        p.Linear(x0, x1);
        p.Paint.PopClip();
        p.End();
        return p;
    }

    [Fact]
    public void PdfRepeatLinear()
    {
        Picture p = LinearUnderClip(PaintExtend.Repeat, 0, 10, 0, 100);
        Assert.Equal(10, p.PageCount(" sh\n"));
        Assert.Equal(1, p.DocCount("/ShadingType 2"));
        Assert.True(p.InPage("1 0 0 1 10 0 cm\n"));
        Assert.True(p.InPage("1 0 0 1 90 0 cm\n"));
        Assert.False(p.InPage("1 0 0 1 100 0 cm\n"));
        Assert.False(p.InDoc("/Extend"));

        p = LinearUnderClip(PaintExtend.Reflect, 25, 35, 0, 100);
        Assert.Equal(11, p.PageCount(" sh\n"));
        Assert.Equal(2, p.DocCount("/ShadingType 2"));
        Assert.True(p.InDoc("/Encode [0 1 1 0]"));
        Assert.True(p.InDoc("/Encode [1 0 0 1]"));
        Assert.True(p.InPage("1 0 0 1 -30 0 cm\n/SH1 sh\n"));
        Assert.True(p.InPage("1 0 0 1 -20 0 cm\n/SH0 sh\n"));
        Assert.True(p.InPage("1 0 0 1 70 0 cm\n/SH1 sh\n"));
        Assert.False(p.InPage("1 0 0 1 80 0 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 50, 50.01f, 0, 100);
        Assert.Equal(256, p.PageCount(" sh\n"));
        Assert.Equal(1, p.DocCount("/ShadingType 2"));

        p = new Picture(PaintExtend.Repeat, 255);
        p.Linear(0, 10);
        p.End();
        Assert.Equal(256, p.PageCount(" sh\n"));
        Assert.True(p.InPage("1 0 0 1 -1280 0 cm\n"));
        Assert.True(p.InPage("1 0 0 1 1270 0 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 0, 1, 0, 200);
        Assert.Equal(200, p.PageCount(" sh\n"));
        Assert.True(p.InPage("1 0 0 1 199 0 cm\n"));
        Assert.False(p.InPage("1 0 0 1 -1 0 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 0, 1, -200, 0);
        Assert.Equal(200, p.PageCount(" sh\n"));
        Assert.True(p.InPage("1 0 0 1 -200 0 cm\n"));
        Assert.False(p.InPage("1 0 0 1 1 0 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 0, 1, 300, 500);
        Assert.Equal(200, p.PageCount(" sh\n"));
        Assert.True(p.InPage("1 0 0 1 300 0 cm\n"));
        Assert.True(p.InPage("1 0 0 1 499 0 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 0, 1, 0, 1000);
        Assert.Equal(256, p.PageCount(" sh\n"));
        Assert.True(p.InPage("1 0 0 1 255 0 cm\n"));
        Assert.False(p.InPage("1 0 0 1 256 0 cm\n"));
        Assert.False(p.InPage("1 0 0 1 -1 0 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 0, 1, -50, 1000);
        Assert.Equal(256, p.PageCount(" sh\n"));
        Assert.True(p.InPage("1 0 0 1 -50 0 cm\n"));
        Assert.True(p.InPage("1 0 0 1 205 0 cm\n"));
        Assert.False(p.InPage("1 0 0 1 206 0 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 0, 10, 10, 10);
        Assert.Equal(0, p.PageCount(" sh\n"));
        Assert.Equal(0, p.DocCount("/ShadingType"));

        p = new Picture(PaintExtend.Repeat, 255);
        p.Paint.PushTransform(0.8f, 0.6f, -0.6f, 0.8f, 0, 0);
        p.Paint.PushClipRectangle(0, 0, 100, 10);
        p.Linear(0, 10);
        p.Paint.PopClip();
        p.Paint.PopTransform();
        p.End();
        Assert.Equal(12, p.PageCount(" sh\n"));
        Assert.True(p.InPage("0.8 -0.6 0.6 0.8 0 0 cm\n"));
        Assert.True(p.InPage("1 0 0 1 -8 -6 cm\n"));
        Assert.True(p.InPage("1 0 0 1 80 60 cm\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 0, 10, 0, 100, 128);
        Assert.Equal(0, p.PageCount(" sh\n"));
        Assert.Equal(1, p.PageCount(" Do\n"));
        Assert.Equal(1, p.PageCount(" gs\n"));
        Assert.Equal(20, p.DocCount(" sh\n"));
        Assert.Equal(1, p.DocCount("/ShadingType 2 /ColorSpace /DeviceRGB"));
        Assert.Equal(1, p.DocCount("/ShadingType 2 /ColorSpace /DeviceGray"));
        Assert.True(p.InDoc("/SMask << /Type /Mask /S /Luminosity"));
    }

    private static Picture RadialUnderClip(float cx0, float cy0, float cx1, float cy1, float x0, float y0, float r0, float x1, float y1, float r1)
    {
        var p = new Picture(PaintExtend.Repeat, 255);
        p.Paint.PushClipRectangle(cx0, cy0, cx1, cy1);
        p.Radial(x0, y0, r0, x1, y1, r1);
        p.Paint.PopClip();
        p.End();
        return p;
    }

    [Fact]
    public void PdfRepeatRadial()
    {
        Picture p = RadialUnderClip(-50, -50, 50, 50, 0, 0, 0, 0, 0, 10);
        Assert.Equal(0, p.PageCount(" sh\n"));
        Assert.Equal(1, p.PageCount(" Do\n"));
        Assert.Equal(0, p.PageCount(" gs\n"));
        Assert.Equal(8, p.DocCount(" sh\n"));
        Assert.Equal(8, p.DocCount("/ShadingType 3"));
        Assert.Equal(8, p.DocCount("/Extend [true false]"));
        Assert.True(p.InDoc("/SH0 sh\n/SH1 sh\n"));
        p.AssertBefore("/Coords [0 0 70 0 0 80]", "/Coords [0 0 0 0 0 10.16]");

        p = RadialUnderClip(-50, -50, 50, 50, 0, 0, 20, 0, 0, 10);
        Assert.Equal(1, p.PageCount(" Do\n"));
        Assert.Equal(8, p.DocCount(" sh\n"));
        Assert.Equal(8, p.DocCount("/Extend [true false]"));
        Assert.True(p.InDoc("/Encode [1 0 1 0]"));
        p.AssertBefore("/Coords [0 0 70 0 0 80]", "/Coords [0 0 0 0 0 10.16]");

        p = RadialUnderClip(10, 10, 150, 150, 0, 0, 0, 0, 0, 1);
        Assert.Equal(199, p.DocCount("/ShadingType 3"));
        Assert.True(p.InDoc("/Coords [0 0 14 0 0 15.02]"));
        Assert.True(p.InDoc("/Coords [0 0 212 0 0 213]"));

        p = RadialUnderClip(-50, -50, 50, 50, 0, 0, 5, 20, 0, 10);
        Assert.Equal(1, p.PageCount(" Do\n"));
        Assert.False(p.InDoc("/Extend"));
        Assert.True(p.InDoc("/Coords [-20 0 0 10 0 7.5]\n"));
        p.AssertBefore("/Coords [-20 0 0 10 0 7.5]", "/Coords [0 0 5 30 0 12.5]");

        p = RadialUnderClip(40000, 0, 40020, 10, 40010, 5, 0, 40010, 5, 4);
        Assert.Equal(1, p.PageCount(" Do\n"));
        Assert.Equal(1, p.DocCount("/BBox ["));
        Assert.True(p.InDoc("/BBox [-32767 -32767 40031 32767]\n"));

        p = LinearUnderClip(PaintExtend.Repeat, 40000, 40004, 40000, 40020, 128);
        Assert.Equal(1, p.PageCount(" Do\n"));
        Assert.Equal(2, p.DocCount("/BBox ["));
        Assert.Equal(2, p.DocCount("/BBox [-32767 -32767 40031 32767]\n"));

        p = new Picture(PaintExtend.Repeat, 255);
        p.Paint.PushTransform(0.5f, 0, 0, 0.5f, 0, 0);
        p.Paint.PushClipRectangle(80000, 0, 80020, 10);
        p.Radial(80010, 5, 0, 80010, 5, 4);
        p.Paint.PopClip();
        p.Paint.PopTransform();
        p.End();
        Assert.Equal(1, p.DocCount("/BBox ["));
        Assert.True(p.InDoc("/BBox [-32767 -32767 80031 32767]\n"));

        p = new Picture(PaintExtend.Repeat, 255);
        p.Radial(0, 0, 0, 0, 0, 10);
        p.End();
        Assert.Equal(1, p.DocCount("/BBox ["));
        Assert.True(p.InDoc("/BBox [-32767 -32767 32767 32767]\n"));
    }
}
