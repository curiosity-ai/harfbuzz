using HarfBuzz.Vector;

namespace HarfBuzz.Tests.HbVector;

/// <summary>
/// Ports of <c>test-vector-pdf-clip.c</c>, <c>test-vector-pdf-alpha.c</c> and
/// <c>test-vector-radial-tip.c</c> from HarfBuzz's <c>test/vector</c>.
/// </summary>
public sealed class VectorPdfProgramTests
{
    private static readonly VectorExtents Extents100 = new(0, 0, 100, 100);

    // ---- test-vector-pdf-clip.c

    private static string RenderClipPath(int points)
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Pdf, Extents100);
        IGlyphOutlineSink? draw = paint.PushClipPathStart();
        Assert.NotNull(draw);
        if (points != 0)
        {
            draw.MoveTo(10, 10);
            draw.LineTo(90, 10);
            draw.LineTo(50, 90);
            draw.Close();
        }
        paint.PushClipPathEnd();
        paint.Color(false, Color.FromBgra(0, 0, 255, 255));
        paint.PopClip();
        paint.PushClipRectangle(0, 0, 10, 10);
        paint.Color(false, Color.FromBgra(255, 0, 0, 255));
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    private static string RenderUnderTransform(float xx, float yx, float xy, float yy)
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Pdf, Extents100);
        paint.PushTransform(xx, yx, xy, yy, 5, 7);
        paint.PushClipRectangle(20, 20, 80, 80);
        paint.Color(false, Color.FromBgra(0, 0, 255, 255));
        paint.PopClip();
        paint.PopTransform();
        paint.PushClipRectangle(0, 0, 10, 10);
        paint.Color(false, Color.FromBgra(255, 0, 0, 255));
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    [Fact]
    public void PdfClipToNothingAndSingularTransforms()
    {
        Assert.Contains("q\n0 0 0 0 re\nW n\n", RenderClipPath(0), StringComparison.Ordinal);
        string doc = RenderClipPath(3);
        Assert.DoesNotContain("0 0 0 0 re", doc, StringComparison.Ordinal);
        Assert.Contains("h\nW n\n", doc, StringComparison.Ordinal);

        doc = RenderUnderTransform(2, 0, 0, 3);
        Assert.Contains("q\n2 0 0 3 5 7 cm\n", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("0 0 0 0 re", doc, StringComparison.Ordinal);

        float[][] none = [[0, 0, 0, 0], [0, 0, 0, 3], [1, 2, 2, 4]];
        foreach (float[] t in none)
        {
            doc = RenderUnderTransform(t[0], t[1], t[2], t[3]);
            Assert.DoesNotContain(" 5 7 cm", doc, StringComparison.Ordinal);
            Assert.Contains("q\n0 0 0 0 re W n\n", doc, StringComparison.Ordinal);
            Assert.Contains("1 0 0 rg", doc, StringComparison.Ordinal);
        }
    }

    // ---- test-vector-pdf-alpha.c

    private enum Fill
    {
        Color,
        Linear,
        Radial,
        Sweep,
    }

    private enum Follower
    {
        SameScope,
        NestedClip,
        Group,
    }

    private static ReadOnlySpan<ColorStop> FadingGreen => new ColorStop[]
    {
        new(0, false, Color.FromBgra(0, 255, 0, 255)),
        new(1, false, Color.FromBgra(0, 255, 0, 0)),
    };

    private static string RenderAlpha(Fill fill, Follower follower)
    {
        VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Pdf, new VectorExtents(0, 0, 256, 256));
        var line = new ColorLine(FadingGreen, PaintExtend.Pad);
        paint.PushClipRectangle(20, 20, 220, 220);
        switch (fill)
        {
            case Fill.Color:
                paint.Color(false, Color.FromBgra(255, 0, 0, 128));
                break;
            case Fill.Linear:
                paint.LinearGradient(line, 20, 0, 220, 0, 20, 200);
                break;
            case Fill.Radial:
                paint.RadialGradient(line, 120, 120, 0, 120, 120, 100);
                break;
            case Fill.Sweep:
                paint.SweepGradient(line, 120, 120, 0f, 6.2831853f);
                break;
        }
        switch (follower)
        {
            case Follower.SameScope:
                paint.Color(false, Color.FromBgra(0, 0, 255, 255));
                break;
            case Follower.NestedClip:
                paint.PushClipRectangle(60, 60, 160, 160);
                paint.Color(false, Color.FromBgra(0, 0, 255, 255));
                paint.PopClip();
                break;
            case Follower.Group:
                paint.PushGroup();
                paint.Color(false, Color.FromBgra(0, 0, 255, 255));
                paint.PopGroup(CompositeMode.SrcOver);
                break;
        }
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    /// <summary>For each painting operator of the page's content stream, '1' if an ExtGState is set where it paints.</summary>
    private static string PaintedStates(string pdf)
    {
        int p = pdf.IndexOf("/Contents ", StringComparison.Ordinal);
        Assert.True(p >= 0);
        p += "/Contents ".Length;
        int q = p;
        while (char.IsAsciiDigit(pdf[q]))
        {
            q++;
        }
        p = pdf.IndexOf("\n" + pdf[p..q] + " 0 obj\n", StringComparison.Ordinal);
        Assert.True(p >= 0);
        p = pdf.IndexOf("stream\n", p, StringComparison.Ordinal) + "stream\n".Length;
        int end = pdf.IndexOf("endstream", p, StringComparison.Ordinal);
        var set = new bool[64];
        int depth = 0;
        var states = new System.Text.StringBuilder();
        while (p < end)
        {
            int token = p;
            while (p < end && pdf[p] != ' ' && pdf[p] != '\n')
            {
                p++;
            }
            string t = pdf[token..p];
            p++;
            switch (t)
            {
                case "q":
                    set[depth + 1] = set[depth];
                    depth++;
                    break;
                case "Q":
                    Assert.True(depth > 0);
                    depth--;
                    break;
                case "gs":
                    set[depth] = true;
                    break;
                case "f" or "sh" or "Do":
                    states.Append(set[depth] ? '1' : '0');
                    break;
            }
        }
        Assert.Equal(0, depth);
        return states.ToString();
    }

    [Fact]
    public void PdfAlphaDoesNotLeak()
    {
        foreach (Fill fill in Enum.GetValues<Fill>())
        {
            foreach (Follower follower in Enum.GetValues<Follower>())
            {
                Assert.Equal("10", PaintedStates(RenderAlpha(fill, follower)));
            }
        }
    }

    [Fact]
    public void PdfGradientMaskBox()
    {
        foreach (Fill fill in new[] { Fill.Linear, Fill.Radial })
        {
            foreach (bool clipped in new[] { false, true })
            {
                VectorPaint paint = VectorTestUtil.Paint(VectorFormat.Pdf, new VectorExtents(40000, 0, 20, 10));
                var line = new ColorLine(FadingGreen, PaintExtend.Pad);
                if (clipped)
                {
                    paint.PushClipRectangle(40000, 0, 40020, 10);
                }
                if (fill == Fill.Linear)
                {
                    paint.LinearGradient(line, 0, 0, 10, 0, 0, 10);
                }
                else
                {
                    paint.RadialGradient(line, 0, 0, 0, 0, 0, 10);
                }
                if (clipped)
                {
                    paint.PopClip();
                }
                string pdf = VectorTestUtil.Doc(paint.Render());
                Assert.Contains(clipped ? "/BBox [-32768 -32768 40031 32768]\n" : "/BBox [-32768 -32768 32768 32768]\n", pdf, StringComparison.Ordinal);
            }
        }
    }

    // ---- test-vector-radial-tip.c

    private static string RenderStops(VectorFormat format, float x1, float r0, float r1, float[] offsets, PaintExtend extend,
        bool fadesOut = false, bool hardStop = false)
    {
        Color[] colors = [Color.FromBgra(0, 0, 255, 255), Color.FromBgra(255, 0, 0, 255), Color.FromBgra(0, 255, 0, 255)];
        Color[] hardStopColors = [Color.FromBgra(0, 0, 255, 255), Color.FromBgra(0, 0, 255, 255), Color.FromBgra(255, 0, 0, 255), Color.FromBgra(255, 0, 0, 255)];
        var stops = new ColorStop[offsets.Length];
        for (int i = 0; i < offsets.Length; i++)
        {
            Color c = hardStop ? hardStopColors[i] : colors[i];
            if (i == 1 && fadesOut)
            {
                c = Color.FromBgra(255, 0, 0, 0);
            }
            stops[i] = new ColorStop(offsets[i], false, c);
        }
        VectorPaint paint = VectorTestUtil.Paint(format, new VectorExtents(-100, -100, 200, 200));
        paint.PushClipRectangle(-100, -100, 100, 100);
        paint.RadialGradient(new ColorLine(stops, extend), 0, 0, r0, x1, 0, r1);
        paint.PopClip();
        return VectorTestUtil.Doc(paint.Render());
    }

    private static string Render(VectorFormat format, float x1, float r0, float r1, float o0, float o1, PaintExtend extend, bool fadesOut = false) =>
        RenderStops(format, x1, r0, r1, [o0, o1], extend, fadesOut);

    [Fact]
    public void RadialTip()
    {
        const VectorFormat Pdf = VectorFormat.Pdf, Svg = VectorFormat.Svg;
        string doc = Render(Pdf, 0, 10, 50, -1, 1, PaintExtend.Pad);
        Assert.Contains("/Coords [0 0 0 0 0 50]", doc, StringComparison.Ordinal);
        Assert.Contains("/C0 [0.6235 0 0.3765]", doc, StringComparison.Ordinal);
        Assert.Contains("/C1 [0 0 1]", doc, StringComparison.Ordinal);

        doc = Render(Svg, 0, 10, 50, -1, 1, PaintExtend.Pad);
        Assert.Contains(" r=\"50\" fx=\"0\" fy=\"0\" spreadMethod", doc, StringComparison.Ordinal);
        Assert.Contains("<stop offset=\"0\" stop-color=\"rgb(159,0,96)\"/>", doc, StringComparison.Ordinal);
        Assert.Contains("<stop offset=\"1\" stop-color=\"rgb(0,0,255)\"/>", doc, StringComparison.Ordinal);

        doc = Render(Pdf, 0, 50, 10, 0, 2, PaintExtend.Pad);
        Assert.Contains("/Coords [0 0 50 0 0 0]", doc, StringComparison.Ordinal);
        Assert.Contains("/C0 [1 0 0]", doc, StringComparison.Ordinal);
        Assert.Contains("/C1 [0.3765 0 0.6235]", doc, StringComparison.Ordinal);

        doc = Render(Svg, 0, 50, 10, 0, 2, PaintExtend.Pad);
        Assert.Contains(" r=\"0\" fx=\"0\" fy=\"0\" fr=\"50\" spreadMethod", doc, StringComparison.Ordinal);
        Assert.DoesNotContain("r=\"-", doc, StringComparison.Ordinal);

        doc = Render(Svg, 0, 10, 50, -1, 1, PaintExtend.Pad, fadesOut: true);
        Assert.Contains("<stop offset=\"0\" stop-color=\"rgb(255,0,0)\" stop-opacity=\"0.6235\"/>", doc, StringComparison.Ordinal);

        doc = RenderStops(Svg, 0, 50, 10, [0, 0, 2], PaintExtend.Pad);
        Assert.Contains("<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/>\n<stop offset=\"0\" stop-color=\"rgb(0,0,255)\"/>\n<stop offset=\"1\" stop-color=\"rgb(0,159,96)\"/>", doc, StringComparison.Ordinal);

        doc = Render(Pdf, 0, 10, 30, -3, -1, PaintExtend.Pad);
        Assert.Contains("/Coords [0 0 0 0 0 40]", doc, StringComparison.Ordinal);
        Assert.Contains("/C0 [0 0 1]", doc, StringComparison.Ordinal);
        Assert.Contains("/C1 [0 0 1]", doc, StringComparison.Ordinal);

        doc = Render(Svg, 0, 10, 30, -3, -1, PaintExtend.Pad);
        Assert.Contains(" r=\"40\" fx=\"0\" fy=\"0\" spreadMethod", doc, StringComparison.Ordinal);
        Assert.Contains("<stop offset=\"0\" stop-color=\"rgb(0,0,255)\"/>", doc, StringComparison.Ordinal);

        doc = Render(Svg, 0, 10, 30, -1, 1, PaintExtend.Repeat);
        Assert.Contains(" r=\"70\" fx=\"0\" fy=\"0\" fr=\"30\" spreadMethod=\"repeat\"", doc, StringComparison.Ordinal);
        Assert.Contains("<stop offset=\"0\" stop-color=\"rgb(255,0,0)\"/>", doc, StringComparison.Ordinal);

        doc = Render(Svg, 0, 10, 30, -1, 1, PaintExtend.Reflect);
        Assert.Contains(" r=\"110\" fx=\"0\" fy=\"0\" fr=\"70\" spreadMethod=\"reflect\"", doc, StringComparison.Ordinal);

        doc = Render(Pdf, 100, 0, 50, 0, 1, PaintExtend.Pad);
        Assert.Contains("/Coords [0.39 0 0.2 100 0 50]", doc, StringComparison.Ordinal);
        Assert.Contains("/C0 [0.9961 0 0.0039]", doc, StringComparison.Ordinal);

        doc = Render(Svg, 100, 0, 50, 0, 1, PaintExtend.Pad);
        Assert.Contains(" cx=\"100\" cy=\"0\" r=\"50\" fx=\"0\" fy=\"0\" spreadMethod", doc, StringComparison.Ordinal);

        doc = RenderStops(Pdf, 30000, 0, 20000, [0, 1f / 512, 1f / 512, 1], PaintExtend.Pad, hardStop: true);
        Assert.Contains("/Coords [0.23 0 0.15 30000 0 20000]", doc, StringComparison.Ordinal);
        Assert.Contains("/C0 [1 0 0]\n/C1 [1 0 0]", doc, StringComparison.Ordinal);
        Assert.Contains("/C0 [0 0 1]\n/C1 [0 0 1]", doc, StringComparison.Ordinal);
        Assert.Contains("/Bounds [0.0019", doc, StringComparison.Ordinal);

        doc = Render(Pdf, 10, 0, 50, 0, 1, PaintExtend.Pad);
        Assert.Contains("/Coords [0 0 0 10 0 50]", doc, StringComparison.Ordinal);

        doc = Render(Pdf, 0, 10, 50, 0, 1, PaintExtend.Pad);
        Assert.Contains("/Coords [0 0 10 0 0 50]", doc, StringComparison.Ordinal);
        Assert.Contains("/C0 [1 0 0]", doc, StringComparison.Ordinal);

        Assert.DoesNotContain("/ShadingType", Render(Pdf, 0, -10, -10, 0, 1, PaintExtend.Pad), StringComparison.Ordinal);
        Assert.DoesNotContain("<radialGradient", Render(Svg, 0, -10, -10, 0, 1, PaintExtend.Pad), StringComparison.Ordinal);
    }
}
